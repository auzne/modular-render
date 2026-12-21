using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Built-in film color-grading LUT presets plus <see cref="CustomCubeFile"/> for loading standard
/// Adobe / DaVinci Resolve <c>.cube</c> 1D and 3D LUT files.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BuiltInLutPresetId
{
    [JsonStringEnumMemberName("none")]
    None = 0,

    [JsonStringEnumMemberName("teal_and_orange")]
    TealAndOrange = 1,

    [JsonStringEnumMemberName("kodak_warm_film")]
    KodakWarmFilm = 2,

    [JsonStringEnumMemberName("fuji_cool_anime")]
    FujiCoolAnime = 3,

    [JsonStringEnumMemberName("bleach_bypass")]
    BleachBypass = 4,

    [JsonStringEnumMemberName("vintage_sepia")]
    VintageSepia = 5,

    [JsonStringEnumMemberName("cyberpunk_neon")]
    CyberpunkNeon = 6,

    [JsonStringEnumMemberName("custom_cube_file")]
    CustomCubeFile = 7
}

/// <summary>
/// Engine-agnostic parsed representation of a 1D or 3D <c>.cube</c> color grading LUT.
/// For 3D LUTs, <see cref="RgbData"/> stores <c>Size^3 * 3</c> floats in standard Adobe <c>.cube</c>
/// order (red changes fastest, then green, then blue: <c>idx = (r + g * N + b * N * N) * 3</c>).
/// </summary>
public sealed class CubeLutDocument
{
    public CubeLutDocument(
        string title,
        int size,
        bool is3D,
        SceneVec3 domainMin,
        SceneVec3 domainMax,
        float[] rgbData)
    {
        if (size < 2 || size > 256)
            throw new ArgumentOutOfRangeException(nameof(size), "LUT size must be in [2, 256].");

        var expectedEntries = is3D ? size * size * size : size;
        ArgumentNullException.ThrowIfNull(rgbData);
        if (rgbData.Length != expectedEntries * 3)
            throw new ArgumentException($"Expected {expectedEntries * 3} RGB float values, got {rgbData.Length}.", nameof(rgbData));

        Title = string.IsNullOrWhiteSpace(title) ? "Untitled LUT" : title.Trim();
        Size = size;
        Is3D = is3D;
        DomainMin = domainMin;
        DomainMax = domainMax;
        RgbData = rgbData;
    }

    public string Title { get; }
    public int Size { get; }
    public bool Is3D { get; }
    public SceneVec3 DomainMin { get; }
    public SceneVec3 DomainMax { get; }
    public float[] RgbData { get; }

    public string FormatSummary => Is3D
        ? $"{Size}×{Size}×{Size} 3D LUT — {Title}"
        : $"{Size} 1D LUT — {Title}";

    /// <summary>
    /// Evaluates the LUT at normalized sRGB input <c>(r, g, b)</c> using exact trilinear interpolation
    /// (for 3D LUTs) or per-channel linear interpolation (for 1D LUTs).
    /// </summary>
    public (float R, float G, float B) Sample(float r, float g, float b)
    {
        var nr = NormalizeChannel(r, DomainMin.X, DomainMax.X);
        var ng = NormalizeChannel(g, DomainMin.Y, DomainMax.Y);
        var nb = NormalizeChannel(b, DomainMin.Z, DomainMax.Z);

        if (!Is3D)
        {
            return (
                Sample1DChannel(nr, 0),
                Sample1DChannel(ng, 1),
                Sample1DChannel(nb, 2));
        }

        var maxIdx = Size - 1;
        var fr = nr * maxIdx;
        var fg = ng * maxIdx;
        var fb = nb * maxIdx;

        var r0 = Math.Clamp((int)MathF.Floor(fr), 0, maxIdx);
        var g0 = Math.Clamp((int)MathF.Floor(fg), 0, maxIdx);
        var b0 = Math.Clamp((int)MathF.Floor(fb), 0, maxIdx);
        var r1 = Math.Min(r0 + 1, maxIdx);
        var g1 = Math.Min(g0 + 1, maxIdx);
        var b1 = Math.Min(b0 + 1, maxIdx);

        var tr = fr - r0;
        var tg = fg - g0;
        var tb = fb - b0;

        var c000 = Read3D(r0, g0, b0);
        var c100 = Read3D(r1, g0, b0);
        var c010 = Read3D(r0, g1, b0);
        var c110 = Read3D(r1, g1, b0);
        var c001 = Read3D(r0, g0, b1);
        var c101 = Read3D(r1, g0, b1);
        var c011 = Read3D(r0, g1, b1);
        var c111 = Read3D(r1, g1, b1);

        var c00 = Lerp3(c000, c100, tr);
        var c10 = Lerp3(c010, c110, tr);
        var c01 = Lerp3(c001, c101, tr);
        var c11 = Lerp3(c011, c111, tr);

        var c0 = Lerp3(c00, c10, tg);
        var c1 = Lerp3(c01, c11, tg);

        return Lerp3(c0, c1, tb);
    }

    /// <summary>
    /// Bakes this LUT into a 2D horizontal-slice RGBA8 strip (<c>width = N * N</c>, <c>height = N</c>,
    /// where pixel <c>(x = b * N + r, y = g)</c> stores the mapped RGB color) for GPU shader sampling
    /// across both Vulkan Forward+ and OpenGL Compatibility backends.
    /// </summary>
    public byte[] BakeToHorizontalStripRgba8(out int width, out int height, out int cubeSize, int resampled1DSize = 17)
    {
        cubeSize = Is3D ? Size : Math.Clamp(resampled1DSize, 2, 65);
        width = cubeSize * cubeSize;
        height = cubeSize;
        var bytes = new byte[width * height * 4];
        var denom = MathF.Max(1f, cubeSize - 1);

        for (var g = 0; g < cubeSize; g++)
        {
            for (var b = 0; b < cubeSize; b++)
            {
                for (var r = 0; r < cubeSize; r++)
                {
                    float outR, outG, outB;
                    if (Is3D)
                    {
                        var srcIdx = (r + (g * Size) + (b * Size * Size)) * 3;
                        outR = RgbData[srcIdx];
                        outG = RgbData[srcIdx + 1];
                        outB = RgbData[srcIdx + 2];
                    }
                    else
                    {
                        (outR, outG, outB) = Sample(r / denom, g / denom, b / denom);
                    }

                    var x = (b * cubeSize) + r;
                    var dstIdx = ((g * width) + x) * 4;
                    bytes[dstIdx] = ToByte(outR);
                    bytes[dstIdx + 1] = ToByte(outG);
                    bytes[dstIdx + 2] = ToByte(outB);
                    bytes[dstIdx + 3] = 255;
                }
            }
        }

        return bytes;
    }

    private float Sample1DChannel(float normalized, int channelOffset)
    {
        var maxIdx = Size - 1;
        var f = normalized * maxIdx;
        var i0 = Math.Clamp((int)MathF.Floor(f), 0, maxIdx);
        var i1 = Math.Min(i0 + 1, maxIdx);
        var t = f - i0;
        var v0 = RgbData[(i0 * 3) + channelOffset];
        var v1 = RgbData[(i1 * 3) + channelOffset];
        return v0 + ((v1 - v0) * t);
    }

    private (float R, float G, float B) Read3D(int r, int g, int b)
    {
        var idx = (r + (g * Size) + (b * Size * Size)) * 3;
        return (RgbData[idx], RgbData[idx + 1], RgbData[idx + 2]);
    }

    private static (float R, float G, float B) Lerp3((float R, float G, float B) a, (float R, float G, float B) b, float t) =>
        (a.R + ((b.R - a.R) * t), a.G + ((b.G - a.G) * t), a.B + ((b.B - a.B) * t));

    private static float NormalizeChannel(float v, float min, float max)
    {
        var span = max - min;
        if (MathF.Abs(span) < 1e-6f)
            return 0f;
        return Math.Clamp((v - min) / span, 0f, 1f);
    }

    private static byte ToByte(float v) =>
        (byte)Math.Clamp((int)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f), 0, 255);
}

/// <summary>
/// Pure-C# parser for standard Adobe / DaVinci Resolve <c>.cube</c> 1D and 3D LUT files.
/// </summary>
public static class CubeLutParser
{
    public const string FileExtension = ".cube";

    public static bool IsCubeLutPath(string? filePath) =>
        !string.IsNullOrWhiteSpace(filePath) &&
        filePath.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase);

    public static bool TryParseFile(string filePath, out CubeLutDocument? document, out string? error)
    {
        document = null;
        error = null;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = $"LUT file not found: '{filePath}'.";
            return false;
        }

        try
        {
            var text = File.ReadAllText(filePath);
            document = Parse(text, Path.GetFileNameWithoutExtension(filePath));
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static CubeLutDocument ParseFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"LUT file not found: '{filePath}'.", filePath);

        return Parse(File.ReadAllText(filePath), Path.GetFileNameWithoutExtension(filePath));
    }

    public static CubeLutDocument Parse(string text, string? fallbackTitle = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        var title = string.IsNullOrWhiteSpace(fallbackTitle) ? "Custom LUT" : fallbackTitle.Trim();
        int? size3D = null;
        int? size1D = null;
        var domainMin = new SceneVec3(0f, 0f, 0f);
        var domainMax = new SceneVec3(1f, 1f, 1f);
        var values = new List<float>();

        using var reader = new StringReader(text);
        string? rawLine;
        var lineNumber = 0;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            lineNumber++;
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;

            var commentIdx = line.IndexOf('#');
            if (commentIdx >= 0)
            {
                line = line[..commentIdx].Trim();
                if (line.Length == 0)
                    continue;
            }

            if (line.StartsWith("TITLE", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line[5..].Trim().Trim('"');
                if (!string.IsNullOrWhiteSpace(rest))
                    title = rest;
                continue;
            }

            if (line.StartsWith("LUT_3D_SIZE", StringComparison.OrdinalIgnoreCase))
            {
                var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length < 2 || !int.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSize))
                    throw new InvalidDataException($"Invalid LUT_3D_SIZE on line {lineNumber}.");
                if (parsedSize < 2 || parsedSize > 129)
                    throw new InvalidDataException($"LUT_3D_SIZE {parsedSize} on line {lineNumber} is outside supported range [2, 129].");
                size3D = parsedSize;
                continue;
            }

            if (line.StartsWith("LUT_1D_SIZE", StringComparison.OrdinalIgnoreCase))
            {
                var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length < 2 || !int.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSize))
                    throw new InvalidDataException($"Invalid LUT_1D_SIZE on line {lineNumber}.");
                if (parsedSize < 2 || parsedSize > 256)
                    throw new InvalidDataException($"LUT_1D_SIZE {parsedSize} on line {lineNumber} is outside supported range [2, 256].");
                size1D = parsedSize;
                continue;
            }

            if (line.StartsWith("DOMAIN_MIN", StringComparison.OrdinalIgnoreCase))
            {
                domainMin = ParseVec3Directive(line, "DOMAIN_MIN", lineNumber);
                continue;
            }

            if (line.StartsWith("DOMAIN_MAX", StringComparison.OrdinalIgnoreCase))
            {
                domainMax = ParseVec3Directive(line, "DOMAIN_MAX", lineNumber);
                continue;
            }

            if (line.StartsWith("LUT_1D_INPUT_RANGE", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("LUT_3D_INPUT_RANGE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 ||
                !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ||
                !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var g) ||
                !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) ||
                !float.IsFinite(r) || !float.IsFinite(g) || !float.IsFinite(b))
            {
                throw new InvalidDataException($"Malformed RGB entry on line {lineNumber}: '{line}'.");
            }

            values.Add(r);
            values.Add(g);
            values.Add(b);
        }

        if (size3D.HasValue && size1D.HasValue)
            throw new InvalidDataException(".cube file cannot specify both LUT_3D_SIZE and LUT_1D_SIZE.");
        if (!size3D.HasValue && !size1D.HasValue)
            throw new InvalidDataException(".cube file is missing LUT_3D_SIZE or LUT_1D_SIZE header.");

        var is3D = size3D.HasValue;
        var size = is3D ? size3D!.Value : size1D!.Value;
        var expectedTriplets = is3D ? size * size * size : size;
        var actualTriplets = values.Count / 3;
        if (actualTriplets != expectedTriplets)
            throw new InvalidDataException($"Expected {expectedTriplets} RGB entries for size {size} ({(is3D ? "3D" : "1D")}), found {actualTriplets}.");

        return new CubeLutDocument(title, size, is3D, domainMin, domainMax, values.ToArray());
    }

    private static SceneVec3 ParseVec3Directive(string line, string directive, int lineNumber)
    {
        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4 ||
            !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
            !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
            !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ||
            !float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
        {
            throw new InvalidDataException($"Invalid {directive} values on line {lineNumber}.");
        }

        return new SceneVec3(x, y, z);
    }
}

/// <summary>
/// Deterministically generates and caches built-in analytical film color-grading 3D LUTs
/// so creators can preview and export studio grades with zero external files.
/// </summary>
public static class BuiltInLutCatalog
{
    private const int BuiltInSize = 17;
    private static readonly ConcurrentDictionary<BuiltInLutPresetId, CubeLutDocument> Cache = new();

    public static IReadOnlyList<BuiltInLutPresetId> AllPresets { get; } =
    [
        BuiltInLutPresetId.None,
        BuiltInLutPresetId.TealAndOrange,
        BuiltInLutPresetId.KodakWarmFilm,
        BuiltInLutPresetId.FujiCoolAnime,
        BuiltInLutPresetId.BleachBypass,
        BuiltInLutPresetId.VintageSepia,
        BuiltInLutPresetId.CyberpunkNeon,
        BuiltInLutPresetId.CustomCubeFile
    ];

    public static string GetDisplayName(BuiltInLutPresetId preset) => preset switch
    {
        BuiltInLutPresetId.None => "None (Off)",
        BuiltInLutPresetId.TealAndOrange => "Teal & Orange Cinema",
        BuiltInLutPresetId.KodakWarmFilm => "Kodak Warm Film 2383",
        BuiltInLutPresetId.FujiCoolAnime => "Fuji Cool Anime",
        BuiltInLutPresetId.BleachBypass => "Bleach Bypass Silver",
        BuiltInLutPresetId.VintageSepia => "Vintage Warm Sepia",
        BuiltInLutPresetId.CyberpunkNeon => "Cyberpunk Neon Pop",
        BuiltInLutPresetId.CustomCubeFile => "Custom .cube File...",
        _ => preset.ToString()
    };

    public static CubeLutDocument? TryGetBuiltInLut(BuiltInLutPresetId preset)
    {
        if (preset is BuiltInLutPresetId.None or BuiltInLutPresetId.CustomCubeFile)
            return null;

        return Cache.GetOrAdd(preset, GenerateBuiltIn3DLut);
    }

    private static CubeLutDocument GenerateBuiltIn3DLut(BuiltInLutPresetId preset)
    {
        var data = new float[BuiltInSize * BuiltInSize * BuiltInSize * 3];
        var denom = BuiltInSize - 1f;

        for (var b = 0; b < BuiltInSize; b++)
        {
            var fb = b / denom;
            for (var g = 0; g < BuiltInSize; g++)
            {
                var fg = g / denom;
                for (var r = 0; r < BuiltInSize; r++)
                {
                    var fr = r / denom;
                    var (or, og, ob) = EvaluateAnalyticalPreset(preset, fr, fg, fb);
                    var idx = (r + (g * BuiltInSize) + (b * BuiltInSize * BuiltInSize)) * 3;
                    data[idx] = Math.Clamp(or, 0f, 1f);
                    data[idx + 1] = Math.Clamp(og, 0f, 1f);
                    data[idx + 2] = Math.Clamp(ob, 0f, 1f);
                }
            }
        }

        return new CubeLutDocument(
            GetDisplayName(preset),
            BuiltInSize,
            is3D: true,
            new SceneVec3(0f, 0f, 0f),
            new SceneVec3(1f, 1f, 1f),
            data);
    }

    private static (float R, float G, float B) EvaluateAnalyticalPreset(BuiltInLutPresetId preset, float r, float g, float b)
    {
        var luma = (0.2126f * r) + (0.7152f * g) + (0.0722f * b);
        var shadowWeight = MathF.Pow(1f - luma, 1.8f);
        var highlightWeight = MathF.Pow(luma, 1.4f);

        switch (preset)
        {
            case BuiltInLutPresetId.TealAndOrange:
            {
                var cr = SCurve(r, 0.14f) + (0.09f * highlightWeight) - (0.07f * shadowWeight);
                var cg = SCurve(g, 0.12f) + (0.03f * highlightWeight) + (0.03f * shadowWeight);
                var cb = SCurve(b, 0.14f) - (0.08f * highlightWeight) + (0.10f * shadowWeight);
                return (cr, cg, cb);
            }
            case BuiltInLutPresetId.KodakWarmFilm:
            {
                // Filmic lifted shadows, warm midtones, creamy rolled-off highlights
                var cr = 0.035f + (SCurve(r, 0.18f) * 0.94f) + (0.055f * highlightWeight);
                var cg = 0.025f + (SCurve(g, 0.16f) * 0.93f) + (0.025f * highlightWeight);
                var cb = 0.020f + (SCurve(b, 0.14f) * 0.89f) - (0.035f * highlightWeight) + (0.02f * shadowWeight);
                return (cr, cg, cb);
            }
            case BuiltInLutPresetId.FujiCoolAnime:
            {
                var cr = SCurve(r, 0.10f) - (0.03f * shadowWeight) + (0.02f * highlightWeight);
                var cg = SCurve(g, 0.10f) + (0.035f * shadowWeight) + (0.03f * highlightWeight);
                var cb = SCurve(b, 0.12f) + (0.07f * shadowWeight) + (0.04f * highlightWeight);
                return BoostSaturation(cr, cg, cb, 1.14f);
            }
            case BuiltInLutPresetId.BleachBypass:
            {
                var dr = r + ((luma - r) * 0.55f);
                var dg = g + ((luma - g) * 0.55f);
                var db = b + ((luma - b) * 0.50f);
                return (SCurve(dr, 0.34f), SCurve(dg, 0.34f), SCurve(db, 0.36f) + (0.025f * shadowWeight));
            }
            case BuiltInLutPresetId.VintageSepia:
            {
                var sr = (r * 0.393f) + (g * 0.769f) + (b * 0.189f);
                var sg = (r * 0.349f) + (g * 0.686f) + (b * 0.168f);
                var sb = (r * 0.272f) + (g * 0.534f) + (b * 0.131f);
                var mix = 0.72f;
                var or = 0.04f + ((r + ((sr - r) * mix)) * 0.92f);
                var og = 0.03f + ((g + ((sg - g) * mix)) * 0.91f);
                var ob = 0.025f + ((b + ((sb - b) * mix)) * 0.88f);
                return (or, og, ob);
            }
            case BuiltInLutPresetId.CyberpunkNeon:
            {
                var cr = SCurve(r, 0.20f) + (0.08f * highlightWeight) + (0.04f * shadowWeight);
                var cg = SCurve(g, 0.16f) - (0.03f * shadowWeight) + (0.05f * highlightWeight);
                var cb = SCurve(b, 0.22f) + (0.12f * shadowWeight) + (0.06f * highlightWeight);
                return BoostSaturation(cr, cg, cb, 1.22f);
            }
            default:
                return (r, g, b);
        }
    }

    private static float SCurve(float x, float strength)
    {
        var smooth = x * x * (3f - (2f * x));
        return x + ((smooth - x) * strength);
    }

    private static (float R, float G, float B) BoostSaturation(float r, float g, float b, float factor)
    {
        var l = (0.2126f * r) + (0.7152f * g) + (0.0722f * b);
        return (
            l + ((r - l) * factor),
            l + ((g - l) * factor),
            l + ((b - l) * factor));
    }
}
