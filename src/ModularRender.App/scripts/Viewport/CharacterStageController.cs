using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    private readonly PhysicsBakeCoordinator _physicsBake = new();
    private CompiledTimeline? _lastCompiledTimeline;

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
    public IReadOnlyList<ContactImpactEvent> LatestContactImpacts => _physicsBake.LatestContactImpacts;

    /// <summary>
    /// Optional provider supplying world-space prop boxes &amp; scenery triangles for deterministic Step 3.5 ragdoll baking.
    /// </summary>
    public Func<RagdollWorldColliderSet>? WorldColliderProvider
    {
        get => _physicsBake.WorldColliderProvider;
        set => _physicsBake.WorldColliderProvider = value;
    }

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
                var restFootSoleOffset = ComputeRestFootSoleOffset(rig, skeletonLocal, leftFootBoneIdx, rightFootBoneIdx);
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
                    skeletonLocal,
                    restFootSoleOffset);

                _actors[track.TrackId] = actor;
                changed = true;
            }

            actor.Track = track;
            actor.Player.SetTrack(compiledChar.CompiledGraphTrack.HasErrors ? null : compiledChar.CompiledGraphTrack);

            var customBonesKey = PhysicsBakeCoordinator.ComputeCustomBonesFingerprint(track.SoftTissue?.CustomBoneNames);
            if (!string.Equals(actor.CustomSoftTissueBonesKey, customBonesKey, StringComparison.Ordinal))
            {
                actor.CustomSoftTissueBonesKey = customBonesKey;
                actor.SoftTissueProfile = actor.SoftTissueSkeletonAdapter.DiscoverProfile(track.SoftTissue?.CustomBoneNames);
            }
        }

        _physicsBake.SyncPhysicsCacheKeys(compiledTimeline, _actors);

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

        // Pass 0: Auto-bake deterministic Contact/Ragdoll, Soft-Tissue, and SpringBone physics caches.
        _physicsBake.EnsureAllPhysicsBaked(sample, _lastCompiledTimeline, _actors);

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

        // Pass 1.5: Live deterministic Foot-Locking IK pass (pins planted feet & clamps floor penetration).
        var totalTimelineDur = _lastCompiledTimeline?.TotalDuration ?? 0f;
        foreach (var (_, (actor, charState, skelWorld)) in actorWorldTransforms)
        {
            if (!charState.IsVisible || charState.IsMuted)
                continue;

            _physicsBake.ApplyFootLockingAtTime(actor, charState, skelWorld, sample.TimeSeconds, totalTimelineDur);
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

            if (_physicsBake.IsActorDynamicallySimulatedAtTime(leaderEntry.Actor, sample.TimeSeconds, totalTimelineDur) ||
                _physicsBake.IsActorDynamicallySimulatedAtTime(followerEntry.Actor, sample.TimeSeconds, totalTimelineDur))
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
        foreach (var (_, (actor, charState, _)) in actorWorldTransforms)
        {
            if (!charState.IsVisible || charState.IsMuted)
                continue;

            _physicsBake.ApplyBakedRagdollAtTime(actor, sample.TimeSeconds, totalTimelineDur);
        }

        // Pass 2.4: Overlay deterministic baked Soft-Tissue physics (bones + boneless blendshape/shader fallback).
        foreach (var (_, (actor, charState, _)) in actorWorldTransforms)
        {
            if (!charState.IsVisible || charState.IsMuted || actor.Track.SoftTissue is not { Enabled: true })
            {
                actor.SoftTissueFallback.DeactivateShaderFallback();
                continue;
            }

            PhysicsBakeCoordinator.ApplyBakedSoftTissueAtTime(actor, sample.TimeSeconds);
        }

        // Pass 2.5: Overlay deterministic baked secondary motion (SpringBone hair/cloth) on top of posed/ragdolled skeletons.
        foreach (var (_, (actor, charState, _)) in actorWorldTransforms)
        {
            if (!charState.IsVisible || charState.IsMuted)
                continue;

            PhysicsBakeCoordinator.ApplyBakedSecondaryMotionAtTime(actor, sample.TimeSeconds);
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

            var isRagdolled = _physicsBake.IsActorDynamicallySimulatedAtTime(actor, sample.TimeSeconds, totalTimelineDur);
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
    public void ForceRebakeSecondaryMotion(string? trackId = null) =>
        _physicsBake.ForceRebakeSecondaryMotion(_actors, trackId);

    /// <summary>
    /// Invalidates cached soft-tissue physics (and dependent SpringBone cache) for one character
    /// (or all characters when <paramref name="trackId"/> is null) so the next evaluation re-bakes from scratch.
    /// </summary>
    public void ForceRebakeSoftTissue(string? trackId = null) =>
        _physicsBake.ForceRebakeSoftTissue(_actors, trackId);

    /// <summary>
    /// Invalidates cached deterministic ragdoll spans, coupled multi-character contact physics,
    /// and dependent soft-tissue &amp; SpringBone caches so the next evaluation re-bakes from scratch.
    /// </summary>
    public void ForceRebakeRagdoll(string? trackId = null) =>
        _physicsBake.ForceRebakeRagdoll(_actors, trackId);

    /// <summary>
    /// Invalidates the scene-wide coupled contact/ragdoll physics bake (and all dependent soft-tissue &amp; SpringBone caches).
    /// </summary>
    public void ForceRebakeContactPhysics() =>
        _physicsBake.ForceRebakeContactPhysics(_actors);

    public bool TryGetSecondaryMotionStatus(string trackId, out SecondaryMotionActorStatus status)
    {
        if (_actors.TryGetValue(trackId, out var actor))
        {
            status = _physicsBake.BuildActorStatus(actor);
            return true;
        }

        status = default;
        return false;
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

    private static float ComputeRestFootSoleOffset(
        LoadedCharacterRig rig,
        Transform3D skeletonLocalToRoot,
        int leftFootBoneIndex,
        int rightFootBoneIndex)
    {
        var skeleton = rig.Skeleton;
        var boneCount = skeleton.GetBoneCount();
        var sumY = 0f;
        var count = 0;

        if (leftFootBoneIndex >= 0 && leftFootBoneIndex < boneCount)
        {
            var y = (skeletonLocalToRoot * skeleton.GetBoneGlobalRest(leftFootBoneIndex).Origin).Y;
            if (float.IsFinite(y))
            {
                sumY += y;
                count++;
            }
        }

        if (rightFootBoneIndex >= 0 && rightFootBoneIndex < boneCount)
        {
            var y = (skeletonLocalToRoot * skeleton.GetBoneGlobalRest(rightFootBoneIndex).Origin).Y;
            if (float.IsFinite(y))
            {
                sumY += y;
                count++;
            }
        }

        if (count == 0)
            return 0f;

        return Math.Clamp(sumY / count, 0f, 0.25f);
    }

    private static SceneVec3 ToSceneVec3(Vector3 v) => new(v.X, v.Y, v.Z);

    internal sealed class RuntimeActor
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
            Transform3D skeletonLocalToRoot,
            float restFootSoleOffset)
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
            RestFootSoleOffset = restFootSoleOffset;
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
        public float RestFootSoleOffset { get; }
        public CharacterTrack Track { get; set; }
        public string ExpectedFootLockKey { get; set; } = string.Empty;
        public string BakedFootLockKey { get; set; } = string.Empty;
        public BakedFootLockTrack? BakedFootLockTrack { get; set; }
        public FootLockingSettings? EffectiveBakedFootLockSettings { get; set; }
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
