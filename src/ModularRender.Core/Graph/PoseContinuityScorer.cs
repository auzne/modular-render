using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;

namespace ModularRender.Core.Graph;

/// <summary>
/// Qualitative pose continuity tier computed across boundary frames of two animations.
/// </summary>
public enum PoseContinuityRating
{
    Unknown = 0,
    Smooth = 1,
    MinorPop = 2,
    HardCut = 3
}

/// <summary>
/// Canonical rig-independent boundary pose snapshot sampled from an animation clip.
/// Rotations are expressed as canonical rest-pose deltas (identity = T/rest pose) so clips
/// authored on differing humanoid skeletons can be compared directly.
/// </summary>
public sealed record BoundaryPoseSnapshot(
    IReadOnlyDictionary<HumanoidBone, Quaternion> BoneRotations,
    float? NormalizedHipsHeight = null)
{
    public static BoundaryPoseSnapshot Empty { get; } =
        new(new Dictionary<HumanoidBone, Quaternion>(), null);
}

/// <summary>
/// Entry and exit boundary pose snapshots for a <see cref="ModularAnimation"/>.
/// </summary>
public sealed record AnimationBoundaryPoses(
    string AnimationId,
    BoundaryPoseSnapshot EntryPose,
    BoundaryPoseSnapshot ExitPose);

/// <summary>
/// Quantified pose continuity score between a source animation's exit boundary and a target
/// animation's entry boundary.
/// </summary>
public sealed record PoseContinuityScore(
    string SourceId,
    string TargetId,
    PoseContinuityRating Rating,
    float WeightedMeanAngleDegrees,
    float MaxBoneAngleDegrees,
    HumanoidBone? WorstBone,
    float HipsHeightDelta)
{
    public string ShortBadge => Rating switch
    {
        PoseContinuityRating.Smooth => string.Format(CultureInfo.InvariantCulture, "Smooth ({0:0}°)", WeightedMeanAngleDegrees),
        PoseContinuityRating.MinorPop => string.Format(CultureInfo.InvariantCulture, "Minor Pop ({0:0}°)", MaxBoneAngleDegrees),
        PoseContinuityRating.HardCut => HipsHeightDelta > PoseContinuityEvaluator.MinorPopMaxHipsDelta
            ? string.Format(CultureInfo.InvariantCulture, "Hard Cut ({0:0}°, hips Δ{1:0.00})", MaxBoneAngleDegrees, HipsHeightDelta)
            : string.Format(CultureInfo.InvariantCulture, "Hard Cut ({0:0}°)", MaxBoneAngleDegrees),
        _ => "Unscored"
    };

    public string Summary => Rating switch
    {
        PoseContinuityRating.Unknown => "Pose continuity unavailable (clip pose could not be sampled).",
        _ => WorstBone.HasValue
            ? string.Format(
                CultureInfo.InvariantCulture,
                "{0}: {1:0.0}° weighted avg, {2:0.0}° max ({3}), hips Δ{4:0.00}",
                Rating,
                WeightedMeanAngleDegrees,
                MaxBoneAngleDegrees,
                WorstBone.Value,
                HipsHeightDelta)
            : string.Format(
                CultureInfo.InvariantCulture,
                "{0}: {1:0.0}° weighted avg, hips Δ{2:0.00}",
                Rating,
                WeightedMeanAngleDegrees,
                HipsHeightDelta)
    };
}

/// <summary>
/// Provides pose continuity scores between modular animations for the Compatibility Map,
/// Diagnostics Dock, and in-app Pack Validator.
/// </summary>
public interface IPoseContinuityProvider
{
    PoseContinuityScore? ScoreTransition(ModularAnimation source, ModularAnimation target);
    PoseContinuityScore? ScoreTransitionById(string sourceId, string targetId);
    IReadOnlyList<PoseContinuityScore> ScoreAllDirectEdges(CompatibilityGraph graph);
    void Invalidate();
}

/// <summary>
/// Pure-C# deterministic pose continuity evaluator comparing canonical humanoid bone rotations
/// and normalized hip height across transition boundaries.
/// </summary>
public static class PoseContinuityEvaluator
{
    public const float SmoothMaxWeightedDegrees = 14f;
    public const float SmoothMaxBoneDegrees = 28f;
    public const float SmoothMaxHipsDelta = 0.12f;

    public const float MinorPopMaxWeightedDegrees = 30f;
    public const float MinorPopMaxBoneDegrees = 55f;
    public const float MinorPopMaxHipsDelta = 0.25f;

    private static readonly (HumanoidBone Bone, float Weight)[] WeightedCoreBones =
    [
        (HumanoidBone.Hips, 1.5f),
        (HumanoidBone.Spine, 1.2f),
        (HumanoidBone.Chest, 1.2f),
        (HumanoidBone.Neck, 0.5f),
        (HumanoidBone.Head, 0.7f),
        (HumanoidBone.LeftUpperLeg, 1.4f),
        (HumanoidBone.RightUpperLeg, 1.4f),
        (HumanoidBone.LeftLowerLeg, 1.0f),
        (HumanoidBone.RightLowerLeg, 1.0f),
        (HumanoidBone.LeftUpperArm, 1.0f),
        (HumanoidBone.RightUpperArm, 1.0f),
        (HumanoidBone.LeftLowerArm, 0.7f),
        (HumanoidBone.RightLowerArm, 0.7f)
    ];

    /// <summary>
    /// Computes the angular distance in degrees [0, 180] between two unit quaternions,
    /// invariant to antipodal sign flips (<c>q</c> vs <c>-q</c>).
    /// </summary>
    public static float AngleDegrees(Quaternion a, Quaternion b)
    {
        var qa = NormalizeOrIdentity(a);
        var qb = NormalizeOrIdentity(b);
        var dot = MathF.Abs(Quaternion.Dot(qa, qb));
        dot = Math.Clamp(dot, 0f, 1f);
        return 2f * MathF.Acos(dot) * (180f / MathF.PI);
    }

    /// <summary>
    /// Evaluates pose continuity between <paramref name="sourceExit"/> and <paramref name="targetEntry"/>,
    /// optionally scoped to bones affected by both <paramref name="sourceMask"/> and <paramref name="targetMask"/>.
    /// </summary>
    public static PoseContinuityScore Evaluate(
        string sourceId,
        string targetId,
        BoundaryPoseSnapshot sourceExit,
        BoundaryPoseSnapshot targetEntry,
        BodyPartMask sourceMask = BodyPartMask.FullBody,
        BodyPartMask targetMask = BodyPartMask.FullBody)
    {
        ArgumentNullException.ThrowIfNull(sourceExit);
        ArgumentNullException.ThrowIfNull(targetEntry);

        var sharedMask = sourceMask & targetMask;
        if (sharedMask == BodyPartMask.None)
        {
            return new PoseContinuityScore(
                sourceId,
                targetId,
                PoseContinuityRating.Smooth,
                WeightedMeanAngleDegrees: 0f,
                MaxBoneAngleDegrees: 0f,
                WorstBone: null,
                HipsHeightDelta: 0f);
        }

        var weightedSum = 0f;
        var totalWeight = 0f;
        var maxAngle = 0f;
        HumanoidBone? worstBone = null;

        foreach (var (bone, weight) in WeightedCoreBones)
        {
            if ((BodyPartMaskUtility.GetMaskForBone(bone) & sharedMask) == BodyPartMask.None)
                continue;

            var hasSrc = sourceExit.BoneRotations.TryGetValue(bone, out var srcRot);
            var hasDst = targetEntry.BoneRotations.TryGetValue(bone, out var dstRot);
            if (!hasSrc && !hasDst)
                continue;

            var angle = AngleDegrees(
                hasSrc ? srcRot : Quaternion.Identity,
                hasDst ? dstRot : Quaternion.Identity);

            weightedSum += angle * weight;
            totalWeight += weight;

            if (angle > maxAngle)
            {
                maxAngle = angle;
                worstBone = bone;
            }
        }

        var hipsDelta = 0f;
        var hasHipsComparison = (sharedMask & BodyPartMask.HipsRoot) != BodyPartMask.None &&
                                sourceExit.NormalizedHipsHeight.HasValue &&
                                targetEntry.NormalizedHipsHeight.HasValue;
        if (hasHipsComparison)
        {
            hipsDelta = MathF.Abs(sourceExit.NormalizedHipsHeight!.Value - targetEntry.NormalizedHipsHeight!.Value);
        }

        if (totalWeight <= 1e-5f && !hasHipsComparison)
        {
            return new PoseContinuityScore(
                sourceId,
                targetId,
                PoseContinuityRating.Unknown,
                WeightedMeanAngleDegrees: 0f,
                MaxBoneAngleDegrees: 0f,
                WorstBone: null,
                HipsHeightDelta: 0f);
        }

        var weightedMean = totalWeight > 1e-5f ? weightedSum / totalWeight : 0f;
        var rating = Classify(weightedMean, maxAngle, hipsDelta);

        return new PoseContinuityScore(
            sourceId,
            targetId,
            rating,
            weightedMean,
            maxAngle,
            worstBone,
            hipsDelta);
    }

    public static PoseContinuityRating Classify(float weightedMeanDegrees, float maxBoneDegrees, float hipsHeightDelta)
    {
        if (weightedMeanDegrees <= SmoothMaxWeightedDegrees &&
            maxBoneDegrees <= SmoothMaxBoneDegrees &&
            hipsHeightDelta <= SmoothMaxHipsDelta)
        {
            return PoseContinuityRating.Smooth;
        }

        if (weightedMeanDegrees <= MinorPopMaxWeightedDegrees &&
            maxBoneDegrees <= MinorPopMaxBoneDegrees &&
            hipsHeightDelta <= MinorPopMaxHipsDelta)
        {
            return PoseContinuityRating.MinorPop;
        }

        return PoseContinuityRating.HardCut;
    }

    private static Quaternion NormalizeOrIdentity(Quaternion q)
    {
        var lenSq = q.LengthSquared();
        return lenSq > 1e-8f ? Quaternion.Normalize(q) : Quaternion.Identity;
    }
}
