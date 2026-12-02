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

    [JsonPropertyName("display_name")]
    public string? DisplayName { get; init; }

    /// <summary>
    /// Composite identifier within a pack: "&lt;group_id&gt;:&lt;animation_id&gt;".
    /// </summary>
    [JsonPropertyName("id")]
    public string Id => $"{GroupId}:{AnimationId}";

    /// <summary>
    /// Human-readable label for UI nodes; falls back to <see cref="AnimationId"/>.
    /// </summary>
    [JsonIgnore]
    public string EffectiveDisplayName => string.IsNullOrWhiteSpace(DisplayName) ? AnimationId : DisplayName;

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

    [JsonPropertyName("tags")]
    public IReadOnlyList<string> Tags { get; init; } = [];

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

    /// <summary>
    /// Validates structural invariants of this modular animation definition.
    /// Returns a list of human-readable error messages (empty if valid).
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (SchemaVersion < 1)
            errors.Add("schema_version must be >= 1.");

        ValidateIdentifier(GroupId, "group_id", errors);
        ValidateIdentifier(AnimationId, "animation_id", errors);

        if (Main is null || string.IsNullOrWhiteSpace(Main.File) || string.IsNullOrWhiteSpace(Main.Clip))
            errors.Add("main clip must specify non-empty file and clip names.");

        if (Enter is not null && (string.IsNullOrWhiteSpace(Enter.File) || string.IsNullOrWhiteSpace(Enter.Clip)))
            errors.Add("enter clip, when provided, must specify non-empty file and clip names.");

        if (Exit is not null && (string.IsNullOrWhiteSpace(Exit.File) || string.IsNullOrWhiteSpace(Exit.Clip)))
            errors.Add("exit clip, when provided, must specify non-empty file and clip names.");

        if (DefaultBlendSeconds < 0f || float.IsNaN(DefaultBlendSeconds) || float.IsInfinity(DefaultBlendSeconds))
            errors.Add("default_blend_seconds must be a finite value >= 0.");

        if (NeutralPoints is null || NeutralPoints.Count == 0)
        {
            errors.Add("neutral_points must contain at least one normalized point in [0.0, 1.0].");
        }
        else
        {
            var seen = new HashSet<float>();
            foreach (var point in NeutralPoints)
            {
                if (float.IsNaN(point) || point < 0f || point > 1f)
                    errors.Add($"neutral_points contains out-of-range value: {point} (expected [0.0, 1.0]).");
                else if (!seen.Add(point))
                    errors.Add($"neutral_points contains duplicate value: {point}.");
            }
        }

        return errors;
    }

    private static void ValidateIdentifier(string? value, string fieldName, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{fieldName} must not be empty.");
            return;
        }

        if (value.Contains(':') || value.Contains('/') || value.Contains('\\') || value.Any(char.IsWhiteSpace))
            errors.Add($"{fieldName} ('{value}') must not contain ':', '/', '\\\\', or whitespace.");
    }
}
