using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Godot;
using ModularRender.Core.Localization;
using ModularRender.Core.Settings;

namespace ModularRender.App.UI;

/// <summary>
/// Application-wide localization entry point backed by embedded JSON locale resources
/// (<c>Resources/Locales/*.json</c>) plus optional external community override catalogs
/// discovered from <c>locales/</c> beside the executable or the OS user config directory
/// (<c>~/.config/modular-render/locales/</c> on Linux, <c>%APPDATA%\modular-render\locales\</c> on Windows).
/// </summary>
public static class Loc
{
    private const string EmbeddedPrefix = "ModularRender.App.Locales.";
    private static readonly LocalizationRegistry Registry = new("en");
    private static bool _initialized;

    public static event Action<string>? LocaleChanged;

    public static string CurrentLocale
    {
        get
        {
            EnsureInitialized();
            return Registry.ActiveLocaleCode;
        }
    }

    public static IReadOnlyCollection<LocaleMetadata> AvailableLocales
    {
        get
        {
            EnsureInitialized();
            return Registry.AvailableLocales;
        }
    }

    public static void Initialize(string? preferredLocale = null)
    {
        if (!_initialized)
        {
            _initialized = true;
            LoadEmbeddedCatalogs();
            LoadExternalCatalogsFromDirectory(Path.Combine(AppContext.BaseDirectory, "locales"));
            try
            {
                var exeDir = OS.GetExecutablePath().GetBaseDir();
                if (!string.IsNullOrWhiteSpace(exeDir))
                    LoadExternalCatalogsFromDirectory(Path.GetFullPath(Path.Combine(exeDir, "..", "Resources", "locales")));
            }
            catch (Exception)
            {
                // Ignore executable path inspection failures in unit/headless contexts.
            }

            try
            {
                LoadExternalCatalogsFromDirectory(AppPaths.GetUserLocalesDirectory());
            }
            catch (Exception)
            {
                // Ignore config directory access failures in read-only or headless sandboxes.
            }
        }

        if (!string.IsNullOrWhiteSpace(preferredLocale))
            SetLocale(preferredLocale);
    }

    public static bool SetLocale(string localeCode)
    {
        EnsureInitialized();
        if (!Registry.SetActiveLocale(localeCode))
            return false;

        try
        {
            TranslationServer.SetLocale(Registry.ActiveLocaleCode);
        }
        catch (Exception)
        {
            // Ignore when TranslationServer is unavailable.
        }

        LocaleChanged?.Invoke(Registry.ActiveLocaleCode);
        return true;
    }

    public static string T(string key, string? fallback = null)
    {
        EnsureInitialized();
        return Registry.Get(key, fallback);
    }

    public static string Format(string key, params object?[] args)
    {
        EnsureInitialized();
        return Registry.Format(key, fallback: null, args);
    }

    public static string FormatFallback(string key, string fallback, params object?[] args)
    {
        EnsureInitialized();
        return Registry.Format(key, fallback, args);
    }

    private static void EnsureInitialized()
    {
        if (!_initialized)
            Initialize();
    }

    private static void LoadEmbeddedCatalogs()
    {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var resName in assembly.GetManifestResourceNames())
        {
            if (!resName.StartsWith(EmbeddedPrefix, StringComparison.Ordinal) ||
                !resName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                using var stream = assembly.GetManifestResourceStream(resName);
                if (stream is null)
                    continue;

                using var reader = new StreamReader(stream);
                var json = reader.ReadToEnd();
                var fileLocale = resName[EmbeddedPrefix.Length..^".json".Length];
                var catalog = LocalizationCatalog.LoadFromJson(json, fileLocale);
                Registry.RegisterCatalog(catalog);
            }
            catch (Exception ex)
            {
                GD.PushWarning($"Failed to load embedded localization resource '{resName}': {ex.Message}");
            }
        }
    }

    private static void LoadExternalCatalogsFromDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var catalog = LocalizationCatalog.LoadFromFile(file);
                Registry.RegisterCatalog(catalog);
            }
            catch (Exception ex)
            {
                GD.PushWarning($"Failed to load external localization catalog '{file}': {ex.Message}");
            }
        }
    }
}
