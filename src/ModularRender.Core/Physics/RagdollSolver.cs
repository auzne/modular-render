using System;
using System.Collections.Generic;
using System.Numerics;
using ModularRender.Core.Abstractions;

namespace ModularRender.Core.Physics;

/// <summary>
/// Engine-agnostic skeleton query &amp; pose interface allowing <see cref="RagdollSolver"/>
/// to bake deterministic articulated ragdoll physics both inside Godot 4 (<c>Skeleton3D</c>)
/// and inside pure-C# xUnit tests.
/// </summary>
public interface IRagdollSkeletonAdapter
{
    int BoneCount { get; }
    int FindCanonicalBone(HumanoidBone bone);
    string GetBoneName(int boneIndex);
    int GetBoneParent(int boneIndex);
    Vector3 GetBoneLocalRestPosition(int boneIndex);
    Quaternion GetBoneLocalRestRotation(int boneIndex);
    Vector3 GetBoneLocalPosePosition(int boneIndex);
    Quaternion GetBoneLocalPoseRotation(int boneIndex);
    Vector3 GetBoneWorldPosition(int boneIndex);
    Quaternion GetBoneWorldRotation(int boneIndex);
    Vector3 GetRootWorldPosition();
    Quaternion GetRootWorldRotation();
    float GetWorldScale();
    void SetBoneLocalPose(int boneIndex, Vector3 localPosition, Quaternion localRotation);
}

/// <summary>
/// Pure-C# deterministic XPBD articulated humanoid ragdoll solver supporting inherited bone
/// velocities, optional knockback impulses, anatomical joint constraints, active-ragdoll muscle
/// stiffness, floor/prop/scenery collisions, self-collision, and direct frame baking into
/// <see cref="BakedBonePoseCache"/>.
/// </summary>
public sealed class RagdollSolver
{
    internal const float StandardGravity = 9.81f;
    internal const float MaxInheritedSpeed = 24.0f;
    internal const float SpatialGridCellSize = 0.50f;
    internal const int ConstraintIterations = 6;

    /// <summary>
    /// Deterministically simulates and bakes a single <see cref="CharacterRagdollSpan"/> from
    /// <c>span.StartTime</c> through <paramref name="effectiveEndTime"/> into a reusable
    /// <see cref="BakedBonePoseCache"/> with both local rotations and local positions.
    /// </summary>
    public BakedBonePoseCache? BakeSpan(
        string cacheKey,
        CharacterRagdollSpan span,
        IRagdollSkeletonAdapter skeleton,
        RagdollWorldColliderSet colliders,
        float effectiveEndTime,
        Action<float> poseSkeletonAtTime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        ArgumentNullException.ThrowIfNull(span);
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(colliders);
        ArgumentNullException.ThrowIfNull(poseSkeletonAtTime);

        if (!span.Enabled)
            return null;

        var startTime = MathF.Max(0f, span.StartTime);
        var duration = MathF.Max(0f, effectiveEndTime - startTime);
        var simFps = Math.Clamp(span.SimulationFps, 24, 120);
        var subSteps = Math.Clamp(span.SubSteps, 1, 12);
        var frameDt = 1f / simFps;
        var subDt = frameDt / subSteps;
        var frameCount = Math.Max(2, (int)MathF.Ceiling(duration * simFps) + 1);

        // 1. Sample pre-trigger pose (t_trigger - dt) to capture inherited bone velocities.
        var preSampleDt = MathF.Min(frameDt, 1f / 30f);
        var hasPreSample = startTime > 1e-4f;
        var preTime = MathF.Max(0f, startTime - preSampleDt);
        var actualVelDt = MathF.Max(1e-4f, startTime - preTime);

        // 2. Pose at t_trigger to build the articulated ragdoll rig and capture initial transforms.
        poseSkeletonAtTime(startTime);
        var rig = BuildRig(skeleton);
        if (rig is null || rig.SimulatedBones.Count == 0)
            return null;

        // Capture pre-trigger world positions for velocity inheritance.
        var prePositions = new Vector3[rig.Particles.Count];
        if (hasPreSample && span.InheritVelocityScale > 1e-4f)
        {
            poseSkeletonAtTime(preTime);
            SampleParticlePositionsFromSkeleton(rig, skeleton, prePositions);
            // Restore exact trigger pose
            poseSkeletonAtTime(startTime);
        }
        else
        {
            for (var i = 0; i < rig.Particles.Count; i++)
                prePositions[i] = rig.Particles[i].Position;
        }

        // Initialize particle velocities from inherited motion + optional impulse kick.
        var inheritScale = Math.Clamp(span.InheritVelocityScale, 0f, 3f);
        var impulse = new Vector3(span.ImpulseVelocity.X, span.ImpulseVelocity.Y, span.ImpulseVelocity.Z);

        for (var i = 0; i < rig.Particles.Count; i++)
        {
            var p = rig.Particles[i];
            if (hasPreSample && inheritScale > 1e-4f)
            {
                var vel = ((p.Position - prePositions[i]) / actualVelDt) * inheritScale;
                var speedSq = vel.LengthSquared();
                if (speedSq > MaxInheritedSpeed * MaxInheritedSpeed)
                    vel = Vector3.Normalize(vel) * MaxInheritedSpeed;
                p.Velocity = vel;
            }
            else
            {
                p.Velocity = Vector3.Zero;
            }

            if (impulse.LengthSquared() > 1e-6f)
            {
                var weight = ComputeImpulseWeight(p.Role, span.ImpulseTarget);
                if (weight > 0f)
                    p.Velocity += impulse * weight;
            }
        }

        // Build spatial hash grid for scenery triangles once if scenery collisions are enabled.
        SpatialTriangleGrid? sceneryGrid = null;
        if (span.CollideWithScenery && colliders.SceneryTriangles.Count > 0)
            sceneryGrid = new SpatialTriangleGrid(colliders.SceneryTriangles, SpatialGridCellSize);

        var propBoxes = span.CollideWithProps ? colliders.PropBoxes : [];
        var boneNames = new string[rig.SimulatedBones.Count];
        for (var i = 0; i < rig.SimulatedBones.Count; i++)
            boneNames[i] = rig.SimulatedBones[i].BoneName;

        var builder = new BakedBonePoseCacheBuilder(
            cacheKey,
            simFps,
            startTime,
            frameCount,
            boneNames,
            includePositions: true);

        // Scratch arrays for muscle stiffness target poses (animated offsets in Hips space).
        var useMuscles = span.MuscleStiffness > 1e-4f;
        var animPositions = useMuscles ? new Vector3[rig.Particles.Count] : null;
        var animLocalOffsets = useMuscles ? new Vector3[rig.Particles.Count] : null;

        // Frame 0 = exact trigger pose (zero pop on entry).
        RecordCurrentPoseToCache(rig, skeleton, builder, frameIndex: 0);

        var gravity = new Vector3(0f, -StandardGravity * Math.Clamp(span.GravityScale, 0f, 4f), 0f);
        var damping = Math.Clamp(span.Damping, 0f, 5f);
        var friction = Math.Clamp(span.Friction, 0f, 1f);
        var bounciness = Math.Clamp(span.Bounciness, 0f, 0.95f);
        var muscleStiffness = Math.Clamp(span.MuscleStiffness, 0f, 1f);

        for (var frame = 1; frame < frameCount; frame++)
        {
            var sampleTime = MathF.Min(effectiveEndTime, startTime + (frame * frameDt));

            // Pose the underlying animated skeleton at sampleTime so we have both:
            // (a) optional muscle-stiffness target offsets, and
            // (b) exact animated skelWorld(t) for local-space recording.
            poseSkeletonAtTime(sampleTime);

            if (useMuscles && animPositions is not null && animLocalOffsets is not null)
            {
                SampleParticlePositionsFromSkeleton(rig, skeleton, animPositions);
                var animHipsPos = animPositions[rig.HipsParticleIndex];
                var animHipsRot = ComputeCoreFrame(
                    animPositions[rig.HipsParticleIndex],
                    animPositions[rig.TorsoUpParticleIndex],
                    rig.LeftHipParticleIndex >= 0 ? animPositions[rig.LeftHipParticleIndex] : animHipsPos - Vector3.UnitX,
                    rig.RightHipParticleIndex >= 0 ? animPositions[rig.RightHipParticleIndex] : animHipsPos + Vector3.UnitX,
                    rig.TriggerHipsFrame);
                var invAnimHipsRot = Quaternion.Conjugate(animHipsRot);
                for (var i = 0; i < rig.Particles.Count; i++)
                    animLocalOffsets[i] = Vector3.Transform(animPositions[i] - animHipsPos, invAnimHipsRot);
            }

            // Step XPBD physics sub-steps.
            for (var s = 0; s < subSteps; s++)
            {
                StepSubStep(
                    rig,
                    subDt,
                    gravity,
                    damping,
                    friction,
                    bounciness,
                    muscleStiffness,
                    animLocalOffsets,
                    span.CollideWithFloor,
                    span.FloorHeight,
                    propBoxes,
                    sceneryGrid,
                    span.SelfCollision);
            }

            // Reconstruct bone world rotations from simulated particle positions & write into skeleton local space.
            ReconstructSkeletonPoseFromParticles(rig, skeleton);
            RecordCurrentPoseToCache(rig, skeleton, builder, frame);
        }

        return builder.Build();
    }

    private static void StepSubStep(
        RuntimeRagdollRig rig,
        float dt,
        Vector3 gravity,
        float damping,
        float friction,
        float bounciness,
        float muscleStiffness,
        Vector3[]? animLocalOffsets,
        bool collideFloor,
        float floorHeight,
        IReadOnlyList<RagdollOrientedBoxCollider> propBoxes,
        SpatialTriangleGrid? sceneryGrid,
        bool selfCollision)
    {
        var particles = rig.Particles;
        var count = particles.Count;
        var dampFactor = MathF.Exp(-damping * dt);

        // 1. Predict particle positions (semi-implicit Euler).
        for (var i = 0; i < count; i++)
        {
            var p = particles[i];
            p.PrevPosition = p.Position;
            p.Velocity = (p.Velocity + (gravity * dt)) * dampFactor;
            p.Position += p.Velocity * dt;
            p.ContactNormal = Vector3.Zero;
            p.HadContact = false;
        }

        // 2. Active-ragdoll muscle pull toward animated pose (in ragdoll's current Hips frame).
        if (muscleStiffness > 1e-4f && animLocalOffsets is not null)
        {
            var curHipsPos = particles[rig.HipsParticleIndex].Position;
            var curHipsFrame = ComputeCoreFrame(
                curHipsPos,
                particles[rig.TorsoUpParticleIndex].Position,
                rig.LeftHipParticleIndex >= 0 ? particles[rig.LeftHipParticleIndex].Position : curHipsPos - Vector3.UnitX,
                rig.RightHipParticleIndex >= 0 ? particles[rig.RightHipParticleIndex].Position : curHipsPos + Vector3.UnitX,
                rig.TriggerHipsFrame);

            // Blend current Hips frame partially toward upright trigger frame when muscle tone is high,
            // allowing semi-active ragdolls to brace/stumble while still collapsing under strong impacts.
            var braceBlend = Math.Clamp(muscleStiffness * 0.25f, 0f, 0.25f);
            var targetFrame = Quaternion.Normalize(Quaternion.Slerp(curHipsFrame, rig.TriggerHipsFrame, braceBlend));
            var pullAlpha = Math.Clamp(muscleStiffness * muscleStiffness * 18f * dt, 0f, 0.45f);
            for (var i = 0; i < count; i++)
            {
                if (i == rig.HipsParticleIndex)
                    continue;

                var targetWorld = curHipsPos + Vector3.Transform(animLocalOffsets[i], targetFrame);
                particles[i].Position = Vector3.Lerp(particles[i].Position, targetWorld, pullAlpha);
            }
        }

        // 3. Iterative XPBD constraint & collision projection.
        for (var iter = 0; iter < ConstraintIterations; iter++)
        {
            ProjectRigConstraintsAndWorld(
                rig,
                collideFloor,
                floorHeight,
                propBoxes,
                sceneryGrid,
                selfCollision);
        }

        // 4. Derive post-constraint velocities & apply contact restitution + Coulomb friction.
        FinalizeRigVelocities(rig, dt, friction, bounciness);
    }

    internal static void ProjectRigConstraintsAndWorld(
        RuntimeRagdollRig rig,
        bool collideFloor,
        float floorHeight,
        IReadOnlyList<RagdollOrientedBoxCollider> propBoxes,
        SpatialTriangleGrid? sceneryGrid,
        bool selfCollision)
    {
        var particles = rig.Particles;
        var count = particles.Count;

        // 3a. Distance constraints (exact bone lengths + pelvis/ribcage core structural trusses).
        for (var c = 0; c < rig.DistanceConstraints.Count; c++)
        {
            var dc = rig.DistanceConstraints[c];
            var pA = particles[dc.IndexA];
            var pB = particles[dc.IndexB];

            var delta = pB.Position - pA.Position;
            var dist = delta.Length();
            if (dist < 1e-6f)
                continue;

            float targetDist;
            if (dc.IsRange)
            {
                if (dist >= dc.MinLength && dist <= dc.MaxLength)
                    continue;
                targetDist = dist < dc.MinLength ? dc.MinLength : dc.MaxLength;
            }
            else
            {
                targetDist = dc.RestLength;
            }

            var wSum = pA.InverseMass + pB.InverseMass;
            if (wSum <= 1e-7f)
                continue;

            var corrMag = ((dist - targetDist) / dist) * dc.Stiffness;
            var corr = delta * corrMag;
            pA.Position += corr * (pA.InverseMass / wSum);
            pB.Position -= corr * (pB.InverseMass / wSum);
        }

        // 3b. Anatomical joint angle limits (knees, elbows, spine/neck swing cones).
        ProjectAnatomicalJointLimits(rig);

        // 3c. Self-collision between non-adjacent body parts.
        if (selfCollision)
        {
            for (var s = 0; s < rig.SelfCollisionPairs.Count; s++)
            {
                var (ia, ib) = rig.SelfCollisionPairs[s];
                var pA = particles[ia];
                var pB = particles[ib];
                var diff = pB.Position - pA.Position;
                var minDist = (pA.Radius + pB.Radius) * 0.85f;
                var distSq = diff.LengthSquared();
                if (distSq >= minDist * minDist || distSq < 1e-10f)
                    continue;

                var dist = MathF.Sqrt(distSq);
                var wSum = pA.InverseMass + pB.InverseMass;
                if (wSum <= 1e-7f)
                    continue;

                var push = (diff / dist) * (minDist - dist) * 0.65f;
                pA.Position -= push * (pA.InverseMass / wSum);
                pB.Position += push * (pB.InverseMass / wSum);
            }
        }

        // 3d. World collisions (Floor, Oriented Prop Boxes, Scenery Triangles).
        for (var i = 0; i < count; i++)
        {
            var p = particles[i];

            if (collideFloor)
            {
                var minY = floorHeight + p.Radius;
                if (p.Position.Y < minY)
                {
                    p.Position = new Vector3(p.Position.X, minY, p.Position.Z);
                    p.ContactNormal += Vector3.UnitY;
                    p.HadContact = true;
                }
            }

            if (propBoxes.Count > 0)
                ResolveSpherePropBoxes(p, propBoxes);

            if (sceneryGrid is not null)
                ResolveSphereScenery(p, sceneryGrid);
        }

        // Segment midpoint collision against prop boxes so limbs don't slice through chair/table edges.
        if (propBoxes.Count > 0)
        {
            for (var segIdx = 0; segIdx < rig.LimbSegments.Count; segIdx++)
            {
                var seg = rig.LimbSegments[segIdx];
                var pA = particles[seg.IndexA];
                var pB = particles[seg.IndexB];
                var mid = (pA.Position + pB.Position) * 0.5f;
                var midRadius = MathF.Min(pA.Radius, pB.Radius) * 0.90f;

                for (var b = 0; b < propBoxes.Count; b++)
                {
                    if (TryPushSphereOutOfBox(mid, midRadius, propBoxes[b], out var push, out var normal))
                    {
                        var wSum = pA.InverseMass + pB.InverseMass;
                        if (wSum > 1e-7f)
                        {
                            pA.Position += push * 0.5f;
                            pB.Position += push * 0.5f;
                            pA.ContactNormal += normal;
                            pB.ContactNormal += normal;
                            pA.HadContact = true;
                            pB.HadContact = true;
                        }
                    }
                }
            }
        }
    }

    internal static void FinalizeRigVelocities(
        RuntimeRagdollRig rig,
        float dt,
        float friction,
        float bounciness)
    {
        var particles = rig.Particles;
        var count = particles.Count;
        var invDt = 1f / dt;
        for (var i = 0; i < count; i++)
        {
            var p = particles[i];
            var preVel = p.Velocity;
            var newVel = (p.Position - p.PrevPosition) * invDt;

            if (p.HadContact && p.ContactNormal.LengthSquared() > 1e-8f)
            {
                var n = Vector3.Normalize(p.ContactNormal);
                var preVn = Vector3.Dot(preVel, n);
                var curVn = Vector3.Dot(newVel, n);
                var tangent = newVel - (n * curVn);
                var tanSpeed = tangent.Length();

                // Never convert XPBD penetration pushout into artificial upward launch velocity:
                // only bounce on genuine downward impact speed, otherwise clamp normal velocity to 0.
                var bounceVn = preVn < -0.65f ? MathF.Min(-preVn * bounciness, 2.5f) : 0f;

                // Time-step-independent Coulomb tangential damping.
                var frictionDecay = MathF.Exp(-friction * 8.5f * dt);
                var dampedTangent = tanSpeed > 0.02f ? tangent * frictionDecay : Vector3.Zero;

                newVel = (n * bounceVn) + dampedTangent;
            }

            // Clamp maximum velocity to prevent any numerical energy injection.
            var speedSq = newVel.LengthSquared();
            if (speedSq > MaxInheritedSpeed * MaxInheritedSpeed)
                newVel = Vector3.Normalize(newVel) * MaxInheritedSpeed;

            // Gentle micro-sleep threshold to stop tiny jitter once settled on floor/prop.
            if (p.HadContact && newVel.LengthSquared() < 0.0025f)
                newVel = Vector3.Zero;

            p.Velocity = newVel;
        }
    }

    private static void ProjectAnatomicalJointLimits(RuntimeRagdollRig rig)
    {
        var particles = rig.Particles;

        // Compute current pelvis forward direction for knee/elbow anatomical bend side.
        var hipsPos = particles[rig.HipsParticleIndex].Position;
        var hipsFrame = ComputeCoreFrame(
            hipsPos,
            particles[rig.TorsoUpParticleIndex].Position,
            rig.LeftHipParticleIndex >= 0 ? particles[rig.LeftHipParticleIndex].Position : hipsPos - Vector3.UnitX,
            rig.RightHipParticleIndex >= 0 ? particles[rig.RightHipParticleIndex].Position : hipsPos + Vector3.UnitX,
            rig.TriggerHipsFrame);
        var bodyForward = Vector3.Normalize(Vector3.Transform(rig.PelvisLocalForward, hipsFrame));

        // 1. Spine / Neck / Head swing cone limits.
        for (var i = 0; i < rig.SwingCones.Count; i++)
        {
            var cone = rig.SwingCones[i];
            var pGrand = particles[cone.GrandParentIndex];
            var pJoint = particles[cone.JointIndex];
            var pChild = particles[cone.ChildIndex];

            var refAxis = pJoint.Position - pGrand.Position;
            var childVec = pChild.Position - pJoint.Position;
            var refLen = refAxis.Length();
            var childLen = childVec.Length();
            if (refLen < 1e-5f || childLen < 1e-5f)
                continue;

            var refDir = refAxis / refLen;
            var childDir = childVec / childLen;
            var dot = Math.Clamp(Vector3.Dot(refDir, childDir), -1f, 1f);
            var angle = MathF.Acos(dot);
            if (angle <= cone.MaxAngleRadians)
                continue;

            var rotAxis = Vector3.Cross(refDir, childDir);
            if (rotAxis.LengthSquared() < 1e-8f)
                continue;

            rotAxis = Vector3.Normalize(rotAxis);
            var clampedDir = Vector3.Transform(refDir, Quaternion.CreateFromAxisAngle(rotAxis, cone.MaxAngleRadians));
            var targetChildPos = pJoint.Position + (clampedDir * childLen);
            var wSum = pChild.InverseMass + pJoint.InverseMass;
            if (wSum > 1e-7f)
            {
                var corr = (targetChildPos - pChild.Position) * 0.35f;
                pChild.Position += corr * (pChild.InverseMass / wSum);
                pJoint.Position -= corr * (pJoint.InverseMass / wSum);
            }
        }

        // 2. Knee hinge constraints (prevent forward hyperextension & sideways folding).
        for (var i = 0; i < rig.KneeHinges.Count; i++)
        {
            var hinge = rig.KneeHinges[i];
            var pHip = particles[hinge.UpperIndex];
            var pKnee = particles[hinge.MidIndex];
            var pFoot = particles[hinge.LowerIndex];

            var thigh = pKnee.Position - pHip.Position;
            var shin = pFoot.Position - pKnee.Position;
            var thighLen = thigh.Length();
            var shinLen = shin.Length();
            if (thighLen < 1e-5f || shinLen < 1e-5f)
                continue;

            var thighDir = thigh / thighLen;
            var shinDir = shin / shinLen;

            // Preferred knee bend direction is backward (-bodyForward projected perpendicular to thigh).
            var bendPlaneNormal = Vector3.Cross(thighDir, -bodyForward);
            if (bendPlaneNormal.LengthSquared() < 1e-5f)
                continue;
            bendPlaneNormal = Vector3.Normalize(bendPlaneNormal);
            var backDir = Vector3.Normalize(Vector3.Cross(bendPlaneNormal, thighDir));

            // Remove excessive sideways deviation out of the hinge plane.
            var sideComp = Vector3.Dot(shinDir, bendPlaneNormal);
            var maxSide = 0.28f;
            if (MathF.Abs(sideComp) > maxSide)
            {
                shinDir = Vector3.Normalize(shinDir - (bendPlaneNormal * (sideComp - (MathF.Sign(sideComp) * maxSide))));
            }

            // Reject forward hyperextension (shin bending toward +bodyForward relative to thigh).
            var backComp = Vector3.Dot(shinDir, backDir);
            var alongComp = Vector3.Dot(shinDir, thighDir);
            if (backComp < -0.05f)
            {
                shinDir = Vector3.Normalize(shinDir - (backDir * (backComp + 0.05f)));
            }
            else if (alongComp < -0.68f) // > ~133 deg flexion
            {
                var clamped = Vector3.Normalize((thighDir * -0.68f) + (backDir * 0.733f));
                shinDir = Vector3.Normalize(Vector3.Lerp(shinDir, clamped, 0.5f));
            }

            var targetFoot = pKnee.Position + (shinDir * shinLen);
            var wSum = pFoot.InverseMass + pKnee.InverseMass;
            if (wSum > 1e-7f)
            {
                var corr = (targetFoot - pFoot.Position) * 0.30f;
                pFoot.Position += corr * (pFoot.InverseMass / wSum);
                pKnee.Position -= corr * (pKnee.InverseMass / wSum);
            }
        }

        // 3. Elbow maximum bend clamp (prevent 180 deg folding / severe backward bend).
        for (var i = 0; i < rig.ElbowHinges.Count; i++)
        {
            var hinge = rig.ElbowHinges[i];
            var pShoulder = particles[hinge.UpperIndex];
            var pElbow = particles[hinge.MidIndex];
            var pHand = particles[hinge.LowerIndex];

            var upper = pElbow.Position - pShoulder.Position;
            var fore = pHand.Position - pElbow.Position;
            var upperLen = upper.Length();
            var foreLen = fore.Length();
            if (upperLen < 1e-5f || foreLen < 1e-5f)
                continue;

            var upperDir = upper / upperLen;
            var foreDir = fore / foreLen;
            var dot = Math.Clamp(Vector3.Dot(upperDir, foreDir), -1f, 1f);
            var angle = MathF.Acos(dot);
            const float maxElbowAngle = 2.45f; // ~140 deg
            if (angle > maxElbowAngle)
            {
                var rotAxis = Vector3.Cross(upperDir, foreDir);
                if (rotAxis.LengthSquared() > 1e-8f)
                {
                    rotAxis = Vector3.Normalize(rotAxis);
                    var clampedDir = Vector3.Transform(upperDir, Quaternion.CreateFromAxisAngle(rotAxis, maxElbowAngle));
                    var targetHand = pElbow.Position + (clampedDir * foreLen);
                    var wSum = pHand.InverseMass + pElbow.InverseMass;
                    if (wSum > 1e-7f)
                    {
                        var corr = (targetHand - pHand.Position) * 0.30f;
                        pHand.Position += corr * (pHand.InverseMass / wSum);
                        pElbow.Position -= corr * (pElbow.InverseMass / wSum);
                    }
                }
            }
        }
    }

    private static void ResolveSpherePropBoxes(
        RagdollParticle p,
        IReadOnlyList<RagdollOrientedBoxCollider> boxes)
    {
        for (var i = 0; i < boxes.Count; i++)
        {
            if (TryPushSphereOutOfBox(p.Position, p.Radius, boxes[i], out var push, out var normal))
            {
                p.Position += push;
                p.ContactNormal += normal;
                p.HadContact = true;
            }
        }
    }

    private static bool TryPushSphereOutOfBox(
        Vector3 worldCenter,
        float radius,
        RagdollOrientedBoxCollider box,
        out Vector3 pushOut,
        out Vector3 worldNormal)
    {
        pushOut = Vector3.Zero;
        worldNormal = Vector3.Zero;

        // Broadphase AABB reject
        if (worldCenter.X + radius < box.BoundsMin.X || worldCenter.X - radius > box.BoundsMax.X ||
            worldCenter.Y + radius < box.BoundsMin.Y || worldCenter.Y - radius > box.BoundsMax.Y ||
            worldCenter.Z + radius < box.BoundsMin.Z || worldCenter.Z - radius > box.BoundsMax.Z)
        {
            return false;
        }

        var localPos = Vector3.Transform(worldCenter - box.Center, box.InverseRotation);
        var ext = box.HalfExtents;
        var clamped = new Vector3(
            Math.Clamp(localPos.X, -ext.X, ext.X),
            Math.Clamp(localPos.Y, -ext.Y, ext.Y),
            Math.Clamp(localPos.Z, -ext.Z, ext.Z));

        var localDiff = localPos - clamped;
        var distSq = localDiff.LengthSquared();

        if (distSq > 1e-10f)
        {
            if (distSq >= radius * radius)
                return false;

            var dist = MathF.Sqrt(distSq);
            var localNormal = localDiff / dist;
            var penetration = radius - dist;
            worldNormal = Vector3.Normalize(Vector3.Transform(localNormal, box.Rotation));
            pushOut = worldNormal * penetration;
            return true;
        }

        // Sphere center is inside the box: push out along the nearest face.
        var dx = ext.X - MathF.Abs(localPos.X);
        var dy = ext.Y - MathF.Abs(localPos.Y);
        var dz = ext.Z - MathF.Abs(localPos.Z);

        Vector3 faceLocalNormal;
        float depth;
        if (dy <= dx && dy <= dz)
        {
            faceLocalNormal = localPos.Y >= 0f ? Vector3.UnitY : -Vector3.UnitY;
            depth = dy + radius;
        }
        else if (dx <= dz)
        {
            faceLocalNormal = localPos.X >= 0f ? Vector3.UnitX : -Vector3.UnitX;
            depth = dx + radius;
        }
        else
        {
            faceLocalNormal = localPos.Z >= 0f ? Vector3.UnitZ : -Vector3.UnitZ;
            depth = dz + radius;
        }

        worldNormal = Vector3.Normalize(Vector3.Transform(faceLocalNormal, box.Rotation));
        pushOut = worldNormal * depth;
        return true;
    }

    private static void ResolveSphereScenery(RagdollParticle p, SpatialTriangleGrid grid)
    {
        var min = p.Position - new Vector3(p.Radius);
        var max = p.Position + new Vector3(p.Radius);
        var candidates = grid.Query(min, max);
        if (candidates.Count == 0)
            return;

        var rSq = p.Radius * p.Radius;
        for (var i = 0; i < candidates.Count; i++)
        {
            var tri = candidates[i];
            if (p.Position.X + p.Radius < tri.BoundsMin.X || p.Position.X - p.Radius > tri.BoundsMax.X ||
                p.Position.Y + p.Radius < tri.BoundsMin.Y || p.Position.Y - p.Radius > tri.BoundsMax.Y ||
                p.Position.Z + p.Radius < tri.BoundsMin.Z || p.Position.Z - p.Radius > tri.BoundsMax.Z)
            {
                continue;
            }

            var closest = ClosestPointOnTriangle(p.Position, tri.A, tri.B, tri.C);
            var diff = p.Position - closest;
            var distSq = diff.LengthSquared();
            if (distSq >= rSq)
                continue;

            Vector3 normal;
            float penetration;
            if (distSq > 1e-10f)
            {
                var dist = MathF.Sqrt(distSq);
                normal = diff / dist;
                penetration = p.Radius - dist;
            }
            else
            {
                normal = tri.Normal;
                penetration = p.Radius;
            }

            p.Position += normal * penetration;
            p.ContactNormal += normal;
            p.HadContact = true;
        }
    }

    private static Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a;
        var ac = c - a;
        var ap = p - a;
        var d1 = Vector3.Dot(ab, ap);
        var d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f)
            return a;

        var bp = p - b;
        var d3 = Vector3.Dot(ab, bp);
        var d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3)
            return b;

        var vc = (d1 * d4) - (d3 * d2);
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            var v = d1 / (d1 - d3);
            return a + (ab * v);
        }

        var cp = p - c;
        var d5 = Vector3.Dot(ab, cp);
        var d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6)
            return c;

        var vb = (d5 * d2) - (d1 * d6);
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            var w = d2 / (d2 - d6);
            return a + (ac * w);
        }

        var va = (d3 * d6) - (d5 * d4);
        if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
        {
            var w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            return b + ((c - b) * w);
        }

        var denom = 1f / (va + vb + vc);
        var vn = vb * denom;
        var wn = vc * denom;
        return a + (ab * vn) + (ac * wn);
    }

    internal static void ReconstructSkeletonPoseFromParticles(
        RuntimeRagdollRig rig,
        IRagdollSkeletonAdapter skeleton)
    {
        var particles = rig.Particles;
        var worldScale = MathF.Max(1e-3f, skeleton.GetWorldScale());

        // 1. Reconstruct world rotations in topological order (Hips first, then core, then limbs).
        var curHipsPos = particles[rig.HipsParticleIndex].Position;
        var curHipsFrame = ComputeCoreFrame(
            curHipsPos,
            particles[rig.TorsoUpParticleIndex].Position,
            rig.LeftHipParticleIndex >= 0 ? particles[rig.LeftHipParticleIndex].Position : curHipsPos - Vector3.UnitX,
            rig.RightHipParticleIndex >= 0 ? particles[rig.RightHipParticleIndex].Position : curHipsPos + Vector3.UnitX,
            rig.TriggerHipsFrame);

        var hipsFrameDelta = Quaternion.Normalize(curHipsFrame * Quaternion.Conjugate(rig.TriggerHipsFrame));
        var hipsWorldRot = Quaternion.Normalize(hipsFrameDelta * rig.SimulatedBones[0].TriggerWorldRotation);

        Quaternion? chestWorldRot = null;
        if (rig.ChestBoneSlot >= 0 && rig.ChestParticleIndex >= 0 && rig.ChestUpParticleIndex >= 0 &&
            rig.LeftShoulderParticleIndex >= 0 && rig.RightShoulderParticleIndex >= 0)
        {
            var chestFrame = ComputeCoreFrame(
                particles[rig.ChestParticleIndex].Position,
                particles[rig.ChestUpParticleIndex].Position,
                particles[rig.LeftShoulderParticleIndex].Position,
                particles[rig.RightShoulderParticleIndex].Position,
                rig.TriggerChestFrame);
            var chestDelta = Quaternion.Normalize(chestFrame * Quaternion.Conjugate(rig.TriggerChestFrame));
            chestWorldRot = Quaternion.Normalize(chestDelta * rig.SimulatedBones[rig.ChestBoneSlot].TriggerWorldRotation);
        }

        for (var i = 0; i < rig.SimulatedBones.Count; i++)
        {
            var sb = rig.SimulatedBones[i];
            Quaternion newWorldRot;

            if (i == 0)
            {
                newWorldRot = hipsWorldRot;
            }
            else if (i == rig.ChestBoneSlot && chestWorldRot.HasValue)
            {
                newWorldRot = chestWorldRot.Value;
            }
            else
            {
                // Parallel-transport bone's previous world rotation with its parent's delta,
                // then apply minimum-arc swing to align with the simulated bone vector (child - self).
                var parentDelta = sb.ParentSimulatedSlot >= 0
                    ? rig.SimulatedBones[sb.ParentSimulatedSlot].LastDeltaFromPrev
                    : Quaternion.Identity;

                var predictedWorldRot = Quaternion.Normalize(parentDelta * sb.CurrentWorldRotation);
                var pSelf = particles[sb.ParticleIndex].Position;
                var pChild = particles[sb.ChildParticleIndex].Position;
                var actualVec = pChild - pSelf;
                if (actualVec.LengthSquared() > 1e-8f)
                {
                    var actualDir = Vector3.Normalize(actualVec);
                    var predictedDir = Vector3.Normalize(Vector3.Transform(sb.LocalBoneAxis, predictedWorldRot));
                    var swing = FromToRotation(predictedDir, actualDir);
                    newWorldRot = Quaternion.Normalize(swing * predictedWorldRot);
                }
                else
                {
                    newWorldRot = predictedWorldRot;
                }
            }

            if (Quaternion.Dot(newWorldRot, sb.CurrentWorldRotation) < 0f)
                newWorldRot = new Quaternion(-newWorldRot.X, -newWorldRot.Y, -newWorldRot.Z, -newWorldRot.W);

            sb.LastDeltaFromPrev = Quaternion.Normalize(newWorldRot * Quaternion.Conjugate(sb.CurrentWorldRotation));
            sb.CurrentWorldRotation = newWorldRot;

            // Convert world pose to Skeleton3D local pose relative to the bone's actual skeleton parent.
            var parentBoneIdx = skeleton.GetBoneParent(sb.BoneIndex);
            var parentWorldPos = parentBoneIdx >= 0
                ? skeleton.GetBoneWorldPosition(parentBoneIdx)
                : skeleton.GetRootWorldPosition();
            var parentWorldRot = parentBoneIdx >= 0
                ? skeleton.GetBoneWorldRotation(parentBoneIdx)
                : skeleton.GetRootWorldRotation();

            var localRot = Quaternion.Normalize(Quaternion.Conjugate(parentWorldRot) * newWorldRot);
            Vector3 localPos;
            if (sb.IsRootHips)
            {
                localPos = Vector3.Transform((curHipsPos - parentWorldPos) / worldScale, Quaternion.Conjugate(parentWorldRot));
            }
            else
            {
                localPos = skeleton.GetBoneLocalPosePosition(sb.BoneIndex);
            }

            skeleton.SetBoneLocalPose(sb.BoneIndex, localPos, localRot);
        }
    }

    internal static void RecordCurrentPoseToCache(
        RuntimeRagdollRig rig,
        IRagdollSkeletonAdapter skeleton,
        BakedBonePoseCacheBuilder builder,
        int frameIndex)
    {
        for (var i = 0; i < rig.SimulatedBones.Count; i++)
        {
            var boneIdx = rig.SimulatedBones[i].BoneIndex;
            builder.SetBoneRotation(frameIndex, i, skeleton.GetBoneLocalPoseRotation(boneIdx));
            builder.SetBonePosition(frameIndex, i, skeleton.GetBoneLocalPosePosition(boneIdx));
        }
    }

    internal static void SampleParticlePositionsFromSkeleton(
        RuntimeRagdollRig rig,
        IRagdollSkeletonAdapter skeleton,
        Vector3[] output)
    {
        for (var i = 0; i < rig.Particles.Count; i++)
        {
            var p = rig.Particles[i];
            if (p.BoneIndex >= 0)
            {
                output[i] = skeleton.GetBoneWorldPosition(p.BoneIndex);
            }
            else if (p.VirtualAnchorBoneIndex >= 0)
            {
                var anchorPos = skeleton.GetBoneWorldPosition(p.VirtualAnchorBoneIndex);
                var anchorRot = skeleton.GetBoneWorldRotation(p.VirtualAnchorBoneIndex);
                output[i] = anchorPos + Vector3.Transform(p.VirtualLocalOffset, anchorRot);
            }
            else
            {
                output[i] = p.Position;
            }
        }
    }

    internal static RuntimeRagdollRig? BuildRig(IRagdollSkeletonAdapter skeleton, float massScale = 1.0f)
    {
        var hipsIdx = skeleton.FindCanonicalBone(HumanoidBone.Hips);
        if (hipsIdx < 0)
            return null;

        var spineIdx = skeleton.FindCanonicalBone(HumanoidBone.Spine);
        var chestIdx = skeleton.FindCanonicalBone(HumanoidBone.Chest);
        if (chestIdx < 0)
            chestIdx = skeleton.FindCanonicalBone(HumanoidBone.UpperChest);
        var neckIdx = skeleton.FindCanonicalBone(HumanoidBone.Neck);
        var headIdx = skeleton.FindCanonicalBone(HumanoidBone.Head);

        var lUpperLegIdx = skeleton.FindCanonicalBone(HumanoidBone.LeftUpperLeg);
        var lLowerLegIdx = skeleton.FindCanonicalBone(HumanoidBone.LeftLowerLeg);
        var lFootIdx = skeleton.FindCanonicalBone(HumanoidBone.LeftFoot);

        var rUpperLegIdx = skeleton.FindCanonicalBone(HumanoidBone.RightUpperLeg);
        var rLowerLegIdx = skeleton.FindCanonicalBone(HumanoidBone.RightLowerLeg);
        var rFootIdx = skeleton.FindCanonicalBone(HumanoidBone.RightFoot);

        var lUpperArmIdx = skeleton.FindCanonicalBone(HumanoidBone.LeftUpperArm);
        var lLowerArmIdx = skeleton.FindCanonicalBone(HumanoidBone.LeftLowerArm);
        var lHandIdx = skeleton.FindCanonicalBone(HumanoidBone.LeftHand);

        var rUpperArmIdx = skeleton.FindCanonicalBone(HumanoidBone.RightUpperArm);
        var rLowerArmIdx = skeleton.FindCanonicalBone(HumanoidBone.RightLowerArm);
        var rHandIdx = skeleton.FindCanonicalBone(HumanoidBone.RightHand);

        // Estimate anatomical height scale from Hips->Head distance so collider radii fit any character height.
        var hipsWorld = skeleton.GetBoneWorldPosition(hipsIdx);
        var bodyScale = skeleton.GetWorldScale();
        if (headIdx >= 0)
        {
            var torsoLen = (skeleton.GetBoneWorldPosition(headIdx) - hipsWorld).Length();
            if (torsoLen > 0.15f)
                bodyScale = Math.Clamp(torsoLen / 0.65f, 0.35f, 2.8f);
        }

        var particles = new List<RagdollParticle>(24);
        var particleByBone = new Dictionary<int, int>();

        var safeMassScale = Math.Clamp(float.IsFinite(massScale) ? massScale : 1.0f, 0.2f, 5.0f);
        int AddBoneParticle(int boneIdx, float mass, float baseRadius, ParticleRole role, ContactBodyRegion region)
        {
            if (boneIdx < 0)
                return -1;
            if (particleByBone.TryGetValue(boneIdx, out var existing))
                return existing;

            var idx = particles.Count;
            particles.Add(new RagdollParticle(
                boneIdx,
                skeleton.GetBoneWorldPosition(boneIdx),
                mass * safeMassScale,
                baseRadius * bodyScale,
                role,
                region));
            particleByBone[boneIdx] = idx;
            return idx;
        }

        int AddVirtualTip(int anchorBoneIdx, int parentParticleIdx, Vector3 fallbackDirWorld, float lengthMeters, float mass, float baseRadius, ParticleRole role, ContactBodyRegion region)
        {
            if (anchorBoneIdx < 0 || parentParticleIdx < 0)
                return -1;

            var anchorPos = skeleton.GetBoneWorldPosition(anchorBoneIdx);
            var anchorRot = skeleton.GetBoneWorldRotation(anchorBoneIdx);
            var dirWorld = fallbackDirWorld.LengthSquared() > 1e-6f
                ? Vector3.Normalize(fallbackDirWorld)
                : Vector3.UnitY;
            var tipWorld = anchorPos + (dirWorld * (lengthMeters * bodyScale));
            var localOffset = Vector3.Transform(tipWorld - anchorPos, Quaternion.Conjugate(anchorRot));

            var idx = particles.Count;
            particles.Add(new RagdollParticle(
                boneIndex: -1,
                tipWorld,
                mass * safeMassScale,
                baseRadius * bodyScale,
                role,
                region,
                virtualAnchorBoneIndex: anchorBoneIdx,
                virtualLocalOffset: localOffset));
            return idx;
        }

        // Core trunk particles
        var pHips = AddBoneParticle(hipsIdx, 14.0f, 0.125f, ParticleRole.Hips, ContactBodyRegion.Hips);
        var pSpine = AddBoneParticle(spineIdx, 10.0f, 0.120f, ParticleRole.Torso, ContactBodyRegion.Torso);
        var pChest = AddBoneParticle(chestIdx, 13.5f, 0.140f, ParticleRole.Torso, ContactBodyRegion.Torso);
        var pNeck = AddBoneParticle(neckIdx, 2.5f, 0.062f, ParticleRole.Torso, ContactBodyRegion.Torso);
        var pHead = AddBoneParticle(headIdx, 5.0f, 0.105f, ParticleRole.Head, ContactBodyRegion.Head);

        // Compute trunk up direction for virtual head top
        var torsoTopP = pChest >= 0 ? pChest : (pSpine >= 0 ? pSpine : pHips);
        var upRef = pHead >= 0
            ? particles[pHead].Position - particles[torsoTopP].Position
            : Vector3.UnitY;
        if (upRef.LengthSquared() < 1e-5f)
            upRef = Vector3.UnitY;
        var pHeadTop = AddVirtualTip(headIdx, pHead, upRef, 0.16f, 2.0f, 0.095f, ParticleRole.Head, ContactBodyRegion.Head);

        // Legs
        var pLUpperLeg = AddBoneParticle(lUpperLegIdx, 8.5f, 0.085f, ParticleRole.Limb, ContactBodyRegion.LeftLeg);
        var pLLowerLeg = AddBoneParticle(lLowerLegIdx, 5.0f, 0.065f, ParticleRole.Limb, ContactBodyRegion.LeftLeg);
        var pLFoot = AddBoneParticle(lFootIdx, 2.0f, 0.055f, ParticleRole.Limb, ContactBodyRegion.LeftLeg);

        var pRUpperLeg = AddBoneParticle(rUpperLegIdx, 8.5f, 0.085f, ParticleRole.Limb, ContactBodyRegion.RightLeg);
        var pRLowerLeg = AddBoneParticle(rLowerLegIdx, 5.0f, 0.065f, ParticleRole.Limb, ContactBodyRegion.RightLeg);
        var pRFoot = AddBoneParticle(rFootIdx, 2.0f, 0.055f, ParticleRole.Limb, ContactBodyRegion.RightLeg);

        // Determine pelvis-forward direction from Hips->TorsoUp and LeftHip->RightHip
        var torsoUpIdx = pSpine >= 0 ? pSpine : (pChest >= 0 ? pChest : (pHead >= 0 ? pHead : pHeadTop));
        if (torsoUpIdx < 0)
            return null;

        var initUp = particles[torsoUpIdx].Position - particles[pHips].Position;
        if (initUp.LengthSquared() < 1e-5f)
            initUp = Vector3.UnitY;
        initUp = Vector3.Normalize(initUp);

        var initRight = (pLUpperLeg >= 0 && pRUpperLeg >= 0)
            ? particles[pRUpperLeg].Position - particles[pLUpperLeg].Position
            : Vector3.UnitX;
        if (initRight.LengthSquared() < 1e-5f)
            initRight = Vector3.UnitX;
        initRight = Vector3.Normalize(initRight);

        // Right-handed Y-up: Forward (+Z in Godot humanoid) = Cross(Right, Up) -> wait:
        // In Godot, character facing +Z has Left = +X, Right = -X, Up = +Y.
        // Cross(Right(-X), Up(+Y)) = -Z, whereas Cross(Up(+Y), Right(-X)) = +Z!
        // Let's verify: (0,1,0) x (-1,0,0) = (0,0,+1) = +Z (character forward)!
        // Let's also check if a character faces -Z (Left = -X, Right = +X):
        // (0,1,0) x (+1,0,0) = (0,0,-1) = -Z (character forward)!
        // Cross(Up, Right) ALWAYS points in the character's anatomical forward direction in right-handed coordinates!!
        var initForward = Vector3.Cross(initUp, initRight);
        if (initForward.LengthSquared() < 1e-5f)
            initForward = Vector3.UnitZ;
        initForward = Vector3.Normalize(initForward);

        var pLFootTip = AddVirtualTip(lFootIdx, pLFoot, initForward, 0.14f, 1.0f, 0.045f, ParticleRole.Limb, ContactBodyRegion.LeftLeg);
        var pRFootTip = AddVirtualTip(rFootIdx, pRFoot, initForward, 0.14f, 1.0f, 0.045f, ParticleRole.Limb, ContactBodyRegion.RightLeg);

        // Arms
        var pLUpperArm = AddBoneParticle(lUpperArmIdx, 3.5f, 0.065f, ParticleRole.Limb, ContactBodyRegion.LeftArm);
        var pLLowerArm = AddBoneParticle(lLowerArmIdx, 2.3f, 0.055f, ParticleRole.Limb, ContactBodyRegion.LeftArm);
        var pLHand = AddBoneParticle(lHandIdx, 1.1f, 0.046f, ParticleRole.Limb, ContactBodyRegion.LeftArm);
        var lHandDir = (pLHand >= 0 && pLLowerArm >= 0)
            ? particles[pLHand].Position - particles[pLLowerArm].Position
            : -initRight;
        var pLHandTip = AddVirtualTip(lHandIdx, pLHand, lHandDir, 0.12f, 0.6f, 0.038f, ParticleRole.Limb, ContactBodyRegion.LeftArm);

        var pRUpperArm = AddBoneParticle(rUpperArmIdx, 3.5f, 0.065f, ParticleRole.Limb, ContactBodyRegion.RightArm);
        var pRLowerArm = AddBoneParticle(rLowerArmIdx, 2.3f, 0.055f, ParticleRole.Limb, ContactBodyRegion.RightArm);
        var pRHand = AddBoneParticle(rHandIdx, 1.1f, 0.046f, ParticleRole.Limb, ContactBodyRegion.RightArm);
        var rHandDir = (pRHand >= 0 && pRLowerArm >= 0)
            ? particles[pRHand].Position - particles[pRLowerArm].Position
            : initRight;
        var pRHandTip = AddVirtualTip(rHandIdx, pRHand, rHandDir, 0.12f, 0.6f, 0.038f, ParticleRole.Limb, ContactBodyRegion.RightArm);

        // Build constraints & simulated bone descriptors in topological order.
        var distanceConstraints = new List<DistanceConstraint>(48);
        var adjacency = new HashSet<(int, int)>();
        var limbSegments = new List<(int, int)>();

        void AddExactDistance(int a, int b, float stiffness = 1.0f, bool isLimbSeg = false)
        {
            if (a < 0 || b < 0 || a == b)
                return;
            var len = (particles[b].Position - particles[a].Position).Length();
            if (len < 1e-4f)
                return;

            distanceConstraints.Add(new DistanceConstraint(a, b, len, len, len, stiffness, IsRange: false));
            adjacency.Add((Math.Min(a, b), Math.Max(a, b)));
            if (isLimbSeg)
                limbSegments.Add((a, b));
        }

        void AddRangeDistance(int a, int b, float minFactor, float maxFactor, float stiffness = 0.75f)
        {
            if (a < 0 || b < 0 || a == b)
                return;
            var len = (particles[b].Position - particles[a].Position).Length();
            if (len < 1e-4f)
                return;

            distanceConstraints.Add(new DistanceConstraint(a, b, len, len * minFactor, len * maxFactor, stiffness, IsRange: true));
        }

        // Primary spine chain
        var spineChain = new List<int> { pHips };
        if (pSpine >= 0) spineChain.Add(pSpine);
        if (pChest >= 0) spineChain.Add(pChest);
        if (pNeck >= 0) spineChain.Add(pNeck);
        if (pHead >= 0) spineChain.Add(pHead);
        if (pHeadTop >= 0) spineChain.Add(pHeadTop);

        for (var i = 0; i < spineChain.Count - 1; i++)
            AddExactDistance(spineChain[i], spineChain[i + 1], 1.0f, isLimbSeg: i < 2);

        // Pelvis & shoulder attachment
        var shoulderAnchor = pChest >= 0 ? pChest : (pSpine >= 0 ? pSpine : pHips);
        AddExactDistance(pHips, pLUpperLeg);
        AddExactDistance(pHips, pRUpperLeg);
        AddExactDistance(pLUpperLeg, pRUpperLeg); // Rigid pelvis width

        // Pelvis-to-torso stabilization (prevents pelvis/torso collapsing flat)
        if (pSpine >= 0)
        {
            AddRangeDistance(pLUpperLeg, pSpine, 0.85f, 1.12f, 0.85f);
            AddRangeDistance(pRUpperLeg, pSpine, 0.85f, 1.12f, 0.85f);
        }

        if (pChest >= 0)
        {
            AddRangeDistance(pLUpperLeg, pChest, 0.72f, 1.10f, 0.65f);
            AddRangeDistance(pRUpperLeg, pChest, 0.72f, 1.10f, 0.65f);
        }

        // Ribcage / shoulder triangle
        AddExactDistance(shoulderAnchor, pLUpperArm);
        AddExactDistance(shoulderAnchor, pRUpperArm);
        AddExactDistance(pLUpperArm, pRUpperArm); // Rigid shoulder width
        if (pSpine >= 0 && pSpine != shoulderAnchor)
        {
            AddRangeDistance(pSpine, pLUpperArm, 0.84f, 1.10f, 0.80f);
            AddRangeDistance(pSpine, pRUpperArm, 0.84f, 1.10f, 0.80f);
        }

        AddRangeDistance(pHips, pLUpperArm, 0.62f, 1.12f, 0.55f);
        AddRangeDistance(pHips, pRUpperArm, 0.62f, 1.12f, 0.55f);

        if (pHead >= 0)
        {
            AddRangeDistance(pHead, pLUpperArm, 0.62f, 1.25f, 0.55f);
            AddRangeDistance(pHead, pRUpperArm, 0.62f, 1.25f, 0.55f);
        }

        if (pHeadTop >= 0)
        {
            AddRangeDistance(pHeadTop, shoulderAnchor, 0.68f, 1.18f, 0.60f);
        }

        // Leg chains
        AddExactDistance(pLUpperLeg, pLLowerLeg, 1.0f, isLimbSeg: true);
        AddExactDistance(pLLowerLeg, pLFoot, 1.0f, isLimbSeg: true);
        AddExactDistance(pLFoot, pLFootTip, 1.0f);

        AddExactDistance(pRUpperLeg, pRLowerLeg, 1.0f, isLimbSeg: true);
        AddExactDistance(pRLowerLeg, pRFoot, 1.0f, isLimbSeg: true);
        AddExactDistance(pRFoot, pRFootTip, 1.0f);

        // Arm chains
        AddExactDistance(pLUpperArm, pLLowerArm, 1.0f, isLimbSeg: true);
        AddExactDistance(pLLowerArm, pLHand, 1.0f, isLimbSeg: true);
        AddExactDistance(pLHand, pLHandTip, 1.0f);

        AddExactDistance(pRUpperArm, pRLowerArm, 1.0f, isLimbSeg: true);
        AddExactDistance(pRLowerArm, pRHand, 1.0f, isLimbSeg: true);
        AddExactDistance(pRHand, pRHandTip, 1.0f);

        // Swing cones along spine/neck/head
        var swingCones = new List<SwingConeConstraint>();
        for (var i = 0; i < spineChain.Count - 2; i++)
        {
            var maxAngle = i == 0 ? 0.72f : 0.85f; // ~41..49 deg per vertebra/neck joint
            swingCones.Add(new SwingConeConstraint(spineChain[i], spineChain[i + 1], spineChain[i + 2], maxAngle));
        }

        // Knee & elbow hinges
        var kneeHinges = new List<HingeConstraint>(2);
        if (pLUpperLeg >= 0 && pLLowerLeg >= 0 && pLFoot >= 0)
            kneeHinges.Add(new HingeConstraint(pLUpperLeg, pLLowerLeg, pLFoot));
        if (pRUpperLeg >= 0 && pRLowerLeg >= 0 && pRFoot >= 0)
            kneeHinges.Add(new HingeConstraint(pRUpperLeg, pRLowerLeg, pRFoot));

        var elbowHinges = new List<HingeConstraint>(2);
        if (pLUpperArm >= 0 && pLLowerArm >= 0 && pLHand >= 0)
            elbowHinges.Add(new HingeConstraint(pLUpperArm, pLLowerArm, pLHand));
        if (pRUpperArm >= 0 && pRLowerArm >= 0 && pRHand >= 0)
            elbowHinges.Add(new HingeConstraint(pRUpperArm, pRLowerArm, pRHand));

        // Build 2-hop exclusion for self-collision pairs (non-adjacent limbs can collide with each other & torso).
        var neighbors = new HashSet<int>[particles.Count];
        for (var i = 0; i < particles.Count; i++)
            neighbors[i] = [];
        foreach (var (a, b) in adjacency)
        {
            neighbors[a].Add(b);
            neighbors[b].Add(a);
        }

        var selfPairs = new List<(int, int)>();
        for (var i = 0; i < particles.Count; i++)
        {
            for (var j = i + 1; j < particles.Count; j++)
            {
                if (neighbors[i].Contains(j))
                    continue;
                var shareNeighbor = false;
                foreach (var n in neighbors[i])
                {
                    if (neighbors[j].Contains(n))
                    {
                        shareNeighbor = true;
                        break;
                    }
                }

                if (!shareNeighbor)
                    selfPairs.Add((i, j));
            }
        }

        // Compute trigger core frames
        var triggerHipsFrame = ComputeCoreFrame(
            particles[pHips].Position,
            particles[torsoUpIdx].Position,
            pLUpperLeg >= 0 ? particles[pLUpperLeg].Position : particles[pHips].Position - Vector3.UnitX,
            pRUpperLeg >= 0 ? particles[pRUpperLeg].Position : particles[pHips].Position + Vector3.UnitX,
            Quaternion.Identity);

        var pelvisLocalForward = Vector3.Normalize(Vector3.Transform(initForward, Quaternion.Conjugate(triggerHipsFrame)));

        var chestUpIdx = pNeck >= 0 ? pNeck : (pHead >= 0 ? pHead : pHeadTop);
        var triggerChestFrame = (pChest >= 0 && chestUpIdx >= 0 && pLUpperArm >= 0 && pRUpperArm >= 0)
            ? ComputeCoreFrame(
                particles[pChest].Position,
                particles[chestUpIdx].Position,
                particles[pLUpperArm].Position,
                particles[pRUpperArm].Position,
                Quaternion.Identity)
            : Quaternion.Identity;

        // Build topologically ordered simulated bones for pose reconstruction & BakedBonePoseCache output.
        var simBones = new List<SimulatedBone>(16);
        var slotByParticle = new Dictionary<int, int>();

        int AddSimulatedBone(int particleIdx, int childParticleIdx, int parentSimSlot, bool isRootHips = false)
        {
            if (particleIdx < 0 || childParticleIdx < 0)
                return -1;
            var boneIdx = particles[particleIdx].BoneIndex;
            if (boneIdx < 0)
                return -1;

            var worldRot = skeleton.GetBoneWorldRotation(boneIdx);
            var vecWorld = particles[childParticleIdx].Position - particles[particleIdx].Position;
            var axisWorld = vecWorld.LengthSquared() > 1e-8f ? Vector3.Normalize(vecWorld) : Vector3.UnitY;
            var localAxis = Vector3.Normalize(Vector3.Transform(axisWorld, Quaternion.Conjugate(worldRot)));

            var slot = simBones.Count;
            simBones.Add(new SimulatedBone(
                boneIdx,
                skeleton.GetBoneName(boneIdx),
                particleIdx,
                childParticleIdx,
                parentSimSlot,
                isRootHips,
                worldRot,
                localAxis));
            slotByParticle[particleIdx] = slot;
            return slot;
        }

        // 0: Hips
        var hipsSlot = AddSimulatedBone(pHips, torsoUpIdx, parentSimSlot: -1, isRootHips: true);

        // Spine chain
        var prevTrunkSlot = hipsSlot;
        var chestSlot = -1;
        if (pSpine >= 0)
        {
            var nextP = pChest >= 0 ? pChest : (pNeck >= 0 ? pNeck : (pHead >= 0 ? pHead : pHeadTop));
            var s = AddSimulatedBone(pSpine, nextP, prevTrunkSlot);
            if (s >= 0) prevTrunkSlot = s;
        }

        if (pChest >= 0)
        {
            var nextP = pNeck >= 0 ? pNeck : (pHead >= 0 ? pHead : pHeadTop);
            chestSlot = AddSimulatedBone(pChest, nextP, prevTrunkSlot);
            if (chestSlot >= 0) prevTrunkSlot = chestSlot;
        }

        if (pNeck >= 0)
        {
            var nextP = pHead >= 0 ? pHead : pHeadTop;
            var s = AddSimulatedBone(pNeck, nextP, prevTrunkSlot);
            if (s >= 0) prevTrunkSlot = s;
        }

        if (pHead >= 0 && pHeadTop >= 0)
            AddSimulatedBone(pHead, pHeadTop, prevTrunkSlot);

        // Legs
        var lLegParent = hipsSlot;
        var lU = AddSimulatedBone(pLUpperLeg, pLLowerLeg, lLegParent);
        var lL = AddSimulatedBone(pLLowerLeg, pLFoot, lU >= 0 ? lU : lLegParent);
        if (pLFoot >= 0 && pLFootTip >= 0)
            AddSimulatedBone(pLFoot, pLFootTip, lL >= 0 ? lL : lLegParent);

        var rLegParent = hipsSlot;
        var rU = AddSimulatedBone(pRUpperLeg, pRLowerLeg, rLegParent);
        var rL = AddSimulatedBone(pRLowerLeg, pRFoot, rU >= 0 ? rU : rLegParent);
        if (pRFoot >= 0 && pRFootTip >= 0)
            AddSimulatedBone(pRFoot, pRFootTip, rL >= 0 ? rL : rLegParent);

        // Arms
        var armParent = slotByParticle.TryGetValue(shoulderAnchor, out var saSlot) ? saSlot : hipsSlot;
        var lArmU = AddSimulatedBone(pLUpperArm, pLLowerArm, armParent);
        var lArmL = AddSimulatedBone(pLLowerArm, pLHand, lArmU >= 0 ? lArmU : armParent);
        if (pLHand >= 0 && pLHandTip >= 0)
            AddSimulatedBone(pLHand, pLHandTip, lArmL >= 0 ? lArmL : armParent);

        var rArmU = AddSimulatedBone(pRUpperArm, pRLowerArm, armParent);
        var rArmL = AddSimulatedBone(pRLowerArm, pRHand, rArmU >= 0 ? rArmU : armParent);
        if (pRHand >= 0 && pRHandTip >= 0)
            AddSimulatedBone(pRHand, pRHandTip, rArmL >= 0 ? rArmL : armParent);

        // Build character-vs-character contact capsules covering trunk, head, arms/hands, and legs/feet.
        var contactCapsules = new List<ContactCapsule>(16);
        void AddCapsule(int a, int b, float radiusScale, ContactBodyRegion region, bool isStrikeExtremity = false)
        {
            if (a < 0 || b < 0 || a == b)
                return;
            var radius = MathF.Max(particles[a].Radius, particles[b].Radius) * radiusScale;
            contactCapsules.Add(new ContactCapsule(a, b, radius, region, isStrikeExtremity));
        }

        if (pHips >= 0 && pChest >= 0)
            AddCapsule(pHips, pChest, 1.05f, ContactBodyRegion.Torso);
        else if (pHips >= 0 && pSpine >= 0)
            AddCapsule(pHips, pSpine, 1.05f, ContactBodyRegion.Torso);

        if (pHead >= 0 && pHeadTop >= 0)
            AddCapsule(pHead, pHeadTop, 1.05f, ContactBodyRegion.Head);
        else if (pNeck >= 0 && pHead >= 0)
            AddCapsule(pNeck, pHead, 1.0f, ContactBodyRegion.Head);

        AddCapsule(pLUpperArm, pLLowerArm, 0.95f, ContactBodyRegion.LeftArm);
        AddCapsule(pLLowerArm, pLHand, 0.95f, ContactBodyRegion.LeftArm, isStrikeExtremity: true);
        AddCapsule(pLHand, pLHandTip, 1.15f, ContactBodyRegion.LeftArm, isStrikeExtremity: true);

        AddCapsule(pRUpperArm, pRLowerArm, 0.95f, ContactBodyRegion.RightArm);
        AddCapsule(pRLowerArm, pRHand, 0.95f, ContactBodyRegion.RightArm, isStrikeExtremity: true);
        AddCapsule(pRHand, pRHandTip, 1.15f, ContactBodyRegion.RightArm, isStrikeExtremity: true);

        AddCapsule(pLUpperLeg, pLLowerLeg, 0.95f, ContactBodyRegion.LeftLeg);
        AddCapsule(pLLowerLeg, pLFoot, 0.95f, ContactBodyRegion.LeftLeg, isStrikeExtremity: true);
        AddCapsule(pLFoot, pLFootTip, 1.10f, ContactBodyRegion.LeftLeg, isStrikeExtremity: true);

        AddCapsule(pRUpperLeg, pRLowerLeg, 0.95f, ContactBodyRegion.RightLeg);
        AddCapsule(pRLowerLeg, pRFoot, 0.95f, ContactBodyRegion.RightLeg, isStrikeExtremity: true);
        AddCapsule(pRFoot, pRFootTip, 1.10f, ContactBodyRegion.RightLeg, isStrikeExtremity: true);

        return new RuntimeRagdollRig(
            particles,
            distanceConstraints,
            swingCones,
            kneeHinges,
            elbowHinges,
            selfPairs,
            limbSegments,
            contactCapsules,
            simBones,
            pHips,
            torsoUpIdx,
            pLUpperLeg,
            pRUpperLeg,
            pChest,
            chestUpIdx,
            pLUpperArm,
            pRUpperArm,
            chestSlot,
            triggerHipsFrame,
            triggerChestFrame,
            pelvisLocalForward);
    }

    internal static float ComputeImpulseWeight(ParticleRole role, RagdollImpulseTarget target)
    {
        return target switch
        {
            RagdollImpulseTarget.FullBody => 1.0f,
            RagdollImpulseTarget.Torso => role switch
            {
                ParticleRole.Torso => 1.25f,
                ParticleRole.Head => 0.70f,
                ParticleRole.Hips => 0.65f,
                _ => 0.35f
            },
            RagdollImpulseTarget.Head => role switch
            {
                ParticleRole.Head => 1.60f,
                ParticleRole.Torso => 0.65f,
                _ => 0.15f
            },
            RagdollImpulseTarget.Hips => role switch
            {
                ParticleRole.Hips => 1.35f,
                ParticleRole.Limb => 0.55f,
                ParticleRole.Torso => 0.45f,
                _ => 0.20f
            },
            _ => 1.0f
        };
    }

    internal static Quaternion ComputeCoreFrame(
        Vector3 origin,
        Vector3 upPoint,
        Vector3 leftPoint,
        Vector3 rightPoint,
        Quaternion fallback)
    {
        var up = upPoint - origin;
        var right = rightPoint - leftPoint;
        if (up.LengthSquared() < 1e-8f || right.LengthSquared() < 1e-8f)
            return fallback;

        var y = Vector3.Normalize(up);
        var z = Vector3.Cross(y, Vector3.Normalize(right));
        if (z.LengthSquared() < 1e-8f)
            return fallback;

        z = Vector3.Normalize(z);
        var x = Vector3.Normalize(Vector3.Cross(y, z));

        // Build rotation matrix whose columns are (x, y, z) -> in System.Numerics row-vector convention,
        // rows are the basis vectors (M11..M13 = x, M21..M23 = y, M31..M33 = z).
        var m = new Matrix4x4(
            x.X, x.Y, x.Z, 0f,
            y.X, y.Y, y.Z, 0f,
            z.X, z.Y, z.Z, 0f,
            0f, 0f, 0f, 1f);
        var q = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
        if (Quaternion.Dot(q, fallback) < 0f)
            q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
        return q;
    }

    private static Quaternion FromToRotation(Vector3 from, Vector3 to)
    {
        var dot = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        if (dot >= 0.999999f)
            return Quaternion.Identity;

        if (dot <= -0.999999f)
        {
            var ortho = Vector3.Cross(Vector3.UnitX, from);
            if (ortho.LengthSquared() < 1e-6f)
                ortho = Vector3.Cross(Vector3.UnitY, from);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(ortho), MathF.PI);
        }

        var cross = Vector3.Cross(from, to);
        var q = new Quaternion(cross.X, cross.Y, cross.Z, 1f + dot);
        return Quaternion.Normalize(q);
    }

    internal enum ParticleRole
    {
        Hips,
        Torso,
        Head,
        Limb
    }

    internal readonly record struct ContactCapsule(
        int IndexA,
        int IndexB,
        float Radius,
        ContactBodyRegion Region,
        bool IsStrikeExtremity);

    internal sealed class RagdollParticle
    {
        public RagdollParticle(
            int boneIndex,
            Vector3 position,
            float mass,
            float radius,
            ParticleRole role,
            ContactBodyRegion region = ContactBodyRegion.FullBody,
            int virtualAnchorBoneIndex = -1,
            Vector3 virtualLocalOffset = default)
        {
            BoneIndex = boneIndex;
            Position = position;
            PrevPosition = position;
            InverseMass = mass > 1e-4f ? 1f / mass : 0f;
            Radius = MathF.Max(0.02f, radius);
            Role = role;
            Region = region;
            VirtualAnchorBoneIndex = virtualAnchorBoneIndex;
            VirtualLocalOffset = virtualLocalOffset;
        }

        public int BoneIndex { get; }
        public int VirtualAnchorBoneIndex { get; }
        public Vector3 VirtualLocalOffset { get; }
        public float InverseMass { get; }
        public float Radius { get; }
        public ParticleRole Role { get; }
        public ContactBodyRegion Region { get; }
        public Vector3 Position { get; set; }
        public Vector3 PrevPosition { get; set; }
        public Vector3 Velocity { get; set; }
        public Vector3 ContactNormal { get; set; }
        public bool HadContact { get; set; }
    }

    internal readonly record struct DistanceConstraint(
        int IndexA,
        int IndexB,
        float RestLength,
        float MinLength,
        float MaxLength,
        float Stiffness,
        bool IsRange);

    internal readonly record struct SwingConeConstraint(
        int GrandParentIndex,
        int JointIndex,
        int ChildIndex,
        float MaxAngleRadians);

    internal readonly record struct HingeConstraint(
        int UpperIndex,
        int MidIndex,
        int LowerIndex);

    internal sealed class SimulatedBone
    {
        public SimulatedBone(
            int boneIndex,
            string boneName,
            int particleIndex,
            int childParticleIndex,
            int parentSimulatedSlot,
            bool isRootHips,
            Quaternion triggerWorldRotation,
            Vector3 localBoneAxis)
        {
            BoneIndex = boneIndex;
            BoneName = boneName;
            ParticleIndex = particleIndex;
            ChildParticleIndex = childParticleIndex;
            ParentSimulatedSlot = parentSimulatedSlot;
            IsRootHips = isRootHips;
            TriggerWorldRotation = triggerWorldRotation;
            CurrentWorldRotation = triggerWorldRotation;
            LocalBoneAxis = localBoneAxis;
        }

        public int BoneIndex { get; }
        public string BoneName { get; }
        public int ParticleIndex { get; }
        public int ChildParticleIndex { get; }
        public int ParentSimulatedSlot { get; }
        public bool IsRootHips { get; }
        public Quaternion TriggerWorldRotation { get; }
        public Vector3 LocalBoneAxis { get; }
        public Quaternion CurrentWorldRotation { get; set; }
        public Quaternion LastDeltaFromPrev { get; set; } = Quaternion.Identity;
    }

    internal sealed class RuntimeRagdollRig
    {
        public RuntimeRagdollRig(
            List<RagdollParticle> particles,
            List<DistanceConstraint> distanceConstraints,
            List<SwingConeConstraint> swingCones,
            List<HingeConstraint> kneeHinges,
            List<HingeConstraint> elbowHinges,
            List<(int, int)> selfCollisionPairs,
            List<(int IndexA, int IndexB)> limbSegments,
            List<ContactCapsule> contactCapsules,
            List<SimulatedBone> simulatedBones,
            int hipsParticleIndex,
            int torsoUpParticleIndex,
            int leftHipParticleIndex,
            int rightHipParticleIndex,
            int chestParticleIndex,
            int chestUpParticleIndex,
            int leftShoulderParticleIndex,
            int rightShoulderParticleIndex,
            int chestBoneSlot,
            Quaternion triggerHipsFrame,
            Quaternion triggerChestFrame,
            Vector3 pelvisLocalForward)
        {
            Particles = particles;
            DistanceConstraints = distanceConstraints;
            SwingCones = swingCones;
            KneeHinges = kneeHinges;
            ElbowHinges = elbowHinges;
            SelfCollisionPairs = selfCollisionPairs;
            LimbSegments = limbSegments;
            ContactCapsules = contactCapsules;
            SimulatedBones = simulatedBones;
            HipsParticleIndex = hipsParticleIndex;
            TorsoUpParticleIndex = torsoUpParticleIndex;
            LeftHipParticleIndex = leftHipParticleIndex;
            RightHipParticleIndex = rightHipParticleIndex;
            ChestParticleIndex = chestParticleIndex;
            ChestUpParticleIndex = chestUpParticleIndex;
            LeftShoulderParticleIndex = leftShoulderParticleIndex;
            RightShoulderParticleIndex = rightShoulderParticleIndex;
            ChestBoneSlot = chestBoneSlot;
            TriggerHipsFrame = triggerHipsFrame;
            TriggerChestFrame = triggerChestFrame;
            PelvisLocalForward = pelvisLocalForward;
        }

        public List<RagdollParticle> Particles { get; }
        public List<DistanceConstraint> DistanceConstraints { get; }
        public List<SwingConeConstraint> SwingCones { get; }
        public List<HingeConstraint> KneeHinges { get; }
        public List<HingeConstraint> ElbowHinges { get; }
        public List<(int, int)> SelfCollisionPairs { get; }
        public List<(int IndexA, int IndexB)> LimbSegments { get; }
        public List<ContactCapsule> ContactCapsules { get; }
        public List<SimulatedBone> SimulatedBones { get; }
        public int HipsParticleIndex { get; }
        public int TorsoUpParticleIndex { get; }
        public int LeftHipParticleIndex { get; }
        public int RightHipParticleIndex { get; }
        public int ChestParticleIndex { get; }
        public int ChestUpParticleIndex { get; }
        public int LeftShoulderParticleIndex { get; }
        public int RightShoulderParticleIndex { get; }
        public int ChestBoneSlot { get; }
        public Quaternion TriggerHipsFrame { get; }
        public Quaternion TriggerChestFrame { get; }
        public Vector3 PelvisLocalForward { get; }
    }

    /// <summary>
    /// Uniform 3D spatial hash grid for fast deterministic triangle broadphase queries on imported scenery meshes.
    /// </summary>
    internal sealed class SpatialTriangleGrid
    {
        private readonly float _invCellSize;
        private readonly Dictionary<(int X, int Y, int Z), List<int>> _cells = [];
        private readonly List<int> _largeTriangles = [];
        private readonly IReadOnlyList<RagdollTriangleCollider> _triangles;
        private readonly int[] _visitedStamp;
        private readonly List<RagdollTriangleCollider> _queryBuffer = [];
        private int _stamp;

        public SpatialTriangleGrid(IReadOnlyList<RagdollTriangleCollider> triangles, float cellSize)
        {
            _triangles = triangles;
            _invCellSize = 1f / MathF.Max(0.1f, cellSize);
            _visitedStamp = new int[triangles.Count];

            for (var i = 0; i < triangles.Count; i++)
            {
                var tri = triangles[i];
                var minX = ToCell(tri.BoundsMin.X);
                var maxX = ToCell(tri.BoundsMax.X);
                var minY = ToCell(tri.BoundsMin.Y);
                var maxY = ToCell(tri.BoundsMax.Y);
                var minZ = ToCell(tri.BoundsMin.Z);
                var maxZ = ToCell(tri.BoundsMax.Z);

                // Route large triangles (e.g. room floor/wall quads) into a fast AABB-checked list
                // instead of flooding thousands of spatial cells.
                if ((long)(maxX - minX + 1) * (maxY - minY + 1) * (maxZ - minZ + 1) > 512)
                {
                    _largeTriangles.Add(i);
                    continue;
                }

                for (var x = minX; x <= maxX; x++)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        for (var z = minZ; z <= maxZ; z++)
                        {
                            var key = (x, y, z);
                            if (!_cells.TryGetValue(key, out var list))
                            {
                                list = [];
                                _cells[key] = list;
                            }

                            list.Add(i);
                        }
                    }
                }
            }
        }

        public IReadOnlyList<RagdollTriangleCollider> Query(Vector3 min, Vector3 max)
        {
            _queryBuffer.Clear();
            _stamp++;
            if (_stamp == int.MaxValue)
            {
                Array.Clear(_visitedStamp, 0, _visitedStamp.Length);
                _stamp = 1;
            }

            for (var i = 0; i < _largeTriangles.Count; i++)
            {
                var triIdx = _largeTriangles[i];
                _visitedStamp[triIdx] = _stamp;
                _queryBuffer.Add(_triangles[triIdx]);
            }

            var minX = ToCell(min.X);
            var maxX = ToCell(max.X);
            var minY = ToCell(min.Y);
            var maxY = ToCell(max.Y);
            var minZ = ToCell(min.Z);
            var maxZ = ToCell(max.Z);

            for (var x = minX; x <= maxX; x++)
            {
                for (var y = minY; y <= maxY; y++)
                {
                    for (var z = minZ; z <= maxZ; z++)
                    {
                        if (!_cells.TryGetValue((x, y, z), out var list))
                            continue;

                        for (var k = 0; k < list.Count; k++)
                        {
                            var triIdx = list[k];
                            if (_visitedStamp[triIdx] == _stamp)
                                continue;

                            _visitedStamp[triIdx] = _stamp;
                            _queryBuffer.Add(_triangles[triIdx]);
                        }
                    }
                }
            }

            return _queryBuffer;
        }

        private int ToCell(float v) => (int)MathF.Floor(v * _invCellSize);
    }
}
