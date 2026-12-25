using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using ModularRender.Core.Abstractions;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Configuration parameters for deterministic foot-locking and floor-contact post-processing.
/// </summary>
public sealed record FootLockingSettings
{
    public bool Enabled { get; init; } = true;
    public float GroundHeight { get; init; } = 0.0f;
    public float FootSoleOffset { get; init; } = 0.0f;
    public float LiftHeightThreshold { get; init; } = 0.08f;
    public float LockSpeedThreshold { get; init; } = 0.25f;
    public float BlendSeconds { get; init; } = 0.08f;
    public bool ClampFloorPenetration { get; init; } = true;

    /// <summary>
    /// Computes a deterministic cache key fragment representing all foot-locking parameters.
    /// </summary>
    public string ComputeFingerprint()
    {
        if (!Enabled)
            return "off";

        return string.Create(
            CultureInfo.InvariantCulture,
            $"on:{GroundHeight:F4}:{FootSoleOffset:F4}:{LiftHeightThreshold:F4}:{LockSpeedThreshold:F4}:{BlendSeconds:F4}:{(ClampFloorPenetration ? 1 : 0)}");
    }
}

/// <summary>
/// Input sampled foot world positions at an explicit timestamp.
/// </summary>
public readonly record struct FootFramePose(
    float TimeSeconds,
    Vector3 LeftFootWorldPos,
    Vector3 RightFootWorldPos);

/// <summary>
/// Evaluated deterministic foot-lock target and blend weights for one frame or explicit time.
/// </summary>
public readonly record struct EvaluatedFootLock(
    Vector3 LeftFootTargetPos,
    float LeftLockWeight,
    Vector3 RightFootTargetPos,
    float RightLockWeight);

/// <summary>
/// Precomputed deterministic foot-locking track supporting arbitrary forward/backward explicit-time queries.
/// </summary>
public sealed class BakedFootLockTrack
{
    private readonly float[] _times;
    private readonly EvaluatedFootLock[] _samples;

    internal BakedFootLockTrack(float[] times, EvaluatedFootLock[] samples)
    {
        _times = times;
        _samples = samples;
    }

    public int SampleCount => _samples.Length;

    public EvaluatedFootLock SampleAtTime(float timeSeconds)
    {
        if (_samples.Length == 0)
            return default;
        if (_samples.Length == 1 || !float.IsFinite(timeSeconds) || timeSeconds <= _times[0])
            return _samples[0];
        if (timeSeconds >= _times[^1])
            return _samples[^1];

        var lo = 0;
        var hi = _times.Length - 1;
        while (lo + 1 < hi)
        {
            var mid = (lo + hi) >> 1;
            if (_times[mid] <= timeSeconds)
                lo = mid;
            else
                hi = mid;
        }

        var dt = _times[hi] - _times[lo];
        var alpha = dt > 1e-6f ? Math.Clamp((timeSeconds - _times[lo]) / dt, 0f, 1f) : 0f;
        var a = _samples[lo];
        var b = _samples[hi];

        return new EvaluatedFootLock(
            Vector3.Lerp(a.LeftFootTargetPos, b.LeftFootTargetPos, alpha),
            a.LeftLockWeight + ((b.LeftLockWeight - a.LeftLockWeight) * alpha),
            Vector3.Lerp(a.RightFootTargetPos, b.RightFootTargetPos, alpha),
            a.RightLockWeight + ((b.RightLockWeight - a.RightLockWeight) * alpha));
    }
}

/// <summary>
/// Deterministic pure-C# foot-locking and ground-contact solver eliminating foot sliding and
/// floor penetration on retargeted BVH/VMD/Mixamo animations and modular clip transitions.
/// </summary>
public static class FootLockingSolver
{
    public static BakedFootLockTrack Bake(
        IReadOnlyList<FootFramePose> frames,
        FootLockingSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(frames);
        settings ??= new FootLockingSettings();

        if (frames.Count == 0)
            return new BakedFootLockTrack([], []);

        var n = frames.Count;
        var times = new float[n];
        var leftRaw = new Vector3[n];
        var rightRaw = new Vector3[n];
        for (var i = 0; i < n; i++)
        {
            times[i] = frames[i].TimeSeconds;
            leftRaw[i] = frames[i].LeftFootWorldPos;
            rightRaw[i] = frames[i].RightFootWorldPos;
        }

        if (!settings.Enabled)
        {
            var passthrough = new EvaluatedFootLock[n];
            for (var i = 0; i < n; i++)
                passthrough[i] = new EvaluatedFootLock(leftRaw[i], 0f, rightRaw[i], 0f);
            return new BakedFootLockTrack(times, passthrough);
        }

        var (leftPos, leftWeight) = SolveSingleFoot(times, leftRaw, settings);
        var (rightPos, rightWeight) = SolveSingleFoot(times, rightRaw, settings);

        var result = new EvaluatedFootLock[n];
        for (var i = 0; i < n; i++)
            result[i] = new EvaluatedFootLock(leftPos[i], leftWeight[i], rightPos[i], rightWeight[i]);

        return new BakedFootLockTrack(times, result);
    }

    private static (Vector3[] Targets, float[] Weights) SolveSingleFoot(
        float[] times,
        Vector3[] rawPositions,
        FootLockingSettings settings)
    {
        var n = rawPositions.Length;
        var floorY = settings.GroundHeight + settings.FootSoleOffset;
        var maxLockY = floorY + MathF.Max(0.005f, settings.LiftHeightThreshold);
        var maxSpeed = MathF.Max(0.01f, settings.LockSpeedThreshold);
        var blendSec = MathF.Max(0.001f, settings.BlendSeconds);

        var isStance = new bool[n];
        for (var i = 0; i < n; i++)
        {
            var p = rawPositions[i];
            if (p.Y > maxLockY)
                continue;

            var speed = EstimateHorizontalSpeed(times, rawPositions, i);
            if (speed <= maxSpeed)
                isStance[i] = true;
        }

        // Compute locked anchor per contiguous stance run (entry horizontal XZ, clamped floor Y).
        var lockedAnchor = new Vector3[n];
        var hasAnchor = new bool[n];
        var idx = 0;
        while (idx < n)
        {
            if (!isStance[idx])
            {
                idx++;
                continue;
            }

            var runStart = idx;
            while (idx < n && isStance[idx])
                idx++;
            var runEnd = idx - 1;

            var anchor = new Vector3(
                rawPositions[runStart].X,
                MathF.Max(floorY, rawPositions[runStart].Y),
                rawPositions[runStart].Z);

            for (var k = runStart; k <= runEnd; k++)
            {
                lockedAnchor[k] = anchor;
                hasAnchor[k] = true;
            }
        }

        // Build smoothstep lock weights across stance entry/exit edges so IK release never pops.
        var weights = new float[n];
        var targets = new Vector3[n];
        for (var i = 0; i < n; i++)
        {
            var raw = rawPositions[i];
            if (settings.ClampFloorPenetration && raw.Y < floorY)
                raw = new Vector3(raw.X, floorY, raw.Z);

            if (hasAnchor[i])
            {
                weights[i] = 1f;
                targets[i] = lockedAnchor[i];
                continue;
            }

            // Smooth release from nearest preceding stance anchor within blendSec.
            var releaseWeight = 0f;
            var releaseAnchor = raw;
            for (var prev = i - 1; prev >= 0; prev--)
            {
                var dt = times[i] - times[prev];
                if (dt > blendSec)
                    break;
                if (hasAnchor[prev])
                {
                    var u = 1f - Math.Clamp(dt / blendSec, 0f, 1f);
                    releaseWeight = u * u * (3f - (2f * u));
                    releaseAnchor = lockedAnchor[prev];
                    break;
                }
            }

            weights[i] = releaseWeight;
            var blended = Vector3.Lerp(raw, releaseAnchor, releaseWeight);
            if (settings.ClampFloorPenetration && blended.Y < floorY)
                blended = new Vector3(blended.X, floorY, blended.Z);
            targets[i] = blended;
        }

        return (targets, weights);
    }

    private static float EstimateHorizontalSpeed(float[] times, Vector3[] pos, int index)
    {
        if (pos.Length <= 1)
            return 0f;

        var i0 = Math.Max(0, index - 1);
        var i1 = Math.Min(pos.Length - 1, index + 1);
        var dt = times[i1] - times[i0];
        if (dt <= 1e-6f)
            return 0f;

        var dx = pos[i1].X - pos[i0].X;
        var dz = pos[i1].Z - pos[i0].Z;
        return MathF.Sqrt((dx * dx) + (dz * dz)) / dt;
    }

    /// <summary>
    /// Computes an anatomically safe world-space knee pole direction combining the character's forward
    /// facing direction with the current posed knee bend hint (if naturally forward-facing).
    /// </summary>
    public static Vector3 ComputeKneePoleDirection(
        Vector3 characterForwardWorld,
        Vector3? currentLegBendWorld = null)
    {
        var fwd = new Vector3(characterForwardWorld.X, 0f, characterForwardWorld.Z);
        fwd = fwd.LengthSquared() > 1e-6f ? Vector3.Normalize(fwd) : Vector3.UnitZ;

        if (currentLegBendWorld is Vector3 rawBend && rawBend.LengthSquared() > 1e-4f)
        {
            var bend = Vector3.Normalize(rawBend);
            if (Vector3.Dot(bend, fwd) > 0.1f)
            {
                var combined = (fwd * 0.65f) + (bend * 0.35f);
                if (combined.LengthSquared() > 1e-6f)
                    return Vector3.Normalize(combined);
            }
        }

        return fwd;
    }

    /// <summary>
    /// Builds deterministic world-space <see cref="ContactIkTarget"/> entries for left and right feet from
    /// an evaluated <see cref="BakedFootLockTrack"/> sample, including floor-penetration clamping during swing.
    /// </summary>
    public static int BuildIkTargets(
        EvaluatedFootLock evaluated,
        Vector3 currentLeftFootWorld,
        Vector3 currentRightFootWorld,
        Vector3 characterForwardWorld,
        FootLockingSettings settings,
        List<ContactIkTarget> outputTargets,
        Vector3? leftKneeBendHintWorld = null,
        Vector3? rightKneeBendHintWorld = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(outputTargets);

        outputTargets.Clear();
        if (!settings.Enabled)
            return 0;

        var floorY = settings.GroundHeight + settings.FootSoleOffset;

        TryAppendFootTarget(
            ContactIkLimb.LeftFoot,
            evaluated.LeftFootTargetPos,
            evaluated.LeftLockWeight,
            currentLeftFootWorld,
            ComputeKneePoleDirection(characterForwardWorld, leftKneeBendHintWorld),
            floorY,
            settings.ClampFloorPenetration,
            outputTargets);

        TryAppendFootTarget(
            ContactIkLimb.RightFoot,
            evaluated.RightFootTargetPos,
            evaluated.RightLockWeight,
            currentRightFootWorld,
            ComputeKneePoleDirection(characterForwardWorld, rightKneeBendHintWorld),
            floorY,
            settings.ClampFloorPenetration,
            outputTargets);

        return outputTargets.Count;
    }

    private static void TryAppendFootTarget(
        ContactIkLimb limb,
        Vector3 evaluatedTarget,
        float lockWeight,
        Vector3 currentFootWorld,
        Vector3 poleWorld,
        float floorY,
        bool clampFloorPenetration,
        List<ContactIkTarget> outputTargets)
    {
        var w = Math.Clamp(float.IsFinite(lockWeight) ? lockWeight : 0f, 0f, 1f);
        if (w > 1e-4f)
        {
            var target = clampFloorPenetration && evaluatedTarget.Y < floorY
                ? new Vector3(evaluatedTarget.X, floorY, evaluatedTarget.Z)
                : evaluatedTarget;
            outputTargets.Add(new ContactIkTarget(limb, target, poleWorld, w));
            return;
        }

        if (clampFloorPenetration &&
            float.IsFinite(currentFootWorld.Y) &&
            currentFootWorld.Y < floorY - 1e-4f)
        {
            var clamped = new Vector3(currentFootWorld.X, floorY, currentFootWorld.Z);
            outputTargets.Add(new ContactIkTarget(limb, clamped, poleWorld, Weight: 1.0f));
        }
    }
}
