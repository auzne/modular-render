using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Animations;

/// <summary>
/// Declares a named role in a multi-character synchronized animation (e.g., <c>leader</c>/<c>follower</c>
/// for hand holding, handshakes, or partner gestures) with per-role clip, relative spatial offset, and
/// optional Contact IK bone for compensating height differences between actors.
/// </summary>
public sealed record SyncParticipantDefinition
{
    [JsonPropertyName("role")]
    public required string Role { get; init; }

    [JsonPropertyName("clip")]
    public required AnimationClipRef Clip { get; init; }

    [JsonPropertyName("relative_offset")]
    public SceneVec3 RelativeOffset { get; init; } = SceneVec3.Zero;

    [JsonPropertyName("relative_yaw_degrees")]
    public float RelativeYawDegrees { get; init; }

    [JsonPropertyName("contact_bone")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public HumanoidBone? ContactBone { get; init; }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Role))
            errors.Add("participants[].role must not be empty.");
        if (Clip is null || string.IsNullOrWhiteSpace(Clip.File) || string.IsNullOrWhiteSpace(Clip.Clip))
            errors.Add($"participants['{Role}'].clip must specify non-empty file and clip names.");
        if (!float.IsFinite(RelativeYawDegrees))
            errors.Add($"participants['{Role}'].relative_yaw_degrees must be finite.");
        return errors;
    }
}
