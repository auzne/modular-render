using System.Text.Json.Serialization;

namespace ModularRender.Core.Animations;

/// <summary>
/// Defines how a modular animation moves the character in 3D space.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MotionMode
{
    [JsonStringEnumMemberName("root_motion")]
    RootMotion,

    [JsonStringEnumMemberName("in_place")]
    InPlace
}
