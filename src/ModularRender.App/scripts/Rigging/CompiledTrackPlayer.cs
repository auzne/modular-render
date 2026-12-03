using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Packs;

namespace ModularRender.App.Rigging;

/// <summary>
/// Deterministic, zero-per-frame-allocation pose evaluator applying a <see cref="CompiledTrack"/>
/// directly to a <see cref="LoadedCharacterRig"/>'s <see cref="Skeleton3D"/> at any explicit timestamp <c>t</c>.
/// Supports multi-pack asset resolution, crossfade blending, reversed exits, speed scaling, and left/right mirroring.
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
    private readonly bool[] _primaryTouched;
    private readonly bool[] _secondaryTouched;
    private readonly int _spineBoneIdx;
    private readonly int _chestBoneIdx;
    private readonly int _headBoneIdx;
    private readonly List<(MeshInstance3D Mesh, int BlendIdx, string NameLower)> _blendShapeBindings = [];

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
        _primaryTouched = new bool[_boneCount];
        _secondaryTouched = new bool[_boneCount];

        _spineBoneIdx = FindMappedBone(HumanoidBone.Spine);
        _chestBoneIdx = FindMappedBone(HumanoidBone.Chest);
        _headBoneIdx = FindMappedBone(HumanoidBone.Head);
        CacheBlendShapeBindings(_rig.RootNode);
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
    public bool EnableRootMotionPreview { get; set; } = true;
    public bool ManageRootTransformInternally { get; set; } = true;

    public void SetTrack(CompiledTrack? track)
    {
        if (ReferenceEquals(_track, track))
            return;

        _track = track;
        LastAppliedBoneCount = 0;
        _rig.Skeleton.ResetBonePoses();
        if (ManageRootTransformInternally)
            _rig.RootNode.Position = Vector3.Zero;
    }

    /// <summary>
    /// Deterministically poses the character skeleton at explicit time <paramref name="timeSeconds"/>.
    /// </summary>
    public TrackSample? ApplyTime(float timeSeconds)
    {
        if (_track is null || _track.Segments.Count == 0)
        {
            _rig.Skeleton.ResetBonePoses();
            return null;
        }

        var sample = _track.Evaluate(timeSeconds);
        if (sample.Primary is null)
            return sample;

        _rig.Skeleton.ResetBonePoses();
        if (ManageRootTransformInternally)
            UpdateDeterministicRootPosition(sample.TimeSeconds);

        var primaryClip = ResolveBoundClip(sample.Primary.Segment);
        if (primaryClip is null)
            return sample;

        SampleBoundClip(primaryClip, sample.Primary.LocalClipTimeSeconds, _primaryPoses, _primaryTouched);

        if (sample.Secondary is not null && sample.BlendWeight > 0f)
        {
            var secondaryClip = ResolveBoundClip(sample.Secondary.Segment);
            if (secondaryClip is not null)
            {
                SampleBoundClip(secondaryClip, sample.Secondary.LocalClipTimeSeconds, _secondaryPoses, _secondaryTouched);
                ApplyBlendedBuffers(sample.BlendWeight);
                ApplyCustomParametersFromTrackSample(sample);
                return sample;
            }
        }

        ApplySingleBuffer();
        ApplyCustomParametersFromTrackSample(sample);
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
        var bound = ResolveBoundClip(segment);
        if (bound is null)
            return false;

        SampleBoundClip(bound, localClipTimeSeconds, _primaryPoses, _primaryTouched);
        ApplySingleBuffer();

        var singleSample = new TrackSample(
            TimeSeconds: segment.StartTime,
            Primary: new SegmentSample(segment, localClipTimeSeconds, 0f, 1f),
            Secondary: null,
            BlendWeight: 0f);
        ApplyCustomParametersFromTrackSample(singleSample);
        return true;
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

        var forwardMeters = 0f;
        var segments = _track.Segments;
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (seg.StartTime >= clampedTime)
                break;

            if (seg.MotionMode != MotionMode.RootMotion)
                continue;

            var baseVelocity = seg.RootVelocityMetersPerSecond ?? 0f;
            if (baseVelocity <= 0f)
                continue;

            var overlapEnd = MathF.Min(clampedTime, seg.EndTime);
            var elapsed = MathF.Max(0f, overlapEnd - seg.StartTime);
            if (elapsed <= 0f)
                continue;

            var roleFactor = seg.Role == ClipRole.Main ? 1.0f : 0.5f;
            forwardMeters += baseVelocity * roleFactor * seg.Speed * elapsed;
        }

        var wrappedZ = ((forwardMeters + 3.0f) % 8.0f) - 3.0f;
        _rig.RootNode.Position = new Vector3(0f, 0f, forwardMeters > 0.001f ? wrappedZ : 0f);
    }

    private BoundClip? ResolveBoundClip(CompiledSegment segment)
    {
        var key = (segment.PackId, segment.Clip.File, segment.Clip.Clip, segment.Mirror);
        if (_boundClipCache.TryGetValue(key, out var cached))
            return cached;

        BoundClip? bound = null;
        if (_assetResolver.TryResolveFilePath(segment.PackId, segment.Clip.File, out var resolvedPath) &&
            File.Exists(resolvedPath))
        {
            var anim = _adapter.LoadAndRetargetClip(resolvedPath, segment.Clip.Clip, _rig, segment.Mirror);
            if (anim is not null)
                bound = BindClipToSkeleton(anim);
        }

        _boundClipCache[key] = bound;
        return bound;
    }

    private BoundClip BindClipToSkeleton(Animation anim)
    {
        var trackCount = anim.GetTrackCount();
        var boundTracks = new List<BoundTrack>(trackCount);

        for (var t = 0; t < trackCount; t++)
        {
            var trackType = anim.TrackGetType(t);
            if (trackType is not (Animation.TrackType.Position3D or Animation.TrackType.Rotation3D or Animation.TrackType.Scale3D))
                continue;

            var boneName = anim.TrackGetPath(t).GetConcatenatedSubNames().ToString();
            var boneIdx = _rig.Skeleton.FindBone(boneName);
            if (boneIdx < 0 || boneIdx >= _boneCount)
                continue;

            boundTracks.Add(new BoundTrack(t, boneIdx, trackType));
        }

        return new BoundClip(anim, boundTracks.ToArray());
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

    private void ApplySingleBuffer()
    {
        var applied = 0;
        for (var boneIdx = 0; boneIdx < _boneCount; boneIdx++)
        {
            if (!_primaryTouched[boneIdx])
                continue;

            applied++;
            ref readonly var pose = ref _primaryPoses[boneIdx];
            if (pose.HasPosition)
                _rig.Skeleton.SetBonePosePosition(boneIdx, pose.Position);
            if (pose.HasRotation)
                _rig.Skeleton.SetBonePoseRotation(boneIdx, pose.Rotation);
            if (pose.HasScale)
                _rig.Skeleton.SetBonePoseScale(boneIdx, pose.Scale);
        }

        LastAppliedBoneCount = applied;
    }

    private void ApplyBlendedBuffers(float weight)
    {
        var alpha = Mathf.Clamp(weight, 0f, 1f);
        var applied = 0;

        for (var boneIdx = 0; boneIdx < _boneCount; boneIdx++)
        {
            var hasFrom = _primaryTouched[boneIdx];
            var hasTo = _secondaryTouched[boneIdx];
            if (!hasFrom && !hasTo)
                continue;

            applied++;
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

        LastAppliedBoneCount = applied;
    }

    private void ApplyCustomParametersFromTrackSample(TrackSample sample)
    {
        if (sample.Primary is null)
            return;

        var primaryParams = sample.Primary.Segment.ResolvedParameters;
        var secondaryParams = sample.Secondary?.Segment.ResolvedParameters;
        if (primaryParams.Count == 0 && (secondaryParams is null || secondaryParams.Count == 0))
            return;

        // 1. Apply matching mesh blendshapes (e.g., VRM/glTF facial or body morph targets).
        for (var i = 0; i < _blendShapeBindings.Count; i++)
        {
            var (mesh, blendIdx, nameLower) = _blendShapeBindings[i];
            var weight = sample.EvaluateFloatParameter(nameLower, 0f);
            mesh.SetBlendShapeValue(blendIdx, weight);
        }

        // 2. Apply procedural humanoid modifiers for canonical custom parameters.
        var intensity = sample.EvaluateFloatParameter("pose_intensity", 1.0f);
        if (sample.EvaluateBoolParameter("enthusiastic", false))
            intensity *= 1.25f;

        if (MathF.Abs(intensity - 1.0f) > 0.001f)
            ScalePoseRotationsFromRest(intensity);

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
            AddLocalBonePitch(_spineBoneIdx, halfRad);
            AddLocalBonePitch(_chestBoneIdx, halfRad);
        }

        var headTurnDeg = sample.EvaluateFloatParameter("head_turn", 0.0f);
        if (MathF.Abs(headTurnDeg) > 0.01f)
            AddLocalBoneYaw(_headBoneIdx, Mathf.DegToRad(headTurnDeg));
    }

    private void ScalePoseRotationsFromRest(float factor)
    {
        var hipsIdx = FindMappedBone(HumanoidBone.Hips);
        for (var boneIdx = 0; boneIdx < _boneCount; boneIdx++)
        {
            if (boneIdx == hipsIdx)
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
                // Extrapolate delta angle smoothly up to 1.8x
                var delta = restRot.Inverse() * curRot;
                var angle = delta.GetAngle();
                if (angle > 1e-4f)
                {
                    var axis = delta.GetAxis();
                    scaled = (restRot * new Quaternion(axis, Mathf.Min(Mathf.Pi * 0.85f, angle * factor))).Normalized();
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

    private int FindMappedBone(HumanoidBone bone)
    {
        if (_rig.BoneMapping.TryGetBoneName(bone, out var name) && !string.IsNullOrWhiteSpace(name))
            return _rig.Skeleton.FindBone(name);
        return -1;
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

    private readonly record struct BoundTrack(int TrackIndex, int BoneIndex, Animation.TrackType TrackType);

    private sealed record BoundClip(Animation Animation, BoundTrack[] Tracks);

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
