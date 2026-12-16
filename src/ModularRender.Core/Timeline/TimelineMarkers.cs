using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Semantic category for a named <see cref="TimelineMarker"/> placed on the timeline ruler.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TimelineMarkerKind
{
    [JsonStringEnumMemberName("bookmark")]
    Bookmark = 0,

    [JsonStringEnumMemberName("beat")]
    Beat = 1,

    [JsonStringEnumMemberName("dialogue")]
    Dialogue = 2,

    [JsonStringEnumMemberName("action")]
    Action = 3
}

/// <summary>
/// Named timeline bookmark or beat marker placed at a specific timestamp on the Timeline Ruler.
/// Used for music-synced animation timing, dialogue alignment, and snap-to-marker editing.
/// </summary>
public sealed record TimelineMarker
{
    [JsonPropertyName("marker_id")]
    public required string MarkerId { get; init; }

    [JsonPropertyName("time_seconds")]
    public float TimeSeconds { get; init; }

    [JsonPropertyName("label")]
    public string Label { get; init; } = "Marker";

    [JsonPropertyName("kind")]
    public TimelineMarkerKind Kind { get; init; } = TimelineMarkerKind.Bookmark;

    [JsonPropertyName("color")]
    public SceneColor? Color { get; init; }

    [JsonPropertyName("notes")]
    public string? Notes { get; init; }

    [JsonIgnore]
    public string EffectiveLabel => string.IsNullOrWhiteSpace(Label) ? Kind.ToString() : Label.Trim();

    [JsonIgnore]
    public SceneColor EffectiveColor => Color ?? GetDefaultColor(Kind);

    public static SceneColor GetDefaultColor(TimelineMarkerKind kind) => kind switch
    {
        TimelineMarkerKind.Beat => new SceneColor(0.98f, 0.56f, 0.22f),
        TimelineMarkerKind.Dialogue => new SceneColor(0.32f, 0.80f, 0.96f),
        TimelineMarkerKind.Action => new SceneColor(0.45f, 0.88f, 0.52f),
        _ => new SceneColor(0.95f, 0.78f, 0.26f)
    };

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(MarkerId))
            errors.Add("TimelineMarker marker_id must not be empty.");
        if (!float.IsFinite(TimeSeconds) || TimeSeconds < 0f)
            errors.Add($"TimelineMarker '{MarkerId}' time_seconds must be >= 0.");
        return errors;
    }
}

/// <summary>
/// Result of snapping a candidate timeline timestamp to the nearest <see cref="TimelineMarker"/>.
/// </summary>
public readonly record struct TimelineMarkerSnapResult(
    float TimeSeconds,
    TimelineMarker? SnappedMarker,
    bool DidSnap);

/// <summary>
/// Pure-C# snap-to-marker and marker navigation helpers shared across Timeline drag, resize,
/// drag-and-drop placement, and keyboard jumping.
/// </summary>
public static class TimelineMarkerSnapHelper
{
    public const float DefaultSnapThresholdPixels = 10f;

    public static TimelineMarkerSnapResult SnapTime(
        float candidateTimeSeconds,
        IReadOnlyList<TimelineMarker>? markers,
        float pixelsPerSecond,
        float snapThresholdPixels = DefaultSnapThresholdPixels,
        string? excludeMarkerId = null)
    {
        var clamped = MathF.Max(0f, float.IsFinite(candidateTimeSeconds) ? candidateTimeSeconds : 0f);
        if (markers is null || markers.Count == 0 || pixelsPerSecond <= 0f || snapThresholdPixels <= 0f)
            return new TimelineMarkerSnapResult(clamped, null, DidSnap: false);

        var thresholdSeconds = snapThresholdPixels / pixelsPerSecond;
        TimelineMarker? bestMarker = null;
        var bestDist = thresholdSeconds;

        for (var i = 0; i < markers.Count; i++)
        {
            var m = markers[i];
            if (!string.IsNullOrWhiteSpace(excludeMarkerId) &&
                string.Equals(m.MarkerId, excludeMarkerId, StringComparison.Ordinal))
            {
                continue;
            }

            var dist = MathF.Abs(clamped - m.TimeSeconds);
            if (dist <= bestDist)
            {
                bestDist = dist;
                bestMarker = m;
            }
        }

        return bestMarker is not null
            ? new TimelineMarkerSnapResult(bestMarker.TimeSeconds, bestMarker, DidSnap: true)
            : new TimelineMarkerSnapResult(clamped, null, DidSnap: false);
    }

    /// <summary>
    /// Snaps a movable clip/span with duration <paramref name="durationSeconds"/> by checking both its
    /// start edge and end edge against timeline markers, choosing whichever edge is closer within threshold.
    /// </summary>
    public static TimelineMarkerSnapResult SnapSpanStart(
        float candidateStartSeconds,
        float durationSeconds,
        IReadOnlyList<TimelineMarker>? markers,
        float pixelsPerSecond,
        float snapThresholdPixels = DefaultSnapThresholdPixels)
    {
        var clampedStart = MathF.Max(0f, float.IsFinite(candidateStartSeconds) ? candidateStartSeconds : 0f);
        if (markers is null || markers.Count == 0 || pixelsPerSecond <= 0f || snapThresholdPixels <= 0f)
            return new TimelineMarkerSnapResult(clampedStart, null, DidSnap: false);

        var startSnap = SnapTime(clampedStart, markers, pixelsPerSecond, snapThresholdPixels);
        if (durationSeconds <= 0f)
            return startSnap;

        var candidateEnd = clampedStart + durationSeconds;
        var endSnap = SnapTime(candidateEnd, markers, pixelsPerSecond, snapThresholdPixels);

        if (startSnap.DidSnap && endSnap.DidSnap)
        {
            var startDist = MathF.Abs(clampedStart - startSnap.TimeSeconds);
            var endDist = MathF.Abs(candidateEnd - endSnap.TimeSeconds);
            if (endDist < startDist)
            {
                var adjustedStart = MathF.Max(0f, endSnap.TimeSeconds - durationSeconds);
                return new TimelineMarkerSnapResult(adjustedStart, endSnap.SnappedMarker, DidSnap: true);
            }

            return startSnap;
        }

        if (startSnap.DidSnap)
            return startSnap;

        if (endSnap.DidSnap)
        {
            var adjustedStart = MathF.Max(0f, endSnap.TimeSeconds - durationSeconds);
            return new TimelineMarkerSnapResult(adjustedStart, endSnap.SnappedMarker, DidSnap: true);
        }

        return new TimelineMarkerSnapResult(clampedStart, null, DidSnap: false);
    }

    /// <summary>
    /// Finds the previous marker strictly earlier than <paramref name="currentTimeSeconds"/> (with small epsilon).
    /// </summary>
    public static TimelineMarker? FindPreviousMarker(IReadOnlyList<TimelineMarker>? markers, float currentTimeSeconds)
    {
        if (markers is null || markers.Count == 0)
            return null;

        TimelineMarker? best = null;
        for (var i = 0; i < markers.Count; i++)
        {
            var m = markers[i];
            if (m.TimeSeconds < currentTimeSeconds - 0.015f)
            {
                if (best is null || m.TimeSeconds > best.TimeSeconds)
                    best = m;
            }
        }

        return best;
    }

    /// <summary>
    /// Finds the next marker strictly later than <paramref name="currentTimeSeconds"/> (with small epsilon).
    /// </summary>
    public static TimelineMarker? FindNextMarker(IReadOnlyList<TimelineMarker>? markers, float currentTimeSeconds)
    {
        if (markers is null || markers.Count == 0)
            return null;

        TimelineMarker? best = null;
        for (var i = 0; i < markers.Count; i++)
        {
            var m = markers[i];
            if (m.TimeSeconds > currentTimeSeconds + 0.015f)
            {
                if (best is null || m.TimeSeconds < best.TimeSeconds)
                    best = m;
            }
        }

        return best;
    }
}
