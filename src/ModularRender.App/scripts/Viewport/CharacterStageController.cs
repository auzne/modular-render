using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using ModularRender.Core.Timeline;
using NumVector3 = System.Numerics.Vector3;

namespace ModularRender.App.Viewport;

/// <summary>
/// Per-chain summary exposed to the Character Inspector for granular per-part physics toggling.
/// </summary>
public readonly record struct SecondaryMotionChainInfo(
    string Name,
    string Category,
    int JointCount);

/// <summary>
/// Live deterministic ragdoll status summary for a runtime character actor (used by Character &amp; Ragdoll Inspectors).
/// </summary>
public readonly record struct RagdollActorStatus(
    int SpanCount,
    int EnabledSpanCount,
    bool IsBaked,
    int BakedSpanCount,
    int TotalBakedFrames,
    int SimulatedBoneCount,
    int PropColliderCount,
    int SceneryTriangleCount);

/// <summary>
/// Live deterministic character-to-character contact physics summary for a runtime character actor.
/// </summary>
public readonly record struct ContactPhysicsActorStatus(
    bool Enabled,
    bool IsCoupledModeActive,
    bool IsBaked,
    int ReceivedImpactCount,
    int BumpCount,
    int RecoilCount,
    int KnockdownCount,
    int SceneImpactCount);

/// <summary>
/// Per-bone summary exposed to the Character Inspector for granular soft-tissue toggling.
/// </summary>
public readonly record struct SoftTissueBoneInfo(
    string BoneName,
    SoftTissueRegion Region,
    SoftTissueSide Side,
    int ChainDepth);

/// <summary>
/// Live deterministic soft-tissue status summary for a runtime character actor.
/// </summary>
public readonly record struct SoftTissueActorStatus(
    bool Enabled,
    int DiscoveredBoneCount,
    int DiscoveredBlendShapeCount,
    int BreastBoneCount,
    int GluteBoneCount,
    int BellyBoneCount,
    int ThighBoneCount,
    int CustomBoneCount,
    bool IsBaked,
    int BakedBoneCount,
    int BakedVirtualZoneCount,
    int BakedFrameCount,
    float BakedFps,
    int ColliderContactCount,
    bool UsingShaderFallback,
    bool UsingBlendShapeFallback,
    IReadOnlyList<SoftTissueBoneInfo> Bones);

/// <summary>
/// Live secondary-motion, ragdoll, contact-physics, soft-tissue &amp; mesh-part inventory summary for a runtime character actor.
/// </summary>
public readonly record struct SecondaryMotionActorStatus(
    bool HasSimulationData,
    string SourceFormat,
    int ChainCount,
    int JointCount,
    int ColliderCount,
    bool IsBaked,
    int BakedFrameCount,
    float BakedFps,
    IReadOnlyList<SecondaryMotionChainInfo> Chains,
    IReadOnlyList<string> MeshPartNames,
    IReadOnlyList<CharacterMeshPartPreset> MeshPartPresets,
    RagdollActorStatus RagdollStatus = default,
    ContactPhysicsActorStatus ContactPhysicsStatus = default,
    SoftTissueActorStatus SoftTissueStatus = default);

/// <summary>
/// Manages multiple runtime 3D character rigs inside the <see cref="SubViewport"/>,
/// synchronizing <see cref="CharacterTrack"/> instances, deterministic skeletal poses,
/// auto-baked SpringBone secondary motion, world root transforms, and live <c>Head</c>/<c>Chest</c>
/// bone world positions for Director Assist cameras.
/// </summary>
public sealed class CharacterStageController
{
    private readonly Node _sceneParent;
    private readonly IGodotCharacterRigAdapter _rigAdapter;
    private readonly IPackAssetResolver _assetResolver;
    private readonly string? _fallbackHumanoidPath;

    private readonly Dictionary<string, RuntimeActor> _actors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CharacterBoneAnchors> _boneAnchorBuffer = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (RuntimeActor Actor, EvaluatedCharacterState State, Transform3D SkelWorld)> _actorWorldTransformBuffer = new(StringComparer.Ordinal);
    private readonly List<DeformationContactPoint> _deformationContactBuffer = [];
    private CompiledTimeline? _lastCompiledTimeline;
    private string _expectedCoupledContactKey = string.Empty;
    private CoupledCharacterBakeResult _coupledBakeResult = CoupledCharacterBakeResult.Empty;
    private int _manualContactRevision;

    public CharacterStageController(
        Node sceneParent,
        IGodotCharacterRigAdapter rigAdapter,
        IPackAssetResolver assetResolver,
        string? fallbackHumanoidPath)
    {
        _sceneParent = sceneParent ?? throw new ArgumentNullException(nameof(sceneParent));
        _rigAdapter = rigAdapter ?? throw new ArgumentNullException(nameof(rigAdapter));
        _assetResolver = assetResolver ?? throw new ArgumentNullException(nameof(assetResolver));
        _fallbackHumanoidPath = string.IsNullOrWhiteSpace(fallbackHumanoidPath) ? null : fallbackHumanoidPath;
    }

    public IReadOnlyDictionary<string, CharacterBoneAnchors> LatestBoneAnchors => _boneAnchorBuffer;

    /// <summary>
    /// Deterministic world-space character contact probes (hips, chest, head, feet, hands) with
    /// character <c>WeightKg</c> metadata for Step 5.2 Deterministic Object Deformation.
    /// </summary>
    public IReadOnlyList<DeformationContactPoint> LatestDeformationContacts => _deformationContactBuffer;

    /// <summary>
    /// Chronological contact impacts detected during the latest coupled multi-character bake
    /// (for Timeline impact markers &amp; Inspector summaries).
    /// </summary>
    public IReadOnlyList<ContactImpactEvent> LatestContactImpacts => _coupledBakeResult.ImpactEvents;

    /// <summary>
    /// Optional provider supplying world-space prop boxes &amp; scenery triangles for deterministic Step 3.5 ragdoll baking.
    /// </summary>
    public Func<RagdollWorldColliderSet>? WorldColliderProvider { get; set; }

    /// <summary>
    /// Ensures runtime 3D rigs match <paramref name="project"/>'s character tracks and binds compiled tracks.
    /// Returns true if any rig was added or removed.
    /// </summary>
    public bool SyncTracks(SceneProject project, CompiledTimeline compiledTimeline)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compiledTimeline);

        _lastCompiledTimeline = compiledTimeline;

        var desiredIds = new HashSet<string>(
            project.CharacterTracks.Select(t => t.TrackId),
            StringComparer.Ordinal);

        var removedIds = _actors.Keys.Where(id => !desiredIds.Contains(id)).ToArray();
        var changed = removedIds.Length > 0;

        foreach (var removedId in removedIds)
        {
            var actor = _actors[removedId];
            if (actor.Rig.RootNode.GetParent() is not null)
                actor.Rig.RootNode.GetParent().RemoveChild(actor.Rig.RootNode);
            actor.Rig.RootNode.QueueFree();
            _actors.Remove(removedId);
            _boneAnchorBuffer.Remove(removedId);
        }

        foreach (var compiledChar in compiledTimeline.CharacterTracks)
        {
            var track = compiledChar.Track;
            var modelPath = ResolveCharacterModelPath(track);
            if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
            {
                if (_actors.Remove(track.TrackId, out var missingActor))
                {
                    if (missingActor.Rig.RootNode.GetParent() is not null)
                        missingActor.Rig.RootNode.GetParent().RemoveChild(missingActor.Rig.RootNode);
                    missingActor.Rig.RootNode.QueueFree();
                    _boneAnchorBuffer.Remove(track.TrackId);
                }
                continue;
            }
            var boneOverridesKey = BoneRemapperAnalyzer.ComputeOverridesFingerprint(track.BoneMappingOverrides);

            if (!_actors.TryGetValue(track.TrackId, out var actor) ||
                !string.Equals(actor.ModelPath, modelPath, StringComparison.Ordinal) ||
                !string.Equals(actor.BoneMappingOverridesKey, boneOverridesKey, StringComparison.Ordinal))
            {
                if (actor is not null)
                {
                    if (actor.Rig.RootNode.GetParent() is not null)
                        actor.Rig.RootNode.GetParent().RemoveChild(actor.Rig.RootNode);
                    actor.Rig.RootNode.QueueFree();
                }

                var rig = _rigAdapter.LoadCharacter(modelPath, track.BoneMappingOverrides);
                rig.RootNode.Name = $"Actor_{track.TrackId}";
                _sceneParent.AddChild(rig.RootNode);

                var player = new CompiledTrackPlayer(rig, _rigAdapter, _assetResolver)
                {
                    ManageRootTransformInternally = false
                };

                var meshes = CollectMeshes(rig.RootNode);
                var chestBoneIdx = FindCanonicalBoneIndex(rig, HumanoidBone.Chest, HumanoidBone.UpperChest, HumanoidBone.Spine);
                var headBoneIdx = FindCanonicalBoneIndex(rig, HumanoidBone.Head, HumanoidBone.Neck, HumanoidBone.Chest);
                var hipsBoneIdx = FindCanonicalBoneIndex(rig, HumanoidBone.Hips);
                var leftFootBoneIdx = FindCanonicalBoneIndex(rig, HumanoidBone.LeftFoot, HumanoidBone.LeftToes, HumanoidBone.LeftLowerLeg);
                var rightFootBoneIdx = FindCanonicalBoneIndex(rig, HumanoidBone.RightFoot, HumanoidBone.RightToes, HumanoidBone.RightLowerLeg);
                var leftHandBoneIdx = FindCanonicalBoneIndex(rig, HumanoidBone.LeftHand, HumanoidBone.LeftLowerArm);
                var rightHandBoneIdx = FindCanonicalBoneIndex(rig, HumanoidBone.RightHand, HumanoidBone.RightLowerArm);
                var skeletonLocal = ComputeRelativeTransform(rig.RootNode, rig.Skeleton);
                var springAdapter = new GodotSpringBoneSkeletonAdapter(rig.Skeleton);
                var ragdollAdapter = new GodotRagdollSkeletonAdapter(rig);
                var softTissueAdapter = new GodotSoftTissueSkeletonAdapter(rig, meshes);
                var softTissueProfile = softTissueAdapter.DiscoverProfile(track.SoftTissue?.CustomBoneNames);
                var softTissueFallback = new SoftTissueFallbackController(rig, meshes, softTissueProfile);

                actor = new RuntimeActor(
                    track.TrackId,
                    modelPath,
                    boneOverridesKey,
                    rig,
                    player,
                    springAdapter,
                    ragdollAdapter,
                    softTissueAdapter,
                    softTissueProfile,
                    softTissueFallback,
                    meshes,
                    chestBoneIdx,
                    headBoneIdx,
                    hipsBoneIdx,
                    leftFootBoneIdx,
                    rightFootBoneIdx,
                    leftHandBoneIdx,
                    rightHandBoneIdx,
                    skeletonLocal);

                _actors[track.TrackId] = actor;
                changed = true;
            }

            actor.Track = track;
            actor.Player.SetTrack(compiledChar.CompiledGraphTrack.HasErrors ? null : compiledChar.CompiledGraphTrack);

            var customBonesKey = ComputeCustomBonesFingerprint(track.SoftTissue?.CustomBoneNames);
            if (!string.Equals(actor.CustomSoftTissueBonesKey, customBonesKey, StringComparison.Ordinal))
            {
                actor.CustomSoftTissueBonesKey = customBonesKey;
                actor.SoftTissueProfile = actor.SoftTissueSkeletonAdapter.DiscoverProfile(track.SoftTissue?.CustomBoneNames);
            }
        }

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
            ? ComputeCoupledContactCacheKey(compiledTimeline, sharedColliderFingerprint)
            : string.Empty;

        if (!string.Equals(_expectedCoupledContactKey, expectedCoupledKey, StringComparison.Ordinal))
        {
            _expectedCoupledContactKey = expectedCoupledKey;
            _coupledBakeResult = CoupledCharacterBakeResult.Empty;
        }

        foreach (var compiledChar in compiledTimeline.CharacterTracks)
        {
            var track = compiledChar.Track;
            if (!_actors.TryGetValue(track.TrackId, out var actor))
                continue;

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
                expectedSoftTissueKey);
            if (!string.Equals(actor.ExpectedBakeKey, expectedBakeKey, StringComparison.Ordinal))
            {
                actor.ExpectedBakeKey = expectedBakeKey;
                actor.BakedSecondaryMotion = null;
            }
        }

        return changed;
    }

    /// <summary>
    /// Deterministically applies all character poses and world transforms for <paramref name="sample"/>,
    /// returning live world-space <c>Head</c> and <c>Chest</c> bone anchors for Director Assist camera framing.
    /// </summary>
    public IReadOnlyDictionary<string, CharacterBoneAnchors> ApplyCharacterStates(
        TimelineEvaluationSample sample,
        Vector3? fallbackCameraWorldPos = null)
    {
        ArgumentNullException.ThrowIfNull(sample);
        _boneAnchorBuffer.Clear();
        _actorWorldTransformBuffer.Clear();
        var actorWorldTransforms = _actorWorldTransformBuffer;

        // Pass 0a: Auto-bake deterministic coupled multi-character Contact Physics + Ragdoll (or single-actor Ragdoll).
        if (!string.IsNullOrEmpty(_expectedCoupledContactKey))
        {
            EnsureCoupledContactBaked();
        }
        else
        {
            foreach (var charState in sample.CharacterStates)
            {
                if (!_actors.TryGetValue(charState.TrackId, out var actor))
                    continue;

                if (charState.IsVisible && !charState.IsMuted)
                    EnsureRagdollBaked(actor);
            }
        }

        // Pass 0b: Auto-bake deterministic Soft-Tissue physics (layered on top of animation/IK/ragdoll/contact).
        foreach (var charState in sample.CharacterStates)
        {
            if (!_actors.TryGetValue(charState.TrackId, out var actor))
                continue;

            if (charState.IsVisible && !charState.IsMuted)
                EnsureSoftTissueBaked(actor);
        }

        // Pass 0c: Auto-bake deterministic secondary motion (SpringBone) on demand whenever invalidated
        // (layered on top of ragdoll & soft-tissue poses, automatically skipping any bone claimed by Soft-Tissue).
        foreach (var charState in sample.CharacterStates)
        {
            if (!_actors.TryGetValue(charState.TrackId, out var actor))
                continue;

            if (charState.IsVisible && !charState.IsMuted)
                EnsureSecondaryMotionBaked(actor);
        }

        // Pass 1: Pose all characters (multi-layer + lip-sync + prop seat Contact IK + timed mesh part visibility).
        foreach (var charState in sample.CharacterStates)
        {
            if (!_actors.TryGetValue(charState.TrackId, out var actor))
                continue;

            actor.Rig.RootNode.Visible = charState.IsVisible;

            var cueState = CharacterStateCueEvaluator.EvaluateAtTime(actor.Track, sample.TimeSeconds);
            if (actor.Rig.MeshParts.Count > 0)
                actor.Rig.ApplyHiddenMeshParts(cueState.HiddenMeshParts);

            var wt = charState.WorldTransform;
            var rootBasis = Basis.FromEuler(
                    new Vector3(Mathf.DegToRad(wt.PitchDegrees), Mathf.DegToRad(wt.YawDegrees), Mathf.DegToRad(wt.RollDegrees)),
                    EulerOrder.Yxz)
                .Scaled(Vector3.One * wt.Scale);
            var rootWorld = new Transform3D(rootBasis, new Vector3(wt.Position.X, wt.Position.Y, wt.Position.Z));
            actor.Rig.RootNode.Transform = rootWorld;

            var skelWorld = rootWorld * actor.SkeletonLocalToRoot;
            if (charState.IsVisible && !charState.IsMuted)
                actor.Player.ApplyEvaluatedState(charState, skelWorld, wt.Scale);
            else
                actor.Rig.Skeleton.ResetBonePoses();

            actorWorldTransforms[charState.TrackId] = (actor, charState, skelWorld);
        }

        // Pass 2: Multi-character synchronized hand/limb Contact IK across differing character heights.
        for (var i = 0; i < sample.ActiveSyncPairs.Count; i++)
        {
            var sync = sample.ActiveSyncPairs[i];
            if (!sync.EnableHandContactIk || sync.Weight <= 1e-4f)
                continue;

            if (!actorWorldTransforms.TryGetValue(sync.LeaderCharacterTrackId, out var leaderEntry) ||
                !actorWorldTransforms.TryGetValue(sync.FollowerCharacterTrackId, out var followerEntry))
            {
                continue;
            }

            if (!leaderEntry.State.IsVisible || leaderEntry.State.IsMuted ||
                !followerEntry.State.IsVisible || followerEntry.State.IsMuted)
            {
                continue;
            }

            var totalDurForSync = _lastCompiledTimeline?.TotalDuration ?? 0f;
            if (IsActorDynamicallySimulatedAtTime(leaderEntry.Actor, sample.TimeSeconds, totalDurForSync) ||
                IsActorDynamicallySimulatedAtTime(followerEntry.Actor, sample.TimeSeconds, totalDurForSync))
            {
                continue;
            }

            if (!leaderEntry.Actor.Player.TryGetLimbEndWorldPosition(sync.LeaderContactLimb, leaderEntry.SkelWorld, out var leadHandWorld) ||
                !followerEntry.Actor.Player.TryGetLimbEndWorldPosition(sync.FollowerContactLimb, followerEntry.SkelWorld, out var followHandWorld))
            {
                continue;
            }

            var meetX = (leadHandWorld.X + followHandWorld.X) * 0.5f;
            var meetY = Mathf.Lerp(leadHandWorld.Y, followHandWorld.Y, sync.ContactHeightRatio);
            var meetZ = (leadHandWorld.Z + followHandWorld.Z) * 0.5f;
            var meetWorld = new NumVector3(meetX, meetY, meetZ);

            var leadFwd = leaderEntry.State.WorldTransform.GetForwardVector();
            var leadPole = new NumVector3(-leadFwd.X * 0.4f, -0.85f, -leadFwd.Z * 0.4f);
            leaderEntry.Actor.Player.ApplyContactIkTargets(
                [new ContactIkTarget(sync.LeaderContactLimb, meetWorld, leadPole, sync.Weight)],
                leaderEntry.SkelWorld,
                leaderEntry.State.WorldTransform.Scale);

            var followFwd = followerEntry.State.WorldTransform.GetForwardVector();
            var followPole = new NumVector3(-followFwd.X * 0.4f, -0.85f, -followFwd.Z * 0.4f);
            followerEntry.Actor.Player.ApplyContactIkTargets(
                [new ContactIkTarget(sync.FollowerContactLimb, meetWorld, followPole, sync.Weight)],
                followerEntry.SkelWorld,
                followerEntry.State.WorldTransform.Scale);
        }

        // Pass 2.2: Overlay deterministic baked Ragdoll spans (+ MMD D-bone inheritance) on top of posed skeletons.
        var totalTimelineDur = _lastCompiledTimeline?.TotalDuration ?? 0f;
        foreach (var (_, (actor, charState, _)) in actorWorldTransforms)
        {
            if (!charState.IsVisible || charState.IsMuted)
                continue;

            ApplyBakedRagdollAtTime(actor, sample.TimeSeconds, totalTimelineDur);
        }

        // Pass 2.4: Overlay deterministic baked Soft-Tissue physics (bones + boneless blendshape/shader fallback).
        foreach (var (_, (actor, charState, _)) in actorWorldTransforms)
        {
            if (!charState.IsVisible || charState.IsMuted || actor.Track.SoftTissue is not { Enabled: true })
            {
                actor.SoftTissueFallback.DeactivateShaderFallback();
                continue;
            }

            ApplyBakedSoftTissueAtTime(actor, sample.TimeSeconds);
        }

        // Pass 2.5: Overlay deterministic baked secondary motion (SpringBone hair/cloth) on top of posed/ragdolled skeletons.
        foreach (var (_, (actor, charState, _)) in actorWorldTransforms)
        {
            if (!charState.IsVisible || charState.IsMuted)
                continue;

            var cueState = CharacterStateCueEvaluator.EvaluateAtTime(actor.Track, sample.TimeSeconds);
            if (!cueState.PhysicsEnabled)
                continue;

            if (actor.BakedSecondaryMotion is { IsEmpty: false } bakedCache)
                actor.Player.ApplyBakedBonePoseCache(bakedCache, sample.TimeSeconds);
        }

        // Pass 2.6: Layer facial expressions, deterministic auto-blink, and eye/head look-at over posed actors & lip-sync.
        var preLookAtHeads = new Dictionary<string, SceneVec3>(actorWorldTransforms.Count, StringComparer.Ordinal);
        foreach (var (trackId, (actor, charState, skelWorld)) in actorWorldTransforms)
        {
            var headPos = actor.HeadBoneIndex >= 0
                ? ToSceneVec3(skelWorld * actor.Rig.Skeleton.GetBoneGlobalPose(actor.HeadBoneIndex).Origin)
                : charState.DefaultAnchors.WorldHeadPosition;
            preLookAtHeads[trackId] = headPos;
        }

        var cameraWorldTarget = sample.Camera.IsTrackEnabled && sample.Camera.HasActiveShot
            ? sample.Camera.Position
            : fallbackCameraWorldPos is Vector3 fbCam
                ? new SceneVec3(fbCam.X, fbCam.Y, fbCam.Z)
                : sample.Camera.Position;

        foreach (var (trackId, (actor, charState, skelWorld)) in actorWorldTransforms)
        {
            if (!charState.IsVisible || charState.IsMuted)
                continue;

            var expr = charState.FacialExpression;
            if (expr is null || !expr.IsActive)
                continue;

            var lookAt = SolveCharacterEyeLookAt(
                trackId,
                actor,
                expr,
                skelWorld,
                cameraWorldTarget,
                preLookAtHeads,
                sample.PropTransformsById);

            var isRagdolled = IsActorDynamicallySimulatedAtTime(actor, sample.TimeSeconds, totalTimelineDur);
            actor.Player.ApplyFacialExpressionAndGaze(
                expr,
                lipSyncActive: charState.LipSyncPose is { IsActive: true },
                lookAt,
                allowHeadTurn: !isRagdolled,
                skelWorld);
        }

        // Pass 3: Compute exact world-space Head and Chest bone positions + Step 5.2 deformation contact probes.
        _deformationContactBuffer.Clear();
        foreach (var (trackId, (actor, charState, skelWorld)) in actorWorldTransforms)
        {
            var wt = charState.WorldTransform;
            var chestWorld = actor.ChestBoneIndex >= 0
                ? ToSceneVec3(skelWorld * actor.Rig.Skeleton.GetBoneGlobalPose(actor.ChestBoneIndex).Origin)
                : charState.DefaultAnchors.WorldChestPosition;

            var headWorld = actor.HeadBoneIndex >= 0
                ? ToSceneVec3(skelWorld * actor.Rig.Skeleton.GetBoneGlobalPose(actor.HeadBoneIndex).Origin)
                : charState.DefaultAnchors.WorldHeadPosition;

            _boneAnchorBuffer[trackId] = new CharacterBoneAnchors(
                WorldRootPosition: wt.Position,
                WorldYawDegrees: wt.YawDegrees,
                WorldChestPosition: chestWorld,
                WorldHeadPosition: headWorld,
                Scale: wt.Scale);

            if (charState.IsVisible && !charState.IsMuted)
                AppendActorDeformationContacts(actor, wt, skelWorld, chestWorld, headWorld);
        }

        return _boneAnchorBuffer;
    }

    private static EyeLookAtResult SolveCharacterEyeLookAt(
        string selfTrackId,
        RuntimeActor actor,
        EvaluatedFacialExpressionState expr,
        Transform3D skelWorld,
        SceneVec3 cameraWorldPos,
        IReadOnlyDictionary<string, SceneVec3> actorHeadPositions,
        IReadOnlyDictionary<string, SceneTransform> propTransforms)
    {
        if (!expr.HasAnyLookAt)
            return default;

        actor.Player.TryGetHeadWorldFrame(
            skelWorld,
            out var headPos,
            out var headRight,
            out var headUp,
            out var headFwd);

        var headPosCore = ToSceneVec3(headPos);
        var headRightCore = ToSceneVec3(headRight);
        var headUpCore = ToSceneVec3(headUp);
        var headFwdCore = ToSceneVec3(headFwd);

        bool TryResolveSpec(LookAtTargetSpec spec, out SceneVec3 targetPos)
        {
            switch (spec.Mode)
            {
                case EyeLookAtTargetKind.Camera:
                    targetPos = cameraWorldPos;
                    return true;

                case EyeLookAtTargetKind.Character:
                    if (!string.IsNullOrWhiteSpace(spec.TargetId) &&
                        !string.Equals(spec.TargetId, selfTrackId, StringComparison.Ordinal) &&
                        actorHeadPositions.TryGetValue(spec.TargetId, out targetPos))
                    {
                        return true;
                    }
                    // Fallback: look at first other character if no explicit ID was chosen.
                    foreach (var (otherId, otherHead) in actorHeadPositions)
                    {
                        if (!string.Equals(otherId, selfTrackId, StringComparison.Ordinal))
                        {
                            targetPos = otherHead;
                            return true;
                        }
                    }
                    targetPos = default;
                    return false;

                case EyeLookAtTargetKind.Prop:
                    if (!string.IsNullOrWhiteSpace(spec.TargetId) &&
                        propTransforms.TryGetValue(spec.TargetId, out var propTx))
                    {
                        targetPos = new SceneVec3(propTx.Position.X, propTx.Position.Y + (0.65f * propTx.Scale), propTx.Position.Z);
                        return true;
                    }
                    targetPos = default;
                    return false;

                case EyeLookAtTargetKind.WorldPoint when spec.WorldPoint is SceneVec3 wp:
                    targetPos = wp;
                    return true;

                default:
                    targetPos = default;
                    return false;
            }
        }

        var hasPrimary = TryResolveSpec(expr.PrimaryLookAt, out var primaryPos);
        SceneVec3 prevPos = default;
        var hasPrev = expr.LookAtTransitionAlpha < 0.999f && TryResolveSpec(expr.PreviousLookAt, out prevPos);

        if (!hasPrimary && !hasPrev)
            return default;

        SceneVec3 finalTarget;
        float finalWeight;
        if (hasPrimary && hasPrev)
        {
            var a = expr.LookAtTransitionAlpha;
            finalTarget = new SceneVec3(
                prevPos.X + ((primaryPos.X - prevPos.X) * a),
                prevPos.Y + ((primaryPos.Y - prevPos.Y) * a),
                prevPos.Z + ((primaryPos.Z - prevPos.Z) * a));
            finalWeight = 1f;
        }
        else if (hasPrimary)
        {
            finalTarget = primaryPos;
            finalWeight = expr.LookAtTransitionAlpha;
        }
        else
        {
            finalTarget = prevPos;
            finalWeight = 1f - expr.LookAtTransitionAlpha;
        }

        return EyeLookAtSolver.Solve(
            headPosCore,
            headRightCore,
            headUpCore,
            headFwdCore,
            finalTarget,
            finalWeight,
            expr.HeadFollowWeight,
            expr.EyeMaxYawDegrees,
            expr.EyeMaxPitchDegrees,
            expr.HeadMaxYawDegrees,
            expr.HeadMaxPitchDegrees);
    }

    private void AppendActorDeformationContacts(
        RuntimeActor actor,
        SceneTransform wt,
        Transform3D skelWorld,
        SceneVec3 chestWorld,
        SceneVec3 headWorld)
    {
        var scale = float.IsFinite(wt.Scale) && wt.Scale > 0.05f ? wt.Scale : 1.0f;
        var weightKg = actor.Track.GetEffectiveWeightKg();
        var skel = actor.Rig.Skeleton;

        void TryAddBone(int boneIndex, float baseRadius, float loadFraction)
        {
            if (boneIndex < 0 || boneIndex >= skel.GetBoneCount())
                return;
            var worldPos = skelWorld * skel.GetBoneGlobalPose(boneIndex).Origin;
            _deformationContactBuffer.Add(new DeformationContactPoint(
                actor.TrackId,
                ToSceneVec3(worldPos),
                baseRadius * scale,
                weightKg,
                loadFraction));
        }

        if (actor.HipsBoneIndex >= 0)
            TryAddBone(actor.HipsBoneIndex, 0.22f, 1.0f);
        else
            _deformationContactBuffer.Add(new DeformationContactPoint(actor.TrackId, wt.Position, 0.22f * scale, weightKg, 1.0f));

        _deformationContactBuffer.Add(new DeformationContactPoint(actor.TrackId, chestWorld, 0.20f * scale, weightKg, 0.55f));
        _deformationContactBuffer.Add(new DeformationContactPoint(actor.TrackId, headWorld, 0.13f * scale, weightKg, 0.25f));
        TryAddBone(actor.LeftFootBoneIndex, 0.13f, 0.60f);
        TryAddBone(actor.RightFootBoneIndex, 0.13f, 0.60f);
        TryAddBone(actor.LeftHandBoneIndex, 0.10f, 0.28f);
        TryAddBone(actor.RightHandBoneIndex, 0.10f, 0.28f);
    }

    public IEnumerable<(CharacterTrack Track, IReadOnlyList<MeshInstance3D> Meshes, bool HasAuthoredTexturedMaterials)> EnumerateActorMeshes()
    {
        foreach (var actor in _actors.Values)
            yield return (actor.Track, actor.Meshes, actor.Rig.HasAuthoredTexturedMaterials);
    }

    public IEnumerable<(CharacterTrack Track, LoadedCharacterRig Rig, IReadOnlyList<MeshInstance3D> Meshes)> EnumerateExportActors()
    {
        foreach (var actor in _actors.Values)
            yield return (actor.Track, actor.Rig, actor.Meshes);
    }

    /// <summary>
    /// Invalidates cached secondary motion (and ragdoll) for one character (or all characters when <paramref name="trackId"/> is null)
    /// so the next evaluation deterministically re-bakes from scratch.
    /// </summary>
    public void ForceRebakeSecondaryMotion(string? trackId = null)
    {
        if (!string.IsNullOrWhiteSpace(trackId))
        {
            if (_actors.TryGetValue(trackId, out var actor))
            {
                actor.ManualBakeRevision++;
                actor.BakedSecondaryMotion = null;
                actor.ExpectedBakeKey = $"{actor.ExpectedBakeKey}#rev{actor.ManualBakeRevision}";
            }

            return;
        }

        foreach (var actor in _actors.Values)
        {
            actor.ManualBakeRevision++;
            actor.BakedSecondaryMotion = null;
            actor.ExpectedBakeKey = $"{actor.ExpectedBakeKey}#rev{actor.ManualBakeRevision}";
        }
    }

    /// <summary>
    /// Invalidates cached soft-tissue physics (and dependent SpringBone cache) for one character
    /// (or all characters when <paramref name="trackId"/> is null) so the next evaluation re-bakes from scratch.
    /// </summary>
    public void ForceRebakeSoftTissue(string? trackId = null)
    {
        if (!string.IsNullOrWhiteSpace(trackId))
        {
            if (_actors.TryGetValue(trackId, out var actor))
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

        foreach (var actor in _actors.Values)
        {
            actor.ManualSoftTissueRevision++;
            actor.BakedSoftTissue = SoftTissueBakeResult.Empty;
            actor.ExpectedSoftTissueKey = $"{actor.ExpectedSoftTissueKey}#strev{actor.ManualSoftTissueRevision}";
            actor.ManualBakeRevision++;
            actor.BakedSecondaryMotion = null;
            actor.ExpectedBakeKey = $"{actor.ExpectedBakeKey}#rev{actor.ManualBakeRevision}";
        }
    }

    /// <summary>
    /// Invalidates cached deterministic ragdoll spans, coupled multi-character contact physics,
    /// and dependent soft-tissue &amp; SpringBone caches so the next evaluation re-bakes from scratch.
    /// </summary>
    public void ForceRebakeRagdoll(string? trackId = null)
    {
        if (!string.IsNullOrEmpty(_expectedCoupledContactKey))
        {
            ForceRebakeContactPhysics();
            return;
        }

        if (!string.IsNullOrWhiteSpace(trackId))
        {
            if (_actors.TryGetValue(trackId, out var actor))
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

        foreach (var actor in _actors.Values)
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

    /// <summary>
    /// Invalidates the scene-wide coupled contact/ragdoll physics bake (and all dependent soft-tissue &amp; SpringBone caches).
    /// </summary>
    public void ForceRebakeContactPhysics()
    {
        _manualContactRevision++;
        _coupledBakeResult = CoupledCharacterBakeResult.Empty;
        if (!string.IsNullOrEmpty(_expectedCoupledContactKey))
            _expectedCoupledContactKey = $"{_expectedCoupledContactKey}#crev{_manualContactRevision}";

        foreach (var actor in _actors.Values)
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

    public bool TryGetSecondaryMotionStatus(string trackId, out SecondaryMotionActorStatus status)
    {
        if (_actors.TryGetValue(trackId, out var actor))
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

            status = new SecondaryMotionActorStatus(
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
            return true;
        }

        status = default;
        return false;
    }

    private RagdollActorStatus BuildRagdollStatus(RuntimeActor actor)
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

    private ContactPhysicsActorStatus BuildContactPhysicsStatus(RuntimeActor actor)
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

    private SoftTissueActorStatus BuildSoftTissueStatus(RuntimeActor actor)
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

    private bool IsActorDynamicallySimulatedAtTime(RuntimeActor actor, float timeSeconds, float totalTimelineDuration)
    {
        if (!string.IsNullOrEmpty(_expectedCoupledContactKey) &&
            _coupledBakeResult.TracksByCharacterId.TryGetValue(actor.TrackId, out var coupledTrack) &&
            coupledTrack.SampleBlendWeight(timeSeconds) > 0.05f)
        {
            return true;
        }

        return RagdollSpanEvaluator.EvaluateAtTime(actor.Track, timeSeconds, totalTimelineDuration).IsActive;
    }

    private void ApplyBakedRagdollAtTime(RuntimeActor actor, float timeSeconds, float totalTimelineDuration)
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

    private void EnsureCoupledContactBaked()
    {
        if (_lastCompiledTimeline is null || string.IsNullOrEmpty(_expectedCoupledContactKey))
            return;

        if (string.Equals(_coupledBakeResult.CacheKey, _expectedCoupledContactKey, StringComparison.Ordinal))
            return;

        var timeline = _lastCompiledTimeline;
        var duration = MathF.Max(0f, timeline.TotalDuration);
        var colliders = WorldColliderProvider?.Invoke() ?? RagdollWorldColliderSet.Empty;

        var actorInputs = new List<ContactPhysicsActorInput>(timeline.CharacterTracks.Count);
        var participatingActors = new List<RuntimeActor>(timeline.CharacterTracks.Count);

        for (var i = 0; i < timeline.CharacterTracks.Count; i++)
        {
            var ct = timeline.CharacterTracks[i].Track;
            if (!ct.Visible || ct.Muted || !_actors.TryGetValue(ct.TrackId, out var actor))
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
                    var rootBasis = Basis.FromEuler(
                            new Vector3(Mathf.DegToRad(wt.PitchDegrees), Mathf.DegToRad(wt.YawDegrees), Mathf.DegToRad(wt.RollDegrees)),
                            EulerOrder.Yxz)
                        .Scaled(Vector3.One * wt.Scale);
                    var rootWorld = new Transform3D(rootBasis, new Vector3(wt.Position.X, wt.Position.Y, wt.Position.Z));
                    var skelWorld = rootWorld * actor.SkeletonLocalToRoot;

                    actor.RagdollSkeletonAdapter.UpdateWorldTransform(skelWorld, wt.Scale);
                    if (charState.IsVisible && !charState.IsMuted)
                        actor.Player.ApplyEvaluatedState(charState, skelWorld, wt.Scale);
                    else
                        actor.Rig.Skeleton.ResetBonePoses();
                }
            });
    }

    private void EnsureRagdollBaked(RuntimeActor actor)
    {
        if (!RagdollSpanEvaluator.HasAnyEnabledSpan(actor.Track))
        {
            actor.BakedRagdollSpans.Clear();
            actor.BakedRagdollKey = string.Empty;
            return;
        }

        if (_lastCompiledTimeline is null)
            return;

        var cacheKey = actor.ExpectedRagdollKey;
        if (string.Equals(actor.BakedRagdollKey, cacheKey, StringComparison.Ordinal) &&
            actor.BakedRagdollSpans.Count > 0)
        {
            return;
        }

        actor.BakedRagdollSpans.Clear();

        var timeline = _lastCompiledTimeline;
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
                    var rootBasis = Basis.FromEuler(
                            new Vector3(Mathf.DegToRad(wt.PitchDegrees), Mathf.DegToRad(wt.YawDegrees), Mathf.DegToRad(wt.RollDegrees)),
                            EulerOrder.Yxz)
                        .Scaled(Vector3.One * wt.Scale);
                    var rootWorld = new Transform3D(rootBasis, new Vector3(wt.Position.X, wt.Position.Y, wt.Position.Z));
                    var skelWorld = rootWorld * actor.SkeletonLocalToRoot;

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

    private void ApplyBakedSoftTissueAtTime(RuntimeActor actor, float timeSeconds)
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

    private void EnsureSoftTissueBaked(RuntimeActor actor)
    {
        var settings = actor.Track.SoftTissue ?? new CharacterSoftTissueSettings();
        if (!settings.Enabled || settings.GlobalIntensity <= 1e-4f || _lastCompiledTimeline is null)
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

        var timeline = _lastCompiledTimeline;
        var duration = MathF.Max(0f, timeline.TotalDuration);
        var trackId = actor.TrackId;
        var worldColliders = settings.CollideWithProps
            ? (WorldColliderProvider?.Invoke() ?? RagdollWorldColliderSet.Empty)
            : RagdollWorldColliderSet.Empty;

        // Collect other visible characters for optional inter-character soft-tissue compression.
        List<RuntimeActor>? otherActors = null;
        if (settings.CollideWithOtherCharacters && _actors.Count >= 2)
        {
            otherActors = new List<RuntimeActor>(_actors.Count - 1);
            foreach (var other in _actors.Values)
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
                    var oBasis = Basis.FromEuler(
                            new Vector3(Mathf.DegToRad(owt.PitchDegrees), Mathf.DegToRad(owt.YawDegrees), Mathf.DegToRad(owt.RollDegrees)),
                            EulerOrder.Yxz)
                        .Scaled(Vector3.One * owt.Scale);
                    var oRootWorld = new Transform3D(oBasis, new Vector3(owt.Position.X, owt.Position.Y, owt.Position.Z));
                    var oSkelWorld = oRootWorld * other.SkeletonLocalToRoot;

                    other.SoftTissueSkeletonAdapter.UpdateWorldTransform(oSkelWorld, owt.Scale);
                    other.Player.ApplyEvaluatedState(otherState, oSkelWorld, owt.Scale);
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
                var rootBasis = Basis.FromEuler(
                        new Vector3(Mathf.DegToRad(wt.PitchDegrees), Mathf.DegToRad(wt.YawDegrees), Mathf.DegToRad(wt.RollDegrees)),
                        EulerOrder.Yxz)
                    .Scaled(Vector3.One * wt.Scale);
                var rootWorld = new Transform3D(rootBasis, new Vector3(wt.Position.X, wt.Position.Y, wt.Position.Z));
                var skelWorld = rootWorld * actor.SkeletonLocalToRoot;

                actor.SoftTissueSkeletonAdapter.UpdateWorldTransform(skelWorld, wt.Scale);
                if (charState.IsVisible && !charState.IsMuted)
                {
                    actor.Player.ApplyEvaluatedState(charState, skelWorld, wt.Scale);
                    ApplyBakedRagdollAtTime(actor, sampleTime, duration);
                }
                else
                {
                    actor.Rig.Skeleton.ResetBonePoses();
                }
            },
            externalColliderProvider);
    }

    private void EnsureSecondaryMotionBaked(RuntimeActor actor)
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

        if (_lastCompiledTimeline is null)
            return;

        var cacheKey = actor.ExpectedBakeKey;
        if (actor.BakedSecondaryMotion is not null &&
            string.Equals(actor.BakedSecondaryMotion.CacheKey, cacheKey, StringComparison.Ordinal))
        {
            return;
        }

        var timeline = _lastCompiledTimeline;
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
                var rootBasis = Basis.FromEuler(
                        new Vector3(Mathf.DegToRad(wt.PitchDegrees), Mathf.DegToRad(wt.YawDegrees), Mathf.DegToRad(wt.RollDegrees)),
                        EulerOrder.Yxz)
                    .Scaled(Vector3.One * wt.Scale);
                var rootWorld = new Transform3D(rootBasis, new Vector3(wt.Position.X, wt.Position.Y, wt.Position.Z));
                var skelWorld = rootWorld * actor.SkeletonLocalToRoot;

                actor.SpringSkeletonAdapter.UpdateWorldTransform(skelWorld, wt.Scale);
                if (charState.IsVisible && !charState.IsMuted)
                {
                    actor.Player.ApplyEvaluatedState(charState, skelWorld, wt.Scale);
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

    private string ComputeCoupledContactCacheKey(
        CompiledTimeline timeline,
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
            _actors.TryGetValue(track.TrackId, out var actor);
            sb.Append("C:").Append(track.TrackId).Append('|')
              .Append(actor?.ModelPath ?? string.Empty).Append('|')
              .Append(track.Visible ? 'V' : 'H').Append(track.Muted ? 'M' : 'A').Append('|')
              .Append((track.ContactPhysics ?? new CharacterContactPhysicsSettings()).ComputeFingerprint()).Append('|')
              .Append(RagdollSpanEvaluator.ComputeSpansFingerprint(track, timeline.TotalDuration)).Append('|')
              .Append(track.InitialTransform.Position.X.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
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
            AppendLayersFingerprint(sb, compiledChar);
            sb.Append("||");
        }

        return sb.ToString();
    }

    private static string ComputeRagdollCacheKey(
        RuntimeActor actor,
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
          .Append(colliderFingerprint).Append('|')
          .Append(actor.Track.InitialTransform.Position.X.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.Position.Y.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.Position.Z.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.PitchDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.YawDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.RollDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.Scale.ToString("F3", CultureInfo.InvariantCulture)).Append('|')
          .Append(actor.Track.EnableRootMotion ? '1' : '0').Append('|')
          .Append(actor.Track.ScaleRootMotionWithCharacterScale ? '1' : '0').Append('|')
          .Append(TransformCueEvaluator.ComputeFingerprint(actor.Track.TransformCues)).Append('|')
          .Append(PathSplineEvaluator.ComputeFingerprint(actor.Track.PathSplines)).Append('|');

        AppendLayersFingerprint(sb, compiledChar);
        return sb.ToString();
    }

    private string ComputeSoftTissueCacheKey(
        RuntimeActor actor,
        CompiledCharacterTrack compiledChar,
        CompiledTimeline timeline,
        string expectedRagdollKey,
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
          .Append(propColliderFingerprint).Append('|')
          .Append(actor.Track.InitialTransform.Position.X.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.Position.Y.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.Position.Z.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.PitchDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.YawDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.RollDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.Scale.ToString("F3", CultureInfo.InvariantCulture)).Append('|')
          .Append(actor.Track.EnableRootMotion ? '1' : '0').Append('|')
          .Append(actor.Track.ScaleRootMotionWithCharacterScale ? '1' : '0').Append('|')
          .Append(TransformCueEvaluator.ComputeFingerprint(actor.Track.TransformCues)).Append('|')
          .Append(PathSplineEvaluator.ComputeFingerprint(actor.Track.PathSplines)).Append('|');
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

    private static string ComputeCustomBonesFingerprint(IReadOnlyList<string>? customBones)
    {
        if (customBones is null || customBones.Count == 0)
            return string.Empty;

        return string.Join(",", customBones
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Select(b => b.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b, StringComparer.OrdinalIgnoreCase));
    }

    private static string ComputeSecondaryMotionCacheKey(
        RuntimeActor actor,
        CompiledCharacterTrack compiledChar,
        float totalTimelineDuration,
        string expectedRagdollKey,
        string expectedSoftTissueKey)
    {
        var sb = new StringBuilder(256);
        sb.Append(actor.ModelPath).Append('|')
          .Append(actor.ManualBakeRevision).Append('|')
          .Append(totalTimelineDuration.ToString("F3", CultureInfo.InvariantCulture)).Append('|')
          .Append(actor.Track.SecondaryMotion.ComputeFingerprint()).Append('|')
          .Append(CharacterStateCueEvaluator.ComputePhysicsCuesFingerprint(actor.Track)).Append('|')
          .Append(expectedRagdollKey).Append('|')
          .Append(expectedSoftTissueKey).Append('|')
          .Append(actor.Track.InitialTransform.Position.X.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.Position.Y.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.Position.Z.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.PitchDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.YawDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.RollDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
          .Append(actor.Track.InitialTransform.Scale.ToString("F3", CultureInfo.InvariantCulture)).Append('|')
          .Append(actor.Track.EnableRootMotion ? '1' : '0').Append('|')
          .Append(actor.Track.ScaleRootMotionWithCharacterScale ? '1' : '0').Append('|')
          .Append(TransformCueEvaluator.ComputeFingerprint(actor.Track.TransformCues)).Append('|')
          .Append(PathSplineEvaluator.ComputeFingerprint(actor.Track.PathSplines)).Append('|');

        AppendLayersFingerprint(sb, compiledChar);
        return sb.ToString();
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

    public LoadedCharacterRig? TryGetRig(string trackId)
    {
        return _actors.TryGetValue(trackId, out var actor) ? actor.Rig : null;
    }

    public string ResolveCharacterModelPath(CharacterTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);

        if (_assetResolver.TryResolveFilePath(track.PackId, track.CharacterAssetPath, out var resolved) &&
            File.Exists(resolved))
        {
            return resolved;
        }

        if (File.Exists(track.CharacterAssetPath))
            return track.CharacterAssetPath;

        return _fallbackHumanoidPath ?? string.Empty;
    }

    private static int FindCanonicalBoneIndex(LoadedCharacterRig rig, params HumanoidBone[] candidates)
    {
        foreach (var bone in candidates)
        {
            if (rig.BoneMapping.TryGetBoneName(bone, out var boneName) && !string.IsNullOrWhiteSpace(boneName))
            {
                var idx = rig.Skeleton.FindBone(boneName);
                if (idx >= 0)
                    return idx;
            }
        }

        return -1;
    }

    private static List<MeshInstance3D> CollectMeshes(Node root)
    {
        var list = new List<MeshInstance3D>();
        CollectMeshesRecursive(root, list);
        return list;
    }

    /// <summary>
    /// Computes the live world-space bounding box of a visible character actor using its posed
    /// <see cref="Skeleton3D"/> bone positions (so animated, seated, or ragdolled actors stay accurately pickable).
    /// </summary>
    public bool TryGetWorldBounds(string trackId, out Aabb worldBounds)
    {
        worldBounds = default;
        if (!_actors.TryGetValue(trackId, out var actor) || !actor.Rig.RootNode.Visible)
            return false;

        var skeleton = actor.Rig.Skeleton;
        if (skeleton is not null && GodotObject.IsInstanceValid(skeleton) && skeleton.IsInsideTree() && skeleton.GetBoneCount() > 0)
        {
            var skelGlobal = skeleton.GlobalTransform;
            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            var count = skeleton.GetBoneCount();
            for (var b = 0; b < count; b++)
            {
                var p = skelGlobal * skeleton.GetBoneGlobalPose(b).Origin;
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                    continue;

                min = new Vector3(MathF.Min(min.X, p.X), MathF.Min(min.Y, p.Y), MathF.Min(min.Z, p.Z));
                max = new Vector3(MathF.Max(max.X, p.X), MathF.Max(max.Y, p.Y), MathF.Max(max.Z, p.Z));
            }

            if (float.IsFinite(min.X) && float.IsFinite(max.X))
            {
                var pad = new Vector3(0.20f, 0.16f, 0.20f);
                worldBounds = new Aabb(min - pad, (max - min) + (pad * 2f));
                return true;
            }
        }

        return ViewportMeshPickHelper.TryComputeWorldBounds(actor.Rig.RootNode, out worldBounds);
    }

    private static void CollectMeshesRecursive(Node node, List<MeshInstance3D> output)
    {
        if (node is MeshInstance3D meshInstance)
            output.Add(meshInstance);

        foreach (var child in node.GetChildren())
            CollectMeshesRecursive(child, output);
    }

    private static Transform3D ComputeRelativeTransform(Node3D ancestor, Node3D descendant)
    {
        var chain = new Stack<Node3D>();
        Node? cursor = descendant;
        while (cursor is Node3D n3d && cursor != ancestor)
        {
            chain.Push(n3d);
            cursor = cursor.GetParent();
        }

        var accum = Transform3D.Identity;
        while (chain.Count > 0)
            accum *= chain.Pop().Transform;

        return accum;
    }

    private static SceneVec3 ToSceneVec3(Vector3 v) => new(v.X, v.Y, v.Z);

    private sealed class RuntimeActor
    {
        public RuntimeActor(
            string trackId,
            string modelPath,
            string boneMappingOverridesKey,
            LoadedCharacterRig rig,
            CompiledTrackPlayer player,
            GodotSpringBoneSkeletonAdapter springSkeletonAdapter,
            GodotRagdollSkeletonAdapter ragdollSkeletonAdapter,
            GodotSoftTissueSkeletonAdapter softTissueSkeletonAdapter,
            SoftTissueRigProfile softTissueProfile,
            SoftTissueFallbackController softTissueFallback,
            IReadOnlyList<MeshInstance3D> meshes,
            int chestBoneIndex,
            int headBoneIndex,
            int hipsBoneIndex,
            int leftFootBoneIndex,
            int rightFootBoneIndex,
            int leftHandBoneIndex,
            int rightHandBoneIndex,
            Transform3D skeletonLocalToRoot)
        {
            TrackId = trackId;
            ModelPath = modelPath;
            BoneMappingOverridesKey = boneMappingOverridesKey;
            Rig = rig;
            Player = player;
            SpringSkeletonAdapter = springSkeletonAdapter;
            RagdollSkeletonAdapter = ragdollSkeletonAdapter;
            SoftTissueSkeletonAdapter = softTissueSkeletonAdapter;
            SoftTissueProfile = softTissueProfile;
            SoftTissueFallback = softTissueFallback;
            Meshes = meshes;
            ChestBoneIndex = chestBoneIndex;
            HeadBoneIndex = headBoneIndex;
            HipsBoneIndex = hipsBoneIndex;
            LeftFootBoneIndex = leftFootBoneIndex;
            RightFootBoneIndex = rightFootBoneIndex;
            LeftHandBoneIndex = leftHandBoneIndex;
            RightHandBoneIndex = rightHandBoneIndex;
            SkeletonLocalToRoot = skeletonLocalToRoot;
            Track = new CharacterTrack
            {
                TrackId = trackId,
                DisplayName = trackId,
                GraphId = trackId
            };
        }

        public string TrackId { get; }
        public string ModelPath { get; }
        public string BoneMappingOverridesKey { get; }
        public LoadedCharacterRig Rig { get; }
        public CompiledTrackPlayer Player { get; }
        public GodotSpringBoneSkeletonAdapter SpringSkeletonAdapter { get; }
        public GodotRagdollSkeletonAdapter RagdollSkeletonAdapter { get; }
        public GodotSoftTissueSkeletonAdapter SoftTissueSkeletonAdapter { get; }
        public SoftTissueRigProfile SoftTissueProfile { get; set; }
        public SoftTissueFallbackController SoftTissueFallback { get; }
        public string CustomSoftTissueBonesKey { get; set; } = string.Empty;
        public IReadOnlyList<MeshInstance3D> Meshes { get; }
        public int ChestBoneIndex { get; }
        public int HeadBoneIndex { get; }
        public int HipsBoneIndex { get; }
        public int LeftFootBoneIndex { get; }
        public int RightFootBoneIndex { get; }
        public int LeftHandBoneIndex { get; }
        public int RightHandBoneIndex { get; }
        public Transform3D SkeletonLocalToRoot { get; }
        public CharacterTrack Track { get; set; }
        public int ManualBakeRevision { get; set; }
        public string ExpectedBakeKey { get; set; } = string.Empty;
        public BakedBonePoseCache? BakedSecondaryMotion { get; set; }
        public int ManualSoftTissueRevision { get; set; }
        public string ExpectedSoftTissueKey { get; set; } = string.Empty;
        public SoftTissueBakeResult BakedSoftTissue { get; set; } = SoftTissueBakeResult.Empty;
        public int ManualRagdollRevision { get; set; }
        public string ExpectedRagdollKey { get; set; } = string.Empty;
        public string BakedRagdollKey { get; set; } = string.Empty;
        public Dictionary<string, BakedBonePoseCache> BakedRagdollSpans { get; } = new(StringComparer.Ordinal);
        public int LastRagdollPropColliderCount { get; set; }
        public int LastRagdollSceneryTriangleCount { get; set; }
    }
}
