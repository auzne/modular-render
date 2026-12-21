using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Graph;

namespace ModularRender.Core.Animations;

/// <summary>
/// A single canonical humanoid pose sampled from a raw animation clip at <see cref="TimeSeconds"/>.
/// </summary>
public sealed record ClipPoseFrame(
    float TimeSeconds,
    BoundaryPoseSnapshot Pose);

/// <summary>
/// Auto-detected neutral switch point inside a trimmed clip window.
/// </summary>
public sealed record NeutralPointCandidate(
    float NormalizedTime,
    float TimeSeconds,
    float AngularVelocityDegPerSec,
    float NeutralDistanceDeg,
    float Confidence,
    string Reason);

/// <summary>
/// Ranked seamless loop slice discovered inside a raw motion clip.
/// </summary>
public sealed record LoopSliceCandidate(
    float StartTimeSeconds,
    float EndTimeSeconds,
    float DurationSeconds,
    float SeamMeanAngleDegrees,
    float SeamMaxAngleDegrees,
    float VelocityMismatchDegPerSec,
    float HipsHeightDelta,
    PoseContinuityRating Rating,
    float CombinedScore);

/// <summary>
/// Active non-idle motion span detected by stripping frozen leading/trailing frames.
/// </summary>
public sealed record ActiveMotionRange(
    float StartTimeSeconds,
    float EndTimeSeconds,
    bool TrimmedLeadingIdle,
    bool TrimmedTrailingIdle);

/// <summary>
/// Pure-C# deterministic motion analyzer for Step 6.6 Clip Trimmer, Loop Slicer &amp; Neutral-Point Auto-Detection.
/// Computes weighted bone angular-velocity energy curves, detects active non-idle ranges, discovers
/// seamless loop slices, and auto-detects optimal modular neutral points in <c>[0.0, 1.0]</c>.
/// </summary>
public static class ClipAnalysisSolver
{
    private static readonly (HumanoidBone Bone, float Weight)[] EnergyBones =
    [
        (HumanoidBone.Hips, 1.4f),
        (HumanoidBone.Spine, 1.1f),
        (HumanoidBone.Chest, 1.1f),
        (HumanoidBone.Head, 0.7f),
        (HumanoidBone.LeftUpperLeg, 1.5f),
        (HumanoidBone.RightUpperLeg, 1.5f),
        (HumanoidBone.LeftLowerLeg, 1.1f),
        (HumanoidBone.RightLowerLeg, 1.1f),
        (HumanoidBone.LeftUpperArm, 1.0f),
        (HumanoidBone.RightUpperArm, 1.0f),
        (HumanoidBone.LeftLowerArm, 0.7f),
        (HumanoidBone.RightLowerArm, 0.7f)
    ];

    /// <summary>
    /// Computes per-frame weighted angular speed (degrees/second) across canonical humanoid bones.
    /// Useful for visualizing motion energy curves, trimming static dead air, and finding still/passing poses.
    /// </summary>
    public static float[] ComputeMotionEnergyCurve(IReadOnlyList<ClipPoseFrame> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        var n = frames.Count;
        if (n == 0)
            return [];
        if (n == 1)
            return [0f];

        var speeds = new float[n];
        for (var i = 0; i < n; i++)
        {
            var prevIdx = Math.Max(0, i - 1);
            var nextIdx = Math.Min(n - 1, i + 1);
            var dt = frames[nextIdx].TimeSeconds - frames[prevIdx].TimeSeconds;
            if (dt <= 1e-5f)
            {
                speeds[i] = 0f;
                continue;
            }

            var angleDeg = ComputeWeightedPoseDistance(frames[prevIdx].Pose, frames[nextIdx].Pose, out _, out _);
            speeds[i] = angleDeg / dt;
        }

        return speeds;
    }

    /// <summary>
    /// Detects the active motion range by trimming static/frozen leading and trailing frames
    /// (e.g., T-pose lead-ins or held final frames in FBX/glTF/VMD exports).
    /// </summary>
    public static ActiveMotionRange DetectActiveMotionRange(
        IReadOnlyList<ClipPoseFrame> frames,
        float idleVelocityThresholdDegPerSec = 4.0f,
        float paddingSeconds = 0.04f)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count == 0)
            return new ActiveMotionRange(0f, 0f, false, false);

        var fullStart = frames[0].TimeSeconds;
        var fullEnd = frames[^1].TimeSeconds;
        if (frames.Count < 3 || fullEnd - fullStart <= 0.1f)
            return new ActiveMotionRange(fullStart, fullEnd, false, false);

        var energy = ComputeMotionEnergyCurve(frames);
        var threshold = MathF.Max(0.5f, idleVelocityThresholdDegPerSec);

        var firstActive = -1;
        var lastActive = -1;
        for (var i = 0; i < energy.Length; i++)
        {
            if (energy[i] >= threshold)
            {
                if (firstActive < 0)
                    firstActive = i;
                lastActive = i;
            }
        }

        if (firstActive < 0 || lastActive <= firstActive)
            return new ActiveMotionRange(fullStart, fullEnd, false, false);

        var start = Math.Clamp(frames[firstActive].TimeSeconds - paddingSeconds, fullStart, fullEnd);
        var end = Math.Clamp(frames[lastActive].TimeSeconds + paddingSeconds, start + 0.05f, fullEnd);

        var trimmedStart = start > fullStart + 0.02f;
        var trimmedEnd = end < fullEnd - 0.02f;
        return new ActiveMotionRange(
            trimmedStart ? MathF.Round(start, 3) : fullStart,
            trimmedEnd ? MathF.Round(end, 3) : fullEnd,
            trimmedStart,
            trimmedEnd);
    }

    /// <summary>
    /// Searches <paramref name="frames"/> for the cleanest seamless loop slices <c>[StartTime, EndTime]</c>
    /// minimizing pose seam angle, max bone pop, hip-height delta, and boundary angular velocity mismatch.
    /// </summary>
    public static IReadOnlyList<LoopSliceCandidate> FindBestLoopSlices(
        IReadOnlyList<ClipPoseFrame> frames,
        float minLoopDurationSeconds = 0.4f,
        float? maxLoopDurationSeconds = null,
        int maxCandidates = 5)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count < 4 || maxCandidates <= 0)
            return [];

        var totalSpan = frames[^1].TimeSeconds - frames[0].TimeSeconds;
        if (totalSpan <= 0.1f)
            return [];

        var effectiveMinDur = Math.Clamp(minLoopDurationSeconds, 0.15f, MathF.Max(0.15f, totalSpan * 0.9f));
        var effectiveMaxDur = maxLoopDurationSeconds.HasValue
            ? Math.Clamp(maxLoopDurationSeconds.Value, effectiveMinDur, totalSpan)
            : totalSpan;

        // Downsample candidate grid if frame count is very high to keep search instantaneous (<10ms).
        var stride = Math.Max(1, frames.Count / 140);
        var energy = ComputeMotionEnergyCurve(frames);
        var rawCandidates = new List<LoopSliceCandidate>();

        for (var i = 0; i < frames.Count - 2; i += stride)
        {
            var startT = frames[i].TimeSeconds;
            for (var j = i + stride; j < frames.Count; j += stride)
            {
                var endT = frames[j].TimeSeconds;
                var dur = endT - startT;
                if (dur < effectiveMinDur - 1e-4f)
                    continue;
                if (dur > effectiveMaxDur + 1e-4f)
                    break;

                // Evaluate pose continuity between end frame (exiting) and start frame (re-entering).
                var continuity = PoseContinuityEvaluator.Evaluate(
                    "loop_end",
                    "loop_start",
                    frames[j].Pose,
                    frames[i].Pose);

                if (continuity.Rating == PoseContinuityRating.Unknown)
                    continue;

                // Velocity continuity: compare tangent direction by comparing delta(i -> i+1) vs delta(j-1 -> j)
                // as well as scalar speed magnitude mismatch.
                var speedDiff = MathF.Abs(energy[i] - energy[j]);
                var tangentPenalty = 0f;
                if (i + 1 < frames.Count && j - 1 >= 0)
                {
                    var dStart = ComputeWeightedPoseDistance(frames[i].Pose, frames[i + 1].Pose, out _, out _);
                    var dEnd = ComputeWeightedPoseDistance(frames[j - 1].Pose, frames[j].Pose, out _, out _);
                    var dtStart = MathF.Max(1e-4f, frames[i + 1].TimeSeconds - frames[i].TimeSeconds);
                    var dtEnd = MathF.Max(1e-4f, frames[j].TimeSeconds - frames[j - 1].TimeSeconds);
                    tangentPenalty = MathF.Abs((dStart / dtStart) - (dEnd / dtEnd)) * 0.08f;

                    // Also compare next-step alignment: frames[j] -> frames[i+1] should feel continuous.
                    var crossStep = ComputeWeightedPoseDistance(frames[j].Pose, frames[i + 1].Pose, out _, out _);
                    var forwardStep = ComputeWeightedPoseDistance(frames[i].Pose, frames[i + 1].Pose, out _, out _);
                    tangentPenalty += MathF.Max(0f, crossStep - (forwardStep * 1.35f)) * 0.45f;
                }

                // Prefer non-trivial motion over completely static slices when a clip actually moves.
                var sliceEnergySum = 0f;
                var sliceEnergyCount = 0;
                for (var k = i; k <= j; k += stride)
                {
                    sliceEnergySum += energy[k];
                    sliceEnergyCount++;
                }

                var meanSliceSpeed = sliceEnergyCount > 0 ? sliceEnergySum / sliceEnergyCount : 0f;
                var staticPenalty = meanSliceSpeed < 1.5f ? 12f : 0f;

                var combinedScore =
                    continuity.WeightedMeanAngleDegrees +
                    (continuity.MaxBoneAngleDegrees * 0.35f) +
                    (continuity.HipsHeightDelta * 45f) +
                    (speedDiff * 0.06f) +
                    tangentPenalty +
                    staticPenalty;

                rawCandidates.Add(new LoopSliceCandidate(
                    StartTimeSeconds: MathF.Round(startT, 3),
                    EndTimeSeconds: MathF.Round(endT, 3),
                    DurationSeconds: MathF.Round(dur, 3),
                    SeamMeanAngleDegrees: continuity.WeightedMeanAngleDegrees,
                    SeamMaxAngleDegrees: continuity.MaxBoneAngleDegrees,
                    VelocityMismatchDegPerSec: speedDiff,
                    HipsHeightDelta: continuity.HipsHeightDelta,
                    Rating: continuity.Rating,
                    CombinedScore: combinedScore));
            }
        }

        if (rawCandidates.Count == 0)
            return [];

        // Non-maximum suppression so returned candidates represent distinct loop windows.
        var sorted = rawCandidates.OrderBy(c => c.CombinedScore).ToArray();
        var selected = new List<LoopSliceCandidate>(maxCandidates);
        var minWindowSep = MathF.Max(0.15f, totalSpan * 0.08f);

        foreach (var cand in sorted)
        {
            var tooClose = selected.Any(existing =>
                MathF.Abs(existing.StartTimeSeconds - cand.StartTimeSeconds) < minWindowSep &&
                MathF.Abs(existing.EndTimeSeconds - cand.EndTimeSeconds) < minWindowSep);
            if (tooClose)
                continue;

            selected.Add(cand);
            if (selected.Count >= maxCandidates)
                break;
        }

        return selected;
    }

    /// <summary>
    /// Auto-detects optimal normalized modular neutral points in <c>[0.0, 1.0]</c> within
    /// <c>[trimStartSeconds, trimEndSeconds]</c> by combining local minima of angular velocity,
    /// proximity to neutral/rest stance, and locomotion leg-passing symmetry.
    /// </summary>
    public static IReadOnlyList<NeutralPointCandidate> DetectNeutralPoints(
        IReadOnlyList<ClipPoseFrame> frames,
        float trimStartSeconds,
        float trimEndSeconds,
        bool isLoop = true,
        int maxNeutralPoints = 4,
        float minSeparationNormalized = 0.16f)
    {
        ArgumentNullException.ThrowIfNull(frames);
        var span = trimEndSeconds - trimStartSeconds;
        if (frames.Count == 0 || span <= 1e-4f || maxNeutralPoints <= 0)
            return [new NeutralPointCandidate(0f, MathF.Max(0f, trimStartSeconds), 0f, 0f, 1f, "clip start")];

        var windowed = frames
            .Where(f => f.TimeSeconds >= trimStartSeconds - 1e-4f && f.TimeSeconds <= trimEndSeconds + 1e-4f)
            .OrderBy(f => f.TimeSeconds)
            .ToArray();

        if (windowed.Length < 3)
            return [new NeutralPointCandidate(0f, trimStartSeconds, 0f, 0f, 1f, "clip start")];

        var n = windowed.Length;
        var speeds = ComputeMotionEnergyCurve(windowed);
        var maxSpeed = MathF.Max(1f, speeds.Max());

        // Compute per-frame cost combining:
        // 1) normalized angular speed (low velocity = calm/inflection/pause)
        // 2) normalized distance from neutral rest pose (upright, symmetric stance)
        // 3) leg-passing symmetry (left & right upper-leg divergence from each other; passing poses minimize swing separation)
        var costs = new float[n];
        var neutralDists = new float[n];
        var legSymmetryDiffs = new float[n];

        var speedWeight = isLoop ? 0.18f : 0.45f;
        var restWeight = isLoop ? 0.52f : 0.40f;
        var legWeight = isLoop ? 0.30f : 0.15f;

        for (var i = 0; i < n; i++)
        {
            var pose = windowed[i].Pose;
            neutralDists[i] = ComputeDistanceFromRestPose(pose);
            legSymmetryDiffs[i] = ComputeLegCrossingAsymmetry(pose);

            var normSpeed = speeds[i] / maxSpeed;
            var normRest = Math.Clamp(neutralDists[i] / 45f, 0f, 1.8f);
            var normLeg = Math.Clamp(legSymmetryDiffs[i] / 40f, 0f, 1.8f);

            costs[i] = (normSpeed * speedWeight) + (normRest * restWeight) + (normLeg * legWeight);
        }

        // Smooth cost lightly with a 3-point kernel to suppress single-frame jitter.
        var smoothed = new float[n];
        for (var i = 0; i < n; i++)
        {
            var prev = i > 0 ? costs[i - 1] : (isLoop ? costs[n - 1] : costs[0]);
            var next = i + 1 < n ? costs[i + 1] : (isLoop ? costs[0] : costs[n - 1]);
            smoothed[i] = (prev * 0.25f) + (costs[i] * 0.5f) + (next * 0.25f);
        }

        var rawCandidates = new List<NeutralPointCandidate>();
        for (var i = 0; i < n; i++)
        {
            var prev = i > 0 ? smoothed[i - 1] : (isLoop ? smoothed[n - 1] : float.MaxValue);
            var next = i + 1 < n ? smoothed[i + 1] : (isLoop ? smoothed[0] : float.MaxValue);
            var isLocalMin = smoothed[i] <= prev + 1e-4f && smoothed[i] <= next + 1e-4f;
            if (!isLocalMin && i != 0)
                continue;

            var normTime = Math.Clamp((windowed[i].TimeSeconds - trimStartSeconds) / span, 0f, 1f);
            // For loops, phase 1.0 is equivalent to 0.0; collapse near-1.0 into 0.0.
            if (isLoop && normTime >= 0.96f)
                continue;

            var confidence = Math.Clamp(1f - (smoothed[i] * 0.72f), 0.1f, 1f);
            var reason = speeds[i] / maxSpeed < 0.22f
                ? "low-velocity settle"
                : legSymmetryDiffs[i] < 14f
                    ? "passing stance"
                    : "neutral posture";

            if (i == 0 && !isLocalMin)
                confidence *= 0.75f;

            rawCandidates.Add(new NeutralPointCandidate(
                NormalizedTime: MathF.Round(normTime, 3),
                TimeSeconds: MathF.Round(windowed[i].TimeSeconds, 3),
                AngularVelocityDegPerSec: speeds[i],
                NeutralDistanceDeg: neutralDists[i],
                Confidence: confidence,
                Reason: reason));
        }

        if (rawCandidates.Count == 0)
            return [new NeutralPointCandidate(0f, trimStartSeconds, speeds[0], neutralDists[0], 0.8f, "clip start")];

        var minSep = Math.Clamp(minSeparationNormalized, 0.05f, 0.45f);
        var picked = new List<NeutralPointCandidate>(maxNeutralPoints);

        // Always keep 0.0 as an anchor if it's reasonably strong or when no other point exists near 0.
        foreach (var cand in rawCandidates.OrderByDescending(c => c.Confidence))
        {
            var tooClose = picked.Any(p => PhaseDistance(p.NormalizedTime, cand.NormalizedTime, isLoop) < minSep);
            if (tooClose)
                continue;

            picked.Add(cand);
            if (picked.Count >= maxNeutralPoints)
                break;
        }

        if (!picked.Any(p => p.NormalizedTime <= 0.02f))
        {
            var startCand = rawCandidates.FirstOrDefault(c => c.NormalizedTime <= 0.02f)
                ?? new NeutralPointCandidate(0f, trimStartSeconds, speeds[0], neutralDists[0], 0.75f, "clip start");
            if (picked.Count >= maxNeutralPoints)
                picked[^1] = startCand;
            else
                picked.Add(startCand);
        }

        return picked
            .OrderBy(p => p.NormalizedTime)
            .ToArray();
    }

    private static float PhaseDistance(float a, float b, bool circular)
    {
        var diff = MathF.Abs(a - b);
        return circular ? MathF.Min(diff, 1f - diff) : diff;
    }

    private static float ComputeWeightedPoseDistance(
        BoundaryPoseSnapshot a,
        BoundaryPoseSnapshot b,
        out float maxAngle,
        out float hipsDelta)
    {
        var sum = 0f;
        var totalWeight = 0f;
        maxAngle = 0f;

        foreach (var (bone, weight) in EnergyBones)
        {
            var hasA = a.BoneRotations.TryGetValue(bone, out var rotA);
            var hasB = b.BoneRotations.TryGetValue(bone, out var rotB);
            if (!hasA && !hasB)
                continue;

            var angle = PoseContinuityEvaluator.AngleDegrees(
                hasA ? rotA : Quaternion.Identity,
                hasB ? rotB : Quaternion.Identity);

            sum += angle * weight;
            totalWeight += weight;
            if (angle > maxAngle)
                maxAngle = angle;
        }

        hipsDelta = a.NormalizedHipsHeight.HasValue && b.NormalizedHipsHeight.HasValue
            ? MathF.Abs(a.NormalizedHipsHeight.Value - b.NormalizedHipsHeight.Value)
            : 0f;

        return totalWeight > 1e-5f ? sum / totalWeight : 0f;
    }

    private static float ComputeDistanceFromRestPose(BoundaryPoseSnapshot pose)
    {
        var sum = 0f;
        var totalWeight = 0f;

        foreach (var (bone, weight) in EnergyBones)
        {
            if (!pose.BoneRotations.TryGetValue(bone, out var rot))
                continue;

            sum += PoseContinuityEvaluator.AngleDegrees(rot, Quaternion.Identity) * weight;
            totalWeight += weight;
        }

        return totalWeight > 1e-5f ? sum / totalWeight : 0f;
    }

    private static float ComputeLegCrossingAsymmetry(BoundaryPoseSnapshot pose)
    {
        var hasL = pose.BoneRotations.TryGetValue(HumanoidBone.LeftUpperLeg, out var leftLeg);
        var hasR = pose.BoneRotations.TryGetValue(HumanoidBone.RightUpperLeg, out var rightLeg);
        if (!hasL || !hasR)
            return 0f;

        return PoseContinuityEvaluator.AngleDegrees(leftLeg, rightLeg);
    }
}
