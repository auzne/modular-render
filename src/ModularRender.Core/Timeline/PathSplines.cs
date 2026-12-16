using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Identifies which scene object family owns a <see cref="MotionPathSpline"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PathSplineOwnerKind
{
    Character,
    Prop,
    CameraShot
}

/// <summary>
/// Mathematical curve formulation used to interpolate between <see cref="PathSplineWaypoint"/>s.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PathSplineCurveKind
{
    [JsonStringEnumMemberName("catmull_rom")]
    CatmullRom,

    [JsonStringEnumMemberName("cubic_bezier")]
    CubicBezier,

    [JsonStringEnumMemberName("linear")]
    Linear
}

/// <summary>
/// Normalized time-to-distance easing curve applied along the arc-length of a <see cref="MotionPathSpline"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PathEasingKind
{
    [JsonStringEnumMemberName("ease_in_out")]
    EaseInOut,

    [JsonStringEnumMemberName("linear")]
    Linear,

    [JsonStringEnumMemberName("ease_in")]
    EaseIn,

    [JsonStringEnumMemberName("ease_out")]
    EaseOut,

    [JsonStringEnumMemberName("smoother_step")]
    SmootherStep
}

/// <summary>
/// Playback behavior after a <see cref="MotionPathSpline"/> reaches <c>StartTime + DurationSeconds</c>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PathLoopMode
{
    [JsonStringEnumMemberName("hold_end")]
    HoldEnd,

    [JsonStringEnumMemberName("loop")]
    Loop,

    [JsonStringEnumMemberName("ping_pong")]
    PingPong
}

/// <summary>
/// Target look-at mode used by <see cref="DirectorShotPreset.DollyPath"/> camera shots.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CameraDollyLookAtMode
{
    [JsonStringEnumMemberName("target_actor")]
    TargetActor,

    [JsonStringEnumMemberName("path_tangent")]
    PathTangent,

    [JsonStringEnumMemberName("fixed_point")]
    FixedPoint
}

/// <summary>
/// Single 3D control point along a <see cref="MotionPathSpline"/>, including optional local
/// incoming/outgoing cubic Bezier tangent offsets and per-waypoint roll/bank degrees.
/// </summary>
public sealed record PathSplineWaypoint
{
    [JsonPropertyName("position")]
    public SceneVec3 Position { get; init; } = SceneVec3.Zero;

    /// <summary>
    /// Incoming cubic Bezier tangent offset relative to <see cref="Position"/>.
    /// </summary>
    [JsonPropertyName("handle_in")]
    public SceneVec3 HandleIn { get; init; } = new(0f, 0f, -0.5f);

    /// <summary>
    /// Outgoing cubic Bezier tangent offset relative to <see cref="Position"/>.
    /// </summary>
    [JsonPropertyName("handle_out")]
    public SceneVec3 HandleOut { get; init; } = new(0f, 0f, 0.5f);

    /// <summary>
    /// Optional explicit roll/bank angle in degrees at this control point.
    /// </summary>
    [JsonPropertyName("roll_degrees")]
    public float RollDegrees { get; init; }

    public IReadOnlyList<string> Validate(string ownerLabel, int index)
    {
        var errors = new List<string>();
        if (!IsFinite(Position))
            errors.Add($"{ownerLabel} waypoint[{index}] position must be finite.");
        if (!IsFinite(HandleIn))
            errors.Add($"{ownerLabel} waypoint[{index}] handle_in must be finite.");
        if (!IsFinite(HandleOut))
            errors.Add($"{ownerLabel} waypoint[{index}] handle_out must be finite.");
        if (!float.IsFinite(RollDegrees))
            errors.Add($"{ownerLabel} waypoint[{index}] roll_degrees must be finite.");
        return errors;
    }

    private static bool IsFinite(SceneVec3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}

/// <summary>
/// Deterministic 3D Bezier/Catmull-Rom motion path spline with arc-length parameterization and
/// ease-in/out speed curves for driving in-place character locomotion, moving props, and camera dollies.
/// </summary>
public sealed record MotionPathSpline
{
    [JsonPropertyName("path_id")]
    public required string PathId { get; init; }

    [JsonPropertyName("label")]
    public string Label { get; init; } = "Motion Path";

    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;

    [JsonPropertyName("start_time")]
    public float StartTime { get; init; }

    [JsonPropertyName("duration_seconds")]
    public float DurationSeconds { get; init; } = 4.0f;

    [JsonPropertyName("curve_kind")]
    public PathSplineCurveKind CurveKind { get; init; } = PathSplineCurveKind.CatmullRom;

    [JsonPropertyName("easing")]
    public PathEasingKind Easing { get; init; } = PathEasingKind.EaseInOut;

    [JsonPropertyName("closed_loop")]
    public bool ClosedLoop { get; init; }

    [JsonPropertyName("loop_mode")]
    public PathLoopMode LoopMode { get; init; } = PathLoopMode.HoldEnd;

    [JsonPropertyName("orient_to_path")]
    public bool OrientToPath { get; init; } = true;

    [JsonPropertyName("orient_pitch")]
    public bool OrientPitch { get; init; }

    [JsonPropertyName("yaw_offset_degrees")]
    public float YawOffsetDegrees { get; init; }

    [JsonPropertyName("bank_strength")]
    public float BankStrength { get; init; }

    [JsonPropertyName("waypoints")]
    public IReadOnlyList<PathSplineWaypoint> Waypoints { get; init; } = [];

    [JsonIgnore]
    public float EndTime => StartTime + DurationSeconds;

    [JsonIgnore]
    public string EffectiveLabel => string.IsNullOrWhiteSpace(Label) ? "Motion Path" : Label.Trim();

    public IReadOnlyList<string> Validate(string ownerLabel)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(PathId))
            errors.Add($"{ownerLabel} path_id must not be empty.");
        if (!float.IsFinite(StartTime) || StartTime < 0f)
            errors.Add($"{ownerLabel} path '{PathId}' start_time must be >= 0.");
        if (!float.IsFinite(DurationSeconds) || DurationSeconds <= 0f)
            errors.Add($"{ownerLabel} path '{PathId}' duration_seconds must be > 0.");
        if (!float.IsFinite(YawOffsetDegrees))
            errors.Add($"{ownerLabel} path '{PathId}' yaw_offset_degrees must be finite.");
        if (!float.IsFinite(BankStrength) || BankStrength < -45f || BankStrength > 45f)
            errors.Add($"{ownerLabel} path '{PathId}' bank_strength must be in [-45, 45].");
        if (Waypoints is null || Waypoints.Count < 2)
        {
            errors.Add($"{ownerLabel} path '{PathId}' must contain at least 2 waypoints.");
        }
        else
        {
            for (var i = 0; i < Waypoints.Count; i++)
                errors.AddRange(Waypoints[i].Validate($"{ownerLabel} path '{PathId}'", i));
        }

        return errors;
    }

    /// <summary>
    /// Creates a smooth 3-waypoint starter arc starting at <paramref name="origin"/> along
    /// <paramref name="initialYawDegrees"/> so newly created character/prop paths are immediately playable.
    /// </summary>
    public static MotionPathSpline CreateDefaultActorPath(
        string pathId,
        SceneVec3 origin,
        float initialYawDegrees,
        float startTime,
        float durationSeconds = 4.0f,
        string? label = null)
    {
        var rad = initialYawDegrees * (MathF.PI / 180f);
        var fwd = new SceneVec3(MathF.Sin(rad), 0f, MathF.Cos(rad));
        var right = new SceneVec3(MathF.Cos(rad), 0f, -MathF.Sin(rad));

        var p0 = origin;
        var p1 = origin + (fwd * 1.8f) + (right * 0.85f);
        var p2 = origin + (fwd * 3.8f);

        var waypoints = PathSplineEvaluator.ComputeAutoSmoothBezierHandles(
        [
            new PathSplineWaypoint { Position = p0 },
            new PathSplineWaypoint { Position = p1 },
            new PathSplineWaypoint { Position = p2 }
        ], closedLoop: false);

        return new MotionPathSpline
        {
            PathId = pathId,
            Label = string.IsNullOrWhiteSpace(label) ? "Motion Path" : label.Trim(),
            Enabled = true,
            StartTime = MathF.Max(0f, startTime),
            DurationSeconds = MathF.Max(0.2f, durationSeconds),
            CurveKind = PathSplineCurveKind.CatmullRom,
            Easing = PathEasingKind.EaseInOut,
            ClosedLoop = false,
            LoopMode = PathLoopMode.HoldEnd,
            OrientToPath = true,
            OrientPitch = false,
            Waypoints = waypoints
        };
    }

    /// <summary>
    /// Creates a cinematic sweeping camera dolly/crane arc framing <paramref name="focusPoint"/>.
    /// </summary>
    public static MotionPathSpline CreateDefaultCameraDollyPath(
        string pathId,
        SceneVec3 focusPoint,
        float startTime,
        float durationSeconds = 4.0f,
        string? label = null)
    {
        var p0 = focusPoint + new SceneVec3(-2.8f, 0.55f, 3.6f);
        var p1 = focusPoint + new SceneVec3(0.0f, 1.05f, 4.2f);
        var p2 = focusPoint + new SceneVec3(2.8f, 0.65f, 3.3f);

        var waypoints = PathSplineEvaluator.ComputeAutoSmoothBezierHandles(
        [
            new PathSplineWaypoint { Position = p0 },
            new PathSplineWaypoint { Position = p1 },
            new PathSplineWaypoint { Position = p2 }
        ], closedLoop: false);

        return new MotionPathSpline
        {
            PathId = pathId,
            Label = string.IsNullOrWhiteSpace(label) ? "Dolly Path" : label.Trim(),
            Enabled = true,
            StartTime = MathF.Max(0f, startTime),
            DurationSeconds = MathF.Max(0.2f, durationSeconds),
            CurveKind = PathSplineCurveKind.CatmullRom,
            Easing = PathEasingKind.EaseInOut,
            ClosedLoop = false,
            LoopMode = PathLoopMode.HoldEnd,
            OrientToPath = true,
            OrientPitch = false,
            Waypoints = waypoints
        };
    }
}

/// <summary>
/// Deterministic evaluation result sampled along a <see cref="MotionPathSpline"/>.
/// </summary>
public readonly record struct EvaluatedPathSplineSample(
    SceneVec3 Position,
    SceneVec3 Tangent,
    float YawDegrees,
    float PitchDegrees,
    float RollDegrees,
    float NormalizedProgress,
    float DistanceMeters,
    float TotalLengthMeters,
    bool IsWithinActiveSpan);

/// <summary>
/// Pure-C# deterministic arc-length-parameterized Bezier / Catmull-Rom / Linear 3D spline evaluator.
/// Guarantees constant physical speed for <see cref="PathEasingKind.Linear"/> and smooth physical
/// acceleration/deceleration for easing curves regardless of waypoint spacing.
/// </summary>
public static class PathSplineEvaluator
{
    private const int ArcSamplesPerSegment = 24;

    public static float EvaluateEasing(PathEasingKind easing, float t)
    {
        var u = Math.Clamp(t, 0f, 1f);
        return easing switch
        {
            PathEasingKind.Linear => u,
            PathEasingKind.EaseIn => u * u,
            PathEasingKind.EaseOut => 1f - ((1f - u) * (1f - u)),
            PathEasingKind.SmootherStep => u * u * u * ((u * ((6f * u) - 15f)) + 10f),
            _ => u * u * (3f - (2f * u)) // EaseInOut (SmoothStep)
        };
    }

    public static float EvaluateNormalizedTime(
        float localElapsedSeconds,
        float durationSeconds,
        PathLoopMode loopMode,
        out bool isWithinActiveSpan)
    {
        if (!float.IsFinite(durationSeconds) || durationSeconds <= 1e-5f)
        {
            isWithinActiveSpan = localElapsedSeconds >= 0f;
            return localElapsedSeconds <= 0f ? 0f : 1f;
        }

        if (localElapsedSeconds <= 0f)
        {
            isWithinActiveSpan = localElapsedSeconds >= -1e-5f;
            return 0f;
        }

        var raw = localElapsedSeconds / durationSeconds;
        switch (loopMode)
        {
            case PathLoopMode.Loop:
                isWithinActiveSpan = true;
                var wrapped = raw - MathF.Floor(raw);
                return Math.Clamp(wrapped, 0f, 1f);

            case PathLoopMode.PingPong:
                isWithinActiveSpan = true;
                var cycle = raw % 2f;
                if (cycle < 0f)
                    cycle += 2f;
                return cycle <= 1f ? cycle : 2f - cycle;

            default: // HoldEnd
                isWithinActiveSpan = localElapsedSeconds <= durationSeconds + 1e-5f;
                return Math.Clamp(raw, 0f, 1f);
        }
    }

    /// <summary>
    /// Computes the total physical arc-length in meters of <paramref name="spline"/>.
    /// </summary>
    public static float ComputeTotalLength(MotionPathSpline spline)
    {
        ArgumentNullException.ThrowIfNull(spline);
        var table = BuildArcLengthTable(spline);
        return table.TotalLength;
    }

    /// <summary>
    /// Deterministically samples <paramref name="spline"/> at an explicit scene timestamp (or relative
    /// elapsed time when <paramref name="overrideStartTime"/> / <paramref name="overrideDuration"/> are provided).
    /// </summary>
    public static EvaluatedPathSplineSample EvaluateAtTime(
        MotionPathSpline spline,
        float sceneTimeSeconds,
        float? overrideStartTime = null,
        float? overrideDuration = null)
    {
        ArgumentNullException.ThrowIfNull(spline);

        var startTime = overrideStartTime ?? spline.StartTime;
        var duration = overrideDuration ?? spline.DurationSeconds;
        var rawProgress = EvaluateNormalizedTime(sceneTimeSeconds - startTime, duration, spline.LoopMode, out var withinSpan);
        var eased = EvaluateEasing(spline.Easing, rawProgress);
        var sample = EvaluateAtNormalizedDistance(spline, eased);
        return sample with { IsWithinActiveSpan = withinSpan };
    }

    /// <summary>
    /// Samples <paramref name="spline"/> at a normalized arc-length fraction <paramref name="normalizedDistance"/> in <c>[0, 1]</c>.
    /// </summary>
    public static EvaluatedPathSplineSample EvaluateAtNormalizedDistance(
        MotionPathSpline spline,
        float normalizedDistance)
    {
        ArgumentNullException.ThrowIfNull(spline);

        var waypoints = spline.Waypoints;
        if (waypoints is null || waypoints.Count == 0)
        {
            return new EvaluatedPathSplineSample(
                SceneVec3.Zero,
                new SceneVec3(0f, 0f, 1f),
                0f,
                0f,
                0f,
                0f,
                0f,
                0f,
                true);
        }

        if (waypoints.Count == 1)
        {
            return new EvaluatedPathSplineSample(
                waypoints[0].Position,
                new SceneVec3(0f, 0f, 1f),
                NormalizeDegrees(spline.YawOffsetDegrees),
                0f,
                waypoints[0].RollDegrees,
                0f,
                0f,
                0f,
                true);
        }

        var s = Math.Clamp(normalizedDistance, 0f, 1f);
        var table = BuildArcLengthTable(spline);
        var targetDist = s * table.TotalLength;
        var globalU = table.TotalLength > 1e-5f
            ? LookupParameterForDistance(table, targetDist)
            : s * table.SegmentCount;

        var pos = EvaluateRawPosition(spline, globalU, table.SegmentCount);
        var tangent = EvaluateRawTangent(spline, globalU, table.SegmentCount);
        var roll = EvaluateInterpolatedRoll(spline, globalU, table.SegmentCount);

        // Optional subtle banking into horizontal curvature
        if (MathF.Abs(spline.BankStrength) > 1e-4f && table.TotalLength > 1e-3f)
        {
            var epsU = MathF.Min(0.03f, table.SegmentCount * 0.02f);
            var uPrev = spline.ClosedLoop ? WrapU(globalU - epsU, table.SegmentCount) : MathF.Max(0f, globalU - epsU);
            var uNext = spline.ClosedLoop ? WrapU(globalU + epsU, table.SegmentCount) : MathF.Min(table.SegmentCount, globalU + epsU);
            var tPrev = EvaluateRawTangent(spline, uPrev, table.SegmentCount);
            var tNext = EvaluateRawTangent(spline, uNext, table.SegmentCount);
            var yawPrev = MathF.Atan2(tPrev.X, tPrev.Z);
            var yawNext = MathF.Atan2(tNext.X, tNext.Z);
            var yawDelta = MathF.Atan2(MathF.Sin(yawNext - yawPrev), MathF.Cos(yawNext - yawPrev));
            var bank = Math.Clamp(-yawDelta * 2.5f * spline.BankStrength, -45f, 45f);
            roll += bank;
        }

        var horizLen = MathF.Sqrt((tangent.X * tangent.X) + (tangent.Z * tangent.Z));
        var yawDeg = horizLen > 1e-5f
            ? NormalizeDegrees((MathF.Atan2(tangent.X, tangent.Z) * (180f / MathF.PI)) + spline.YawOffsetDegrees)
            : NormalizeDegrees(spline.YawOffsetDegrees);

        // Right-handed Y-up: pitch down is positive around +X when forward is +Z (Godot EulerOrder.Yxz).
        var pitchDeg = spline.OrientPitch && tangent.Length > 1e-5f
            ? Math.Clamp(-MathF.Atan2(tangent.Y, MathF.Max(1e-5f, horizLen)) * (180f / MathF.PI), -85f, 85f)
            : 0f;

        return new EvaluatedPathSplineSample(
            Position: pos,
            Tangent: tangent,
            YawDegrees: yawDeg,
            PitchDegrees: pitchDeg,
            RollDegrees: roll,
            NormalizedProgress: s,
            DistanceMeters: targetDist,
            TotalLengthMeters: table.TotalLength,
            IsWithinActiveSpan: true);
    }

    /// <summary>
    /// Samples evenly spaced 3D polyline points along <paramref name="spline"/> for viewport visualization.
    /// </summary>
    public static SceneVec3[] SamplePolyline(MotionPathSpline spline, int samplesPerSegment = 20)
    {
        ArgumentNullException.ThrowIfNull(spline);
        if (spline.Waypoints is null || spline.Waypoints.Count == 0)
            return [];
        if (spline.Waypoints.Count == 1)
            return [spline.Waypoints[0].Position];

        var segCount = GetSegmentCount(spline);
        var perSeg = Math.Clamp(samplesPerSegment, 2, 64);
        var totalPts = (segCount * perSeg) + 1;
        var result = new SceneVec3[totalPts];

        for (var i = 0; i < totalPts; i++)
        {
            var u = (i / (float)perSeg);
            result[i] = EvaluateRawPosition(spline, MathF.Min(u, segCount), segCount);
        }

        return result;
    }

    /// <summary>
    /// Evaluates the combined effect of all enabled <see cref="MotionPathSpline"/>s owned by a character or prop
    /// at <paramref name="sceneTimeSeconds"/>, returning <see langword="true"/> when a path governs the object
    /// at this timestamp (either actively traversing or holding its endpoint).
    /// </summary>
    public static bool TryEvaluateTrackPaths(
        IReadOnlyList<MotionPathSpline>? splines,
        SceneTransform baseTransform,
        float sceneTimeSeconds,
        out SceneTransform evaluatedTransform,
        out MotionPathSpline? governingSpline,
        out EvaluatedPathSplineSample evaluatedSample)
    {
        evaluatedTransform = baseTransform;
        governingSpline = null;
        evaluatedSample = default;

        if (splines is null || splines.Count == 0)
            return false;

        MotionPathSpline? selected = null;
        for (var i = 0; i < splines.Count; i++)
        {
            var sp = splines[i];
            if (!sp.Enabled || sp.Waypoints is null || sp.Waypoints.Count < 2 || sp.DurationSeconds <= 1e-5f)
                continue;
            if (sceneTimeSeconds < sp.StartTime - 1e-5f)
                continue;

            // Latest-starting spline at or before sceneTimeSeconds governs (chronological handoff).
            if (selected is null ||
                sp.StartTime > selected.StartTime + 1e-5f ||
                (MathF.Abs(sp.StartTime - selected.StartTime) <= 1e-5f &&
                 string.CompareOrdinal(sp.PathId, selected.PathId) > 0))
            {
                selected = sp;
            }
        }

        if (selected is null)
            return false;

        var sample = EvaluateAtTime(selected, sceneTimeSeconds);
        var yaw = selected.OrientToPath ? sample.YawDegrees : baseTransform.YawDegrees;
        var pitch = selected.OrientToPath && selected.OrientPitch ? sample.PitchDegrees : baseTransform.PitchDegrees;
        var roll = selected.OrientToPath
            ? (MathF.Abs(sample.RollDegrees) > 1e-4f ? sample.RollDegrees : baseTransform.RollDegrees)
            : baseTransform.RollDegrees;

        evaluatedTransform = new SceneTransform(
            sample.Position,
            yaw,
            baseTransform.Scale,
            pitch,
            roll);
        governingSpline = selected;
        evaluatedSample = sample;
        return true;
    }

    /// <summary>
    /// Computes smooth incoming/outgoing cubic Bezier tangent handles for a list of waypoints
    /// matching Catmull-Rom tangents so converting from Catmull-Rom to Cubic Bezier preserves shape.
    /// </summary>
    public static PathSplineWaypoint[] ComputeAutoSmoothBezierHandles(
        IReadOnlyList<PathSplineWaypoint> waypoints,
        bool closedLoop,
        float smoothness = 0.33f)
    {
        if (waypoints is null || waypoints.Count == 0)
            return [];

        var n = waypoints.Count;
        var factor = Math.Clamp(smoothness, 0.05f, 0.5f);
        var result = new PathSplineWaypoint[n];

        for (var i = 0; i < n; i++)
        {
            var curr = waypoints[i].Position;
            SceneVec3 prev;
            SceneVec3 next;

            if (closedLoop && n >= 2)
            {
                prev = waypoints[(i - 1 + n) % n].Position;
                next = waypoints[(i + 1) % n].Position;
            }
            else
            {
                prev = i > 0 ? waypoints[i - 1].Position : curr;
                next = i < n - 1 ? waypoints[i + 1].Position : curr;
            }

            SceneVec3 tangent;
            if (!closedLoop && i == 0 && n >= 2)
            {
                tangent = (next - curr) * factor;
            }
            else if (!closedLoop && i == n - 1 && n >= 2)
            {
                tangent = (curr - prev) * factor;
            }
            else
            {
                tangent = (next - prev) * (factor * 0.5f);
            }

            result[i] = waypoints[i] with
            {
                HandleIn = tangent * -1f,
                HandleOut = tangent
            };
        }

        return result;
    }

    public static IReadOnlyList<MotionPathSpline> OrderSplines(IReadOnlyList<MotionPathSpline>? splines)
    {
        if (splines is null || splines.Count == 0)
            return [];
        if (splines.Count == 1)
            return splines;

        return splines
            .OrderBy(s => s.StartTime)
            .ThenBy(s => s.PathId, StringComparer.Ordinal)
            .ToArray();
    }

    public static string AllocatePathId(IReadOnlyList<MotionPathSpline>? existing)
    {
        var n = (existing?.Count ?? 0) + 1;
        while (existing is not null && existing.Any(p => string.Equals(p.PathId, $"path_{n}", StringComparison.Ordinal)))
            n++;
        return $"path_{n}";
    }

    /// <summary>
    /// Deterministic fingerprint used by physics bake caches (SpringBone, Soft-Tissue, Ragdoll, Contact)
    /// to detect any change in a character's or prop's motion path splines.
    /// </summary>
    public static string ComputeFingerprint(IReadOnlyList<MotionPathSpline>? splines)
    {
        if (splines is null || splines.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var sp in OrderSplines(splines))
        {
            if (!sp.Enabled)
                continue;

            sb.Append(sp.PathId).Append(':')
              .Append(sp.StartTime.ToString("F3", CultureInfo.InvariantCulture)).Append('-')
              .Append(sp.DurationSeconds.ToString("F3", CultureInfo.InvariantCulture)).Append(':')
              .Append((int)sp.CurveKind).Append(',')
              .Append((int)sp.Easing).Append(',')
              .Append(sp.ClosedLoop ? '1' : '0')
              .Append((int)sp.LoopMode)
              .Append(sp.OrientToPath ? '1' : '0')
              .Append(sp.OrientPitch ? '1' : '0').Append(',')
              .Append(sp.YawOffsetDegrees.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
              .Append(sp.BankStrength.ToString("F1", CultureInfo.InvariantCulture)).Append('[');

            for (var i = 0; i < sp.Waypoints.Count; i++)
            {
                var wp = sp.Waypoints[i];
                sb.Append(wp.Position.X.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                  .Append(wp.Position.Y.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                  .Append(wp.Position.Z.ToString("F3", CultureInfo.InvariantCulture));
                if (sp.CurveKind == PathSplineCurveKind.CubicBezier)
                {
                    sb.Append('(')
                      .Append(wp.HandleIn.X.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                      .Append(wp.HandleIn.Y.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                      .Append(wp.HandleIn.Z.ToString("F3", CultureInfo.InvariantCulture)).Append('/')
                      .Append(wp.HandleOut.X.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                      .Append(wp.HandleOut.Y.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                      .Append(wp.HandleOut.Z.ToString("F3", CultureInfo.InvariantCulture)).Append(')');
                }

                if (MathF.Abs(wp.RollDegrees) > 1e-3f)
                    sb.Append('r').Append(wp.RollDegrees.ToString("F1", CultureInfo.InvariantCulture));
                sb.Append(';');
            }

            sb.Append("]|");
        }

        return sb.ToString();
    }

    // --- Internal Curve Mathematics ---

    private readonly record struct ArcLengthTable(
        int SegmentCount,
        float[] CumulativeDistances,
        float TotalLength);

    private static int GetSegmentCount(MotionPathSpline spline)
    {
        var n = spline.Waypoints.Count;
        if (n < 2)
            return 0;
        return spline.ClosedLoop ? n : n - 1;
    }

    private static ArcLengthTable BuildArcLengthTable(MotionPathSpline spline)
    {
        var segCount = GetSegmentCount(spline);
        if (segCount <= 0)
            return new ArcLengthTable(0, [0f], 0f);

        var totalSamples = segCount * ArcSamplesPerSegment;
        var cumulative = new float[totalSamples + 1];
        cumulative[0] = 0f;

        var prev = EvaluateRawPosition(spline, 0f, segCount);
        var acc = 0f;

        for (var i = 1; i <= totalSamples; i++)
        {
            var u = i / (float)ArcSamplesPerSegment;
            var curr = EvaluateRawPosition(spline, u, segCount);
            acc += SceneVec3.Distance(prev, curr);
            cumulative[i] = acc;
            prev = curr;
        }

        return new ArcLengthTable(segCount, cumulative, acc);
    }

    private static float LookupParameterForDistance(ArcLengthTable table, float targetDist)
    {
        var cum = table.CumulativeDistances;
        var maxIdx = cum.Length - 1;
        if (maxIdx <= 0 || targetDist <= 0f)
            return 0f;
        if (targetDist >= table.TotalLength)
            return table.SegmentCount;

        // Binary search for the interval containing targetDist.
        var lo = 0;
        var hi = maxIdx;
        while (lo + 1 < hi)
        {
            var mid = (lo + hi) >> 1;
            if (cum[mid] <= targetDist)
                lo = mid;
            else
                hi = mid;
        }

        var d0 = cum[lo];
        var d1 = cum[hi];
        var segSpan = d1 - d0;
        var frac = segSpan > 1e-6f ? Math.Clamp((targetDist - d0) / segSpan, 0f, 1f) : 0f;
        return (lo + frac) / ArcSamplesPerSegment;
    }

    private static SceneVec3 EvaluateRawPosition(MotionPathSpline spline, float globalU, int segCount)
    {
        var waypoints = spline.Waypoints;
        var n = waypoints.Count;
        if (segCount <= 0)
            return waypoints[0].Position;

        var clampedU = Math.Clamp(globalU, 0f, segCount);
        var segIdx = (int)MathF.Floor(clampedU);
        if (segIdx >= segCount)
        {
            segIdx = segCount - 1;
            clampedU = segCount;
        }

        var localT = Math.Clamp(clampedU - segIdx, 0f, 1f);
        var i1 = segIdx % n;
        var i2 = (segIdx + 1) % n;

        var w1 = waypoints[i1];
        var w2 = waypoints[i2];

        switch (spline.CurveKind)
        {
            case PathSplineCurveKind.Linear:
                return SceneVec3.Lerp(w1.Position, w2.Position, localT);

            case PathSplineCurveKind.CubicBezier:
                return EvaluateCubicBezier(
                    w1.Position,
                    w1.Position + w1.HandleOut,
                    w2.Position + w2.HandleIn,
                    w2.Position,
                    localT);

            default: // Centripetal Catmull-Rom (alpha = 0.5)
            {
                var p1 = w1.Position;
                var p2 = w2.Position;
                SceneVec3 p0;
                SceneVec3 p3;

                if (spline.ClosedLoop)
                {
                    p0 = waypoints[(i1 - 1 + n) % n].Position;
                    p3 = waypoints[(i2 + 1) % n].Position;
                }
                else
                {
                    p0 = i1 > 0 ? waypoints[i1 - 1].Position : p1 + (p1 - p2);
                    p3 = i2 < n - 1 ? waypoints[i2 + 1].Position : p2 + (p2 - p1);
                }

                return EvaluateCentripetalCatmullRom(p0, p1, p2, p3, localT);
            }
        }
    }

    private static SceneVec3 EvaluateRawTangent(MotionPathSpline spline, float globalU, int segCount)
    {
        if (segCount <= 0)
            return new SceneVec3(0f, 0f, 1f);

        const float eps = 1e-3f;
        float u0;
        float u1;

        if (spline.ClosedLoop)
        {
            u0 = WrapU(globalU - eps, segCount);
            u1 = WrapU(globalU + eps, segCount);
        }
        else
        {
            u0 = MathF.Max(0f, globalU - eps);
            u1 = MathF.Min(segCount, globalU + eps);
            if (u1 - u0 < 1e-5f)
                return new SceneVec3(0f, 0f, 1f);
        }

        var diff = EvaluateRawPosition(spline, u1, segCount) - EvaluateRawPosition(spline, u0, segCount);
        if (diff.Length > 1e-5f)
            return diff.Normalized();

        // Degenerate coincident waypoints: fall back to overall chord direction.
        var chord = spline.Waypoints[^1].Position - spline.Waypoints[0].Position;
        return chord.Length > 1e-5f ? chord.Normalized() : new SceneVec3(0f, 0f, 1f);
    }

    private static float EvaluateInterpolatedRoll(MotionPathSpline spline, float globalU, int segCount)
    {
        var waypoints = spline.Waypoints;
        var n = waypoints.Count;
        if (segCount <= 0 || n == 0)
            return 0f;

        var clampedU = Math.Clamp(globalU, 0f, segCount);
        var segIdx = (int)MathF.Floor(clampedU);
        if (segIdx >= segCount)
        {
            segIdx = segCount - 1;
            clampedU = segCount;
        }

        var localT = Math.Clamp(clampedU - segIdx, 0f, 1f);
        var smoothT = localT * localT * (3f - (2f * localT));
        var r1 = waypoints[segIdx % n].RollDegrees;
        var r2 = waypoints[(segIdx + 1) % n].RollDegrees;
        return TimelineMath.LerpScalar(r1, r2, smoothT);
    }

    private static SceneVec3 EvaluateCubicBezier(
        SceneVec3 p0,
        SceneVec3 p1,
        SceneVec3 p2,
        SceneVec3 p3,
        float t)
    {
        var u = 1f - t;
        var uu = u * u;
        var tt = t * t;
        return (p0 * (uu * u)) +
               (p1 * (3f * uu * t)) +
               (p2 * (3f * u * tt)) +
               (p3 * (tt * t));
    }

    private static SceneVec3 EvaluateCentripetalCatmullRom(
        SceneVec3 p0,
        SceneVec3 p1,
        SceneVec3 p2,
        SceneVec3 p3,
        float localT)
    {
        // Centripetal knot parameterization (alpha = 0.5) prevents cusps and overshoots on unevenly spaced control points.
        var d01 = MathF.Max(1e-4f, SceneVec3.Distance(p0, p1));
        var d12 = MathF.Max(1e-4f, SceneVec3.Distance(p1, p2));
        var d23 = MathF.Max(1e-4f, SceneVec3.Distance(p2, p3));

        var t0 = 0f;
        var t1 = t0 + MathF.Sqrt(d01);
        var t2 = t1 + MathF.Sqrt(d12);
        var t3 = t2 + MathF.Sqrt(d23);

        var t = t1 + ((t2 - t1) * localT);

        var a1 = LerpByKnot(p0, p1, t0, t1, t);
        var a2 = LerpByKnot(p1, p2, t1, t2, t);
        var a3 = LerpByKnot(p2, p3, t2, t3, t);

        var b1 = LerpByKnot(a1, a2, t0, t2, t);
        var b2 = LerpByKnot(a2, a3, t1, t3, t);

        return LerpByKnot(b1, b2, t1, t2, t);
    }

    private static SceneVec3 LerpByKnot(SceneVec3 a, SceneVec3 b, float ta, float tb, float t)
    {
        var span = tb - ta;
        if (MathF.Abs(span) < 1e-6f)
            return a;

        var w0 = (tb - t) / span;
        var w1 = (t - ta) / span;
        return (a * w0) + (b * w1);
    }

    private static float WrapU(float u, int segCount)
    {
        var r = u % segCount;
        return r < 0f ? r + segCount : r;
    }

    private static float NormalizeDegrees(float deg)
    {
        var n = ((deg % 360f) + 540f) % 360f - 180f;
        return MathF.Abs(n) < 1e-4f ? 0f : n;
    }
}
