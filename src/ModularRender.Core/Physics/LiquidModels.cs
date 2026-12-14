using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Physics;

/// <summary>
/// Built-in visual &amp; motion presets for deterministic shader-driven <c>LiquidSurface</c> props.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LiquidSurfacePreset
{
    [JsonStringEnumMemberName("clear_pool")]
    ClearPool = 0,

    [JsonStringEnumMemberName("ocean_waves")]
    OceanWaves = 1,

    [JsonStringEnumMemberName("calm_pond")]
    CalmPond = 2,

    [JsonStringEnumMemberName("stylized_anime")]
    StylizedAnimeWater = 3,

    [JsonStringEnumMemberName("lava_magma")]
    LavaMagma = 4,

    [JsonStringEnumMemberName("custom")]
    Custom = 5
}

/// <summary>
/// Loop / out-of-range playback behavior for imported baked liquid caches.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LiquidCacheLoopMode
{
    [JsonStringEnumMemberName("clamp")]
    Clamp = 0,

    [JsonStringEnumMemberName("loop")]
    Loop = 1,

    [JsonStringEnumMemberName("ping_pong")]
    PingPong = 2,

    [JsonStringEnumMemberName("hide_outside_range")]
    HideOutsideRange = 3
}

/// <summary>
/// Detected source format of an imported baked liquid cache.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LiquidCacheFormat
{
    [JsonStringEnumMemberName("unknown")]
    Unknown = 0,

    [JsonStringEnumMemberName("glb_sequence")]
    GlbFrameSequence = 1,

    [JsonStringEnumMemberName("glb_animated")]
    GlbAnimated = 2,

    [JsonStringEnumMemberName("alembic")]
    AlembicAbc = 3
}

/// <summary>
/// Optional liquid material look override applied to imported baked liquid caches (in Godot viewport &amp; Blender Cycles).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LiquidCacheMaterialPreset
{
    [JsonStringEnumMemberName("source")]
    KeepSourceMaterial = 0,

    [JsonStringEnumMemberName("clear_water")]
    ClearWater = 1,

    [JsonStringEnumMemberName("ocean_water")]
    OceanWater = 2,

    [JsonStringEnumMemberName("stylized_water")]
    StylizedWater = 3,

    [JsonStringEnumMemberName("molten_lava")]
    MoltenLava = 4
}

/// <summary>
/// Deterministic parameters for a shader-driven water / liquid surface prop (Step 4.6).
/// Evaluates purely from explicit timeline time <c>t</c> and live character world positions (zero frame-delta drift).
/// </summary>
public sealed record LiquidSurfaceSettings
{
    [JsonPropertyName("preset")]
    public LiquidSurfacePreset Preset { get; init; } = LiquidSurfacePreset.ClearPool;

    [JsonPropertyName("width_meters")]
    public float WidthMeters { get; init; } = 4.0f;

    [JsonPropertyName("depth_meters")]
    public float DepthMeters { get; init; } = 4.0f;

    [JsonPropertyName("mesh_subdivisions")]
    public int MeshSubdivisions { get; init; } = 64;

    [JsonPropertyName("wave_amplitude")]
    public float WaveAmplitude { get; init; } = 0.045f;

    [JsonPropertyName("wave_frequency")]
    public float WaveFrequency { get; init; } = 2.4f;

    [JsonPropertyName("wave_speed")]
    public float WaveSpeed { get; init; } = 1.45f;

    [JsonPropertyName("wave_steepness")]
    public float WaveSteepness { get; init; } = 0.32f;

    [JsonPropertyName("shallow_color")]
    public SceneColor ShallowColor { get; init; } = new(0.24f, 0.76f, 0.88f, 0.78f);

    [JsonPropertyName("deep_color")]
    public SceneColor DeepColor { get; init; } = new(0.05f, 0.28f, 0.48f, 0.92f);

    [JsonPropertyName("foam_color")]
    public SceneColor FoamColor { get; init; } = new(0.92f, 0.97f, 1.0f, 1.0f);

    [JsonPropertyName("opacity")]
    public float Opacity { get; init; } = 0.84f;

    [JsonPropertyName("roughness")]
    public float Roughness { get; init; } = 0.08f;

    [JsonPropertyName("refraction_ior")]
    public float RefractionIor { get; init; } = 1.333f;

    [JsonPropertyName("foam_threshold")]
    public float FoamThreshold { get; init; } = 0.68f;

    [JsonPropertyName("foam_intensity")]
    public float FoamIntensity { get; init; } = 0.50f;

    [JsonPropertyName("emission_strength")]
    public float EmissionStrength { get; init; } = 0.0f;

    [JsonPropertyName("stylized_cel")]
    public bool StylizedCel { get; init; } = false;

    [JsonPropertyName("interactive_ripples")]
    public bool InteractiveRipplesEnabled { get; init; } = true;

    [JsonPropertyName("ripple_strength")]
    public float RippleStrength { get; init; } = 0.045f;

    [JsonPropertyName("ripple_radius")]
    public float RippleRadius { get; init; } = 0.90f;

    public static LiquidSurfaceSettings FromPreset(LiquidSurfacePreset preset) => preset switch
    {
        LiquidSurfacePreset.OceanWaves => new LiquidSurfaceSettings
        {
            Preset = LiquidSurfacePreset.OceanWaves,
            WidthMeters = 10.0f,
            DepthMeters = 10.0f,
            MeshSubdivisions = 96,
            WaveAmplitude = 0.16f,
            WaveFrequency = 1.35f,
            WaveSpeed = 1.85f,
            WaveSteepness = 0.58f,
            ShallowColor = new SceneColor(0.14f, 0.52f, 0.68f, 0.88f),
            DeepColor = new SceneColor(0.02f, 0.12f, 0.28f, 0.97f),
            FoamColor = new SceneColor(0.94f, 0.97f, 1.0f, 1.0f),
            Opacity = 0.92f,
            Roughness = 0.11f,
            RefractionIor = 1.333f,
            FoamThreshold = 0.58f,
            FoamIntensity = 0.72f,
            EmissionStrength = 0.0f,
            StylizedCel = false,
            InteractiveRipplesEnabled = true,
            RippleStrength = 0.06f,
            RippleRadius = 1.1f
        },
        LiquidSurfacePreset.CalmPond => new LiquidSurfaceSettings
        {
            Preset = LiquidSurfacePreset.CalmPond,
            WidthMeters = 5.0f,
            DepthMeters = 5.0f,
            MeshSubdivisions = 64,
            WaveAmplitude = 0.018f,
            WaveFrequency = 3.1f,
            WaveSpeed = 0.75f,
            WaveSteepness = 0.18f,
            ShallowColor = new SceneColor(0.18f, 0.48f, 0.44f, 0.82f),
            DeepColor = new SceneColor(0.04f, 0.16f, 0.18f, 0.95f),
            FoamColor = new SceneColor(0.84f, 0.92f, 0.90f, 1.0f),
            Opacity = 0.88f,
            Roughness = 0.04f,
            RefractionIor = 1.333f,
            FoamThreshold = 0.82f,
            FoamIntensity = 0.25f,
            EmissionStrength = 0.0f,
            StylizedCel = false,
            InteractiveRipplesEnabled = true,
            RippleStrength = 0.05f,
            RippleRadius = 0.95f
        },
        LiquidSurfacePreset.StylizedAnimeWater => new LiquidSurfaceSettings
        {
            Preset = LiquidSurfacePreset.StylizedAnimeWater,
            WidthMeters = 5.0f,
            DepthMeters = 5.0f,
            MeshSubdivisions = 64,
            WaveAmplitude = 0.05f,
            WaveFrequency = 2.6f,
            WaveSpeed = 1.55f,
            WaveSteepness = 0.28f,
            ShallowColor = new SceneColor(0.30f, 0.84f, 0.98f, 0.82f),
            DeepColor = new SceneColor(0.09f, 0.42f, 0.78f, 0.92f),
            FoamColor = new SceneColor(0.98f, 0.99f, 1.0f, 1.0f),
            Opacity = 0.86f,
            Roughness = 0.22f,
            RefractionIor = 1.333f,
            FoamThreshold = 0.62f,
            FoamIntensity = 0.85f,
            EmissionStrength = 0.08f,
            StylizedCel = true,
            InteractiveRipplesEnabled = true,
            RippleStrength = 0.055f,
            RippleRadius = 1.0f
        },
        LiquidSurfacePreset.LavaMagma => new LiquidSurfaceSettings
        {
            Preset = LiquidSurfacePreset.LavaMagma,
            WidthMeters = 5.0f,
            DepthMeters = 5.0f,
            MeshSubdivisions = 64,
            WaveAmplitude = 0.09f,
            WaveFrequency = 1.8f,
            WaveSpeed = 0.42f,
            WaveSteepness = 0.45f,
            ShallowColor = new SceneColor(1.0f, 0.42f, 0.06f, 1.0f),
            DeepColor = new SceneColor(0.16f, 0.06f, 0.05f, 1.0f),
            FoamColor = new SceneColor(1.0f, 0.86f, 0.24f, 1.0f),
            Opacity = 1.0f,
            Roughness = 0.58f,
            RefractionIor = 1.5f,
            FoamThreshold = 0.52f,
            FoamIntensity = 0.90f,
            EmissionStrength = 2.1f,
            StylizedCel = false,
            InteractiveRipplesEnabled = true,
            RippleStrength = 0.04f,
            RippleRadius = 0.85f
        },
        _ => new LiquidSurfaceSettings
        {
            Preset = LiquidSurfacePreset.ClearPool
        }
    };

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(Preset))
            errors.Add($"Unsupported LiquidSurface Preset '{Preset}'.");
        if (!float.IsFinite(WidthMeters) || WidthMeters < 0.2f || WidthMeters > 200f)
            errors.Add("LiquidSurface WidthMeters must be in [0.2, 200].");
        if (!float.IsFinite(DepthMeters) || DepthMeters < 0.2f || DepthMeters > 200f)
            errors.Add("LiquidSurface DepthMeters must be in [0.2, 200].");
        if (MeshSubdivisions < 8 || MeshSubdivisions > 256)
            errors.Add("LiquidSurface MeshSubdivisions must be in [8, 256].");
        if (!float.IsFinite(WaveAmplitude) || WaveAmplitude < 0f || WaveAmplitude > 2.0f)
            errors.Add("LiquidSurface WaveAmplitude must be in [0, 2.0].");
        if (!float.IsFinite(WaveFrequency) || WaveFrequency < 0.1f || WaveFrequency > 20f)
            errors.Add("LiquidSurface WaveFrequency must be in [0.1, 20].");
        if (!float.IsFinite(WaveSpeed) || WaveSpeed < 0f || WaveSpeed > 10f)
            errors.Add("LiquidSurface WaveSpeed must be in [0, 10].");
        if (!float.IsFinite(WaveSteepness) || WaveSteepness < 0f || WaveSteepness > 1f)
            errors.Add("LiquidSurface WaveSteepness must be in [0, 1].");
        if (!float.IsFinite(Opacity) || Opacity < 0.05f || Opacity > 1f)
            errors.Add("LiquidSurface Opacity must be in [0.05, 1].");
        if (!float.IsFinite(Roughness) || Roughness < 0f || Roughness > 1f)
            errors.Add("LiquidSurface Roughness must be in [0, 1].");
        if (!float.IsFinite(RefractionIor) || RefractionIor < 1.0f || RefractionIor > 2.5f)
            errors.Add("LiquidSurface RefractionIor must be in [1.0, 2.5].");
        if (!float.IsFinite(EmissionStrength) || EmissionStrength < 0f || EmissionStrength > 20f)
            errors.Add("LiquidSurface EmissionStrength must be in [0, 20].");
        if (!float.IsFinite(RippleStrength) || RippleStrength < 0f || RippleStrength > 0.5f)
            errors.Add("LiquidSurface RippleStrength must be in [0, 0.5].");
        if (!float.IsFinite(RippleRadius) || RippleRadius < 0.1f || RippleRadius > 5f)
            errors.Add("LiquidSurface RippleRadius must be in [0.1, 5].");
        return errors;
    }
}

/// <summary>
/// Configuration for an imported baked liquid simulation cache (Blender Mantaflow <c>.glb</c>/<c>.gltf</c>
/// numbered mesh frame sequence, animated <c>.glb</c> morph/node cache, or native Alembic <c>.abc</c> file).
/// </summary>
public sealed record LiquidCacheSettings
{
    /// <summary>
    /// Primary source path: either a single <c>.abc</c> Alembic file, an animated <c>.glb</c>/<c>.gltf</c>,
    /// or any frame file / folder belonging to a numbered <c>.glb</c>/<c>.gltf</c> frame sequence.
    /// </summary>
    [JsonPropertyName("source_path")]
    public string SourcePath { get; init; } = string.Empty;

    /// <summary>
    /// Optional preview <c>.glb</c> frame sequence generated from an <c>.abc</c> Alembic cache via Blender CLI,
    /// allowing live real-time scrubbing in Godot while preserving <see cref="SourcePath"/> (<c>.abc</c>)
    /// for native Step 4.5 Blender Cycles rendering.
    /// </summary>
    [JsonPropertyName("preview_glb_sequence_path")]
    public string? PreviewGlbSequencePath { get; init; }

    [JsonPropertyName("source_fps")]
    public float SourceFps { get; init; } = 24f;

    [JsonPropertyName("start_offset_seconds")]
    public float StartOffsetSeconds { get; init; } = 0f;

    [JsonPropertyName("playback_speed")]
    public float PlaybackSpeed { get; init; } = 1.0f;

    [JsonPropertyName("loop_mode")]
    public LiquidCacheLoopMode LoopMode { get; init; } = LiquidCacheLoopMode.Clamp;

    [JsonPropertyName("material_preset")]
    public LiquidCacheMaterialPreset MaterialPreset { get; init; } = LiquidCacheMaterialPreset.ClearWater;

    [JsonPropertyName("tint_color")]
    public SceneColor TintColor { get; init; } = new(0.24f, 0.74f, 0.90f, 0.82f);

    [JsonPropertyName("opacity")]
    public float Opacity { get; init; } = 0.82f;

    [JsonPropertyName("roughness")]
    public float Roughness { get; init; } = 0.06f;

    [JsonPropertyName("refraction_ior")]
    public float RefractionIor { get; init; } = 1.333f;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!float.IsFinite(SourceFps) || SourceFps < 1f || SourceFps > 240f)
            errors.Add("LiquidCache SourceFps must be in [1, 240].");
        if (!float.IsFinite(StartOffsetSeconds))
            errors.Add("LiquidCache StartOffsetSeconds must be finite.");
        if (!float.IsFinite(PlaybackSpeed) || PlaybackSpeed <= 0f || PlaybackSpeed > 10f)
            errors.Add("LiquidCache PlaybackSpeed must be in (0, 10].");
        if (!Enum.IsDefined(LoopMode))
            errors.Add($"Unsupported LiquidCache LoopMode '{LoopMode}'.");
        if (!Enum.IsDefined(MaterialPreset))
            errors.Add($"Unsupported LiquidCache MaterialPreset '{MaterialPreset}'.");
        if (!float.IsFinite(Opacity) || Opacity < 0.05f || Opacity > 1f)
            errors.Add("LiquidCache Opacity must be in [0.05, 1].");
        if (!float.IsFinite(Roughness) || Roughness < 0f || Roughness > 1f)
            errors.Add("LiquidCache Roughness must be in [0, 1].");
        if (!float.IsFinite(RefractionIor) || RefractionIor < 1.0f || RefractionIor > 2.5f)
            errors.Add("LiquidCache RefractionIor must be in [1.0, 2.5].");
        return errors;
    }
}

/// <summary>
/// Resolved inspection summary of a <see cref="LiquidCacheSettings"/> source on disk.
/// </summary>
public sealed record LiquidCacheSequenceInfo(
    LiquidCacheFormat Format,
    string PrimaryPath,
    IReadOnlyList<string> FrameFiles,
    string DisplaySummary)
{
    public int FrameCount => FrameFiles.Count;
    public bool Exists => Format switch
    {
        LiquidCacheFormat.GlbFrameSequence => FrameFiles.Count > 0,
        LiquidCacheFormat.GlbAnimated or LiquidCacheFormat.AlembicAbc => !string.IsNullOrWhiteSpace(PrimaryPath) && File.Exists(PrimaryPath),
        _ => false
    };
}

/// <summary>
/// Result of deterministically evaluating a baked liquid cache at an explicit timeline timestamp.
/// </summary>
public readonly record struct LiquidCacheFrameEvaluation(
    bool IsVisible,
    int FrameIndex,
    float LocalTimeSeconds);

/// <summary>
/// Pure-C# helper discovering numbered <c>.glb</c>/<c>.gltf</c> Mantaflow liquid frame sequences,
/// identifying <c>.abc</c> Alembic caches, and evaluating exact frame indices deterministically.
/// </summary>
public static partial class LiquidCacheScanner
{
    private static readonly HashSet<string> MeshFrameExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".glb",
        ".gltf"
    };

    [GeneratedRegex(@"^(?<prefix>.*?)(?<digits>\d+)$", RegexOptions.Compiled)]
    private static partial Regex TrailingDigitsRegex();

    public static bool IsSupportedLiquidCachePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var ext = Path.GetExtension(path);
        return string.Equals(ext, ".glb", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".gltf", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".abc", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsAlembicPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        string.Equals(Path.GetExtension(path), ".abc", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Inspects <paramref name="sourcePath"/> (file or directory) and discovers any numbered sibling
    /// <c>.glb</c>/<c>.gltf</c> frame sequence sorted numerically.
    /// </summary>
    public static LiquidCacheSequenceInfo InspectSource(string? sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return new LiquidCacheSequenceInfo(LiquidCacheFormat.Unknown, string.Empty, [], "No liquid cache assigned");

        var trimmed = sourcePath.Trim();
        if (Directory.Exists(trimmed))
        {
            var glbFrames = DiscoverFramesInDirectory(trimmed, prefixFilter: null, extensionFilter: null);
            if (glbFrames.Count > 1)
            {
                return new LiquidCacheSequenceInfo(
                    LiquidCacheFormat.GlbFrameSequence,
                    glbFrames[0],
                    glbFrames,
                    $"GLB Sequence ({glbFrames.Count} frames)");
            }

            if (glbFrames.Count == 1)
            {
                return new LiquidCacheSequenceInfo(
                    LiquidCacheFormat.GlbAnimated,
                    glbFrames[0],
                    glbFrames,
                    $"Animated GLB ({Path.GetFileName(glbFrames[0])})");
            }

            var firstAbc = Directory.EnumerateFiles(trimmed, "*.abc", SearchOption.TopDirectoryOnly)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(firstAbc))
            {
                return new LiquidCacheSequenceInfo(
                    LiquidCacheFormat.AlembicAbc,
                    firstAbc,
                    [firstAbc],
                    $"Alembic (.abc — Cycles Native)");
            }

            return new LiquidCacheSequenceInfo(LiquidCacheFormat.Unknown, trimmed, [], "Empty cache directory");
        }

        var ext = Path.GetExtension(trimmed);
        if (string.Equals(ext, ".abc", StringComparison.OrdinalIgnoreCase))
        {
            var exists = File.Exists(trimmed);
            return new LiquidCacheSequenceInfo(
                LiquidCacheFormat.AlembicAbc,
                trimmed,
                exists ? [trimmed] : [],
                exists ? $"Alembic ({Path.GetFileName(trimmed)} — Cycles Native)" : $"Missing Alembic ({Path.GetFileName(trimmed)})");
        }

        if (MeshFrameExtensions.Contains(ext))
        {
            if (!File.Exists(trimmed))
                return new LiquidCacheSequenceInfo(LiquidCacheFormat.GlbAnimated, trimmed, [], $"Missing cache ({Path.GetFileName(trimmed)})");

            var dir = Path.GetDirectoryName(Path.GetFullPath(trimmed));
            var stem = Path.GetFileNameWithoutExtension(trimmed);
            var match = TrailingDigitsRegex().Match(stem);
            if (!string.IsNullOrEmpty(dir) && match.Success)
            {
                var prefix = match.Groups["prefix"].Value;
                var frames = DiscoverFramesInDirectory(dir, prefix, ext);
                if (frames.Count > 1)
                {
                    return new LiquidCacheSequenceInfo(
                        LiquidCacheFormat.GlbFrameSequence,
                        trimmed,
                        frames,
                        $"GLB Sequence ({frames.Count} frames)");
                }
            }

            return new LiquidCacheSequenceInfo(
                LiquidCacheFormat.GlbAnimated,
                trimmed,
                [trimmed],
                $"Animated GLB ({Path.GetFileName(trimmed)})");
        }

        return new LiquidCacheSequenceInfo(LiquidCacheFormat.Unknown, trimmed, [], $"Unsupported cache format '{ext}'");
    }

    /// <summary>
    /// Deterministically evaluates which 0-based frame index (and local time in seconds) should be active
    /// for a baked liquid cache at <paramref name="timelineTimeSeconds"/>.
    /// </summary>
    public static LiquidCacheFrameEvaluation EvaluateCacheFrame(
        LiquidCacheSettings settings,
        int totalFrameCount,
        float timelineTimeSeconds)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var count = Math.Max(0, totalFrameCount);
        if (count == 0)
            return new LiquidCacheFrameEvaluation(false, 0, 0f);

        var fps = float.IsFinite(settings.SourceFps) && settings.SourceFps > 0f ? settings.SourceFps : 24f;
        var speed = float.IsFinite(settings.PlaybackSpeed) && settings.PlaybackSpeed > 0f ? settings.PlaybackSpeed : 1f;
        var localTime = (timelineTimeSeconds - settings.StartOffsetSeconds) * speed;
        var duration = count / fps;

        if (count == 1)
        {
            if (settings.LoopMode == LiquidCacheLoopMode.HideOutsideRange && (localTime < -1e-4f || localTime > duration + 1e-4f))
                return new LiquidCacheFrameEvaluation(false, 0, MathF.Max(0f, localTime));
            return new LiquidCacheFrameEvaluation(true, 0, MathF.Max(0f, localTime));
        }

        var rawFrame = (int)MathF.Floor(localTime * fps + 1e-4f);
        switch (settings.LoopMode)
        {
            case LiquidCacheLoopMode.HideOutsideRange:
                if (rawFrame < 0 || rawFrame >= count)
                    return new LiquidCacheFrameEvaluation(false, Math.Clamp(rawFrame, 0, count - 1), Math.Clamp(localTime, 0f, duration));
                return new LiquidCacheFrameEvaluation(true, rawFrame, localTime);

            case LiquidCacheLoopMode.Loop:
            {
                var wrappedFrame = ((rawFrame % count) + count) % count;
                var wrappedTime = ((localTime % duration) + duration) % duration;
                return new LiquidCacheFrameEvaluation(true, wrappedFrame, wrappedTime);
            }

            case LiquidCacheLoopMode.PingPong:
            {
                var period = (count - 1) * 2;
                var mod = ((rawFrame % period) + period) % period;
                var idx = mod < count ? mod : period - mod;
                var pingTime = idx / fps;
                return new LiquidCacheFrameEvaluation(true, Math.Clamp(idx, 0, count - 1), pingTime);
            }

            default: // Clamp
            {
                var clampedIdx = Math.Clamp(rawFrame, 0, count - 1);
                var clampedTime = Math.Clamp(localTime, 0f, MathF.Max(0f, (count - 1) / fps));
                return new LiquidCacheFrameEvaluation(true, clampedIdx, clampedTime);
            }
        }
    }

    private static List<string> DiscoverFramesInDirectory(string directory, string? prefixFilter, string? extensionFilter)
    {
        var numbered = new List<(long FrameNumber, string Path)>();
        var unnumbered = new List<string>();

        IEnumerable<string> candidates;
        try
        {
            candidates = Directory.EnumerateFiles(directory, "*.*", SearchOption.TopDirectoryOnly);
        }
        catch (Exception)
        {
            return [];
        }

        foreach (var file in candidates)
        {
            var ext = Path.GetExtension(file);
            if (!MeshFrameExtensions.Contains(ext))
                continue;
            if (!string.IsNullOrEmpty(extensionFilter) && !string.Equals(ext, extensionFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            var stem = Path.GetFileNameWithoutExtension(file);
            var match = TrailingDigitsRegex().Match(stem);
            if (match.Success)
            {
                var prefix = match.Groups["prefix"].Value;
                if (prefixFilter is not null && !string.Equals(prefix, prefixFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (long.TryParse(match.Groups["digits"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
                {
                    numbered.Add((num, Path.GetFullPath(file)));
                    continue;
                }
            }

            if (prefixFilter is null)
                unnumbered.Add(Path.GetFullPath(file));
        }

        if (numbered.Count > 0)
        {
            numbered.Sort((a, b) =>
            {
                var cmp = a.FrameNumber.CompareTo(b.FrameNumber);
                return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
            });
            return numbered.Select(x => x.Path).ToList();
        }

        unnumbered.Sort(StringComparer.OrdinalIgnoreCase);
        return unnumbered;
    }
}
