using System;
using System.IO;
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
        // Missing key in pt-BR falls back to English catalog
        Assert.Equal("Save demo.mrender", registry.Format("menu.file.save", null, "demo.mrender"));
        // Missing key everywhere falls back to explicit fallback or key
        Assert.Equal("Inline Fallback", registry.Get("missing.key", "Inline Fallback"));
        Assert.Equal("missing.key", registry.Get("missing.key"));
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
