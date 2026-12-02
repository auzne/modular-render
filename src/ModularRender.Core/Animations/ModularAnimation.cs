using System.Text.Json.Serialization;

namespace ModularRender.Core.Animations;

/// <summary>
/// Engine-agnostic definition of a modular animation unit.
/// </summary>
public sealed record ModularAnimation
{
    public const int CurrentSchemaVersion = 1;

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("group_id")]
    public required string GroupId { get; init; }

    [JsonPropertyName("animation_id")]
    public required string AnimationId { get; init; }

    /// <summary>
    /// Composite unique identifier: "&lt;group_id&gt;:&lt;animation_id&gt;".
    /// </summary>
    [JsonPropertyName("id")]
    public string Id => $"{GroupId}:{AnimationId}";

    [JsonPropertyName("loop")]
    public bool Loop { get; init; } = true;

    [JsonPropertyName("motion_mode")]
    public MotionMode MotionMode { get; init; } = MotionMode.RootMotion;

    [JsonPropertyName("main")]
    public required AnimationClipRef Main { get; init; }

    [JsonPropertyName("enter")]
    public AnimationClipRef? Enter { get; init; }

    [JsonPropertyName("exit")]
    public AnimationClipRef? Exit { get; init; }

    /// <summary>
    /// Normalized timestamps in [0.0, 1.0] within <see cref="Main"/> that serve as
    /// optimal intra-group switch points. Can be overridden per node in a scene graph.
    /// </summary>
    [JsonPropertyName("neutral_points")]
    public IReadOnlyList<float> NeutralPoints { get; init; } = [0.0f];

    [JsonPropertyName("default_blend_seconds")]
    public float DefaultBlendSeconds { get; init; } = 0.15f;

    [JsonPropertyName("parent_groups")]
    public IReadOnlyList<string> ParentGroups { get; init; } = [];

    [JsonPropertyName("entry_stance")]
    public string? EntryStance { get; init; }

    [JsonPropertyName("exit_stance")]
    public string? ExitStance { get; init; }

    /// <summary>
    /// Returns <see cref="ExitStance"/> if explicitly specified; otherwise falls back to <see cref="EntryStance"/>.
    /// </summary>
    [JsonIgnore]
    public string? EffectiveExitStance => string.IsNullOrWhiteSpace(ExitStance) ? EntryStance : ExitStance;

    /// <summary>
    /// True if exiting this animation should reverse <see cref="Enter"/> because no explicit <see cref="Exit"/> clip is provided.
    /// </summary>
    [JsonIgnore]
    public bool UsesReversedEnterForExit => Exit is null && Enter is not null;
}
