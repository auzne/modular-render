using System.Collections.Generic;
using System.Linq;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Rendering tier matching Modular Render's three-tier rendering architecture.
/// </summary>
public enum RenderTier
{
    Stylized,
    RealTimePbr,
    OfflinePathTracing
}

/// <summary>
/// Built-in 1-click "Lookbook" Studio Presets spanning Lightweight/Stylized and Real-Time PBR tiers.
/// </summary>
public enum LookbookPresetId
{
    SoftStudioPbr,
    GoldenHourRim,
    HighContrastNoir,
    AnimeCelInkOutlines,
    ClayMannequin
}

/// <summary>
/// Engine-agnostic definition of a Lookbook lighting, sky, studio floor, character shading,
/// and post-processing studio preset.
/// </summary>
public sealed record LookbookPresetDefinition
{
    public required LookbookPresetId Id { get; init; }
    public required string DisplayName { get; init; }
    public required string ShortSummary { get; init; }
    public required RenderTier Tier { get; init; }

    public required float SunAzimuthDegrees { get; init; }
    public required float SunElevationDegrees { get; init; }
    public required SceneColor KeyLightColor { get; init; }
    public required float KeyLightEnergy { get; init; }
    public required SceneColor FillLightColor { get; init; }
    public required float FillLightEnergy { get; init; }
    public required SceneColor RimLightColor { get; init; }
    public required float RimLightEnergy { get; init; }
    public required bool ShadowsEnabled { get; init; }

    public required SceneColor SkyTopColor { get; init; }
    public required SceneColor SkyHorizonColor { get; init; }
    public required SceneColor GroundColor { get; init; }
    public required float AmbientEnergy { get; init; }

    public required SceneColor FloorColor { get; init; }
    public required float FloorRoughness { get; init; }
    public required float FloorMetallic { get; init; }

    public required SceneColor CharacterBaseColor { get; init; }
    public required float CharacterRoughness { get; init; }
    public required float CharacterMetallic { get; init; }
    public required bool UseToonShading { get; init; }
    public required float OutlineThickness { get; init; }
    public required SceneColor OutlineColor { get; init; }

    public required float Exposure { get; init; }
    public required float Saturation { get; init; }
    public required float Contrast { get; init; }
    public required float GlowIntensity { get; init; }
    public required bool AmbientOcclusionEnabled { get; init; }
}

/// <summary>
/// Pure-C# catalog of built-in Lookbook Studio Presets supporting instant runtime switching
/// between Lightweight/Stylized and Real-Time PBR rendering modes.
/// </summary>
public static class LookbookPresetCatalog
{
    private static readonly Dictionary<LookbookPresetId, LookbookPresetDefinition> PresetsById = new()
    {
        [LookbookPresetId.SoftStudioPbr] = new LookbookPresetDefinition
        {
            Id = LookbookPresetId.SoftStudioPbr,
            DisplayName = "Soft Studio PBR",
            ShortSummary = "Balanced 3-point studio PBR lighting with neutral cyclorama floor.",
            Tier = RenderTier.RealTimePbr,
            SunAzimuthDegrees = 35f,
            SunElevationDegrees = 48f,
            KeyLightColor = new SceneColor(1.00f, 0.98f, 0.95f),
            KeyLightEnergy = 1.25f,
            FillLightColor = new SceneColor(0.74f, 0.84f, 1.00f),
            FillLightEnergy = 0.48f,
            RimLightColor = new SceneColor(0.92f, 0.96f, 1.00f),
            RimLightEnergy = 0.65f,
            ShadowsEnabled = true,
            SkyTopColor = new SceneColor(0.24f, 0.36f, 0.56f),
            SkyHorizonColor = new SceneColor(0.62f, 0.68f, 0.76f),
            GroundColor = new SceneColor(0.16f, 0.17f, 0.20f),
            AmbientEnergy = 0.85f,
            FloorColor = new SceneColor(0.22f, 0.24f, 0.27f),
            FloorRoughness = 0.72f,
            FloorMetallic = 0.05f,
            CharacterBaseColor = new SceneColor(0.84f, 0.87f, 0.92f),
            CharacterRoughness = 0.46f,
            CharacterMetallic = 0.08f,
            UseToonShading = false,
            OutlineThickness = 0f,
            OutlineColor = SceneColor.Black,
            Exposure = 1.00f,
            Saturation = 1.02f,
            Contrast = 1.04f,
            GlowIntensity = 0.22f,
            AmbientOcclusionEnabled = true
        },
        [LookbookPresetId.GoldenHourRim] = new LookbookPresetDefinition
        {
            Id = LookbookPresetId.GoldenHourRim,
            DisplayName = "Golden Hour Rim",
            ShortSummary = "Low-angle warm sunset key, violet fill, strong rim light, and long shadows.",
            Tier = RenderTier.RealTimePbr,
            SunAzimuthDegrees = -52f,
            SunElevationDegrees = 18f,
            KeyLightColor = new SceneColor(1.00f, 0.72f, 0.42f),
            KeyLightEnergy = 1.65f,
            FillLightColor = new SceneColor(0.56f, 0.52f, 0.82f),
            FillLightEnergy = 0.38f,
            RimLightColor = new SceneColor(1.00f, 0.80f, 0.50f),
            RimLightEnergy = 1.15f,
            ShadowsEnabled = true,
            SkyTopColor = new SceneColor(0.18f, 0.22f, 0.44f),
            SkyHorizonColor = new SceneColor(0.95f, 0.58f, 0.36f),
            GroundColor = new SceneColor(0.18f, 0.13f, 0.12f),
            AmbientEnergy = 0.65f,
            FloorColor = new SceneColor(0.26f, 0.21f, 0.19f),
            FloorRoughness = 0.58f,
            FloorMetallic = 0.10f,
            CharacterBaseColor = new SceneColor(0.90f, 0.86f, 0.82f),
            CharacterRoughness = 0.40f,
            CharacterMetallic = 0.10f,
            UseToonShading = false,
            OutlineThickness = 0f,
            OutlineColor = SceneColor.Black,
            Exposure = 1.06f,
            Saturation = 1.14f,
            Contrast = 1.08f,
            GlowIntensity = 0.42f,
            AmbientOcclusionEnabled = true
        },
        [LookbookPresetId.HighContrastNoir] = new LookbookPresetDefinition
        {
            Id = LookbookPresetId.HighContrastNoir,
            DisplayName = "High-Contrast Noir",
            ShortSummary = "Dramatic desaturated silver key & rim lighting against deep dark stage.",
            Tier = RenderTier.RealTimePbr,
            SunAzimuthDegrees = 68f,
            SunElevationDegrees = 34f,
            KeyLightColor = new SceneColor(0.92f, 0.95f, 1.00f),
            KeyLightEnergy = 1.85f,
            FillLightColor = new SceneColor(0.28f, 0.32f, 0.40f),
            FillLightEnergy = 0.10f,
            RimLightColor = new SceneColor(0.95f, 0.97f, 1.00f),
            RimLightEnergy = 1.35f,
            ShadowsEnabled = true,
            SkyTopColor = new SceneColor(0.03f, 0.03f, 0.05f),
            SkyHorizonColor = new SceneColor(0.09f, 0.10f, 0.13f),
            GroundColor = new SceneColor(0.02f, 0.02f, 0.03f),
            AmbientEnergy = 0.22f,
            FloorColor = new SceneColor(0.08f, 0.08f, 0.10f),
            FloorRoughness = 0.36f,
            FloorMetallic = 0.18f,
            CharacterBaseColor = new SceneColor(0.86f, 0.86f, 0.88f),
            CharacterRoughness = 0.38f,
            CharacterMetallic = 0.12f,
            UseToonShading = false,
            OutlineThickness = 0f,
            OutlineColor = SceneColor.Black,
            Exposure = 1.02f,
            Saturation = 0.12f,
            Contrast = 1.32f,
            GlowIntensity = 0.28f,
            AmbientOcclusionEnabled = true
        },
        [LookbookPresetId.AnimeCelInkOutlines] = new LookbookPresetDefinition
        {
            Id = LookbookPresetId.AnimeCelInkOutlines,
            DisplayName = "Anime Cel + Ink Outlines",
            ShortSummary = "Lightweight stepped cel shading with crisp ink outlines and bright anime sky.",
            Tier = RenderTier.Stylized,
            SunAzimuthDegrees = 28f,
            SunElevationDegrees = 52f,
            KeyLightColor = new SceneColor(1.00f, 0.99f, 0.96f),
            KeyLightEnergy = 1.15f,
            FillLightColor = new SceneColor(0.80f, 0.88f, 1.00f),
            FillLightEnergy = 0.55f,
            RimLightColor = new SceneColor(0.75f, 0.92f, 1.00f),
            RimLightEnergy = 0.50f,
            ShadowsEnabled = false,
            SkyTopColor = new SceneColor(0.32f, 0.62f, 0.96f),
            SkyHorizonColor = new SceneColor(0.82f, 0.92f, 1.00f),
            GroundColor = new SceneColor(0.28f, 0.34f, 0.42f),
            AmbientEnergy = 1.05f,
            FloorColor = new SceneColor(0.34f, 0.40f, 0.48f),
            FloorRoughness = 0.90f,
            FloorMetallic = 0.0f,
            CharacterBaseColor = new SceneColor(0.94f, 0.95f, 0.98f),
            CharacterRoughness = 0.32f,
            CharacterMetallic = 0.0f,
            UseToonShading = true,
            OutlineThickness = 0.014f,
            OutlineColor = new SceneColor(0.07f, 0.08f, 0.11f),
            Exposure = 1.02f,
            Saturation = 1.12f,
            Contrast = 1.06f,
            GlowIntensity = 0.0f,
            AmbientOcclusionEnabled = false
        },
        [LookbookPresetId.ClayMannequin] = new LookbookPresetDefinition
        {
            Id = LookbookPresetId.ClayMannequin,
            DisplayName = "Clay Mannequin",
            ShortSummary = "Fast matte terracotta sculpt clay for silhouette & motion blocking on modest GPUs.",
            Tier = RenderTier.Stylized,
            SunAzimuthDegrees = 40f,
            SunElevationDegrees = 50f,
            KeyLightColor = new SceneColor(1.00f, 0.97f, 0.92f),
            KeyLightEnergy = 1.10f,
            FillLightColor = new SceneColor(0.82f, 0.84f, 0.88f),
            FillLightEnergy = 0.62f,
            RimLightColor = new SceneColor(0.96f, 0.90f, 0.84f),
            RimLightEnergy = 0.35f,
            ShadowsEnabled = false,
            SkyTopColor = new SceneColor(0.30f, 0.31f, 0.34f),
            SkyHorizonColor = new SceneColor(0.46f, 0.46f, 0.48f),
            GroundColor = new SceneColor(0.20f, 0.20f, 0.22f),
            AmbientEnergy = 0.95f,
            FloorColor = new SceneColor(0.25f, 0.25f, 0.27f),
            FloorRoughness = 0.95f,
            FloorMetallic = 0.0f,
            CharacterBaseColor = new SceneColor(0.78f, 0.56f, 0.45f),
            CharacterRoughness = 0.92f,
            CharacterMetallic = 0.0f,
            UseToonShading = true,
            OutlineThickness = 0f,
            OutlineColor = SceneColor.Black,
            Exposure = 1.00f,
            Saturation = 0.96f,
            Contrast = 1.02f,
            GlowIntensity = 0.0f,
            AmbientOcclusionEnabled = false
        }
    };

    public static IReadOnlyList<LookbookPresetDefinition> AllPresets { get; } =
    [
        PresetsById[LookbookPresetId.SoftStudioPbr],
        PresetsById[LookbookPresetId.GoldenHourRim],
        PresetsById[LookbookPresetId.HighContrastNoir],
        PresetsById[LookbookPresetId.AnimeCelInkOutlines],
        PresetsById[LookbookPresetId.ClayMannequin]
    ];

    public static LookbookPresetDefinition Get(LookbookPresetId presetId)
    {
        return PresetsById.TryGetValue(presetId, out var found)
            ? found
            : PresetsById[LookbookPresetId.SoftStudioPbr];
    }

    public static IReadOnlyList<LookbookPresetDefinition> GetByTier(RenderTier tier)
    {
        return AllPresets.Where(p => p.Tier == tier).ToArray();
    }
}
