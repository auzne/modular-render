using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ModularRender.Core.Compiler;

namespace ModularRender.App.Rigging;

/// <summary>
/// Deterministic pose evaluator applying a <see cref="CompiledTrack"/> directly to a
/// <see cref="LoadedCharacterRig"/>'s <see cref="Skeleton3D"/> at any explicit timestamp <c>t</c>.
/// Supports crossfade blending, reversed exits, speed scaling, and left/right mirroring identically
/// across live preview, timeline scrubbing, and frame-by-frame export.
/// </summary>
public sealed class CompiledTrackPlayer
{
    private readonly LoadedCharacterRig _rig;
    private readonly IGodotCharacterRigAdapter _adapter;
    private readonly Func<string, string> _resolveClipPath;
    private readonly Dictionary<(string File, string Clip, bool Mirror), Animation?> _clipCache = [];

    private CompiledTrack? _track;

    public CompiledTrackPlayer(
        LoadedCharacterRig rig,
        IGodotCharacterRigAdapter adapter,
        string packRootDirectory)
        : this(rig, adapter, relativePath => Path.Combine(packRootDirectory, relativePath))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packRootDirectory);
    }

    public CompiledTrackPlayer(
        LoadedCharacterRig rig,
        IGodotCharacterRigAdapter adapter,
        Func<string, string> resolveClipPath)
    {
        _rig = rig ?? throw new ArgumentNullException(nameof(rig));
        _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        _resolveClipPath = resolveClipPath ?? throw new ArgumentNullException(nameof(resolveClipPath));
    }

    public CompiledTrack? CurrentTrack => _track;
    public int LastAppliedBoneCount { get; private set; }

    public void SetTrack(CompiledTrack? track)
    {
        _track = track;
        LastAppliedBoneCount = 0;
        _rig.Skeleton.ResetBonePoses();
    }

    /// <summary>
    /// Deterministically poses the character skeleton at explicit time <paramref name="timeSeconds"/>.
    /// </summary>
    public TrackSample? ApplyTime(float timeSeconds)
    {
        if (_track is null || _track.Segments.Count == 0)
            return null;

        var sample = _track.Evaluate(timeSeconds);
        if (sample.Primary is null)
            return sample;

        _rig.Skeleton.ResetBonePoses();

        var primaryAnim = ResolveSegmentAnimation(sample.Primary.Segment);
        if (primaryAnim is null)
            return sample;

        var primaryPoses = SampleAnimationPoses(primaryAnim, sample.Primary.LocalClipTimeSeconds);

        if (sample.Secondary is not null && sample.BlendWeight > 0f)
        {
            var secondaryAnim = ResolveSegmentAnimation(sample.Secondary.Segment);
            if (secondaryAnim is not null)
            {
                var secondaryPoses = SampleAnimationPoses(secondaryAnim, sample.Secondary.LocalClipTimeSeconds);
                ApplyBlendedPoses(primaryPoses, secondaryPoses, sample.BlendWeight);
                return sample;
            }
        }

        ApplySinglePose(primaryPoses);
        return sample;
    }

    private Animation? ResolveSegmentAnimation(CompiledSegment segment)
    {
        var key = (segment.Clip.File, segment.Clip.Clip, segment.Mirror);
        if (_clipCache.TryGetValue(key, out var cached))
            return cached;

        var resolvedPath = _resolveClipPath(segment.Clip.File);
        var loaded = File.Exists(resolvedPath)
            ? _adapter.LoadAndRetargetClip(resolvedPath, segment.Clip.Clip, _rig, segment.Mirror)
            : null;

        _clipCache[key] = loaded;
        return loaded;
    }

    private Dictionary<int, BonePoseSample> SampleAnimationPoses(Animation anim, float clipTimeSeconds)
    {
        var poses = new Dictionary<int, BonePoseSample>();
        var trackCount = anim.GetTrackCount();
        var clampedTime = Mathf.Clamp(clipTimeSeconds, 0f, anim.Length);

        for (var t = 0; t < trackCount; t++)
        {
            var trackType = anim.TrackGetType(t);
            if (trackType is not (Animation.TrackType.Position3D or Animation.TrackType.Rotation3D or Animation.TrackType.Scale3D))
                continue;

            var boneName = anim.TrackGetPath(t).GetConcatenatedSubNames().ToString();
            var boneIdx = _rig.Skeleton.FindBone(boneName);
            if (boneIdx < 0)
                continue;

            poses.TryGetValue(boneIdx, out var entry);

            switch (trackType)
            {
                case Animation.TrackType.Position3D:
                    entry.Position = anim.PositionTrackInterpolate(t, clampedTime);
                    entry.HasPosition = true;
                    break;
                case Animation.TrackType.Rotation3D:
                    entry.Rotation = anim.RotationTrackInterpolate(t, clampedTime).Normalized();
                    entry.HasRotation = true;
                    break;
                case Animation.TrackType.Scale3D:
                    entry.Scale = anim.ScaleTrackInterpolate(t, clampedTime);
                    entry.HasScale = true;
                    break;
            }

            poses[boneIdx] = entry;
        }

        return poses;
    }

    private void ApplySinglePose(Dictionary<int, BonePoseSample> poses)
    {
        LastAppliedBoneCount = poses.Count;
        foreach (var (boneIdx, pose) in poses)
        {
            if (pose.HasPosition)
                _rig.Skeleton.SetBonePosePosition(boneIdx, pose.Position);
            if (pose.HasRotation)
                _rig.Skeleton.SetBonePoseRotation(boneIdx, pose.Rotation);
            if (pose.HasScale)
                _rig.Skeleton.SetBonePoseScale(boneIdx, pose.Scale);
        }
    }

    private void ApplyBlendedPoses(
        Dictionary<int, BonePoseSample> fromPoses,
        Dictionary<int, BonePoseSample> toPoses,
        float weight)
    {
        var alpha = Mathf.Clamp(weight, 0f, 1f);
        var affectedBones = new HashSet<int>(fromPoses.Keys);
        foreach (var boneIdx in toPoses.Keys)
            affectedBones.Add(boneIdx);

        LastAppliedBoneCount = affectedBones.Count;

        foreach (var boneIdx in affectedBones)
        {
            var hasFrom = fromPoses.TryGetValue(boneIdx, out var fromPose);
            var hasTo = toPoses.TryGetValue(boneIdx, out var toPose);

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
