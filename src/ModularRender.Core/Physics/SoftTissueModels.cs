using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json.Serialization;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Physics;

/// <summary>
/// Anatomical region simulated by <see cref="SoftTissueSolver"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SoftTissueRegion
{
    [JsonStringEnumMemberName("breasts")]
    Breasts,

    [JsonStringEnumMemberName("glutes")]
    Glutes,

    [JsonStringEnumMemberName("belly")]
    Belly,

    [JsonStringEnumMemberName("thighs")]
    Thighs,

    [JsonStringEnumMemberName("custom")]
    Custom
}

/// <summary>
/// Laterality side of a soft-tissue node or virtual anatomical zone.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SoftTissueSide
{
    [JsonStringEnumMemberName("center")]
    Center,

    [JsonStringEnumMemberName("left")]
    Left,

    [JsonStringEnumMemberName("right")]
    Right
}

/// <summary>
/// Controls how meshes without dedicated soft-tissue jiggle bones are simulated.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SoftTissueFallbackMode
{
    [JsonStringEnumMemberName("off")]
    Off,

    /// <summary>
    /// Automatically activates deterministic blendshape or vertex-displacement shader fallback
    /// for anatomical regions that have no discovered soft-tissue bones.
    /// </summary>
    [JsonStringEnumMemberName("auto")]
    Auto,

    /// <summary>
    /// Always runs the deterministic boneless blendshape / vertex-displacement shader fallback
    /// (in addition to any simulated bones).
    /// </summary>
    [JsonStringEnumMemberName("force")]
    Force
}

/// <summary>
/// Built-in 1-click anatomical tuning presets for <see cref="CharacterSoftTissueSettings"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SoftTissuePreset
{
    [JsonStringEnumMemberName("natural")]
    Natural,

    [JsonStringEnumMemberName("firm")]
    Firm,

    [JsonStringEnumMemberName("soft")]
    Soft,

    [JsonStringEnumMemberName("stylized")]
    Stylized,

    [JsonStringEnumMemberName("subtle")]
    Subtle
}

/// <summary>
/// Per-region tuning parameters for deterministic soft-tissue spring-mass dynamics.
/// </summary>
public sealed record SoftTissueRegionSettings
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Spring stiffness multiplier (<c>0.1..5.0</c>). Higher values tighten oscillation frequency and reduce displacement.
    /// </summary>
    [JsonPropertyName("stiffness")]
    public float Stiffness { get; init; } = 1.0f;

    /// <summary>
    /// Damping ratio multiplier (<c>0.05..3.0</c>). Lower values bounce longer; higher values settle quickly.
    /// </summary>
    [JsonPropertyName("damping")]
    public float Damping { get; init; } = 1.0f;

    /// <summary>
    /// Inertial response &amp; collision rebound multiplier (<c>0.0..2.5</c>).
    /// </summary>
    [JsonPropertyName("bounce")]
    public float Bounce { get; init; } = 1.0f;

    /// <summary>
    /// Gravity sag multiplier (<c>0.0..2.5</c>).
    /// </summary>
    [JsonPropertyName("gravity_sag")]
    public float GravitySag { get; init; } = 1.0f;

    /// <summary>
    /// Volume-preserving squash-and-stretch deformation intensity (<c>0.0..2.0</c>).
    /// </summary>
    [JsonPropertyName("squash_stretch")]
    public float SquashStretch { get; init; } = 0.65f;

    /// <summary>
    /// Maximum translational displacement in meters (<c>0.0..0.12</c>).
    /// </summary>
    [JsonPropertyName("max_translation_meters")]
    public float MaxTranslationMeters { get; init; } = 0.032f;

    /// <summary>
    /// Vertical half-angle of the elliptical angular limit cone in degrees (<c>0.0..45.0</c>).
    /// </summary>
    [JsonPropertyName("max_angle_degrees")]
    public float MaxAngleDegrees { get; init; } = 18.0f;

    public static SoftTissueRegionSettings DefaultForRegion(SoftTissueRegion region) => region switch
    {
        SoftTissueRegion.Breasts => new SoftTissueRegionSettings
        {
            Enabled = true,
            Stiffness = 1.0f,
            Damping = 0.85f,
            Bounce = 1.15f,
            GravitySag = 1.0f,
            SquashStretch = 0.70f,
            MaxTranslationMeters = 0.035f,
            MaxAngleDegrees = 20.0f
        },
        SoftTissueRegion.Glutes => new SoftTissueRegionSettings
        {
            Enabled = true,
            Stiffness = 1.35f,
            Damping = 1.10f,
            Bounce = 0.90f,
            GravitySag = 0.60f,
            SquashStretch = 0.65f,
            MaxTranslationMeters = 0.028f,
            MaxAngleDegrees = 14.0f
        },
        SoftTissueRegion.Belly => new SoftTissueRegionSettings
        {
            Enabled = true,
            Stiffness = 1.20f,
            Damping = 1.05f,
            Bounce = 0.85f,
            GravitySag = 0.75f,
            SquashStretch = 0.60f,
            MaxTranslationMeters = 0.026f,
            MaxAngleDegrees = 13.0f
        },
        SoftTissueRegion.Thighs => new SoftTissueRegionSettings
        {
            Enabled = true,
            Stiffness = 1.50f,
            Damping = 1.20f,
            Bounce = 0.75f,
            GravitySag = 0.45f,
            SquashStretch = 0.55f,
            MaxTranslationMeters = 0.022f,
            MaxAngleDegrees = 12.0f
        },
        _ => new SoftTissueRegionSettings
        {
            Enabled = true,
            Stiffness = 1.0f,
            Damping = 1.0f,
            Bounce = 1.0f,
            GravitySag = 0.75f,
            SquashStretch = 0.60f,
            MaxTranslationMeters = 0.030f,
            MaxAngleDegrees = 16.0f
        }
    };

    public IReadOnlyList<string> Validate(string characterTrackId, string regionName)
    {
        var errors = new List<string>();
        if (!float.IsFinite(Stiffness) || Stiffness < 0.1f || Stiffness > 5f)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.{regionName}.stiffness must be in [0.1, 5].");
        if (!float.IsFinite(Damping) || Damping < 0.05f || Damping > 3f)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.{regionName}.damping must be in [0.05, 3].");
        if (!float.IsFinite(Bounce) || Bounce < 0f || Bounce > 2.5f)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.{regionName}.bounce must be in [0, 2.5].");
        if (!float.IsFinite(GravitySag) || GravitySag < 0f || GravitySag > 2.5f)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.{regionName}.gravity_sag must be in [0, 2.5].");
        if (!float.IsFinite(SquashStretch) || SquashStretch < 0f || SquashStretch > 2f)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.{regionName}.squash_stretch must be in [0, 2].");
        if (!float.IsFinite(MaxTranslationMeters) || MaxTranslationMeters < 0f || MaxTranslationMeters > 0.12f)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.{regionName}.max_translation_meters must be in [0, 0.12].");
        if (!float.IsFinite(MaxAngleDegrees) || MaxAngleDegrees < 0f || MaxAngleDegrees > 45f)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.{regionName}.max_angle_degrees must be in [0, 45].");
        return errors;
    }

    public string ComputeFingerprint()
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0}:{1:F3},{2:F3},{3:F3},{4:F3},{5:F3},{6:F4},{7:F2}",
            Enabled ? 1 : 0,
            Stiffness,
            Damping,
            Bounce,
            GravitySag,
            SquashStretch,
            MaxTranslationMeters,
            MaxAngleDegrees);
    }
}

/// <summary>
/// Per-character deterministic soft-tissue / flesh physics configuration persisted on <see cref="CharacterTrack"/>.
/// </summary>
public sealed record CharacterSoftTissueSettings
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; }

    [JsonPropertyName("global_intensity")]
    public float GlobalIntensity { get; init; } = 1.0f;

    [JsonPropertyName("simulation_fps")]
    public int SimulationFps { get; init; } = 60;

    [JsonPropertyName("warmup_seconds")]
    public float WarmupSeconds { get; init; } = 0.25f;

    [JsonPropertyName("collide_with_self_arms")]
    public bool CollideWithSelfArms { get; init; } = true;

    [JsonPropertyName("collide_with_props")]
    public bool CollideWithProps { get; init; } = true;

    [JsonPropertyName("collide_with_other_characters")]
    public bool CollideWithOtherCharacters { get; init; } = true;

    [JsonPropertyName("compression_strength")]
    public float CompressionStrength { get; init; } = 1.0f;

    [JsonPropertyName("boneless_fallback_mode")]
    public SoftTissueFallbackMode BonelessFallbackMode { get; init; } = SoftTissueFallbackMode.Auto;

    [JsonPropertyName("boneless_fallback_intensity")]
    public float BonelessFallbackIntensity { get; init; } = 0.75f;

    [JsonPropertyName("breasts")]
    public SoftTissueRegionSettings Breasts { get; init; } = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Breasts);

    [JsonPropertyName("glutes")]
    public SoftTissueRegionSettings Glutes { get; init; } = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Glutes);

    [JsonPropertyName("belly")]
    public SoftTissueRegionSettings Belly { get; init; } = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Belly);

    [JsonPropertyName("thighs")]
    public SoftTissueRegionSettings Thighs { get; init; } = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Thighs);

    [JsonPropertyName("custom")]
    public SoftTissueRegionSettings Custom { get; init; } = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Custom);

    [JsonPropertyName("custom_bone_names")]
    public IReadOnlyList<string> CustomBoneNames { get; init; } = [];

    [JsonPropertyName("disabled_bones")]
    public IReadOnlyList<string> DisabledBones { get; init; } = [];

    public SoftTissueRegionSettings GetRegionSettings(SoftTissueRegion region) => region switch
    {
        SoftTissueRegion.Breasts => Breasts ?? SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Breasts),
        SoftTissueRegion.Glutes => Glutes ?? SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Glutes),
        SoftTissueRegion.Belly => Belly ?? SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Belly),
        SoftTissueRegion.Thighs => Thighs ?? SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Thighs),
        _ => Custom ?? SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Custom)
    };

    public bool IsBoneDisabled(string boneName)
    {
        if (string.IsNullOrWhiteSpace(boneName) || DisabledBones is null || DisabledBones.Count == 0)
            return false;

        for (var i = 0; i < DisabledBones.Count; i++)
        {
            if (string.Equals(DisabledBones[i], boneName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static CharacterSoftTissueSettings CreatePreset(SoftTissuePreset preset) => preset switch
    {
        SoftTissuePreset.Natural => new CharacterSoftTissueSettings
        {
            Enabled = true,
            GlobalIntensity = 1.0f,
            CompressionStrength = 1.0f,
            BonelessFallbackIntensity = 0.75f,
            Breasts = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Breasts),
            Glutes = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Glutes),
            Belly = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Belly),
            Thighs = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Thighs)
        },
        SoftTissuePreset.Firm => new CharacterSoftTissueSettings
        {
            Enabled = true,
            GlobalIntensity = 0.75f,
            CompressionStrength = 0.85f,
            BonelessFallbackIntensity = 0.55f,
            Breasts = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Breasts) with
            {
                Stiffness = 1.85f, Damping = 1.45f, Bounce = 0.70f, GravitySag = 0.50f, SquashStretch = 0.45f, MaxAngleDegrees = 12f
            },
            Glutes = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Glutes) with
            {
                Stiffness = 2.10f, Damping = 1.55f, Bounce = 0.60f, GravitySag = 0.35f, SquashStretch = 0.45f, MaxAngleDegrees = 9f
            },
            Belly = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Belly) with
            {
                Stiffness = 2.00f, Damping = 1.50f, Bounce = 0.55f, GravitySag = 0.35f, SquashStretch = 0.40f, MaxAngleDegrees = 8f
            },
            Thighs = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Thighs) with
            {
                Stiffness = 2.20f, Damping = 1.60f, Bounce = 0.50f, GravitySag = 0.25f, SquashStretch = 0.35f, MaxAngleDegrees = 7f
            }
        },
        SoftTissuePreset.Soft => new CharacterSoftTissueSettings
        {
            Enabled = true,
            GlobalIntensity = 1.25f,
            CompressionStrength = 1.20f,
            BonelessFallbackIntensity = 1.0f,
            Breasts = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Breasts) with
            {
                Stiffness = 0.65f, Damping = 0.62f, Bounce = 1.45f, GravitySag = 1.35f, SquashStretch = 0.95f, MaxTranslationMeters = 0.045f, MaxAngleDegrees = 26f
            },
            Glutes = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Glutes) with
            {
                Stiffness = 0.85f, Damping = 0.78f, Bounce = 1.25f, GravitySag = 0.90f, SquashStretch = 0.90f, MaxTranslationMeters = 0.036f, MaxAngleDegrees = 19f
            },
            Belly = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Belly) with
            {
                Stiffness = 0.75f, Damping = 0.75f, Bounce = 1.20f, GravitySag = 1.15f, SquashStretch = 0.85f, MaxTranslationMeters = 0.034f, MaxAngleDegrees = 17f
            },
            Thighs = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Thighs) with
            {
                Stiffness = 0.95f, Damping = 0.85f, Bounce = 1.10f, GravitySag = 0.70f, SquashStretch = 0.80f, MaxTranslationMeters = 0.030f, MaxAngleDegrees = 15f
            }
        },
        SoftTissuePreset.Stylized => new CharacterSoftTissueSettings
        {
            Enabled = true,
            GlobalIntensity = 1.35f,
            CompressionStrength = 1.10f,
            BonelessFallbackIntensity = 1.10f,
            Breasts = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Breasts) with
            {
                Stiffness = 1.15f, Damping = 0.45f, Bounce = 1.70f, GravitySag = 0.70f, SquashStretch = 0.90f, MaxTranslationMeters = 0.044f, MaxAngleDegrees = 28f
            },
            Glutes = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Glutes) with
            {
                Stiffness = 1.30f, Damping = 0.58f, Bounce = 1.45f, GravitySag = 0.45f, SquashStretch = 0.85f, MaxTranslationMeters = 0.034f, MaxAngleDegrees = 20f
            },
            Belly = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Belly) with
            {
                Stiffness = 1.25f, Damping = 0.65f, Bounce = 1.20f, GravitySag = 0.55f, SquashStretch = 0.75f, MaxTranslationMeters = 0.030f, MaxAngleDegrees = 16f
            },
            Thighs = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Thighs) with
            {
                Stiffness = 1.45f, Damping = 0.70f, Bounce = 1.15f, GravitySag = 0.35f, SquashStretch = 0.70f, MaxTranslationMeters = 0.026f, MaxAngleDegrees = 14f
            }
        },
        SoftTissuePreset.Subtle => new CharacterSoftTissueSettings
        {
            Enabled = true,
            GlobalIntensity = 0.45f,
            CompressionStrength = 0.65f,
            BonelessFallbackIntensity = 0.40f,
            Breasts = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Breasts) with
            {
                Stiffness = 1.60f, Damping = 1.35f, Bounce = 0.60f, GravitySag = 0.45f, SquashStretch = 0.40f, MaxTranslationMeters = 0.018f, MaxAngleDegrees = 10f
            },
            Glutes = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Glutes) with
            {
                Stiffness = 1.80f, Damping = 1.45f, Bounce = 0.55f, GravitySag = 0.35f, SquashStretch = 0.40f, MaxTranslationMeters = 0.015f, MaxAngleDegrees = 8f
            },
            Belly = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Belly) with
            {
                Stiffness = 1.75f, Damping = 1.40f, Bounce = 0.50f, GravitySag = 0.40f, SquashStretch = 0.35f, MaxTranslationMeters = 0.014f, MaxAngleDegrees = 7f
            },
            Thighs = SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Thighs) with
            {
                Stiffness = 1.90f, Damping = 1.50f, Bounce = 0.45f, GravitySag = 0.25f, SquashStretch = 0.30f, MaxTranslationMeters = 0.012f, MaxAngleDegrees = 6f
            }
        },
        _ => new CharacterSoftTissueSettings { Enabled = true }
    };

    public IReadOnlyList<string> Validate(string characterTrackId)
    {
        var errors = new List<string>();
        if (!float.IsFinite(GlobalIntensity) || GlobalIntensity < 0f || GlobalIntensity > 2.5f)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.global_intensity must be in [0, 2.5].");
        if (SimulationFps < 24 || SimulationFps > 120)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.simulation_fps must be in [24, 120].");
        if (!float.IsFinite(WarmupSeconds) || WarmupSeconds < 0f || WarmupSeconds > 3f)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.warmup_seconds must be in [0, 3].");
        if (!float.IsFinite(CompressionStrength) || CompressionStrength < 0f || CompressionStrength > 2f)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.compression_strength must be in [0, 2].");
        if (!float.IsFinite(BonelessFallbackIntensity) || BonelessFallbackIntensity < 0f || BonelessFallbackIntensity > 2f)
            errors.Add($"CharacterTrack '{characterTrackId}' soft_tissue.boneless_fallback_intensity must be in [0, 2].");

        if (Breasts is not null)
            errors.AddRange(Breasts.Validate(characterTrackId, "breasts"));
        if (Glutes is not null)
            errors.AddRange(Glutes.Validate(characterTrackId, "glutes"));
        if (Belly is not null)
            errors.AddRange(Belly.Validate(characterTrackId, "belly"));
        if (Thighs is not null)
            errors.AddRange(Thighs.Validate(characterTrackId, "thighs"));
        if (Custom is not null)
            errors.AddRange(Custom.Validate(characterTrackId, "custom"));

        return errors;
    }

    public string ComputeFingerprint()
    {
        var sb = new StringBuilder(256);
        sb.Append(CultureInfo.InvariantCulture,
            $"en={(Enabled ? 1 : 0)};gi={GlobalIntensity:F3};fps={SimulationFps};wu={WarmupSeconds:F3};sa={(CollideWithSelfArms ? 1 : 0)};pr={(CollideWithProps ? 1 : 0)};oc={(CollideWithOtherCharacters ? 1 : 0)};cs={CompressionStrength:F3};fb={(int)BonelessFallbackMode};fbi={BonelessFallbackIntensity:F3}");
        sb.Append("|B=").Append((Breasts ?? SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Breasts)).ComputeFingerprint());
        sb.Append("|G=").Append((Glutes ?? SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Glutes)).ComputeFingerprint());
        sb.Append("|A=").Append((Belly ?? SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Belly)).ComputeFingerprint());
        sb.Append("|T=").Append((Thighs ?? SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Thighs)).ComputeFingerprint());
        sb.Append("|C=").Append((Custom ?? SoftTissueRegionSettings.DefaultForRegion(SoftTissueRegion.Custom)).ComputeFingerprint());

        if (CustomBoneNames is { Count: > 0 })
        {
            sb.Append("|cb=").Append(string.Join(",", CustomBoneNames
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)));
        }

        if (DisabledBones is { Count: > 0 })
        {
            sb.Append("|db=").Append(string.Join(",", DisabledBones
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)));
        }

        return sb.ToString();
    }
}

/// <summary>
/// A discovered or user-specified soft-tissue bone node bound to a character rig.
/// </summary>
public sealed record SoftTissueBoneNodeDefinition(
    string BoneName,
    int BoneIndex,
    int ParentBoneIndex,
    SoftTissueRegion Region,
    SoftTissueSide Side,
    int ChainDepth,
    string? ParentSoftTissueBoneName,
    float EstimatedRadiusMeters);

/// <summary>
/// Discovered soft-tissue blendshape target on a mesh (for boneless blendshape fallback).
/// </summary>
public sealed record SoftTissueBlendShapeDefinition(
    string BlendShapeName,
    SoftTissueRegion Region,
    SoftTissueSide Side,
    SoftTissueBlendShapeAxis Axis);

/// <summary>
/// Deformation axis driven by a soft-tissue blendshape target.
/// </summary>
public enum SoftTissueBlendShapeAxis
{
    BounceUp,
    BounceDown,
    SwayOutward,
    SwayInward,
    CompressInward,
    JiggleMagnitude
}

/// <summary>
/// Complete discovered soft-tissue inventory for a character rig (bones + optional blendshapes).
/// </summary>
public sealed record SoftTissueRigProfile
{
    public static SoftTissueRigProfile Empty { get; } = new()
    {
        BoneNodes = [],
        BlendShapes = []
    };

    public IReadOnlyList<SoftTissueBoneNodeDefinition> BoneNodes { get; init; } = [];
    public IReadOnlyList<SoftTissueBlendShapeDefinition> BlendShapes { get; init; } = [];

    public bool HasSoftTissueBones => BoneNodes.Count > 0;
    public bool HasSoftTissueBlendShapes => BlendShapes.Count > 0;

    public bool HasBonesInRegion(SoftTissueRegion region)
    {
        for (var i = 0; i < BoneNodes.Count; i++)
        {
            if (BoneNodes[i].Region == region)
                return true;
        }

        return false;
    }

    public int CountBonesInRegion(SoftTissueRegion region)
    {
        var count = 0;
        for (var i = 0; i < BoneNodes.Count; i++)
        {
            if (BoneNodes[i].Region == region)
                count++;
        }

        return count;
    }
}

/// <summary>
/// Deterministic pure-C# auto-discovery of breast, glute, belly, and thigh soft-tissue jiggle bones
/// and blendshapes across glTF 2.0, FBX, VRM 0.x/1.0, and MMD (<c>.pmx</c>/<c>.pmd</c>) rigs.
/// </summary>
public static class SoftTissueRigDiscovery
{
    private static readonly string[] BreastTokens =
    [
        "breast", "bust", "boob", "oppai", "mune", "pectoral", "chichi", "busto", "seio",
        "胸", "乳", "おっぱい", "バスト"
    ];

    private static readonly string[] GluteTokens =
    [
        "glute", "gluteus", "buttock", "butt", "siri", "shiri", "hipfat", "hip_fat",
        "pelvis_jiggle", "bunda", "gluteo", "hipjiggle", "hip_jiggle",
        "お尻", "尻", "臀部", "ヒップ"
    ];

    private static readonly string[] BellyTokens =
    [
        "belly", "stomach", "abdomen", "tummy", "gut", "onaka", "hara", "waist_fat", "waistfat", "barriga",
        "お腹", "腹", "下腹", "腹部"
    ];

    private static readonly string[] ThighSoftTokens =
    [
        "thigh_jiggle", "thighjiggle", "thigh_fat", "thighfat", "thigh_soft", "thighsoft",
        "thigh_flesh", "thighflesh", "thigh_meat", "thighmeat", "quad_jiggle", "hamstring_jiggle",
        "leg_jiggle", "legjiggle", "flesh_thigh", "momoniku", "momo_niku", "coxa_jiggle",
        "太もも肉", "腿肉", "太腿肉", "もも肉"
    ];

    private static readonly string[] EndDummySuffixes =
    [
        "_end", ".end", "_tip", ".tip", "_nub", ".nub", "end", "tip", "先"
    ];

    private static readonly string[] NonSoftTissueExclusions =
    [
        "hair", "skirt", "coat", "cape", "ribbon", "cloth", "collar", "sleeve", "dress", "strap",
        "bra_", "shirt", "tie", "scarf", "necklace", "pendant", "belt", "pocket", "armor", "pauldron",
        "shoulder", "clavicle", "neck", "head", "eye", "jaw", "mouth", "ear", "tail", "wing",
        "ik", "pole", "target", "twist", "roll", "corrective",
        "髪", "スカート", "服", "リボン", "襟", "袖", "ネクタイ", "首", "頭", "肩", "目", "口", "耳", "尻尾"
    ];

    /// <summary>
    /// Discovers soft-tissue bones and blendshapes from skeleton metadata and canonical humanoid bone mapping.
    /// Excludes all canonical structural humanoid bones so standard skeleton bones are never hijacked.
    /// </summary>
    public static SoftTissueRigProfile Discover(
        IReadOnlyList<string> boneNames,
        IReadOnlyList<int> boneParents,
        RigBoneMapping? canonicalMapping = null,
        IReadOnlyList<string>? customBoneNames = null,
        IReadOnlyList<string>? blendShapeNames = null)
    {
        ArgumentNullException.ThrowIfNull(boneNames);
        ArgumentNullException.ThrowIfNull(boneParents);

        var boneCount = Math.Min(boneNames.Count, boneParents.Count);
        var canonicalBoneIndices = new HashSet<int>();
        var headBoneIndex = -1;
        var hipsBoneIndex = -1;
        var chestBoneIndex = -1;
        var upperChestBoneIndex = -1;
        var leftUpperLegIndex = -1;
        var rightUpperLegIndex = -1;

        if (canonicalMapping is not null)
        {
            var boneIndexByName = new Dictionary<string, int>(boneCount, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < boneCount; i++)
            {
                if (!string.IsNullOrWhiteSpace(boneNames[i]))
                    boneIndexByName.TryAdd(boneNames[i], i);
            }

            foreach (var (canonical, mappedName) in canonicalMapping.MappedBones)
            {
                if (!string.IsNullOrWhiteSpace(mappedName) && boneIndexByName.TryGetValue(mappedName, out var idx))
                {
                    canonicalBoneIndices.Add(idx);
                    switch (canonical)
                    {
                        case HumanoidBone.Head: headBoneIndex = idx; break;
                        case HumanoidBone.Hips: hipsBoneIndex = idx; break;
                        case HumanoidBone.Chest: chestBoneIndex = idx; break;
                        case HumanoidBone.UpperChest: upperChestBoneIndex = idx; break;
                        case HumanoidBone.LeftUpperLeg: leftUpperLegIndex = idx; break;
                        case HumanoidBone.RightUpperLeg: rightUpperLegIndex = idx; break;
                    }
                }
            }
        }

        // Build child counts so leaf _end/_tip dummy markers under another soft-tissue bone can be filtered cleanly.
        var childCounts = new int[boneCount];
        for (var i = 0; i < boneCount; i++)
        {
            var p = boneParents[i];
            if (p >= 0 && p < boneCount)
                childCounts[p]++;
        }

        var customSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (customBoneNames is { Count: > 0 })
        {
            for (var i = 0; i < customBoneNames.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(customBoneNames[i]))
                    customSet.Add(customBoneNames[i].Trim());
            }
        }

        // Pass 1: Classify candidate bones.
        var candidates = new Dictionary<int, (SoftTissueRegion Region, SoftTissueSide Side)>();
        for (var i = 0; i < boneCount; i++)
        {
            var name = boneNames[i];
            if (string.IsNullOrWhiteSpace(name))
                continue;

            var isCustom = customSet.Contains(name.Trim());
            if (!isCustom && canonicalBoneIndices.Contains(i))
                continue;

            if (TryClassifyBone(
                name,
                i,
                boneParents,
                headBoneIndex,
                hipsBoneIndex,
                chestBoneIndex,
                upperChestBoneIndex,
                leftUpperLegIndex,
                rightUpperLegIndex,
                out var region,
                out var side))
            {
                candidates[i] = (region, side);
            }
            else if (isCustom)
            {
                candidates[i] = (SoftTissueRegion.Custom, DetectSide(name));
            }
        }

        // Pass 2: Filter out pure end/tip dummy marker bones whose parent is already a discovered soft-tissue bone
        // and which have no children (e.g., "Breast_L_end" or "左胸先" acting as a tail-length guide).
        var filteredIndices = new List<int>(candidates.Count);
        foreach (var idx in candidates.Keys.OrderBy(k => k))
        {
            var parent = boneParents[idx];
            if (childCounts[idx] == 0 &&
                parent >= 0 &&
                candidates.ContainsKey(parent) &&
                !customSet.Contains(boneNames[idx].Trim()) &&
                IsEndDummyBoneName(boneNames[idx]))
            {
                continue;
            }

            filteredIndices.Add(idx);
        }

        var acceptedSet = new HashSet<int>(filteredIndices);

        // Pass 3: Sort topologically (parent before child) and compute chain depth & anatomical radius.
        var nodes = new List<SoftTissueBoneNodeDefinition>(filteredIndices.Count);
        var depthByBone = new Dictionary<int, int>();

        int ComputeDepth(int idx, int guard)
        {
            if (depthByBone.TryGetValue(idx, out var cached))
                return cached;
            if (guard > 16)
                return 0;

            var p = boneParents[idx];
            var depth = (p >= 0 && acceptedSet.Contains(p)) ? ComputeDepth(p, guard + 1) + 1 : 0;
            depthByBone[idx] = depth;
            return depth;
        }

        foreach (var idx in filteredIndices)
            ComputeDepth(idx, 0);

        foreach (var idx in filteredIndices.OrderBy(i => depthByBone[i]).ThenBy(i => i))
        {
            var (region, side) = candidates[idx];
            var parentIdx = boneParents[idx];
            var parentSoftName = (parentIdx >= 0 && acceptedSet.Contains(parentIdx))
                ? boneNames[parentIdx]
                : null;
            var depth = depthByBone[idx];
            var radius = EstimateRegionRadius(region, depth);

            nodes.Add(new SoftTissueBoneNodeDefinition(
                BoneName: boneNames[idx],
                BoneIndex: idx,
                ParentBoneIndex: parentIdx,
                Region: region,
                Side: side,
                ChainDepth: depth,
                ParentSoftTissueBoneName: parentSoftName,
                EstimatedRadiusMeters: radius));
        }

        // Pass 4: Discover optional soft-tissue blendshapes for boneless fallback.
        var shapes = DiscoverBlendShapes(blendShapeNames);

        return new SoftTissueRigProfile
        {
            BoneNodes = nodes,
            BlendShapes = shapes
        };
    }

    private static bool TryClassifyBone(
        string boneName,
        int boneIndex,
        IReadOnlyList<int> boneParents,
        int headBoneIndex,
        int hipsBoneIndex,
        int chestBoneIndex,
        int upperChestBoneIndex,
        int leftUpperLegIndex,
        int rightUpperLegIndex,
        out SoftTissueRegion region,
        out SoftTissueSide side)
    {
        region = SoftTissueRegion.Custom;
        side = DetectSide(boneName);

        var lower = boneName.ToLowerInvariant();
        if (ContainsAny(lower, NonSoftTissueExclusions))
            return false;

        // Avoid capturing structural chest/spine/hip root bones unless they clearly name soft tissue.
        if (ContainsAny(lower, BreastTokens))
        {
            // Exclude MMD "胸親" only if it is mapped as canonical (already filtered above).
            region = SoftTissueRegion.Breasts;
            return true;
        }

        // Non-canonical sided chest bones like "chest_l" / "chest_r" under Chest/UpperChest.
        if ((lower.Contains("chest", StringComparison.Ordinal) || lower.Contains("pec", StringComparison.Ordinal)) &&
            side != SoftTissueSide.Center &&
            IsDescendantOf(boneIndex, boneParents, chestBoneIndex, upperChestBoneIndex))
        {
            region = SoftTissueRegion.Breasts;
            return true;
        }

        if (ContainsAny(lower, GluteTokens))
        {
            region = SoftTissueRegion.Glutes;
            return true;
        }

        // "cheek_l" / "cheek_r" -> glutes ONLY if under Hips and NOT under Head.
        if (lower.Contains("cheek", StringComparison.Ordinal) &&
            !IsDescendantOf(boneIndex, boneParents, headBoneIndex) &&
            IsDescendantOf(boneIndex, boneParents, hipsBoneIndex))
        {
            region = SoftTissueRegion.Glutes;
            return true;
        }

        if (ContainsAny(lower, BellyTokens))
        {
            region = SoftTissueRegion.Belly;
            return true;
        }

        if (ContainsAny(lower, ThighSoftTokens))
        {
            region = SoftTissueRegion.Thighs;
            if (side == SoftTissueSide.Center)
            {
                if (IsDescendantOf(boneIndex, boneParents, leftUpperLegIndex))
                    side = SoftTissueSide.Left;
                else if (IsDescendantOf(boneIndex, boneParents, rightUpperLegIndex))
                    side = SoftTissueSide.Right;
            }

            return true;
        }

        // Generic "jiggle" / "soft" / "flesh" bone under upper leg -> Thighs, under hips -> Glutes, under chest -> Breasts
        if (ContainsAny(lower, "jiggle", "soft", "flesh", "bounce"))
        {
            if (IsDescendantOf(boneIndex, boneParents, leftUpperLegIndex, rightUpperLegIndex))
            {
                region = SoftTissueRegion.Thighs;
                if (side == SoftTissueSide.Center)
                    side = IsDescendantOf(boneIndex, boneParents, leftUpperLegIndex) ? SoftTissueSide.Left : SoftTissueSide.Right;
                return true;
            }

            if (IsDescendantOf(boneIndex, boneParents, chestBoneIndex, upperChestBoneIndex))
            {
                region = SoftTissueRegion.Breasts;
                return true;
            }

            if (IsDescendantOf(boneIndex, boneParents, hipsBoneIndex))
            {
                region = SoftTissueRegion.Glutes;
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<SoftTissueBlendShapeDefinition> DiscoverBlendShapes(IReadOnlyList<string>? blendShapeNames)
    {
        if (blendShapeNames is null || blendShapeNames.Count == 0)
            return [];

        var results = new List<SoftTissueBlendShapeDefinition>();
        for (var i = 0; i < blendShapeNames.Count; i++)
        {
            var raw = blendShapeNames[i];
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var lower = raw.ToLowerInvariant();
            if (!ContainsAny(lower, "jiggle", "bounce", "squish", "compress", "sag", "sway", "soft", "摇", "揺れ", "ゆれ", "up", "down", "in", "out"))
                continue;

            SoftTissueRegion? region = null;
            if (ContainsAny(lower, BreastTokens))
                region = SoftTissueRegion.Breasts;
            else if (ContainsAny(lower, GluteTokens))
                region = SoftTissueRegion.Glutes;
            else if (ContainsAny(lower, BellyTokens))
                region = SoftTissueRegion.Belly;
            else if (ContainsAny(lower, ThighSoftTokens) || (lower.Contains("thigh", StringComparison.Ordinal) && ContainsAny(lower, "jiggle", "squish", "bounce")))
                region = SoftTissueRegion.Thighs;

            if (region is null)
                continue;

            var side = DetectSide(raw);
            var axis = SoftTissueBlendShapeAxis.JiggleMagnitude;
            if (ContainsAny(lower, "compress", "squish", "press", "flat", "push"))
                axis = SoftTissueBlendShapeAxis.CompressInward;
            else if (ContainsAny(lower, "down", "sag", "drop", "下"))
                axis = SoftTissueBlendShapeAxis.BounceDown;
            else if (ContainsAny(lower, "up", "lift", "rise", "上"))
                axis = SoftTissueBlendShapeAxis.BounceUp;
            else if (ContainsAny(lower, "out", "spread", "外"))
                axis = SoftTissueBlendShapeAxis.SwayOutward;
            else if (ContainsAny(lower, "in", "squeeze", "内"))
                axis = SoftTissueBlendShapeAxis.SwayInward;

            results.Add(new SoftTissueBlendShapeDefinition(raw, region.Value, side, axis));
        }

        return results;
    }

    public static SoftTissueSide DetectSide(string boneName)
    {
        if (string.IsNullOrWhiteSpace(boneName))
            return SoftTissueSide.Center;

        if (boneName.Contains('左', StringComparison.Ordinal))
            return SoftTissueSide.Left;
        if (boneName.Contains('右', StringComparison.Ordinal))
            return SoftTissueSide.Right;

        var lower = boneName.ToLowerInvariant();
        if (lower.Contains("left", StringComparison.Ordinal) ||
            lower.EndsWith("_l", StringComparison.Ordinal) ||
            lower.EndsWith(".l", StringComparison.Ordinal) ||
            lower.EndsWith("-l", StringComparison.Ordinal) ||
            lower.StartsWith("l_", StringComparison.Ordinal) ||
            lower.StartsWith("l.", StringComparison.Ordinal) ||
            lower.Contains("_l_", StringComparison.Ordinal) ||
            lower.Contains(".l.", StringComparison.Ordinal) ||
            lower.Contains("_l1", StringComparison.Ordinal) ||
            lower.Contains("_l2", StringComparison.Ordinal))
        {
            return SoftTissueSide.Left;
        }

        if (lower.Contains("right", StringComparison.Ordinal) ||
            lower.EndsWith("_r", StringComparison.Ordinal) ||
            lower.EndsWith(".r", StringComparison.Ordinal) ||
            lower.EndsWith("-r", StringComparison.Ordinal) ||
            lower.StartsWith("r_", StringComparison.Ordinal) ||
            lower.StartsWith("r.", StringComparison.Ordinal) ||
            lower.Contains("_r_", StringComparison.Ordinal) ||
            lower.Contains(".r.", StringComparison.Ordinal) ||
            lower.Contains("_r1", StringComparison.Ordinal) ||
            lower.Contains("_r2", StringComparison.Ordinal))
        {
            return SoftTissueSide.Right;
        }

        return SoftTissueSide.Center;
    }

    private static bool IsEndDummyBoneName(string boneName)
    {
        var lower = boneName.Trim().ToLowerInvariant();
        for (var i = 0; i < EndDummySuffixes.Length; i++)
        {
            if (lower.EndsWith(EndDummySuffixes[i], StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static bool IsDescendantOf(int boneIndex, IReadOnlyList<int> parents, params int[] targetAncestors)
    {
        var anyValidTarget = false;
        for (var t = 0; t < targetAncestors.Length; t++)
        {
            if (targetAncestors[t] >= 0)
            {
                anyValidTarget = true;
                break;
            }
        }

        if (!anyValidTarget)
            return false;

        var cursor = boneIndex;
        var steps = 0;
        while (cursor >= 0 && cursor < parents.Count && steps++ < 32)
        {
            var p = parents[cursor];
            for (var t = 0; t < targetAncestors.Length; t++)
            {
                if (targetAncestors[t] >= 0 && p == targetAncestors[t])
                    return true;
            }

            cursor = p;
        }

        return false;
    }

    private static float EstimateRegionRadius(SoftTissueRegion region, int chainDepth)
    {
        var baseRadius = region switch
        {
            SoftTissueRegion.Breasts => 0.068f,
            SoftTissueRegion.Glutes => 0.082f,
            SoftTissueRegion.Belly => 0.088f,
            SoftTissueRegion.Thighs => 0.072f,
            _ => 0.065f
        };

        return chainDepth <= 0 ? baseRadius : MathF.Max(0.032f, baseRadius * MathF.Pow(0.75f, chainDepth));
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        for (var i = 0; i < needles.Length; i++)
        {
            if (haystack.Contains(needles[i], StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}

/// <summary>
/// External capsule collider (from self arms/legs or another character's limbs/torso)
/// used for soft-tissue compression during <see cref="SoftTissueSolver"/> baking.
/// </summary>
public readonly record struct SoftTissueCapsuleCollider(
    Vector3 PointA,
    Vector3 PointB,
    float Radius,
    bool IsSelfBody);

/// <summary>
/// Frame-indexed deterministic boneless fallback cache storing anatomical zone displacements
/// and compression amounts for meshes without dedicated jiggle bones (driving blendshapes or
/// vertex-displacement shaders with zero per-frame allocations).
/// </summary>
public sealed class SoftTissueFallbackBakeCache
{
    public const int MaxShaderZones = 5;

    public static SoftTissueFallbackBakeCache Empty { get; } = new(
        string.Empty,
        60f,
        0,
        [],
        [],
        []);

    private readonly Vector3[] _localDisplacements;
    private readonly float[] _compressions;

    public SoftTissueFallbackBakeCache(
        string cacheKey,
        float sampleFps,
        int frameCount,
        IReadOnlyList<SoftTissueVirtualZoneDefinition> zones,
        Vector3[] localDisplacements,
        float[] compressions)
    {
        CacheKey = cacheKey ?? string.Empty;
        SampleFps = MathF.Max(1f, float.IsFinite(sampleFps) ? sampleFps : 60f);
        FrameCount = Math.Max(0, frameCount);
        Zones = zones ?? [];
        _localDisplacements = localDisplacements ?? [];
        _compressions = compressions ?? [];
    }

    public string CacheKey { get; }
    public float SampleFps { get; }
    public int FrameCount { get; }
    public IReadOnlyList<SoftTissueVirtualZoneDefinition> Zones { get; }
    public bool IsEmpty => FrameCount == 0 || Zones.Count == 0;

    public bool Sample(
        float timeSeconds,
        Span<Vector3> outLocalDisplacements,
        Span<float> outCompressions)
    {
        var count = Zones.Count;
        if (FrameCount == 0 || count == 0 || outLocalDisplacements.Length < count || outCompressions.Length < count)
            return false;

        var clampedTime = MathF.Max(0f, float.IsFinite(timeSeconds) ? timeSeconds : 0f);
        var exactFrame = clampedTime * SampleFps;
        var frameA = Math.Clamp((int)MathF.Floor(exactFrame), 0, FrameCount - 1);
        var frameB = Math.Clamp(frameA + 1, 0, FrameCount - 1);
        var alpha = frameA == frameB ? 0f : Math.Clamp(exactFrame - frameA, 0f, 1f);

        var offA = frameA * count;
        var offB = frameB * count;

        for (var i = 0; i < count; i++)
        {
            outLocalDisplacements[i] = Vector3.Lerp(_localDisplacements[offA + i], _localDisplacements[offB + i], alpha);
            outCompressions[i] = _compressions[offA + i] + ((_compressions[offB + i] - _compressions[offA + i]) * alpha);
        }

        return true;
    }
}

/// <summary>
/// Virtual anatomical zone anchored to a canonical humanoid bone for boneless blendshape/shader fallback.
/// </summary>
public sealed record SoftTissueVirtualZoneDefinition(
    SoftTissueRegion Region,
    SoftTissueSide Side,
    HumanoidBone AnchorBone,
    int AnchorBoneIndex,
    Vector3 AnchorLocalOffset,
    Vector3 OutwardLocalDir,
    float RadiusMeters);

/// <summary>
/// Complete deterministic bake result returned by <see cref="SoftTissueSolver.BakeTimeline"/>.
/// </summary>
public sealed class SoftTissueBakeResult
{
    public static SoftTissueBakeResult Empty { get; } = new(
        string.Empty,
        null,
        SoftTissueFallbackBakeCache.Empty,
        0,
        0,
        0);

    public SoftTissueBakeResult(
        string cacheKey,
        BakedBonePoseCache? bonePoseCache,
        SoftTissueFallbackBakeCache fallbackCache,
        int simulatedBoneCount,
        int activeVirtualZoneCount,
        int colliderContactCount)
    {
        CacheKey = cacheKey ?? string.Empty;
        BonePoseCache = bonePoseCache;
        FallbackCache = fallbackCache ?? SoftTissueFallbackBakeCache.Empty;
        SimulatedBoneCount = simulatedBoneCount;
        ActiveVirtualZoneCount = activeVirtualZoneCount;
        ColliderContactCount = colliderContactCount;
    }

    public string CacheKey { get; }
    public BakedBonePoseCache? BonePoseCache { get; }
    public SoftTissueFallbackBakeCache FallbackCache { get; }
    public int SimulatedBoneCount { get; }
    public int ActiveVirtualZoneCount { get; }
    public int ColliderContactCount { get; }
    public bool HasBakedData => (BonePoseCache is { IsEmpty: false }) || !FallbackCache.IsEmpty;
}
