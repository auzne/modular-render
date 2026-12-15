using System;
using System.Collections.Generic;
using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// Semantic color palette describing a Modular Render UI theme.
/// Additional themes (Light, High-Contrast, custom JSON palettes) can be registered against
/// <see cref="WorkspaceThemeManager"/> without changing panel or control logic.
/// </summary>
public sealed record WorkspaceThemePalette
{
    public required string Id { get; init; }
    public required string DisplayNameKey { get; init; }
    public required string DefaultDisplayName { get; init; }

    public required Color BackgroundBase { get; init; }
    public required Color SurfacePanel { get; init; }
    public required Color SurfaceElevated { get; init; }
    public required Color SurfaceHeader { get; init; }
    public required Color SurfaceRail { get; init; }
    public required Color SurfaceInput { get; init; }
    public required Color ButtonNormal { get; init; }
    public required Color ButtonHover { get; init; }
    public required Color ButtonPressed { get; init; }
    public required Color ButtonDisabled { get; init; }

    public required Color BorderSubtle { get; init; }
    public required Color BorderStrong { get; init; }
    public required Color BorderAccent { get; init; }

    public required Color TextPrimary { get; init; }
    public required Color TextSecondary { get; init; }
    public required Color TextMuted { get; init; }

    public required Color AccentPrimary { get; init; }
    public required Color AccentHover { get; init; }
    public required Color AccentSoft { get; init; }

    public required Color SeverityError { get; init; }
    public required Color SeverityWarning { get; init; }
    public required Color SeverityInfo { get; init; }
    public required Color SeveritySuccess { get; init; }

    public required Color DropZoneFill { get; init; }
    public required Color DropZoneFillHover { get; init; }
    public required Color DropZoneBorder { get; init; }
    public required Color DropZoneBorderHover { get; init; }
}

/// <summary>
/// Central theme compatibility manager. Ships with the built-in <c>dark</c> studio theme now
/// while exposing theme registration, palette lookup, and root <see cref="Theme"/> application
/// for future Light / High-Contrast / community themes.
/// </summary>
public static class WorkspaceThemeManager
{
    public const string DarkThemeId = "dark";

    private static readonly Dictionary<string, WorkspaceThemePalette> Palettes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Theme> BuiltThemes = new(StringComparer.OrdinalIgnoreCase);

    private static string _activeThemeId = DarkThemeId;
    private static bool _initialized;

    public static event Action<WorkspaceThemePalette>? ThemeChanged;

    public static WorkspaceThemePalette DarkPalette { get; } = new()
    {
        Id = DarkThemeId,
        DisplayNameKey = "theme.dark",
        DefaultDisplayName = "Dark Studio",
        BackgroundBase = new Color(0.09f, 0.11f, 0.14f, 1f),
        SurfacePanel = new Color(0.12f, 0.14f, 0.18f, 1f),
        SurfaceElevated = new Color(0.14f, 0.17f, 0.22f, 1f),
        SurfaceHeader = new Color(0.14f, 0.17f, 0.22f, 1f),
        SurfaceRail = new Color(0.11f, 0.13f, 0.16f, 1f),
        SurfaceInput = new Color(0.09f, 0.11f, 0.15f, 1f),
        ButtonNormal = new Color(0.17f, 0.20f, 0.26f, 1f),
        ButtonHover = new Color(0.22f, 0.27f, 0.35f, 1f),
        ButtonPressed = new Color(0.20f, 0.35f, 0.54f, 1f),
        ButtonDisabled = new Color(0.13f, 0.15f, 0.19f, 0.7f),
        BorderSubtle = new Color(0.21f, 0.25f, 0.31f, 1f),
        BorderStrong = new Color(0.30f, 0.36f, 0.44f, 1f),
        BorderAccent = new Color(0.36f, 0.64f, 0.94f, 0.92f),
        TextPrimary = new Color(0.92f, 0.95f, 0.99f, 1f),
        TextSecondary = new Color(0.76f, 0.82f, 0.90f, 1f),
        TextMuted = new Color(0.56f, 0.63f, 0.72f, 1f),
        AccentPrimary = new Color(0.36f, 0.66f, 0.96f, 1f),
        AccentHover = new Color(0.48f, 0.76f, 1.0f, 1f),
        AccentSoft = new Color(0.20f, 0.35f, 0.54f, 0.45f),
        SeverityError = new Color(0.98f, 0.45f, 0.45f, 1f),
        SeverityWarning = new Color(0.96f, 0.78f, 0.36f, 1f),
        SeverityInfo = new Color(0.54f, 0.82f, 0.98f, 1f),
        SeveritySuccess = new Color(0.58f, 0.92f, 0.72f, 1f),
        DropZoneFill = new Color(0.18f, 0.36f, 0.62f, 0.22f),
        DropZoneFillHover = new Color(0.24f, 0.56f, 0.94f, 0.42f),
        DropZoneBorder = new Color(0.40f, 0.66f, 0.94f, 0.75f),
        DropZoneBorderHover = new Color(0.56f, 0.84f, 1.0f, 0.98f)
    };

    public static string CurrentThemeId
    {
        get
        {
            EnsureInitialized();
            return _activeThemeId;
        }
    }

    public static WorkspaceThemePalette CurrentPalette
    {
        get
        {
            EnsureInitialized();
            return Palettes.TryGetValue(_activeThemeId, out var p) ? p : DarkPalette;
        }
    }

    public static Theme CurrentTheme
    {
        get
        {
            EnsureInitialized();
            if (!BuiltThemes.TryGetValue(_activeThemeId, out var theme))
            {
                theme = BuildGodotTheme(CurrentPalette);
                BuiltThemes[_activeThemeId] = theme;
            }

            return theme;
        }
    }

    public static IReadOnlyCollection<WorkspaceThemePalette> AvailableThemes
    {
        get
        {
            EnsureInitialized();
            return Palettes.Values;
        }
    }

    public static void RegisterTheme(WorkspaceThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        EnsureInitialized();
        Palettes[palette.Id] = palette;
        BuiltThemes.Remove(palette.Id);
    }

    public static bool SetTheme(string themeId, Control? rootControl = null)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(themeId) || !Palettes.ContainsKey(themeId.Trim()))
            return false;

        _activeThemeId = themeId.Trim();
        if (rootControl is not null)
            rootControl.Theme = CurrentTheme;

        ThemeChanged?.Invoke(CurrentPalette);
        return true;
    }

    public static void ApplyTo(Control rootControl)
    {
        ArgumentNullException.ThrowIfNull(rootControl);
        EnsureInitialized();
        rootControl.Theme = CurrentTheme;
    }

    public static StyleBoxFlat CreateFlatBox(
        Color bg,
        Color border,
        int borderWidth = 1,
        int cornerRadius = 3,
        int padH = 6,
        int padV = 4) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = cornerRadius,
        CornerRadiusTopRight = cornerRadius,
        CornerRadiusBottomLeft = cornerRadius,
        CornerRadiusBottomRight = cornerRadius,
        ContentMarginLeft = padH,
        ContentMarginRight = padH,
        ContentMarginTop = padV,
        ContentMarginBottom = padV
    };

    private static void EnsureInitialized()
    {
        if (_initialized)
            return;

        _initialized = true;
        Palettes[DarkPalette.Id] = DarkPalette;
    }

    private static Theme BuildGodotTheme(WorkspaceThemePalette p)
    {
        var theme = new Theme();

        theme.SetStylebox("panel", "PanelContainer", CreateFlatBox(p.SurfacePanel, p.BorderSubtle, borderWidth: 1, cornerRadius: 2, padH: 4, padV: 4));
        theme.SetStylebox("panel", "Panel", CreateFlatBox(p.SurfacePanel, p.BorderSubtle, borderWidth: 1, cornerRadius: 2, padH: 4, padV: 4));

        theme.SetStylebox("normal", "Button", CreateFlatBox(p.ButtonNormal, p.BorderSubtle, borderWidth: 1, cornerRadius: 3, padH: 8, padV: 4));
        theme.SetStylebox("hover", "Button", CreateFlatBox(p.ButtonHover, p.BorderStrong, borderWidth: 1, cornerRadius: 3, padH: 8, padV: 4));
        theme.SetStylebox("pressed", "Button", CreateFlatBox(p.ButtonPressed, p.BorderAccent, borderWidth: 1, cornerRadius: 3, padH: 8, padV: 4));
        theme.SetStylebox("disabled", "Button", CreateFlatBox(p.ButtonDisabled, p.BorderSubtle, borderWidth: 1, cornerRadius: 3, padH: 8, padV: 4));
        theme.SetColor("font_color", "Button", p.TextPrimary);
        theme.SetColor("font_hover_color", "Button", p.TextPrimary);
        theme.SetColor("font_pressed_color", "Button", p.TextPrimary);
        theme.SetColor("font_disabled_color", "Button", p.TextMuted);

        theme.SetStylebox("normal", "MenuButton", CreateFlatBox(p.ButtonNormal, p.BorderSubtle, borderWidth: 1, cornerRadius: 3, padH: 8, padV: 4));
        theme.SetStylebox("hover", "MenuButton", CreateFlatBox(p.ButtonHover, p.BorderStrong, borderWidth: 1, cornerRadius: 3, padH: 8, padV: 4));
        theme.SetStylebox("pressed", "MenuButton", CreateFlatBox(p.ButtonPressed, p.BorderAccent, borderWidth: 1, cornerRadius: 3, padH: 8, padV: 4));
        theme.SetColor("font_color", "MenuButton", p.TextPrimary);

        theme.SetStylebox("normal", "LineEdit", CreateFlatBox(p.SurfaceInput, p.BorderSubtle, borderWidth: 1, cornerRadius: 3, padH: 6, padV: 3));
        theme.SetStylebox("focus", "LineEdit", CreateFlatBox(p.SurfaceInput, p.BorderAccent, borderWidth: 1, cornerRadius: 3, padH: 6, padV: 3));
        theme.SetColor("font_color", "LineEdit", p.TextPrimary);
        theme.SetColor("font_placeholder_color", "LineEdit", p.TextMuted);

        theme.SetStylebox("panel", "PopupMenu", CreateFlatBox(p.SurfaceElevated, p.BorderStrong, borderWidth: 1, cornerRadius: 4, padH: 6, padV: 6));
        theme.SetStylebox("hover", "PopupMenu", CreateFlatBox(p.ButtonPressed, p.BorderAccent, borderWidth: 1, cornerRadius: 3, padH: 6, padV: 3));
        theme.SetColor("font_color", "PopupMenu", p.TextPrimary);
        theme.SetColor("font_hover_color", "PopupMenu", p.TextPrimary);
        theme.SetColor("font_disabled_color", "PopupMenu", p.TextMuted);

        theme.SetColor("font_color", "Label", p.TextPrimary);
        theme.SetColor("font_color", "CheckBox", p.TextPrimary);
        theme.SetColor("font_color", "CheckButton", p.TextPrimary);

        theme.SetStylebox("background", "ProgressBar", CreateFlatBox(p.SurfaceInput, p.BorderSubtle, borderWidth: 1, cornerRadius: 3, padH: 0, padV: 0));
        theme.SetStylebox("fill", "ProgressBar", CreateFlatBox(p.AccentPrimary, p.BorderAccent, borderWidth: 0, cornerRadius: 3, padH: 0, padV: 0));
        theme.SetColor("font_color", "ProgressBar", p.TextPrimary);

        theme.SetStylebox("panel", "TooltipPanel", CreateFlatBox(p.SurfaceElevated, p.BorderStrong, borderWidth: 1, cornerRadius: 4, padH: 8, padV: 5));
        theme.SetColor("font_color", "TooltipLabel", p.TextPrimary);

        // Scene Flow Graph nodes: subtle border when idle, crisp seamless bright accent border when selected.
        theme.SetStylebox("panel", "GraphNode", CreateGraphNodeBodyBox(p.SurfacePanel, p.BorderSubtle, borderWidth: 1, glowColor: null));
        theme.SetStylebox("panel_selected", "GraphNode", CreateGraphNodeBodyBox(
            p.SurfaceElevated,
            p.AccentHover,
            borderWidth: 2,
            glowColor: new Color(p.AccentPrimary.R, p.AccentPrimary.G, p.AccentPrimary.B, 0.35f)));
        theme.SetStylebox("titlebar", "GraphNode", CreateGraphNodeTitleBox(p.SurfaceHeader, p.BorderSubtle, p.BorderSubtle, borderWidth: 1, glowColor: null));
        theme.SetStylebox("titlebar_selected", "GraphNode", CreateGraphNodeTitleBox(
            p.ButtonPressed,
            p.AccentHover,
            p.BorderAccent,
            borderWidth: 2,
            glowColor: new Color(p.AccentPrimary.R, p.AccentPrimary.G, p.AccentPrimary.B, 0.35f)));
        theme.SetColor("font_color", "GraphNodeTitleLabel", p.TextPrimary);

        return theme;
    }

    private static StyleBoxFlat CreateGraphNodeBodyBox(Color bg, Color border, int borderWidth, Color? glowColor) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthTop = 0,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = 0,
        CornerRadiusTopRight = 0,
        CornerRadiusBottomLeft = 5,
        CornerRadiusBottomRight = 5,
        ContentMarginLeft = 10,
        ContentMarginRight = 10,
        ContentMarginTop = 6,
        ContentMarginBottom = 7,
        ShadowColor = glowColor ?? Colors.Transparent,
        ShadowSize = glowColor.HasValue ? 4 : 0
    };

    private static StyleBoxFlat CreateGraphNodeTitleBox(Color bg, Color border, Color bottomSep, int borderWidth, Color? glowColor) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthBottom = 1,
        CornerRadiusTopLeft = 5,
        CornerRadiusTopRight = 5,
        CornerRadiusBottomLeft = 0,
        CornerRadiusBottomRight = 0,
        ContentMarginLeft = 10,
        ContentMarginRight = 10,
        ContentMarginTop = 5,
        ContentMarginBottom = 5,
        ShadowColor = glowColor ?? Colors.Transparent,
        ShadowSize = glowColor.HasValue ? 4 : 0
    };
}
