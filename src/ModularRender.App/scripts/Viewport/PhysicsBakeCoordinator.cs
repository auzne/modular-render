using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using ModularRender.Core.Timeline;
using NumVector3 = System.Numerics.Vector3;

namespace ModularRender.App.Viewport;

/// <summary>
/// Coordinates deterministic physics &amp; foot-locking cache fingerprinting, lazy auto-baking, manual rebake invalidation,
/// runtime status reporting, and baked pose overlay for Foot-Locking IK, coupled multi-character Contact Physics,
/// single/multi-actor XPBD Ragdoll, Soft-Tissue Physics, and SpringBone Secondary Motion.
/// </summary>
public sealed class PhysicsBakeCoordinator
{
    private string _expectedCoupledContactKey = string.Empty;
    private CoupledCharacterBakeResult _coupledBakeResult = CoupledCharacterBakeResult.Empty;
    private int _manualContactRevision;
    private readonly List<ContactIkTarget> _footLockTargetScratch = new(2);

    /// <summary>
    /// Chronological contact impacts detected during the latest coupled multi-character bake.
    /// </summary>
    public IReadOnlyList<ContactImpactEvent> LatestContactImpacts => _coupledBakeResult.ImpactEvents;

    /// <summary>
    /// Optional provider supplying world-space prop boxes &amp; scenery triangles for deterministic ragdoll &amp; soft-tissue baking.
    /// </summary>
    public Func<RagdollWorldColliderSet>? WorldColliderProvider { get; set; }

    internal void SyncPhysicsCacheKeys(
        CompiledTimeline compiledTimeline,
        IReadOnlyDictionary<string, CharacterStageController.RuntimeActor> actors)
    {
        var anyContactEnabled = false;
        var anyRagdollEnabled = false;
        var anySoftTissuePropCollide = false;
        for (var i = 0; i < compiledTimeline.CharacterTracks.Count; i++)
        {
            var t = compiledTimeline.CharacterTracks[i].Track;
            if (t.ContactPhysics is { Enabled: true })
                anyContactEnabled = true;
            if (RagdollSpanEvaluator.HasAnyEnabledSpan(t))
                anyRagdollEnabled = true;
            if (t.SoftTissue is { Enabled: true, CollideWithProps: true })
                anySoftTissuePropCollide = true;
        }

        var useCoupledContactMode = compiledTimeline.CharacterTracks.Count >= 2 && (anyContactEnabled || anyRagdollEnabled);
        var sharedColliderFingerprint = (anyContactEnabled || anyRagdollEnabled || anySoftTissuePropCollide)
            ? (WorldColliderProvider?.Invoke().Fingerprint ?? string.Empty)
            : string.Empty;

        var expectedCoupledKey = useCoupledContactMode
            ? ComputeCoupledContactCacheKey(compiledTimeline, actors, sharedColliderFingerprint)
            : string.Empty;

        if (!string.Equals(_expectedCoupledContactKey, expectedCoupledKey, StringComparison.Ordinal))
        {
            _expectedCoupledContactKey = expectedCoupledKey;
            _coupledBakeResult = CoupledCharacterBakeResult.Empty;
        }

        foreach (var compiledChar in compiledTimeline.CharacterTracks)
        {
            var track = compiledChar.Track;
            if (!actors.TryGetValue(track.TrackId, out var actor))
                continue;

            var expectedFootLockKey = ComputeFootLockCacheKey(
                actor,
                compiledChar,
                compiledTimeline.TotalDuration,
                compiledTimeline.FrameRate);
            if (!string.Equals(actor.ExpectedFootLockKey, expectedFootLockKey, StringComparison.Ordinal))
            {
                actor.ExpectedFootLockKey = expectedFootLockKey;
                actor.BakedFootLockTrack = null;
                actor.BakedFootLockKey = string.Empty;
                actor.EffectiveBakedFootLockSettings = null;
            }

            var colliderFingerprint = RagdollSpanEvaluator.HasAnyEnabledSpan(track)
                ? sharedColliderFingerprint
                : string.Empty;

            var expectedRagdollKey = useCoupledContactMode
                ? expectedCoupledKey
                : ComputeRagdollCacheKey(actor, compiledChar, compiledTimeline.TotalDuration, colliderFingerprint);
            if (!string.Equals(actor.ExpectedRagdollKey, expectedRagdollKey, StringComparison.Ordinal))
            {
                actor.ExpectedRagdollKey = expectedRagdollKey;
                actor.BakedRagdollSpans.Clear();
                actor.BakedRagdollKey = string.Empty;
            }

            var expectedSoftTissueKey = ComputeSoftTissueCacheKey(
                actor,
                compiledChar,
                compiledTimeline,
                expectedRagdollKey,
                expectedFootLockKey,
                track.SoftTissue is { Enabled: true, CollideWithProps: true } ? sharedColliderFingerprint : string.Empty);
            if (!string.Equals(actor.ExpectedSoftTissueKey, expectedSoftTissueKey, StringComparison.Ordinal))
            {
                actor.ExpectedSoftTissueKey = expectedSoftTissueKey;
                actor.BakedSoftTissue = SoftTissueBakeResult.Empty;
            }

            var expectedBakeKey = ComputeSecondaryMotionCacheKey(
                actor,
                compiledChar,
                compiledTimeline.TotalDuration,
                expectedRagdollKey,
                expectedSoftTissueKey,
                expectedFootLockKey);
            if (!string.Equals(actor.ExpectedBakeKey, expectedBakeKey, StringComparison.Ordinal))
            {
                actor.ExpectedBakeKey = expectedBakeKey;
                actor.BakedSecondaryMotion = null;
            }
        }
    }

    internal void EnsureAllPhysicsBaked(
        TimelineEvaluationSample sample,
        CompiledTimeline? compiledTimeline,
        IReadOnlyDictionary<string, CharacterStageController.RuntimeActor> actors)
    {
        // Pass 0.0: Auto-bake deterministic Foot-Locking stance tracks on demand whenever invalidated.
        foreach (var charState in sample.CharacterStates)
        {
            if (!actors.TryGetValue(charState.TrackId, out var actor))
                continue;

            if (charState.IsVisible && !charState.IsMuted)
                EnsureFootLockingBaked(actor, compiledTimeline);
        }

        // Pass 0a: Auto-bake deterministic coupled multi-character Contact Physics + Ragdoll (or single-actor Ragdoll).
        if (!string.IsNullOrEmpty(_expectedCoupledContactKey))
        {
            EnsureCoupledContactBaked(compiledTimeline, actors);
        }
        else
        {
            foreach (var charState in sample.CharacterStates)
            {
                if (!actors.TryGetValue(charState.TrackId, out var actor))
                    continue;

                if (charState.IsVisible && !charState.IsMuted)
                    EnsureRagdollBaked(actor, compiledTimeline);
            }
        }

        // Pass 0b: Auto-bake deterministic Soft-Tissue physics (layered on top of animation/IK/ragdoll/contact).
        foreach (var charState in sample.CharacterStates)
        {
            if (!actors.TryGetValue(charState.TrackId, out var actor))
                continue;

            if (charState.IsVisible && !charState.IsMuted)
                EnsureSoftTissueBaked(actor, compiledTimeline, actors);
        }

        // Pass 0c: Auto-bake deterministic secondary motion (SpringBone) on demand whenever invalidated
        // (layered on top of ragdoll & soft-tissue poses, automatically skipping any bone claimed by Soft-Tissue).
        foreach (var charState in sample.CharacterStates)
        {
            if (!actors.TryGetValue(charState.TrackId, out var actor))
                continue;

            if (charState.IsVisible && !charState.IsMuted)
                EnsureSecondaryMotionBaked(actor, compiledTimeline);
        }
    }

    internal void ForceRebakeSecondaryMotion(
        IReadOnlyDictionary<string, CharacterStageController.RuntimeActor> actors,
        string? trackId = null)
    {
        if (!string.IsNullOrWhiteSpace(trackId))
        {
            if (actors.TryGetValue(trackId, out var actor))
            {
                actor.ManualBakeRevision++;
                actor.BakedSecondaryMotion = null;
                actor.ExpectedBakeKey = $"{actor.ExpectedBakeKey}#rev{actor.ManualBakeRevision}";
            }

            return;
        }

        foreach (var actor in actors.Values)
        {
            actor.ManualBakeRevision++;
            actor.BakedSecondaryMotion = null;
            actor.ExpectedBakeKey = $"{actor.ExpectedBakeKey}#rev{actor.ManualBakeRevision}";
        }
    }

    internal void ForceRebakeSoftTissue(
        IReadOnlyDictionary<string, CharacterStageController.RuntimeActor> actors,
        string? trackId = null)
    {
        if (!string.IsNullOrWhiteSpace(trackId))
        {
            if (actors.TryGetValue(trackId, out var actor))
            {
                actor.ManualSoftTissueRevision++;
                actor.BakedSoftTissue = SoftTissueBakeResult.Empty;
                actor.ExpectedSoftTissueKey = $"{actor.ExpectedSoftTissueKey}#strev{actor.ManualSoftTissueRevision}";
                actor.ManualBakeRevision++;
                actor.BakedSecondaryMotion = null;
                actor.ExpectedBakeKey = $"{actor.ExpectedBakeKey}#rev{actor.ManualBakeRevision}";
            }

            return;
        }

        foreach (var actor in actors.Values)
        {
            actor.ManualSoftTissueRevision++;
            actor.BakedSoftTissue = SoftTissueBakeResult.Empty;
            actor.ExpectedSoftTissueKey = $"{actor.ExpectedSoftTissueKey}#strev{actor.ManualSoftTissueRevision}";
            actor.ManualBakeRevision++;
            actor.BakedSecondaryMotion = null;
            actor.ExpectedBakeKey = $"{actor.ExpectedBakeKey}#rev{actor.ManualBakeRevision}";
        }
    }

    internal void ForceRebakeRagdoll(
        IReadOnlyDictionary<string, CharacterStageController.RuntimeActor> actors,
        string? trackId = null)
    {
        if (!string.IsNullOrEmpty(_expectedCoupledContactKey))
        {
            ForceRebakeContactPhysics(actors);
            return;
        }

        if (!string.IsNullOrWhiteSpace(trackId))
        {
            if (actors.TryGetValue(trackId, out var actor))
            {
                actor.ManualRagdollRevision++;
                actor.BakedRagdollSpans.Clear();
                actor.BakedRagdollKey = string.Empty;
                actor.ExpectedRagdollKey = $"{actor.ExpectedRagdollKey}#rrev{actor.ManualRagdollRevision}";
                actor.ManualSoftTissueRevision++;
                actor.BakedSoftTissue = SoftTissueBakeResult.Empty;
                actor.ExpectedSoftTissueKey = $"{actor.ExpectedSoftTissueKey}#strev{actor.ManualSoftTissueRevision}";
                actor.ManualBakeRevision++;
                actor.BakedSecondaryMotion = null;
                actor.ExpectedBakeKey = $"{actor.ExpectedBakeKey}#rev{actor.ManualBakeRevision}";
            }

            return;
        }

        foreach (var actor in actors.Values)
        {
            actor.ManualRagdollRevision++;
            actor.BakedRagdollSpans.Clear();
            actor.BakedRagdollKey = string.Empty;
            actor.ExpectedRagdollKey = $"{actor.ExpectedRagdollKey}#rrev{actor.ManualRagdollRevision}";
            actor.ManualSoftTissueRevision++;
            actor.BakedSoftTissue = SoftTissueBakeResult.Empty;
            actor.ExpectedSoftTissueKey = $"{actor.ExpectedSoftTissueKey}#strev{actor.ManualSoftTissueRevision}";
            actor.ManualBakeRevision++;
            actor.BakedSecondaryMotion = null;
            actor.ExpectedBakeKey = $"{actor.ExpectedBakeKey}#rev{actor.ManualBakeRevision}";
        }
    }

    internal void ForceRebakeContactPhysics(
        IReadOnlyDictionary<string, CharacterStageController.RuntimeActor> actors)
    {
        _manualContactRevision++;
        _coupledBakeResult = CoupledCharacterBakeResult.Empty;
        if (!string.IsNullOrEmpty(_expectedCoupledContactKey))
            _expectedCoupledContactKey = $"{_expectedCoupledContactKey}#crev{_manualContactRevision}";

        foreach (var actor in actors.Values)
        {
            actor.ManualRagdollRevision++;
            actor.BakedRagdollSpans.Clear();
            actor.BakedRagdollKey = string.Empty;
            actor.ExpectedRagdollKey = !string.IsNullOrEmpty(_expectedCoupledContactKey)
                ? _expectedCoupledContactKey
                : $"{actor.ExpectedRagdollKey}#rrev{actor.ManualRagdollRevision}";
            actor.ManualSoftTissueRevision++;
            actor.BakedSoftTissue = SoftTissueBakeResult.Empty;
            actor.ExpectedSoftTissueKey = $"{actor.ExpectedSoftTissueKey}#strev{actor.ManualSoftTissueRevision}";
            actor.ManualBakeRevision++;
            actor.BakedSecondaryMotion = null;
            actor.ExpectedBakeKey = $"{actor.ExpectedBakeKey}#rev{actor.ManualBakeRevision}";
        }
    }

    internal SecondaryMotionActorStatus BuildActorStatus(CharacterStageController.RuntimeActor actor)
    {
        var rigDef = actor.Rig.SecondaryMotionRig;
        var cache = actor.BakedSecondaryMotion;
        var chains = new SecondaryMotionChainInfo[rigDef.Chains.Count];
        for (var i = 0; i < rigDef.Chains.Count; i++)
        {
            var c = rigDef.Chains[i];
            chains[i] = new SecondaryMotionChainInfo(c.Name, c.EffectiveCategory, c.Joints.Count);
        }

        var meshPartNames = new string[actor.Rig.MeshParts.Count];
        for (var i = 0; i < actor.Rig.MeshParts.Count; i++)
            meshPartNames[i] = actor.Rig.MeshParts[i].PartName;

        var ragdollStatus = BuildRagdollStatus(actor);
        var contactStatus = BuildContactPhysicsStatus(actor);
        var softTissueStatus = BuildSoftTissueStatus(actor);

        return new SecondaryMotionActorStatus(
            HasSimulationData: rigDef.HasSimulationData,
            SourceFormat: rigDef.SourceFormat,
            ChainCount: rigDef.Chains.Count,
            JointCount: rigDef.TotalJointCount,
            ColliderCount: rigDef.Colliders.Count,
            IsBaked: cache is { IsEmpty: false },
            BakedFrameCount: cache?.FrameCount ?? 0,
            BakedFps: cache?.SampleFps ?? actor.Track.SecondaryMotion.SimulationFps,
            Chains: chains,
            MeshPartNames: meshPartNames,
            MeshPartPresets: actor.Rig.MeshPartPresets,
            RagdollStatus: ragdollStatus,
            ContactPhysicsStatus: contactStatus,
            SoftTissueStatus: softTissueStatus);
    }

    internal bool IsActorDynamicallySimulatedAtTime(
        CharacterStageController.RuntimeActor actor,
        float timeSeconds,
        float totalTimelineDuration)
    {
        if (!string.IsNullOrEmpty(_expectedCoupledContactKey) &&
            _coupledBakeResult.TracksByCharacterId.TryGetValue(actor.TrackId, out var coupledTrack) &&
            coupledTrack.SampleBlendWeight(timeSeconds) > 0.05f)
        {
            return true;
        }

        return RagdollSpanEvaluator.EvaluateAtTime(actor.Track, timeSeconds, totalTimelineDuration).IsActive;
    }

    internal void ApplyBakedRagdollAtTime(
        CharacterStageController.RuntimeActor actor,
        float timeSeconds,
        float totalTimelineDuration)
    {
        if (!string.IsNullOrEmpty(_expectedCoupledContactKey))
        {
            if (!_coupledBakeResult.TracksByCharacterId.TryGetValue(actor.TrackId, out var coupledTrack) ||
                coupledTrack.Cache.IsEmpty)
            {
                return;
            }

            var weight = coupledTrack.SampleBlendWeight(timeSeconds);
            if (weight <= 1e-4f)
                return;

            if (actor.Player.ApplyBakedBonePoseCache(coupledTrack.Cache, timeSeconds, weight) > 0)
                actor.Player.ApplyBoneInheritanceRules();
            return;
        }

        if (actor.BakedRagdollSpans.Count == 0)
            return;

        var eval = RagdollSpanEvaluator.EvaluateAtTime(actor.Track, timeSeconds, totalTimelineDuration);
        if (!eval.IsActive || eval.ActiveSpan is null)
            return;

        if (!actor.BakedRagdollSpans.TryGetValue(eval.ActiveSpan.SpanId, out var cache) || cache.IsEmpty)
            return;

        if (actor.Player.ApplyBakedBonePoseCache(cache, timeSeconds, eval.BlendWeight) > 0)
            actor.Player.ApplyBoneInheritanceRules();
    }

    internal static void ApplyBakedSoftTissueAtTime(
        CharacterStageController.RuntimeActor actor,
        float timeSeconds)
    {
        var baked = actor.BakedSoftTissue;
        if (!baked.HasBakedData)
        {
            actor.SoftTissueFallback.DeactivateShaderFallback();
            return;
        }

        if (baked.BonePoseCache is { IsEmpty: false } boneCache)
        {
            if (actor.Player.ApplyBakedBonePoseCache(boneCache, timeSeconds) > 0)
                actor.Player.ApplyBoneInheritanceRules();
        }

        if (!baked.FallbackCache.IsEmpty)
            actor.SoftTissueFallback.ApplyAtTime(baked.FallbackCache, timeSeconds);
        else
            actor.SoftTissueFallback.DeactivateShaderFallback();
    }

    internal static void ApplyBakedSecondaryMotionAtTime(
        CharacterStageController.RuntimeActor actor,
        float timeSeconds)
    {
        var cueState = CharacterStateCueEvaluator.EvaluateAtTime(actor.Track, timeSeconds);
        if (!cueState.PhysicsEnabled)
            return;

        if (actor.BakedSecondaryMotion is { IsEmpty: false } bakedCache)
            actor.Player.ApplyBakedBonePoseCache(bakedCache, timeSeconds);
    }

    internal static string ComputeCustomBonesFingerprint(IReadOnlyList<string>? customBones)
    {
        if (customBones is null || customBones.Count == 0)
            return string.Empty;

        return string.Join(",", customBones
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Select(b => b.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b, StringComparer.OrdinalIgnoreCase));
    }

    private RagdollActorStatus BuildRagdollStatus(CharacterStageController.RuntimeActor actor)
    {
        var spans = actor.Track.RagdollSpans;
        var enabledCount = 0;
        for (var i = 0; i < spans.Count; i++)
        {
            if (spans[i].Enabled)
                enabledCount++;
        }

        var isCoupled = !string.IsNullOrEmpty(_expectedCoupledContactKey);
        if (isCoupled)
        {
            var coupledBaked = string.Equals(_coupledBakeResult.CacheKey, _expectedCoupledContactKey, StringComparison.Ordinal);
            var hasCoupledTrack = _coupledBakeResult.TracksByCharacterId.TryGetValue(actor.TrackId, out var cTrack);
            return new RagdollActorStatus(
                SpanCount: spans.Count,
                EnabledSpanCount: enabledCount,
                IsBaked: coupledBaked && (hasCoupledTrack || enabledCount == 0),
                BakedSpanCount: coupledBaked ? enabledCount : 0,
                TotalBakedFrames: hasCoupledTrack ? cTrack!.Cache.FrameCount : 0,
                SimulatedBoneCount: hasCoupledTrack ? cTrack!.Cache.BoneCount : 0,
                PropColliderCount: actor.LastRagdollPropColliderCount,
                SceneryTriangleCount: actor.LastRagdollSceneryTriangleCount);
        }

        var totalFrames = 0;
        var simBones = 0;
        foreach (var baked in actor.BakedRagdollSpans.Values)
        {
            totalFrames += baked.FrameCount;
            if (baked.BoneCount > simBones)
                simBones = baked.BoneCount;
        }

        return new RagdollActorStatus(
            SpanCount: spans.Count,
            EnabledSpanCount: enabledCount,
            IsBaked: actor.BakedRagdollSpans.Count > 0 && string.Equals(actor.BakedRagdollKey, actor.ExpectedRagdollKey, StringComparison.Ordinal),
            BakedSpanCount: actor.BakedRagdollSpans.Count,
            TotalBakedFrames: totalFrames,
            SimulatedBoneCount: simBones,
            PropColliderCount: actor.LastRagdollPropColliderCount,
            SceneryTriangleCount: actor.LastRagdollSceneryTriangleCount);
    }

    private ContactPhysicsActorStatus BuildContactPhysicsStatus(CharacterStageController.RuntimeActor actor)
    {
        var enabled = actor.Track.ContactPhysics?.Enabled ?? false;
        var isCoupled = !string.IsNullOrEmpty(_expectedCoupledContactKey);
        var isBaked = isCoupled && string.Equals(_coupledBakeResult.CacheKey, _expectedCoupledContactKey, StringComparison.Ordinal);

        var received = 0;
        var bumps = 0;
        var recoils = 0;
        var knockdowns = 0;
        var events = _coupledBakeResult.ImpactEvents;
        for (var i = 0; i < events.Count; i++)
        {
            var evt = events[i];
            if (!string.Equals(evt.ReceiverTrackId, actor.TrackId, StringComparison.Ordinal))
                continue;

            received++;
            switch (evt.ReactionKind)
            {
                case ContactReactionKind.Bump:
                    bumps++;
                    break;
                case ContactReactionKind.ActiveRecoil:
                    recoils++;
                    break;
                case ContactReactionKind.Knockdown:
                    knockdowns++;
                    break;
            }
        }

        return new ContactPhysicsActorStatus(
            Enabled: enabled,
            IsCoupledModeActive: isCoupled,
            IsBaked: isBaked,
            ReceivedImpactCount: received,
            BumpCount: bumps,
            RecoilCount: recoils,
            KnockdownCount: knockdowns,
            SceneImpactCount: events.Count);
    }

    private static SoftTissueActorStatus BuildSoftTissueStatus(CharacterStageController.RuntimeActor actor)
    {
        var cfg = actor.Track.SoftTissue ?? new CharacterSoftTissueSettings();
        var profile = actor.SoftTissueProfile;
        var bones = new SoftTissueBoneInfo[profile.BoneNodes.Count];
        for (var i = 0; i < profile.BoneNodes.Count; i++)
        {
            var n = profile.BoneNodes[i];
            bones[i] = new SoftTissueBoneInfo(n.BoneName, n.Region, n.Side, n.ChainDepth);
        }

        var baked = actor.BakedSoftTissue;
        var isBaked = cfg.Enabled &&
                      !string.IsNullOrEmpty(actor.ExpectedSoftTissueKey) &&
                      string.Equals(baked.CacheKey, actor.ExpectedSoftTissueKey, StringComparison.Ordinal) &&
                      baked.HasBakedData;

        var frameCount = baked.BonePoseCache is { IsEmpty: false } bc
            ? bc.FrameCount
            : baked.FallbackCache.FrameCount;
        var fps = baked.BonePoseCache is { IsEmpty: false } bc2
            ? bc2.SampleFps
            : (!baked.FallbackCache.IsEmpty ? baked.FallbackCache.SampleFps : cfg.SimulationFps);

        return new SoftTissueActorStatus(
            Enabled: cfg.Enabled,
            DiscoveredBoneCount: profile.BoneNodes.Count,
            DiscoveredBlendShapeCount: profile.BlendShapes.Count,
            BreastBoneCount: profile.CountBonesInRegion(SoftTissueRegion.Breasts),
            GluteBoneCount: profile.CountBonesInRegion(SoftTissueRegion.Glutes),
            BellyBoneCount: profile.CountBonesInRegion(SoftTissueRegion.Belly),
            ThighBoneCount: profile.CountBonesInRegion(SoftTissueRegion.Thighs),
            CustomBoneCount: profile.CountBonesInRegion(SoftTissueRegion.Custom),
            IsBaked: isBaked,
            BakedBoneCount: isBaked ? baked.SimulatedBoneCount : 0,
            BakedVirtualZoneCount: isBaked ? baked.ActiveVirtualZoneCount : 0,
            BakedFrameCount: isBaked ? frameCount : 0,
            BakedFps: fps,
            ColliderContactCount: isBaked ? baked.ColliderContactCount : 0,
            UsingShaderFallback: isBaked && !baked.FallbackCache.IsEmpty && !actor.SoftTissueFallback.HasBlendShapeTargets,
            UsingBlendShapeFallback: isBaked && !baked.FallbackCache.IsEmpty && actor.SoftTissueFallback.HasBlendShapeTargets,
            Bones: bones);
    }

    private void EnsureCoupledContactBaked(
        CompiledTimeline? timeline,
        IReadOnlyDictionary<string, CharacterStageController.RuntimeActor> actors)
    {
        if (timeline is null || string.IsNullOrEmpty(_expectedCoupledContactKey))
            return;

        if (string.Equals(_coupledBakeResult.CacheKey, _expectedCoupledContactKey, StringComparison.Ordinal))
            return;

        var duration = MathF.Max(0f, timeline.TotalDuration);
        var colliders = WorldColliderProvider?.Invoke() ?? RagdollWorldColliderSet.Empty;

        var actorInputs = new List<ContactPhysicsActorInput>(timeline.CharacterTracks.Count);
        var participatingActors = new List<CharacterStageController.RuntimeActor>(timeline.CharacterTracks.Count);

        for (var i = 0; i < timeline.CharacterTracks.Count; i++)
        {
            var ct = timeline.CharacterTracks[i].Track;
            if (!ct.Visible || ct.Muted || !actors.TryGetValue(ct.TrackId, out var actor))
                continue;

            actor.LastRagdollPropColliderCount = colliders.PropBoxes.Count;
            actor.LastRagdollSceneryTriangleCount = colliders.SceneryTriangles.Count;
            participatingActors.Add(actor);
            actorInputs.Add(new ContactPhysicsActorInput(
                ct.TrackId,
                ct.ContactPhysics ?? new CharacterContactPhysicsSettings(),
                ct.RagdollSpans ?? [],
                actor.RagdollSkeletonAdapter));
        }

        if (actorInputs.Count == 0)
        {
            _coupledBakeResult = new CoupledCharacterBakeResult(
                _expectedCoupledContactKey,
                new Dictionary<string, CoupledCharacterBakedTrack>(StringComparer.Ordinal),
                []);
            return;
        }

        var solver = new MultiCharacterContactSolver();
        _coupledBakeResult = solver.BakeScene(
            _expectedCoupledContactKey,
            actorInputs,
            timeline.SyncGroups,
            colliders,
            duration,
            sampleTime =>
            {
                var eval = timeline.Evaluate(sampleTime);
                for (var a = 0; a < participatingActors.Count; a++)
                {
                    var actor = participatingActors[a];
                    if (!eval.CharactersByTrackId.TryGetValue(actor.TrackId, out var charState))
                        continue;

                    var wt = charState.WorldTransform;
                    var skelWorld = ComputeSkeletonWorldTransform(wt, actor.SkeletonLocalToRoot);

                    actor.RagdollSkeletonAdapter.UpdateWorldTransform(skelWorld, wt.Scale);
                    if (charState.IsVisible && !charState.IsMuted)
                        actor.Player.ApplyEvaluatedState(charState, skelWorld, wt.Scale);
                    else
                        actor.Rig.Skeleton.ResetBonePoses();
                }
            });
    }

    private void EnsureRagdollBaked(
        CharacterStageController.RuntimeActor actor,
        CompiledTimeline? timeline)
    {
        if (!RagdollSpanEvaluator.HasAnyEnabledSpan(actor.Track))
        {
            actor.BakedRagdollSpans.Clear();
            actor.BakedRagdollKey = string.Empty;
            return;
        }

        if (timeline is null)
            return;

        var cacheKey = actor.ExpectedRagdollKey;
        if (string.Equals(actor.BakedRagdollKey, cacheKey, StringComparison.Ordinal) &&
            actor.BakedRagdollSpans.Count > 0)
        {
            return;
        }

        actor.BakedRagdollSpans.Clear();

        var duration = MathF.Max(0f, timeline.TotalDuration);
        var trackId = actor.TrackId;
        var colliders = WorldColliderProvider?.Invoke() ?? RagdollWorldColliderSet.Empty;
        actor.LastRagdollPropColliderCount = colliders.PropBoxes.Count;
        actor.LastRagdollSceneryTriangleCount = colliders.SceneryTriangles.Count;

        var solver = new RagdollSolver();
        var orderedSpans = actor.Track.RagdollSpans
            .Where(s => s.Enabled)
            .OrderBy(s => s.StartTime)
            .ThenBy(s => s.SpanId, StringComparer.Ordinal)
            .ToArray();

        for (var s = 0; s < orderedSpans.Length; s++)
        {
            var span = orderedSpans[s];
            var effectiveEnd = span.GetEffectiveEndTime(duration);
            var spanCacheKey = $"{cacheKey}#span:{span.SpanId}";

            var baked = solver.BakeSpan(
                spanCacheKey,
                span,
                actor.RagdollSkeletonAdapter,
                colliders,
                effectiveEnd,
                sampleTime =>
                {
                    var eval = timeline.Evaluate(sampleTime);
                    EvaluatedCharacterState? charState = null;
                    for (var i = 0; i < eval.CharacterStates.Count; i++)
                    {
                        if (string.Equals(eval.CharacterStates[i].TrackId, trackId, StringComparison.Ordinal))
                        {
                            charState = eval.CharacterStates[i];
                            break;
                        }
                    }

                    if (charState is null)
                        return;

                    var wt = charState.WorldTransform;
                    var skelWorld = ComputeSkeletonWorldTransform(wt, actor.SkeletonLocalToRoot);

                    actor.RagdollSkeletonAdapter.UpdateWorldTransform(skelWorld, wt.Scale);
                    if (charState.IsVisible && !charState.IsMuted)
                        actor.Player.ApplyEvaluatedState(charState, skelWorld, wt.Scale);
                    else
                        actor.Rig.Skeleton.ResetBonePoses();
                });

            if (baked is { IsEmpty: false })
                actor.BakedRagdollSpans[span.SpanId] = baked;
        }

        actor.BakedRagdollKey = cacheKey;
    }

    private void EnsureSoftTissueBaked(
        CharacterStageController.RuntimeActor actor,
        CompiledTimeline? timeline,
        IReadOnlyDictionary<string, CharacterStageController.RuntimeActor> actors)
    {
        var settings = actor.Track.SoftTissue ?? new CharacterSoftTissueSettings();
        if (!settings.Enabled || settings.GlobalIntensity <= 1e-4f || timeline is null)
        {
            actor.BakedSoftTissue = SoftTissueBakeResult.Empty;
            return;
        }

        var cacheKey = actor.ExpectedSoftTissueKey;
        if (string.IsNullOrEmpty(cacheKey) ||
            string.Equals(actor.BakedSoftTissue.CacheKey, cacheKey, StringComparison.Ordinal))
        {
            return;
        }

        var duration = MathF.Max(0f, timeline.TotalDuration);
        var trackId = actor.TrackId;
        var worldColliders = settings.CollideWithProps
            ? (WorldColliderProvider?.Invoke() ?? RagdollWorldColliderSet.Empty)
            : RagdollWorldColliderSet.Empty;

        List<CharacterStageController.RuntimeActor>? otherActors = null;
        if (settings.CollideWithOtherCharacters && actors.Count >= 2)
        {
            otherActors = new List<CharacterStageController.RuntimeActor>(actors.Count - 1);
            foreach (var other in actors.Values)
            {
                if (!string.Equals(other.TrackId, trackId, StringComparison.Ordinal) &&
                    other.Track.Visible && !other.Track.Muted)
                {
                    otherActors.Add(other);
                }
            }
        }

        var externalCapsuleScratch = new List<SoftTissueCapsuleCollider>(24);
        Func<float, IReadOnlyList<SoftTissueCapsuleCollider>>? externalColliderProvider = null;
        if (otherActors is { Count: > 0 })
        {
            externalColliderProvider = sampleTime =>
            {
                externalCapsuleScratch.Clear();
                var eval = timeline.Evaluate(sampleTime);
                for (var o = 0; o < otherActors.Count; o++)
                {
                    var other = otherActors[o];
                    if (!eval.CharactersByTrackId.TryGetValue(other.TrackId, out var otherState) ||
                        !otherState.IsVisible || otherState.IsMuted)
                    {
                        continue;
                    }

                    var owt = otherState.WorldTransform;
                    var oSkelWorld = ComputeSkeletonWorldTransform(owt, other.SkeletonLocalToRoot);

                    other.SoftTissueSkeletonAdapter.UpdateWorldTransform(oSkelWorld, owt.Scale);
                    other.Player.ApplyEvaluatedState(otherState, oSkelWorld, owt.Scale);
                    ApplyFootLockingAtTime(other, otherState, oSkelWorld, sampleTime, duration);
                    ApplyBakedRagdollAtTime(other, sampleTime, duration);
                    SoftTissueSolver.ExtractCharacterBodyCapsules(other.SoftTissueSkeletonAdapter, externalCapsuleScratch, isSelfBody: false);
                }

                return externalCapsuleScratch;
            };
        }

        var solver = new SoftTissueSolver();
        actor.BakedSoftTissue = solver.BakeTimeline(
            cacheKey,
            actor.SoftTissueProfile,
            actor.SoftTissueSkeletonAdapter,
            settings,
            worldColliders,
            duration,
            sampleTime =>
            {
                var eval = timeline.Evaluate(sampleTime);
                if (!eval.CharactersByTrackId.TryGetValue(trackId, out var charState))
                    return;

                var wt = charState.WorldTransform;
                var skelWorld = ComputeSkeletonWorldTransform(wt, actor.SkeletonLocalToRoot);

                actor.SoftTissueSkeletonAdapter.UpdateWorldTransform(skelWorld, wt.Scale);
                if (charState.IsVisible && !charState.IsMuted)
                {
                    actor.Player.ApplyEvaluatedState(charState, skelWorld, wt.Scale);
                    ApplyFootLockingAtTime(actor, charState, skelWorld, sampleTime, duration);
                    ApplyBakedRagdollAtTime(actor, sampleTime, duration);
                }
                else
                {
                    actor.Rig.Skeleton.ResetBonePoses();
                }
            },
            externalColliderProvider);
    }

    private void EnsureSecondaryMotionBaked(
        CharacterStageController.RuntimeActor actor,
        CompiledTimeline? timeline)
    {
        var rigDef = actor.Rig.SecondaryMotionRig;
        if (!rigDef.HasSimulationData)
        {
            actor.BakedSecondaryMotion = null;
            return;
        }

        // Exclude any SpringBone chain whose bones are actively simulated by Soft-Tissue Physics
        // (e.g., VRM/MMD chest chains) so the two solvers never double-simulate or fight over the same bones.
        HashSet<string>? softTissueClaimedChains = null;
        if (actor.Track.SoftTissue is { Enabled: true } &&
            actor.BakedSoftTissue.BonePoseCache is { IsEmpty: false } stCache)
        {
            var claimedBones = new HashSet<string>(stCache.BoneNames, StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < rigDef.Chains.Count; c++)
            {
                var chain = rigDef.Chains[c];
                for (var j = 0; j < chain.Joints.Count; j++)
                {
                    if (claimedBones.Contains(chain.Joints[j].BoneName))
                    {
                        softTissueClaimedChains ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        softTissueClaimedChains.Add(chain.Name);
                        break;
                    }
                }
            }
        }

        var allChainNames = new string[rigDef.Chains.Count];
        for (var i = 0; i < rigDef.Chains.Count; i++)
            allChainNames[i] = rigDef.Chains[i].Name;

        if (!CharacterStateCueEvaluator.HasAnyActivePhysicsAcrossTimeline(actor.Track, allChainNames))
        {
            actor.BakedSecondaryMotion = null;
            return;
        }

        if (timeline is null)
            return;

        var cacheKey = actor.ExpectedBakeKey;
        if (actor.BakedSecondaryMotion is not null &&
            string.Equals(actor.BakedSecondaryMotion.CacheKey, cacheKey, StringComparison.Ordinal))
        {
            return;
        }

        var duration = MathF.Max(0f, timeline.TotalDuration);
        var settings = actor.Track.SecondaryMotion;
        var trackId = actor.TrackId;
        var track = actor.Track;
        var hasPhysicsCues = track.StateCues.Any(c => c.HasPhysicsOverrides);

        Func<float, string, bool>? isChainActiveAtTime = null;
        if (hasPhysicsCues || softTissueClaimedChains is not null)
        {
            var lastEvalTime = float.NaN;
            EvaluatedCharacterStateSnapshot? lastEvalSnap = null;
            isChainActiveAtTime = (sampleTime, chainName) =>
            {
                if (softTissueClaimedChains is not null && softTissueClaimedChains.Contains(chainName))
                    return false;

                if (lastEvalSnap is null || MathF.Abs(sampleTime - lastEvalTime) > 1e-6f)
                {
                    lastEvalTime = sampleTime;
                    lastEvalSnap = CharacterStateCueEvaluator.EvaluateAtTime(track, sampleTime);
                }

                return lastEvalSnap.IsPhysicsChainActive(chainName);
            };
        }

        var solver = new SpringBoneSolver();
        actor.BakedSecondaryMotion = solver.BakeTimeline(
            cacheKey,
            rigDef,
            actor.SpringSkeletonAdapter,
            settings,
            duration,
            sampleTime =>
            {
                var eval = timeline.Evaluate(sampleTime);
                EvaluatedCharacterState? charState = null;
                for (var i = 0; i < eval.CharacterStates.Count; i++)
                {
                    if (string.Equals(eval.CharacterStates[i].TrackId, trackId, StringComparison.Ordinal))
                    {
                        charState = eval.CharacterStates[i];
                        break;
                    }
                }

                if (charState is null)
                    return;

                var wt = charState.WorldTransform;
                var skelWorld = ComputeSkeletonWorldTransform(wt, actor.SkeletonLocalToRoot);

                actor.SpringSkeletonAdapter.UpdateWorldTransform(skelWorld, wt.Scale);
                if (charState.IsVisible && !charState.IsMuted)
                {
                    actor.Player.ApplyEvaluatedState(charState, skelWorld, wt.Scale);
                    ApplyFootLockingAtTime(actor, charState, skelWorld, sampleTime, duration);
                    ApplyBakedRagdollAtTime(actor, sampleTime, duration);
                    if (actor.Track.SoftTissue is { Enabled: true } &&
                        actor.BakedSoftTissue.BonePoseCache is { IsEmpty: false } stBoneCache)
                    {
                        actor.Player.ApplyBakedBonePoseCache(stBoneCache, sampleTime);
                    }
                }
                else
                {
                    actor.Rig.Skeleton.ResetBonePoses();
                }
            },
            isChainActiveAtTime);
    }

    internal void ApplyFootLockingAtTime(
        CharacterStageController.RuntimeActor actor,
        EvaluatedCharacterState charState,
        Transform3D skelWorld,
        float timeSeconds,
        float totalTimelineDuration)
    {
        if (actor.Track.FootLocking is not { Enabled: true } ||
            actor.BakedFootLockTrack is not { SampleCount: > 0 } baked ||
            actor.EffectiveBakedFootLockSettings is not FootLockingSettings effectiveSettings ||
            !actor.Player.HasValidLegIkChains)
        {
            return;
        }

        if (IsActorDynamicallySimulatedAtTime(actor, timeSeconds, totalTimelineDuration))
            return;

        var hasLeft = actor.Player.TryGetLimbEndWorldPosition(ContactIkLimb.LeftFoot, skelWorld, out var leftFootGodot);
        var hasRight = actor.Player.TryGetLimbEndWorldPosition(ContactIkLimb.RightFoot, skelWorld, out var rightFootGodot);
        if (!hasLeft && !hasRight)
            return;

        var leftFootWorld = hasLeft
            ? new NumVector3(leftFootGodot.X, leftFootGodot.Y, leftFootGodot.Z)
            : new NumVector3(0f, float.PositiveInfinity, 0f);
        var rightFootWorld = hasRight
            ? new NumVector3(rightFootGodot.X, rightFootGodot.Y, rightFootGodot.Z)
            : new NumVector3(0f, float.PositiveInfinity, 0f);

        NumVector3? leftBendHint = actor.Player.TryGetKneePoleHintWorld(ContactIkLimb.LeftFoot, skelWorld, out var leftBendGodot)
            ? new NumVector3(leftBendGodot.X, leftBendGodot.Y, leftBendGodot.Z)
            : null;
        NumVector3? rightBendHint = actor.Player.TryGetKneePoleHintWorld(ContactIkLimb.RightFoot, skelWorld, out var rightBendGodot)
            ? new NumVector3(rightBendGodot.X, rightBendGodot.Y, rightBendGodot.Z)
            : null;

        var fwd = charState.WorldTransform.GetForwardVector();
        var fwdNum = new NumVector3(fwd.X, fwd.Y, fwd.Z);
        var evaluated = baked.SampleAtTime(timeSeconds);

        var count = FootLockingSolver.BuildIkTargets(
            evaluated,
            leftFootWorld,
            rightFootWorld,
            fwdNum,
            effectiveSettings,
            _footLockTargetScratch,
            leftBendHint,
            rightBendHint);

        if (count > 0)
            actor.Player.ApplyFootLockIkTargets(_footLockTargetScratch, skelWorld);
    }

    private static void EnsureFootLockingBaked(
        CharacterStageController.RuntimeActor actor,
        CompiledTimeline? timeline)
    {
        var rawSettings = actor.Track.FootLocking;
        if (rawSettings is not { Enabled: true } || !actor.Player.HasValidLegIkChains || timeline is null)
        {
            actor.BakedFootLockTrack = null;
            actor.BakedFootLockKey = string.Empty;
            actor.EffectiveBakedFootLockSettings = null;
            return;
        }

        var cacheKey = actor.ExpectedFootLockKey;
        if (actor.BakedFootLockTrack is not null &&
            string.Equals(actor.BakedFootLockKey, cacheKey, StringComparison.Ordinal))
        {
            return;
        }

        var effectiveSettings = ResolveEffectiveFootLockSettings(actor, rawSettings);
        var duration = MathF.Max(0f, timeline.TotalDuration);
        var bakeFps = Math.Clamp(timeline.FrameRate, 24, 60);
        var dt = 1f / bakeFps;
        var frameCount = Math.Max(1, (int)MathF.Ceiling(duration * bakeFps) + 1);
        var frames = new List<FootFramePose>(frameCount);
        var trackId = actor.TrackId;

        for (var i = 0; i < frameCount; i++)
        {
            var sampleTime = i == frameCount - 1 ? duration : MathF.Min(duration, i * dt);
            var eval = timeline.Evaluate(sampleTime);
            if (!eval.CharactersByTrackId.TryGetValue(trackId, out var charState))
                continue;

            var wt = charState.WorldTransform;
            var skelWorld = ComputeSkeletonWorldTransform(wt, actor.SkeletonLocalToRoot);
            if (charState.IsVisible && !charState.IsMuted)
                actor.Player.ApplyEvaluatedState(charState, skelWorld, wt.Scale);
            else
                actor.Rig.Skeleton.ResetBonePoses();

            var hasLeft = actor.Player.TryGetLimbEndWorldPosition(ContactIkLimb.LeftFoot, skelWorld, out var leftWorld);
            var hasRight = actor.Player.TryGetLimbEndWorldPosition(ContactIkLimb.RightFoot, skelWorld, out var rightWorld);
            var leftNum = hasLeft
                ? new NumVector3(leftWorld.X, leftWorld.Y, leftWorld.Z)
                : new NumVector3(wt.Position.X, wt.Position.Y + effectiveSettings.FootSoleOffset, wt.Position.Z);
            var rightNum = hasRight
                ? new NumVector3(rightWorld.X, rightWorld.Y, rightWorld.Z)
                : new NumVector3(wt.Position.X, wt.Position.Y + effectiveSettings.FootSoleOffset, wt.Position.Z);

            frames.Add(new FootFramePose(sampleTime, leftNum, rightNum));
        }

        actor.EffectiveBakedFootLockSettings = effectiveSettings;
        actor.BakedFootLockTrack = FootLockingSolver.Bake(frames, effectiveSettings);
        actor.BakedFootLockKey = cacheKey;
    }

    private static FootLockingSettings ResolveEffectiveFootLockSettings(
        CharacterStageController.RuntimeActor actor,
        FootLockingSettings rawSettings)
    {
        if (MathF.Abs(rawSettings.FootSoleOffset) > 1e-4f || actor.RestFootSoleOffset <= 1e-4f)
            return rawSettings;

        var scale = float.IsFinite(actor.Track.InitialTransform.Scale)
            ? Math.Clamp(actor.Track.InitialTransform.Scale, 0.1f, 10f)
            : 1f;
        return rawSettings with { FootSoleOffset = actor.RestFootSoleOffset * scale };
    }

    private static string ComputeFootLockCacheKey(
        CharacterStageController.RuntimeActor actor,
        CompiledCharacterTrack compiledChar,
        float totalTimelineDuration,
        int frameRate)
    {
        var cfg = actor.Track.FootLocking;
        if (cfg is not { Enabled: true })
            return string.Empty;

        var sb = new StringBuilder(256);
        sb.Append("fl#").Append(actor.ModelPath).Append('|')
          .Append(actor.BoneMappingOverridesKey).Append('|')
          .Append(actor.RestFootSoleOffset.ToString("F4", CultureInfo.InvariantCulture)).Append('|')
          .Append(frameRate.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(totalTimelineDuration.ToString("F3", CultureInfo.InvariantCulture)).Append('|')
          .Append(cfg.ComputeFingerprint()).Append('|');
        AppendTrackTransformAndMotionFingerprint(sb, actor.Track);
        AppendLayersFingerprint(sb, compiledChar);
        return sb.ToString();
    }

    private string ComputeCoupledContactCacheKey(
        CompiledTimeline timeline,
        IReadOnlyDictionary<string, CharacterStageController.RuntimeActor> actors,
        string colliderFingerprint)
    {
        var sb = new StringBuilder(512);
        sb.Append("coupled#").Append(_manualContactRevision).Append('|')
          .Append(timeline.TotalDuration.ToString("F3", CultureInfo.InvariantCulture)).Append('|')
          .Append(colliderFingerprint).Append('|');

        for (var i = 0; i < timeline.SyncGroups.Count; i++)
        {
            var sg = timeline.SyncGroups[i];
            sb.Append("SG:").Append(sg.SyncId).Append(':')
              .Append(sg.LeaderCharacterTrackId).Append('>')
              .Append(sg.FollowerCharacterTrackId).Append('@')
              .Append(sg.StartTime.ToString("F3", CultureInfo.InvariantCulture)).Append('-')
              .Append(sg.EndTime.ToString("F3", CultureInfo.InvariantCulture)).Append(';');
        }

        for (var i = 0; i < timeline.CharacterTracks.Count; i++)
        {
            var compiledChar = timeline.CharacterTracks[i];
            var track = compiledChar.Track;
            actors.TryGetValue(track.TrackId, out var actor);
            sb.Append("C:").Append(track.TrackId).Append('|')
              .Append(actor?.ModelPath ?? string.Empty).Append('|')
              .Append(track.Visible ? 'V' : 'H').Append(track.Muted ? 'M' : 'A').Append('|')
              .Append((track.ContactPhysics ?? new CharacterContactPhysicsSettings()).ComputeFingerprint()).Append('|')
              .Append(RagdollSpanEvaluator.ComputeSpansFingerprint(track, timeline.TotalDuration)).Append('|');
            AppendTrackTransformAndMotionFingerprint(sb, track);
            AppendLayersFingerprint(sb, compiledChar);
            sb.Append("||");
        }

        return sb.ToString();
    }

    private static string ComputeRagdollCacheKey(
        CharacterStageController.RuntimeActor actor,
        CompiledCharacterTrack compiledChar,
        float totalTimelineDuration,
        string colliderFingerprint)
    {
        var spansFingerprint = RagdollSpanEvaluator.ComputeSpansFingerprint(actor.Track, totalTimelineDuration);
        if (string.IsNullOrEmpty(spansFingerprint))
            return string.Empty;

        var sb = new StringBuilder(320);
        sb.Append(actor.ModelPath).Append('|')
          .Append(actor.ManualRagdollRevision).Append('|')
          .Append(totalTimelineDuration.ToString("F3", CultureInfo.InvariantCulture)).Append('|')
          .Append(spansFingerprint).Append('|')
          .Append(colliderFingerprint).Append('|');
        AppendTrackTransformAndMotionFingerprint(sb, actor.Track);
        AppendLayersFingerprint(sb, compiledChar);
        return sb.ToString();
    }

    private static string ComputeSoftTissueCacheKey(
        CharacterStageController.RuntimeActor actor,
        CompiledCharacterTrack compiledChar,
        CompiledTimeline timeline,
        string expectedRagdollKey,
        string expectedFootLockKey,
        string propColliderFingerprint)
    {
        var cfg = actor.Track.SoftTissue ?? new CharacterSoftTissueSettings();
        if (!cfg.Enabled || cfg.GlobalIntensity <= 1e-4f)
            return string.Empty;

        var sb = new StringBuilder(384);
        sb.Append("st#").Append(actor.ModelPath).Append('|')
          .Append(actor.ManualSoftTissueRevision).Append('|')
          .Append(timeline.TotalDuration.ToString("F3", CultureInfo.InvariantCulture)).Append('|')
          .Append(cfg.ComputeFingerprint()).Append('|')
          .Append(expectedRagdollKey).Append('|')
          .Append(expectedFootLockKey).Append('|')
          .Append(propColliderFingerprint).Append('|');
        AppendTrackTransformAndMotionFingerprint(sb, actor.Track);
        AppendLayersFingerprint(sb, compiledChar);

        if (cfg.CollideWithOtherCharacters && timeline.CharacterTracks.Count >= 2)
        {
            sb.Append("|OTHERS:");
            for (var i = 0; i < timeline.CharacterTracks.Count; i++)
            {
                var otherChar = timeline.CharacterTracks[i];
                var ot = otherChar.Track;
                if (string.Equals(ot.TrackId, actor.TrackId, StringComparison.Ordinal))
                    continue;
                if (!ot.Visible || ot.Muted)
                    continue;

                sb.Append(ot.TrackId).Append('(')
                  .Append(ot.InitialTransform.Position.X.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                  .Append(ot.InitialTransform.Position.Y.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                  .Append(ot.InitialTransform.Position.Z.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                  .Append(ot.InitialTransform.YawDegrees.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
                  .Append(ot.InitialTransform.Scale.ToString("F2", CultureInfo.InvariantCulture)).Append('|')
                  .Append(TransformCueEvaluator.ComputeFingerprint(ot.TransformCues)).Append('|')
                  .Append(PathSplineEvaluator.ComputeFingerprint(ot.PathSplines)).Append('|');
                AppendLayersFingerprint(sb, otherChar);
                sb.Append(");");
            }
        }

        return sb.ToString();
    }

    private static string ComputeSecondaryMotionCacheKey(
        CharacterStageController.RuntimeActor actor,
        CompiledCharacterTrack compiledChar,
        float totalTimelineDuration,
        string expectedRagdollKey,
        string expectedSoftTissueKey,
        string expectedFootLockKey)
    {
        var sb = new StringBuilder(256);
        sb.Append(actor.ModelPath).Append('|')
          .Append(actor.ManualBakeRevision).Append('|')
          .Append(totalTimelineDuration.ToString("F3", CultureInfo.InvariantCulture)).Append('|')
          .Append(actor.Track.SecondaryMotion.ComputeFingerprint()).Append('|')
          .Append(CharacterStateCueEvaluator.ComputePhysicsCuesFingerprint(actor.Track)).Append('|')
          .Append(expectedRagdollKey).Append('|')
          .Append(expectedSoftTissueKey).Append('|')
          .Append(expectedFootLockKey).Append('|');
        AppendTrackTransformAndMotionFingerprint(sb, actor.Track);
        AppendLayersFingerprint(sb, compiledChar);
        return sb.ToString();
    }

    private static void AppendTrackTransformAndMotionFingerprint(StringBuilder sb, CharacterTrack track)
    {
        sb.Append(track.InitialTransform.Position.X.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(track.InitialTransform.Position.Y.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(track.InitialTransform.Position.Z.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(track.InitialTransform.PitchDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(track.InitialTransform.YawDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(track.InitialTransform.RollDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(track.InitialTransform.Scale.ToString("F3", CultureInfo.InvariantCulture)).Append('|')
          .Append(track.EnableRootMotion ? '1' : '0').Append('|')
          .Append(track.ScaleRootMotionWithCharacterScale ? '1' : '0').Append('|')
          .Append(TransformCueEvaluator.ComputeFingerprint(track.TransformCues)).Append('|')
          .Append(PathSplineEvaluator.ComputeFingerprint(track.PathSplines)).Append('|');
    }

    private static void AppendLayersFingerprint(StringBuilder sb, CompiledCharacterTrack compiledChar)
    {
        for (var l = 0; l < compiledChar.Layers.Count; l++)
        {
            var layer = compiledChar.Layers[l];
            sb.Append('L').Append(l).Append(':')
              .Append(layer.Layer.Muted ? 'M' : 'A')
              .Append(layer.Layer.StartOffsetSeconds.ToString("F3", CultureInfo.InvariantCulture))
              .Append(layer.Layer.LoopLayer ? 'R' : 'O');
            var segs = layer.CompiledGraphTrack.Segments;
            for (var s = 0; s < segs.Count; s++)
            {
                var seg = segs[s];
                sb.Append('(')
                  .Append(seg.AnimationId).Append(',')
                  .Append(seg.StartTime.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                  .Append(seg.Duration.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                  .Append(seg.Speed.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                  .Append(seg.Mirror ? '1' : '0').Append(',')
                  .Append(seg.PropAnchorTarget?.PropId ?? string.Empty).Append(':')
                  .Append(seg.PropAnchorTarget?.AnchorId ?? string.Empty)
                  .Append(')');
            }
        }
    }

    private static Transform3D ComputeSkeletonWorldTransform(SceneTransform wt, Transform3D skeletonLocalToRoot)
    {
        var rootBasis = Basis.FromEuler(
                new Vector3(Mathf.DegToRad(wt.PitchDegrees), Mathf.DegToRad(wt.YawDegrees), Mathf.DegToRad(wt.RollDegrees)),
                EulerOrder.Yxz)
            .Scaled(Vector3.One * wt.Scale);
        var rootWorld = new Transform3D(rootBasis, new Vector3(wt.Position.X, wt.Position.Y, wt.Position.Z));
        return rootWorld * skeletonLocalToRoot;
    }
}
