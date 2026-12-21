using System;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Animations;

/// <summary>
/// Reference to an animation clip stored inside an asset file (e.g., glTF 2.0 .glb, .fbx, .vmd).
/// <see cref="DurationSeconds"/> is optionally cached in the pack manifest for instant engine-agnostic compilation,
/// with runtime fallback via <see cref="Abstractions.IClipMetadataProvider"/> when omitted.
/// <see cref="TrimStartSeconds"/> and <see cref="TrimEndSeconds"/> optionally slice a deterministic sub-range
/// <c>[trim_start_seconds, trim_end_seconds]</c> from the source clip without rewriting the binary asset.
/// <see cref="SourcePackId"/> is stamped during inheritance resolution so cross-pack inherited clips
/// resolve their asset file from the owning ancestor pack.
/// </summary>
public sealed record AnimationClipRef(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("clip")] string Clip,
    [property: JsonPropertyName("duration_seconds")] float? DurationSeconds = null,
    [property: JsonIgnore] string? SourcePackId = null,
    [property: JsonPropertyName("trim_start_seconds")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float? TrimStartSeconds = null,
    [property: JsonPropertyName("trim_end_seconds")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float? TrimEndSeconds = null
)
{
    [JsonIgnore]
    public float EffectiveTrimStartSeconds =>
        TrimStartSeconds is float s && float.IsFinite(s) && s > 0f ? s : 0f;

    [JsonIgnore]
    public bool HasTrimWindow =>
        (TrimStartSeconds is float s && float.IsFinite(s) && s > 1e-5f) ||
        (TrimEndSeconds is float e && float.IsFinite(e) && e > 0f);

    /// <summary>
    /// Computes the effective playable duration of this clip reference given an optional
    /// <paramref name="rawClipDurationSeconds"/> queried from the source asset.
    /// </summary>
    public float? ComputeEffectiveDuration(float? rawClipDurationSeconds)
    {
        var trimStart = EffectiveTrimStartSeconds;

        if (TrimEndSeconds is float trimEnd && float.IsFinite(trimEnd) && trimEnd > 0f)
        {
            var clampedEnd = rawClipDurationSeconds is float raw && float.IsFinite(raw) && raw > 0f
                ? MathF.Min(trimEnd, raw)
                : trimEnd;
            var span = clampedEnd - trimStart;
            if (span > 1e-4f)
                return span;
        }

        if (rawClipDurationSeconds is float fullRaw && float.IsFinite(fullRaw) && fullRaw > 0f)
        {
            var span = fullRaw - trimStart;
            if (span > 1e-4f)
                return span;
        }

        if (DurationSeconds is float cached && float.IsFinite(cached) && cached > 0f)
            return cached;

        return null;
    }
}
