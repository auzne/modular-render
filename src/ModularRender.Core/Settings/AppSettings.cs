using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Export;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Settings;

/// <summary>
/// Graphics rendering backend selected for Godot 4 startup (<c>user://override.cfg</c>).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphicsBackendMode
{
    /// <summary>
    /// Godot Forward+ Vulkan renderer (default / recommended).
    /// </summary>
    Vulkan = 0,

    /// <summary>
    /// Godot Compatibility OpenGL renderer for older GPUs, VMs, or Vulkan driver workarounds.
    /// </summary>
    OpenGL = 1
}

/// <summary>
/// 3D Multisample Anti-Aliasing quality for the interactive 3D viewport and deterministic export viewport.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ViewportMsaaLevel
{
    Off = 0,
    Msaa2x = 1,
    Msaa4x = 2,
    Msaa8x = 3
}

/// <summary>
/// Software-wide user preferences persisted across projects in <c>user://app_settings.json</c>.
/// </summary>
public sealed record AppSettings
{
    public const int CurrentSchemaVersion = 1;
    public const string DefaultThemeId = BuiltInWorkspaceThemes.DarkId;
    public const string LightThemeId = BuiltInWorkspaceThemes.LightId;
    public const string HighContrastThemeId = BuiltInWorkspaceThemes.HighContrastId;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    // --- Graphics & Viewport ---
    public GraphicsBackendMode GraphicsBackend { get; init; } = GraphicsBackendMode.Vulkan;
    public ViewportMsaaLevel ViewportMsaa { get; init; } = ViewportMsaaLevel.Msaa2x;
    public bool VSyncEnabled { get; init; } = true;

    /// <summary>
    /// Interactive viewport frame-rate cap (<c>0</c> = Unlimited).
    /// </summary>
    public int ViewportMaxFps { get; init; } = 0;

    public LookbookPresetId DefaultLookbookPreset { get; init; } = LookbookPresetId.SoftStudioPbr;

    /// <summary>
    /// Multiplier for interactive 3D viewport orbit and pan speed (<c>0.25..3.0</c>, default <c>1.0</c>).
    /// </summary>
    public float ViewportOrbitSensitivity { get; init; } = 1.0f;

    /// <summary>
    /// When <c>true</c>, reverses vertical pitch drag direction in the 3D orbit camera.
    /// </summary>
    public bool InvertViewportOrbitY { get; init; } = false;

    /// <summary>
    /// Displays the editor-only 3D ground ring &amp; halo around the selected character, prop, or scenery.
    /// </summary>
    public bool ShowSelectionHighlight { get; init; } = true;

    // --- Workspace & Controls ---
    /// <summary>
    /// Integrates minimize/maximize/close window controls into the top studio bar (borderless Chrome-style chrome)
    /// to reclaim vertical screen space while preserving a unified theme.
    /// </summary>
    public bool UseIntegratedTitleBar { get; init; } = true;

    public bool ShowLauncherOnStartup { get; init; } = true;
    public bool UseNativeFileDialogs { get; init; } = true;

    /// <summary>
    /// When <c>false</c> (default), mouse wheel scrolls vertically and Shift+wheel scrolls horizontally.
    /// When <c>true</c>, normal wheel scrolls horizontally and Shift+wheel scrolls vertically.
    /// </summary>
    public bool InvertTimelineScroll { get; init; } = false;

    public bool ConfirmUnsavedOnExit { get; init; } = true;

    /// <summary>
    /// Enables periodic background auto-save recovery snapshots for unsaved project edits.
    /// </summary>
    public bool AutoSaveEnabled { get; init; } = true;

    /// <summary>
    /// Interval in minutes between periodic background auto-save snapshots (<c>1..60</c>, default <c>3</c>).
    /// </summary>
    public int AutoSaveIntervalMinutes { get; init; } = 3;

    /// <summary>
    /// Maximum rolling auto-save snapshots retained per editing session (<c>1..20</c>, default <c>5</c>).
    /// </summary>
    public int AutoSaveMaxBackups { get; init; } = 5;

    public bool LoopPlaybackByDefault { get; init; } = true;
    public bool ShowTransitionGhostsByDefault { get; init; } = false;
    public bool ShowPropAnchorGizmos { get; init; } = true;

    /// <summary>
    /// Enables snap-to-grid by default in the Scene Flow Graph canvas.
    /// </summary>
    public bool SceneFlowSnapToGrid { get; init; } = true;

    /// <summary>
    /// Grid cell size in graph pixels used by Scene Flow Graph snapping (<c>10..60</c>, default <c>20</c>).
    /// </summary>
    public int SceneFlowGridStep { get; init; } = 20;

    /// <summary>
    /// Maximum number of Undo steps retained in memory (<c>20..1000</c>, default <c>200</c>).
    /// </summary>
    public int MaxUndoHistoryDepth { get; init; } = 200;

    public string LocaleCode { get; init; } = "en";
    public string ThemeId { get; init; } = DefaultThemeId;

    /// <summary>
    /// User-customized keyboard shortcut overrides keyed by <see cref="ShortcutActionIds"/>
    /// (canonical chord string, or empty string when explicitly unbound).
    /// </summary>
    public KeyBindingOverrides KeyBindings { get; init; } = new();

    // --- Export & Tools ---
    public string? FfmpegExecutablePath { get; init; }
    public string? BlenderExecutablePath { get; init; }
    public int DefaultProjectFps { get; init; } = 30;
    public string? DefaultExportDirectory { get; init; }

    /// <summary>
    /// Temporarily disables VSync and removes the FPS cap during deterministic video/image-sequence
    /// export so the GPU renders frames as quickly as possible without waiting on display refresh.
    /// </summary>
    public bool UncapFpsDuringExport { get; init; } = true;

    /// <summary>
    /// Preferred video encoder backend (<see cref="VideoEncoderBackend.Auto"/> uses a verified GPU
    /// encoder when available and falls back to CPU software encoding).
    /// </summary>
    public VideoEncoderBackend PreferredVideoEncoder { get; init; } = VideoEncoderBackend.Auto;

    /// <summary>
    /// Enables bounded background <c>Channel&lt;T&gt;</c> frame encoding / parallel image saving so the
    /// GPU render loop does not stall waiting on FFmpeg stdin writes or PNG/EXR disk compression.
    /// </summary>
    public bool AsyncExportPipeline { get; init; } = true;

    /// <summary>
    /// Maximum buffered frames held in RAM by the async export queue (<c>2..16</c>).
    /// </summary>
    public int AsyncExportQueueCapacity { get; init; } = 6;

    /// <summary>
    /// Uses the optional native C++ <c>libav</c> GDExtension encoder directly for supported software
    /// video exports (eliminating FFmpeg subprocess piping overhead), automatically falling back to
    /// FFmpeg CLI for audio muxing, GPU hardware encoders, or when <c>libav</c> is not linked.
    /// </summary>
    public bool PreferNativeLibavEncoder { get; init; } = true;

    // --- Community Marketplace ---
    /// <summary>
    /// When <c>true</c>, displays community marketplace items explicitly marked <c>nsfw: true</c>.
    /// Disabled (<c>false</c>) by default.
    /// </summary>
    public bool ShowNsfwCommunityContent { get; init; } = false;

    public static AppSettings Defaults => new();

    public AppSettings Normalize()
    {
        var normalizedFpsCap = ViewportMaxFps <= 0 ? 0 : Math.Clamp(ViewportMaxFps, 15, 360);
        var normalizedProjectFps = Math.Clamp(DefaultProjectFps, 1, 120);
        var normalizedLocale = string.IsNullOrWhiteSpace(LocaleCode) ? "en" : LocaleCode.Trim();
        var normalizedThemeId = NormalizeThemeId(ThemeId);
        var normalizedKeyBindings = KeyboardShortcutMap.NormalizeOverrides(KeyBindings);
        var normalizedFfmpeg = string.IsNullOrWhiteSpace(FfmpegExecutablePath) ? null : FfmpegExecutablePath.Trim();
        var normalizedBlender = string.IsNullOrWhiteSpace(BlenderExecutablePath) ? null : BlenderExecutablePath.Trim();
        var normalizedExportDir = string.IsNullOrWhiteSpace(DefaultExportDirectory) ? null : DefaultExportDirectory.Trim();

        var backend = Enum.IsDefined(GraphicsBackend) ? GraphicsBackend : GraphicsBackendMode.Vulkan;
        var msaa = Enum.IsDefined(ViewportMsaa) ? ViewportMsaa : ViewportMsaaLevel.Msaa2x;
        var lookbook = Enum.IsDefined(DefaultLookbookPreset) ? DefaultLookbookPreset : LookbookPresetId.SoftStudioPbr;
        var videoEncoder = Enum.IsDefined(PreferredVideoEncoder) ? PreferredVideoEncoder : VideoEncoderBackend.Auto;
        var queueCapacity = Math.Clamp(AsyncExportQueueCapacity, 2, 16);
        var orbitSensitivity = float.IsFinite(ViewportOrbitSensitivity)
            ? Math.Clamp(ViewportOrbitSensitivity, 0.25f, 3.0f)
            : 1.0f;
        var gridStep = Math.Clamp(SceneFlowGridStep, 10, 60);
        var undoDepth = Math.Clamp(MaxUndoHistoryDepth, 20, 1000);
        var autoSaveInterval = Math.Clamp(AutoSaveIntervalMinutes, 1, 60);
        var autoSaveMaxBackups = Math.Clamp(AutoSaveMaxBackups, 1, 20);

        return this with
        {
            SchemaVersion = CurrentSchemaVersion,
            GraphicsBackend = backend,
            ViewportMsaa = msaa,
            ViewportMaxFps = normalizedFpsCap,
            DefaultLookbookPreset = lookbook,
            ViewportOrbitSensitivity = orbitSensitivity,
            SceneFlowGridStep = gridStep,
            MaxUndoHistoryDepth = undoDepth,
            AutoSaveIntervalMinutes = autoSaveInterval,
            AutoSaveMaxBackups = autoSaveMaxBackups,
            LocaleCode = normalizedLocale,
            ThemeId = normalizedThemeId,
            KeyBindings = normalizedKeyBindings,
            FfmpegExecutablePath = normalizedFfmpeg,
            BlenderExecutablePath = normalizedBlender,
            DefaultProjectFps = normalizedProjectFps,
            DefaultExportDirectory = normalizedExportDir,
            PreferredVideoEncoder = videoEncoder,
            AsyncExportQueueCapacity = queueCapacity
        };
    }

    public static string NormalizeThemeId(string? themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId))
            return DefaultThemeId;

        var lowered = themeId.Trim().ToLowerInvariant();
        if (BuiltInWorkspaceThemes.TryGet(lowered, out var builtIn))
            return builtIn.Id;

        return UserThemeLibrary.IsValidThemeId(lowered) ? lowered : DefaultThemeId;
    }

    public static string ToGodotRenderingMethod(GraphicsBackendMode mode) => mode switch
    {
        GraphicsBackendMode.OpenGL => "gl_compatibility",
        _ => "forward_plus"
    };

    public static GraphicsBackendMode? FromGodotRenderingMethod(string? renderingMethod)
    {
        if (string.IsNullOrWhiteSpace(renderingMethod))
            return null;

        return renderingMethod.Trim().ToLowerInvariant() switch
        {
            "forward_plus" or "mobile" => GraphicsBackendMode.Vulkan,
            "gl_compatibility" => GraphicsBackendMode.OpenGL,
            _ => null
        };
    }

    /// <summary>
    /// Builds the Godot 4 <c>override.cfg</c> content applied before <c>RenderingServer</c> initialization.
    /// </summary>
    public static string BuildGodotOverrideCfg(GraphicsBackendMode mode)
    {
        var method = ToGodotRenderingMethod(mode);
        var sb = new StringBuilder();
        sb.AppendLine("; Generated by Modular Render Settings.");
        sb.AppendLine("; Loaded by Godot before initializing the graphics backend.");
        sb.AppendLine();
        sb.AppendLine("[rendering]");
        sb.AppendLine($"renderer/rendering_method=\"{method}\"");
        return sb.ToString();
    }
}

/// <summary>
/// Persists <see cref="AppSettings"/> to JSON and synchronizes Godot's startup <c>override.cfg</c>.
/// </summary>
public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _settingsFilePath;
    private readonly string? _godotOverrideCfgPath;

    public AppSettingsStore(string settingsFilePath, string? godotOverrideCfgPath = null)
    {
        if (string.IsNullOrWhiteSpace(settingsFilePath))
            throw new ArgumentException("Settings file path is required.", nameof(settingsFilePath));

        _settingsFilePath = settingsFilePath;
        _godotOverrideCfgPath = godotOverrideCfgPath;
        Current = AppSettings.Defaults;
    }

    public string SettingsFilePath => _settingsFilePath;
    public string? GodotOverrideCfgPath => _godotOverrideCfgPath;
    public AppSettings Current { get; private set; }

    public AppSettings Load()
    {
        if (!File.Exists(_settingsFilePath))
        {
            Current = AppSettings.Defaults;
            return Current;
        }

        try
        {
            var json = File.ReadAllText(_settingsFilePath);
            var deserialized = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            Current = (deserialized ?? AppSettings.Defaults).Normalize();
        }
        catch (Exception)
        {
            Current = AppSettings.Defaults;
        }

        return Current;
    }

    public AppSettings Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Current = settings.Normalize();

        TryWriteFile(_settingsFilePath, JsonSerializer.Serialize(Current, JsonOptions));

        if (!string.IsNullOrWhiteSpace(_godotOverrideCfgPath))
            TryWriteFile(_godotOverrideCfgPath, AppSettings.BuildGodotOverrideCfg(Current.GraphicsBackend));

        return Current;
    }

    public AppSettings ResetToDefaults() => Save(AppSettings.Defaults);

    /// <summary>
    /// Ensures Godot's startup <c>override.cfg</c> matches the currently loaded <see cref="AppSettings.GraphicsBackend"/>.
    /// Useful when settings were copied or edited directly in the OS config directory on a fresh machine.
    /// </summary>
    public void SyncGodotOverrideCfg()
    {
        if (string.IsNullOrWhiteSpace(_godotOverrideCfgPath))
            return;

        var desired = AppSettings.BuildGodotOverrideCfg(Current.GraphicsBackend);
        try
        {
            if (File.Exists(_godotOverrideCfgPath) &&
                string.Equals(File.ReadAllText(_godotOverrideCfgPath), desired, StringComparison.Ordinal))
            {
                return;
            }
        }
        catch (Exception)
        {
            // Fall through and attempt write.
        }

        TryWriteFile(_godotOverrideCfgPath, desired);
    }

    public string ToJson() => JsonSerializer.Serialize(Current, JsonOptions);

    public static AppSettings FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return AppSettings.Defaults;

        var parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        return (parsed ?? AppSettings.Defaults).Normalize();
    }

    private static void TryWriteFile(string path, string contents)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            ModularRender.Core.Packaging.AtomicFileWriter.WriteAllText(path, contents);
        }
        catch (Exception)
        {
            // Ignore read-only user:// environments (e.g., sandboxed headless test runs).
        }
    }
}
