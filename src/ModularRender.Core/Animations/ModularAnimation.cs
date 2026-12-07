using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Animations;

/// <summary>
/// Engine-agnostic definition of a modular animation unit.
/// Unique identity is pack-qualified (&lt;pack_id&gt;/&lt;group_id&gt;:&lt;animation_id&gt;) while
/// <see cref="GroupId"/> participates in shared global groups across packs.
/// </summary>
public sealed record ModularAnimation
{
    public const int CurrentSchemaVersion = 1;
    public const string AnyStance = "any";

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="stance"/> names a concrete posture
    /// (e.g., <c>standing</c>, <c>sitting</c>, <c>laying</c>) rather than empty or <c>any</c>.
    /// </summary>
    public static bool IsConcreteStance(string? stance)
    {
        return !string.IsNullOrWhiteSpace(stance) &&
               !string.Equals(stance.Trim(), AnyStance, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns <see langword="true"/> when both stances are concrete and refer to different postures.
    /// </summary>
    public static bool AreStancesConflicting(string? sourceStance, string? targetStance)
    {
        return IsConcreteStance(sourceStance) &&
               IsConcreteStance(targetStance) &&
               !string.Equals(sourceStance!.Trim(), targetStance!.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("pack_id")]
    public string? PackId { get; init; }

    [JsonPropertyName("group_id")]
    public required string GroupId { get; init; }

    [JsonPropertyName("animation_id")]
    public required string AnimationId { get; init; }

    [JsonPropertyName("display_name")]
    public string? DisplayName { get; init; }

    /// <summary>
    /// Local identifier within a pack: "&lt;group_id&gt;:&lt;animation_id&gt;".
    /// </summary>
    [JsonIgnore]
    public string LocalId => $"{GroupId}:{AnimationId}";

    /// <summary>
    /// Pack-qualified unique identifier ("&lt;pack_id&gt;/&lt;group_id&gt;:&lt;animation_id&gt;") when <see cref="PackId"/> is set;
    /// otherwise falls back to <see cref="LocalId"/>.
    /// </summary>
    [JsonPropertyName("id")]
    public string Id => string.IsNullOrWhiteSpace(PackId) ? LocalId : $"{PackId}/{LocalId}";

    /// <summary>
    /// Human-readable label for UI nodes; falls back to <see cref="AnimationId"/>.
    /// </summary>
    [JsonIgnore]
    public string EffectiveDisplayName => string.IsNullOrWhiteSpace(DisplayName) ? AnimationId : DisplayName;

    [JsonPropertyName("loop")]
    public bool Loop { get; init; } = true;

    [JsonPropertyName("motion_mode")]
    public MotionMode MotionMode { get; init; } = MotionMode.RootMotion;

    /// <summary>
    /// Anatomical body parts controlled by this animation. Defaults to <see cref="BodyPartMask.FullBody"/>
    /// when omitted in JSON for full backward compatibility.
    /// </summary>
    [JsonPropertyName("affected_body_parts")]
    public BodyPartMask AffectedBodyParts { get; init; } = BodyPartMask.FullBody;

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
    /// Optional advisory list of compatible character body types / races (e.g., <c>["humanoid"]</c>,
    /// <c>["bird"]</c>, <c>["dog"]</c>). Empty means compatible with any character; mismatches emit
    /// non-blocking suggestions only.
    /// </summary>
    [JsonPropertyName("compatible_body_types")]
    public IReadOnlyList<string> CompatibleBodyTypes { get; init; } = [];

    /// <summary>
    /// Optional creator-defined typed custom parameter schemas (<c>float</c>, <c>bool</c>, <c>enum</c>)
    /// for driving blend spaces, procedural posture tweaks, or blendshapes without scripting.
    /// </summary>
    [JsonPropertyName("parameters")]
    public IReadOnlyList<AnimationParameterDefinition> Parameters { get; init; } = [];

    /// <summary>
    /// Optional multi-character synchronized animation roles (e.g., hand holding, handshake, partner walk)
    /// specifying per-role clips, relative spatial offsets, and optional Contact IK hand/contact bones.
    /// </summary>
    [JsonPropertyName("participants")]
    public IReadOnlyList<SyncParticipantDefinition>? Participants { get; init; }

    /// <summary>
    /// True when this animation declares two or more synchronized character participants.
    /// </summary>
    [JsonIgnore]
    public bool IsMultiCharacterSync => Participants is { Count: >= 2 };

    /// <summary>
    /// Optional forward root velocity hint (meters/second) at 1.0x speed for deterministic root-motion
    /// preview or synthesized displacement when clips are authored in-place.
    /// </summary>
    [JsonPropertyName("root_velocity_mps")]
    public float? RootVelocityMetersPerSecond { get; init; }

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

        if (PackId is not null)
            ValidateIdentifier(PackId, "pack_id", errors);

        ValidateIdentifier(GroupId, "group_id", errors);
        ValidateIdentifier(AnimationId, "animation_id", errors);

        ValidateClipRef(Main, "main", required: true, errors);
        ValidateClipRef(Enter, "enter", required: false, errors);
        ValidateClipRef(Exit, "exit", required: false, errors);

        if (DefaultBlendSeconds < 0f || !float.IsFinite(DefaultBlendSeconds))
            errors.Add("default_blend_seconds must be a finite value >= 0.");

        if (RootVelocityMetersPerSecond is float rootVel && (!float.IsFinite(rootVel) || rootVel < 0f))
            errors.Add("root_velocity_mps must be a finite value >= 0 when specified.");

        if (!BodyPartMaskUtility.IsValidMask(AffectedBodyParts) || AffectedBodyParts == BodyPartMask.None)
            errors.Add("affected_body_parts must specify at least one valid body-part flag.");

        if (NeutralPoints is null || NeutralPoints.Count == 0)
        {
            errors.Add("neutral_points must contain at least one normalized point in [0.0, 1.0].");
        }
        else
        {
            var seen = new HashSet<float>();
            foreach (var point in NeutralPoints)
            {
                if (!float.IsFinite(point) || point < 0f || point > 1f)
                    errors.Add($"neutral_points contains out-of-range value: {point} (expected [0.0, 1.0]).");
                else if (!seen.Add(point))
                    errors.Add($"neutral_points contains duplicate value: {point}.");
            }
        }

        if (Parameters is { Count: > 0 })
        {
            var seenParamNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var param in Parameters)
            {
                if (!string.IsNullOrWhiteSpace(param.Name) && !seenParamNames.Add(param.Name))
                    errors.Add($"parameters contains duplicate parameter name '{param.Name}'.");

                errors.AddRange(param.Validate());
            }
        }

        if (Participants is { Count: > 0 })
        {
            var seenRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var participant in Participants)
            {
                if (!string.IsNullOrWhiteSpace(participant.Role) && !seenRoles.Add(participant.Role))
                    errors.Add($"participants contains duplicate role '{participant.Role}'.");

                errors.AddRange(participant.Validate());
            }
        }

        return errors;
    }

    private static void ValidateClipRef(AnimationClipRef? clipRef, string fieldName, bool required, List<string> errors)
    {
        if (clipRef is null)
        {
            if (required)
                errors.Add($"{fieldName} clip must specify non-empty file and clip names.");
            return;
        }

        if (string.IsNullOrWhiteSpace(clipRef.File) || string.IsNullOrWhiteSpace(clipRef.Clip))
            errors.Add($"{fieldName} clip{(required ? "" : ", when provided,")} must specify non-empty file and clip names.");

        if (clipRef.DurationSeconds is float duration && (!float.IsFinite(duration) || duration <= 0f))
            errors.Add($"{fieldName} clip duration_seconds must be a finite value > 0 when specified.");
    }

    internal static void ValidateIdentifier(string? value, string fieldName, List<string> errors)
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
