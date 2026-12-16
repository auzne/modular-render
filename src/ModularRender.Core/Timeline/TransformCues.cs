using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Identifies which scene object family owns a <see cref="SceneTransformCue"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SceneTransformCueTargetKind
{
    Character,
    Prop,
    Scenery,
    Light
}

/// <summary>
/// Instantaneous world-transform cue placed on the Timeline at <see cref="StartTime"/>.
/// Holds independent optional Move (<see cref="Position"/>), Rotate (<see cref="YawDegrees"/>),
/// and Scale (<see cref="Scale"/>) channels so multiple edits at the same timestamp merge cleanly
/// into one item while preserving untouched channels (for example, rotating a character mid-walk
/// without resetting their accumulated root-motion position).
/// </summary>
public sealed record SceneTransformCue
{
    /// <summary>
    /// Time proximity threshold (in seconds) within which edits at the same playhead position
    /// merge into a single existing <see cref="SceneTransformCue"/>.
    /// </summary>
    public const float MergeWindowSeconds = 0.05f;

    [JsonPropertyName("cue_id")]
    public required string CueId { get; init; }

    [JsonPropertyName("start_time")]
    public float StartTime { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("position")]
    public SceneVec3? Position { get; init; }

    [JsonPropertyName("pitch_degrees")]
    public float? PitchDegrees { get; init; }

    [JsonPropertyName("yaw_degrees")]
    public float? YawDegrees { get; init; }

    [JsonPropertyName("roll_degrees")]
    public float? RollDegrees { get; init; }

    [JsonPropertyName("scale")]
    public float? Scale { get; init; }

    [JsonIgnore]
    public bool HasMove => Position.HasValue;

    [JsonIgnore]
    public bool HasRotate => PitchDegrees.HasValue || YawDegrees.HasValue || RollDegrees.HasValue;

    [JsonIgnore]
    public bool HasScale => Scale.HasValue;

    [JsonIgnore]
    public bool HasAnyChannel => HasMove || HasRotate || HasScale;

    /// <summary>
    /// Compact type badge describing which transform channels this cue modifies
    /// (<c>Move</c>, <c>Rot</c>, <c>Scale</c>, or merged combinations like <c>M+R</c> / <c>M+R+S</c>).
    /// </summary>
    [JsonIgnore]
    public string TypeBadge
    {
        get
        {
            var count = (HasMove ? 1 : 0) + (HasRotate ? 1 : 0) + (HasScale ? 1 : 0);
            if (count == 0)
                return "Transform";
            if (count == 1)
                return HasMove ? "Move" : HasRotate ? "Rot" : "Scale";

            var parts = new List<string>(3);
            if (HasMove) parts.Add("M");
            if (HasRotate) parts.Add("R");
            if (HasScale) parts.Add("S");
            return string.Join("+", parts);
        }
    }

    [JsonIgnore]
    public string EffectiveLabel => string.IsNullOrWhiteSpace(Label) ? TypeBadge : Label!.Trim();

    public IReadOnlyList<string> Validate(string ownerLabel)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(CueId))
            errors.Add($"{ownerLabel} transform cue_id must not be empty.");
        if (!float.IsFinite(StartTime) || StartTime < 0f)
            errors.Add($"{ownerLabel} transform cue '{CueId}' start_time must be >= 0.");
        if (PitchDegrees is float pitch && !float.IsFinite(pitch))
            errors.Add($"{ownerLabel} transform cue '{CueId}' pitch_degrees must be finite.");
        if (YawDegrees is float yaw && !float.IsFinite(yaw))
            errors.Add($"{ownerLabel} transform cue '{CueId}' yaw_degrees must be finite.");
        if (RollDegrees is float roll && !float.IsFinite(roll))
            errors.Add($"{ownerLabel} transform cue '{CueId}' roll_degrees must be finite.");
        if (Scale is float scale && (!float.IsFinite(scale) || scale <= 0f))
            errors.Add($"{ownerLabel} transform cue '{CueId}' scale must be > 0.");
        return errors;
    }
}

/// <summary>
/// Pure-C# deterministic evaluator and merge/update utilities for <see cref="SceneTransformCue"/> lists.
/// </summary>
public static class TransformCueEvaluator
{
    /// <summary>
    /// Quantizes a playhead timestamp downward to 0.01s precision so a cue keyed at an arbitrary
    /// paused frame timestamp (e.g. <c>1.236s</c> -> <c>1.23s</c>) is never placed in the future
    /// relative to the current playhead.
    /// </summary>
    public static float NormalizeCueTime(float timeSeconds)
    {
        if (!float.IsFinite(timeSeconds) || timeSeconds <= 0f)
            return 0f;

        return MathF.Floor((timeSeconds * 100f) + 1e-4f) / 100f;
    }

    public static SceneTransform EvaluateStaticTransform(
        SceneTransform baseTransform,
        IReadOnlyList<SceneTransformCue>? cues,
        float sceneTimeSeconds)
    {
        var pos = baseTransform.Position;
        var pitch = baseTransform.PitchDegrees;
        var yaw = baseTransform.YawDegrees;
        var roll = baseTransform.RollDegrees;
        var scale = float.IsFinite(baseTransform.Scale) && baseTransform.Scale > 0f ? baseTransform.Scale : 1f;

        if (cues is null || cues.Count == 0)
            return new SceneTransform(pos, yaw, scale, pitch, roll);

        var ordered = OrderCues(cues);
        for (var i = 0; i < ordered.Count; i++)
        {
            var cue = ordered[i];
            if (cue.StartTime > sceneTimeSeconds + 1e-5f)
                break;

            if (cue.Position is SceneVec3 p)
                pos = p;
            if (cue.PitchDegrees is float px && float.IsFinite(px))
                pitch = px;
            if (cue.YawDegrees is float y && float.IsFinite(y))
                yaw = y;
            if (cue.RollDegrees is float rz && float.IsFinite(rz))
                roll = rz;
            if (cue.Scale is float s && float.IsFinite(s) && s > 0f)
                scale = s;
        }

        return new SceneTransform(pos, yaw, scale, pitch, roll);
    }

    public static IReadOnlyList<SceneTransformCue> OrderCues(IReadOnlyList<SceneTransformCue>? cues)
    {
        if (cues is null || cues.Count == 0)
            return [];

        if (cues.Count == 1)
            return cues;

        return cues
            .OrderBy(c => c.StartTime)
            .ThenBy(c => c.CueId, StringComparer.Ordinal)
            .ToArray();
    }

    public static SceneTransformCue? FindNearbyCue(
        IReadOnlyList<SceneTransformCue>? cues,
        float timeSeconds,
        float mergeWindowSeconds = SceneTransformCue.MergeWindowSeconds)
    {
        if (cues is null || cues.Count == 0)
            return null;

        SceneTransformCue? best = null;
        var bestDist = float.MaxValue;
        for (var i = 0; i < cues.Count; i++)
        {
            var dist = MathF.Abs(cues[i].StartTime - timeSeconds);
            if (dist <= mergeWindowSeconds + 1e-5f && dist < bestDist)
            {
                bestDist = dist;
                best = cues[i];
            }
        }

        return best;
    }

    /// <summary>
    /// Adds a new <see cref="SceneTransformCue"/> at <paramref name="timeSeconds"/>, or merges the supplied
    /// non-null channels into an existing cue within <see cref="SceneTransformCue.MergeWindowSeconds"/>.
    /// </summary>
    public static (IReadOnlyList<SceneTransformCue> UpdatedList, SceneTransformCue ResultingCue) UpsertMergedCue(
        IReadOnlyList<SceneTransformCue>? existing,
        float timeSeconds,
        SceneVec3? position,
        float? yawDegrees,
        float? scale,
        Func<string>? cueIdFactory = null,
        string? explicitLabel = null,
        float? pitchDegrees = null,
        float? rollDegrees = null)
    {
        var list = existing is { Count: > 0 } ? existing.ToList() : [];
        var clampedTime = NormalizeCueTime(timeSeconds);
        var nearby = FindNearbyCue(list, clampedTime);

        SceneTransformCue resultCue;
        if (nearby is not null)
        {
            var idx = list.FindIndex(c => string.Equals(c.CueId, nearby.CueId, StringComparison.Ordinal));
            resultCue = nearby with
            {
                StartTime = MathF.Min(nearby.StartTime, clampedTime),
                Label = explicitLabel ?? nearby.Label,
                Position = position ?? nearby.Position,
                PitchDegrees = pitchDegrees ?? nearby.PitchDegrees,
                YawDegrees = yawDegrees ?? nearby.YawDegrees,
                RollDegrees = rollDegrees ?? nearby.RollDegrees,
                Scale = scale ?? nearby.Scale
            };
            list[idx] = resultCue;
        }
        else
        {
            var id = cueIdFactory?.Invoke() ?? AllocateCueId(list);
            resultCue = new SceneTransformCue
            {
                CueId = id,
                StartTime = clampedTime,
                Label = explicitLabel,
                Position = position,
                PitchDegrees = pitchDegrees,
                YawDegrees = yawDegrees,
                RollDegrees = rollDegrees,
                Scale = scale
            };
            list.Add(resultCue);
        }

        var sorted = OrderCues(list);
        return (sorted, resultCue);
    }

    public static IReadOnlyList<SceneTransformCue> UpdateCue(
        IReadOnlyList<SceneTransformCue>? existing,
        SceneTransformCue updatedCue)
    {
        ArgumentNullException.ThrowIfNull(updatedCue);
        var list = existing is { Count: > 0 } ? existing.ToList() : [];
        var idx = list.FindIndex(c => string.Equals(c.CueId, updatedCue.CueId, StringComparison.Ordinal));
        if (idx >= 0)
            list[idx] = updatedCue;
        else
            list.Add(updatedCue);

        return OrderCues(list);
    }

    public static IReadOnlyList<SceneTransformCue> RemoveCue(
        IReadOnlyList<SceneTransformCue>? existing,
        string cueId)
    {
        if (existing is null || existing.Count == 0 || string.IsNullOrWhiteSpace(cueId))
            return existing ?? [];

        return existing.Where(c => !string.Equals(c.CueId, cueId, StringComparison.Ordinal)).ToArray();
    }

    public static string AllocateCueId(IReadOnlyList<SceneTransformCue>? existing)
    {
        var n = (existing?.Count ?? 0) + 1;
        while (existing is not null && existing.Any(c => string.Equals(c.CueId, $"tcue_{n}", StringComparison.Ordinal)))
            n++;
        return $"tcue_{n}";
    }

    public static string ComputeFingerprint(IReadOnlyList<SceneTransformCue>? cues)
    {
        if (cues is null || cues.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var cue in OrderCues(cues))
        {
            sb.Append(cue.StartTime.ToString("F3", CultureInfo.InvariantCulture)).Append(':');
            if (cue.Position is SceneVec3 p)
                sb.Append('P').Append(p.X.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Y.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Z.ToString("F3", CultureInfo.InvariantCulture));
            if (cue.PitchDegrees is float px)
                sb.Append("Rx").Append(px.ToString("F2", CultureInfo.InvariantCulture));
            if (cue.YawDegrees is float y)
                sb.Append('R').Append(y.ToString("F2", CultureInfo.InvariantCulture));
            if (cue.RollDegrees is float rz)
                sb.Append("Rz").Append(rz.ToString("F2", CultureInfo.InvariantCulture));
            if (cue.Scale is float s)
                sb.Append('S').Append(s.ToString("F4", CultureInfo.InvariantCulture));
            sb.Append(';');
        }

        return sb.ToString();
    }
}
