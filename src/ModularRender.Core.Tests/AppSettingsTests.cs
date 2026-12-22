using System;
using System.IO;
using ModularRender.Core.Export;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class AppSettingsTests
{
    [Fact]
    public void Defaults_UseVulkanAndSensibleStudioPreferences()
    {
        var defaults = AppSettings.Defaults;

        Assert.Equal(AppSettings.CurrentSchemaVersion, defaults.SchemaVersion);
        Assert.Equal(GraphicsBackendMode.Vulkan, defaults.GraphicsBackend);
        Assert.Equal(ViewportMsaaLevel.Msaa2x, defaults.ViewportMsaa);
        Assert.True(defaults.VSyncEnabled);
        Assert.Equal(0, defaults.ViewportMaxFps);
        Assert.Equal(LookbookPresetId.SoftStudioPbr, defaults.DefaultLookbookPreset);
        Assert.Equal(1.0f, defaults.ViewportOrbitSensitivity);
        Assert.False(defaults.InvertViewportOrbitY);
        Assert.True(defaults.ShowSelectionHighlight);
        Assert.True(defaults.UseIntegratedTitleBar);
        Assert.True(defaults.ShowLauncherOnStartup);
        Assert.True(defaults.UseNativeFileDialogs);
        Assert.False(defaults.InvertTimelineScroll);
        Assert.True(defaults.ConfirmUnsavedOnExit);
        Assert.True(defaults.AutoSaveEnabled);
        Assert.Equal(3, defaults.AutoSaveIntervalMinutes);
        Assert.Equal(5, defaults.AutoSaveMaxBackups);
        Assert.True(defaults.LoopPlaybackByDefault);
        Assert.False(defaults.ShowTransitionGhostsByDefault);
        Assert.True(defaults.ShowPropAnchorGizmos);
        Assert.True(defaults.SceneFlowSnapToGrid);
        Assert.Equal(20, defaults.SceneFlowGridStep);
        Assert.Equal(200, defaults.MaxUndoHistoryDepth);
        Assert.Equal("en", defaults.LocaleCode);
        Assert.Equal(AppSettings.DefaultThemeId, defaults.ThemeId);
        Assert.Null(defaults.FfmpegExecutablePath);
        Assert.Equal(30, defaults.DefaultProjectFps);
        Assert.Null(defaults.DefaultExportDirectory);
        Assert.True(defaults.UncapFpsDuringExport);
        Assert.Equal(VideoEncoderBackend.Auto, defaults.PreferredVideoEncoder);
        Assert.True(defaults.AsyncExportPipeline);
        Assert.Equal(6, defaults.AsyncExportQueueCapacity);
    }

    [Fact]
    public void Normalize_ClampsOutOfRangeValuesAndTrimsBlankPaths()
    {
        var raw = new AppSettings
        {
            SchemaVersion = 99,
            GraphicsBackend = (GraphicsBackendMode)999,
            ViewportMsaa = (ViewportMsaaLevel)999,
            ViewportMaxFps = 9999,
            DefaultLookbookPreset = (LookbookPresetId)999,
            ViewportOrbitSensitivity = float.NaN,
            SceneFlowGridStep = 999,
            MaxUndoHistoryDepth = 5,
            AutoSaveIntervalMinutes = 0,
            AutoSaveMaxBackups = 99,
            LocaleCode = "   ",
            ThemeId = "  ../bad theme!  ",
            FfmpegExecutablePath = "   ",
            DefaultProjectFps = 500,
            DefaultExportDirectory = "  /tmp/exports  "
        };

        var normalized = raw.Normalize();

        Assert.Equal(AppSettings.CurrentSchemaVersion, normalized.SchemaVersion);
        Assert.Equal(GraphicsBackendMode.Vulkan, normalized.GraphicsBackend);
        Assert.Equal(ViewportMsaaLevel.Msaa2x, normalized.ViewportMsaa);
        Assert.Equal(360, normalized.ViewportMaxFps);
        Assert.Equal(LookbookPresetId.SoftStudioPbr, normalized.DefaultLookbookPreset);
        Assert.Equal(1.0f, normalized.ViewportOrbitSensitivity);
        Assert.Equal(60, normalized.SceneFlowGridStep);
        Assert.Equal(20, normalized.MaxUndoHistoryDepth);
        Assert.Equal(1, normalized.AutoSaveIntervalMinutes);
        Assert.Equal(20, normalized.AutoSaveMaxBackups);
        Assert.Equal("en", normalized.LocaleCode);

        Assert.Equal(60, (new AppSettings { AutoSaveIntervalMinutes = 500 }).Normalize().AutoSaveIntervalMinutes);
        Assert.Equal(1, (new AppSettings { AutoSaveMaxBackups = -3 }).Normalize().AutoSaveMaxBackups);

        Assert.Equal(0.25f, (new AppSettings { ViewportOrbitSensitivity = 0.01f }).Normalize().ViewportOrbitSensitivity);
        Assert.Equal(3.0f, (new AppSettings { ViewportOrbitSensitivity = 10f }).Normalize().ViewportOrbitSensitivity);
        Assert.Equal(10, (new AppSettings { SceneFlowGridStep = 1 }).Normalize().SceneFlowGridStep);
        Assert.Equal(1000, (new AppSettings { MaxUndoHistoryDepth = 99999 }).Normalize().MaxUndoHistoryDepth);
        Assert.Equal(AppSettings.DefaultThemeId, normalized.ThemeId);
        Assert.Null(normalized.FfmpegExecutablePath);
        Assert.Equal(120, normalized.DefaultProjectFps);
        Assert.Equal("/tmp/exports", normalized.DefaultExportDirectory);

        Assert.Equal(AppSettings.LightThemeId, (new AppSettings { ThemeId = "  LIGHT " }).Normalize().ThemeId);
        Assert.Equal(AppSettings.HighContrastThemeId, (new AppSettings { ThemeId = "  HIGH_CONTRAST " }).Normalize().ThemeId);
        Assert.Equal(AppSettings.HighContrastThemeId, (new AppSettings { ThemeId = "high-contrast" }).Normalize().ThemeId);
        Assert.Equal("midnight-amber", (new AppSettings { ThemeId = "  Midnight-Amber " }).Normalize().ThemeId);
        Assert.Equal(AppSettings.DefaultThemeId, (new AppSettings { ThemeId = "DARK" }).Normalize().ThemeId);
        Assert.Equal(AppSettings.DefaultThemeId, AppSettings.NormalizeThemeId(null));
        Assert.Equal(AppSettings.DefaultThemeId, AppSettings.NormalizeThemeId("../traversal"));
    }

    [Fact]
    public void GodotRenderingMethodMapping_HandlesVulkanAndOpenGL()
    {
        Assert.Equal("forward_plus", AppSettings.ToGodotRenderingMethod(GraphicsBackendMode.Vulkan));
        Assert.Equal("gl_compatibility", AppSettings.ToGodotRenderingMethod(GraphicsBackendMode.OpenGL));

        Assert.Equal(GraphicsBackendMode.Vulkan, AppSettings.FromGodotRenderingMethod("forward_plus"));
        Assert.Equal(GraphicsBackendMode.Vulkan, AppSettings.FromGodotRenderingMethod("mobile"));
        Assert.Equal(GraphicsBackendMode.OpenGL, AppSettings.FromGodotRenderingMethod("gl_compatibility"));
        Assert.Null(AppSettings.FromGodotRenderingMethod("dummy"));
        Assert.Null(AppSettings.FromGodotRenderingMethod(null));

        var vulkanCfg = AppSettings.BuildGodotOverrideCfg(GraphicsBackendMode.Vulkan);
        Assert.Contains("[rendering]", vulkanCfg, StringComparison.Ordinal);
        Assert.Contains("renderer/rendering_method=\"forward_plus\"", vulkanCfg, StringComparison.Ordinal);

        var openGlCfg = AppSettings.BuildGodotOverrideCfg(GraphicsBackendMode.OpenGL);
        Assert.Contains("renderer/rendering_method=\"gl_compatibility\"", openGlCfg, StringComparison.Ordinal);
    }

    [Fact]
    public void Store_PersistsJsonAndWritesOverrideCfgAndResetsCleanly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mrender_settings_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "app_settings.json");
            var overridePath = Path.Combine(tempDir, "override.cfg");

            var store = new AppSettingsStore(settingsPath, overridePath);
            var initial = store.Load();
            Assert.Equal(AppSettings.Defaults, initial);

            var custom = new AppSettings
            {
                GraphicsBackend = GraphicsBackendMode.OpenGL,
                ViewportMsaa = ViewportMsaaLevel.Msaa4x,
                VSyncEnabled = false,
                ViewportMaxFps = 120,
                DefaultLookbookPreset = LookbookPresetId.AnimeCelInkOutlines,
                ShowLauncherOnStartup = false,
                UseNativeFileDialogs = false,
                InvertTimelineScroll = true,
                ConfirmUnsavedOnExit = false,
                AutoSaveEnabled = false,
                AutoSaveIntervalMinutes = 10,
                AutoSaveMaxBackups = 8,
                ShowTransitionGhostsByDefault = true,
                ShowPropAnchorGizmos = false,
                LocaleCode = "pt-BR",
                ThemeId = AppSettings.LightThemeId,
                FfmpegExecutablePath = "/usr/bin/ffmpeg",
                DefaultProjectFps = 60,
                DefaultExportDirectory = "/tmp/out",
                UncapFpsDuringExport = false
            };

            store.Save(custom);
            Assert.True(File.Exists(settingsPath));
            Assert.True(File.Exists(overridePath));
            Assert.Contains("renderer/rendering_method=\"gl_compatibility\"", File.ReadAllText(overridePath), StringComparison.Ordinal);

            var reloadedStore = new AppSettingsStore(settingsPath, overridePath);
            var reloaded = reloadedStore.Load();
            Assert.Equal(custom.Normalize(), reloaded);

            reloadedStore.ResetToDefaults();
            Assert.Equal(AppSettings.Defaults, reloadedStore.Current);
            Assert.Contains("renderer/rendering_method=\"forward_plus\"", File.ReadAllText(overridePath), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Store_FallsBackToDefaultsWhenJsonIsCorrupt()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mrender_settings_corrupt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "app_settings.json");
            File.WriteAllText(settingsPath, "{ not valid json !!!");

            var store = new AppSettingsStore(settingsPath);
            var loaded = store.Load();
            Assert.Equal(AppSettings.Defaults, loaded);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FromJson_LegacyV100JsonWithoutAutoSaveFields_PreservesBackwardCompatibleDefaults()
    {
        var legacyJson = """
        {
          "SchemaVersion": 1,
          "GraphicsBackend": "Vulkan",
          "ThemeId": "light",
          "ConfirmUnsavedOnExit": false
        }
        """;

        var parsed = AppSettingsStore.FromJson(legacyJson);

        Assert.Equal(AppSettings.LightThemeId, parsed.ThemeId);
        Assert.False(parsed.ConfirmUnsavedOnExit);
        Assert.True(parsed.AutoSaveEnabled);
        Assert.Equal(3, parsed.AutoSaveIntervalMinutes);
        Assert.Equal(5, parsed.AutoSaveMaxBackups);
    }

    [Fact]
    public void AppPaths_ResolvesPlatformNativeConfigDirectories()
    {
        // Linux default (~/.config/modular-render)
        var linuxDefault = AppPaths.ResolveConfigDirectory(
            isWindows: false,
            isMacOS: false,
            xdgConfigHome: null,
            appDataDir: "/home/alice/.config",
            homeDir: "/home/alice",
            tempDir: "/tmp");
        Assert.Equal(Path.Combine("/home/alice", ".config", "modular-render"), linuxDefault);

        // Linux with explicit absolute $XDG_CONFIG_HOME
        var linuxXdg = AppPaths.ResolveConfigDirectory(
            isWindows: false,
            isMacOS: false,
            xdgConfigHome: "/custom/xdg",
            appDataDir: "/home/alice/.config",
            homeDir: "/home/alice",
            tempDir: "/tmp");
        Assert.Equal(Path.Combine("/custom/xdg", "modular-render"), linuxXdg);

        // Linux ignores relative $XDG_CONFIG_HOME per XDG spec
        var linuxRelativeXdg = AppPaths.ResolveConfigDirectory(
            isWindows: false,
            isMacOS: false,
            xdgConfigHome: "relative/config",
            appDataDir: null,
            homeDir: "/home/alice",
            tempDir: "/tmp");
        Assert.Equal(Path.Combine("/home/alice", ".config", "modular-render"), linuxRelativeXdg);

        // Windows (%APPDATA%\modular-render)
        var winDir = AppPaths.ResolveConfigDirectory(
            isWindows: true,
            isMacOS: false,
            xdgConfigHome: null,
            appDataDir: @"C:\Users\Alice\AppData\Roaming",
            homeDir: @"C:\Users\Alice",
            tempDir: @"C:\Temp");
        Assert.Equal(Path.Combine(@"C:\Users\Alice\AppData\Roaming", "modular-render"), winDir);

        // macOS (~/Library/Application Support/modular-render)
        var macDir = AppPaths.ResolveConfigDirectory(
            isWindows: false,
            isMacOS: true,
            xdgConfigHome: null,
            appDataDir: null,
            homeDir: "/Users/alice",
            tempDir: "/tmp");
        Assert.Equal(Path.Combine("/Users/alice", "Library", "Application Support", "modular-render"), macDir);
    }

    [Fact]
    public void Store_SyncGodotOverrideCfg_CreatesAndUpdatesMissingOverrideFile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mrender_override_sync_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "config", "app_settings.json");
            var overridePath = Path.Combine(tempDir, "runtime", "override.cfg");

            // Simulate user copying app_settings.json with OpenGL set before override.cfg exists.
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            File.WriteAllText(settingsPath, """{"GraphicsBackend":"OpenGL"}""");

            var store = new AppSettingsStore(settingsPath, overridePath);
            store.Load();
            Assert.False(File.Exists(overridePath));

            store.SyncGodotOverrideCfg();
            Assert.True(File.Exists(overridePath));
            Assert.Contains("renderer/rendering_method=\"gl_compatibility\"", File.ReadAllText(overridePath), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CompatibilityMapSettingsStore_RoundTripsViewModeExpandFitSplitAndNormalizesBounds()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mrender_cmap_settings_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "compatibility_map_settings.json");
            var store = new CompatibilityMapSettingsStore(settingsPath);
            Assert.Equal(CompatibilityMapSettings.Defaults, store.Load());

            var saved = store.Save(new CompatibilityMapSettings
            {
                ViewMode = CompatibilityMapViewMode.Split,
                GroupsExpanded = true,
                FitToView = false,
                SplitOffset = 340,
                GraphPanX = -125.5f,
                GraphPanY = 48.25f,
                GraphZoom = 1.15f
            });

            Assert.True(File.Exists(settingsPath));

            var reloaded = new CompatibilityMapSettingsStore(settingsPath).Load();
            Assert.Equal(CompatibilityMapViewMode.Split, reloaded.ViewMode);
            Assert.True(reloaded.GroupsExpanded);
            Assert.False(reloaded.FitToView);
            Assert.Equal(340, reloaded.SplitOffset);
            Assert.Equal(-125.5f, reloaded.GraphPanX);
            Assert.Equal(48.25f, reloaded.GraphPanY);
            Assert.Equal(1.15f, reloaded.GraphZoom);

            // Clamps out-of-range zoom/split and invalid enums safely.
            var clamped = new CompatibilityMapSettings
            {
                ViewMode = (CompatibilityMapViewMode)99,
                SplitOffset = 99999,
                GraphPanX = float.NaN,
                GraphZoom = 0.01f
            }.Normalize();

            Assert.Equal(CompatibilityMapViewMode.Split, clamped.ViewMode);
            Assert.Equal(2000, clamped.SplitOffset);
            Assert.Equal(CompatibilityMapSettings.DefaultPanX, clamped.GraphPanX);
            Assert.Equal(0.35f, clamped.GraphZoom);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CommandHistory_MaxHistoryDepthSetter_TrimsOldestEntriesSafely()
    {
        var history = new ModularRender.Core.Commands.CommandHistory(maxHistoryDepth: 10);
        var counter = 0;
        for (var i = 0; i < 6; i++)
        {
            var step = i;
            history.Execute(new DelegateCommand($"Step {step}", () => counter++, () => counter--), allowMerge: false);
        }

        Assert.Equal(6, history.UndoCount);
        history.MaxHistoryDepth = 3;
        Assert.Equal(3, history.MaxHistoryDepth);
        Assert.Equal(3, history.UndoCount);
        Assert.Equal("Step 5", history.UndoDescription);
    }

    private sealed class DelegateCommand(string description, Action execute, Action undo)
        : ModularRender.Core.Commands.IEditCommand
    {
        public string Description { get; } = description;
        public void Execute() => execute();
        public void Undo() => undo();
    }
}
