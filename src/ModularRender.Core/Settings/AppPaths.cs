using System;
using System.IO;

namespace ModularRender.Core.Settings;

/// <summary>
/// Resolves platform-native, engine-independent configuration directories for Modular Render:
/// <list type="bullet">
/// <item><description>Linux: <c>$XDG_CONFIG_HOME/modular-render</c> (default <c>~/.config/modular-render</c>)</description></item>
/// <item><description>Windows: <c>%APPDATA%\modular-render</c></description></item>
/// <item><description>macOS: <c>~/Library/Application Support/modular-render</c></description></item>
/// </list>
/// </summary>
public static class AppPaths
{
    public const string AppDirectoryName = "modular-render";

    public static string GetConfigDirectory()
    {
        return ResolveConfigDirectory(
            isWindows: OperatingSystem.IsWindows(),
            isMacOS: OperatingSystem.IsMacOS(),
            xdgConfigHome: Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"),
            appDataDir: Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            homeDir: Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            tempDir: Path.GetTempPath());
    }

    public static string GetConfigFilePath(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        return Path.Combine(GetConfigDirectory(), fileName);
    }

    public static string GetUserLocalesDirectory() => Path.Combine(GetConfigDirectory(), "locales");

    public static string GetUserThemesDirectory() => Path.Combine(GetConfigDirectory(), "themes");

    public static string GetUserPluginsDirectory() => Path.Combine(GetConfigDirectory(), "plugins");

    public static string GetPluginTrustFilePath() => GetConfigFilePath("plugin_trust.json");

    public static string GetMarketplaceDirectory() => Path.Combine(GetConfigDirectory(), "marketplace");

    public static string GetMarketplaceCacheDirectory() => Path.Combine(GetMarketplaceDirectory(), "cache");

    public static string GetCommunityAssetsDirectory() => Path.Combine(GetMarketplaceDirectory(), "assets");

    public static string GetMarketplaceFeedsFilePath() => GetConfigFilePath("marketplace_feeds.json");

    public static string GetMarketplaceInstalledFilePath() => GetConfigFilePath("marketplace_installed.json");

    public static string GetAutoSaveDirectory() => Path.Combine(GetConfigDirectory(), "autosave");

    public static string ResolveConfigDirectory(
        bool isWindows,
        bool isMacOS,
        string? xdgConfigHome,
        string? appDataDir,
        string? homeDir,
        string? tempDir)
    {
        if (isWindows)
        {
            if (!string.IsNullOrWhiteSpace(appDataDir))
                return Path.Combine(appDataDir.Trim(), AppDirectoryName);

            if (!string.IsNullOrWhiteSpace(homeDir))
                return Path.Combine(homeDir.Trim(), "AppData", "Roaming", AppDirectoryName);
        }
        else if (isMacOS)
        {
            if (!string.IsNullOrWhiteSpace(homeDir))
                return Path.Combine(homeDir.Trim(), "Library", "Application Support", AppDirectoryName);

            if (!string.IsNullOrWhiteSpace(appDataDir))
                return Path.Combine(appDataDir.Trim(), AppDirectoryName);
        }
        else
        {
            // XDG Base Directory Specification: use $XDG_CONFIG_HOME only when set to an absolute path.
            var trimmedXdg = xdgConfigHome?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmedXdg) && Path.IsPathRooted(trimmedXdg))
                return Path.Combine(trimmedXdg, AppDirectoryName);

            if (!string.IsNullOrWhiteSpace(homeDir))
                return Path.Combine(homeDir.Trim(), ".config", AppDirectoryName);

            if (!string.IsNullOrWhiteSpace(appDataDir))
                return Path.Combine(appDataDir.Trim(), AppDirectoryName);
        }

        var fallbackTemp = string.IsNullOrWhiteSpace(tempDir) ? "." : tempDir.Trim();
        return Path.Combine(fallbackTemp, AppDirectoryName);
    }
}
