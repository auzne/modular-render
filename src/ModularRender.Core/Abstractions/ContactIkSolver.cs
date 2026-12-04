using System;
using System.Numerics;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Abstractions;

/// <summary>
/// Limb or pelvis channel targeted by deterministic world-space Contact IK adjustments.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContactIkLimb
{
    [JsonStringEnumMemberName("hips_height")]
    HipsHeight,

    [JsonStringEnumMemberName("left_foot")]
    LeftFoot,

    [JsonStringEnumMemberName("right_foot")]
    RightFoot,

    [JsonStringEnumMemberName("left_hand")]
    LeftHand,

    [JsonStringEnumMemberName("right_hand")]
    RightHand
}

/// <summary>
/// Deterministic world-space Contact IK target evaluated for a character at timestamp <c>t</c>.
/// </summary>
public readonly record struct ContactIkTarget(
    ContactIkLimb Limb,
    Vector3 WorldTarget,
    Vector3 PoleDirectionWorld,
    float Weight = 1.0f);

/// <summary>
/// Result returned by <see cref="ContactIkSolver.SolveTwoBoneIk"/> containing exact world-space
/// delta rotations to apply to the upper (root->mid) and lower (mid->end) limb bones.
/// </summary>
public readonly record struct TwoBoneIkResult(
    Quaternion UpperDeltaWorld,
    Quaternion LowerDeltaWorld,
    Vector3 SolvedMidPosition,
    Vector3 SolvedEndPosition,
    bool IsValid);

/// <summary>
/// Pure-C#, zero-iteration, fully deterministic analytical 2-bone limb IK and pelvis/seat height solver.
/// Guaranteed frame-order independent for scrubbing, real-time preview, and offline export.
/// </summary>
public static class ContactIkSolver
{
    private const float MinSegmentLength = 1e-4f;
    private const float MaxExtensionRatio = 0.999f;

    /// <summary>
    /// Computes the deterministic vertical pelvis displacement (meters in world Y) needed so a
    /// character's hips rest cleanly at <paramref name="targetSeatHeightMeters"/> (accounting for
    /// a seated thigh/pelvis cushion clearance) blended by <paramref name="weight"/>.
    /// </summary>
    public static float ComputeSeatedHipsDeltaY(
        float currentHipsWorldY,
        float targetSeatHeightMeters,
        float characterScale = 1.0f,
        float weight = 1.0f)
    {
        var w = Math.Clamp(float.IsFinite(weight) ? weight : 0f, 0f, 1f);
        if (w <= 1e-5f || !float.IsFinite(currentHipsWorldY) || !float.IsFinite(targetSeatHeightMeters))
            return 0f;

        var safeScale = float.IsFinite(characterScale) && characterScale > 0.1f ? characterScale : 1.0f;
        // Anatomical pelvis joint center sits slightly above the physical seat surface (~0.08m * scale).
        var desiredHipsY = targetSeatHeightMeters + (0.08f * safeScale);
        var clampedDelta = Math.Clamp(desiredHipsY - currentHipsWorldY, -0.45f * safeScale, 0.45f * safeScale);
        return clampedDelta * w;
    }

    /// <summary>
    /// Analytical law-of-cosines 2-bone IK solver in world space.
    /// Given current joint positions (<paramref name="rootPos"/>, <paramref name="midPos"/>, <paramref name="endPos"/>),
    /// computes exact world-space delta rotations (<see cref="TwoBoneIkResult.UpperDeltaWorld"/> and
    /// <see cref="TwoBoneIkResult.LowerDeltaWorld"/>) moving <paramref name="endPos"/> toward
    /// <paramref name="targetPos"/> while aligning the bend plane with <paramref name="poleDirectionWorld"/>.
    /// </summary>
    public static TwoBoneIkResult SolveTwoBoneIk(
        Vector3 rootPos,
        Vector3 midPos,
        Vector3 endPos,
        Vector3 targetPos,
        Vector3 poleDirectionWorld,
        float weight = 1.0f)
    {
        var w = Math.Clamp(float.IsFinite(weight) ? weight : 0f, 0f, 1f);
        if (w <= 1e-5f)
        {
            return new TwoBoneIkResult(
                Quaternion.Identity,
                Quaternion.Identity,
                midPos,
                endPos,
                IsValid: true);
        }

        var vUpper = midPos - rootPos;
        var vLower = endPos - midPos;
        var lenA = vUpper.Length();
        var lenB = vLower.Length();

        if (lenA < MinSegmentLength || lenB < MinSegmentLength)
        {
            return new TwoBoneIkResult(
                Quaternion.Identity,
                Quaternion.Identity,
                midPos,
                endPos,
                IsValid: false);
        }

        var effectiveTarget = Vector3.Lerp(endPos, targetPos, w);
        var toTarget = effectiveTarget - rootPos;
        var rawDist = toTarget.Length();
        if (rawDist < MinSegmentLength)
        {
            return new TwoBoneIkResult(
                Quaternion.Identity,
                Quaternion.Identity,
                midPos,
                endPos,
                IsValid: false);
        }

        var minReach = MathF.Abs(lenA - lenB) + 0.002f;
        var maxReach = (lenA + lenB) * MaxExtensionRatio;
        var clampedDist = Math.Clamp(rawDist, minReach, maxReach);
        var targetDir = toTarget / rawDist;

        // Law of cosines: angle at root between targetDir and solved upper segment.
        var cosRoot = Math.Clamp(
            ((lenA * lenA) + (clampedDist * clampedDist) - (lenB * lenB)) / (2f * lenA * clampedDist),
            -1f,
            1f);
        var sinRoot = MathF.Sqrt(MathF.Max(0f, 1f - (cosRoot * cosRoot)));

        // Build bend-plane orthogonal basis using poleDirectionWorld (with robust fallback).
        var bendDir = ProjectOntoPlane(poleDirectionWorld, targetDir);
        if (bendDir.LengthSquared() < 1e-6f)
        {
            // Fallback to existing joint bend direction if pole hint is colinear with targetDir.
            bendDir = ProjectOntoPlane(midPos - rootPos, targetDir);
        }

        if (bendDir.LengthSquared() < 1e-6f)
        {
            var fallbackAxis = MathF.Abs(Vector3.Dot(targetDir, Vector3.UnitY)) < 0.9f
                ? Vector3.UnitY
                : Vector3.UnitX;
            bendDir = ProjectOntoPlane(fallbackAxis, targetDir);
        }

        bendDir = Vector3.Normalize(bendDir);

        var solvedUpperDir = Vector3.Normalize((targetDir * cosRoot) + (bendDir * sinRoot));
        var solvedMidPos = rootPos + (solvedUpperDir * lenA);
        var solvedEndPos = rootPos + (targetDir * clampedDist);
        var solvedLowerDir = Vector3.Normalize(solvedEndPos - solvedMidPos);

        // 1. Upper bone delta aligns current upper segment direction -> solvedUpperDir.
        var origUpperDir = vUpper / lenA;
        var upperDelta = FromToRotation(origUpperDir, solvedUpperDir);

        // 2. Lower bone already inherits upperDelta from parent transform; align rotated lower dir -> solvedLowerDir.
        var origLowerDir = vLower / lenB;
        var rotatedLowerDir = Vector3.Normalize(Vector3.Transform(origLowerDir, upperDelta));
        var lowerDelta = FromToRotation(rotatedLowerDir, solvedLowerDir);

        return new TwoBoneIkResult(
            UpperDeltaWorld: Quaternion.Normalize(upperDelta),
            LowerDeltaWorld: Quaternion.Normalize(lowerDelta),
            SolvedMidPosition: solvedMidPos,
            SolvedEndPosition: solvedEndPos,
            IsValid: true);
    }

    /// <summary>
    /// Computes the shortest-arc quaternion rotating unit vector <paramref name="from"/> onto unit vector <paramref name="to"/>.
    /// </summary>
    public static Quaternion FromToRotation(Vector3 from, Vector3 to)
    {
        var f = Vector3.Normalize(from);
        var t = Vector3.Normalize(to);
        var dot = Math.Clamp(Vector3.Dot(f, t), -1f, 1f);

        if (dot > 0.999999f)
            return Quaternion.Identity;

        if (dot < -0.999999f)
        {
            var ortho = Vector3.Cross(Vector3.UnitX, f);
            if (ortho.LengthSquared() < 1e-6f)
                ortho = Vector3.Cross(Vector3.UnitY, f);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(ortho), MathF.PI);
        }

        var cross = Vector3.Cross(f, t);
        var q = new Quaternion(cross.X, cross.Y, cross.Z, 1f + dot);
        return Quaternion.Normalize(q);
    }

    private static Vector3 ProjectOntoPlane(Vector3 v, Vector3 unitNormal)
    {
        return v - (unitNormal * Vector3.Dot(v, unitNormal));
    }
}
