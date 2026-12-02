using System.Text.Json.Serialization;

namespace ModularRender.Core.Animations;

/// <summary>
/// Reference to an animation clip stored inside an asset file (e.g., glTF 2.0 .glb).
/// </summary>
public sealed record AnimationClipRef(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("clip")] string Clip
);
