using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ModularRender.Core.Localization;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class LocalizationCatalogTests
{
    [Fact]
    public void LocalizationCatalog_FlattensNestedJsonAndResolvesFallbacksDeterministically()
    {
        var enJson = """
        {
          "meta": { "locale": "en", "display_name": "English", "version": 1 },
          "strings": {
            "menu": {
              "file": {
                "title": "File",
                "save": "Save {0}"
              }
            }
          }
        }
        """;

        var ptJson = """
        {
          "meta": { "locale": "pt-BR", "display_name": "Portugues (Brasil)", "version": 1 },
          "strings": {
            "menu": {
              "file": {
                "title": "Arquivo"
              }
            }
          }
        }
        """;

        var en = LocalizationCatalog.LoadFromJson(enJson);
        var pt = LocalizationCatalog.LoadFromJson(ptJson);

        Assert.Equal("en", en.Metadata.LocaleCode);
        Assert.Equal("English", en.Metadata.DisplayName);
        Assert.Equal(2, en.Count);

        var registry = new LocalizationRegistry("en");
        registry.RegisterCatalog(en);
        registry.RegisterCatalog(pt);

        Assert.True(registry.SetActiveLocale("pt-BR"));
        Assert.Equal("Arquivo", registry.Get("menu.file.title"));
        // Missing key in pt-BR resolves from the English base catalog
        Assert.Equal("Save demo.mrender", registry.Format("menu.file.save", "demo.mrender"));
        // Missing key everywhere returns empty string (no inline fallback)
        Assert.Equal(string.Empty, registry.Get("missing.key"));
        Assert.Equal(string.Empty, registry.Format("missing.key", "arg"));
    }

    [Fact]
    public void AppEnglishLocaleResource_ParsesCleanlyAndContainsCoreSections()
    {
        var repoRoot = FindRepoRoot();
        var enPath = Path.Combine(repoRoot, "src", "ModularRender.App", "Resources", "Locales", "en.json");
        Assert.True(File.Exists(enPath), $"Expected English locale catalog at '{enPath}'.");

        var catalog = LocalizationCatalog.LoadFromFile(enPath);
        Assert.Equal("en", catalog.Metadata.LocaleCode);
        Assert.True(catalog.Count >= 100, $"Expected comprehensive English catalog, found only {catalog.Count} entries.");
        Assert.True(catalog.TryGetString("launcher.new_empty_title", out _));
        Assert.True(catalog.TryGetString("export.res_2160p", out _));
        Assert.True(catalog.TryGetString("diagnostics.errors_filter", out _));
        Assert.True(catalog.TryGetString("notifications.open_folder", out _));
        Assert.True(catalog.TryGetString("map.expand_groups", out _));
    }

    [Fact]
    public void AllAppLocKeys_ExistInEnglishLocaleCatalog_AndNoFallbackCallsRemain()
    {
        var repoRoot = FindRepoRoot();
        var enPath = Path.Combine(repoRoot, "src", "ModularRender.App", "Resources", "Locales", "en.json");
        var scriptsDir = Path.Combine(repoRoot, "src", "ModularRender.App", "scripts");
        var catalog = LocalizationCatalog.LoadFromFile(enPath);

        var locKeyRegex = new Regex(@"\bLoc\.(?:T|Format)\s*\(\s*""([^""]+)""", RegexOptions.Compiled);
        var fallbackCallRegex = new Regex(@"\bLoc\.FormatFallback\b", RegexOptions.Compiled);

        var missingKeys = new SortedSet<string>(StringComparer.Ordinal);
        var referencedKeys = new HashSet<string>(StringComparer.Ordinal);
        var fallbackHits = new List<string>();

        foreach (var file in Directory.EnumerateFiles(scriptsDir, "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            if (fallbackCallRegex.IsMatch(text))
                fallbackHits.Add(Path.GetRelativePath(repoRoot, file));

            foreach (Match match in locKeyRegex.Matches(text))
            {
                var key = match.Groups[1].Value;
                referencedKeys.Add(key);
                if (!catalog.TryGetString(key, out _))
                    missingKeys.Add(key);
            }
        }

        Assert.Empty(fallbackHits);
        Assert.True(referencedKeys.Count >= 500, $"Expected comprehensive localization key usage, found {referencedKeys.Count}.");
        Assert.True(
            missingKeys.Count == 0,
            $"Found {missingKeys.Count} localization key(s) referenced in C# but missing from en.json: {string.Join(", ", missingKeys)}");
    }

    [Fact]
    public void AppPortugueseBrazilLocaleResource_HasFullKeyAndPlaceholderParityWithEnglish()
    {
        var repoRoot = FindRepoRoot();
        var localesDir = Path.Combine(repoRoot, "src", "ModularRender.App", "Resources", "Locales");
        var enPath = Path.Combine(localesDir, "en.json");
        var ptBrPath = Path.Combine(localesDir, "pt-BR.json");

        Assert.True(File.Exists(ptBrPath), $"Expected Brazilian Portuguese locale catalog at '{ptBrPath}'.");

        var enCatalog = LocalizationCatalog.LoadFromFile(enPath);
        var ptBrCatalog = LocalizationCatalog.LoadFromFile(ptBrPath);

        Assert.Equal("pt-BR", ptBrCatalog.Metadata.LocaleCode);
        Assert.Equal("Português (Brasil)", ptBrCatalog.Metadata.DisplayName);
        Assert.Equal(enCatalog.Count, ptBrCatalog.Count);

        var placeholderRegex = new Regex(@"\{(\d+)(?::[^}]+)?\}", RegexOptions.Compiled);

        foreach (var filePath in Directory.EnumerateFiles(localesDir, "*.json", SearchOption.TopDirectoryOnly))
        {
            if (string.Equals(Path.GetFileName(filePath), "en.json", StringComparison.OrdinalIgnoreCase))
                continue;

            var catalog = LocalizationCatalog.LoadFromFile(filePath);
            var localeName = Path.GetFileName(filePath);

            var missingKeys = enCatalog.Entries.Keys
                .Where(k => !catalog.TryGetString(k, out _))
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();
            var extraKeys = catalog.Entries.Keys
                .Where(k => !enCatalog.TryGetString(k, out _))
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();
            var emptyKeys = catalog.Entries
                .Where(kv => string.IsNullOrWhiteSpace(kv.Value))
                .Select(kv => kv.Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            Assert.True(
                missingKeys.Count == 0,
                $"{localeName} is missing {missingKeys.Count} key(s) present in en.json: {string.Join(", ", missingKeys)}");
            Assert.True(
                extraKeys.Count == 0,
                $"{localeName} has {extraKeys.Count} extra key(s) not present in en.json: {string.Join(", ", extraKeys)}");
            Assert.True(
                emptyKeys.Count == 0,
                $"{localeName} has {emptyKeys.Count} empty translation(s): {string.Join(", ", emptyKeys)}");

            var placeholderMismatches = new List<string>();
            foreach (var (key, enValue) in enCatalog.Entries)
            {
                var localizedValue = catalog.Entries[key];
                var enPlaceholders = placeholderRegex.Matches(enValue).Select(m => m.Value).OrderBy(v => v, StringComparer.Ordinal).ToArray();
                var locPlaceholders = placeholderRegex.Matches(localizedValue).Select(m => m.Value).OrderBy(v => v, StringComparer.Ordinal).ToArray();
                if (!enPlaceholders.SequenceEqual(locPlaceholders, StringComparer.Ordinal))
                    placeholderMismatches.Add($"{key} (expected [{string.Join(", ", enPlaceholders)}], got [{string.Join(", ", locPlaceholders)}])");
            }

            Assert.True(
                placeholderMismatches.Count == 0,
                $"{localeName} has format placeholder mismatch(es): {string.Join("; ", placeholderMismatches)}");
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ModularRender.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ModularRender.sln from test base directory.");
    }
}
