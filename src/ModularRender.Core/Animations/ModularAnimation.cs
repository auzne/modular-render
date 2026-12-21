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

    private bool? _loop;
    private MotionMode? _motionMode;
    private BodyPartMask? _affectedBodyParts;
    private IReadOnlyList<float>? _neutralPoints;
    private float? _defaultBlendSeconds;
    private IReadOnlyList<string>? _parentGroups;
    private IReadOnlyList<string>? _compatibleBodyTypes;
    private IReadOnlyList<AnimationClipOverride>? _clipOverrides;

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
    /// Optional base animation reference (<c>&lt;group_id&gt;:&lt;animation_id&gt;</c> within the same pack,
    /// or pack-qualified <c>&lt;pack_id&gt;/&lt;group_id&gt;:&lt;animation_id&gt;</c> across packs).
    /// Omitted fields inherit from the resolved base animation; <see cref="ClipOverrides"/> layer selective
    /// body-part clips on top of the inherited animation.
    /// </summary>
    [JsonPropertyName("inherits_from")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InheritsFrom { get; init; }

    /// <summary>
    /// True when this animation declares <see cref="InheritsFrom"/>.
    /// </summary>
    [JsonIgnore]
    public bool HasBaseAnimation => !string.IsNullOrWhiteSpace(InheritsFrom);

    /// <summary>
    /// Ordered ancestor IDs (immediate parent first, root ancestor last) populated by
    /// <see cref="AnimationInheritanceResolver"/> during resolution. Empty for standalone animations.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> ResolvedInheritanceChain { get; init; } = [];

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

    [JsonIgnore]
    public bool HasExplicitLoop => _loop.HasValue;

    [JsonPropertyName("loop")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LoopOverride
    {
        get => HasBaseAnimation ? _loop : (_loop ?? true);
        init => _loop = value;
    }

    [JsonIgnore]
    public bool Loop
    {
        get => _loop ?? true;
        init => _loop = value;
    }

    [JsonIgnore]
    public bool HasExplicitMotionMode => _motionMode.HasValue;

    [JsonPropertyName("motion_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MotionMode? MotionModeOverride
    {
        get => HasBaseAnimation ? _motionMode : (_motionMode ?? MotionMode.RootMotion);
        init => _motionMode = value;
    }

    [JsonIgnore]
    public MotionMode MotionMode
    {
        get => _motionMode ?? MotionMode.RootMotion;
        init => _motionMode = value;
    }

    [JsonIgnore]
    public bool HasExplicitAffectedBodyParts => _affectedBodyParts.HasValue;

    [JsonPropertyName("affected_body_parts")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BodyPartMask? AffectedBodyPartsOverride
    {
        get => HasBaseAnimation ? _affectedBodyParts : (_affectedBodyParts ?? BodyPartMask.FullBody);
        init => _affectedBodyParts = value;
    }

    /// <summary>
    /// Anatomical body parts controlled by this animation. Defaults to <see cref="BodyPartMask.FullBody"/>
    /// when omitted on standalone animations, or inherits from the base animation when <see cref="InheritsFrom"/> is set.
    /// </summary>
    [JsonIgnore]
    public BodyPartMask AffectedBodyParts
    {
        get => _affectedBodyParts ?? BodyPartMask.FullBody;
        init => _affectedBodyParts = value;
    }

    [JsonPropertyName("main")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnimationClipRef? Main { get; init; }

    [JsonPropertyName("enter")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnimationClipRef? Enter { get; init; }

    [JsonPropertyName("exit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnimationClipRef? Exit { get; init; }

    [JsonIgnore]
    public bool HasExplicitNeutralPoints => _neutralPoints is not null;

    [JsonPropertyName("neutral_points")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<float>? NeutralPointsOverride
    {
        get => HasBaseAnimation ? _neutralPoints : (_neutralPoints ?? [0.0f]);
        init => _neutralPoints = value;
    }

    /// <summary>
    /// Normalized timestamps in [0.0, 1.0] within <see cref="Main"/> that serve as
    /// optimal intra-group switch points. Can be overridden per node in a scene graph.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<float> NeutralPoints
    {
        get => _neutralPoints ?? [0.0f];
        init => _neutralPoints = value;
    }

    [JsonIgnore]
    public bool HasExplicitDefaultBlendSeconds => _defaultBlendSeconds.HasValue;

    [JsonPropertyName("default_blend_seconds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? DefaultBlendSecondsOverride
    {
        get => HasBaseAnimation ? _defaultBlendSeconds : (_defaultBlendSeconds ?? 0.15f);
        init => _defaultBlendSeconds = value;
    }

    [JsonIgnore]
    public float DefaultBlendSeconds
    {
        get => _defaultBlendSeconds ?? 0.15f;
        init => _defaultBlendSeconds = value;
    }

    [JsonIgnore]
    public bool HasExplicitParentGroups => _parentGroups is not null;

    [JsonPropertyName("parent_groups")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? ParentGroupsOverride
    {
        get => HasBaseAnimation ? _parentGroups : (_parentGroups ?? []);
        init => _parentGroups = value;
    }

    [JsonIgnore]
    public IReadOnlyList<string> ParentGroups
    {
        get => _parentGroups ?? [];
        init => _parentGroups = value;
    }

    [JsonPropertyName("entry_stance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EntryStance { get; init; }

    [JsonPropertyName("exit_stance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExitStance { get; init; }

    [JsonPropertyName("tags")]
    public IReadOnlyList<string> Tags { get; init; } = [];

    [JsonIgnore]
    public bool HasExplicitCompatibleBodyTypes => _compatibleBodyTypes is not null;

    [JsonPropertyName("compatible_body_types")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? CompatibleBodyTypesOverride
    {
        get => HasBaseAnimation ? _compatibleBodyTypes : (_compatibleBodyTypes ?? []);
        init => _compatibleBodyTypes = value;
    }

    /// <summary>
    /// Optional advisory list of compatible character body types / races (e.g., <c>["humanoid"]</c>,
    /// <c>["bird"]</c>, <c>["dog"]</c>). Empty means compatible with any character; mismatches emit
    /// non-blocking suggestions only.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> CompatibleBodyTypes
    {
        get => _compatibleBodyTypes ?? [];
        init => _compatibleBodyTypes = value;
    }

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
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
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
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? RootVelocityMetersPerSecond { get; init; }

    /// <summary>
    /// Optional selective body-part clip overrides layered on top of this animation's base clip
    /// (commonly used with <see cref="InheritsFrom"/> to replace e.g. arm/hand or head motion while
    /// inheriting the base walk/idle locomotion).
    /// </summary>
    [JsonPropertyName("clip_overrides")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AnimationClipOverride>? ClipOverridesJson
    {
        get => _clipOverrides is { Count: > 0 } ? _clipOverrides : null;
        init => _clipOverrides = value;
    }

    [JsonIgnore]
    public IReadOnlyList<AnimationClipOverride> ClipOverrides
    {
        get => _clipOverrides ?? [];
        init => _clipOverrides = value;
    }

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

        if (InheritsFrom is not null)
        {
            if (!AnimationInheritanceResolver.TryParseReference(InheritsFrom, out _, out _, out _, out var refError))
            {
                errors.Add(refError!);
            }
            else
            {
                var targetId = AnimationInheritanceResolver.ResolveTargetId(this);
                if (string.Equals(targetId, Id, StringComparison.Ordinal))
                    errors.Add($"inherits_from ('{InheritsFrom}') cannot reference the animation itself ('{Id}').");
            }
        }

        ValidateClipRef(Main, "main", required: !HasBaseAnimation, errors);
        ValidateClipRef(Enter, "enter", required: false, errors);
        ValidateClipRef(Exit, "exit", required: false, errors);

        if (!HasBaseAnimation || HasExplicitDefaultBlendSeconds)
        {
            if (DefaultBlendSeconds < 0f || !float.IsFinite(DefaultBlendSeconds))
                errors.Add("default_blend_seconds must be a finite value >= 0.");
        }

        if (RootVelocityMetersPerSecond is float rootVel && (!float.IsFinite(rootVel) || rootVel < 0f))
            errors.Add("root_velocity_mps must be a finite value >= 0 when specified.");

        if (!HasBaseAnimation || HasExplicitAffectedBodyParts)
        {
            if (!BodyPartMaskUtility.IsValidMask(AffectedBodyParts) || AffectedBodyParts == BodyPartMask.None)
                errors.Add("affected_body_parts must specify at least one valid body-part flag.");
        }

        if (!HasBaseAnimation || HasExplicitNeutralPoints)
        {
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

        if (ClipOverrides is { Count: > 0 })
        {
            for (var i = 0; i < ClipOverrides.Count; i++)
            {
                var ov = ClipOverrides[i];
                if (ov is null)
                {
                    errors.Add($"clip_overrides[{i}] must not be null.");
                    continue;
                }

                foreach (var ovErr in ov.Validate())
                    errors.Add($"clip_overrides[{i}]: {ovErr}");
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

        if (clipRef.TrimStartSeconds is float trimStart && (!float.IsFinite(trimStart) || trimStart < 0f))
            errors.Add($"{fieldName} clip trim_start_seconds must be a finite value >= 0 when specified.");

        if (clipRef.TrimEndSeconds is float trimEnd)
        {
            if (!float.IsFinite(trimEnd) || trimEnd <= 0f)
                errors.Add($"{fieldName} clip trim_end_seconds must be a finite value > 0 when specified.");
            else if (trimEnd <= clipRef.EffectiveTrimStartSeconds)
                errors.Add($"{fieldName} clip trim_end_seconds ({trimEnd}) must be greater than trim_start_seconds ({clipRef.EffectiveTrimStartSeconds}).");
        }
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
