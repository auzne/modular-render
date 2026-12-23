using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Settings;

/// <summary>
/// Engine-agnostic RGBA color in normalized <c>0..1</c> linear/sRGB component space
/// used by <see cref="WorkspaceThemePaletteData"/> and JSON theme serialization.
/// </summary>
public readonly record struct ThemeRgbaColor(float R, float G, float B, float A = 1f)
{
    public static ThemeRgbaColor FromRgba(float r, float g, float b, float a = 1f) =>
        new(
            Math.Clamp(r, 0f, 1f),
            Math.Clamp(g, 0f, 1f),
            Math.Clamp(b, 0f, 1f),
            Math.Clamp(a, 0f, 1f));

    public static ThemeRgbaColor FromHex(string hex)
    {
        if (!TryParseHex(hex, out var color))
            throw new FormatException($"Invalid hex color '{hex}'. Expected #RGB, #RGBA, #RRGGBB, or #RRGGBBAA.");
        return color;
    }

    public static bool TryParseHex(string? hex, out ThemeRgbaColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex))
            return false;

        var s = hex.Trim();
        if (s.StartsWith('#'))
            s = s[1..];

        if (s.Length is 3 or 4)
        {
            if (!TryParseHexNibble(s[0], out var r) ||
                !TryParseHexNibble(s[1], out var g) ||
                !TryParseHexNibble(s[2], out var b))
            {
                return false;
            }

            byte a = 255;
            if (s.Length == 4 && !TryParseHexNibble(s[3], out a))
                return false;

            color = new ThemeRgbaColor(r / 255f, g / 255f, b / 255f, a / 255f);
            return true;
        }

        if (s.Length is 6 or 8)
        {
            if (!byte.TryParse(s.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) ||
                !byte.TryParse(s.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) ||
                !byte.TryParse(s.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                return false;
            }

            byte a = 255;
            if (s.Length == 8 &&
                !byte.TryParse(s.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a))
            {
                return false;
            }

            color = new ThemeRgbaColor(r / 255f, g / 255f, b / 255f, a / 255f);
            return true;
        }

        return false;
    }

    public string ToHex(bool includeAlphaIfOpaque = false)
    {
        var r = ToByte(R);
        var g = ToByte(G);
        var b = ToByte(B);
        var a = ToByte(A);

        return includeAlphaIfOpaque || a < 255
            ? $"#{r:X2}{g:X2}{b:X2}{a:X2}"
            : $"#{r:X2}{g:X2}{b:X2}";
    }

    public bool NearlyEquals(ThemeRgbaColor other) =>
        ToByte(R) == ToByte(other.R) &&
        ToByte(G) == ToByte(other.G) &&
        ToByte(B) == ToByte(other.B) &&
        ToByte(A) == ToByte(other.A);

    /// <summary>
    /// Computes WCAG 2.1 relative luminance (<c>0..1</c>) from sRGB components.
    /// </summary>
    public double RelativeLuminance()
    {
        static double Linearize(double c)
        {
            c = Math.Clamp(c, 0.0, 1.0);
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Linearize(R)) + (0.7152 * Linearize(G)) + (0.0722 * Linearize(B));
    }

    /// <summary>
    /// Computes WCAG 2.1 contrast ratio (<c>1..21</c>) between two opaque colors.
    /// </summary>
    public double ContrastRatio(ThemeRgbaColor other)
    {
        var l1 = RelativeLuminance();
        var l2 = other.RelativeLuminance();
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static byte ToByte(float component) =>
        (byte)Math.Clamp((int)MathF.Round(component * 255f), 0, 255);

    private static bool TryParseHexNibble(char ch, out byte value)
    {
        int n = ch switch
        {
            >= '0' and <= '9' => ch - '0',
            >= 'a' and <= 'f' => ch - 'a' + 10,
            >= 'A' and <= 'F' => ch - 'A' + 10,
            _ => -1
        };

        if (n < 0)
        {
            value = 0;
            return false;
        }

        value = (byte)((n << 4) | n);
        return true;
    }
}

/// <summary>
/// Logical grouping for UI theme color tokens in the Live Theme Editor.
/// </summary>
public enum ThemeTokenCategory
{
    Surfaces = 0,
    ControlsAndBorders = 1,
    TypographyAndAccents = 2,
    StatusesAndOverlays = 3,
    Canvases = 4,
    TimelineChrome = 5,
    TimelineClips = 6,
    SceneFlowGraph = 7,
    CompatibilityMap = 8,
    Marketplace = 9
}

/// <summary>
/// Complete engine-agnostic color palette backing <c>WorkspaceThemePalette</c>.
/// </summary>
public sealed record WorkspaceThemePaletteData
{
    // Surface elevation ladder
    public required ThemeRgbaColor BackgroundBase { get; init; }
    public required ThemeRgbaColor SurfaceRail { get; init; }
    public required ThemeRgbaColor SurfacePanel { get; init; }
    public required ThemeRgbaColor SurfaceElevated { get; init; }
    public required ThemeRgbaColor SurfaceHeader { get; init; }
    public required ThemeRgbaColor SurfaceInput { get; init; }
    public required ThemeRgbaColor SurfaceOverlayBackdrop { get; init; }
    public required ThemeRgbaColor ShadowColor { get; init; }

    // Controls & hover pills
    public required ThemeRgbaColor ButtonNormal { get; init; }
    public required ThemeRgbaColor ButtonHover { get; init; }
    public required ThemeRgbaColor ButtonPressed { get; init; }
    public required ThemeRgbaColor ButtonDisabled { get; init; }
    public required ThemeRgbaColor HoverPill { get; init; }
    public required ThemeRgbaColor PressedPill { get; init; }

    // Hairlines, dividers & focus rings
    public required ThemeRgbaColor BorderSubtle { get; init; }
    public required ThemeRgbaColor BorderStrong { get; init; }
    public required ThemeRgbaColor BorderAccent { get; init; }
    public required ThemeRgbaColor DividerSubtle { get; init; }

    // Typography
    public required ThemeRgbaColor TextPrimary { get; init; }
    public required ThemeRgbaColor TextSecondary { get; init; }
    public required ThemeRgbaColor TextMuted { get; init; }
    public required ThemeRgbaColor TextOnAccent { get; init; }

    // Accent & selection
    public required ThemeRgbaColor AccentPrimary { get; init; }
    public required ThemeRgbaColor AccentHover { get; init; }
    public required ThemeRgbaColor AccentSoft { get; init; }
    public required ThemeRgbaColor SelectionFill { get; init; }
    public required ThemeRgbaColor SelectionBorder { get; init; }

    // Semantic statuses & badges
    public required ThemeRgbaColor SeverityError { get; init; }
    public required ThemeRgbaColor SeverityWarning { get; init; }
    public required ThemeRgbaColor SeverityInfo { get; init; }
    public required ThemeRgbaColor SeveritySuccess { get; init; }
    public required ThemeRgbaColor WarningBannerBg { get; init; }
    public required ThemeRgbaColor BadgeBackground { get; init; }

    // Slim scrollbars
    public required ThemeRgbaColor ScrollbarTrack { get; init; }
    public required ThemeRgbaColor ScrollbarThumb { get; init; }
    public required ThemeRgbaColor ScrollbarThumbHover { get; init; }

    // Dock drop guides & Viewport HUD
    public required ThemeRgbaColor DropZoneFill { get; init; }
    public required ThemeRgbaColor DropZoneFillHover { get; init; }
    public required ThemeRgbaColor DropZoneBorder { get; init; }
    public required ThemeRgbaColor DropZoneBorderHover { get; init; }
    public required ThemeRgbaColor HudOverlayBg { get; init; }
    public required ThemeRgbaColor HudOverlayBorder { get; init; }

    // Custom-drawn Canvases
    public required ThemeRgbaColor CanvasBackground { get; init; }
    public required ThemeRgbaColor CanvasGridMinor { get; init; }
    public required ThemeRgbaColor CanvasGridMajor { get; init; }

    // Timeline Sequencer — Chrome & Headers
    public required ThemeRgbaColor TimelineRulerBg { get; init; }
    public required ThemeRgbaColor TimelineRulerBorder { get; init; }
    public required ThemeRgbaColor TimelineRulerTickMajor { get; init; }
    public required ThemeRgbaColor TimelineRulerTickMinor { get; init; }
    public required ThemeRgbaColor TimelineRulerText { get; init; }
    public required ThemeRgbaColor TimelineRowEven { get; init; }
    public required ThemeRgbaColor TimelineRowOdd { get; init; }
    public required ThemeRgbaColor TimelinePlayhead { get; init; }
    public required ThemeRgbaColor TimelineEndMarker { get; init; }
    public required ThemeRgbaColor TimelineSelectionBorder { get; init; }
    public required ThemeRgbaColor TimelineCrossfadeBar { get; init; }
    public required ThemeRgbaColor TimelineDropFill { get; init; }
    public required ThemeRgbaColor TimelineDropBorder { get; init; }

    public required ThemeRgbaColor TimelineHeaderBgCamera { get; init; }
    public required ThemeRgbaColor TimelineHeaderBgEnvironment { get; init; }
    public required ThemeRgbaColor TimelineHeaderBgAudio { get; init; }
    public required ThemeRgbaColor TimelineHeaderBgScenery { get; init; }
    public required ThemeRgbaColor TimelineHeaderBgRagdoll { get; init; }
    public required ThemeRgbaColor TimelineHeaderBgTransform { get; init; }

    public required ThemeRgbaColor TimelineHeaderTextCamera { get; init; }
    public required ThemeRgbaColor TimelineHeaderTextEnvironment { get; init; }
    public required ThemeRgbaColor TimelineHeaderTextAudio { get; init; }
    public required ThemeRgbaColor TimelineHeaderTextScenery { get; init; }
    public required ThemeRgbaColor TimelineHeaderTextRagdoll { get; init; }
    public required ThemeRgbaColor TimelineHeaderTextTransform { get; init; }
    public required ThemeRgbaColor TimelineHeaderTextParts { get; init; }

    // Timeline Sequencer — Clips & Lane Tints
    public required ThemeRgbaColor TimelineClipEnter { get; init; }
    public required ThemeRgbaColor TimelineClipMain { get; init; }
    public required ThemeRgbaColor TimelineClipExit { get; init; }
    public required ThemeRgbaColor TimelineClipBridge { get; init; }
    public required ThemeRgbaColor TimelineClipCamera { get; init; }
    public required ThemeRgbaColor TimelineClipCameraDisabled { get; init; }
    public required ThemeRgbaColor TimelineClipEnvironment { get; init; }
    public required ThemeRgbaColor TimelineClipAudio { get; init; }
    public required ThemeRgbaColor TimelineClipAudioMuted { get; init; }
    public required ThemeRgbaColor TimelineClipRagdoll { get; init; }
    public required ThemeRgbaColor TimelineClipRagdollDisabled { get; init; }
    public required ThemeRgbaColor TimelineClipCueBoth { get; init; }
    public required ThemeRgbaColor TimelineClipCuePhysics { get; init; }
    public required ThemeRgbaColor TimelineClipCueMesh { get; init; }
    public required ThemeRgbaColor TimelineClipTransformMove { get; init; }
    public required ThemeRgbaColor TimelineClipTransformRotate { get; init; }
    public required ThemeRgbaColor TimelineClipTransformScale { get; init; }
    public required ThemeRgbaColor TimelineClipTransformMulti { get; init; }
    public required ThemeRgbaColor TimelineLaneTintScenery { get; init; }
    public required ThemeRgbaColor TimelineLaneTintTransform { get; init; }
    public required ThemeRgbaColor TimelineLaneTintCues { get; init; }
    public required ThemeRgbaColor TimelineLaneTintRagdoll { get; init; }
    public required ThemeRgbaColor TimelineLaneTintEnvStylized { get; init; }
    public required ThemeRgbaColor TimelineLaneTintEnvPbr { get; init; }

    // Scene Flow Graph
    public required ThemeRgbaColor GraphCategoryIdle { get; init; }
    public required ThemeRgbaColor GraphCategoryLocomotion { get; init; }
    public required ThemeRgbaColor GraphCategorySit { get; init; }
    public required ThemeRgbaColor GraphCategoryEmote { get; init; }
    public required ThemeRgbaColor GraphCategoryBridge { get; init; }
    public required ThemeRgbaColor GraphCategoryDefault { get; init; }
    public required ThemeRgbaColor GraphParamText { get; init; }

    // Compatibility Map
    public required ThemeRgbaColor MapGroupBg { get; init; }
    public required ThemeRgbaColor MapGroupBridgeBg { get; init; }
    public required ThemeRgbaColor MapGroupSourceBg { get; init; }
    public required ThemeRgbaColor MapGroupHopBg { get; init; }
    public required ThemeRgbaColor MapGroupTargetBg { get; init; }
    public required ThemeRgbaColor MapGroupBodyBg { get; init; }
    public required ThemeRgbaColor MapSubNodeBg { get; init; }
    public required ThemeRgbaColor MapSubNodeHoverBg { get; init; }
    public required ThemeRgbaColor MapSubNodeSelectedBg { get; init; }
    public required ThemeRgbaColor MapEdgeDefault { get; init; }
    public required ThemeRgbaColor MapEdgeParent { get; init; }
    public required ThemeRgbaColor MapEdgeDirect { get; init; }
    public required ThemeRgbaColor MapEdgeWarning { get; init; }
    public required ThemeRgbaColor MapEdgeRoute { get; init; }

    // Community Marketplace Asset Category Colors (optional defaults for v1.x *.mrtheme.json compatibility)
    public ThemeRgbaColor MarketplacePack { get; init; } = ThemeRgbaColor.FromHex("#9B8CFF");
    public ThemeRgbaColor MarketplaceModel { get; init; } = ThemeRgbaColor.FromHex("#5EC2FF");
    public ThemeRgbaColor MarketplaceProp { get; init; } = ThemeRgbaColor.FromHex("#7DD3FC");
    public ThemeRgbaColor MarketplaceAnimation { get; init; } = ThemeRgbaColor.FromHex("#5AD69D");
    public ThemeRgbaColor MarketplaceScene { get; init; } = ThemeRgbaColor.FromHex("#F5B951");
    public ThemeRgbaColor MarketplacePrefab { get; init; } = ThemeRgbaColor.FromHex("#56D4C8");
    public ThemeRgbaColor MarketplaceShader { get; init; } = ThemeRgbaColor.FromHex("#E580FF");
    public ThemeRgbaColor MarketplaceLut { get; init; } = ThemeRgbaColor.FromHex("#FF9671");
    public ThemeRgbaColor MarketplaceTheme { get; init; } = ThemeRgbaColor.FromHex("#F472B6");
    public ThemeRgbaColor MarketplaceSkybox { get; init; } = ThemeRgbaColor.FromHex("#93A8FF");
    public ThemeRgbaColor MarketplaceAudio { get; init; } = ThemeRgbaColor.FromHex("#A3E635");
}

/// <summary>
/// Metadata and fully resolved color palette for a built-in or user-defined UI theme.
/// </summary>
public sealed record WorkspaceThemeDefinition
{
    public const int CurrentSchemaVersion = 1;

    public required string Id { get; init; }
    public required string Name { get; init; }
    public string DisplayNameKey { get; init; } = string.Empty;
    public string Author { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string BaseThemeId { get; init; } = BuiltInWorkspaceThemes.DarkId;
    public bool IsBuiltIn { get; init; }
    public bool IsLight { get; init; }
    public bool IsHighContrast { get; init; }
    public string? SourceFilePath { get; init; }
    public required WorkspaceThemePaletteData Palette { get; init; }
}

/// <summary>
/// Descriptor for a single color token inside <see cref="WorkspaceThemePaletteData"/>.
/// </summary>
public sealed record WorkspaceThemeTokenDescriptor(
    string Key,
    string DisplayName,
    ThemeTokenCategory Category,
    bool IsCore,
    Func<WorkspaceThemePaletteData, ThemeRgbaColor> Get,
    Func<WorkspaceThemePaletteData, ThemeRgbaColor, WorkspaceThemePaletteData> Set);

/// <summary>
/// JSON serialization DTO for <c>*.mrtheme.json</c> user theme files.
/// </summary>
public sealed class CustomThemeJsonDocument
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = WorkspaceThemeDefinition.CurrentSchemaVersion;

    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("author")]
    public string? Author { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("base_theme")]
    public string? BaseTheme { get; set; }

    [JsonPropertyName("is_light")]
    public bool? IsLight { get; set; }

    [JsonPropertyName("is_high_contrast")]
    public bool? IsHighContrast { get; set; }

    [JsonPropertyName("colors")]
    public Dictionary<string, string>? Colors { get; set; }
}

/// <summary>
/// Canonical catalog of all 116 theme color tokens with lookup, override application, and minimal-diff export.
/// </summary>
public static class WorkspaceThemeTokenCatalog
{
    public static IReadOnlyList<WorkspaceThemeTokenDescriptor> All { get; } = BuildCatalog();
    public static IReadOnlyList<WorkspaceThemeTokenDescriptor> CoreTokens { get; } =
        All.Where(t => t.IsCore).ToArray();

    private static readonly Dictionary<string, WorkspaceThemeTokenDescriptor> ByNormalizedKey = BuildLookup(All);

    public static bool TryGet(string? key, out WorkspaceThemeTokenDescriptor descriptor)
    {
        descriptor = null!;
        if (string.IsNullOrWhiteSpace(key))
            return false;

        return ByNormalizedKey.TryGetValue(NormalizeLookupKey(key), out descriptor!);
    }

    public static WorkspaceThemePaletteData ApplyOverrides(
        WorkspaceThemePaletteData basePalette,
        IReadOnlyDictionary<string, ThemeRgbaColor> overrides)
    {
        ArgumentNullException.ThrowIfNull(basePalette);
        ArgumentNullException.ThrowIfNull(overrides);

        var result = basePalette;
        foreach (var (key, color) in overrides)
        {
            if (TryGet(key, out var desc))
                result = desc.Set(result, color);
        }

        return result;
    }

    public static Dictionary<string, string> ComputeDiff(
        WorkspaceThemePaletteData basePalette,
        WorkspaceThemePaletteData targetPalette)
    {
        ArgumentNullException.ThrowIfNull(basePalette);
        ArgumentNullException.ThrowIfNull(targetPalette);

        var diff = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var token in All)
        {
            var baseColor = token.Get(basePalette);
            var targetColor = token.Get(targetPalette);
            if (!baseColor.NearlyEquals(targetColor))
                diff[token.Key] = targetColor.ToHex();
        }

        return diff;
    }

    public static Dictionary<string, string> ToHexDictionary(WorkspaceThemePaletteData palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        var map = new Dictionary<string, string>(All.Count, StringComparer.Ordinal);
        foreach (var token in All)
            map[token.Key] = token.Get(palette).ToHex();
        return map;
    }

    private static string NormalizeLookupKey(string key)
    {
        Span<char> buffer = stackalloc char[key.Length];
        var written = 0;
        foreach (var ch in key)
        {
            if (ch is '_' or '-' or ' ')
                continue;
            buffer[written++] = char.ToLowerInvariant(ch);
        }

        return new string(buffer[..written]);
    }

    private static Dictionary<string, WorkspaceThemeTokenDescriptor> BuildLookup(
        IReadOnlyList<WorkspaceThemeTokenDescriptor> tokens)
    {
        var map = new Dictionary<string, WorkspaceThemeTokenDescriptor>(tokens.Count, StringComparer.Ordinal);
        foreach (var token in tokens)
            map[NormalizeLookupKey(token.Key)] = token;
        return map;
    }

    private static WorkspaceThemeTokenDescriptor Token(
        string key,
        string displayName,
        ThemeTokenCategory category,
        bool isCore,
        Func<WorkspaceThemePaletteData, ThemeRgbaColor> get,
        Func<WorkspaceThemePaletteData, ThemeRgbaColor, WorkspaceThemePaletteData> set) =>
        new(key, displayName, category, isCore, get, set);

    private static IReadOnlyList<WorkspaceThemeTokenDescriptor> BuildCatalog() =>
    [
        // Surfaces
        Token("BackgroundBase", "Background Base", ThemeTokenCategory.Surfaces, true, p => p.BackgroundBase, (p, c) => p with { BackgroundBase = c }),
        Token("SurfaceRail", "Surface Rail", ThemeTokenCategory.Surfaces, true, p => p.SurfaceRail, (p, c) => p with { SurfaceRail = c }),
        Token("SurfacePanel", "Surface Panel", ThemeTokenCategory.Surfaces, true, p => p.SurfacePanel, (p, c) => p with { SurfacePanel = c }),
        Token("SurfaceElevated", "Surface Elevated", ThemeTokenCategory.Surfaces, true, p => p.SurfaceElevated, (p, c) => p with { SurfaceElevated = c }),
        Token("SurfaceHeader", "Surface Header", ThemeTokenCategory.Surfaces, true, p => p.SurfaceHeader, (p, c) => p with { SurfaceHeader = c }),
        Token("SurfaceInput", "Surface Input", ThemeTokenCategory.Surfaces, true, p => p.SurfaceInput, (p, c) => p with { SurfaceInput = c }),
        Token("SurfaceOverlayBackdrop", "Overlay Backdrop", ThemeTokenCategory.Surfaces, false, p => p.SurfaceOverlayBackdrop, (p, c) => p with { SurfaceOverlayBackdrop = c }),
        Token("ShadowColor", "Shadow Color", ThemeTokenCategory.Surfaces, false, p => p.ShadowColor, (p, c) => p with { ShadowColor = c }),

        // Controls & Borders
        Token("ButtonNormal", "Button Normal", ThemeTokenCategory.ControlsAndBorders, true, p => p.ButtonNormal, (p, c) => p with { ButtonNormal = c }),
        Token("ButtonHover", "Button Hover", ThemeTokenCategory.ControlsAndBorders, true, p => p.ButtonHover, (p, c) => p with { ButtonHover = c }),
        Token("ButtonPressed", "Button Pressed", ThemeTokenCategory.ControlsAndBorders, false, p => p.ButtonPressed, (p, c) => p with { ButtonPressed = c }),
        Token("ButtonDisabled", "Button Disabled", ThemeTokenCategory.ControlsAndBorders, false, p => p.ButtonDisabled, (p, c) => p with { ButtonDisabled = c }),
        Token("HoverPill", "Hover Pill", ThemeTokenCategory.ControlsAndBorders, false, p => p.HoverPill, (p, c) => p with { HoverPill = c }),
        Token("PressedPill", "Pressed Pill", ThemeTokenCategory.ControlsAndBorders, false, p => p.PressedPill, (p, c) => p with { PressedPill = c }),
        Token("BorderSubtle", "Border Subtle", ThemeTokenCategory.ControlsAndBorders, true, p => p.BorderSubtle, (p, c) => p with { BorderSubtle = c }),
        Token("BorderStrong", "Border Strong", ThemeTokenCategory.ControlsAndBorders, true, p => p.BorderStrong, (p, c) => p with { BorderStrong = c }),
        Token("BorderAccent", "Border Accent", ThemeTokenCategory.ControlsAndBorders, true, p => p.BorderAccent, (p, c) => p with { BorderAccent = c }),
        Token("DividerSubtle", "Divider Subtle", ThemeTokenCategory.ControlsAndBorders, false, p => p.DividerSubtle, (p, c) => p with { DividerSubtle = c }),

        // Typography & Accents
        Token("TextPrimary", "Text Primary", ThemeTokenCategory.TypographyAndAccents, true, p => p.TextPrimary, (p, c) => p with { TextPrimary = c }),
        Token("TextSecondary", "Text Secondary", ThemeTokenCategory.TypographyAndAccents, true, p => p.TextSecondary, (p, c) => p with { TextSecondary = c }),
        Token("TextMuted", "Text Muted", ThemeTokenCategory.TypographyAndAccents, true, p => p.TextMuted, (p, c) => p with { TextMuted = c }),
        Token("TextOnAccent", "Text On Accent", ThemeTokenCategory.TypographyAndAccents, true, p => p.TextOnAccent, (p, c) => p with { TextOnAccent = c }),
        Token("AccentPrimary", "Accent Primary", ThemeTokenCategory.TypographyAndAccents, true, p => p.AccentPrimary, (p, c) => p with { AccentPrimary = c }),
        Token("AccentHover", "Accent Hover", ThemeTokenCategory.TypographyAndAccents, true, p => p.AccentHover, (p, c) => p with { AccentHover = c }),
        Token("AccentSoft", "Accent Soft", ThemeTokenCategory.TypographyAndAccents, false, p => p.AccentSoft, (p, c) => p with { AccentSoft = c }),
        Token("SelectionFill", "Selection Fill", ThemeTokenCategory.TypographyAndAccents, true, p => p.SelectionFill, (p, c) => p with { SelectionFill = c }),
        Token("SelectionBorder", "Selection Border", ThemeTokenCategory.TypographyAndAccents, false, p => p.SelectionBorder, (p, c) => p with { SelectionBorder = c }),

        // Statuses, Scrollbars & Overlays
        Token("SeverityError", "Severity Error", ThemeTokenCategory.StatusesAndOverlays, true, p => p.SeverityError, (p, c) => p with { SeverityError = c }),
        Token("SeverityWarning", "Severity Warning", ThemeTokenCategory.StatusesAndOverlays, true, p => p.SeverityWarning, (p, c) => p with { SeverityWarning = c }),
        Token("SeverityInfo", "Severity Info", ThemeTokenCategory.StatusesAndOverlays, true, p => p.SeverityInfo, (p, c) => p with { SeverityInfo = c }),
        Token("SeveritySuccess", "Severity Success", ThemeTokenCategory.StatusesAndOverlays, true, p => p.SeveritySuccess, (p, c) => p with { SeveritySuccess = c }),
        Token("WarningBannerBg", "Warning Banner Background", ThemeTokenCategory.StatusesAndOverlays, false, p => p.WarningBannerBg, (p, c) => p with { WarningBannerBg = c }),
        Token("BadgeBackground", "Badge Background", ThemeTokenCategory.StatusesAndOverlays, false, p => p.BadgeBackground, (p, c) => p with { BadgeBackground = c }),
        Token("ScrollbarTrack", "Scrollbar Track", ThemeTokenCategory.StatusesAndOverlays, false, p => p.ScrollbarTrack, (p, c) => p with { ScrollbarTrack = c }),
        Token("ScrollbarThumb", "Scrollbar Thumb", ThemeTokenCategory.StatusesAndOverlays, false, p => p.ScrollbarThumb, (p, c) => p with { ScrollbarThumb = c }),
        Token("ScrollbarThumbHover", "Scrollbar Thumb Hover", ThemeTokenCategory.StatusesAndOverlays, false, p => p.ScrollbarThumbHover, (p, c) => p with { ScrollbarThumbHover = c }),
        Token("DropZoneFill", "Dock Drop Zone Fill", ThemeTokenCategory.StatusesAndOverlays, false, p => p.DropZoneFill, (p, c) => p with { DropZoneFill = c }),
        Token("DropZoneFillHover", "Dock Drop Zone Hover", ThemeTokenCategory.StatusesAndOverlays, false, p => p.DropZoneFillHover, (p, c) => p with { DropZoneFillHover = c }),
        Token("DropZoneBorder", "Dock Drop Zone Border", ThemeTokenCategory.StatusesAndOverlays, false, p => p.DropZoneBorder, (p, c) => p with { DropZoneBorder = c }),
        Token("DropZoneBorderHover", "Dock Drop Zone Border Hover", ThemeTokenCategory.StatusesAndOverlays, false, p => p.DropZoneBorderHover, (p, c) => p with { DropZoneBorderHover = c }),
        Token("HudOverlayBg", "Viewport HUD Background", ThemeTokenCategory.StatusesAndOverlays, false, p => p.HudOverlayBg, (p, c) => p with { HudOverlayBg = c }),
        Token("HudOverlayBorder", "Viewport HUD Border", ThemeTokenCategory.StatusesAndOverlays, false, p => p.HudOverlayBorder, (p, c) => p with { HudOverlayBorder = c }),

        // Canvases
        Token("CanvasBackground", "Canvas Background", ThemeTokenCategory.Canvases, true, p => p.CanvasBackground, (p, c) => p with { CanvasBackground = c }),
        Token("CanvasGridMinor", "Canvas Grid Minor", ThemeTokenCategory.Canvases, false, p => p.CanvasGridMinor, (p, c) => p with { CanvasGridMinor = c }),
        Token("CanvasGridMajor", "Canvas Grid Major", ThemeTokenCategory.Canvases, false, p => p.CanvasGridMajor, (p, c) => p with { CanvasGridMajor = c }),

        // Timeline Chrome & Headers
        Token("TimelineRulerBg", "Timeline Ruler Background", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineRulerBg, (p, c) => p with { TimelineRulerBg = c }),
        Token("TimelineRulerBorder", "Timeline Ruler Border", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineRulerBorder, (p, c) => p with { TimelineRulerBorder = c }),
        Token("TimelineRulerTickMajor", "Timeline Ruler Major Tick", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineRulerTickMajor, (p, c) => p with { TimelineRulerTickMajor = c }),
        Token("TimelineRulerTickMinor", "Timeline Ruler Minor Tick", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineRulerTickMinor, (p, c) => p with { TimelineRulerTickMinor = c }),
        Token("TimelineRulerText", "Timeline Ruler Text", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineRulerText, (p, c) => p with { TimelineRulerText = c }),
        Token("TimelineRowEven", "Timeline Row Even", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineRowEven, (p, c) => p with { TimelineRowEven = c }),
        Token("TimelineRowOdd", "Timeline Row Odd", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineRowOdd, (p, c) => p with { TimelineRowOdd = c }),
        Token("TimelinePlayhead", "Timeline Playhead", ThemeTokenCategory.TimelineChrome, true, p => p.TimelinePlayhead, (p, c) => p with { TimelinePlayhead = c }),
        Token("TimelineEndMarker", "Timeline End Marker", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineEndMarker, (p, c) => p with { TimelineEndMarker = c }),
        Token("TimelineSelectionBorder", "Timeline Selection Border", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineSelectionBorder, (p, c) => p with { TimelineSelectionBorder = c }),
        Token("TimelineCrossfadeBar", "Timeline Crossfade Bar", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineCrossfadeBar, (p, c) => p with { TimelineCrossfadeBar = c }),
        Token("TimelineDropFill", "Timeline Drop Fill", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineDropFill, (p, c) => p with { TimelineDropFill = c }),
        Token("TimelineDropBorder", "Timeline Drop Border", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineDropBorder, (p, c) => p with { TimelineDropBorder = c }),
        Token("TimelineHeaderBgCamera", "Header Bg: Camera", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderBgCamera, (p, c) => p with { TimelineHeaderBgCamera = c }),
        Token("TimelineHeaderBgEnvironment", "Header Bg: Environment", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderBgEnvironment, (p, c) => p with { TimelineHeaderBgEnvironment = c }),
        Token("TimelineHeaderBgAudio", "Header Bg: Audio", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderBgAudio, (p, c) => p with { TimelineHeaderBgAudio = c }),
        Token("TimelineHeaderBgScenery", "Header Bg: Scenery", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderBgScenery, (p, c) => p with { TimelineHeaderBgScenery = c }),
        Token("TimelineHeaderBgRagdoll", "Header Bg: Ragdoll", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderBgRagdoll, (p, c) => p with { TimelineHeaderBgRagdoll = c }),
        Token("TimelineHeaderBgTransform", "Header Bg: Transform", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderBgTransform, (p, c) => p with { TimelineHeaderBgTransform = c }),
        Token("TimelineHeaderTextCamera", "Header Text: Camera", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderTextCamera, (p, c) => p with { TimelineHeaderTextCamera = c }),
        Token("TimelineHeaderTextEnvironment", "Header Text: Environment", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderTextEnvironment, (p, c) => p with { TimelineHeaderTextEnvironment = c }),
        Token("TimelineHeaderTextAudio", "Header Text: Audio", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderTextAudio, (p, c) => p with { TimelineHeaderTextAudio = c }),
        Token("TimelineHeaderTextScenery", "Header Text: Scenery", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderTextScenery, (p, c) => p with { TimelineHeaderTextScenery = c }),
        Token("TimelineHeaderTextRagdoll", "Header Text: Ragdoll", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderTextRagdoll, (p, c) => p with { TimelineHeaderTextRagdoll = c }),
        Token("TimelineHeaderTextTransform", "Header Text: Transform", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderTextTransform, (p, c) => p with { TimelineHeaderTextTransform = c }),
        Token("TimelineHeaderTextParts", "Header Text: Body Parts", ThemeTokenCategory.TimelineChrome, false, p => p.TimelineHeaderTextParts, (p, c) => p with { TimelineHeaderTextParts = c }),

        // Timeline Clips & Lane Tints
        Token("TimelineClipEnter", "Clip: Enter Phase", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipEnter, (p, c) => p with { TimelineClipEnter = c }),
        Token("TimelineClipMain", "Clip: Main Phase", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipMain, (p, c) => p with { TimelineClipMain = c }),
        Token("TimelineClipExit", "Clip: Exit Phase", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipExit, (p, c) => p with { TimelineClipExit = c }),
        Token("TimelineClipBridge", "Clip: Bridge", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipBridge, (p, c) => p with { TimelineClipBridge = c }),
        Token("TimelineClipCamera", "Clip: Camera", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipCamera, (p, c) => p with { TimelineClipCamera = c }),
        Token("TimelineClipCameraDisabled", "Clip: Camera (Disabled)", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipCameraDisabled, (p, c) => p with { TimelineClipCameraDisabled = c }),
        Token("TimelineClipEnvironment", "Clip: Environment", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipEnvironment, (p, c) => p with { TimelineClipEnvironment = c }),
        Token("TimelineClipAudio", "Clip: Audio", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipAudio, (p, c) => p with { TimelineClipAudio = c }),
        Token("TimelineClipAudioMuted", "Clip: Audio (Muted)", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipAudioMuted, (p, c) => p with { TimelineClipAudioMuted = c }),
        Token("TimelineClipRagdoll", "Clip: Ragdoll", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipRagdoll, (p, c) => p with { TimelineClipRagdoll = c }),
        Token("TimelineClipRagdollDisabled", "Clip: Ragdoll (Disabled)", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipRagdollDisabled, (p, c) => p with { TimelineClipRagdollDisabled = c }),
        Token("TimelineClipCueBoth", "Clip: Cue (Physics + Mesh)", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipCueBoth, (p, c) => p with { TimelineClipCueBoth = c }),
        Token("TimelineClipCuePhysics", "Clip: Cue (Physics)", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipCuePhysics, (p, c) => p with { TimelineClipCuePhysics = c }),
        Token("TimelineClipCueMesh", "Clip: Cue (Mesh)", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipCueMesh, (p, c) => p with { TimelineClipCueMesh = c }),
        Token("TimelineClipTransformMove", "Clip: Transform Move", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipTransformMove, (p, c) => p with { TimelineClipTransformMove = c }),
        Token("TimelineClipTransformRotate", "Clip: Transform Rotate", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipTransformRotate, (p, c) => p with { TimelineClipTransformRotate = c }),
        Token("TimelineClipTransformScale", "Clip: Transform Scale", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipTransformScale, (p, c) => p with { TimelineClipTransformScale = c }),
        Token("TimelineClipTransformMulti", "Clip: Transform Multi", ThemeTokenCategory.TimelineClips, false, p => p.TimelineClipTransformMulti, (p, c) => p with { TimelineClipTransformMulti = c }),
        Token("TimelineLaneTintScenery", "Lane Tint: Scenery", ThemeTokenCategory.TimelineClips, false, p => p.TimelineLaneTintScenery, (p, c) => p with { TimelineLaneTintScenery = c }),
        Token("TimelineLaneTintTransform", "Lane Tint: Transform", ThemeTokenCategory.TimelineClips, false, p => p.TimelineLaneTintTransform, (p, c) => p with { TimelineLaneTintTransform = c }),
        Token("TimelineLaneTintCues", "Lane Tint: Cues", ThemeTokenCategory.TimelineClips, false, p => p.TimelineLaneTintCues, (p, c) => p with { TimelineLaneTintCues = c }),
        Token("TimelineLaneTintRagdoll", "Lane Tint: Ragdoll", ThemeTokenCategory.TimelineClips, false, p => p.TimelineLaneTintRagdoll, (p, c) => p with { TimelineLaneTintRagdoll = c }),
        Token("TimelineLaneTintEnvStylized", "Lane Tint: Stylized", ThemeTokenCategory.TimelineClips, false, p => p.TimelineLaneTintEnvStylized, (p, c) => p with { TimelineLaneTintEnvStylized = c }),
        Token("TimelineLaneTintEnvPbr", "Lane Tint: PBR", ThemeTokenCategory.TimelineClips, false, p => p.TimelineLaneTintEnvPbr, (p, c) => p with { TimelineLaneTintEnvPbr = c }),

        // Scene Flow Graph
        Token("GraphCategoryIdle", "Graph Category: Idle", ThemeTokenCategory.SceneFlowGraph, false, p => p.GraphCategoryIdle, (p, c) => p with { GraphCategoryIdle = c }),
        Token("GraphCategoryLocomotion", "Graph Category: Locomotion", ThemeTokenCategory.SceneFlowGraph, false, p => p.GraphCategoryLocomotion, (p, c) => p with { GraphCategoryLocomotion = c }),
        Token("GraphCategorySit", "Graph Category: Sit", ThemeTokenCategory.SceneFlowGraph, false, p => p.GraphCategorySit, (p, c) => p with { GraphCategorySit = c }),
        Token("GraphCategoryEmote", "Graph Category: Emote", ThemeTokenCategory.SceneFlowGraph, false, p => p.GraphCategoryEmote, (p, c) => p with { GraphCategoryEmote = c }),
        Token("GraphCategoryBridge", "Graph Category: Bridge", ThemeTokenCategory.SceneFlowGraph, false, p => p.GraphCategoryBridge, (p, c) => p with { GraphCategoryBridge = c }),
        Token("GraphCategoryDefault", "Graph Category: Default", ThemeTokenCategory.SceneFlowGraph, false, p => p.GraphCategoryDefault, (p, c) => p with { GraphCategoryDefault = c }),
        Token("GraphParamText", "Graph Parameter Text", ThemeTokenCategory.SceneFlowGraph, false, p => p.GraphParamText, (p, c) => p with { GraphParamText = c }),

        // Compatibility Map
        Token("MapGroupBg", "Map Group Background", ThemeTokenCategory.CompatibilityMap, false, p => p.MapGroupBg, (p, c) => p with { MapGroupBg = c }),
        Token("MapGroupBridgeBg", "Map Group Bridge Bg", ThemeTokenCategory.CompatibilityMap, false, p => p.MapGroupBridgeBg, (p, c) => p with { MapGroupBridgeBg = c }),
        Token("MapGroupSourceBg", "Map Group Source Bg", ThemeTokenCategory.CompatibilityMap, false, p => p.MapGroupSourceBg, (p, c) => p with { MapGroupSourceBg = c }),
        Token("MapGroupHopBg", "Map Group Hop Bg", ThemeTokenCategory.CompatibilityMap, false, p => p.MapGroupHopBg, (p, c) => p with { MapGroupHopBg = c }),
        Token("MapGroupTargetBg", "Map Group Target Bg", ThemeTokenCategory.CompatibilityMap, false, p => p.MapGroupTargetBg, (p, c) => p with { MapGroupTargetBg = c }),
        Token("MapGroupBodyBg", "Map Group Body Bg", ThemeTokenCategory.CompatibilityMap, false, p => p.MapGroupBodyBg, (p, c) => p with { MapGroupBodyBg = c }),
        Token("MapSubNodeBg", "Map Sub-Node Background", ThemeTokenCategory.CompatibilityMap, false, p => p.MapSubNodeBg, (p, c) => p with { MapSubNodeBg = c }),
        Token("MapSubNodeHoverBg", "Map Sub-Node Hover", ThemeTokenCategory.CompatibilityMap, false, p => p.MapSubNodeHoverBg, (p, c) => p with { MapSubNodeHoverBg = c }),
        Token("MapSubNodeSelectedBg", "Map Sub-Node Selected", ThemeTokenCategory.CompatibilityMap, false, p => p.MapSubNodeSelectedBg, (p, c) => p with { MapSubNodeSelectedBg = c }),
        Token("MapEdgeDefault", "Map Edge Default", ThemeTokenCategory.CompatibilityMap, false, p => p.MapEdgeDefault, (p, c) => p with { MapEdgeDefault = c }),
        Token("MapEdgeParent", "Map Edge Parent", ThemeTokenCategory.CompatibilityMap, false, p => p.MapEdgeParent, (p, c) => p with { MapEdgeParent = c }),
        Token("MapEdgeDirect", "Map Edge Direct", ThemeTokenCategory.CompatibilityMap, false, p => p.MapEdgeDirect, (p, c) => p with { MapEdgeDirect = c }),
        Token("MapEdgeWarning", "Map Edge Warning", ThemeTokenCategory.CompatibilityMap, false, p => p.MapEdgeWarning, (p, c) => p with { MapEdgeWarning = c }),
        Token("MapEdgeRoute", "Map Edge Route", ThemeTokenCategory.CompatibilityMap, false, p => p.MapEdgeRoute, (p, c) => p with { MapEdgeRoute = c }),

        // Community Marketplace Category Colors
        Token("MarketplacePack", "Marketplace: Pack", ThemeTokenCategory.Marketplace, false, p => p.MarketplacePack, (p, c) => p with { MarketplacePack = c }),
        Token("MarketplaceModel", "Marketplace: Model", ThemeTokenCategory.Marketplace, false, p => p.MarketplaceModel, (p, c) => p with { MarketplaceModel = c }),
        Token("MarketplaceProp", "Marketplace: Prop", ThemeTokenCategory.Marketplace, false, p => p.MarketplaceProp, (p, c) => p with { MarketplaceProp = c }),
        Token("MarketplaceAnimation", "Marketplace: Animation", ThemeTokenCategory.Marketplace, false, p => p.MarketplaceAnimation, (p, c) => p with { MarketplaceAnimation = c }),
        Token("MarketplaceScene", "Marketplace: Scene", ThemeTokenCategory.Marketplace, false, p => p.MarketplaceScene, (p, c) => p with { MarketplaceScene = c }),
        Token("MarketplacePrefab", "Marketplace: Prefab", ThemeTokenCategory.Marketplace, false, p => p.MarketplacePrefab, (p, c) => p with { MarketplacePrefab = c }),
        Token("MarketplaceShader", "Marketplace: Shader", ThemeTokenCategory.Marketplace, false, p => p.MarketplaceShader, (p, c) => p with { MarketplaceShader = c }),
        Token("MarketplaceLut", "Marketplace: LUT", ThemeTokenCategory.Marketplace, false, p => p.MarketplaceLut, (p, c) => p with { MarketplaceLut = c }),
        Token("MarketplaceTheme", "Marketplace: Theme", ThemeTokenCategory.Marketplace, false, p => p.MarketplaceTheme, (p, c) => p with { MarketplaceTheme = c }),
        Token("MarketplaceSkybox", "Marketplace: Skybox", ThemeTokenCategory.Marketplace, false, p => p.MarketplaceSkybox, (p, c) => p with { MarketplaceSkybox = c }),
        Token("MarketplaceAudio", "Marketplace: Audio", ThemeTokenCategory.Marketplace, false, p => p.MarketplaceAudio, (p, c) => p with { MarketplaceAudio = c })
    ];
}

/// <summary>
/// Built-in studio themes: Dark Studio, Light Studio, and Accessibility High Contrast.
/// </summary>
public static class BuiltInWorkspaceThemes
{
    public const string DarkId = "dark";
    public const string LightId = "light";
    public const string HighContrastId = "high-contrast";

    public static WorkspaceThemeDefinition Dark { get; } = new()
    {
        Id = DarkId,
        Name = "Dark Studio",
        DisplayNameKey = "theme.dark",
        Author = "Modular Render",
        Description = "Refined built-in dark studio palette inspired by IntelliJ New UI and Blender.",
        BaseThemeId = DarkId,
        IsBuiltIn = true,
        IsLight = false,
        IsHighContrast = false,
        Palette = new WorkspaceThemePaletteData
        {
            BackgroundBase = new(0.118f, 0.122f, 0.133f, 1f),
            SurfaceRail = new(0.169f, 0.176f, 0.188f, 1f),
            SurfacePanel = new(0.141f, 0.149f, 0.165f, 1f),
            SurfaceElevated = new(0.176f, 0.188f, 0.212f, 1f),
            SurfaceHeader = new(0.169f, 0.176f, 0.188f, 1f),
            SurfaceInput = new(0.106f, 0.114f, 0.125f, 1f),
            SurfaceOverlayBackdrop = new(0.04f, 0.05f, 0.07f, 0.76f),
            ShadowColor = new(0f, 0f, 0f, 0.42f),

            ButtonNormal = new(0.204f, 0.216f, 0.243f, 1f),
            ButtonHover = new(0.247f, 0.263f, 0.298f, 1f),
            ButtonPressed = new(0.180f, 0.263f, 0.431f, 1f),
            ButtonDisabled = new(0.157f, 0.165f, 0.184f, 0.72f),
            HoverPill = new(1f, 1f, 1f, 0.08f),
            PressedPill = new(0.208f, 0.455f, 0.941f, 0.28f),

            BorderSubtle = new(0.224f, 0.231f, 0.251f, 1f),
            BorderStrong = new(0.306f, 0.318f, 0.345f, 1f),
            BorderAccent = new(0.275f, 0.498f, 0.949f, 0.95f),
            DividerSubtle = new(0.196f, 0.208f, 0.227f, 1f),

            TextPrimary = new(0.875f, 0.886f, 0.906f, 1f),
            TextSecondary = new(0.659f, 0.682f, 0.741f, 1f),
            TextMuted = new(0.478f, 0.498f, 0.533f, 1f),
            TextOnAccent = new(0.98f, 0.99f, 1.0f, 1f),

            AccentPrimary = new(0.208f, 0.455f, 0.941f, 1f),
            AccentHover = new(0.329f, 0.541f, 0.969f, 1f),
            AccentSoft = new(0.208f, 0.455f, 0.941f, 0.22f),
            SelectionFill = new(0.208f, 0.455f, 0.941f, 0.24f),
            SelectionBorder = new(0.329f, 0.541f, 0.969f, 0.95f),

            SeverityError = new(0.969f, 0.329f, 0.392f, 1f),
            SeverityWarning = new(0.910f, 0.686f, 0.275f, 1f),
            SeverityInfo = new(0.337f, 0.659f, 0.961f, 1f),
            SeveritySuccess = new(0.373f, 0.722f, 0.478f, 1f),
            WarningBannerBg = new(0.227f, 0.180f, 0.086f, 1f),
            BadgeBackground = new(0.235f, 0.251f, 0.286f, 1f),

            ScrollbarTrack = new(0f, 0f, 0f, 0f),
            ScrollbarThumb = new(0.42f, 0.44f, 0.49f, 0.52f),
            ScrollbarThumbHover = new(0.56f, 0.59f, 0.66f, 0.85f),

            DropZoneFill = new(0.208f, 0.455f, 0.941f, 0.16f),
            DropZoneFillHover = new(0.208f, 0.455f, 0.941f, 0.34f),
            DropZoneBorder = new(0.329f, 0.541f, 0.969f, 0.72f),
            DropZoneBorderHover = new(0.45f, 0.68f, 1.0f, 0.98f),
            HudOverlayBg = new(0.118f, 0.125f, 0.145f, 0.90f),
            HudOverlayBorder = new(0.329f, 0.541f, 0.969f, 0.88f),

            CanvasBackground = new(0.106f, 0.114f, 0.125f, 1f),
            CanvasGridMinor = new(0.224f, 0.235f, 0.263f, 0.30f),
            CanvasGridMajor = new(0.255f, 0.271f, 0.306f, 0.58f),

            TimelineRulerBg = new(0.157f, 0.165f, 0.184f, 1f),
            TimelineRulerBorder = new(0.267f, 0.282f, 0.314f, 1f),
            TimelineRulerTickMajor = new(0.52f, 0.56f, 0.63f, 0.90f),
            TimelineRulerTickMinor = new(0.35f, 0.38f, 0.44f, 0.70f),
            TimelineRulerText = new(0.75f, 0.78f, 0.84f, 1f),
            TimelineRowEven = new(0f, 0f, 0f, 0f),
            TimelineRowOdd = new(1f, 1f, 1f, 0.025f),
            TimelinePlayhead = new(0.95f, 0.36f, 0.36f, 1f),
            TimelineEndMarker = new(0.91f, 0.65f, 0.27f, 0.72f),
            TimelineSelectionBorder = new(0.98f, 0.84f, 0.34f, 1f),
            TimelineCrossfadeBar = new(0.98f, 0.88f, 0.42f, 0.88f),
            TimelineDropFill = new(0.208f, 0.455f, 0.941f, 0.20f),
            TimelineDropBorder = new(0.38f, 0.72f, 1.0f, 0.92f),

            TimelineHeaderBgCamera = new(0.165f, 0.155f, 0.205f, 1f),
            TimelineHeaderBgEnvironment = new(0.180f, 0.172f, 0.145f, 1f),
            TimelineHeaderBgAudio = new(0.137f, 0.176f, 0.172f, 1f),
            TimelineHeaderBgScenery = new(0.137f, 0.180f, 0.157f, 1f),
            TimelineHeaderBgRagdoll = new(0.196f, 0.153f, 0.141f, 1f),
            TimelineHeaderBgTransform = new(0.137f, 0.176f, 0.216f, 1f),

            TimelineHeaderTextCamera = new(0.84f, 0.72f, 0.96f, 1f),
            TimelineHeaderTextEnvironment = new(0.94f, 0.82f, 0.48f, 1f),
            TimelineHeaderTextAudio = new(0.52f, 0.88f, 0.80f, 1f),
            TimelineHeaderTextScenery = new(0.52f, 0.88f, 0.66f, 1f),
            TimelineHeaderTextRagdoll = new(0.95f, 0.65f, 0.42f, 1f),
            TimelineHeaderTextTransform = new(0.52f, 0.82f, 0.96f, 1f),
            TimelineHeaderTextParts = new(0.50f, 0.84f, 0.80f, 1f),

            TimelineClipEnter = new(0.22f, 0.45f, 0.66f, 0.92f),
            TimelineClipMain = new(0.22f, 0.53f, 0.40f, 0.92f),
            TimelineClipExit = new(0.64f, 0.42f, 0.24f, 0.92f),
            TimelineClipBridge = new(0.47f, 0.33f, 0.68f, 0.92f),
            TimelineClipCamera = new(0.44f, 0.29f, 0.60f, 0.92f),
            TimelineClipCameraDisabled = new(0.26f, 0.25f, 0.30f, 0.72f),
            TimelineClipEnvironment = new(0.62f, 0.47f, 0.20f, 0.88f),
            TimelineClipAudio = new(0.18f, 0.47f, 0.44f, 0.90f),
            TimelineClipAudioMuted = new(0.23f, 0.26f, 0.27f, 0.72f),
            TimelineClipRagdoll = new(0.72f, 0.35f, 0.22f, 0.90f),
            TimelineClipRagdollDisabled = new(0.32f, 0.28f, 0.28f, 0.68f),
            TimelineClipCueBoth = new(0.24f, 0.48f, 0.56f, 0.92f),
            TimelineClipCuePhysics = new(0.25f, 0.52f, 0.40f, 0.92f),
            TimelineClipCueMesh = new(0.32f, 0.43f, 0.64f, 0.92f),
            TimelineClipTransformMove = new(0.22f, 0.46f, 0.70f, 0.92f),
            TimelineClipTransformRotate = new(0.25f, 0.52f, 0.38f, 0.92f),
            TimelineClipTransformScale = new(0.62f, 0.42f, 0.22f, 0.92f),
            TimelineClipTransformMulti = new(0.24f, 0.50f, 0.66f, 0.92f),
            TimelineLaneTintScenery = new(0.18f, 0.56f, 0.42f, 0.26f),
            TimelineLaneTintTransform = new(0.16f, 0.30f, 0.42f, 0.28f),
            TimelineLaneTintCues = new(0.16f, 0.30f, 0.32f, 0.28f),
            TimelineLaneTintRagdoll = new(0.34f, 0.18f, 0.14f, 0.28f),
            TimelineLaneTintEnvStylized = new(0.20f, 0.36f, 0.50f, 0.32f),
            TimelineLaneTintEnvPbr = new(0.40f, 0.30f, 0.16f, 0.32f),

            GraphCategoryIdle = new(0.38f, 0.70f, 0.96f, 1f),
            GraphCategoryLocomotion = new(0.34f, 0.78f, 0.58f, 1f),
            GraphCategorySit = new(0.92f, 0.68f, 0.30f, 1f),
            GraphCategoryEmote = new(0.92f, 0.46f, 0.56f, 1f),
            GraphCategoryBridge = new(0.72f, 0.52f, 0.96f, 1f),
            GraphCategoryDefault = new(0.58f, 0.72f, 0.86f, 1f),
            GraphParamText = new(0.56f, 0.84f, 0.72f, 1f),

            MapGroupBg = new(0.173f, 0.200f, 0.247f, 0.96f),
            MapGroupBridgeBg = new(0.255f, 0.196f, 0.345f, 0.96f),
            MapGroupSourceBg = new(0.176f, 0.345f, 0.529f, 0.98f),
            MapGroupHopBg = new(0.451f, 0.345f, 0.145f, 0.96f),
            MapGroupTargetBg = new(0.176f, 0.400f, 0.314f, 0.96f),
            MapGroupBodyBg = new(0.125f, 0.137f, 0.161f, 0.92f),
            MapSubNodeBg = new(0.161f, 0.180f, 0.216f, 0.96f),
            MapSubNodeHoverBg = new(0.224f, 0.255f, 0.314f, 0.98f),
            MapSubNodeSelectedBg = new(0.188f, 0.369f, 0.569f, 0.98f),
            MapEdgeDefault = new(0.46f, 0.52f, 0.60f, 0.38f),
            MapEdgeParent = new(0.36f, 0.62f, 0.86f, 0.50f),
            MapEdgeDirect = new(0.36f, 0.86f, 0.70f, 0.90f),
            MapEdgeWarning = new(0.93f, 0.64f, 0.26f, 0.82f),
            MapEdgeRoute = new(0.98f, 0.82f, 0.30f, 0.98f),

            MarketplacePack = ThemeRgbaColor.FromHex("#9B8CFF"),
            MarketplaceModel = ThemeRgbaColor.FromHex("#5EC2FF"),
            MarketplaceProp = ThemeRgbaColor.FromHex("#7DD3FC"),
            MarketplaceAnimation = ThemeRgbaColor.FromHex("#5AD69D"),
            MarketplaceScene = ThemeRgbaColor.FromHex("#F5B951"),
            MarketplacePrefab = ThemeRgbaColor.FromHex("#56D4C8"),
            MarketplaceShader = ThemeRgbaColor.FromHex("#E580FF"),
            MarketplaceLut = ThemeRgbaColor.FromHex("#FF9671"),
            MarketplaceTheme = ThemeRgbaColor.FromHex("#F472B6"),
            MarketplaceSkybox = ThemeRgbaColor.FromHex("#93A8FF"),
            MarketplaceAudio = ThemeRgbaColor.FromHex("#A3E635")
        }
    };

    public static WorkspaceThemeDefinition Light { get; } = new()
    {
        Id = LightId,
        Name = "Light Studio",
        DisplayNameKey = "theme.light",
        Author = "Modular Render",
        Description = "Built-in light studio palette with soft neutral chrome and high-legibility dark slate text.",
        BaseThemeId = LightId,
        IsBuiltIn = true,
        IsLight = true,
        IsHighContrast = false,
        Palette = new WorkspaceThemePaletteData
        {
            BackgroundBase = new(0.918f, 0.925f, 0.941f, 1f),
            SurfaceRail = new(0.957f, 0.961f, 0.973f, 1f),
            SurfacePanel = new(0.969f, 0.973f, 0.980f, 1f),
            SurfaceElevated = new(1.000f, 1.000f, 1.000f, 1f),
            SurfaceHeader = new(0.941f, 0.945f, 0.961f, 1f),
            SurfaceInput = new(1.000f, 1.000f, 1.000f, 1f),
            SurfaceOverlayBackdrop = new(0.10f, 0.12f, 0.16f, 0.44f),
            ShadowColor = new(0.08f, 0.11f, 0.18f, 0.16f),

            ButtonNormal = new(1.000f, 1.000f, 1.000f, 1f),
            ButtonHover = new(0.937f, 0.945f, 0.965f, 1f),
            ButtonPressed = new(0.831f, 0.886f, 0.996f, 1f),
            ButtonDisabled = new(0.945f, 0.949f, 0.961f, 0.85f),
            HoverPill = new(0.10f, 0.14f, 0.24f, 0.065f),
            PressedPill = new(0.208f, 0.455f, 0.941f, 0.17f),

            BorderSubtle = new(0.827f, 0.835f, 0.859f, 1f),
            BorderStrong = new(0.714f, 0.733f, 0.776f, 1f),
            BorderAccent = new(0.208f, 0.455f, 0.941f, 0.95f),
            DividerSubtle = new(0.867f, 0.875f, 0.898f, 1f),

            TextPrimary = new(0.114f, 0.125f, 0.149f, 1f),
            TextSecondary = new(0.302f, 0.325f, 0.380f, 1f),
            TextMuted = new(0.455f, 0.482f, 0.541f, 1f),
            TextOnAccent = new(1.00f, 1.00f, 1.00f, 1f),

            AccentPrimary = new(0.208f, 0.455f, 0.941f, 1f),
            AccentHover = new(0.141f, 0.373f, 0.839f, 1f),
            AccentSoft = new(0.208f, 0.455f, 0.941f, 0.13f),
            SelectionFill = new(0.208f, 0.455f, 0.941f, 0.16f),
            SelectionBorder = new(0.208f, 0.455f, 0.941f, 0.95f),

            SeverityError = new(0.788f, 0.165f, 0.216f, 1f),
            SeverityWarning = new(0.659f, 0.408f, 0.000f, 1f),
            SeverityInfo = new(0.106f, 0.431f, 0.761f, 1f),
            SeveritySuccess = new(0.122f, 0.478f, 0.243f, 1f),
            WarningBannerBg = new(1.000f, 0.961f, 0.871f, 1f),
            BadgeBackground = new(0.898f, 0.910f, 0.933f, 1f),

            ScrollbarTrack = new(0f, 0f, 0f, 0f),
            ScrollbarThumb = new(0.45f, 0.48f, 0.55f, 0.38f),
            ScrollbarThumbHover = new(0.32f, 0.36f, 0.44f, 0.68f),

            DropZoneFill = new(0.208f, 0.455f, 0.941f, 0.12f),
            DropZoneFillHover = new(0.208f, 0.455f, 0.941f, 0.26f),
            DropZoneBorder = new(0.208f, 0.455f, 0.941f, 0.68f),
            DropZoneBorderHover = new(0.141f, 0.373f, 0.839f, 0.98f),
            HudOverlayBg = new(0.988f, 0.992f, 1.000f, 0.94f),
            HudOverlayBorder = new(0.208f, 0.455f, 0.941f, 0.88f),

            CanvasBackground = new(0.937f, 0.945f, 0.961f, 1f),
            CanvasGridMinor = new(0.710f, 0.737f, 0.792f, 0.40f),
            CanvasGridMajor = new(0.588f, 0.624f, 0.698f, 0.56f),

            TimelineRulerBg = new(0.898f, 0.910f, 0.933f, 1f),
            TimelineRulerBorder = new(0.769f, 0.788f, 0.827f, 1f),
            TimelineRulerTickMajor = new(0.36f, 0.39f, 0.45f, 0.90f),
            TimelineRulerTickMinor = new(0.55f, 0.58f, 0.65f, 0.72f),
            TimelineRulerText = new(0.22f, 0.24f, 0.29f, 1f),
            TimelineRowEven = new(1.00f, 1.00f, 1.00f, 0.38f),
            TimelineRowOdd = new(0.84f, 0.86f, 0.91f, 0.24f),
            TimelinePlayhead = new(0.863f, 0.208f, 0.271f, 1f),
            TimelineEndMarker = new(0.78f, 0.47f, 0.06f, 0.82f),
            TimelineSelectionBorder = new(0.87f, 0.53f, 0.00f, 1f),
            TimelineCrossfadeBar = new(0.94f, 0.70f, 0.14f, 0.92f),
            TimelineDropFill = new(0.208f, 0.455f, 0.941f, 0.15f),
            TimelineDropBorder = new(0.141f, 0.373f, 0.839f, 0.95f),

            TimelineHeaderBgCamera = new(0.937f, 0.918f, 0.973f, 1f),
            TimelineHeaderBgEnvironment = new(0.973f, 0.953f, 0.894f, 1f),
            TimelineHeaderBgAudio = new(0.902f, 0.957f, 0.949f, 1f),
            TimelineHeaderBgScenery = new(0.906f, 0.961f, 0.925f, 1f),
            TimelineHeaderBgRagdoll = new(0.976f, 0.925f, 0.910f, 1f),
            TimelineHeaderBgTransform = new(0.902f, 0.945f, 0.980f, 1f),

            TimelineHeaderTextCamera = new(0.38f, 0.21f, 0.62f, 1f),
            TimelineHeaderTextEnvironment = new(0.55f, 0.36f, 0.04f, 1f),
            TimelineHeaderTextAudio = new(0.08f, 0.43f, 0.39f, 1f),
            TimelineHeaderTextScenery = new(0.11f, 0.45f, 0.27f, 1f),
            TimelineHeaderTextRagdoll = new(0.65f, 0.24f, 0.11f, 1f),
            TimelineHeaderTextTransform = new(0.10f, 0.38f, 0.62f, 1f),
            TimelineHeaderTextParts = new(0.08f, 0.44f, 0.42f, 1f),

            TimelineClipEnter = new(0.18f, 0.46f, 0.72f, 0.94f),
            TimelineClipMain = new(0.18f, 0.54f, 0.38f, 0.94f),
            TimelineClipExit = new(0.72f, 0.43f, 0.18f, 0.94f),
            TimelineClipBridge = new(0.49f, 0.32f, 0.74f, 0.94f),
            TimelineClipCamera = new(0.46f, 0.29f, 0.66f, 0.94f),
            TimelineClipCameraDisabled = new(0.62f, 0.61f, 0.67f, 0.80f),
            TimelineClipEnvironment = new(0.72f, 0.50f, 0.12f, 0.92f),
            TimelineClipAudio = new(0.14f, 0.50f, 0.46f, 0.92f),
            TimelineClipAudioMuted = new(0.60f, 0.64f, 0.65f, 0.80f),
            TimelineClipRagdoll = new(0.76f, 0.33f, 0.19f, 0.94f),
            TimelineClipRagdollDisabled = new(0.65f, 0.60f, 0.60f, 0.78f),
            TimelineClipCueBoth = new(0.19f, 0.48f, 0.58f, 0.94f),
            TimelineClipCuePhysics = new(0.20f, 0.54f, 0.39f, 0.94f),
            TimelineClipCueMesh = new(0.29f, 0.42f, 0.68f, 0.94f),
            TimelineClipTransformMove = new(0.19f, 0.46f, 0.74f, 0.94f),
            TimelineClipTransformRotate = new(0.20f, 0.54f, 0.36f, 0.94f),
            TimelineClipTransformScale = new(0.70f, 0.43f, 0.18f, 0.94f),
            TimelineClipTransformMulti = new(0.20f, 0.51f, 0.68f, 0.94f),
            TimelineLaneTintScenery = new(0.15f, 0.58f, 0.38f, 0.14f),
            TimelineLaneTintTransform = new(0.16f, 0.45f, 0.75f, 0.13f),
            TimelineLaneTintCues = new(0.13f, 0.50f, 0.50f, 0.13f),
            TimelineLaneTintRagdoll = new(0.76f, 0.32f, 0.18f, 0.14f),
            TimelineLaneTintEnvStylized = new(0.18f, 0.48f, 0.74f, 0.15f),
            TimelineLaneTintEnvPbr = new(0.74f, 0.50f, 0.14f, 0.15f),

            GraphCategoryIdle = new(0.16f, 0.52f, 0.84f, 1f),
            GraphCategoryLocomotion = new(0.14f, 0.58f, 0.38f, 1f),
            GraphCategorySit = new(0.80f, 0.48f, 0.10f, 1f),
            GraphCategoryEmote = new(0.82f, 0.25f, 0.39f, 1f),
            GraphCategoryBridge = new(0.54f, 0.31f, 0.82f, 1f),
            GraphCategoryDefault = new(0.32f, 0.48f, 0.66f, 1f),
            GraphParamText = new(0.12f, 0.48f, 0.34f, 1f),

            MapGroupBg = new(0.99f, 0.99f, 1.00f, 0.98f),
            MapGroupBridgeBg = new(0.94f, 0.90f, 0.99f, 0.98f),
            MapGroupSourceBg = new(0.21f, 0.45f, 0.88f, 0.98f),
            MapGroupHopBg = new(0.78f, 0.52f, 0.10f, 0.96f),
            MapGroupTargetBg = new(0.15f, 0.54f, 0.36f, 0.96f),
            MapGroupBodyBg = new(0.965f, 0.973f, 0.988f, 0.95f),
            MapSubNodeBg = new(1.00f, 1.00f, 1.00f, 0.98f),
            MapSubNodeHoverBg = new(0.91f, 0.94f, 0.99f, 0.98f),
            MapSubNodeSelectedBg = new(0.21f, 0.45f, 0.88f, 0.98f),
            MapEdgeDefault = new(0.45f, 0.50f, 0.59f, 0.48f),
            MapEdgeParent = new(0.18f, 0.48f, 0.82f, 0.64f),
            MapEdgeDirect = new(0.12f, 0.58f, 0.40f, 0.92f),
            MapEdgeWarning = new(0.80f, 0.45f, 0.08f, 0.88f),
            MapEdgeRoute = new(0.86f, 0.54f, 0.04f, 0.98f),

            MarketplacePack = ThemeRgbaColor.FromHex("#5B46D9"),
            MarketplaceModel = ThemeRgbaColor.FromHex("#0B6FB8"),
            MarketplaceProp = ThemeRgbaColor.FromHex("#0284C7"),
            MarketplaceAnimation = ThemeRgbaColor.FromHex("#0E7A4D"),
            MarketplaceScene = ThemeRgbaColor.FromHex("#9A6300"),
            MarketplacePrefab = ThemeRgbaColor.FromHex("#0F766E"),
            MarketplaceShader = ThemeRgbaColor.FromHex("#9333EA"),
            MarketplaceLut = ThemeRgbaColor.FromHex("#C2410C"),
            MarketplaceTheme = ThemeRgbaColor.FromHex("#BE185D"),
            MarketplaceSkybox = ThemeRgbaColor.FromHex("#3B5BDB"),
            MarketplaceAudio = ThemeRgbaColor.FromHex("#4D7C0F")
        }
    };

    /// <summary>
    /// Built-in accessibility High-Contrast theme engineered for WCAG AAA text/control legibility
    /// with crisp outlines, vivid focus indicators, and strong color separation.
    /// </summary>
    public static WorkspaceThemeDefinition HighContrast { get; } = new()
    {
        Id = HighContrastId,
        Name = "High Contrast",
        DisplayNameKey = "theme.high_contrast",
        Author = "Modular Render",
        Description = "Accessibility-focused WCAG AAA high-contrast theme with pure dark surfaces, crisp outlines, and vivid focus indicators.",
        BaseThemeId = HighContrastId,
        IsBuiltIn = true,
        IsLight = false,
        IsHighContrast = true,
        Palette = new WorkspaceThemePaletteData
        {
            // Pure obsidian surfaces for maximum foreground contrast
            BackgroundBase = ThemeRgbaColor.FromHex("#000000"),
            SurfaceRail = ThemeRgbaColor.FromHex("#050508"),
            SurfacePanel = ThemeRgbaColor.FromHex("#0A0A0F"),
            SurfaceElevated = ThemeRgbaColor.FromHex("#12121A"),
            SurfaceHeader = ThemeRgbaColor.FromHex("#08080D"),
            SurfaceInput = ThemeRgbaColor.FromHex("#000000"),
            SurfaceOverlayBackdrop = new(0f, 0f, 0f, 0.86f),
            ShadowColor = new(0f, 0f, 0f, 0.80f),

            // Distinct high-contrast buttons & pills
            ButtonNormal = ThemeRgbaColor.FromHex("#14141F"),
            ButtonHover = ThemeRgbaColor.FromHex("#22253A"),
            ButtonPressed = ThemeRgbaColor.FromHex("#184580"),
            ButtonDisabled = new(0.08f, 0.08f, 0.11f, 0.90f),
            HoverPill = new(1f, 1f, 1f, 0.18f),
            PressedPill = new(0.34f, 0.71f, 1.0f, 0.36f),

            // High-visibility borders & vivid yellow focus ring
            BorderSubtle = ThemeRgbaColor.FromHex("#9AA5B8"),
            BorderStrong = ThemeRgbaColor.FromHex("#FFFFFF"),
            BorderAccent = ThemeRgbaColor.FromHex("#FFD60A"),
            DividerSubtle = ThemeRgbaColor.FromHex("#788399"),

            // WCAG AAA Typography (>11:1 even for muted labels)
            TextPrimary = ThemeRgbaColor.FromHex("#FFFFFF"),
            TextSecondary = ThemeRgbaColor.FromHex("#E6EDF7"),
            TextMuted = ThemeRgbaColor.FromHex("#BDC8DB"),
            TextOnAccent = ThemeRgbaColor.FromHex("#000000"),

            // Bright sky-blue primary accent (high contrast against both #000000 text & #000000 bg)
            AccentPrimary = ThemeRgbaColor.FromHex("#5CC2FF"),
            AccentHover = ThemeRgbaColor.FromHex("#8FD6FF"),
            AccentSoft = new(0.36f, 0.76f, 1.0f, 0.28f),
            SelectionFill = new(0.12f, 0.36f, 0.72f, 0.62f),
            SelectionBorder = ThemeRgbaColor.FromHex("#FFD60A"),

            // Vivid colorblind-aware semantic statuses
            SeverityError = ThemeRgbaColor.FromHex("#FF6E7F"),
            SeverityWarning = ThemeRgbaColor.FromHex("#FFD43B"),
            SeverityInfo = ThemeRgbaColor.FromHex("#66C7FF"),
            SeveritySuccess = ThemeRgbaColor.FromHex("#5CE68A"),
            WarningBannerBg = ThemeRgbaColor.FromHex("#261D00"),
            BadgeBackground = ThemeRgbaColor.FromHex("#1D2230"),

            // High-visibility scrollbars
            ScrollbarTrack = ThemeRgbaColor.FromHex("#0A0A0F"),
            ScrollbarThumb = ThemeRgbaColor.FromHex("#9AA5B8"),
            ScrollbarThumbHover = ThemeRgbaColor.FromHex("#FFFFFF"),

            // Dock drop guides & Viewport HUD
            DropZoneFill = new(0.36f, 0.76f, 1.0f, 0.26f),
            DropZoneFillHover = new(1.0f, 0.84f, 0.04f, 0.34f),
            DropZoneBorder = ThemeRgbaColor.FromHex("#5CC2FF"),
            DropZoneBorderHover = ThemeRgbaColor.FromHex("#FFD60A"),
            HudOverlayBg = new(0.02f, 0.02f, 0.04f, 0.96f),
            HudOverlayBorder = ThemeRgbaColor.FromHex("#FFD60A"),

            // Canvases
            CanvasBackground = ThemeRgbaColor.FromHex("#000000"),
            CanvasGridMinor = new(0.45f, 0.50f, 0.60f, 0.42f),
            CanvasGridMajor = new(0.75f, 0.80f, 0.90f, 0.72f),

            // Timeline Sequencer — Chrome & Headers
            TimelineRulerBg = ThemeRgbaColor.FromHex("#0B0B12"),
            TimelineRulerBorder = ThemeRgbaColor.FromHex("#FFFFFF"),
            TimelineRulerTickMajor = ThemeRgbaColor.FromHex("#FFFFFF"),
            TimelineRulerTickMinor = ThemeRgbaColor.FromHex("#A8B4C7"),
            TimelineRulerText = ThemeRgbaColor.FromHex("#FFFFFF"),
            TimelineRowEven = new(0f, 0f, 0f, 0f),
            TimelineRowOdd = new(1f, 1f, 1f, 0.07f),
            TimelinePlayhead = ThemeRgbaColor.FromHex("#FF4D5E"),
            TimelineEndMarker = ThemeRgbaColor.FromHex("#FFD43B"),
            TimelineSelectionBorder = ThemeRgbaColor.FromHex("#FFD60A"),
            TimelineCrossfadeBar = ThemeRgbaColor.FromHex("#FFE047"),
            TimelineDropFill = new(0.36f, 0.76f, 1.0f, 0.32f),
            TimelineDropBorder = ThemeRgbaColor.FromHex("#FFD60A"),

            TimelineHeaderBgCamera = ThemeRgbaColor.FromHex("#1A1029"),
            TimelineHeaderBgEnvironment = ThemeRgbaColor.FromHex("#241B05"),
            TimelineHeaderBgAudio = ThemeRgbaColor.FromHex("#072222"),
            TimelineHeaderBgScenery = ThemeRgbaColor.FromHex("#082414"),
            TimelineHeaderBgRagdoll = ThemeRgbaColor.FromHex("#2A0F0A"),
            TimelineHeaderBgTransform = ThemeRgbaColor.FromHex("#081C2E"),

            TimelineHeaderTextCamera = ThemeRgbaColor.FromHex("#E2B8FF"),
            TimelineHeaderTextEnvironment = ThemeRgbaColor.FromHex("#FFE066"),
            TimelineHeaderTextAudio = ThemeRgbaColor.FromHex("#6BF0E0"),
            TimelineHeaderTextScenery = ThemeRgbaColor.FromHex("#70F5A0"),
            TimelineHeaderTextRagdoll = ThemeRgbaColor.FromHex("#FFA26B"),
            TimelineHeaderTextTransform = ThemeRgbaColor.FromHex("#7AD4FF"),
            TimelineHeaderTextParts = ThemeRgbaColor.FromHex("#70F0E8"),

            // Timeline Clips (rich dark fills for crisp white clip labels)
            TimelineClipEnter = ThemeRgbaColor.FromHex("#0D4A82"),
            TimelineClipMain = ThemeRgbaColor.FromHex("#0B5936"),
            TimelineClipExit = ThemeRgbaColor.FromHex("#7A3F08"),
            TimelineClipBridge = ThemeRgbaColor.FromHex("#4B2382"),
            TimelineClipCamera = ThemeRgbaColor.FromHex("#4E1F7A"),
            TimelineClipCameraDisabled = ThemeRgbaColor.FromHex("#2E2C38"),
            TimelineClipEnvironment = ThemeRgbaColor.FromHex("#734E00"),
            TimelineClipAudio = ThemeRgbaColor.FromHex("#08544E"),
            TimelineClipAudioMuted = ThemeRgbaColor.FromHex("#273033"),
            TimelineClipRagdoll = ThemeRgbaColor.FromHex("#872914"),
            TimelineClipRagdollDisabled = ThemeRgbaColor.FromHex("#3B2C2C"),
            TimelineClipCueBoth = ThemeRgbaColor.FromHex("#0B5266"),
            TimelineClipCuePhysics = ThemeRgbaColor.FromHex("#0E5C3B"),
            TimelineClipCueMesh = ThemeRgbaColor.FromHex("#213D7D"),
            TimelineClipTransformMove = ThemeRgbaColor.FromHex("#0D4B85"),
            TimelineClipTransformRotate = ThemeRgbaColor.FromHex("#0E5C33"),
            TimelineClipTransformScale = ThemeRgbaColor.FromHex("#7A4309"),
            TimelineClipTransformMulti = ThemeRgbaColor.FromHex("#0E5475"),
            TimelineLaneTintScenery = new(0.18f, 0.72f, 0.45f, 0.30f),
            TimelineLaneTintTransform = new(0.18f, 0.50f, 0.85f, 0.30f),
            TimelineLaneTintCues = new(0.18f, 0.62f, 0.66f, 0.30f),
            TimelineLaneTintRagdoll = new(0.75f, 0.25f, 0.16f, 0.32f),
            TimelineLaneTintEnvStylized = new(0.22f, 0.54f, 0.85f, 0.32f),
            TimelineLaneTintEnvPbr = new(0.78f, 0.56f, 0.12f, 0.32f),

            // Scene Flow Graph
            GraphCategoryIdle = ThemeRgbaColor.FromHex("#5CC2FF"),
            GraphCategoryLocomotion = ThemeRgbaColor.FromHex("#5CE68A"),
            GraphCategorySit = ThemeRgbaColor.FromHex("#FFD43B"),
            GraphCategoryEmote = ThemeRgbaColor.FromHex("#FF7597"),
            GraphCategoryBridge = ThemeRgbaColor.FromHex("#C792FF"),
            GraphCategoryDefault = ThemeRgbaColor.FromHex("#A3C9FF"),
            GraphParamText = ThemeRgbaColor.FromHex("#7AF0A8"),

            // Compatibility Map
            MapGroupBg = ThemeRgbaColor.FromHex("#121722"),
            MapGroupBridgeBg = ThemeRgbaColor.FromHex("#241238"),
            MapGroupSourceBg = ThemeRgbaColor.FromHex("#0D4A85"),
            MapGroupHopBg = ThemeRgbaColor.FromHex("#734C00"),
            MapGroupTargetBg = ThemeRgbaColor.FromHex("#0B5936"),
            MapGroupBodyBg = ThemeRgbaColor.FromHex("#08090D"),
            MapSubNodeBg = ThemeRgbaColor.FromHex("#12151E"),
            MapSubNodeHoverBg = ThemeRgbaColor.FromHex("#1F2A40"),
            MapSubNodeSelectedBg = ThemeRgbaColor.FromHex("#124E96"),
            MapEdgeDefault = new(0.72f, 0.78f, 0.88f, 0.62f),
            MapEdgeParent = ThemeRgbaColor.FromHex("#5CC2FF"),
            MapEdgeDirect = ThemeRgbaColor.FromHex("#5CE68A"),
            MapEdgeWarning = ThemeRgbaColor.FromHex("#FFD43B"),
            MapEdgeRoute = ThemeRgbaColor.FromHex("#FFE047"),

            // Community Marketplace (WCAG AAA contrast on obsidian surfaces)
            MarketplacePack = ThemeRgbaColor.FromHex("#B8ACFF"),
            MarketplaceModel = ThemeRgbaColor.FromHex("#7AD2FF"),
            MarketplaceProp = ThemeRgbaColor.FromHex("#A5F3FC"),
            MarketplaceAnimation = ThemeRgbaColor.FromHex("#7AF0B8"),
            MarketplaceScene = ThemeRgbaColor.FromHex("#FFD166"),
            MarketplacePrefab = ThemeRgbaColor.FromHex("#7CF5E8"),
            MarketplaceShader = ThemeRgbaColor.FromHex("#F0A3FF"),
            MarketplaceLut = ThemeRgbaColor.FromHex("#FFB090"),
            MarketplaceTheme = ThemeRgbaColor.FromHex("#FF99CC"),
            MarketplaceSkybox = ThemeRgbaColor.FromHex("#B4C5FF"),
            MarketplaceAudio = ThemeRgbaColor.FromHex("#C4FF5C")
        }
    };

    public static IReadOnlyList<WorkspaceThemeDefinition> All { get; } = [Dark, Light, HighContrast];

    public static bool IsBuiltIn(string? themeId) =>
        TryGet(themeId, out _);

    public static bool TryGet(string? themeId, out WorkspaceThemeDefinition theme)
    {
        theme = null!;
        if (string.IsNullOrWhiteSpace(themeId))
            return false;

        switch (themeId.Trim().ToLowerInvariant())
        {
            case DarkId:
                theme = Dark;
                return true;
            case LightId:
                theme = Light;
                return true;
            case HighContrastId:
            case "high_contrast":
                theme = HighContrast;
                return true;
            default:
                return false;
        }
    }

    public static WorkspaceThemeDefinition GetOrDefault(string? themeId) =>
        TryGet(themeId, out var theme) ? theme : Dark;
}
