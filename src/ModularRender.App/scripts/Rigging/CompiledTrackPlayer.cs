using System;
using System.Collections.Generic;
using System.IO;
using Godot;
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
                return sample;
            }
        }

        ApplySingleBuffer();
        return sample;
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
