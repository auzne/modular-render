using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// Semantic vector icon identifiers rendered crisply via Godot's native SVG rasterizer.
/// </summary>
public enum WorkspaceIconKind
{
    Play,
    Pause,
    Restart,
    Undo,
    Redo,
    Settings,
    Camera,
    OrbitReset,
    Pin,
    Float,
    Minimize,
    DockLayout,
    Search,
    Refresh,
    Plus,
    Minus,
    FitView,
    SnapGrid,
    ArrangeVertical,
    ChevronUp,
    ChevronDown,
    EyeOpen,
    EyeClosed,
    SeverityError,
    SeverityWarning,
    SeverityInfo,
    SeveritySuccess,
    CheckBoxChecked,
    CheckBoxUnchecked,
    RadioChecked,
    RadioUnchecked,
    SubmenuArrow,
    SliderGrabber,
    SliderGrabberHover,
    SliderGrabberDisabled,
    WindowMinimize,
    WindowMaximize,
    WindowRestore,
    WindowClose,
    FullscreenEnter,
    FullscreenExit,
    CommandPalette
}

/// <summary>
/// Procedural crisp SVG icon generator &amp; cache. Produces theme-tinted <see cref="ImageTexture"/>
/// assets on the fly with zero external binary icon bloat.
/// </summary>
public static class WorkspaceIcons
{
    private readonly record struct CacheKey(WorkspaceIconKind Kind, uint ColorArgb, uint AccentArgb, int SizePx);

    private static readonly Dictionary<CacheKey, ImageTexture> Cache = [];

    /// <summary>
    /// Returns a cached SVG-rasterized <see cref="ImageTexture"/> tinted with <paramref name="color"/>.
    /// </summary>
    public static ImageTexture Get(WorkspaceIconKind kind, Color color, int sizePx = 14, Color? accentColor = null)
    {
        var accent = accentColor ?? Colors.White;
        var key = new CacheKey(kind, color.ToArgb32(), accent.ToArgb32(), Math.Clamp(sizePx, 10, 32));
        if (Cache.TryGetValue(key, out var cached))
            return cached;

        var hex = ToHexRgb(color);
        var accentHex = ToHexRgb(accent);
        var alphaStr = color.A.ToString("0.###", CultureInfo.InvariantCulture);
        var svg = BuildSvg(kind, hex, accentHex, alphaStr, key.SizePx);

        using var svgImg = new Image();
        var err = svgImg.LoadSvgFromString(svg, 1.0f);
        ImageTexture texture;
        if (err != Error.Ok || svgImg.GetWidth() <= 0 || svgImg.GetHeight() <= 0)
        {
            using var fallback = Image.CreateEmpty(key.SizePx, key.SizePx, false, Image.Format.Rgba8);
            fallback.Fill(Colors.Transparent);
            texture = ImageTexture.CreateFromImage(fallback);
        }
        else
        {
            texture = ImageTexture.CreateFromImage(svgImg);
        }

        Cache[key] = texture;
        return texture;
    }

    /// <summary>
    /// Clears cached textures (e.g., if icon scaling preferences change).
    /// </summary>
    public static void ClearCache() => Cache.Clear();

    private static string ToHexRgb(Color c)
    {
        var r = (int)MathF.Round(Math.Clamp(c.R, 0f, 1f) * 255f);
        var g = (int)MathF.Round(Math.Clamp(c.G, 0f, 1f) * 255f);
        var b = (int)MathF.Round(Math.Clamp(c.B, 0f, 1f) * 255f);
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    private static string BuildSvg(WorkspaceIconKind kind, string color, string accent, string alpha, int sizePx)
    {
        var body = kind switch
        {
            WorkspaceIconKind.Play =>
                $"<polygon points=\"4.5,2.8 13,8 4.5,13.2\" fill=\"{color}\" stroke=\"{color}\" stroke-width=\"1.1\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.Pause =>
                $"<rect x=\"3.5\" y=\"3\" width=\"3.2\" height=\"10\" rx=\"1\" fill=\"{color}\"/>" +
                $"<rect x=\"9.3\" y=\"3\" width=\"3.2\" height=\"10\" rx=\"1\" fill=\"{color}\"/>",

            WorkspaceIconKind.Restart =>
                $"<rect x=\"3\" y=\"3\" width=\"2\" height=\"10\" rx=\"0.8\" fill=\"{color}\"/>" +
                $"<polygon points=\"13,3 6.2,8 13,13\" fill=\"{color}\" stroke=\"{color}\" stroke-width=\"0.9\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.Undo =>
                $"<path d=\"M6 4.5 L2.5 7.5 L6 10.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.6\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
                $"<path d=\"M3 7.5 H9.5 C11.8 7.5 13.5 9 13.5 11 C13.5 12.2 12.6 13 11.2 13\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.6\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.Redo =>
                $"<path d=\"M10 4.5 L13.5 7.5 L10 10.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.6\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
                $"<path d=\"M13 7.5 H6.5 C4.2 7.5 2.5 9 2.5 11 C2.5 12.2 3.4 13 4.8 13\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.6\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.Settings =>
                $"<circle cx=\"8\" cy=\"8\" r=\"2.4\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\"/>" +
                $"<path d=\"M8 2.2 V3.8 M8 12.2 V13.8 M2.2 8 H3.8 M12.2 8 H13.8 M3.9 3.9 L5 5 M11 11 L12.1 12.1 M12.1 3.9 L11 5 M5 11 L3.9 12.1\" stroke=\"{color}\" stroke-width=\"1.6\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.Camera =>
                $"<rect x=\"2\" y=\"4.5\" width=\"8.5\" height=\"7\" rx=\"1.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.4\"/>" +
                $"<polygon points=\"10.8,6.7 14,4.8 14,11.2 10.8,9.3\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.3\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.OrbitReset =>
                $"<path d=\"M12.8 6.4 A5 5 0 1 0 12.5 10.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\"/>" +
                $"<polyline points=\"10.4,6.4 13.1,6.4 13.1,3.7\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.Pin =>
                $"<path d=\"M5.5 3 H10.5 L9.8 7.2 L12 9.4 V10.5 H4 V9.4 L6.2 7.2 Z\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.4\" stroke-linejoin=\"round\"/>" +
                $"<line x1=\"8\" y1=\"10.5\" x2=\"8\" y2=\"14\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.Float =>
                $"<rect x=\"2.5\" y=\"5\" width=\"8\" height=\"8\" rx=\"1.3\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.4\"/>" +
                $"<path d=\"M5.5 5 V3.5 C5.5 2.9 6 2.5 6.6 2.5 H12.5 C13.1 2.5 13.5 2.9 13.5 3.5 V9.4 C13.5 10 13.1 10.5 12.5 10.5 H10.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.4\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.Minimize =>
                $"<line x1=\"3.2\" y1=\"8.5\" x2=\"12.8\" y2=\"8.5\" stroke=\"{color}\" stroke-width=\"1.8\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.DockLayout =>
                $"<rect x=\"2.2\" y=\"2.6\" width=\"11.6\" height=\"10.8\" rx=\"1.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.4\"/>" +
                $"<line x1=\"6\" y1=\"2.8\" x2=\"6\" y2=\"13.2\" stroke=\"{color}\" stroke-width=\"1.3\"/>",

            WorkspaceIconKind.Search =>
                $"<circle cx=\"7\" cy=\"7\" r=\"4.1\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\"/>" +
                $"<line x1=\"10.1\" y1=\"10.1\" x2=\"13.6\" y2=\"13.6\" stroke=\"{color}\" stroke-width=\"1.6\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.Refresh =>
                $"<path d=\"M12.6 5.8 A4.8 4.8 0 1 0 12.8 9.6\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\"/>" +
                $"<polyline points=\"10.1,5.8 13,5.8 13,2.9\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.Plus =>
                $"<line x1=\"8\" y1=\"3.2\" x2=\"8\" y2=\"12.8\" stroke=\"{color}\" stroke-width=\"1.7\" stroke-linecap=\"round\"/>" +
                $"<line x1=\"3.2\" y1=\"8\" x2=\"12.8\" y2=\"8\" stroke=\"{color}\" stroke-width=\"1.7\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.Minus =>
                $"<line x1=\"3.2\" y1=\"8\" x2=\"12.8\" y2=\"8\" stroke=\"{color}\" stroke-width=\"1.7\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.FitView =>
                $"<path d=\"M2.5 5.5 V2.5 H5.5 M10.5 2.5 H13.5 V5.5 M13.5 10.5 V13.5 H10.5 M5.5 13.5 H2.5 V10.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.SnapGrid =>
                $"<circle cx=\"4\" cy=\"4\" r=\"1.2\" fill=\"{color}\"/><circle cx=\"8\" cy=\"4\" r=\"1.2\" fill=\"{color}\"/><circle cx=\"12\" cy=\"4\" r=\"1.2\" fill=\"{color}\"/>" +
                $"<circle cx=\"4\" cy=\"8\" r=\"1.2\" fill=\"{color}\"/><circle cx=\"8\" cy=\"8\" r=\"1.2\" fill=\"{color}\"/><circle cx=\"12\" cy=\"8\" r=\"1.2\" fill=\"{color}\"/>" +
                $"<circle cx=\"4\" cy=\"12\" r=\"1.2\" fill=\"{color}\"/><circle cx=\"8\" cy=\"12\" r=\"1.2\" fill=\"{color}\"/><circle cx=\"12\" cy=\"12\" r=\"1.2\" fill=\"{color}\"/>",

            WorkspaceIconKind.ArrangeVertical =>
                $"<rect x=\"4.5\" y=\"2\" width=\"7\" height=\"3.4\" rx=\"1\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.3\"/>" +
                $"<line x1=\"8\" y1=\"5.4\" x2=\"8\" y2=\"10.4\" stroke=\"{color}\" stroke-width=\"1.3\"/>" +
                $"<rect x=\"4.5\" y=\"10.6\" width=\"7\" height=\"3.4\" rx=\"1\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.3\"/>",

            WorkspaceIconKind.ChevronUp =>
                $"<polyline points=\"3.5,10 8,5.5 12.5,10\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.7\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.ChevronDown =>
                $"<polyline points=\"3.5,6 8,10.5 12.5,6\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.7\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.EyeOpen =>
                $"<path d=\"M1.8 8 C3.4 5 5.6 3.8 8 3.8 C10.4 3.8 12.6 5 14.2 8 C12.6 11 10.4 12.2 8 12.2 C5.6 12.2 3.4 11 1.8 8 Z\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.4\"/>" +
                $"<circle cx=\"8\" cy=\"8\" r=\"2\" fill=\"{color}\"/>",

            WorkspaceIconKind.EyeClosed =>
                $"<path d=\"M2.2 8 C3.8 5.4 5.8 4.2 8 4.2 C10.2 4.2 12.2 5.4 13.8 8\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.4\" stroke-linecap=\"round\"/>" +
                $"<line x1=\"2.8\" y1=\"13.2\" x2=\"13.2\" y2=\"2.8\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.SeverityError =>
                $"<circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\"/>" +
                $"<line x1=\"5.6\" y1=\"5.6\" x2=\"10.4\" y2=\"10.4\" stroke=\"{color}\" stroke-width=\"1.6\" stroke-linecap=\"round\"/>" +
                $"<line x1=\"10.4\" y1=\"5.6\" x2=\"5.6\" y2=\"10.4\" stroke=\"{color}\" stroke-width=\"1.6\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.SeverityWarning =>
                $"<path d=\"M8 2.2 L14.2 13.2 H1.8 Z\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.4\" stroke-linejoin=\"round\"/>" +
                $"<line x1=\"8\" y1=\"6\" x2=\"8\" y2=\"9.6\" stroke=\"{color}\" stroke-width=\"1.6\" stroke-linecap=\"round\"/>" +
                $"<circle cx=\"8\" cy=\"11.5\" r=\"0.9\" fill=\"{color}\"/>",

            WorkspaceIconKind.SeverityInfo =>
                $"<circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\"/>" +
                $"<circle cx=\"8\" cy=\"5.1\" r=\"0.95\" fill=\"{color}\"/>" +
                $"<line x1=\"8\" y1=\"7.4\" x2=\"8\" y2=\"11.2\" stroke=\"{color}\" stroke-width=\"1.6\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.SeveritySuccess =>
                $"<circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\"/>" +
                $"<polyline points=\"5.2,8.2 7.2,10.2 11,6\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.6\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.CheckBoxChecked =>
                $"<rect x=\"1.5\" y=\"1.5\" width=\"13\" height=\"13\" rx=\"3.2\" fill=\"{color}\" stroke=\"{color}\" stroke-width=\"1.2\"/>" +
                $"<polyline points=\"4.2,8.2 6.8,10.8 11.8,5.2\" fill=\"none\" stroke=\"{accent}\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.CheckBoxUnchecked =>
                $"<rect x=\"1.5\" y=\"1.5\" width=\"13\" height=\"13\" rx=\"3.2\" fill=\"{accent}\" stroke=\"{color}\" stroke-width=\"1.4\"/>",

            WorkspaceIconKind.RadioChecked =>
                $"<circle cx=\"8\" cy=\"8\" r=\"6.2\" fill=\"{color}\" stroke=\"{color}\" stroke-width=\"1.2\"/>" +
                $"<circle cx=\"8\" cy=\"8\" r=\"2.6\" fill=\"{accent}\"/>",

            WorkspaceIconKind.RadioUnchecked =>
                $"<circle cx=\"8\" cy=\"8\" r=\"6.2\" fill=\"{accent}\" stroke=\"{color}\" stroke-width=\"1.4\"/>",

            WorkspaceIconKind.SubmenuArrow =>
                $"<polyline points=\"6,3.5 10.5,8 6,12.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.7\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.SliderGrabber =>
                $"<circle cx=\"8\" cy=\"8\" r=\"5.2\" fill=\"{color}\" stroke=\"{accent}\" stroke-width=\"1.6\"/>",

            WorkspaceIconKind.SliderGrabberHover =>
                $"<circle cx=\"8\" cy=\"8\" r=\"6.2\" fill=\"{color}\" stroke=\"{accent}\" stroke-width=\"1.8\"/>",

            WorkspaceIconKind.SliderGrabberDisabled =>
                $"<circle cx=\"8\" cy=\"8\" r=\"4.8\" fill=\"{color}\" stroke=\"{accent}\" stroke-width=\"1.2\" opacity=\"0.6\"/>",

            WorkspaceIconKind.WindowMinimize =>
                $"<line x1=\"3\" y1=\"8.5\" x2=\"13\" y2=\"8.5\" stroke=\"{color}\" stroke-width=\"1.45\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.WindowMaximize =>
                $"<rect x=\"3.2\" y=\"3.2\" width=\"9.6\" height=\"9.6\" rx=\"1.2\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.4\"/>",

            WorkspaceIconKind.WindowRestore =>
                $"<path d=\"M5.5 4.8 V3.4 C5.5 2.9 5.9 2.5 6.4 2.5 H12.6 C13.1 2.5 13.5 2.9 13.5 3.4 V9.6 C13.5 10.1 13.1 10.5 12.6 10.5 H11.2\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.35\" stroke-linecap=\"round\"/>" +
                $"<rect x=\"2.5\" y=\"5.2\" width=\"8.3\" height=\"8.3\" rx=\"1.1\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.35\"/>",

            WorkspaceIconKind.WindowClose =>
                $"<line x1=\"3.6\" y1=\"3.6\" x2=\"12.4\" y2=\"12.4\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\"/>" +
                $"<line x1=\"12.4\" y1=\"3.6\" x2=\"3.6\" y2=\"12.4\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\"/>",

            WorkspaceIconKind.FullscreenEnter =>
                $"<polyline points=\"2.5,6.2 2.5,2.5 6.2,2.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
                $"<polyline points=\"9.8,2.5 13.5,2.5 13.5,6.2\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
                $"<polyline points=\"13.5,9.8 13.5,13.5 9.8,13.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
                $"<polyline points=\"6.2,13.5 2.5,13.5 2.5,9.8\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.FullscreenExit =>
                $"<polyline points=\"6.2,2.5 6.2,6.2 2.5,6.2\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
                $"<polyline points=\"9.8,2.5 9.8,6.2 13.5,6.2\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
                $"<polyline points=\"13.5,9.8 9.8,9.8 9.8,13.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
                $"<polyline points=\"2.5,9.8 6.2,9.8 6.2,13.5\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>",

            WorkspaceIconKind.CommandPalette =>
                $"<rect x=\"1.8\" y=\"2.4\" width=\"12.4\" height=\"11.2\" rx=\"2.2\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.35\"/>" +
                $"<polyline points=\"4.5,5.8 7.2,8.1 4.5,10.4\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
                $"<line x1=\"8.3\" y1=\"10.4\" x2=\"11.6\" y2=\"10.4\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linecap=\"round\"/>",

            _ => string.Empty
        };

        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{sizePx}\" height=\"{sizePx}\" viewBox=\"0 0 16 16\" opacity=\"{alpha}\">{body}</svg>";
    }
}
