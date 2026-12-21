using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Settings;

namespace ModularRender.App.UI;

public sealed partial class AppSettingsOverlay
{
    public const int ShortcutsCategoryIndex = 3;

    private sealed class ShortcutRowUi
    {
        public required ShortcutActionDefinition Definition { get; init; }
        public required PanelContainer RowPanel { get; init; }
        public required Button BindingButton { get; init; }
        public required Button ClearButton { get; init; }
        public required Button ResetButton { get; init; }
        public required Label CustomizedBadge { get; init; }
        public required SettingItemEntry SearchEntry { get; set; }
    }

    private readonly Dictionary<string, ShortcutRowUi> _shortcutRows = new(StringComparer.Ordinal);
    private readonly List<Control> _shortcutGroupHeaders = [];
    private Label? _shortcutsSummaryLabel;
    private Button? _resetAllShortcutsButton;
    private PanelContainer? _shortcutConflictBanner;
    private Label? _shortcutConflictLabel;
    private Button? _shortcutConflictReassignBtn;
    private Button? _shortcutConflictKeepBothBtn;
    private Button? _shortcutConflictCancelBtn;

    private string? _capturingShortcutActionId;
    private string? _pendingConflictActionId;
    private KeyBinding _pendingConflictBinding;

    public bool IsCapturingShortcut => !string.IsNullOrEmpty(_capturingShortcutActionId);

    private Control BuildShortcutsPage(VBoxContainer pagesHost)
    {
        var shortcutsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        shortcutsBox.AddThemeConstantOverride("separation", 10);
        pagesHost.AddChild(shortcutsBox);

        // Header row with title, customized count, and Reset All Shortcuts button
        var topRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        topRow.AddThemeConstantOverride("separation", 8);
        shortcutsBox.AddChild(topRow);

        var headerLabel = MakeSectionHeader(Loc.T("settings.shortcuts_section"));
        headerLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        topRow.AddChild(headerLabel);

        _shortcutsSummaryLabel = new Label
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            VerticalAlignment = VerticalAlignment.Center
        };
        _shortcutsSummaryLabel.AddThemeFontSizeOverride("font_size", 12);
        topRow.AddChild(_shortcutsSummaryLabel);

        _resetAllShortcutsButton = new Button
        {
            Text = Loc.T("shortcuts.reset_all"),
            TooltipText = Loc.T("shortcuts.reset_all_tooltip")
        };
        _resetAllShortcutsButton.Pressed += OnResetAllShortcutsPressed;
        topRow.AddChild(_resetAllShortcutsButton);

        var hintLabel = new Label
        {
            Text = Loc.T("shortcuts.page_hint"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        hintLabel.AddThemeFontSizeOverride("font_size", 12);
        shortcutsBox.AddChild(hintLabel);

        // Inline conflict resolution banner (hidden unless a newly captured chord conflicts)
        _shortcutConflictBanner = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningBannerPanel,
            Visible = false
        };
        var conflictVBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        conflictVBox.AddThemeConstantOverride("separation", 8);
        _shortcutConflictBanner.AddChild(conflictVBox);

        _shortcutConflictLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
        };
        conflictVBox.AddChild(_shortcutConflictLabel);

        var conflictBtns = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        conflictBtns.AddThemeConstantOverride("separation", 8);
        conflictVBox.AddChild(conflictBtns);

        _shortcutConflictReassignBtn = new Button
        {
            Text = Loc.T("shortcuts.conflict_reassign"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentButton
        };
        _shortcutConflictReassignBtn.Pressed += OnConfirmConflictReassign;
        conflictBtns.AddChild(_shortcutConflictReassignBtn);

        _shortcutConflictKeepBothBtn = new Button
        {
            Text = Loc.T("shortcuts.conflict_keep_both")
        };
        _shortcutConflictKeepBothBtn.Pressed += OnConfirmConflictKeepBoth;
        conflictBtns.AddChild(_shortcutConflictKeepBothBtn);

        _shortcutConflictCancelBtn = new Button
        {
            Text = Loc.T("common.cancel")
        };
        _shortcutConflictCancelBtn.Pressed += ClearPendingConflict;
        conflictBtns.AddChild(_shortcutConflictCancelBtn);

        shortcutsBox.AddChild(_shortcutConflictBanner);

        // Group actions by category in catalog order
        var seenCategories = new List<string>();
        foreach (var def in ShortcutCatalog.All)
        {
            if (!seenCategories.Contains(def.CategoryKey, StringComparer.Ordinal))
                seenCategories.Add(def.CategoryKey);
        }

        foreach (var catKey in seenCategories)
        {
            var groupLabel = new Label
            {
                Text = Loc.T(catKey),
                ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
            };
            groupLabel.AddThemeFontSizeOverride("font_size", 13);
            shortcutsBox.AddChild(groupLabel);
            _shortcutGroupHeaders.Add(groupLabel);

            foreach (var def in ShortcutCatalog.All.Where(d => string.Equals(d.CategoryKey, catKey, StringComparison.Ordinal)))
            {
                var rowUi = CreateShortcutRow(def);
                shortcutsBox.AddChild(rowUi.RowPanel);
                _shortcutRows[def.ActionId] = rowUi;
                _settingEntries.Add(rowUi.SearchEntry);
            }
        }

        return shortcutsBox;
    }

    private ShortcutRowUi CreateShortcutRow(ShortcutActionDefinition def)
    {
        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };

        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 10);
        panel.AddChild(row);

        var leftCol = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        leftCol.AddThemeConstantOverride("separation", 2);
        row.AddChild(leftCol);

        var titleRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        titleRow.AddThemeConstantOverride("separation", 8);
        leftCol.AddChild(titleRow);

        var titleText = Loc.T(def.LabelKey);
        var titleLabel = new Label
        {
            Text = titleText,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        titleLabel.AddThemeFontSizeOverride("font_size", 13);
        titleRow.AddChild(titleLabel);

        var customizedBadge = new Label
        {
            Text = Loc.T("shortcuts.modified_badge"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel,
            Visible = false
        };
        customizedBadge.AddThemeFontSizeOverride("font_size", 10);
        titleRow.AddChild(customizedBadge);

        var scopeText = GetScopeDisplayName(def.Scope);
        var categoryText = Loc.T(def.CategoryKey);
        var defaultText = def.DefaultBinding.IsEmpty
            ? Loc.T("shortcuts.unbound")
            : GodotKeyBindingHelper.FormatDisplay(def.DefaultBinding);
        var metaText = Loc.Format("shortcuts.row_meta", categoryText, scopeText, defaultText);
        var metaLabel = new Label
        {
            Text = metaText,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        metaLabel.AddThemeFontSizeOverride("font_size", 11);
        leftCol.AddChild(metaLabel);

        var bindBtn = new Button
        {
            CustomMinimumSize = new Vector2(156f, 30f),
            TooltipText = Loc.T("shortcuts.click_to_rebind_tooltip")
        };
        bindBtn.Pressed += () => BeginShortcutCapture(def.ActionId);
        row.AddChild(bindBtn);

        var clearBtn = new Button
        {
            Text = Loc.T("shortcuts.unbind_btn"),
            TooltipText = Loc.T("shortcuts.unbind_tooltip"),
            CustomMinimumSize = new Vector2(58f, 30f)
        };
        clearBtn.Pressed += () => UnbindShortcut(def.ActionId);
        row.AddChild(clearBtn);

        var resetBtn = new Button
        {
            Text = Loc.T("common.reset"),
            TooltipText = Loc.T("shortcuts.reset_single_tooltip"),
            CustomMinimumSize = new Vector2(58f, 30f)
        };
        resetBtn.Pressed += () => ResetSingleShortcut(def.ActionId);
        row.AddChild(resetBtn);

        var searchEntry = new SettingItemEntry(
            ShortcutsCategoryIndex,
            _categoryBaseNames[ShortcutsCategoryIndex],
            titleText,
            metaText,
            $"shortcut hotkey keybind keymap {def.ActionId} {def.DefaultLabel} {def.DefaultCategory} {def.SearchKeywords} {defaultText}",
            panel);

        return new ShortcutRowUi
        {
            Definition = def,
            RowPanel = panel,
            BindingButton = bindBtn,
            ClearButton = clearBtn,
            ResetButton = resetBtn,
            CustomizedBadge = customizedBadge,
            SearchEntry = searchEntry
        };
    }

    private static string GetScopeDisplayName(ShortcutScope scope) => scope switch
    {
        ShortcutScope.Viewport => Loc.T("shortcuts.scope_viewport"),
        ShortcutScope.Timeline => Loc.T("shortcuts.scope_timeline"),
        ShortcutScope.SceneFlowGraph => Loc.T("shortcuts.scope_graph"),
        _ => Loc.T("shortcuts.scope_global")
    };

    private void BeginShortcutCapture(string actionId)
    {
        ClearPendingConflict();

        if (string.Equals(_capturingShortcutActionId, actionId, StringComparison.Ordinal))
        {
            CancelShortcutCapture();
            return;
        }

        CancelShortcutCapture();
        _capturingShortcutActionId = actionId;
        if (_shortcutRows.TryGetValue(actionId, out var row))
        {
            row.BindingButton.Text = Loc.T("shortcuts.press_keys");
            row.BindingButton.ThemeTypeVariation = WorkspaceThemeVariations.AccentButton;
            row.BindingButton.GrabFocus();
        }
    }

    public void CancelShortcutCapture()
    {
        if (string.IsNullOrEmpty(_capturingShortcutActionId))
            return;

        var prev = _capturingShortcutActionId;
        _capturingShortcutActionId = null;
        if (_shortcutRows.TryGetValue(prev, out var row))
            row.BindingButton.ThemeTypeVariation = string.Empty;

        SyncShortcutsUiFromSettings(_store.Current);
    }

    /// <summary>
    /// Captures a keyboard chord while rebinding a shortcut inside the Settings overlay.
    /// Returns <c>true</c> whenever capture mode is active and the event has been consumed.
    /// </summary>
    public bool TryHandleShortcutCaptureKey(InputEventKey keyEvent)
    {
        if (!Visible || string.IsNullOrEmpty(_capturingShortcutActionId))
            return false;

        if (!keyEvent.Pressed || keyEvent.Echo)
            return true;

        var key = keyEvent.Keycode != Key.None ? keyEvent.Keycode : keyEvent.PhysicalKeycode;
        if (GodotKeyBindingHelper.IsModifierOnlyKey(key))
            return true;

        if (key == Key.Escape &&
            !keyEvent.IsCommandOrControlPressed() &&
            !keyEvent.ShiftPressed &&
            !keyEvent.AltPressed)
        {
            CancelShortcutCapture();
            return true;
        }

        if (!GodotKeyBindingHelper.TryFromKeyEvent(keyEvent, out var binding) || binding.IsEmpty)
            return true;

        var actionId = _capturingShortcutActionId;
        _capturingShortcutActionId = null;
        if (_shortcutRows.TryGetValue(actionId, out var row))
            row.BindingButton.ThemeTypeVariation = string.Empty;

        ApplyCapturedShortcut(actionId, binding);
        return true;
    }

    private void ApplyCapturedShortcut(string actionId, KeyBinding binding)
    {
        var map = new KeyboardShortcutMap(_store.Current.KeyBindings);
        var conflicts = map.FindConflicts(actionId, binding);
        if (conflicts.Count > 0)
        {
            _pendingConflictActionId = actionId;
            _pendingConflictBinding = binding;

            var conflictNames = string.Join(", ", conflicts.Select(c => Loc.T(c.LabelKey)));
            var targetName = ShortcutCatalog.TryGet(actionId, out var targetDef)
                ? Loc.T(targetDef.LabelKey)
                : actionId;
            if (_shortcutConflictLabel is not null)
            {
                _shortcutConflictLabel.Text = Loc.Format(
                    "shortcuts.conflict_message",
                    GodotKeyBindingHelper.FormatDisplay(binding),
                    conflictNames,
                    targetName);
            }

            if (_shortcutConflictBanner is not null)
                _shortcutConflictBanner.Visible = true;

            SyncShortcutsUiFromSettings(_store.Current);
            return;
        }

        ClearPendingConflict();
        CommitShortcutOverrides(map.WithOverride(actionId, binding, unbindConflicts: false));
    }

    private void OnConfirmConflictReassign()
    {
        if (string.IsNullOrEmpty(_pendingConflictActionId))
            return;

        var actionId = _pendingConflictActionId;
        var binding = _pendingConflictBinding;
        ClearPendingConflict();

        var map = new KeyboardShortcutMap(_store.Current.KeyBindings);
        CommitShortcutOverrides(map.WithOverride(actionId, binding, unbindConflicts: true));
    }

    private void OnConfirmConflictKeepBoth()
    {
        if (string.IsNullOrEmpty(_pendingConflictActionId))
            return;

        var actionId = _pendingConflictActionId;
        var binding = _pendingConflictBinding;
        ClearPendingConflict();

        var map = new KeyboardShortcutMap(_store.Current.KeyBindings);
        CommitShortcutOverrides(map.WithOverride(actionId, binding, unbindConflicts: false));
    }

    private void ClearPendingConflict()
    {
        _pendingConflictActionId = null;
        _pendingConflictBinding = KeyBinding.None;
        if (_shortcutConflictBanner is not null)
            _shortcutConflictBanner.Visible = false;
    }

    private void UnbindShortcut(string actionId)
    {
        CancelShortcutCapture();
        ClearPendingConflict();
        var map = new KeyboardShortcutMap(_store.Current.KeyBindings);
        CommitShortcutOverrides(map.WithOverride(actionId, KeyBinding.None));
    }

    private void ResetSingleShortcut(string actionId)
    {
        CancelShortcutCapture();
        ClearPendingConflict();
        var map = new KeyboardShortcutMap(_store.Current.KeyBindings);
        CommitShortcutOverrides(map.WithReset(actionId));
    }

    private void OnResetAllShortcutsPressed()
    {
        CancelShortcutCapture();
        ClearPendingConflict();
        CommitShortcutOverrides(new KeyBindingOverrides());
    }

    private void CommitShortcutOverrides(KeyBindingOverrides nextOverrides)
    {
        var updated = _store.Current with { KeyBindings = nextOverrides };
        var saved = _store.Save(updated);
        SyncShortcutsUiFromSettings(saved);
        SettingsChanged?.Invoke(saved);
    }

    private void SyncShortcutsUiFromSettings(AppSettings settings)
    {
        var map = new KeyboardShortcutMap(settings.KeyBindings);
        var customizedCount = map.CustomizedCount;

        if (_shortcutsSummaryLabel is not null)
        {
            _shortcutsSummaryLabel.Text = customizedCount == 0
                ? Loc.T("shortcuts.summary_all_default")
                : Loc.Format("shortcuts.summary_customized", customizedCount);
        }

        if (_resetAllShortcutsButton is not null)
            _resetAllShortcutsButton.Disabled = customizedCount == 0;

        foreach (var kvp in _shortcutRows)
        {
            var actionId = kvp.Key;
            var row = kvp.Value;
            var binding = map.GetBinding(actionId);
            var isCustomized = map.IsCustomized(actionId);
            var isCapturing = string.Equals(_capturingShortcutActionId, actionId, StringComparison.Ordinal);

            if (!isCapturing)
            {
                row.BindingButton.ThemeTypeVariation = string.Empty;
                row.BindingButton.Text = binding.IsEmpty
                    ? Loc.T("shortcuts.unbound")
                    : GodotKeyBindingHelper.FormatDisplay(binding);
            }

            row.ClearButton.Disabled = binding.IsEmpty;
            row.ResetButton.Disabled = !isCustomized;
            row.CustomizedBadge.Visible = isCustomized;
        }
    }

    private void SetShortcutGroupHeadersVisible(bool visible)
    {
        foreach (var header in _shortcutGroupHeaders)
            header.Visible = visible;
    }
}
