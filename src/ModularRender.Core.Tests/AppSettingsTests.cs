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
        Assert.True(defaults.ShowLauncherOnStartup);
        Assert.True(defaults.UseNativeFileDialogs);
        Assert.False(defaults.InvertTimelineScroll);
        Assert.True(defaults.ConfirmUnsavedOnExit);
        Assert.False(defaults.ShowTransitionGhostsByDefault);
        Assert.True(defaults.ShowPropAnchorGizmos);
        Assert.Equal("en", defaults.LocaleCode);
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
            LocaleCode = "   ",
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
        Assert.Equal("en", normalized.LocaleCode);
        Assert.Null(normalized.FfmpegExecutablePath);
        Assert.Equal(120, normalized.DefaultProjectFps);
        Assert.Equal("/tmp/exports", normalized.DefaultExportDirectory);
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
                ShowTransitionGhostsByDefault = true,
                ShowPropAnchorGizmos = false,
                LocaleCode = "pt-BR",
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
}
