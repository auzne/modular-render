using System;
using System.IO;
using System.Linq;
using ModularRender.Core.Settings;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ThemeLibraryTests
{
    [Fact]
    public void ThemeRgbaColor_ParsesHexFormatsAndComputesWcagContrast()
    {
        Assert.True(ThemeRgbaColor.TryParseHex("#3574F0", out var blue));
        Assert.Equal("#3574F0", blue.ToHex());

        Assert.True(ThemeRgbaColor.TryParseHex("3574f080", out var semiBlue));
        Assert.Equal("#3574F080", semiBlue.ToHex());

        Assert.True(ThemeRgbaColor.TryParseHex("#f80", out var orange));
        Assert.Equal("#FF8800", orange.ToHex());

        Assert.True(ThemeRgbaColor.TryParseHex("#0f8c", out var teal));
        Assert.Equal("#00FF88CC", teal.ToHex());

        Assert.False(ThemeRgbaColor.TryParseHex("", out _));
        Assert.False(ThemeRgbaColor.TryParseHex("#12345", out _));
        Assert.False(ThemeRgbaColor.TryParseHex("#GGGGGG", out _));

        var black = ThemeRgbaColor.FromHex("#000000");
        var white = ThemeRgbaColor.FromHex("#FFFFFF");
        Assert.InRange(black.ContrastRatio(white), 20.9, 21.1);
        Assert.InRange(white.ContrastRatio(white), 0.99, 1.01);
    }

    [Fact]
    public void BuiltInHighContrastPreset_MeetsWcagAaaContrastTargets()
    {
        var hc = BuiltInWorkspaceThemes.HighContrast;

        Assert.Equal(BuiltInWorkspaceThemes.HighContrastId, hc.Id);
        Assert.True(hc.IsBuiltIn);
        Assert.True(hc.IsHighContrast);
        Assert.False(hc.IsLight);

        // WCAG AAA requires >= 7.0:1 for normal text
        Assert.True(hc.Palette.TextPrimary.ContrastRatio(hc.Palette.BackgroundBase) >= 18.0);
        Assert.True(hc.Palette.TextPrimary.ContrastRatio(hc.Palette.SurfacePanel) >= 18.0);
        Assert.True(hc.Palette.TextSecondary.ContrastRatio(hc.Palette.SurfacePanel) >= 14.0);
        Assert.True(hc.Palette.TextMuted.ContrastRatio(hc.Palette.SurfacePanel) >= 10.0);
        Assert.True(hc.Palette.TextOnAccent.ContrastRatio(hc.Palette.AccentPrimary) >= 7.0);
        Assert.True(hc.Palette.BorderStrong.ContrastRatio(hc.Palette.SurfacePanel) >= 15.0);
        Assert.True(hc.Palette.BorderAccent.ContrastRatio(hc.Palette.SurfacePanel) >= 10.0);
    }

    [Fact]
    public void TokenCatalog_CoversAll127TokensAndRoundTripsDiffsCleanly()
    {
        Assert.Equal(127, WorkspaceThemeTokenCatalog.All.Count);
        Assert.True(WorkspaceThemeTokenCatalog.CoreTokens.Count >= 18);

        // Lookup supports PascalCase, case-insensitive, and snake_case aliases
        Assert.True(WorkspaceThemeTokenCatalog.TryGet("AccentPrimary", out var d1));
        Assert.True(WorkspaceThemeTokenCatalog.TryGet("accentprimary", out var d2));
        Assert.True(WorkspaceThemeTokenCatalog.TryGet("accent_primary", out var d3));
        Assert.Equal(d1.Key, d2.Key);
        Assert.Equal(d1.Key, d3.Key);

        var customAccent = ThemeRgbaColor.FromHex("#FF6B35");
        var modified = d1.Set(BuiltInWorkspaceThemes.Dark.Palette, customAccent);
        var diff = WorkspaceThemeTokenCatalog.ComputeDiff(BuiltInWorkspaceThemes.Dark.Palette, modified);

        Assert.Single(diff);
        Assert.Equal("#FF6B35", diff["AccentPrimary"]);
    }

    [Fact]
    public void ParseJson_InheritsUnspecifiedTokensFromBaseThemeAndWarnsOnUnknownTokens()
    {
        var json = """
        {
          "schema_version": 1,
          "id": "midnight-amber",
          "name": "Midnight Amber",
          "author": "Studio Creator",
          "description": "Warm amber accents on dark studio surfaces.",
          "base_theme": "dark",
          "colors": {
            "AccentPrimary": "#E58B2E",
            "accent_hover": "#F5A44C",
            "NonExistentFutureToken": "#112233",
            "BackgroundBase": "not-a-color"
          }
        }
        """;

        var result = UserThemeLibrary.ParseJson(json);

        Assert.True(result.IsValid);
        Assert.NotNull(result.Definition);
        Assert.Equal("midnight-amber", result.Definition!.Id);
        Assert.Equal("Midnight Amber", result.Definition.Name);
        Assert.Equal("Studio Creator", result.Definition.Author);
        Assert.Equal(BuiltInWorkspaceThemes.DarkId, result.Definition.BaseThemeId);
        Assert.False(result.Definition.IsBuiltIn);
        Assert.False(result.Definition.IsLight);
        Assert.Equal("#E58B2E", result.Definition.Palette.AccentPrimary.ToHex());
        Assert.Equal("#F5A44C", result.Definition.Palette.AccentHover.ToHex());
        // Invalid hex falls back to base theme value with a warning
        Assert.Equal(BuiltInWorkspaceThemes.Dark.Palette.BackgroundBase.ToHex(), result.Definition.Palette.BackgroundBase.ToHex());
        Assert.Equal(2, result.Warnings.Count);
    }

    [Fact]
    public void UserThemeLibrary_SaveLoadDuplicateImportExportAndDeleteLifecycle()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mrender_themes_test_{Guid.NewGuid():N}");
        var externalDir = Path.Combine(Path.GetTempPath(), $"mrender_themes_ext_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(externalDir);

        try
        {
            var library = new UserThemeLibrary(tempDir);

            // Empty directory still yields the 3 built-in themes
            var initial = library.LoadAll();
            Assert.Equal(3, initial.Themes.Count);
            Assert.Empty(initial.Warnings);

            // Duplicate Dark Studio into a custom theme and customize AccentPrimary
            var duplicated = library.DuplicateTheme(BuiltInWorkspaceThemes.Dark, "Sunset Studio");
            Assert.Equal("sunset-studio", duplicated.Id);
            Assert.False(duplicated.IsBuiltIn);
            Assert.True(File.Exists(duplicated.SourceFilePath));

            var editedPalette = duplicated.Palette with
            {
                AccentPrimary = ThemeRgbaColor.FromHex("#FF5E5B"),
                SurfacePanel = ThemeRgbaColor.FromHex("#1A161D")
            };
            var saved = library.SaveCustomTheme(duplicated with { Palette = editedPalette });

            // Export to external file and verify minimal diff JSON
            var exportPath = Path.Combine(externalDir, "sunset_shared.mrtheme.json");
            UserThemeLibrary.ExportThemeFile(saved, exportPath, includeAllTokens: false);
            var exportedText = File.ReadAllText(exportPath);
            Assert.Contains("\"AccentPrimary\": \"#FF5E5B\"", exportedText, StringComparison.Ordinal);
            Assert.DoesNotContain("\"TimelineClipBridge\"", exportedText, StringComparison.Ordinal);

            // Import back (collision avoids overwriting and generates sunset-studio-2)
            var imported = library.ImportThemeFile(exportPath, overwriteExisting: false);
            Assert.True(imported.Succeeded);
            Assert.Equal("sunset-studio-2", imported.Theme!.Id);
            Assert.Equal("#FF5E5B", imported.Theme.Palette.AccentPrimary.ToHex());

            // Corrupt JSON and built-in ID collision files are skipped gracefully with warnings
            File.WriteAllText(Path.Combine(tempDir, "broken.json"), "{ invalid json");
            File.WriteAllText(Path.Combine(tempDir, "hijack.mrtheme.json"), """{"id":"dark","name":"Fake Dark"}""");

            var reloaded = library.LoadAll();
            Assert.Equal(5, reloaded.Themes.Count); // 3 built-ins + 2 custom
            Assert.Contains(reloaded.Themes, t => t.Id == "sunset-studio" && t.Palette.AccentPrimary.ToHex() == "#FF5E5B");
            Assert.Contains(reloaded.Themes, t => t.Id == "sunset-studio-2");
            Assert.True(reloaded.Warnings.Count >= 2);

            // Built-in themes cannot be overwritten or deleted
            Assert.Throws<InvalidOperationException>(() => library.SaveCustomTheme(BuiltInWorkspaceThemes.Dark));
            Assert.False(library.DeleteCustomTheme(BuiltInWorkspaceThemes.DarkId));
            Assert.False(library.DeleteCustomTheme(BuiltInWorkspaceThemes.HighContrastId));

            // Deleting custom themes cleans up files on disk
            Assert.True(library.DeleteCustomTheme("sunset-studio"));
            Assert.True(library.DeleteCustomTheme("sunset-studio-2"));
            Assert.False(File.Exists(saved.SourceFilePath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
            if (Directory.Exists(externalDir))
                Directory.Delete(externalDir, recursive: true);
        }
    }

    [Fact]
    public void AppPaths_ResolvesUserThemesSubdirectory()
    {
        var themesDir = AppPaths.GetUserThemesDirectory();
        Assert.Equal(Path.Combine(AppPaths.GetConfigDirectory(), "themes"), themesDir);
    }
}
