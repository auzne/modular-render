using System.Text.Json.Serialization;

namespace ModularRender.Core.Animations;

/// <summary>
/// Reference to an animation clip stored inside an asset file (e.g., glTF 2.0 .glb).
/// <see cref="DurationSeconds"/> is optionally cached in the pack manifest for instant engine-agnostic compilation,
/// with runtime fallback via <see cref="Abstractions.IClipMetadataProvider"/> when omitted.
/// <see cref="SourcePackId"/> is stamped during inheritance resolution so cross-pack inherited clips
/// resolve their asset file from the owning ancestor pack.
/// </summary>
public sealed record AnimationClipRef(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("clip")] string Clip,
    [property: JsonPropertyName("duration_seconds")] float? DurationSeconds = null,
    [property: JsonIgnore] string? SourcePackId = null
);
