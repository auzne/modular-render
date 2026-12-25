using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Audio;
using ModularRender.Core.Compiler;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using ModularRender.Core.Timeline;
using NumQuaternion = System.Numerics.Quaternion;
using NumVector3 = System.Numerics.Vector3;

namespace ModularRender.App.Rigging;

/// <summary>
/// Deterministic, zero-per-frame-allocation pose evaluator applying single or multi-layer
/// <see cref="CompiledTrack"/>s and audio-driven <see cref="LipSyncPoseSample"/>s directly to a
/// <see cref="LoadedCharacterRig"/>'s <see cref="Skeleton3D"/> and blendshapes at any explicit timestamp <c>t</c>.
/// Supports ascending-priority <see cref="BodyPartMask"/> layering (<c>Timeline 0</c> overrides <c>1</c>, etc.),
/// crossfade blending, reversed exits, speed scaling, mirroring, and jaw/head lip-sync fallback.
/// </summary>
public sealed class CompiledTrackPlayer
{
    private readonly LoadedCharacterRig _rig;
    private readonly IGodotCharacterRigAdapter _adapter;
    private readonly IPackAssetResolver _assetResolver;
    private readonly Dictionary<(string? PackId, string File, string Clip, bool Mirror), BoundClip?> _boundClipCache = [];

    // Pre-allocated scratch buffers sized to the skeleton bone count (zero per-frame allocations).
    private readonly int _boneCount;
    private readonly BonePoseSample[] _primaryPoses;
    private readonly BonePoseSample[] _secondaryPoses;
    private readonly BonePoseSample[] _overridePoses;
    private readonly bool[] _primaryTouched;
    private readonly bool[] _secondaryTouched;
    private readonly bool[] _overrideTouched;
    private readonly BodyPartMask[] _boneMasks;
    private readonly bool[] _claimedBones;
    private readonly bool[] _layerOwnedBones;

    private readonly int _hipsBoneIdx;
    private readonly int _spineBoneIdx;
    private readonly int _chestBoneIdx;
    private readonly int _neckBoneIdx;
    private readonly int _headBoneIdx;
    private readonly int _jawBoneIdx;
    private readonly int _leftEyeBoneIdx;
    private readonly int _rightEyeBoneIdx;
    private readonly Quaternion _headRestInvInRoot;
    private readonly (int Upper, int Lower, int End) _leftArmChain;
    private readonly (int Upper, int Lower, int End) _rightArmChain;
    private readonly (int Upper, int Lower, int End) _leftLegChain;
    private readonly (int Upper, int Lower, int End) _rightLegChain;

    private readonly List<(MeshInstance3D Mesh, int BlendIdx, string NameLower)> _blendShapeBindings = [];
    private readonly List<ResolvedVrmExpression> _vrmExpressionBindings = [];
    private readonly bool[] _claimedBlendShapes;
    private readonly bool _hasLipSyncBlendShapes;

    // Reusable scratch buffers for zero-allocation BakedBonePoseCache playback (SpringBone, Ragdoll, Contact & Soft-Tissue).
    private readonly Dictionary<string, int[]> _boundBakeBoneIndicesByKey = new(StringComparer.Ordinal);
    private NumQuaternion[] _bakedRotScratch = [];
    private NumVector3[] _bakedPosScratch = [];
    private NumVector3[] _bakedScaleScratch = [];

    private CompiledTrack? _track;

    public CompiledTrackPlayer(
        LoadedCharacterRig rig,
        IGodotCharacterRigAdapter adapter,
        IPackAssetResolver assetResolver)
    {
        _rig = rig ?? throw new ArgumentNullException(nameof(rig));
        _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        _assetResolver = assetResolver ?? throw new ArgumentNullException(nameof(assetResolver));

        _boneCount = _rig.Skeleton.GetBoneCount();
        _primaryPoses = new BonePoseSample[_boneCount];
        _secondaryPoses = new BonePoseSample[_boneCount];
        _overridePoses = new BonePoseSample[_boneCount];
        _primaryTouched = new bool[_boneCount];
        _secondaryTouched = new bool[_boneCount];
        _overrideTouched = new bool[_boneCount];
        _boneMasks = BuildBoneBodyPartMasks(_rig.Skeleton, _boneCount);
        _claimedBones = new bool[_boneCount];
        _layerOwnedBones = new bool[_boneCount];

        _hipsBoneIdx = FindMappedBone(HumanoidBone.Hips);
        _spineBoneIdx = FindMappedBone(HumanoidBone.Spine);
        _chestBoneIdx = FindMappedBone(HumanoidBone.Chest);
        _neckBoneIdx = FindMappedBone(HumanoidBone.Neck);
        _headBoneIdx = FindMappedBone(HumanoidBone.Head);
        _jawBoneIdx = FindJawBone(_rig.Skeleton, _boneCount);
        _leftEyeBoneIdx = FindEyeBone(_rig.Skeleton, _boneCount, isLeft: true);
        _rightEyeBoneIdx = FindEyeBone(_rig.Skeleton, _boneCount, isLeft: false);
        _headRestInvInRoot = _headBoneIdx >= 0
            ? _rig.Skeleton.GetBoneGlobalRest(_headBoneIdx).Basis.Orthonormalized().GetRotationQuaternion().Inverse()
            : Quaternion.Identity;
        _leftArmChain = (FindMappedBone(HumanoidBone.LeftUpperArm), FindMappedBone(HumanoidBone.LeftLowerArm), FindMappedBone(HumanoidBone.LeftHand));
        _rightArmChain = (FindMappedBone(HumanoidBone.RightUpperArm), FindMappedBone(HumanoidBone.RightLowerArm), FindMappedBone(HumanoidBone.RightHand));
        _leftLegChain = (FindMappedBone(HumanoidBone.LeftUpperLeg), FindMappedBone(HumanoidBone.LeftLowerLeg), FindMappedBone(HumanoidBone.LeftFoot));
        _rightLegChain = (FindMappedBone(HumanoidBone.RightUpperLeg), FindMappedBone(HumanoidBone.RightLowerLeg), FindMappedBone(HumanoidBone.RightFoot));

        CacheBlendShapeBindings(_rig.RootNode);
        CacheVrmExpressionBindings(_rig.RootNode, _rig.VrmMetadata);
        _claimedBlendShapes = new bool[_blendShapeBindings.Count];
        _hasLipSyncBlendShapes = DetectLipSyncBlendShapes();
    }

    public CompiledTrackPlayer(
        LoadedCharacterRig rig,
        IGodotCharacterRigAdapter adapter,
        string singlePackRootDirectory)
        : this(rig, adapter, CreateSinglePackResolver(singlePackRootDirectory))
    {
    }

    public CompiledTrack? CurrentTrack => _track;
    public int LastAppliedBoneCount { get; private set; }
    public bool HasLipSyncBlendShapes => _hasLipSyncBlendShapes;
    public bool HasValidLegIkChains =>
        (_leftLegChain.Upper >= 0 && _leftLegChain.Lower >= 0 && _leftLegChain.End >= 0) ||
        (_rightLegChain.Upper >= 0 && _rightLegChain.Lower >= 0 && _rightLegChain.End >= 0);
    public bool EnableRootMotionPreview { get; set; } = true;
    public bool ManageRootTransformInternally { get; set; } = true;

    public void SetTrack(CompiledTrack? track)
    {
        if (ReferenceEquals(_track, track))
            return;

        _track = track;
        LastAppliedBoneCount = 0;
        _rig.Skeleton.ResetBonePoses();
        ResetAllBlendShapes();
        if (ManageRootTransformInternally)
            _rig.RootNode.Position = Vector3.Zero;
    }

    /// <summary>
    /// Deterministically composites all active timeline layers of <paramref name="state"/> in ascending priority
    /// order (<c>Timeline 0</c> overrides <c>Timeline 1</c>, etc.) according to each segment's
    /// <see cref="BodyPartMask"/>, and applies deterministic audio-driven lip-sync (blendshapes or jaw/head fallback).
    /// </summary>
    public void ApplyEvaluatedState(
        EvaluatedCharacterState state,
        Transform3D? skeletonWorldTransform = null,
        float characterScale = 1.0f)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (!state.IsVisible || state.IsMuted)
        {
            _rig.Skeleton.ResetBonePoses();
            ResetAllBlendShapes();
            LastAppliedBoneCount = 0;
            return;
        }

        if (state.LayerStates.Count > 0)
        {
            ApplyLayersCore(state.LayerStates, state.LipSyncPose);
        }
        else
        {
            _rig.Skeleton.ResetBonePoses();
            ResetAllBlendShapes();
            Array.Clear(_claimedBones, 0, _boneCount);
            Array.Clear(_claimedBlendShapes, 0, _claimedBlendShapes.Length);

            var applied = 0;
            if (state.PoseSample is { Primary: not null } sample)
                applied = CompositeTrackSampleLayer(sample);

            LastAppliedBoneCount = applied;
            ApplyLipSyncPose(state.LipSyncPose);
        }

        if (state.ContactIkTargets.Count > 0 && skeletonWorldTransform is Transform3D skelWorld)
            ApplyContactIkTargets(state.ContactIkTargets, skelWorld, characterScale);

        ApplyBoneInheritanceRules();
    }

    /// <summary>
    /// Applies deterministic world-space Contact IK adjustments (seated <c>HipsHeight</c> and analytical
    /// 2-bone limb IK for hands/feet) directly onto the posed <see cref="Skeleton3D"/>.
    /// </summary>
    public void ApplyContactIkTargets(
        IReadOnlyList<ContactIkTarget> targets,
        Transform3D skeletonWorldTransform,
        float characterScale = 1.0f)
    {
        if (targets.Count == 0)
            return;

        // Pass 1: Hips/seat height adjustments first so limb chains reflect updated pelvis elevation.
        for (var i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            if (t.Limb == ContactIkLimb.HipsHeight)
                ApplyHipsHeightIk(t, skeletonWorldTransform, characterScale);
        }

        // Pass 2: Analytical 2-bone limb Contact IK.
        for (var i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            if (t.Limb != ContactIkLimb.HipsHeight)
                ApplyTwoBoneLimbIk(t, skeletonWorldTransform);
        }
    }

    /// <summary>
    /// Deterministically overlays local bone rotations (and optional positions) from a
    /// <see cref="BakedBonePoseCache"/> (Step 3.4 SpringBone or Step 3.5 Ragdoll) at
    /// <paramref name="timeSeconds"/> with zero per-frame allocations.
    /// Supports partial <paramref name="blendWeight"/> in <c>(0, 1]</c> for smooth ragdoll recovery blend-out.
    /// </summary>
    public int ApplyBakedBonePoseCache(BakedBonePoseCache? cache, float timeSeconds, float blendWeight = 1.0f)
    {
        if (cache is null || cache.IsEmpty)
            return 0;

        var weight = Math.Clamp(blendWeight, 0f, 1f);
        if (weight <= 1e-4f)
            return 0;

        if (!_boundBakeBoneIndicesByKey.TryGetValue(cache.CacheKey, out var boneIndices) ||
            boneIndices.Length != cache.BoneCount)
        {
            if (_boundBakeBoneIndicesByKey.Count >= 16)
                _boundBakeBoneIndicesByKey.Clear();

            boneIndices = new int[cache.BoneCount];
            for (var i = 0; i < cache.BoneCount; i++)
            {
                var boneName = cache.BoneNames[i];
                var idx = _rig.Skeleton.FindBone(boneName);
                if (idx < 0)
                {
                    for (var b = 0; b < _boneCount; b++)
                    {
                        if (string.Equals(_rig.Skeleton.GetBoneName(b), boneName, StringComparison.OrdinalIgnoreCase))
                        {
                            idx = b;
                            break;
                        }
                    }
                }

                boneIndices[i] = idx;
            }

            _boundBakeBoneIndicesByKey[cache.CacheKey] = boneIndices;
        }

        if (_bakedRotScratch.Length < cache.BoneCount)
            _bakedRotScratch = new NumQuaternion[cache.BoneCount];
        if (cache.HasPositions && _bakedPosScratch.Length < cache.BoneCount)
            _bakedPosScratch = new NumVector3[cache.BoneCount];
        if (cache.HasScales && _bakedScaleScratch.Length < cache.BoneCount)
            _bakedScaleScratch = new NumVector3[cache.BoneCount];

        var rotSpan = _bakedRotScratch.AsSpan(0, cache.BoneCount);
        var posSpan = cache.HasPositions ? _bakedPosScratch.AsSpan(0, cache.BoneCount) : Span<NumVector3>.Empty;
        var scaleSpan = cache.HasScales ? _bakedScaleScratch.AsSpan(0, cache.BoneCount) : Span<NumVector3>.Empty;
        if (!cache.SamplePose(timeSeconds, rotSpan, posSpan, scaleSpan, out var wrotePositions, out var wroteScales))
            return 0;

        var fullWeight = weight >= 1f - 1e-4f;
        var applied = 0;
        for (var i = 0; i < cache.BoneCount; i++)
        {
            var boneIdx = boneIndices[i];
            if (boneIdx < 0 || boneIdx >= _boneCount)
                continue;

            var q = rotSpan[i];
            var targetRot = new Quaternion(q.X, q.Y, q.Z, q.W).Normalized();
            if (fullWeight)
            {
                _rig.Skeleton.SetBonePoseRotation(boneIdx, targetRot);
                if (wrotePositions)
                {
                    var p = posSpan[i];
                    _rig.Skeleton.SetBonePosePosition(boneIdx, new Vector3(p.X, p.Y, p.Z));
                }

                if (wroteScales)
                {
                    var s = scaleSpan[i];
                    _rig.Skeleton.SetBonePoseScale(boneIdx, new Vector3(s.X, s.Y, s.Z));
                }
            }
            else
            {
                var curRot = _rig.Skeleton.GetBonePoseRotation(boneIdx).Normalized();
                _rig.Skeleton.SetBonePoseRotation(boneIdx, curRot.Slerp(targetRot, weight).Normalized());
                if (wrotePositions)
                {
                    var p = posSpan[i];
                    var curPos = _rig.Skeleton.GetBonePosePosition(boneIdx);
                    _rig.Skeleton.SetBonePosePosition(boneIdx, curPos.Lerp(new Vector3(p.X, p.Y, p.Z), weight));
                }

                if (wroteScales)
                {
                    var s = scaleSpan[i];
                    var curScale = _rig.Skeleton.GetBonePoseScale(boneIdx);
                    _rig.Skeleton.SetBonePoseScale(boneIdx, curScale.Lerp(new Vector3(s.X, s.Y, s.Z), weight));
                }
            }

            applied++;
        }

        return applied;
    }

    public bool TryGetLimbEndWorldPosition(ContactIkLimb limb, Transform3D skeletonWorldTransform, out Vector3 worldPosition)
    {
        var endIdx = limb switch
        {
            ContactIkLimb.LeftHand => _leftArmChain.End,
            ContactIkLimb.RightHand => _rightArmChain.End,
            ContactIkLimb.LeftFoot => _leftLegChain.End,
            ContactIkLimb.RightFoot => _rightLegChain.End,
            _ => _hipsBoneIdx
        };

        if (endIdx < 0 || endIdx >= _boneCount)
        {
            worldPosition = Vector3.Zero;
            return false;
        }

        worldPosition = skeletonWorldTransform * _rig.Skeleton.GetBoneGlobalPose(endIdx).Origin;
        return true;
    }

    /// <summary>
    /// Computes the current posed leg bend direction (knee offset perpendicular to the hip-to-foot axis)
    /// in world space so Foot-Locking IK tracks natural knee turn-out when already bent.
    /// </summary>
    public bool TryGetKneePoleHintWorld(ContactIkLimb limb, Transform3D skeletonWorldTransform, out Vector3 poleHintWorld)
    {
        var (upperIdx, lowerIdx, endIdx) = limb switch
        {
            ContactIkLimb.LeftFoot => _leftLegChain,
            ContactIkLimb.RightFoot => _rightLegChain,
            _ => (-1, -1, -1)
        };

        if (upperIdx < 0 || lowerIdx < 0 || endIdx < 0)
        {
            poleHintWorld = Vector3.Zero;
            return false;
        }

        var rootWorld = skeletonWorldTransform * _rig.Skeleton.GetBoneGlobalPose(upperIdx).Origin;
        var midWorld = skeletonWorldTransform * _rig.Skeleton.GetBoneGlobalPose(lowerIdx).Origin;
        var endWorld = skeletonWorldTransform * _rig.Skeleton.GetBoneGlobalPose(endIdx).Origin;
        var axis = endWorld - rootWorld;
        var axisLenSq = axis.LengthSquared();
        if (axisLenSq < 1e-6f)
        {
            poleHintWorld = Vector3.Zero;
            return false;
        }

        var axisDir = axis / MathF.Sqrt(axisLenSq);
        var toMid = midWorld - rootWorld;
        var bend = toMid - (axisDir * toMid.Dot(axisDir));
        if (bend.LengthSquared() < 0.0004f)
        {
            poleHintWorld = Vector3.Zero;
            return false;
        }

        poleHintWorld = bend.Normalized();
        return true;
    }

    /// <summary>
    /// Applies deterministic 2-bone Foot-Locking leg IK targets while preserving each planted foot's
    /// pre-IK world orientation (blended by lock weight) so locked feet stay level on the floor, then
    /// re-evaluates MMD/append bone inheritance rules.
    /// </summary>
    public void ApplyFootLockIkTargets(
        IReadOnlyList<ContactIkTarget> targets,
        Transform3D skeletonWorldTransform)
    {
        if (targets.Count == 0)
            return;

        var appliedAny = false;
        for (var i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            if (t.Weight <= 1e-4f)
                continue;

            var endIdx = t.Limb switch
            {
                ContactIkLimb.LeftFoot => _leftLegChain.End,
                ContactIkLimb.RightFoot => _rightLegChain.End,
                _ => -1
            };
            if (endIdx < 0 || endIdx >= _boneCount)
                continue;

            var preEndWorldRot = (skeletonWorldTransform.Basis * _rig.Skeleton.GetBoneGlobalPose(endIdx).Basis)
                .Orthonormalized()
                .GetRotationQuaternion();

            ApplyTwoBoneLimbIk(t, skeletonWorldTransform);
            appliedAny = true;

            // Preserve the planted foot's pre-IK world orientation blended by lock weight so shin adjustment
            // does not pitch the sole through the floor.
            var postEndWorldRot = (skeletonWorldTransform.Basis * _rig.Skeleton.GetBoneGlobalPose(endIdx).Basis)
                .Orthonormalized()
                .GetRotationQuaternion();
            if (postEndWorldRot.Dot(preEndWorldRot) < 0f)
                preEndWorldRot = -preEndWorldRot;

            var desiredEndWorldRot = postEndWorldRot.Slerp(preEndWorldRot, Math.Clamp(t.Weight, 0f, 1f)).Normalized();
            var parentIdx = _rig.Skeleton.GetBoneParent(endIdx);
            var parentWorldRot = parentIdx >= 0
                ? (skeletonWorldTransform.Basis * _rig.Skeleton.GetBoneGlobalPose(parentIdx).Basis).Orthonormalized().GetRotationQuaternion()
                : skeletonWorldTransform.Basis.Orthonormalized().GetRotationQuaternion();
            var newLocalRot = (parentWorldRot.Inverse() * desiredEndWorldRot).Normalized();
            _rig.Skeleton.SetBonePoseRotation(endIdx, newLocalRot);
        }

        if (appliedAny)
            ApplyBoneInheritanceRules();
    }

    private void ApplyHipsHeightIk(ContactIkTarget target, Transform3D skeletonWorldTransform, float characterScale)
    {
        if (_hipsBoneIdx < 0 || _hipsBoneIdx >= _boneCount || target.Weight <= 1e-4f)
            return;

        var hipsGlobal = _rig.Skeleton.GetBoneGlobalPose(_hipsBoneIdx);
        var hipsWorldY = (skeletonWorldTransform * hipsGlobal.Origin).Y;
        var deltaWorldY = ContactIkSolver.ComputeSeatedHipsDeltaY(hipsWorldY, target.WorldTarget.Y, characterScale, target.Weight);
        if (MathF.Abs(deltaWorldY) <= 1e-4f)
            return;

        var parentIdx = _rig.Skeleton.GetBoneParent(_hipsBoneIdx);
        var parentWorldBasis = parentIdx >= 0
            ? skeletonWorldTransform.Basis * _rig.Skeleton.GetBoneGlobalPose(parentIdx).Basis
            : skeletonWorldTransform.Basis;

        var parentDet = parentWorldBasis.Determinant();
        if (!float.IsFinite(parentDet) || MathF.Abs(parentDet) < 1e-8f)
            return;

        var deltaLocal = parentWorldBasis.Inverse() * new Vector3(0f, deltaWorldY, 0f);
        var curLocalPos = _rig.Skeleton.GetBonePosePosition(_hipsBoneIdx);
        _rig.Skeleton.SetBonePosePosition(_hipsBoneIdx, curLocalPos + deltaLocal);
    }

    private void ApplyTwoBoneLimbIk(ContactIkTarget target, Transform3D skeletonWorldTransform)
    {
        var (upperIdx, lowerIdx, endIdx) = target.Limb switch
        {
            ContactIkLimb.LeftHand => _leftArmChain,
            ContactIkLimb.RightHand => _rightArmChain,
            ContactIkLimb.LeftFoot => _leftLegChain,
            ContactIkLimb.RightFoot => _rightLegChain,
            _ => (-1, -1, -1)
        };

        if (upperIdx < 0 || lowerIdx < 0 || endIdx < 0 || target.Weight <= 1e-4f)
            return;

        var rootWorld = skeletonWorldTransform * _rig.Skeleton.GetBoneGlobalPose(upperIdx).Origin;
        var midWorld = skeletonWorldTransform * _rig.Skeleton.GetBoneGlobalPose(lowerIdx).Origin;
        var endWorld = skeletonWorldTransform * _rig.Skeleton.GetBoneGlobalPose(endIdx).Origin;

        var solved = ContactIkSolver.SolveTwoBoneIk(
            ToNumVec(rootWorld),
            ToNumVec(midWorld),
            ToNumVec(endWorld),
            target.WorldTarget,
            target.PoleDirectionWorld,
            target.Weight);

        if (!solved.IsValid)
            return;

        ApplyWorldRotationDeltaToBone(upperIdx, ToGodotQuat(solved.UpperDeltaWorld), skeletonWorldTransform);
        ApplyWorldRotationDeltaToBone(lowerIdx, ToGodotQuat(solved.LowerDeltaWorld), skeletonWorldTransform);
    }

    private void ApplyWorldRotationDeltaToBone(int boneIdx, Quaternion worldDelta, Transform3D skeletonWorldTransform)
    {
        var curWorldRot = (skeletonWorldTransform.Basis * _rig.Skeleton.GetBoneGlobalPose(boneIdx).Basis)
            .Orthonormalized()
            .GetRotationQuaternion();
        var newWorldRot = (worldDelta * curWorldRot).Normalized();

        var parentIdx = _rig.Skeleton.GetBoneParent(boneIdx);
        var parentWorldRot = parentIdx >= 0
            ? (skeletonWorldTransform.Basis * _rig.Skeleton.GetBoneGlobalPose(parentIdx).Basis).Orthonormalized().GetRotationQuaternion()
            : skeletonWorldTransform.Basis.Orthonormalized().GetRotationQuaternion();

        var newLocalRot = (parentWorldRot.Inverse() * newWorldRot).Normalized();
        _rig.Skeleton.SetBonePoseRotation(boneIdx, newLocalRot);
    }

    private static NumVector3 ToNumVec(Vector3 v) => new(v.X, v.Y, v.Z);
    private static Quaternion ToGodotQuat(NumQuaternion q) => new(q.X, q.Y, q.Z, q.W);

    /// <summary>
    /// Deterministically composites an ordered list of evaluated layers (index <c>0</c> = highest priority)
    /// plus an optional <see cref="LipSyncPoseSample"/>.
    /// </summary>
    public void ApplyLayers(
        IReadOnlyList<EvaluatedCharacterLayerState> layers,
        LipSyncPoseSample? lipSync = null)
    {
        ApplyLayersCore(layers, lipSync);
        ApplyBoneInheritanceRules();
    }

    private void ApplyLayersCore(
        IReadOnlyList<EvaluatedCharacterLayerState> layers,
        LipSyncPoseSample? lipSync)
    {
        ArgumentNullException.ThrowIfNull(layers);

        _rig.Skeleton.ResetBonePoses();
        ResetAllBlendShapes();
        Array.Clear(_claimedBones, 0, _boneCount);
        Array.Clear(_claimedBlendShapes, 0, _claimedBlendShapes.Length);

        var totalApplied = 0;
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (!layer.IsContributing || layer.PoseSample is not { Primary: not null } sample)
                continue;

            totalApplied += CompositeTrackSampleLayer(sample);
        }

        LastAppliedBoneCount = totalApplied;
        ApplyLipSyncPose(lipSync);
    }

    /// <summary>
    /// Deterministically poses the character skeleton at explicit time <paramref name="timeSeconds"/>
    /// for single-track standalone preview usage.
    /// </summary>
    public TrackSample? ApplyTime(float timeSeconds)
    {
        if (_track is null || _track.Segments.Count == 0)
        {
            _rig.Skeleton.ResetBonePoses();
            ResetAllBlendShapes();
            return null;
        }

        var sample = _track.Evaluate(timeSeconds);
        if (sample.Primary is null)
            return sample;

        _rig.Skeleton.ResetBonePoses();
        ResetAllBlendShapes();
        Array.Clear(_claimedBones, 0, _boneCount);
        Array.Clear(_claimedBlendShapes, 0, _claimedBlendShapes.Length);

        if (ManageRootTransformInternally)
            UpdateDeterministicRootPosition(sample.TimeSeconds);

        LastAppliedBoneCount = CompositeTrackSampleLayer(sample);
        ApplyBoneInheritanceRules();
        return sample;
    }

    /// <summary>
    /// Deterministically poses the character skeleton for a single isolated <see cref="CompiledSegment"/>
    /// at explicit local clip time <paramref name="localClipTimeSeconds"/> (used for unblended Transition Ghosts).
    /// </summary>
    public bool ApplySingleSegment(CompiledSegment segment, float localClipTimeSeconds)
    {
        ArgumentNullException.ThrowIfNull(segment);

        _rig.Skeleton.ResetBonePoses();
        ResetAllBlendShapes();
        Array.Clear(_claimedBones, 0, _boneCount);
        Array.Clear(_claimedBlendShapes, 0, _claimedBlendShapes.Length);

        var evalTrackTime = segment.Speed > 1e-4f
            ? segment.StartTime + (localClipTimeSeconds / segment.Speed)
            : segment.StartTime;
        var singleSample = new TrackSample(
            TimeSeconds: evalTrackTime,
            Primary: new SegmentSample(segment, localClipTimeSeconds, 0f, 1f),
            Secondary: null,
            BlendWeight: 0f);

        var applied = CompositeTrackSampleLayer(singleSample);
        LastAppliedBoneCount = applied;
        ApplyBoneInheritanceRules();
        return applied > 0;
    }

    /// <summary>
    /// Evaluates topologically ordered MMD append/inherit transform rules (e.g., D-bones <c>左足D</c>,
    /// <c>左ひざD</c>, <c>左足首D</c>, arm twist bones, and shoulder/hip cancel bones) with zero per-frame allocations.
    /// </summary>
    public void ApplyBoneInheritanceRules()
    {
        var rules = _rig.BoneInheritanceRules;
        if (rules.Count == 0)
            return;

        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if ((uint)rule.TargetBoneIndex >= (uint)_boneCount ||
                (uint)rule.SourceBoneIndex >= (uint)_boneCount)
            {
                continue;
            }

            if (rule.InheritRotation)
            {
                var srcRestRot = _rig.Skeleton.GetBoneRest(rule.SourceBoneIndex).Basis.GetRotationQuaternion();
                var srcPoseRot = _rig.Skeleton.GetBonePoseRotation(rule.SourceBoneIndex);
                var deltaRot = (srcRestRot.Inverse() * srcPoseRot).Normalized();
                if (deltaRot.W < 0f)
                    deltaRot = new Quaternion(-deltaRot.X, -deltaRot.Y, -deltaRot.Z, -deltaRot.W);

                Quaternion weightedDelta;
                if (MathF.Abs(rule.Weight - 1f) < 1e-4f)
                {
                    weightedDelta = deltaRot;
                }
                else if (MathF.Abs(rule.Weight + 1f) < 1e-4f)
                {
                    weightedDelta = deltaRot.Inverse();
                }
                else
                {
                    var angle = deltaRot.GetAngle();
                    if (angle > 1e-4f)
                    {
                        var axis = deltaRot.GetAxis();
                        var axisLenSq = axis.LengthSquared();
                        weightedDelta = axisLenSq > 1e-8f
                            ? new Quaternion(axis / MathF.Sqrt(axisLenSq), angle * rule.Weight).Normalized()
                            : Quaternion.Identity;
                    }
                    else
                    {
                        weightedDelta = Quaternion.Identity;
                    }
                }

                if (weightedDelta != Quaternion.Identity)
                {
                    var targetPoseRot = _rig.Skeleton.GetBonePoseRotation(rule.TargetBoneIndex);
                    _rig.Skeleton.SetBonePoseRotation(rule.TargetBoneIndex, (targetPoseRot * weightedDelta).Normalized());
                }
            }

            if (rule.InheritTranslation)
            {
                var srcRestPos = _rig.Skeleton.GetBoneRest(rule.SourceBoneIndex).Origin;
                var srcPosePos = _rig.Skeleton.GetBonePosePosition(rule.SourceBoneIndex);
                var deltaPos = (srcPosePos - srcRestPos) * rule.Weight;
                if (deltaPos.LengthSquared() > 1e-10f)
                {
                    var targetPosePos = _rig.Skeleton.GetBonePosePosition(rule.TargetBoneIndex);
                    _rig.Skeleton.SetBonePosePosition(rule.TargetBoneIndex, targetPosePos + deltaPos);
                }
            }
        }
    }

    private int CompositeTrackSampleLayer(TrackSample sample)
    {
        if (sample.Primary is null)
            return 0;

        var primaryClip = ResolveBoundClip(sample.Primary.Segment);
        if (primaryClip is null)
            return 0;

        SampleBoundClip(primaryClip, sample.Primary.LocalClipTimeSeconds, _primaryPoses, _primaryTouched);
        ApplyClipOverridesToPoseBuffer(sample.Primary.Segment, sample.TimeSeconds, _primaryPoses, _primaryTouched);
        var primaryMask = sample.Primary.Segment.AffectedBodyParts;

        var hasSecondary = false;
        var secondaryMask = BodyPartMask.None;
        if (sample.Secondary is not null && sample.BlendWeight > 0f)
        {
            var secondaryClip = ResolveBoundClip(sample.Secondary.Segment);
            if (secondaryClip is not null)
            {
                SampleBoundClip(secondaryClip, sample.Secondary.LocalClipTimeSeconds, _secondaryPoses, _secondaryTouched);
                ApplyClipOverridesToPoseBuffer(sample.Secondary.Segment, sample.TimeSeconds, _secondaryPoses, _secondaryTouched);
                secondaryMask = sample.Secondary.Segment.AffectedBodyParts;
                hasSecondary = true;
            }
        }

        Array.Clear(_layerOwnedBones, 0, _boneCount);
        var alpha = hasSecondary ? Mathf.Clamp(sample.BlendWeight, 0f, 1f) : 0f;
        var applied = 0;

        for (var boneIdx = 0; boneIdx < _boneCount; boneIdx++)
        {
            if (_claimedBones[boneIdx])
                continue;

            var boneMask = _boneMasks[boneIdx];
            var hasFrom = _primaryTouched[boneIdx] && (primaryMask & boneMask) != BodyPartMask.None;
            var hasTo = hasSecondary && _secondaryTouched[boneIdx] && (secondaryMask & boneMask) != BodyPartMask.None;

            if (!hasFrom && !hasTo)
                continue;

            _claimedBones[boneIdx] = true;
            _layerOwnedBones[boneIdx] = true;
            applied++;

            if (!hasSecondary)
            {
                ref readonly var pose = ref _primaryPoses[boneIdx];
                if (pose.HasPosition)
                    _rig.Skeleton.SetBonePosePosition(boneIdx, pose.Position);
                if (pose.HasRotation)
                    _rig.Skeleton.SetBonePoseRotation(boneIdx, pose.Rotation);
                if (pose.HasScale)
                    _rig.Skeleton.SetBonePoseScale(boneIdx, pose.Scale);
            }
            else
            {
                ref readonly var fromPose = ref _primaryPoses[boneIdx];
                ref readonly var toPose = ref _secondaryPoses[boneIdx];
                var rest = _rig.Skeleton.GetBoneRest(boneIdx);

                if ((hasFrom && fromPose.HasPosition) || (hasTo && toPose.HasPosition))
                {
                    var pA = hasFrom && fromPose.HasPosition ? fromPose.Position : rest.Origin;
                    var pB = hasTo && toPose.HasPosition ? toPose.Position : rest.Origin;
                    _rig.Skeleton.SetBonePosePosition(boneIdx, pA.Lerp(pB, alpha));
                }

                if ((hasFrom && fromPose.HasRotation) || (hasTo && toPose.HasRotation))
                {
                    var qA = hasFrom && fromPose.HasRotation ? fromPose.Rotation : rest.Basis.GetRotationQuaternion();
                    var qB = hasTo && toPose.HasRotation ? toPose.Rotation : rest.Basis.GetRotationQuaternion();
                    _rig.Skeleton.SetBonePoseRotation(boneIdx, qA.Slerp(qB, alpha).Normalized());
                }

                if ((hasFrom && fromPose.HasScale) || (hasTo && toPose.HasScale))
                {
                    var sA = hasFrom && fromPose.HasScale ? fromPose.Scale : rest.Basis.Scale;
                    var sB = hasTo && toPose.HasScale ? toPose.Scale : rest.Basis.Scale;
                    _rig.Skeleton.SetBonePoseScale(boneIdx, sA.Lerp(sB, alpha));
                }
            }
        }

        var effectiveLayerMask = hasSecondary ? (primaryMask | secondaryMask) : primaryMask;
        ApplyClipBlendShapesForOwnedLayer(
            primaryClip,
            sample.Primary.Segment,
            sample.Primary.LocalClipTimeSeconds,
            hasSecondary ? ResolveBoundClip(sample.Secondary!.Segment) : null,
            hasSecondary ? sample.Secondary!.Segment : null,
            hasSecondary ? sample.Secondary!.LocalClipTimeSeconds : 0f,
            sample.TimeSeconds,
            alpha,
            effectiveLayerMask);
        ApplyCustomParametersForOwnedLayer(sample, effectiveLayerMask);
        return applied;
    }

    private void ApplyCustomParametersForOwnedLayer(TrackSample sample, BodyPartMask effectiveLayerMask)
    {
        if (sample.Primary is null)
            return;

        var primaryParams = sample.Primary.Segment.ResolvedParameters;
        var secondaryParams = sample.Secondary?.Segment.ResolvedParameters;
        if (primaryParams.Count == 0 && (secondaryParams is null || secondaryParams.Count == 0))
            return;

        // 1. Apply matching mesh blendshapes only if this layer affects FaceBlendshapes and they aren't claimed yet.
        if (effectiveLayerMask.HasFlag(BodyPartMask.FaceBlendshapes))
        {
            for (var i = 0; i < _blendShapeBindings.Count; i++)
            {
                if (_claimedBlendShapes[i])
                    continue;

                var (mesh, blendIdx, nameLower) = _blendShapeBindings[i];
                if (primaryParams.ContainsKey(nameLower) ||
                    (secondaryParams is not null && secondaryParams.ContainsKey(nameLower)))
                {
                    var weight = sample.EvaluateFloatParameter(nameLower, 0f);
                    mesh.SetBlendShapeValue(blendIdx, weight);
                    _claimedBlendShapes[i] = true;
                }
            }

            for (var i = 0; i < _vrmExpressionBindings.Count; i++)
            {
                var expr = _vrmExpressionBindings[i];
                if (primaryParams.ContainsKey(expr.PresetLower) ||
                    (secondaryParams is not null && secondaryParams.ContainsKey(expr.PresetLower)))
                {
                    var paramWeight = sample.EvaluateFloatParameter(expr.PresetLower, 0f);
                    if (expr.IsBinary)
                        paramWeight = paramWeight >= 0.5f ? 1f : 0f;
                    ApplyResolvedVrmExpression(expr, Math.Clamp(paramWeight, 0f, 1f));
                }
            }
        }

        // 2. Apply procedural humanoid modifiers strictly to bones claimed by this layer.
        var intensity = sample.EvaluateFloatParameter("pose_intensity", 1.0f);
        if (sample.EvaluateBoolParameter("enthusiastic", false))
            intensity *= 1.25f;

        if (MathF.Abs(intensity - 1.0f) > 0.001f)
            ScaleOwnedPoseRotationsFromRest(intensity);

        var torsoLeanDeg = sample.EvaluateFloatParameter("torso_lean", 0.0f);
        var posture = sample.EvaluateEnumParameter("posture");
        if (string.Equals(posture, "proud", StringComparison.Ordinal) ||
            string.Equals(posture, "upright", StringComparison.Ordinal))
        {
            torsoLeanDeg -= 8.0f;
        }
        else if (string.Equals(posture, "slouched", StringComparison.Ordinal))
        {
            torsoLeanDeg += 12.0f;
        }

        if (MathF.Abs(torsoLeanDeg) > 0.01f)
        {
            var halfRad = Mathf.DegToRad(torsoLeanDeg * 0.5f);
            if (_spineBoneIdx >= 0 && _layerOwnedBones[_spineBoneIdx])
                AddLocalBonePitch(_spineBoneIdx, halfRad);
            if (_chestBoneIdx >= 0 && _layerOwnedBones[_chestBoneIdx])
                AddLocalBonePitch(_chestBoneIdx, halfRad);
        }

        var headTurnDeg = sample.EvaluateFloatParameter("head_turn", 0.0f);
        if (MathF.Abs(headTurnDeg) > 0.01f && _headBoneIdx >= 0 && _layerOwnedBones[_headBoneIdx])
            AddLocalBoneYaw(_headBoneIdx, Mathf.DegToRad(headTurnDeg));
    }

    private void ApplyLipSyncPose(LipSyncPoseSample? lipSync)
    {
        if (lipSync is null || !lipSync.IsActive)
            return;

        if (_hasLipSyncBlendShapes)
        {
            var appliedViaVrm = false;
            for (var i = 0; i < _vrmExpressionBindings.Count; i++)
            {
                var expr = _vrmExpressionBindings[i];
                if (lipSync.EvaluateBlendShapeWeight(expr.PresetLower) is float weight)
                {
                    ApplyResolvedVrmExpression(expr, weight);
                    appliedViaVrm = true;
                }
            }

            if (!appliedViaVrm)
            {
                for (var i = 0; i < _blendShapeBindings.Count; i++)
                {
                    var (mesh, blendIdx, nameLower) = _blendShapeBindings[i];
                    if (lipSync.EvaluateBlendShapeWeight(nameLower) is float weight)
                        mesh.SetBlendShapeValue(blendIdx, weight);
                }
            }

            return;
        }

        // Fallback 1: Rig has a dedicated Jaw bone without mouth morph targets.
        if (_jawBoneIdx >= 0)
        {
            AddLocalBonePitch(_jawBoneIdx, Mathf.DegToRad(lipSync.MouthOpen * 24.0f));
            return;
        }

        // Fallback 2: Mannequin / stylized rig lacking both mouth blendshapes and jaw bone ->
        // subtle, deterministic speech head cadence driven by MouthOpen / MouthWide / MouthRound.
        if (_headBoneIdx >= 0)
        {
            var speechPitchRad = Mathf.DegToRad((lipSync.MouthOpen * 5.5f) - (lipSync.LipPress * 1.8f));
            var speechRollRad = Mathf.DegToRad((lipSync.MouthWide - lipSync.MouthRound) * 2.5f);
            AddLocalBonePitch(_headBoneIdx, speechPitchRad);
            AddLocalBoneRoll(_headBoneIdx, speechRollRad);
        }
    }

    /// <summary>
    /// Computes the posed world-space Head position and orthonormal basis (Right, Up, Forward) for
    /// rig-orientation-independent Eye Look-At solving across glTF, VRM 0.x/1.0, FBX, and MMD rigs.
    /// </summary>
    public bool TryGetHeadWorldFrame(
        Transform3D skelWorld,
        out Vector3 headWorldPos,
        out Vector3 headRightWorld,
        out Vector3 headUpWorld,
        out Vector3 headForwardWorld)
    {
        if (_headBoneIdx < 0 || _headBoneIdx >= _boneCount)
        {
            headWorldPos = skelWorld.Origin + new Vector3(0f, 1.55f, 0f);
            var rootRot = skelWorld.Basis.Orthonormalized().GetRotationQuaternion();
            headForwardWorld = (rootRot * Vector3.Back).Normalized();
            headUpWorld = (rootRot * Vector3.Up).Normalized();
            headRightWorld = headForwardWorld.Cross(headUpWorld).Normalized();
            return false;
        }

        var headGlobal = _rig.Skeleton.GetBoneGlobalPose(_headBoneIdx);
        headWorldPos = skelWorld * headGlobal.Origin;

        var skelRot = skelWorld.Basis.Orthonormalized().GetRotationQuaternion();
        var headPoseRot = headGlobal.Basis.Orthonormalized().GetRotationQuaternion();
        // Delta from rest head orientation in skeleton space applied to canonical +Z forward / +Y up.
        var worldDeltaFromRest = skelRot * headPoseRot * _headRestInvInRoot;

        headForwardWorld = (worldDeltaFromRest * Vector3.Back).Normalized();
        headUpWorld = (worldDeltaFromRest * Vector3.Up).Normalized();
        headRightWorld = headForwardWorld.Cross(headUpWorld).Normalized();
        if (headRightWorld.LengthSquared() < 1e-6f)
            headRightWorld = Vector3.Left;
        else
            headUpWorld = headRightWorld.Cross(headForwardWorld).Normalized();

        return true;
    }

    /// <summary>
    /// Deterministically overlays facial emotion presets, auto-blink, and eye/head look-at onto the
    /// character's blendshapes and head/eye bones without clobbering active audio lip-sync visemes.
    /// </summary>
    public void ApplyFacialExpressionAndGaze(
        EvaluatedFacialExpressionState? expr,
        bool lipSyncActive,
        EyeLookAtResult lookAt,
        bool allowHeadTurn,
        Transform3D skelWorld)
    {
        if (expr is null || (!expr.IsActive && !lookAt.IsActive))
            return;

        // 1. Apply eye & subtle head-follow rotations via rig-independent world-space delta.
        if (lookAt.IsActive &&
            TryGetHeadWorldFrame(skelWorld, out _, out var headRight, out var headUp, out _))
        {
            if (allowHeadTurn &&
                (MathF.Abs(lookAt.HeadYawDegrees) > 0.05f || MathF.Abs(lookAt.HeadPitchDegrees) > 0.05f))
            {
                if (_neckBoneIdx >= 0 && _headBoneIdx >= 0)
                {
                    ApplyWorldDeltaRotationToBone(_neckBoneIdx, skelWorld, headUp, headRight, lookAt.HeadYawDegrees * 0.35f, lookAt.HeadPitchDegrees * 0.35f);
                    ApplyWorldDeltaRotationToBone(_headBoneIdx, skelWorld, headUp, headRight, lookAt.HeadYawDegrees * 0.65f, lookAt.HeadPitchDegrees * 0.65f);
                }
                else if (_headBoneIdx >= 0)
                {
                    ApplyWorldDeltaRotationToBone(_headBoneIdx, skelWorld, headUp, headRight, lookAt.HeadYawDegrees, lookAt.HeadPitchDegrees);
                }
            }

            if (MathF.Abs(lookAt.EyeYawDegrees) > 0.05f || MathF.Abs(lookAt.EyePitchDegrees) > 0.05f)
            {
                if (_leftEyeBoneIdx >= 0)
                    ApplyWorldDeltaRotationToBone(_leftEyeBoneIdx, skelWorld, headUp, headRight, lookAt.EyeYawDegrees, lookAt.EyePitchDegrees);
                if (_rightEyeBoneIdx >= 0)
                    ApplyWorldDeltaRotationToBone(_rightEyeBoneIdx, skelWorld, headUp, headRight, lookAt.EyeYawDegrees, lookAt.EyePitchDegrees);
            }
        }

        // 2. Apply VRM expression presets first (when present), then direct glTF/ARKit/MMD blendshapes.
        var appliedVrmAny = false;
        for (var i = 0; i < _vrmExpressionBindings.Count; i++)
        {
            var vrmExpr = _vrmExpressionBindings[i];
            if (expr.EvaluateBlendShapeWeight(
                    vrmExpr.PresetLower,
                    lipSyncActive,
                    lookAt.LookLeftWeight,
                    lookAt.LookRightWeight,
                    lookAt.LookUpWeight,
                    lookAt.LookDownWeight) is float weight && weight > 1e-4f)
            {
                if (vrmExpr.IsBinary)
                    weight = weight >= 0.5f ? 1f : 0f;
                ApplyResolvedVrmExpression(vrmExpr, Math.Clamp(weight, 0f, 1f));
                appliedVrmAny = true;
            }
        }

        if (!appliedVrmAny)
        {
            for (var i = 0; i < _blendShapeBindings.Count; i++)
            {
                var (mesh, blendIdx, nameLower) = _blendShapeBindings[i];
                if (expr.EvaluateBlendShapeWeight(
                        nameLower,
                        lipSyncActive,
                        lookAt.LookLeftWeight,
                        lookAt.LookRightWeight,
                        lookAt.LookUpWeight,
                        lookAt.LookDownWeight) is float weight && weight > 1e-4f)
                {
                    var current = mesh.GetBlendShapeValue(blendIdx);
                    mesh.SetBlendShapeValue(blendIdx, MathF.Max(current, Math.Clamp(weight, 0f, 1f)));
                }
            }
        }
    }

    private void ApplyWorldDeltaRotationToBone(
        int boneIdx,
        Transform3D skelWorld,
        Vector3 headUpWorld,
        Vector3 headRightWorld,
        float yawDegrees,
        float pitchDegrees)
    {
        if (boneIdx < 0 || boneIdx >= _boneCount)
            return;

        var yawRad = Mathf.DegToRad(yawDegrees);
        var pitchRad = Mathf.DegToRad(pitchDegrees);
        var worldDelta = (new Quaternion(headUpWorld, yawRad) * new Quaternion(headRightWorld, pitchRad)).Normalized();

        var parentIdx = _rig.Skeleton.GetBoneParent(boneIdx);
        var parentWorldBasis = parentIdx >= 0
            ? (skelWorld.Basis * _rig.Skeleton.GetBoneGlobalPose(parentIdx).Basis).Orthonormalized()
            : skelWorld.Basis.Orthonormalized();
        var parentWorldRot = parentWorldBasis.GetRotationQuaternion();

        var localDelta = (parentWorldRot.Inverse() * worldDelta * parentWorldRot).Normalized();
        var curPoseRot = _rig.Skeleton.GetBonePoseRotation(boneIdx);
        _rig.Skeleton.SetBonePoseRotation(boneIdx, (localDelta * curPoseRot).Normalized());
    }

    /// <summary>
    /// Deterministically integrates forward displacement from <c>0</c> to <paramref name="clampedTime"/>
    /// using explicit <see cref="CompiledSegment.RootVelocityMetersPerSecond"/> metadata.
    /// </summary>
    private void UpdateDeterministicRootPosition(float clampedTime)
    {
        if (!EnableRootMotionPreview || _track is null)
        {
            _rig.RootNode.Position = Vector3.Zero;
            return;
        }

        var forwardMeters = CompiledCharacterTrack.IntegrateRootDisplacement(_track, clampedTime);
        var wrappedZ = ((forwardMeters + 3.0f) % 8.0f) - 3.0f;
        _rig.RootNode.Position = new Vector3(0f, 0f, forwardMeters > 0.001f ? wrappedZ : 0f);
    }

    private BoundClip? ResolveBoundClip(CompiledSegment segment)
    {
        return ResolveBoundClip(segment.PackId, segment.Clip, segment.Mirror);
    }

    private BoundClip? ResolveBoundClip(string? packId, AnimationClipRef clip, bool mirror)
    {
        var key = (packId, clip.File, clip.Clip, mirror);
        if (_boundClipCache.TryGetValue(key, out var cached))
            return cached;

        BoundClip? bound = null;
        if (_assetResolver.TryResolveFilePath(packId, clip.File, out var resolvedPath) &&
            File.Exists(resolvedPath))
        {
            var anim = _adapter.LoadAndRetargetClip(resolvedPath, clip.Clip, _rig, mirror);
            if (anim is not null)
                bound = BindClipToSkeleton(anim);
        }

        _boundClipCache[key] = bound;
        return bound;
    }

    private void ApplyClipOverridesToPoseBuffer(
        CompiledSegment segment,
        float trackTimeSeconds,
        BonePoseSample[] poseBuffer,
        bool[] touchedBuffer)
    {
        var overrides = segment.ClipOverrides;
        if (overrides.Count == 0)
            return;

        for (var i = 0; i < overrides.Count; i++)
        {
            var ov = overrides[i];
            var ovClip = ResolveBoundClip(ov.PackId ?? segment.PackId, ov.Clip, segment.Mirror);
            if (ovClip is null)
                continue;

            var ovTime = ov.EvaluateClipTime(segment.StartTime, segment.Speed, trackTimeSeconds);
            SampleBoundClip(ovClip, ovTime, _overridePoses, _overrideTouched);

            var ovMask = ov.AffectedBodyParts;
            for (var boneIdx = 0; boneIdx < _boneCount; boneIdx++)
            {
                if (!_overrideTouched[boneIdx])
                    continue;

                if ((ovMask & _boneMasks[boneIdx]) == BodyPartMask.None)
                    continue;

                poseBuffer[boneIdx] = _overridePoses[boneIdx];
                touchedBuffer[boneIdx] = true;
            }
        }
    }

    private BoundClip BindClipToSkeleton(Animation anim)
    {
        var trackCount = anim.GetTrackCount();
        var boundTracks = new List<BoundTrack>(trackCount);
        var boundBlendShapes = new List<BoundBlendShapeTrack>();

        for (var t = 0; t < trackCount; t++)
        {
            var trackType = anim.TrackGetType(t);
            if (trackType == Animation.TrackType.BlendShape)
            {
                var morphName = anim.TrackGetPath(t).GetConcatenatedSubNames().ToString();
                if (!string.IsNullOrWhiteSpace(morphName))
                    BindMorphTrack(t, morphName, boundBlendShapes);
                continue;
            }

            if (trackType is not (Animation.TrackType.Position3D or Animation.TrackType.Rotation3D or Animation.TrackType.Scale3D))
                continue;

            var boneName = anim.TrackGetPath(t).GetConcatenatedSubNames().ToString();
            var boneIdx = _rig.Skeleton.FindBone(boneName);
            if (boneIdx < 0 || boneIdx >= _boneCount)
                continue;

            boundTracks.Add(new BoundTrack(t, boneIdx, trackType));
        }

        return new BoundClip(anim, boundTracks.ToArray(), boundBlendShapes.ToArray());
    }

    private void BindMorphTrack(int trackIndex, string morphName, List<BoundBlendShapeTrack> output)
    {
        var lower = morphName.Trim().ToLowerInvariant();
        var matchedDirect = false;
        for (var i = 0; i < _blendShapeBindings.Count; i++)
        {
            if (string.Equals(_blendShapeBindings[i].NameLower, lower, StringComparison.Ordinal))
            {
                output.Add(new BoundBlendShapeTrack(trackIndex, BindingIndex: i, VrmExpressionIndex: -1));
                matchedDirect = true;
            }
        }

        if (matchedDirect)
            return;

        // Fallback: map common Japanese MMD morph names to VRM expression presets for cross-rig VPD/VMD playback.
        var vrmAlias = MapMmdMorphToVrmPreset(lower);
        if (vrmAlias is null)
            return;

        for (var i = 0; i < _vrmExpressionBindings.Count; i++)
        {
            if (string.Equals(_vrmExpressionBindings[i].PresetLower, vrmAlias, StringComparison.Ordinal))
            {
                output.Add(new BoundBlendShapeTrack(trackIndex, BindingIndex: -1, VrmExpressionIndex: i));
                return;
            }
        }
    }

    private static string? MapMmdMorphToVrmPreset(string lower) => lower switch
    {
        "あ" or "a" => "aa",
        "い" or "i" => "ih",
        "う" or "u" => "ou",
        "え" or "e" => "ee",
        "お" or "o" => "oh",
        "まばたき" or "blink" => "blink",
        "ウィンク" or "ウィンク左" or "ウインク" => "blinkleft",
        "ウィンク右" or "ウィンク２" => "blinkright",
        "笑い" or "にこり" or "にっこり" or "smile" => "happy",
        "怒り" or "怒る" or "angry" => "angry",
        "困る" or "悲しい" or "sad" => "sad",
        "びっくり" or "驚き" or "surprised" => "surprised",
        _ => null
    };

    private void ApplyClipBlendShapesForOwnedLayer(
        BoundClip primaryClip,
        CompiledSegment primarySegment,
        float primaryTime,
        BoundClip? secondaryClip,
        CompiledSegment? secondarySegment,
        float secondaryTime,
        float trackTimeSeconds,
        float blendWeight,
        BodyPartMask effectiveLayerMask)
    {
        if (!effectiveLayerMask.HasFlag(BodyPartMask.FaceBlendshapes))
            return;

        var activePrimary = ResolveFaceBlendShapeClip(primaryClip, primarySegment, primaryTime, trackTimeSeconds, out var activePrimaryTime);
        var hasSecondary = secondaryClip is not null && secondarySegment is not null && blendWeight > 0f;
        BoundClip? activeSecondary = null;
        var activeSecondaryTime = 0f;
        if (hasSecondary)
            activeSecondary = ResolveFaceBlendShapeClip(secondaryClip!, secondarySegment!, secondaryTime, trackTimeSeconds, out activeSecondaryTime);

        if (activePrimary.BlendShapeTracks.Length == 0 && (activeSecondary is null || activeSecondary.BlendShapeTracks.Length == 0))
            return;

        var primaryClamped = Mathf.Clamp(activePrimaryTime, 0f, activePrimary.Animation.Length);
        var primaryScale = hasSecondary ? (1f - blendWeight) : 1f;

        for (var i = 0; i < activePrimary.BlendShapeTracks.Length; i++)
        {
            var bt = activePrimary.BlendShapeTracks[i];
            var weight = activePrimary.Animation.BlendShapeTrackInterpolate(bt.TrackIndex, primaryClamped) * primaryScale;
            ApplySingleBoundBlendShape(bt, weight);
        }

        if (hasSecondary && activeSecondary is not null)
        {
            var secClamped = Mathf.Clamp(activeSecondaryTime, 0f, activeSecondary.Animation.Length);
            for (var i = 0; i < activeSecondary.BlendShapeTracks.Length; i++)
            {
                var bt = activeSecondary.BlendShapeTracks[i];
                var weight = activeSecondary.Animation.BlendShapeTrackInterpolate(bt.TrackIndex, secClamped) * blendWeight;
                ApplySingleBoundBlendShape(bt, weight, additive: true);
            }
        }
    }

    private BoundClip ResolveFaceBlendShapeClip(
        BoundClip baseClip,
        CompiledSegment segment,
        float baseClipTime,
        float trackTimeSeconds,
        out float resolvedClipTime)
    {
        var overrides = segment.ClipOverrides;
        for (var i = overrides.Count - 1; i >= 0; i--)
        {
            var ov = overrides[i];
            if (!ov.AffectedBodyParts.HasFlag(BodyPartMask.FaceBlendshapes))
                continue;

            var ovClip = ResolveBoundClip(ov.PackId ?? segment.PackId, ov.Clip, segment.Mirror);
            if (ovClip is not null && ovClip.BlendShapeTracks.Length > 0)
            {
                resolvedClipTime = ov.EvaluateClipTime(segment.StartTime, segment.Speed, trackTimeSeconds);
                return ovClip;
            }
        }

        resolvedClipTime = baseClipTime;
        return baseClip;
    }

    private void ApplySingleBoundBlendShape(BoundBlendShapeTrack bt, float weight, bool additive = false)
    {
        if (bt.BindingIndex >= 0 && bt.BindingIndex < _blendShapeBindings.Count)
        {
            if (!additive && _claimedBlendShapes[bt.BindingIndex])
                return;

            var (mesh, blendIdx, _) = _blendShapeBindings[bt.BindingIndex];
            var finalWeight = additive
                ? Math.Clamp(mesh.GetBlendShapeValue(blendIdx) + weight, 0f, 1.5f)
                : Math.Clamp(weight, 0f, 1.5f);
            mesh.SetBlendShapeValue(blendIdx, finalWeight);
            _claimedBlendShapes[bt.BindingIndex] = true;
        }
        else if (bt.VrmExpressionIndex >= 0 && bt.VrmExpressionIndex < _vrmExpressionBindings.Count)
        {
            var expr = _vrmExpressionBindings[bt.VrmExpressionIndex];
            var w = expr.IsBinary ? (weight >= 0.5f ? 1f : 0f) : Math.Clamp(weight, 0f, 1f);
            ApplyResolvedVrmExpression(expr, w);
        }
    }

    private void SampleBoundClip(
        BoundClip clip,
        float clipTimeSeconds,
        BonePoseSample[] poseBuffer,
        bool[] touchedBuffer)
    {
        Array.Clear(touchedBuffer, 0, _boneCount);
        var clampedTime = Mathf.Clamp(clipTimeSeconds, 0f, clip.Animation.Length);
        var tracks = clip.Tracks;

        for (var i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            var boneIdx = track.BoneIndex;
            if (!touchedBuffer[boneIdx])
            {
                poseBuffer[boneIdx] = default;
                touchedBuffer[boneIdx] = true;
            }

            ref var entry = ref poseBuffer[boneIdx];
            switch (track.TrackType)
            {
                case Animation.TrackType.Position3D:
                    entry.Position = clip.Animation.PositionTrackInterpolate(track.TrackIndex, clampedTime);
                    entry.HasPosition = true;
                    break;
                case Animation.TrackType.Rotation3D:
                    entry.Rotation = clip.Animation.RotationTrackInterpolate(track.TrackIndex, clampedTime).Normalized();
                    entry.HasRotation = true;
                    break;
                case Animation.TrackType.Scale3D:
                    entry.Scale = clip.Animation.ScaleTrackInterpolate(track.TrackIndex, clampedTime);
                    entry.HasScale = true;
                    break;
            }
        }
    }

    private void ScaleOwnedPoseRotationsFromRest(float factor)
    {
        for (var boneIdx = 0; boneIdx < _boneCount; boneIdx++)
        {
            if (boneIdx == _hipsBoneIdx || !_layerOwnedBones[boneIdx])
                continue;

            var restRot = _rig.Skeleton.GetBoneRest(boneIdx).Basis.GetRotationQuaternion();
            var curRot = _rig.Skeleton.GetBonePoseRotation(boneIdx);
            if (restRot.Dot(curRot) < 0f)
                curRot = new Quaternion(-curRot.X, -curRot.Y, -curRot.Z, -curRot.W);

            Quaternion scaled;
            if (factor <= 1.0f)
            {
                scaled = restRot.Slerp(curRot, Math.Clamp(factor, 0f, 1f)).Normalized();
            }
            else
            {
                var delta = (restRot.Inverse() * curRot).Normalized();
                var angle = delta.GetAngle();
                if (angle > 1e-4f)
                {
                    var axis = delta.GetAxis();
                    var axisLenSq = axis.LengthSquared();
                    scaled = axisLenSq > 1e-8f
                        ? (restRot * new Quaternion(axis / MathF.Sqrt(axisLenSq), Mathf.Min(Mathf.Pi * 0.85f, angle * factor))).Normalized()
                        : curRot;
                }
                else
                {
                    scaled = curRot;
                }
            }

            _rig.Skeleton.SetBonePoseRotation(boneIdx, scaled);
        }
    }

    private void AddLocalBonePitch(int boneIdx, float pitchRadians)
    {
        if (boneIdx < 0 || boneIdx >= _boneCount)
            return;

        var cur = _rig.Skeleton.GetBonePoseRotation(boneIdx);
        var delta = new Quaternion(Vector3.Right, pitchRadians);
        _rig.Skeleton.SetBonePoseRotation(boneIdx, (cur * delta).Normalized());
    }

    private void AddLocalBoneYaw(int boneIdx, float yawRadians)
    {
        if (boneIdx < 0 || boneIdx >= _boneCount)
            return;

        var cur = _rig.Skeleton.GetBonePoseRotation(boneIdx);
        var delta = new Quaternion(Vector3.Up, yawRadians);
        _rig.Skeleton.SetBonePoseRotation(boneIdx, (cur * delta).Normalized());
    }

    private void AddLocalBoneRoll(int boneIdx, float rollRadians)
    {
        if (boneIdx < 0 || boneIdx >= _boneCount)
            return;

        var cur = _rig.Skeleton.GetBonePoseRotation(boneIdx);
        var delta = new Quaternion(Vector3.Forward, rollRadians);
        _rig.Skeleton.SetBonePoseRotation(boneIdx, (cur * delta).Normalized());
    }

    private void ResetAllBlendShapes()
    {
        for (var i = 0; i < _blendShapeBindings.Count; i++)
        {
            var (mesh, blendIdx, _) = _blendShapeBindings[i];
            mesh.SetBlendShapeValue(blendIdx, 0f);
        }
    }

    private int FindMappedBone(HumanoidBone bone)
    {
        if (_rig.BoneMapping.TryGetBoneName(bone, out var name) && !string.IsNullOrWhiteSpace(name))
            return _rig.Skeleton.FindBone(name);
        return -1;
    }

    private static int FindJawBone(Skeleton3D skeleton, int boneCount)
    {
        for (var i = 0; i < boneCount; i++)
        {
            var name = skeleton.GetBoneName(i);
            if (name.Contains("jaw", StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    private static int FindEyeBone(Skeleton3D skeleton, int boneCount, bool isLeft)
    {
        for (var i = 0; i < boneCount; i++)
        {
            var name = skeleton.GetBoneName(i);
            var lower = name.Trim().ToLowerInvariant();
            if (isLeft)
            {
                if (lower is "lefteye" or "eye_l" or "eye.l" or "l_eye" or "left_eye" or "j_adj_l_faceeye" or "左目")
                    return i;
            }
            else
            {
                if (lower is "righteye" or "eye_r" or "eye.r" or "r_eye" or "right_eye" or "j_adj_r_faceeye" or "右目")
                    return i;
            }
        }

        return -1;
    }

    private static BodyPartMask[] BuildBoneBodyPartMasks(Skeleton3D skeleton, int boneCount)
    {
        var masks = new BodyPartMask[boneCount];
        for (var i = 0; i < boneCount; i++)
        {
            var name = skeleton.GetBoneName(i);
            if (HumanoidBoneMap.TryMatchBoneName(name, out var canonical))
            {
                masks[i] = BodyPartMaskUtility.GetMaskForBone(canonical);
            }
            else
            {
                masks[i] = BodyPartMaskUtility.ClassifyUnmappedBoneName(name);
            }
        }

        // Propagate parent masks to any remaining unclassified child bones (e.g., extra finger/twist bones).
        for (var i = 0; i < boneCount; i++)
        {
            if (masks[i] != BodyPartMask.None)
                continue;

            var cursor = skeleton.GetBoneParent(i);
            var guard = 0;
            while (cursor >= 0 && cursor < boneCount && guard++ < 64)
            {
                if (masks[cursor] != BodyPartMask.None)
                {
                    masks[i] = masks[cursor];
                    break;
                }

                cursor = skeleton.GetBoneParent(cursor);
            }

            if (masks[i] == BodyPartMask.None)
                masks[i] = BodyPartMask.HipsRoot;
        }

        return masks;
    }

    private bool DetectLipSyncBlendShapes()
    {
        var probe = LipSyncPoseSample.FromViseme(LipSyncViseme.D, 1f);
        for (var i = 0; i < _vrmExpressionBindings.Count; i++)
        {
            if (probe.EvaluateBlendShapeWeight(_vrmExpressionBindings[i].PresetLower).HasValue)
                return true;
        }

        for (var i = 0; i < _blendShapeBindings.Count; i++)
        {
            if (probe.EvaluateBlendShapeWeight(_blendShapeBindings[i].NameLower).HasValue)
                return true;
        }

        return false;
    }

    private void CacheVrmExpressionBindings(Node root, VrmDocumentMetadata? vrmMeta)
    {
        if (vrmMeta is null || vrmMeta.Expressions.Count == 0)
            return;

        var meshes = new List<MeshInstance3D>();
        CollectMeshInstancesRecursive(root, meshes);
        if (meshes.Count == 0)
            return;

        foreach (var expr in vrmMeta.Expressions)
        {
            var resolvedBinds = new List<(MeshInstance3D Mesh, int BlendIdx, float Weight)>();
            foreach (var bind in expr.MorphTargetBinds)
            {
                var targetMesh = ResolveVrmMeshForBind(meshes, bind);
                if (targetMesh is null || targetMesh.Mesh is not ArrayMesh arrayMesh)
                    continue;

                var blendIdx = ResolveMorphTargetIndex(targetMesh, arrayMesh, bind);
                if (blendIdx >= 0)
                    resolvedBinds.Add((targetMesh, blendIdx, bind.Weight));
            }

            if (resolvedBinds.Count > 0)
            {
                _vrmExpressionBindings.Add(new ResolvedVrmExpression(
                    expr.CanonicalPresetName.ToLowerInvariant(),
                    expr.IsBinary,
                    resolvedBinds.ToArray()));
            }
        }
    }

    private static MeshInstance3D? ResolveVrmMeshForBind(List<MeshInstance3D> meshes, VrmMorphTargetBind bind)
    {
        if (!string.IsNullOrWhiteSpace(bind.MeshName))
        {
            for (var i = 0; i < meshes.Count; i++)
            {
                if (string.Equals(meshes[i].Name.ToString(), bind.MeshName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(meshes[i].Mesh?.ResourceName, bind.MeshName, StringComparison.OrdinalIgnoreCase))
                {
                    return meshes[i];
                }
            }
        }

        if (bind.MeshIndex >= 0 && bind.MeshIndex < meshes.Count)
            return meshes[bind.MeshIndex];

        for (var i = 0; i < meshes.Count; i++)
        {
            if (meshes[i].GetBlendShapeCount() > bind.MorphTargetIndex && bind.MorphTargetIndex >= 0)
                return meshes[i];
        }

        return null;
    }

    private static int ResolveMorphTargetIndex(MeshInstance3D meshInst, ArrayMesh arrayMesh, VrmMorphTargetBind bind)
    {
        var count = Math.Min(meshInst.GetBlendShapeCount(), arrayMesh.GetBlendShapeCount());
        if (!string.IsNullOrWhiteSpace(bind.MorphTargetName))
        {
            for (var i = 0; i < count; i++)
            {
                if (string.Equals(arrayMesh.GetBlendShapeName(i).ToString(), bind.MorphTargetName, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
        }

        return bind.MorphTargetIndex >= 0 && bind.MorphTargetIndex < count ? bind.MorphTargetIndex : -1;
    }

    private static void ApplyResolvedVrmExpression(ResolvedVrmExpression expr, float strength)
    {
        var binds = expr.Binds;
        for (var i = 0; i < binds.Length; i++)
        {
            var (mesh, blendIdx, weight) = binds[i];
            var cur = mesh.GetBlendShapeValue(blendIdx);
            mesh.SetBlendShapeValue(blendIdx, MathF.Max(cur, strength * weight));
        }
    }

    private static void CollectMeshInstancesRecursive(Node node, List<MeshInstance3D> output)
    {
        if (node is MeshInstance3D mi)
            output.Add(mi);

        foreach (var child in node.GetChildren())
            CollectMeshInstancesRecursive(child, output);
    }

    private void CacheBlendShapeBindings(Node node)
    {
        if (node is MeshInstance3D meshInstance && meshInstance.Mesh is ArrayMesh arrayMesh)
        {
            var count = Math.Min(meshInstance.GetBlendShapeCount(), arrayMesh.GetBlendShapeCount());
            for (var i = 0; i < count; i++)
            {
                var bsName = arrayMesh.GetBlendShapeName(i).ToString().ToLowerInvariant();
                _blendShapeBindings.Add((meshInstance, i, bsName));
            }
        }

        foreach (var child in node.GetChildren())
            CacheBlendShapeBindings(child);
    }

    private static MultiPackAssetResolver CreateSinglePackResolver(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var resolver = new MultiPackAssetResolver();
        resolver.RegisterDirectoryPack("default", directory);
        return resolver;
    }

    private sealed record ResolvedVrmExpression(
        string PresetLower,
        bool IsBinary,
        (MeshInstance3D Mesh, int BlendIdx, float Weight)[] Binds);

    private readonly record struct BoundTrack(int TrackIndex, int BoneIndex, Animation.TrackType TrackType);

    private readonly record struct BoundBlendShapeTrack(int TrackIndex, int BindingIndex, int VrmExpressionIndex);

    private sealed record BoundClip(Animation Animation, BoundTrack[] Tracks, BoundBlendShapeTrack[] BlendShapeTracks);

    private struct BonePoseSample
    {
        public bool HasPosition;
        public Vector3 Position;
        public bool HasRotation;
        public Quaternion Rotation;
        public bool HasScale;
        public Vector3 Scale;
    }
}
