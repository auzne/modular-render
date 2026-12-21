using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularRender.Core.Localization;
using ModularRender.Core.Settings;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class KeyboardShortcutsAndCommandPaletteTests
{
    [Fact]
    public void KeyBinding_ParseCanonicalAndDisplay_HandlesModifiersPunctuationAndMacLabels()
    {
        Assert.True(KeyBinding.TryParse("Ctrl+Shift+P", out var palette));
        Assert.Equal(new KeyBinding("P", Primary: true, Shift: true, Alt: false), palette);
        Assert.Equal("Ctrl+Shift+P", palette.ToCanonicalString());
        Assert.Equal("Ctrl+Shift+P", palette.FormatDisplay(useMacLabels: false));
        Assert.Equal("Cmd+Shift+P", palette.FormatDisplay(useMacLabels: true));

        Assert.True(KeyBinding.TryParse("Cmd+Option+,", out var macComma));
        Assert.Equal(new KeyBinding("Comma", Primary: true, Shift: false, Alt: true), macComma);
        Assert.Equal("Ctrl+Alt+Comma", macComma.ToCanonicalString());
        Assert.Equal("Ctrl+Alt+,", macComma.FormatDisplay(useMacLabels: false));
        Assert.Equal("Cmd+Option+,", macComma.FormatDisplay(useMacLabels: true));

        Assert.True(KeyBinding.TryParse("[", out var leftBracket));
        Assert.Equal("BracketLeft", leftBracket.ToCanonicalString());
        Assert.Equal("[", leftBracket.FormatDisplay());

        Assert.True(KeyBinding.TryParse("Ctrl++", out var ctrlPlus));
        Assert.Equal(new KeyBinding("Plus", Primary: true), ctrlPlus);
        Assert.Equal("Ctrl++", ctrlPlus.FormatDisplay());

        Assert.True(KeyBinding.TryParse("f11", out var f11));
        Assert.Equal("F11", f11.ToCanonicalString());

        Assert.True(KeyBinding.TryParse("", out var empty));
        Assert.True(empty.IsEmpty);
        Assert.True(KeyBinding.TryParse("Unbound", out var unbound));
        Assert.True(unbound.IsEmpty);

        // Modifier-only or unknown keys are rejected cleanly.
        Assert.False(KeyBinding.TryParse("Ctrl+Shift", out _));
        Assert.False(KeyBinding.TryParse("Ctrl+UnknownKey99", out _));
    }

    [Fact]
    public void ShortcutCatalog_HasUniqueActionIdsNoDefaultConflictsAndCompleteLocaleCoverage()
    {
        var ids = ShortcutCatalog.All.Select(d => d.ActionId).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.True(ids.Count >= 35);

        // Verify zero default conflicts in overlapping scopes.
        var defaults = KeyboardShortcutMap.Default;
        foreach (var def in ShortcutCatalog.All)
        {
            if (def.DefaultBinding.IsEmpty)
                continue;

            var conflicts = defaults.FindConflicts(def.ActionId, def.DefaultBinding);
            Assert.Empty(conflicts);
        }

        // Verify every ShortcutCatalog CategoryKey and LabelKey exists in en.json.
        var repoRoot = FindRepoRoot();
        var enCatalog = LocalizationCatalog.LoadFromFile(
            Path.Combine(repoRoot, "src", "ModularRender.App", "Resources", "Locales", "en.json"));
        foreach (var def in ShortcutCatalog.All)
        {
            Assert.True(enCatalog.TryGetString(def.CategoryKey, out _), $"Missing locale key '{def.CategoryKey}'.");
            Assert.True(enCatalog.TryGetString(def.LabelKey, out _), $"Missing locale key '{def.LabelKey}'.");
        }
    }

    [Fact]
    public void KeyboardShortcutMap_OverridesConflictsUnbindAndNormalization_WorkDeterministically()
    {
        var raw = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ShortcutActionIds.CommandPalette] = "cmd+k",
            [ShortcutActionIds.SaveProject] = "Ctrl+S", // equals default -> stripped
            [ShortcutActionIds.ToggleTransitionGhosts] = "", // explicit unbind -> preserved
            ["unknown.action"] = "Ctrl+9", // invalid action -> stripped
            [ShortcutActionIds.OpenSettings] = "Ctrl+Shift" // invalid chord -> stripped
        };

        var map = new KeyboardShortcutMap(raw);
        Assert.Equal(2, map.CustomizedCount);
        Assert.True(map.IsCustomized(ShortcutActionIds.CommandPalette));
        Assert.True(map.Matches(ShortcutActionIds.CommandPalette, new KeyBinding("K", Primary: true)));
        Assert.False(map.Matches(ShortcutActionIds.CommandPalette, new KeyBinding("P", Primary: true, Shift: true)));

        Assert.False(map.IsCustomized(ShortcutActionIds.SaveProject));
        Assert.True(map.Matches(ShortcutActionIds.SaveProject, new KeyBinding("S", Primary: true)));

        Assert.True(map.IsCustomized(ShortcutActionIds.ToggleTransitionGhosts));
        Assert.True(map.GetBinding(ShortcutActionIds.ToggleTransitionGhosts).IsEmpty);

        // Conflict detection across Global vs scoped actions.
        var conflicts = map.FindConflicts(ShortcutActionIds.OpenProjectLauncher, new KeyBinding("S", Primary: true));
        Assert.Single(conflicts);
        Assert.Equal(ShortcutActionIds.SaveProject, conflicts[0].ActionId);

        // Non-overlapping scopes (Viewport vs Timeline) do not conflict.
        var nonOverlapping = map.FindConflicts(ShortcutActionIds.ToggleSnapToMarkers, new KeyBinding("G"));
        Assert.Empty(nonOverlapping);

        // Reassign with unbindConflicts unbinds the conflicting action cleanly.
        var reassigned = map.WithOverride(ShortcutActionIds.OpenProjectLauncher, new KeyBinding("S", Primary: true), unbindConflicts: true);
        var reassignedMap = new KeyboardShortcutMap(reassigned);
        Assert.True(reassignedMap.Matches(ShortcutActionIds.OpenProjectLauncher, new KeyBinding("S", Primary: true)));
        Assert.True(reassignedMap.GetBinding(ShortcutActionIds.SaveProject).IsEmpty);

        // Reset restores default and removes override.
        var afterReset = reassignedMap.WithReset(ShortcutActionIds.SaveProject);
        var resetMap = new KeyboardShortcutMap(afterReset);
        Assert.True(resetMap.Matches(ShortcutActionIds.SaveProject, new KeyBinding("S", Primary: true)));
    }

    [Fact]
    public void AppSettingsStore_PersistsCustomKeyBindingsAndLoadsLegacyJsonCleanly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mrender_shortcuts_settings_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "app_settings.json");
            var store = new AppSettingsStore(settingsPath);

            var customOverrides = new KeyBindingOverrides
            {
                [ShortcutActionIds.CommandPalette] = "Ctrl+K",
                [ShortcutActionIds.ExportCycles] = "Ctrl+Shift+R",
                [ShortcutActionIds.ToggleTransitionGhosts] = ""
            };

            var saved = store.Save(AppSettings.Defaults with { KeyBindings = customOverrides });
            Assert.Equal(3, saved.KeyBindings.Count);

            var reloaded = new AppSettingsStore(settingsPath).Load();
            Assert.Equal(saved, reloaded);
            Assert.Equal("Ctrl+K", reloaded.KeyBindings[ShortcutActionIds.CommandPalette]);
            Assert.Equal("Ctrl+Shift+R", reloaded.KeyBindings[ShortcutActionIds.ExportCycles]);
            Assert.Equal(string.Empty, reloaded.KeyBindings[ShortcutActionIds.ToggleTransitionGhosts]);

            // Legacy v1.4.0 JSON without KeyBindings deserializes with defaults intact.
            var legacy = AppSettingsStore.FromJson("""{"SchemaVersion":1,"ThemeId":"dark"}""");
            Assert.Empty(legacy.KeyBindings);
            Assert.Equal(AppSettings.Defaults, legacy);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CommandPaletteMatcher_SupportsFuzzySubsequenceMultiTokenRecencyAndDisabledOrdering()
    {
        var items = new List<CommandPaletteItem>
        {
            new("cmd.file.save", "File", "Save Project (.mrender)", Keywords: "save archive", ShortcutDisplay: "Ctrl+S", BasePriority: 30),
            new("cmd.file.export_3d", "File", "Export 3D Scene (glTF / USD / FBX)...", Keywords: "glb usdz fbx", BasePriority: 24),
            new("cmd.file.batch_queue", "File", "Batch Render Queue...", Keywords: "multi shot mrbatch", BasePriority: 24),
            new("cmd.dock.timeline", "Dock", "Toggle Timeline Sequencer", Subtitle: "Pinned · Bottom", Keywords: "dock panel", BasePriority: 18),
            new("cmd.lookbook.anime", "Lookbook", "Anime Cel + Ink Outlines", Keywords: "stylized cel toon", BasePriority: 16),
            new("cmd.edit.undo", "Edit", "Undo", ShortcutDisplay: "Ctrl+Z", IsEnabled: false, BasePriority: 25)
        };

        // 1. Empty query puts enabled recent items first, disabled items last.
        var history = new CommandPaletteHistory(maxEntries: 5);
        history.Record("cmd.lookbook.anime");
        history.Record("cmd.file.batch_queue");
        history.Record("cmd.lookbook.anime"); // moves back to #1 without duplicating

        Assert.Equal(["cmd.lookbook.anime", "cmd.file.batch_queue"], history.RecentIds);

        var emptyResults = CommandPaletteMatcher.Search(items, "", history.RecentIds);
        Assert.Equal("cmd.lookbook.anime", emptyResults[0].Item.Id);
        Assert.Equal("cmd.file.batch_queue", emptyResults[1].Item.Id);
        Assert.Equal("cmd.edit.undo", emptyResults[^1].Item.Id);

        // 2. Compact subsequence fuzzy query ("exp3d" -> "Export 3D Scene...").
        var fuzzyResults = CommandPaletteMatcher.Search(items, "exp3d");
        Assert.NotEmpty(fuzzyResults);
        Assert.Equal("cmd.file.export_3d", fuzzyResults[0].Item.Id);
        Assert.NotEmpty(fuzzyResults[0].MatchedTitleIndices);

        // 3. Multi-token cross-field query ("dock timeline" matches Category + Title).
        var multiToken = CommandPaletteMatcher.Search(items, "dock timeline");
        Assert.Single(multiToken);
        Assert.Equal("cmd.dock.timeline", multiToken[0].Item.Id);

        // 4. Shortcut string matching ("Ctrl+S" finds Save Project).
        var shortcutSearch = CommandPaletteMatcher.Search(items, "Ctrl+S");
        Assert.Contains(shortcutSearch, m => m.Item.Id == "cmd.file.save");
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

        throw new DirectoryNotFoundException("Could not locate ModularRender.sln.");
    }
}
