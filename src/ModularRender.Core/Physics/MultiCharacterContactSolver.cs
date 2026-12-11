using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Interactions;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Physics;

/// <summary>
/// Per-character input passed into <see cref="MultiCharacterContactSolver.BakeScene"/>.
/// </summary>
public sealed record ContactPhysicsActorInput(
    string TrackId,
    CharacterContactPhysicsSettings ContactSettings,
    IReadOnlyList<CharacterRagdollSpan> RagdollSpans,
    IRagdollSkeletonAdapter Skeleton);

/// <summary>
/// Pure-C# deterministic coupled multi-character XPBD contact &amp; ragdoll solver.
/// Steps all participating characters simultaneously at a fixed timestep, detecting capsule-vs-capsule
/// limb/body overlaps and strikes to drive three-tier physical reactions (soft bump avoidance,
/// localized active-ragdoll recoil with smooth recovery, and automatic full-ragdoll knockdown)
/// alongside ragdoll-vs-ragdoll and animated-vs-ragdoll collisions into <see cref="BakedBonePoseCache"/>.
/// </summary>
public sealed class MultiCharacterContactSolver
{
    private const float ContactEventDebounceSeconds = 0.22f;
    private const float BroadphasePadMeters = 0.25f;
    private const float MinimumBumpPenetration = 0.006f;

    private enum ActorSimState
    {
        Kinematic,
        Bump,
        ActiveRecoil,
        ContactKnockdown,
        ExplicitRagdoll
    }

    /// <summary>
    /// Deterministically simulates and bakes all participating characters together from <c>t = 0</c>
    /// through <paramref name="totalDurationSeconds"/>.
    /// </summary>
    public CoupledCharacterBakeResult BakeScene(
        string cacheKey,
        IReadOnlyList<ContactPhysicsActorInput> actors,
        IReadOnlyList<MultiCharacterSyncGroup>? syncGroups,
        RagdollWorldColliderSet colliders,
        float totalDurationSeconds,
        Action<float> poseAllSkeletonsAtTime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        ArgumentNullException.ThrowIfNull(actors);
        ArgumentNullException.ThrowIfNull(colliders);
        ArgumentNullException.ThrowIfNull(poseAllSkeletonsAtTime);

        if (actors.Count == 0)
            return CoupledCharacterBakeResult.Empty;

        var duration = MathF.Max(0f, float.IsFinite(totalDurationSeconds) ? totalDurationSeconds : 0f);

        // Determine shared deterministic timestep (highest requested FPS / sub-steps across participating actors).
        var simFps = 60;
        var subSteps = 4;
        var anySceneryCollide = false;
        for (var i = 0; i < actors.Count; i++)
        {
            var cfg = actors[i].ContactSettings ?? new CharacterContactPhysicsSettings();
            if (cfg.Enabled)
            {
                simFps = Math.Max(simFps, Math.Clamp(cfg.SimulationFps, 24, 120));
                subSteps = Math.Max(subSteps, Math.Clamp(cfg.SubSteps, 1, 12));
                if (cfg.CollideWithScenery)
                    anySceneryCollide = true;
            }

            if (actors[i].RagdollSpans is { Count: > 0 } spans)
            {
                for (var s = 0; s < spans.Count; s++)
                {
                    var sp = spans[s];
                    if (!sp.Enabled)
                        continue;
                    simFps = Math.Max(simFps, Math.Clamp(sp.SimulationFps, 24, 120));
                    subSteps = Math.Max(subSteps, Math.Clamp(sp.SubSteps, 1, 12));
                    if (sp.CollideWithScenery)
                        anySceneryCollide = true;
                }
            }
        }

        var frameDt = 1f / simFps;
        var subDt = frameDt / subSteps;
        var frameCount = Math.Max(2, (int)MathF.Ceiling(duration * simFps) + 1);

        // Build shared spatial hash grid for scenery triangles once.
        RagdollSolver.SpatialTriangleGrid? sceneryGrid = null;
        if (anySceneryCollide && colliders.SceneryTriangles.Count > 0)
            sceneryGrid = new RagdollSolver.SpatialTriangleGrid(colliders.SceneryTriangles, RagdollSolver.SpatialGridCellSize);

        // Pose at t = 0 to construct articulated XPBD rigs & contact capsules for every actor.
        poseAllSkeletonsAtTime(0f);

        var runtimes = new List<ActorRuntime>(actors.Count);
        for (var i = 0; i < actors.Count; i++)
        {
            var input = actors[i];
            var cfg = input.ContactSettings ?? new CharacterContactPhysicsSettings();
            var massScale = Math.Clamp(cfg.MassKg / 70.0f, 0.2f, 4.5f);
            var rig = RagdollSolver.BuildRig(input.Skeleton, massScale);
            if (rig is null || rig.SimulatedBones.Count == 0)
                continue;

            var orderedSpans = input.RagdollSpans is { Count: > 0 }
                ? input.RagdollSpans
                    .Where(s => s.Enabled)
                    .OrderBy(s => s.StartTime)
                    .ThenBy(s => s.SpanId, StringComparer.Ordinal)
                    .ToArray()
                : Array.Empty<CharacterRagdollSpan>();

            var boneNames = new string[rig.SimulatedBones.Count];
            for (var b = 0; b < rig.SimulatedBones.Count; b++)
                boneNames[b] = rig.SimulatedBones[b].BoneName;

            var builder = new BakedBonePoseCacheBuilder(
                $"{cacheKey}#{input.TrackId}",
                simFps,
                startTimeSeconds: 0f,
                frameCount,
                boneNames,
                includePositions: true);

            var rt = new ActorRuntime(input.TrackId, cfg, orderedSpans, input.Skeleton, rig, builder, frameCount);
            RagdollSolver.SampleParticlePositionsFromSkeleton(rig, input.Skeleton, rt.PrevAnimPositions);
            Array.Copy(rt.PrevAnimPositions, rt.CurAnimPositions, rt.PrevAnimPositions.Length);
            RagdollSolver.RecordCurrentPoseToCache(rig, input.Skeleton, builder, frameIndex: 0);
            runtimes.Add(rt);
        }

        if (runtimes.Count == 0)
            return CoupledCharacterBakeResult.Empty;

        var impactEvents = new List<ContactImpactEvent>();
        var lastEventTimeByKey = new Dictionary<(string Striker, string Receiver, ContactBodyRegion Region), (float Time, int Index)>();
        var safeSyncGroups = syncGroups ?? [];

        // Check if any actor has an explicit ragdoll span starting at t = 0.
        for (var a = 0; a < runtimes.Count; a++)
            CheckExplicitRagdollSpanActivation(runtimes[a], sampleTime: 0f, duration, frameDt, isFrameZero: true);

        // Fixed-timestep coupled simulation loop.
        for (var frame = 1; frame < frameCount; frame++)
        {
            var prevFrameTime = MathF.Min(duration, (frame - 1) * frameDt);
            var sampleTime = MathF.Min(duration, frame * frameDt);

            // 1. Pose all animated skeletons at sampleTime and capture animated particle trajectories & velocities.
            poseAllSkeletonsAtTime(sampleTime);
            for (var a = 0; a < runtimes.Count; a++)
            {
                var rt = runtimes[a];
                Array.Copy(rt.CurAnimPositions, rt.PrevAnimPositions, rt.CurAnimPositions.Length);
                RagdollSolver.SampleParticlePositionsFromSkeleton(rt.Rig, rt.Skeleton, rt.CurAnimPositions);

                var invFrameDt = 1f / MathF.Max(1e-4f, sampleTime - prevFrameTime);
                for (var p = 0; p < rt.Rig.Particles.Count; p++)
                {
                    var v = (rt.CurAnimPositions[p] - rt.PrevAnimPositions[p]) * invFrameDt;
                    var spdSq = v.LengthSquared();
                    if (spdSq > RagdollSolver.MaxInheritedSpeed * RagdollSolver.MaxInheritedSpeed)
                        v = Vector3.Normalize(v) * RagdollSolver.MaxInheritedSpeed;
                    rt.AnimVelocities[p] = v;
                }

                // Compute Hips-local animated offsets for active-ragdoll muscle pull.
                var animHipsPos = rt.CurAnimPositions[rt.Rig.HipsParticleIndex];
                var animHipsRot = RagdollSolver.ComputeCoreFrame(
                    animHipsPos,
                    rt.CurAnimPositions[rt.Rig.TorsoUpParticleIndex],
                    rt.Rig.LeftHipParticleIndex >= 0 ? rt.CurAnimPositions[rt.Rig.LeftHipParticleIndex] : animHipsPos - Vector3.UnitX,
                    rt.Rig.RightHipParticleIndex >= 0 ? rt.CurAnimPositions[rt.Rig.RightHipParticleIndex] : animHipsPos + Vector3.UnitX,
                    rt.Rig.TriggerHipsFrame);
                var invAnimHipsRot = Quaternion.Conjugate(animHipsRot);
                for (var p = 0; p < rt.Rig.Particles.Count; p++)
                    rt.AnimLocalOffsets[p] = Vector3.Transform(rt.CurAnimPositions[p] - animHipsPos, invAnimHipsRot);

                CheckExplicitRagdollSpanActivation(rt, sampleTime, duration, frameDt, isFrameZero: false);
            }

            // 2. Coupled XPBD sub-steps across all actors simultaneously.
            for (var sub = 0; sub < subSteps; sub++)
            {
                var subFraction = (sub + 1) / (float)subSteps;
                var subTime = prevFrameTime + ((sampleTime - prevFrameTime) * subFraction);

                // 2a. Advance state timers & predict particle positions per actor.
                for (var a = 0; a < runtimes.Count; a++)
                {
                    var rt = runtimes[a];
                    AdvanceActorStateAndPredict(rt, subTime, subDt, subFraction, duration);
                    rt.UpdateWorldBounds();
                }

                // 2b. Multi-character capsule-vs-capsule contact detection & impulse transfer.
                if (runtimes.Count >= 2)
                {
                    DetectAndApplyInterCharacterContacts(
                        runtimes,
                        safeSyncGroups,
                        subTime,
                        impactEvents,
                        lastEventTimeByKey);
                }

                // 2c. Iterative coupled XPBD constraint projection (internal constraints + world + inter-character separation).
                for (var iter = 0; iter < RagdollSolver.ConstraintIterations; iter++)
                {
                    if (runtimes.Count >= 2)
                        ProjectInterCharacterCapsuleSeparation(runtimes, safeSyncGroups, subTime);

                    for (var a = 0; a < runtimes.Count; a++)
                    {
                        var rt = runtimes[a];
                        if (!rt.IsDynamic)
                            continue;

                        var (collideFloor, floorHeight, propBoxes, useScenery, selfCol) = rt.GetCollisionSettings(colliders);
                        RagdollSolver.ProjectRigConstraintsAndWorld(
                            rt.Rig,
                            collideFloor,
                            floorHeight,
                            propBoxes,
                            useScenery ? sceneryGrid : null,
                            selfCol);
                    }
                }

                // 2d. Finalize velocities for dynamic actors.
                for (var a = 0; a < runtimes.Count; a++)
                {
                    var rt = runtimes[a];
                    if (!rt.IsDynamic)
                        continue;

                    var (friction, bounciness) = rt.GetSurfaceProperties();
                    RagdollSolver.FinalizeRigVelocities(rt.Rig, subDt, friction, bounciness);
                }
            }

            // 3. Reconstruct skeleton poses & record into each actor's BakedBonePoseCache + blend weight.
            for (var a = 0; a < runtimes.Count; a++)
            {
                var rt = runtimes[a];
                var weight = rt.ComputeOutputBlendWeight(sampleTime, duration);
                rt.FrameWeights[frame] = weight;
                if (weight > 1e-4f)
                {
                    rt.HasAnyDynamicFrame = true;
                    RagdollSolver.ReconstructSkeletonPoseFromParticles(rt.Rig, rt.Skeleton);
                }

                RagdollSolver.RecordCurrentPoseToCache(rt.Rig, rt.Skeleton, rt.Builder, frame);
            }
        }

        var tracks = new Dictionary<string, CoupledCharacterBakedTrack>(StringComparer.Ordinal);
        for (var a = 0; a < runtimes.Count; a++)
        {
            var rt = runtimes[a];
            if (!rt.HasAnyDynamicFrame)
                continue;

            tracks[rt.TrackId] = new CoupledCharacterBakedTrack(rt.Builder.Build(), rt.FrameWeights);
        }

        impactEvents.Sort((x, y) =>
        {
            var cmp = x.TimeSeconds.CompareTo(y.TimeSeconds);
            if (cmp != 0)
                return cmp;
            cmp = string.CompareOrdinal(x.ReceiverTrackId, y.ReceiverTrackId);
            return cmp != 0 ? cmp : string.CompareOrdinal(x.StrikerTrackId, y.StrikerTrackId);
        });

        return new CoupledCharacterBakeResult(cacheKey, tracks, impactEvents);
    }

    private static void CheckExplicitRagdollSpanActivation(
        ActorRuntime rt,
        float sampleTime,
        float totalDuration,
        float frameDt,
        bool isFrameZero)
    {
        if (rt.OrderedSpans.Length == 0)
            return;

        CharacterRagdollSpan? activeSpan = null;
        var activeWeight = 0f;
        for (var i = 0; i < rt.OrderedSpans.Length; i++)
        {
            var span = rt.OrderedSpans[i];
            var endTime = span.GetEffectiveEndTime(totalDuration);
            if (sampleTime < span.StartTime - 1e-5f || sampleTime > endTime + 1e-5f)
                continue;

            var w = RagdollSpanEvaluator.EvaluateSpanBlendWeight(span, sampleTime, endTime);
            if (w > 1e-4f)
            {
                activeSpan = span;
                activeWeight = w;
            }
        }

        if (activeSpan is not null)
        {
            var isNewSpan = rt.ActiveExplicitSpan is null ||
                            !string.Equals(rt.ActiveExplicitSpan.SpanId, activeSpan.SpanId, StringComparison.Ordinal);

            if (isNewSpan)
            {
                rt.ActiveExplicitSpan = activeSpan;
                rt.ExplicitSpanBlendWeight = activeWeight;
                var wasKinematic = !rt.IsDynamic;
                rt.State = ActorSimState.ExplicitRagdoll;

                var inheritScale = Math.Clamp(activeSpan.InheritVelocityScale, 0f, 3f);
                var impulse = new Vector3(
                    activeSpan.ImpulseVelocity.X,
                    activeSpan.ImpulseVelocity.Y,
                    activeSpan.ImpulseVelocity.Z);

                for (var p = 0; p < rt.Rig.Particles.Count; p++)
                {
                    var particle = rt.Rig.Particles[p];
                    if (wasKinematic)
                    {
                        particle.Position = rt.CurAnimPositions[p];
                        particle.PrevPosition = rt.CurAnimPositions[p];
                        particle.Velocity = isFrameZero ? Vector3.Zero : rt.AnimVelocities[p] * inheritScale;
                    }

                    if (impulse.LengthSquared() > 1e-6f)
                    {
                        var w = RagdollSolver.ComputeImpulseWeight(particle.Role, activeSpan.ImpulseTarget);
                        if (w > 0f)
                            particle.Velocity += impulse * w;
                    }
                }
            }
            else
            {
                rt.ExplicitSpanBlendWeight = activeWeight;
                rt.State = ActorSimState.ExplicitRagdoll;
            }
        }
        else if (rt.State == ActorSimState.ExplicitRagdoll)
        {
            rt.ActiveExplicitSpan = null;
            rt.ExplicitSpanBlendWeight = 0f;
            rt.State = ActorSimState.Kinematic;
            for (var p = 0; p < rt.Rig.Particles.Count; p++)
            {
                rt.Rig.Particles[p].Position = rt.CurAnimPositions[p];
                rt.Rig.Particles[p].PrevPosition = rt.CurAnimPositions[p];
                rt.Rig.Particles[p].Velocity = rt.AnimVelocities[p];
            }
        }
    }

    private static void AdvanceActorStateAndPredict(
        ActorRuntime rt,
        float subTime,
        float dt,
        float subFraction,
        float totalDuration)
    {
        var particles = rt.Rig.Particles;
        var count = particles.Count;

        // Interpolated animated world target for this sub-step.
        for (var i = 0; i < count; i++)
            rt.SubAnimPositions[i] = Vector3.Lerp(rt.PrevAnimPositions[i], rt.CurAnimPositions[i], subFraction);

        // Transition timed contact states back to Kinematic once recovery finishes.
        if (rt.State == ActorSimState.Bump)
        {
            var elapsed = subTime - rt.StateStartTime;
            var bumpRecovery = MathF.Max(0.18f, rt.ContactSettings.RecoverySeconds * 0.55f);
            if (elapsed >= bumpRecovery)
                rt.State = ActorSimState.Kinematic;
        }
        else if (rt.State == ActorSimState.ActiveRecoil)
        {
            var elapsed = subTime - rt.StateStartTime;
            var recovery = MathF.Max(0.20f, rt.ContactSettings.RecoverySeconds);
            if (elapsed >= recovery)
                rt.State = ActorSimState.Kinematic;
        }
        else if (rt.State == ActorSimState.ContactKnockdown && !rt.ContactSettings.HoldKnockdownUntilEnd)
        {
            var elapsed = subTime - rt.StateStartTime;
            var totalKd = MathF.Max(0.3f, rt.ContactSettings.KnockdownDurationSeconds) +
                          MathF.Max(0.15f, rt.ContactSettings.RecoverySeconds);
            if (elapsed >= totalKd)
                rt.State = ActorSimState.Kinematic;
        }

        if (rt.State == ActorSimState.Kinematic)
        {
            for (var i = 0; i < count; i++)
            {
                var p = particles[i];
                p.PrevPosition = p.Position;
                p.Position = rt.SubAnimPositions[i];
                p.Velocity = rt.AnimVelocities[i];
                p.ContactNormal = Vector3.Zero;
                p.HadContact = false;
            }

            return;
        }

        var isFullRagdoll = rt.State is ActorSimState.ContactKnockdown or ActorSimState.ExplicitRagdoll;
        var gravityScale = rt.State == ActorSimState.ExplicitRagdoll && rt.ActiveExplicitSpan is not null
            ? Math.Clamp(rt.ActiveExplicitSpan.GravityScale, 0f, 4f)
            : (isFullRagdoll ? 1.0f : 0.15f);
        var damping = rt.State == ActorSimState.ExplicitRagdoll && rt.ActiveExplicitSpan is not null
            ? Math.Clamp(rt.ActiveExplicitSpan.Damping, 0f, 5f)
            : (isFullRagdoll ? 0.25f : 2.2f);
        var gravity = new Vector3(0f, -RagdollSolver.StandardGravity * gravityScale, 0f);
        var dampFactor = MathF.Exp(-damping * dt);

        // 1. Predict particle positions.
        for (var i = 0; i < count; i++)
        {
            var p = particles[i];
            p.PrevPosition = p.Position;
            p.Velocity = (p.Velocity + (gravity * dt)) * dampFactor;
            p.Position += p.Velocity * dt;
            p.ContactNormal = Vector3.Zero;
            p.HadContact = false;
        }

        // 2. Apply active-ragdoll muscle pull according to current reaction tier.
        if (rt.State == ActorSimState.ExplicitRagdoll && rt.ActiveExplicitSpan is { MuscleStiffness: > 1e-4f } span)
        {
            ApplyHipsFrameMusclePull(rt, Math.Clamp(span.MuscleStiffness, 0f, 1f), dt);
        }
        else if (rt.State == ActorSimState.Bump)
        {
            // Soft bump: critically damped world-space return to animation (moving PrevPosition together
            // prevents XPBD velocity derivation from turning recovery pull into an artificial rebound spike).
            var pull = Math.Clamp(16f * dt, 0f, 0.45f);
            for (var i = 0; i < count; i++)
            {
                var p = particles[i];
                var delta = (rt.SubAnimPositions[i] - p.Position) * pull;
                p.Position += delta;
                p.PrevPosition += delta * 0.88f;
            }
        }
        else if (rt.State == ActorSimState.ActiveRecoil)
        {
            // Localized active-ragdoll recoil: struck region stays loose to absorb impact & snap back,
            // while non-struck regions and feet stay anchored to the animated world pose.
            var recovery = MathF.Max(0.20f, rt.ContactSettings.RecoverySeconds);
            var progress = Math.Clamp((subTime - rt.StateStartTime) / recovery, 0f, 1f);
            var baseStiffness = Math.Clamp(rt.ContactSettings.RecoilMuscleStiffness, 0.05f, 1f);

            // As recovery progresses from 0 -> 1, muscle pull ramps up smoothly toward the animated world pose.
            var recoveryRamp = 0.25f + (0.75f * progress * progress);

            for (var i = 0; i < count; i++)
            {
                var p = particles[i];
                var regionLooseFactor = ComputeRegionLooseness(p.Region, rt.RecoilRegion);
                // Feet stay strongly planted during upper-body hits so character leans/flinches without floating.
                var isLowerExtremity = p.Region is ContactBodyRegion.LeftLeg or ContactBodyRegion.RightLeg &&
                                       rt.RecoilRegion is ContactBodyRegion.Head or ContactBodyRegion.Torso or ContactBodyRegion.LeftArm or ContactBodyRegion.RightArm;
                var effectivePullRate = isLowerExtremity
                    ? 24f
                    : (5f + (18f * baseStiffness * (1f - (0.72f * regionLooseFactor)))) * recoveryRamp;
                var pullAlpha = Math.Clamp(effectivePullRate * dt, 0f, 0.55f);
                var delta = (rt.SubAnimPositions[i] - p.Position) * pullAlpha;
                p.Position += delta;
                p.PrevPosition += delta * 0.85f;
            }
        }
    }

    private static void ApplyHipsFrameMusclePull(ActorRuntime rt, float muscleStiffness, float dt)
    {
        var particles = rt.Rig.Particles;
        var curHipsPos = particles[rt.Rig.HipsParticleIndex].Position;
        var curHipsFrame = RagdollSolver.ComputeCoreFrame(
            curHipsPos,
            particles[rt.Rig.TorsoUpParticleIndex].Position,
            rt.Rig.LeftHipParticleIndex >= 0 ? particles[rt.Rig.LeftHipParticleIndex].Position : curHipsPos - Vector3.UnitX,
            rt.Rig.RightHipParticleIndex >= 0 ? particles[rt.Rig.RightHipParticleIndex].Position : curHipsPos + Vector3.UnitX,
            rt.Rig.TriggerHipsFrame);

        var braceBlend = Math.Clamp(muscleStiffness * 0.25f, 0f, 0.25f);
        var targetFrame = Quaternion.Normalize(Quaternion.Slerp(curHipsFrame, rt.Rig.TriggerHipsFrame, braceBlend));
        var pullAlpha = Math.Clamp(muscleStiffness * muscleStiffness * 18f * dt, 0f, 0.45f);
        for (var i = 0; i < particles.Count; i++)
        {
            if (i == rt.Rig.HipsParticleIndex)
                continue;

            var targetWorld = curHipsPos + Vector3.Transform(rt.AnimLocalOffsets[i], targetFrame);
            particles[i].Position = Vector3.Lerp(particles[i].Position, targetWorld, pullAlpha);
        }
    }

    private static void DetectAndApplyInterCharacterContacts(
        List<ActorRuntime> runtimes,
        IReadOnlyList<MultiCharacterSyncGroup> syncGroups,
        float subTime,
        List<ContactImpactEvent> impactEvents,
        Dictionary<(string Striker, string Receiver, ContactBodyRegion Region), (float Time, int Index)> lastEventTimeByKey)
    {
        for (var i = 0; i < runtimes.Count; i++)
        {
            var actorA = runtimes[i];
            for (var j = i + 1; j < runtimes.Count; j++)
            {
                var actorB = runtimes[j];

                // At least one actor must participate via ContactPhysics or active Ragdoll.
                var canInteract = actorA.ContactSettings.Enabled || actorB.ContactSettings.Enabled ||
                                  actorA.IsDynamic || actorB.IsDynamic;
                if (!canInteract)
                    continue;

                if (ShouldIgnoreSyncedPair(actorA, actorB, syncGroups, subTime))
                    continue;

                // Broadphase world AABB reject.
                if (actorA.BoundsMax.X < actorB.BoundsMin.X || actorA.BoundsMin.X > actorB.BoundsMax.X ||
                    actorA.BoundsMax.Y < actorB.BoundsMin.Y || actorA.BoundsMin.Y > actorB.BoundsMax.Y ||
                    actorA.BoundsMax.Z < actorB.BoundsMin.Z || actorA.BoundsMin.Z > actorB.BoundsMax.Z)
                {
                    continue;
                }

                // Find the strongest overlapping capsule pair between actor A and actor B in this sub-step.
                var foundHit = false;
                var bestScore = -1f;
                var bestCapA = default(RagdollSolver.ContactCapsule);
                var bestCapB = default(RagdollSolver.ContactCapsule);
                var bestPoint = Vector3.Zero;
                var bestNormalAtoB = Vector3.UnitX;
                var bestDepth = 0f;
                var bestClosingSpeed = 0f;
                var bestSpeedA = 0f;
                var bestSpeedB = 0f;
                var bestVelA = Vector3.Zero;
                var bestVelB = Vector3.Zero;

                var capsA = actorA.Rig.ContactCapsules;
                var capsB = actorB.Rig.ContactCapsules;
                var partA = actorA.Rig.Particles;
                var partB = actorB.Rig.Particles;

                for (var ca = 0; ca < capsA.Count; ca++)
                {
                    var capA = capsA[ca];
                    var a0 = partA[capA.IndexA].Position;
                    var a1 = partA[capA.IndexB].Position;

                    for (var cb = 0; cb < capsB.Count; cb++)
                    {
                        var capB = capsB[cb];
                        var b0 = partB[capB.IndexA].Position;
                        var b1 = partB[capB.IndexB].Position;

                        var distSq = ClosestPointsBetweenSegments(a0, a1, b0, b1, out var s, out var t, out var pA, out var pB);
                        var radiusSum = capA.Radius + capB.Radius;
                        if (distSq >= radiusSum * radiusSum)
                            continue;

                        var dist = MathF.Sqrt(MathF.Max(0f, distSq));
                        var depth = radiusSum - dist;
                        if (depth < MinimumBumpPenetration)
                            continue;

                        // Use true incoming velocities (authored AnimVelocities for kinematic/recovering characters,
                        // simulated particle velocities for free-falling ragdolls) so XPBD pushout/spring-back
                        // recovery never fabricates phantom high-speed collisions.
                        var useSimVelA = actorA.State is ActorSimState.ContactKnockdown or ActorSimState.ExplicitRagdoll;
                        var useSimVelB = actorB.State is ActorSimState.ContactKnockdown or ActorSimState.ExplicitRagdoll;
                        var vA = useSimVelA
                            ? Vector3.Lerp(partA[capA.IndexA].Velocity, partA[capA.IndexB].Velocity, s)
                            : Vector3.Lerp(actorA.AnimVelocities[capA.IndexA], actorA.AnimVelocities[capA.IndexB], s);
                        var vB = useSimVelB
                            ? Vector3.Lerp(partB[capB.IndexA].Velocity, partB[capB.IndexB].Velocity, t)
                            : Vector3.Lerp(actorB.AnimVelocities[capB.IndexA], actorB.AnimVelocities[capB.IndexB], t);
                        var relVel = vA - vB;

                        Vector3 normalAtoB;
                        if (dist > 1e-5f)
                        {
                            normalAtoB = (pB - pA) / dist;
                        }
                        else if (relVel.LengthSquared() > 1e-6f)
                        {
                            normalAtoB = Vector3.Normalize(relVel);
                        }
                        else
                        {
                            var hipsDiff = partB[actorB.Rig.HipsParticleIndex].Position - partA[actorA.Rig.HipsParticleIndex].Position;
                            normalAtoB = hipsDiff.LengthSquared() > 1e-6f ? Vector3.Normalize(hipsDiff) : Vector3.UnitX;
                        }

                        var closingSpeed = MathF.Max(0f, Vector3.Dot(relVel, normalAtoB));
                        // Prioritize high-speed limb strikes over incidental low-speed overlaps.
                        var strikeBonus = (capA.IsStrikeExtremity || capB.IsStrikeExtremity) ? 0.35f : 0f;
                        var score = closingSpeed + (depth * 4.0f) + strikeBonus;
                        if (score > bestScore)
                        {
                            foundHit = true;
                            bestScore = score;
                            bestCapA = capA;
                            bestCapB = capB;
                            bestPoint = (pA + pB) * 0.5f;
                            bestNormalAtoB = normalAtoB;
                            bestDepth = depth;
                            bestClosingSpeed = closingSpeed;
                            bestVelA = vA;
                            bestVelB = vB;
                            bestSpeedA = vA.Length();
                            bestSpeedB = vB.Length();
                        }
                    }
                }

                if (!foundHit)
                    continue;

                // Evaluate directional impulse transfer A -> B (when A is striking or moving into B)
                // and B -> A (when B is striking or moving into A).
                var aIntoB = MathF.Max(0f, Vector3.Dot(bestVelA, bestNormalAtoB));
                var bIntoA = MathF.Max(0f, Vector3.Dot(bestVelB, -bestNormalAtoB));

                var aCanDriveB = actorB.CanReactToContacts && (aIntoB >= bIntoA * 0.35f || bestDepth >= MinimumBumpPenetration);
                var bCanDriveA = actorA.CanReactToContacts && (bIntoA >= aIntoB * 0.35f || bestDepth >= MinimumBumpPenetration);

                if (aCanDriveB)
                {
                    ApplyDirectionalImpact(
                        striker: actorA,
                        receiver: actorB,
                        receiverRegion: bestCapB.Region,
                        impactNormalToReceiver: bestNormalAtoB,
                        closingSpeed: bestClosingSpeed,
                        penetrationDepth: bestDepth,
                        contactPoint: bestPoint,
                        subTime: subTime,
                        impactEvents: impactEvents,
                        lastEventTimeByKey: lastEventTimeByKey);
                }

                if (bCanDriveA)
                {
                    ApplyDirectionalImpact(
                        striker: actorB,
                        receiver: actorA,
                        receiverRegion: bestCapA.Region,
                        impactNormalToReceiver: -bestNormalAtoB,
                        closingSpeed: bestClosingSpeed,
                        penetrationDepth: bestDepth,
                        contactPoint: bestPoint,
                        subTime: subTime,
                        impactEvents: impactEvents,
                        lastEventTimeByKey: lastEventTimeByKey);
                }
            }
        }
    }

    private static void ApplyDirectionalImpact(
        ActorRuntime striker,
        ActorRuntime receiver,
        ContactBodyRegion receiverRegion,
        Vector3 impactNormalToReceiver,
        float closingSpeed,
        float penetrationDepth,
        Vector3 contactPoint,
        float subTime,
        List<ContactImpactEvent> impactEvents,
        Dictionary<(string Striker, string Receiver, ContactBodyRegion Region), (float Time, int Index)> lastEventTimeByKey)
    {
        var rCfg = receiver.ContactSettings;
        var sCfg = striker.ContactSettings;

        // If receiver is in ExplicitRagdoll, still transfer kinetic strike velocity into its ragdoll body!
        if (receiver.State == ActorSimState.ExplicitRagdoll)
        {
            if (closingSpeed > 0.4f)
            {
                var massRatio = sCfg.MassKg / MathF.Max(1f, sCfg.MassKg + rCfg.MassKg);
                var kickMag = MathF.Min(10f, closingSpeed * massRatio * sCfg.ImpactMultiplier * 0.85f);
                ApplyRegionVelocityImpulse(receiver.Rig, receiverRegion, impactNormalToReceiver * kickMag, localizedFocus: 0.65f);
            }

            return;
        }

        if (!rCfg.Enabled || rCfg.ReactionMode == ContactPhysicsReactionMode.KinematicOnly)
            return;

        var massFactor = sCfg.MassKg / MathF.Max(1f, sCfg.MassKg + rCfg.MassKg);
        var impactMult = Math.Clamp(sCfg.ImpactMultiplier, 0.1f, 5.0f);
        var effectiveDeltaV = closingSpeed * massFactor * impactMult * 1.45f;

        // If receiver is already knocked down, transfer additional shove impulse cleanly without re-triggering.
        if (receiver.State == ActorSimState.ContactKnockdown)
        {
            if (closingSpeed > 0.5f)
            {
                var shove = impactNormalToReceiver * MathF.Min(8f, effectiveDeltaV * 0.55f);
                ApplyRegionVelocityImpulse(receiver.Rig, receiverRegion, shove, localizedFocus: 0.60f);
            }

            return;
        }

        // Determine reaction tier from closingSpeed & effectiveDeltaV.
        ContactReactionKind reaction;
        var hitsRecoilSpeed = closingSpeed >= rCfg.RecoilSpeedThreshold;
        var hitsKnockdown = rCfg.ReactionMode switch
        {
            ContactPhysicsReactionMode.FullRagdollOnImpact => hitsRecoilSpeed,
            ContactPhysicsReactionMode.ThreeTier => hitsRecoilSpeed && effectiveDeltaV >= rCfg.KnockdownImpulseThreshold,
            _ => false
        };

        if (hitsKnockdown)
            reaction = ContactReactionKind.Knockdown;
        else if (hitsRecoilSpeed)
            reaction = ContactReactionKind.ActiveRecoil;
        else
            reaction = ContactReactionKind.Bump;

        // Cooldown guard per pair+region so multi-substep overlap during one strike doesn't exponentially stack velocity.
        var pairKey = (striker.TrackId, receiver.TrackId, receiverRegion);
        var isInImpulseCooldown = receiver.LastImpulseTimeByStriker.TryGetValue(striker.TrackId, out var lastHitTime) &&
                                  (subTime - lastHitTime) < 0.14f;

        var wasKinematic = receiver.State == ActorSimState.Kinematic;

        if (reaction == ContactReactionKind.Knockdown)
        {
            receiver.State = ActorSimState.ContactKnockdown;
            receiver.StateStartTime = subTime;
            receiver.RecoilRegion = receiverRegion;
            receiver.LastImpulseTimeByStriker[striker.TrackId] = subTime;

            if (wasKinematic)
            {
                for (var p = 0; p < receiver.Rig.Particles.Count; p++)
                {
                    receiver.Rig.Particles[p].Position = receiver.SubAnimPositions[p];
                    receiver.Rig.Particles[p].PrevPosition = receiver.SubAnimPositions[p];
                    receiver.Rig.Particles[p].Velocity = receiver.AnimVelocities[p];
                }
            }

            // Directional knockback with subtle upward lift so strong strikes tumble naturally rather than snagging on floor friction.
            var liftDir = Vector3.Normalize(impactNormalToReceiver + new Vector3(0f, 0.22f, 0f));
            var knockbackVel = liftDir * MathF.Min(14.0f, MathF.Max(2.2f, effectiveDeltaV * 1.15f));
            ApplyRegionVelocityImpulse(receiver.Rig, receiverRegion, knockbackVel, localizedFocus: 0.45f);

            RecordImpactEvent(
                impactEvents,
                lastEventTimeByKey,
                pairKey,
                subTime,
                striker.TrackId,
                receiver.TrackId,
                receiverRegion,
                ContactReactionKind.Knockdown,
                closingSpeed,
                effectiveDeltaV,
                contactPoint,
                impactNormalToReceiver);
        }
        else if (reaction == ContactReactionKind.ActiveRecoil)
        {
            var canApplyKick = !isInImpulseCooldown || receiver.State != ActorSimState.ActiveRecoil;
            receiver.State = ActorSimState.ActiveRecoil;
            if (canApplyKick)
            {
                receiver.StateStartTime = subTime;
                receiver.RecoilRegion = receiverRegion;
                receiver.LastImpulseTimeByStriker[striker.TrackId] = subTime;

                if (wasKinematic)
                {
                    for (var p = 0; p < receiver.Rig.Particles.Count; p++)
                    {
                        receiver.Rig.Particles[p].Position = receiver.SubAnimPositions[p];
                        receiver.Rig.Particles[p].PrevPosition = receiver.SubAnimPositions[p];
                        receiver.Rig.Particles[p].Velocity = receiver.AnimVelocities[p];
                    }
                }

                var recoilVel = impactNormalToReceiver * MathF.Min(8.5f, MathF.Max(1.2f, effectiveDeltaV * 1.25f));
                ApplyRegionVelocityImpulse(receiver.Rig, receiverRegion, recoilVel, localizedFocus: 0.85f);

                RecordImpactEvent(
                    impactEvents,
                    lastEventTimeByKey,
                    pairKey,
                    subTime,
                    striker.TrackId,
                    receiver.TrackId,
                    receiverRegion,
                    ContactReactionKind.ActiveRecoil,
                    closingSpeed,
                    effectiveDeltaV,
                    contactPoint,
                    impactNormalToReceiver);
            }
        }
        else
        {
            // Soft bump / collision avoidance (do not downgrade an active recoil to a bump).
            if (receiver.State == ActorSimState.Kinematic)
            {
                receiver.State = ActorSimState.Bump;
                receiver.StateStartTime = subTime;
                receiver.RecoilRegion = receiverRegion;

                for (var p = 0; p < receiver.Rig.Particles.Count; p++)
                {
                    receiver.Rig.Particles[p].Position = receiver.SubAnimPositions[p];
                    receiver.Rig.Particles[p].PrevPosition = receiver.SubAnimPositions[p];
                    receiver.Rig.Particles[p].Velocity = receiver.AnimVelocities[p];
                }
            }
            else if (receiver.State == ActorSimState.Bump)
            {
                receiver.StateStartTime = subTime;
            }

            var bumpPushVel = impactNormalToReceiver * MathF.Min(2.0f, (penetrationDepth * 8.0f) + (effectiveDeltaV * 0.45f));
            ApplyRegionVelocityImpulse(receiver.Rig, receiverRegion, bumpPushVel, localizedFocus: 0.75f);

            RecordImpactEvent(
                impactEvents,
                lastEventTimeByKey,
                pairKey,
                subTime,
                striker.TrackId,
                receiver.TrackId,
                receiverRegion,
                ContactReactionKind.Bump,
                closingSpeed,
                effectiveDeltaV,
                contactPoint,
                impactNormalToReceiver);
        }
    }

    private static void ProjectInterCharacterCapsuleSeparation(
        List<ActorRuntime> runtimes,
        IReadOnlyList<MultiCharacterSyncGroup> syncGroups,
        float subTime)
    {
        for (var i = 0; i < runtimes.Count; i++)
        {
            var actorA = runtimes[i];
            for (var j = i + 1; j < runtimes.Count; j++)
            {
                var actorB = runtimes[j];
                if (!actorA.IsDynamic && !actorB.IsDynamic)
                    continue;

                if (ShouldIgnoreSyncedPair(actorA, actorB, syncGroups, subTime))
                    continue;

                if (actorA.BoundsMax.X < actorB.BoundsMin.X || actorA.BoundsMin.X > actorB.BoundsMax.X ||
                    actorA.BoundsMax.Y < actorB.BoundsMin.Y || actorA.BoundsMin.Y > actorB.BoundsMax.Y ||
                    actorA.BoundsMax.Z < actorB.BoundsMin.Z || actorA.BoundsMin.Z > actorB.BoundsMax.Z)
                {
                    continue;
                }

                var capsA = actorA.Rig.ContactCapsules;
                var capsB = actorB.Rig.ContactCapsules;
                var partA = actorA.Rig.Particles;
                var partB = actorB.Rig.Particles;

                var moveA = actorA.IsDynamic;
                var moveB = actorB.IsDynamic;

                for (var ca = 0; ca < capsA.Count; ca++)
                {
                    var capA = capsA[ca];
                    var a0 = partA[capA.IndexA];
                    var a1 = partA[capA.IndexB];

                    for (var cb = 0; cb < capsB.Count; cb++)
                    {
                        var capB = capsB[cb];
                        var b0 = partB[capB.IndexA];
                        var b1 = partB[capB.IndexB];

                        var distSq = ClosestPointsBetweenSegments(
                            a0.Position, a1.Position,
                            b0.Position, b1.Position,
                            out var s, out var t,
                            out var pA, out var pB);

                        var minDist = (capA.Radius + capB.Radius) * 0.92f;
                        if (distSq >= minDist * minDist || distSq < 1e-10f)
                            continue;

                        var dist = MathF.Sqrt(distSq);
                        var normal = (pB - pA) / dist;
                        var depth = (minDist - dist) * 0.65f;

                        var wA = moveA ? ((a0.InverseMass * (1f - s)) + (a1.InverseMass * s)) : 0f;
                        var wB = moveB ? ((b0.InverseMass * (1f - t)) + (b1.InverseMass * t)) : 0f;
                        var wSum = wA + wB;
                        if (wSum <= 1e-7f)
                            continue;

                        var push = normal * depth;
                        if (moveA)
                        {
                            var shareA = wA / wSum;
                            a0.Position -= push * (shareA * (1f - s));
                            a1.Position -= push * (shareA * s);
                            a0.ContactNormal -= normal;
                            a1.ContactNormal -= normal;
                            a0.HadContact = true;
                            a1.HadContact = true;
                        }

                        if (moveB)
                        {
                            var shareB = wB / wSum;
                            b0.Position += push * (shareB * (1f - t));
                            b1.Position += push * (shareB * t);
                            b0.ContactNormal += normal;
                            b1.ContactNormal += normal;
                            b0.HadContact = true;
                            b1.HadContact = true;
                        }
                    }
                }
            }
        }
    }

    private static void ApplyRegionVelocityImpulse(
        RagdollSolver.RuntimeRagdollRig rig,
        ContactBodyRegion targetRegion,
        Vector3 impulseVelocity,
        float localizedFocus)
    {
        var particles = rig.Particles;
        for (var i = 0; i < particles.Count; i++)
        {
            var p = particles[i];
            var looseness = ComputeRegionLooseness(p.Region, targetRegion);
            var weight = ((1f - localizedFocus) * 0.65f) + (localizedFocus * looseness);
            if (weight > 0.02f)
                p.Velocity += impulseVelocity * weight;
        }
    }

    private static float ComputeRegionLooseness(ContactBodyRegion particleRegion, ContactBodyRegion struckRegion)
    {
        if (struckRegion == ContactBodyRegion.FullBody)
            return 1.0f;

        if (particleRegion == struckRegion)
            return 1.0f;

        return struckRegion switch
        {
            ContactBodyRegion.Head => particleRegion switch
            {
                ContactBodyRegion.Torso => 0.45f,
                ContactBodyRegion.LeftArm or ContactBodyRegion.RightArm => 0.20f,
                ContactBodyRegion.Hips => 0.15f,
                _ => 0.05f
            },
            ContactBodyRegion.Torso => particleRegion switch
            {
                ContactBodyRegion.Head => 0.65f,
                ContactBodyRegion.Hips => 0.55f,
                ContactBodyRegion.LeftArm or ContactBodyRegion.RightArm => 0.45f,
                _ => 0.12f
            },
            ContactBodyRegion.Hips => particleRegion switch
            {
                ContactBodyRegion.Torso => 0.60f,
                ContactBodyRegion.LeftLeg or ContactBodyRegion.RightLeg => 0.55f,
                ContactBodyRegion.Head => 0.30f,
                _ => 0.25f
            },
            ContactBodyRegion.LeftArm => particleRegion switch
            {
                ContactBodyRegion.Torso => 0.45f,
                ContactBodyRegion.Head => 0.25f,
                ContactBodyRegion.Hips => 0.18f,
                _ => 0.08f
            },
            ContactBodyRegion.RightArm => particleRegion switch
            {
                ContactBodyRegion.Torso => 0.45f,
                ContactBodyRegion.Head => 0.25f,
                ContactBodyRegion.Hips => 0.18f,
                _ => 0.08f
            },
            ContactBodyRegion.LeftLeg => particleRegion switch
            {
                ContactBodyRegion.Hips => 0.50f,
                ContactBodyRegion.Torso => 0.25f,
                _ => 0.10f
            },
            ContactBodyRegion.RightLeg => particleRegion switch
            {
                ContactBodyRegion.Hips => 0.50f,
                ContactBodyRegion.Torso => 0.25f,
                _ => 0.10f
            },
            _ => 0.5f
        };
    }

    private static bool ShouldIgnoreSyncedPair(
        ActorRuntime actorA,
        ActorRuntime actorB,
        IReadOnlyList<MultiCharacterSyncGroup> syncGroups,
        float timeSeconds)
    {
        if (syncGroups.Count == 0)
            return false;

        if (!actorA.ContactSettings.IgnoreSyncedPartners && !actorB.ContactSettings.IgnoreSyncedPartners)
            return false;

        for (var i = 0; i < syncGroups.Count; i++)
        {
            var sg = syncGroups[i];
            if (timeSeconds < sg.StartTime - 0.15f || timeSeconds > sg.EndTime + 0.15f)
                continue;

            var matches = (string.Equals(sg.LeaderCharacterTrackId, actorA.TrackId, StringComparison.Ordinal) &&
                           string.Equals(sg.FollowerCharacterTrackId, actorB.TrackId, StringComparison.Ordinal)) ||
                          (string.Equals(sg.LeaderCharacterTrackId, actorB.TrackId, StringComparison.Ordinal) &&
                           string.Equals(sg.FollowerCharacterTrackId, actorA.TrackId, StringComparison.Ordinal));
            if (matches)
                return true;
        }

        return false;
    }

    private static void RecordImpactEvent(
        List<ContactImpactEvent> events,
        Dictionary<(string Striker, string Receiver, ContactBodyRegion Region), (float Time, int Index)> lastByKey,
        (string Striker, string Receiver, ContactBodyRegion Region) key,
        float timeSeconds,
        string strikerTrackId,
        string receiverTrackId,
        ContactBodyRegion receiverRegion,
        ContactReactionKind reactionKind,
        float closingSpeed,
        float transferredDeltaV,
        Vector3 contactPoint,
        Vector3 impactDirection)
    {
        var evt = new ContactImpactEvent(
            TimeSeconds: MathF.Round(timeSeconds, 3),
            StrikerTrackId: strikerTrackId,
            ReceiverTrackId: receiverTrackId,
            ReceiverRegion: receiverRegion,
            ReactionKind: reactionKind,
            ClosingSpeedMetersPerSecond: MathF.Round(closingSpeed, 2),
            TransferredDeltaV: MathF.Round(transferredDeltaV, 2),
            WorldContactPoint: new SceneVec3(contactPoint.X, contactPoint.Y, contactPoint.Z),
            ImpactDirection: new SceneVec3(impactDirection.X, impactDirection.Y, impactDirection.Z));

        if (lastByKey.TryGetValue(key, out var prev) && (timeSeconds - prev.Time) < ContactEventDebounceSeconds)
        {
            // Upgrade recorded event if a stronger tier (e.g. Knockdown over Bump/Recoil) occurs within the debounce window.
            if ((int)reactionKind > (int)events[prev.Index].ReactionKind)
            {
                events[prev.Index] = evt;
                lastByKey[key] = (timeSeconds, prev.Index);
            }

            return;
        }

        lastByKey[key] = (timeSeconds, events.Count);
        events.Add(evt);
    }

    /// <summary>
    /// Exact degenerate-safe closest points between two 3D line segments (Ericson, RTCD §5.1.9).
    /// Returns squared distance between the closest points <paramref name="c1"/> and <paramref name="c2"/>.
    /// </summary>
    internal static float ClosestPointsBetweenSegments(
        Vector3 p1,
        Vector3 q1,
        Vector3 p2,
        Vector3 q2,
        out float s,
        out float t,
        out Vector3 c1,
        out Vector3 c2)
    {
        const float eps = 1e-6f;
        var d1 = q1 - p1;
        var d2 = q2 - p2;
        var r = p1 - p2;
        var a = Vector3.Dot(d1, d1);
        var e = Vector3.Dot(d2, d2);
        var f = Vector3.Dot(d2, r);

        if (a <= eps && e <= eps)
        {
            s = t = 0f;
            c1 = p1;
            c2 = p2;
            return Vector3.DistanceSquared(c1, c2);
        }

        if (a <= eps)
        {
            s = 0f;
            t = Math.Clamp(f / e, 0f, 1f);
        }
        else
        {
            var c = Vector3.Dot(d1, r);
            if (e <= eps)
            {
                t = 0f;
                s = Math.Clamp(-c / a, 0f, 1f);
            }
            else
            {
                var b = Vector3.Dot(d1, d2);
                var denom = (a * e) - (b * b);

                s = denom != 0f
                    ? Math.Clamp(((b * f) - (c * e)) / denom, 0f, 1f)
                    : 0f;

                t = ((b * s) + f) / e;
                if (t < 0f)
                {
                    t = 0f;
                    s = Math.Clamp(-c / a, 0f, 1f);
                }
                else if (t > 1f)
                {
                    t = 1f;
                    s = Math.Clamp((b - c) / a, 0f, 1f);
                }
            }
        }

        c1 = p1 + (d1 * s);
        c2 = p2 + (d2 * t);
        return Vector3.DistanceSquared(c1, c2);
    }

    private sealed class ActorRuntime
    {
        public ActorRuntime(
            string trackId,
            CharacterContactPhysicsSettings contactSettings,
            CharacterRagdollSpan[] orderedSpans,
            IRagdollSkeletonAdapter skeleton,
            RagdollSolver.RuntimeRagdollRig rig,
            BakedBonePoseCacheBuilder builder,
            int frameCount)
        {
            TrackId = trackId;
            ContactSettings = contactSettings;
            OrderedSpans = orderedSpans;
            Skeleton = skeleton;
            Rig = rig;
            Builder = builder;
            FrameWeights = new float[frameCount];
            PrevAnimPositions = new Vector3[rig.Particles.Count];
            CurAnimPositions = new Vector3[rig.Particles.Count];
            SubAnimPositions = new Vector3[rig.Particles.Count];
            AnimVelocities = new Vector3[rig.Particles.Count];
            AnimLocalOffsets = new Vector3[rig.Particles.Count];
        }

        public string TrackId { get; }
        public CharacterContactPhysicsSettings ContactSettings { get; }
        public CharacterRagdollSpan[] OrderedSpans { get; }
        public IRagdollSkeletonAdapter Skeleton { get; }
        public RagdollSolver.RuntimeRagdollRig Rig { get; }
        public BakedBonePoseCacheBuilder Builder { get; }
        public float[] FrameWeights { get; }
        public Vector3[] PrevAnimPositions { get; }
        public Vector3[] CurAnimPositions { get; }
        public Vector3[] SubAnimPositions { get; }
        public Vector3[] AnimVelocities { get; }
        public Vector3[] AnimLocalOffsets { get; }

        public ActorSimState State { get; set; } = ActorSimState.Kinematic;
        public float StateStartTime { get; set; }
        public ContactBodyRegion RecoilRegion { get; set; } = ContactBodyRegion.Torso;
        public CharacterRagdollSpan? ActiveExplicitSpan { get; set; }
        public float ExplicitSpanBlendWeight { get; set; }
        public bool HasAnyDynamicFrame { get; set; }
        public Vector3 BoundsMin { get; private set; }
        public Vector3 BoundsMax { get; private set; }
        public Dictionary<string, float> LastImpulseTimeByStriker { get; } = new(StringComparer.Ordinal);

        public bool IsDynamic => State != ActorSimState.Kinematic;

        public bool CanReactToContacts =>
            (ContactSettings.Enabled && ContactSettings.ReactionMode != ContactPhysicsReactionMode.KinematicOnly) ||
            State == ActorSimState.ExplicitRagdoll;

        public void UpdateWorldBounds()
        {
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            var particles = Rig.Particles;
            for (var i = 0; i < particles.Count; i++)
            {
                var p = particles[i].Position;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }

            var pad = new Vector3(BroadphasePadMeters);
            BoundsMin = min - pad;
            BoundsMax = max + pad;
        }

        public (bool CollideFloor, float FloorHeight, IReadOnlyList<RagdollOrientedBoxCollider> PropBoxes, bool UseScenery, bool SelfCollision)
            GetCollisionSettings(RagdollWorldColliderSet colliders)
        {
            if (State == ActorSimState.ExplicitRagdoll && ActiveExplicitSpan is not null)
            {
                return (
                    ActiveExplicitSpan.CollideWithFloor,
                    ActiveExplicitSpan.FloorHeight,
                    ActiveExplicitSpan.CollideWithProps ? colliders.PropBoxes : [],
                    ActiveExplicitSpan.CollideWithScenery,
                    ActiveExplicitSpan.SelfCollision);
            }

            return (
                ContactSettings.CollideWithFloor,
                ContactSettings.FloorHeight,
                ContactSettings.CollideWithProps ? colliders.PropBoxes : [],
                ContactSettings.CollideWithScenery,
                ContactSettings.SelfCollision);
        }

        public (float Friction, float Bounciness) GetSurfaceProperties()
        {
            if (State == ActorSimState.ExplicitRagdoll && ActiveExplicitSpan is not null)
                return (Math.Clamp(ActiveExplicitSpan.Friction, 0f, 1f), Math.Clamp(ActiveExplicitSpan.Bounciness, 0f, 0.95f));

            return (0.72f, 0.12f);
        }

        public float ComputeOutputBlendWeight(float sampleTime, float totalDuration)
        {
            switch (State)
            {
                case ActorSimState.Kinematic:
                    return 0f;

                case ActorSimState.ExplicitRagdoll:
                    return ExplicitSpanBlendWeight;

                case ActorSimState.Bump:
                {
                    var dur = MathF.Max(0.18f, ContactSettings.RecoverySeconds * 0.55f);
                    var elapsed = MathF.Max(0f, sampleTime - StateStartTime);
                    var rem = Math.Clamp(1f - (elapsed / dur), 0f, 1f);
                    return TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, rem);
                }

                case ActorSimState.ActiveRecoil:
                {
                    var dur = MathF.Max(0.20f, ContactSettings.RecoverySeconds);
                    var elapsed = MathF.Max(0f, sampleTime - StateStartTime);
                    var fadeStart = dur * 0.45f;
                    if (elapsed <= fadeStart)
                        return 1f;
                    var rem = Math.Clamp(1f - ((elapsed - fadeStart) / MathF.Max(1e-4f, dur - fadeStart)), 0f, 1f);
                    return TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, rem);
                }

                case ActorSimState.ContactKnockdown:
                {
                    if (ContactSettings.HoldKnockdownUntilEnd)
                        return 1f;

                    var holdDur = MathF.Max(0.3f, ContactSettings.KnockdownDurationSeconds);
                    var recDur = MathF.Max(0.15f, ContactSettings.RecoverySeconds);
                    var elapsed = MathF.Max(0f, sampleTime - StateStartTime);
                    if (elapsed <= holdDur)
                        return 1f;
                    var rem = Math.Clamp(1f - ((elapsed - holdDur) / recDur), 0f, 1f);
                    return TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, rem);
                }

                default:
                    return 0f;
            }
        }
    }
}
