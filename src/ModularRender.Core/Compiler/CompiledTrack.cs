using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;

namespace ModularRender.Core.Compiler;

public enum ClipRole
{
    Enter,
    Main,
    Exit,
    ReversedEnterExit
}

public enum TransitionKind
{
    IntraGroupSwitch,
    CrossGroupTransition,
    SoftOverrideTransition
}

public enum DiagnosticSeverity
{
    Info,
    Warning,
    Error
}

public sealed record CompileDiagnostic(
    DiagnosticSeverity Severity,
    string Code,
    string Message,
    string? NodeId = null,
    string? LinkId = null);

public sealed record ResolvedBridgeInfo(
    string LinkId,
    string FromNodeId,
    string ToNodeId,
    IReadOnlyList<string> IntermediateAnimationIds,
    AutoConnectMode Mode,
    int Seed);

/// <summary>
/// A selective body-part clip override resolved onto a <see cref="CompiledSegment"/> (e.g. from an
/// inherited animation's <c>clip_overrides</c>). Layered deterministically over the segment's base clip
/// strictly for bones matching <see cref="AffectedBodyParts"/>.
/// </summary>
public sealed record CompiledClipOverride(
    string? PackId,
    AnimationClipRef Clip,
    float ClipRawDurationSeconds,
    BodyPartMask AffectedBodyParts,
    bool Loop = true,
    float Speed = 1.0f,
    float ClipTrimStartSeconds = 0f)
{
    /// <summary>
    /// Deterministically evaluates the local clip timestamp for this override at <paramref name="trackTimeSeconds"/>.
    /// </summary>
    public float EvaluateClipTime(float segmentStartTime, float segmentSpeed, float trackTimeSeconds)
    {
        if (ClipRawDurationSeconds <= 0f)
            return ClipTrimStartSeconds;

        var elapsed = MathF.Max(0f, trackTimeSeconds - segmentStartTime);
        var rawSeconds = elapsed * segmentSpeed * Speed;
        if (Loop)
        {
            var wrapped = rawSeconds % ClipRawDurationSeconds;
            if (wrapped < 0f)
                wrapped += ClipRawDurationSeconds;
            return ClipTrimStartSeconds + (wrapped >= ClipRawDurationSeconds ? 0f : wrapped);
        }

        return ClipTrimStartSeconds + Math.Clamp(rawSeconds, 0f, ClipRawDurationSeconds);
    }
}

/// <summary>
/// A single deterministic clip playback segment on a <see cref="CompiledTrack"/>.
/// </summary>
public sealed record CompiledSegment
{
    private static readonly IReadOnlyDictionary<string, ParameterValue> EmptyParameters =
        new Dictionary<string, ParameterValue>(StringComparer.Ordinal);

    public required int SegmentIndex { get; init; }
    public required string SourceNodeId { get; init; }
    public bool IsBridgeSegment { get; init; }
    public string? PackId { get; init; }
    public required string AnimationId { get; init; }
    public required string GroupId { get; init; }
    public required ClipRole Role { get; init; }
    public required AnimationClipRef Clip { get; init; }
    public required float ClipRawDurationSeconds { get; init; }
    public float ClipTrimStartSeconds { get; init; }
    public required float StartTime { get; init; }
    public required float EndTime { get; init; }
    public required float Speed { get; init; }
    public bool Reversed { get; init; }
    public bool Loop { get; init; }
    public bool Mirror { get; init; }
    public BodyPartMask AffectedBodyParts { get; init; } = BodyPartMask.FullBody;
    public required MotionMode MotionMode { get; init; }
    public float? RootVelocityMetersPerSecond { get; init; }
    public float TravelPitchDegrees { get; init; }
    public float TravelYawOffsetDegrees { get; init; }
    public bool AlignPitchToTravel { get; init; }
    public float StartNormalizedTime { get; init; }
    public float ExitNormalizedPhase { get; init; }
    public IReadOnlyDictionary<string, ParameterValue> ResolvedParameters { get; init; } = EmptyParameters;
    public IReadOnlyList<CompiledClipOverride> ClipOverrides { get; init; } = [];
    public PropAnchorTarget? PropAnchorTarget { get; init; }
    public string? EntryStance { get; init; }
    public string? ExitStance { get; init; }

    public float Duration => EndTime - StartTime;

    /// <summary>
    /// Deterministically evaluates the local clip offset in <c>[0, ClipRawDurationSeconds]</c>
    /// relative to <see cref="ClipTrimStartSeconds"/> at <paramref name="trackTimeSeconds"/>.
    /// </summary>
    public float EvaluateTrimmedLocalTime(float trackTimeSeconds)
    {
        if (ClipRawDurationSeconds <= 0f)
            return 0f;

        var localElapsed = Math.Clamp(trackTimeSeconds - StartTime, 0f, Duration);
        var clipDelta = localElapsed * Speed;

        if (Reversed)
        {
            var startSeconds = StartNormalizedTime * ClipRawDurationSeconds;
            return Math.Clamp(startSeconds - clipDelta, 0f, ClipRawDurationSeconds);
        }

        var rawSeconds = (StartNormalizedTime * ClipRawDurationSeconds) + clipDelta;
        if (Loop)
        {
            var wrapped = rawSeconds % ClipRawDurationSeconds;
            if (wrapped < 0f)
                wrapped += ClipRawDurationSeconds;
            return wrapped >= ClipRawDurationSeconds ? 0f : wrapped;
        }

        return Math.Clamp(rawSeconds, 0f, ClipRawDurationSeconds);
    }

    /// <summary>
    /// Deterministically evaluates the source asset clip timestamp (in seconds, including
    /// <see cref="ClipTrimStartSeconds"/>) at an explicit track time <paramref name="trackTimeSeconds"/>.
    /// </summary>
    public float EvaluateClipTime(float trackTimeSeconds)
    {
        return ClipTrimStartSeconds + EvaluateTrimmedLocalTime(trackTimeSeconds);
    }

    public float EvaluateNormalizedClipTime(float trackTimeSeconds)
    {
        return ClipRawDurationSeconds <= 0f
            ? 0f
            : Math.Clamp(EvaluateTrimmedLocalTime(trackTimeSeconds) / ClipRawDurationSeconds, 0f, 1f);
    }
}

/// <summary>
/// Deterministic crossfade window blending between two adjacent <see cref="CompiledSegment"/>s.
/// </summary>
public sealed record CompiledCrossfade(
    int FromSegmentIndex,
    int ToSegmentIndex,
    float StartTime,
    float EndTime,
    TransitionKind TransitionKind)
{
    public float Duration => EndTime - StartTime;
}

/// <summary>
/// Evaluated playback state for a single segment at an explicit track timestamp.
/// </summary>
public sealed record SegmentSample(
    CompiledSegment Segment,
    float LocalClipTimeSeconds,
    float NormalizedClipTime,
    float Weight);

/// <summary>
/// Deterministic pose evaluation sample at an explicit timestamp <see cref="TimeSeconds"/>.
/// </summary>
public sealed record TrackSample(
    float TimeSeconds,
    SegmentSample? Primary,
    SegmentSample? Secondary,
    float BlendWeight)
{
    /// <summary>
    /// Evaluates a creator-defined <c>float</c> parameter at this timestamp, smoothly interpolating
    /// across active crossfades when present on one or both segments.
    /// </summary>
    public float EvaluateFloatParameter(string name, float defaultValue = 0f)
    {
        if (Primary is null)
            return defaultValue;

        var valA = Primary.Segment.ResolvedParameters.TryGetValue(name, out var pA) && pA.Type == AnimationParameterType.Float
            ? pA.FloatValue
            : defaultValue;

        if (Secondary is null || BlendWeight <= 0f)
            return valA;

        var valB = Secondary.Segment.ResolvedParameters.TryGetValue(name, out var pB) && pB.Type == AnimationParameterType.Float
            ? pB.FloatValue
            : defaultValue;

        return valA + ((valB - valA) * Math.Clamp(BlendWeight, 0f, 1f));
    }

    public bool EvaluateBoolParameter(string name, bool defaultValue = false)
    {
        var dominant = Secondary is not null && BlendWeight >= 0.5f - 1e-5f ? Secondary : Primary;
        if (dominant is not null &&
            dominant.Segment.ResolvedParameters.TryGetValue(name, out var p) &&
            p.Type == AnimationParameterType.Bool)
        {
            return p.BoolValue;
        }

        return defaultValue;
    }

    public string? EvaluateEnumParameter(string name, string? defaultValue = null)
    {
        var dominant = Secondary is not null && BlendWeight >= 0.5f - 1e-5f ? Secondary : Primary;
        if (dominant is not null &&
            dominant.Segment.ResolvedParameters.TryGetValue(name, out var p) &&
            p.Type == AnimationParameterType.Enum)
        {
            return p.EnumValue;
        }

        return defaultValue;
    }
}

/// <summary>
/// Deterministic compiled output of a character's <see cref="SceneGraph.SceneFlowGraph"/>
/// ready for timeline display, real-time playback, scrubbing, and frame-accurate export.
/// </summary>
public sealed record CompiledTrack
{
    public required string GraphId { get; init; }
    public float TotalDuration { get; init; }
    public IReadOnlyList<CompiledSegment> Segments { get; init; } = [];
    public IReadOnlyList<CompiledCrossfade> Crossfades { get; init; } = [];
    public IReadOnlyList<ResolvedBridgeInfo> ResolvedBridges { get; init; } = [];
    public IReadOnlyList<CompileDiagnostic> Diagnostics { get; init; } = [];

    public bool HasErrors => Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);

    /// <summary>
    /// Deterministically evaluates the active segment(s) and crossfade blend weight at explicit time <paramref name="timeSeconds"/>.
    /// </summary>
    public TrackSample Evaluate(float timeSeconds)
    {
        if (Segments.Count == 0)
            return new TrackSample(0f, null, null, 0f);

        var clampedTime = Math.Clamp(timeSeconds, 0f, TotalDuration);

        // Check active crossfade window first (half-open [StartTime, EndTime)).
        for (var i = 0; i < Crossfades.Count; i++)
        {
            var fade = Crossfades[i];
            if (fade.Duration > 0f && clampedTime >= fade.StartTime && clampedTime < fade.EndTime)
            {
                var alpha = Math.Clamp((clampedTime - fade.StartTime) / fade.Duration, 0f, 1f);
                var fromSeg = Segments[fade.FromSegmentIndex];
                var toSeg = Segments[fade.ToSegmentIndex];

                return new TrackSample(
                    TimeSeconds: clampedTime,
                    Primary: CreateSegmentSample(fromSeg, clampedTime, 1f - alpha),
                    Secondary: CreateSegmentSample(toSeg, clampedTime, alpha),
                    BlendWeight: alpha);
            }
        }

        // Otherwise select the active segment at clampedTime (preferring the later segment at exact seam boundaries).
        CompiledSegment? active = null;
        for (var i = Segments.Count - 1; i >= 0; i--)
        {
            var seg = Segments[i];
            if (clampedTime >= seg.StartTime && clampedTime <= seg.EndTime)
            {
                active = seg;
                break;
            }
        }

        active ??= Segments[^1];

        return new TrackSample(
            TimeSeconds: clampedTime,
            Primary: CreateSegmentSample(active, clampedTime, 1f),
            Secondary: null,
            BlendWeight: 0f);
    }

    private static SegmentSample CreateSegmentSample(CompiledSegment segment, float trackTime, float weight)
    {
        var clipTime = segment.EvaluateClipTime(trackTime);
        var normalized = segment.EvaluateNormalizedClipTime(trackTime);

        return new SegmentSample(segment, clipTime, normalized, weight);
    }
}
