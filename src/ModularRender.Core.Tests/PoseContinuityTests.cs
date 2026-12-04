using System;
using System.Collections.Generic;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class PoseContinuityTests
{
    [Fact]
    public void IdenticalPoses_ScoreSmoothWithZeroError()
    {
        var pose = new BoundaryPoseSnapshot(
            new Dictionary<HumanoidBone, Quaternion>
            {
                [HumanoidBone.Hips] = Quaternion.Identity,
                [HumanoidBone.Spine] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.1f),
                [HumanoidBone.LeftUpperLeg] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.2f),
                [HumanoidBone.RightUpperLeg] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.2f)
            },
            NormalizedHipsHeight: 1.0f);

        var score = PoseContinuityEvaluator.Evaluate("a", "b", pose, pose);

        Assert.Equal(PoseContinuityRating.Smooth, score.Rating);
        Assert.InRange(score.WeightedMeanAngleDegrees, 0f, 0.01f);
        Assert.InRange(score.MaxBoneAngleDegrees, 0f, 0.01f);
        Assert.Equal(0f, score.HipsHeightDelta, 3);
    }

    [Fact]
    public void AntipodalQuaternions_TreatEquivalentOrientationsAsZeroDegrees()
    {
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.6f);
        var negQ = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);

        Assert.InRange(PoseContinuityEvaluator.AngleDegrees(q, negQ), 0f, 0.01f);
    }

    [Fact]
    public void ModerateLimbDeviation_ScoresMinorPop()
    {
        var exitPose = new BoundaryPoseSnapshot(
            new Dictionary<HumanoidBone, Quaternion>
            {
                [HumanoidBone.Hips] = Quaternion.Identity,
                [HumanoidBone.Spine] = Quaternion.Identity,
                [HumanoidBone.LeftUpperArm] = Quaternion.Identity,
                [HumanoidBone.RightUpperArm] = Quaternion.Identity
            },
            NormalizedHipsHeight: 1.0f);

        var entryPose = new BoundaryPoseSnapshot(
            new Dictionary<HumanoidBone, Quaternion>
            {
                [HumanoidBone.Hips] = Quaternion.Identity,
                [HumanoidBone.Spine] = Quaternion.Identity,
                [HumanoidBone.LeftUpperArm] = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 40f * MathF.PI / 180f),
                [HumanoidBone.RightUpperArm] = Quaternion.Identity
            },
            NormalizedHipsHeight: 1.0f);

        var score = PoseContinuityEvaluator.Evaluate("walk", "wave", exitPose, entryPose);

        Assert.Equal(PoseContinuityRating.MinorPop, score.Rating);
        Assert.Equal(HumanoidBone.LeftUpperArm, score.WorstBone);
        Assert.InRange(score.MaxBoneAngleDegrees, 39.5f, 40.5f);
    }

    [Fact]
    public void StandingToSittingHipsDrop_ScoresHardCut()
    {
        var standPose = new BoundaryPoseSnapshot(
            new Dictionary<HumanoidBone, Quaternion>
            {
                [HumanoidBone.Hips] = Quaternion.Identity,
                [HumanoidBone.LeftUpperLeg] = Quaternion.Identity,
                [HumanoidBone.RightUpperLeg] = Quaternion.Identity
            },
            NormalizedHipsHeight: 1.0f);

        var sitPose = new BoundaryPoseSnapshot(
            new Dictionary<HumanoidBone, Quaternion>
            {
                [HumanoidBone.Hips] = Quaternion.Identity,
                [HumanoidBone.LeftUpperLeg] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 85f * MathF.PI / 180f),
                [HumanoidBone.RightUpperLeg] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 85f * MathF.PI / 180f)
            },
            NormalizedHipsHeight: 0.58f);

        var score = PoseContinuityEvaluator.Evaluate("stand", "sit", standPose, sitPose);

        Assert.Equal(PoseContinuityRating.HardCut, score.Rating);
        Assert.True(score.MaxBoneAngleDegrees > 80f);
        Assert.True(score.HipsHeightDelta > 0.35f);
        Assert.Contains("Hard Cut", score.ShortBadge, StringComparison.Ordinal);
    }

    [Fact]
    public void DisjointBodyPartMasks_ScoreSmoothWithZeroConflict()
    {
        var lowerOnlyExit = new BoundaryPoseSnapshot(
            new Dictionary<HumanoidBone, Quaternion>
            {
                [HumanoidBone.LeftUpperLeg] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 75f * MathF.PI / 180f)
            },
            NormalizedHipsHeight: 0.6f);

        var upperOnlyEntry = new BoundaryPoseSnapshot(
            new Dictionary<HumanoidBone, Quaternion>
            {
                [HumanoidBone.RightUpperArm] = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 120f * MathF.PI / 180f)
            },
            NormalizedHipsHeight: 1.0f);

        var score = PoseContinuityEvaluator.Evaluate(
            "walk_legs",
            "wave_arm",
            lowerOnlyExit,
            upperOnlyEntry,
            sourceMask: BodyPartMask.LowerBody,
            targetMask: BodyPartMask.RightArm | BodyPartMask.RightHand | BodyPartMask.Head);

        Assert.Equal(PoseContinuityRating.Smooth, score.Rating);
        Assert.Equal(0f, score.MaxBoneAngleDegrees);
        Assert.Equal(0f, score.HipsHeightDelta);
    }
}
