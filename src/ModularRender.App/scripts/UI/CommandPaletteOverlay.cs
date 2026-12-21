using System;
using System.Collections.Generic;
using Godot;
using ModularRender.Core.Settings;

namespace ModularRender.App.UI;

/// <summary>
/// Executable entry supplied to <see cref="CommandPaletteOverlay"/>.
/// </summary>
public sealed record WorkspacePaletteAction(
    CommandPaletteItem Item,
    Action Execute);

/// <summary>
/// VS Code / IntelliJ–inspired fuzzy-search Command Palette overlay (<c>Ctrl+Shift+P</c> by default)
/// providing instant keyboard-driven access to menu actions, docks, presets, LUTs, and prefabs.
/// </summary>
public sealed partial class CommandPaletteOverlay : Control
{
    private const float MaxCardWidth = 700f;
    private const float MinCardWidth = 360f;
    private const float MaxListHeight = 420f;
    private const float TopOffsetPx = 56f;
    private const float SideMarginPx = 24f;
    private const float BottomMarginPx = 28f;
    private const int MaxDisplayedResults = 60;

    private readonly CommandPaletteHistory _history = new(maxEntries: 14);
    private readonly List<WorkspacePaletteAction> _allActions = [];
    private readonly Dictionary<string, WorkspacePaletteAction> _actionsById = new(StringComparer.Ordinal);
    private readonly List<CommandPaletteMatch> _currentMatches = [];
    private readonly List<PanelContainer> _rowPanels = [];

    private readonly ColorRect _backdrop;
    private readonly PanelContainer _card;
    private readonly LineEdit _searchEdit;
    private readonly Label _countLabel;
    private readonly ScrollContainer _resultsScroll;
    private readonly VBoxContainer _resultsList;
    private readonly Label _emptyLabel;
    private readonly Label _footerHintLabel;
    private readonly Button _shortcutsButton;

    private StyleBoxFlat _rowNormalStyle = new();
    private StyleBoxFlat _rowSelectedStyle = new();
    private StyleBoxFlat _categoryBadgeStyle = new();
    private StyleBoxFlat _shortcutBadgeStyle = new();

    private int _selectedIndex = -1;

    public event Action? OpenShortcutsSettingsRequested;

    public CommandPaletteOverlay()
    {
        Name = "CommandPaletteOverlay";
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;

        var palette = WorkspaceThemeManager.CurrentPalette;

        _backdrop = new ColorRect
        {
            Color = new Color(palette.SurfaceOverlayBackdrop.R, palette.SurfaceOverlayBackdrop.G, palette.SurfaceOverlayBackdrop.B, 0.45f),
            MouseFilter = MouseFilterEnum.Stop
        };
        _backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _backdrop.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                HidePalette();
                _backdrop.AcceptEvent();
            }
        };
        AddChild(_backdrop);

        _card = new PanelContainer
        {
            Name = "CommandPaletteCard",
            MouseFilter = MouseFilterEnum.Stop
        };
        AddChild(_card);

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        rootVBox.AddThemeConstantOverride("separation", 8);
        _card.AddChild(rootVBox);

        // 1. Search bar row
        var searchRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        searchRow.AddThemeConstantOverride("separation", 8);
        rootVBox.AddChild(searchRow);

        _searchEdit = new LineEdit
        {
            PlaceholderText = Loc.T("palette.search_placeholder"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, 34f),
            RightIcon = WorkspaceIcons.Get(WorkspaceIconKind.Search, palette.TextMuted, 14)
        };
        _searchEdit.AddThemeFontSizeOverride("font_size", 14);
        _searchEdit.TextChanged += _ => RebuildResults();
        _searchEdit.GuiInput += HandleSearchEditGuiInput;
        searchRow.AddChild(_searchEdit);

        _countLabel = new Label
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            VerticalAlignment = VerticalAlignment.Center
        };
        _countLabel.AddThemeFontSizeOverride("font_size", 11);
        searchRow.AddChild(_countLabel);

        rootVBox.AddChild(new HSeparator());

        // 2. Results list
        _resultsScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(0f, 120f)
        };
        rootVBox.AddChild(_resultsScroll);

        _resultsList = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _resultsList.AddThemeConstantOverride("separation", 3);
        _resultsScroll.AddChild(_resultsList);

        _emptyLabel = new Label
        {
            Text = Loc.T("palette.no_results"),
            HorizontalAlignment = HorizontalAlignment.Center,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            CustomMinimumSize = new Vector2(0f, 44f),
            VerticalAlignment = VerticalAlignment.Center,
            Visible = false
        };
        rootVBox.AddChild(_emptyLabel);

        rootVBox.AddChild(new HSeparator());

        // 3. Footer hint bar
        var footerRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        footerRow.AddThemeConstantOverride("separation", 8);
        rootVBox.AddChild(footerRow);

        _footerHintLabel = new Label
        {
            Text = Loc.T("palette.footer_hint"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        _footerHintLabel.AddThemeFontSizeOverride("font_size", 11);
        footerRow.AddChild(_footerHintLabel);

        _shortcutsButton = new Button
        {
            Text = Loc.T("palette.customize_shortcuts"),
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            FocusMode = FocusModeEnum.None
        };
        _shortcutsButton.AddThemeFontSizeOverride("font_size", 11);
        _shortcutsButton.Pressed += () =>
        {
            HidePalette();
            OpenShortcutsSettingsRequested?.Invoke();
        };
        footerRow.AddChild(_shortcutsButton);

        Resized += PositionCard;
        RefreshTheme(palette);
    }

    public override void _EnterTree()
    {
        WorkspaceThemeManager.ThemeChanged += RefreshTheme;
        RefreshTheme(WorkspaceThemeManager.CurrentPalette);
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= RefreshTheme;
    }

    /// <summary>
    /// Opens the Command Palette populated with a fresh snapshot of workspace actions.
    /// </summary>
    public void ShowPalette(IReadOnlyList<WorkspacePaletteAction> actions, string? initialQuery = null)
    {
        _allActions.Clear();
        _actionsById.Clear();

        if (actions is not null)
        {
            foreach (var action in actions)
            {
                if (action?.Item is null || string.IsNullOrWhiteSpace(action.Item.Id))
                    continue;

                if (_actionsById.TryAdd(action.Item.Id, action))
                    _allActions.Add(action);
            }
        }

        _searchEdit.Text = initialQuery ?? string.Empty;
        Visible = true;
        MoveToFront();
        RebuildResults();
        PositionCard();
        CallDeferred(nameof(FocusSearchDeferred));
    }

    public void HidePalette()
    {
        if (!Visible)
            return;

        Visible = false;
    }

    /// <summary>
    /// Handles navigation/execution/dismiss keys while the Command Palette is open.
    /// </summary>
    public bool HandleKeyInput(InputEventKey keyEvent)
    {
        if (!Visible || !keyEvent.Pressed)
            return false;

        switch (keyEvent.Keycode)
        {
            case Key.Escape:
                HidePalette();
                return true;

            case Key.Down:
                MoveSelection(1);
                return true;

            case Key.Up:
                MoveSelection(-1);
                return true;

            case Key.Pagedown:
                MoveSelection(8);
                return true;

            case Key.Pageup:
                MoveSelection(-8);
                return true;

            case Key.Home when !_searchEdit.HasFocus() || keyEvent.IsCommandOrControlPressed():
                SelectIndex(0);
                return true;

            case Key.End when !_searchEdit.HasFocus() || keyEvent.IsCommandOrControlPressed():
                SelectIndex(_currentMatches.Count - 1);
                return true;

            case Key.Enter or Key.KpEnter:
                ExecuteSelected();
                return true;
        }

        return false;
    }

    private void HandleSearchEditGuiInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true } keyEvent)
            return;

        if (keyEvent.Keycode is Key.Down or Key.Up or Key.Pagedown or Key.Pageup or Key.Enter or Key.KpEnter or Key.Escape)
        {
            if (HandleKeyInput(keyEvent))
                _searchEdit.AcceptEvent();
        }
    }

    private void FocusSearchDeferred()
    {
        if (!Visible)
            return;

        _searchEdit.GrabFocus();
        _searchEdit.CaretColumn = _searchEdit.Text.Length;
    }

    private void RefreshTheme(WorkspaceThemePalette palette)
    {
        _backdrop.Color = new Color(
            palette.SurfaceOverlayBackdrop.R,
            palette.SurfaceOverlayBackdrop.G,
            palette.SurfaceOverlayBackdrop.B,
            palette.IsLight ? 0.34f : 0.52f);

        var cardStyle = WorkspaceThemeManager.CreateFlatBox(
            palette.SurfaceElevated,
            palette.BorderAccent,
            borderWidth: 1,
            cornerRadius: 8,
            padH: 14,
            padV: 12);
        cardStyle.ShadowSize = 20;
        cardStyle.ShadowColor = palette.ShadowColor;
        _card.AddThemeStyleboxOverride("panel", cardStyle);

        _searchEdit.RightIcon = WorkspaceIcons.Get(WorkspaceIconKind.Search, palette.TextMuted, 14);

        _rowNormalStyle = WorkspaceThemeManager.CreateFlatBox(
            Colors.Transparent,
            Colors.Transparent,
            borderWidth: 0,
            cornerRadius: 5,
            padH: 10,
            padV: 6);

        _rowSelectedStyle = WorkspaceThemeManager.CreateFlatBox(
            palette.SelectionFill,
            palette.BorderAccent,
            borderWidth: 1,
            cornerRadius: 5,
            padH: 9,
            padV: 5);

        _categoryBadgeStyle = WorkspaceThemeManager.CreateFlatBox(
            palette.BadgeBackground,
            palette.BorderSubtle,
            borderWidth: 1,
            cornerRadius: 4,
            padH: 6,
            padV: 1);

        _shortcutBadgeStyle = WorkspaceThemeManager.CreateFlatBox(
            palette.SurfaceInput,
            palette.BorderStrong,
            borderWidth: 1,
            cornerRadius: 4,
            padH: 7,
            padV: 2);

        if (Visible)
            RebuildResults();
    }

    private void PositionCard()
    {
        var viewportSize = Size.X > 100f && Size.Y > 100f ? Size : GetViewportRect().Size;
        var availW = MathF.Max(MinCardWidth, viewportSize.X - (SideMarginPx * 2f));
        var cardW = MathF.Min(MaxCardWidth, availW);
        var maxCardH = MathF.Max(220f, viewportSize.Y - TopOffsetPx - BottomMarginPx);

        var listTargetH = _currentMatches.Count == 0
            ? 56f
            : MathF.Min(MaxListHeight, MathF.Max(120f, (_currentMatches.Count * 42f) + 12f));
        var cardH = MathF.Min(maxCardH, listTargetH + 112f);

        _resultsScroll.CustomMinimumSize = new Vector2(0f, MathF.Max(56f, cardH - 112f));
        _card.Position = new Vector2(MathF.Max(SideMarginPx, (viewportSize.X - cardW) * 0.5f), TopOffsetPx);
        _card.Size = new Vector2(cardW, cardH);
    }

    private void RebuildResults()
    {
        var items = new List<CommandPaletteItem>(_allActions.Count);
        foreach (var action in _allActions)
            items.Add(action.Item);

        var matches = CommandPaletteMatcher.Search(
            items,
            _searchEdit.Text,
            _history.RecentIds,
            maxResults: MaxDisplayedResults);

        _currentMatches.Clear();
        _currentMatches.AddRange(matches);

        foreach (var child in _resultsList.GetChildren())
        {
            _resultsList.RemoveChild(child);
            child.QueueFree();
        }
        _rowPanels.Clear();

        var palette = WorkspaceThemeManager.CurrentPalette;
        for (var i = 0; i < _currentMatches.Count; i++)
        {
            var match = _currentMatches[i];
            var rowIndex = i;
            var rowPanel = BuildResultRow(match.Item, rowIndex, palette);
            _resultsList.AddChild(rowPanel);
            _rowPanels.Add(rowPanel);
        }

        _emptyLabel.Visible = _currentMatches.Count == 0;
        _resultsScroll.Visible = _currentMatches.Count > 0;
        _countLabel.Text = Loc.Format("palette.match_count", _currentMatches.Count);

        // Select first enabled match by default (or 0 if all disabled).
        var initialSel = -1;
        for (var i = 0; i < _currentMatches.Count; i++)
        {
            if (_currentMatches[i].Item.IsEnabled)
            {
                initialSel = i;
                break;
            }
        }
        if (initialSel < 0 && _currentMatches.Count > 0)
            initialSel = 0;

        _selectedIndex = -1;
        SelectIndex(initialSel, scrollIntoView: false);
        _resultsScroll.ScrollVertical = 0;
        PositionCard();
    }

    private PanelContainer BuildResultRow(CommandPaletteItem item, int rowIndex, WorkspaceThemePalette palette)
    {
        var rowPanel = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Stop,
            MouseDefaultCursorShape = item.IsEnabled ? CursorShape.PointingHand : CursorShape.Arrow
        };
        rowPanel.AddThemeStyleboxOverride("panel", _rowNormalStyle);

        var hbox = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        hbox.AddThemeConstantOverride("separation", 10);
        rowPanel.AddChild(hbox);

        // Category pill
        var catPill = new PanelContainer
        {
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore
        };
        catPill.AddThemeStyleboxOverride("panel", _categoryBadgeStyle);
        var catLabel = new Label
        {
            Text = item.Category,
            MouseFilter = MouseFilterEnum.Ignore
        };
        catLabel.AddThemeFontSizeOverride("font_size", 10);
        WorkspaceThemeManager.SetLabelColor(catLabel, item.IsEnabled ? palette.AccentHover : palette.TextMuted);
        catPill.AddChild(catLabel);
        hbox.AddChild(catPill);

        // Title + optional subtitle
        var textCol = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore
        };
        textCol.AddThemeConstantOverride("separation", 1);
        hbox.AddChild(textCol);

        var titleLabel = new Label
        {
            Text = item.Title,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore
        };
        titleLabel.AddThemeFontSizeOverride("font_size", 13);
        WorkspaceThemeManager.SetLabelColor(titleLabel, item.IsEnabled ? palette.TextPrimary : palette.TextMuted);
        textCol.AddChild(titleLabel);

        if (!string.IsNullOrWhiteSpace(item.Subtitle))
        {
            var subLabel = new Label
            {
                Text = item.Subtitle,
                ClipText = true,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                MouseFilter = MouseFilterEnum.Ignore
            };
            subLabel.AddThemeFontSizeOverride("font_size", 11);
            WorkspaceThemeManager.SetLabelColor(subLabel, palette.TextMuted);
            textCol.AddChild(subLabel);
        }

        // Right-aligned shortcut keycap pill
        if (!string.IsNullOrWhiteSpace(item.ShortcutDisplay))
        {
            var keyPill = new PanelContainer
            {
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore
            };
            keyPill.AddThemeStyleboxOverride("panel", _shortcutBadgeStyle);
            var keyLabel = new Label
            {
                Text = item.ShortcutDisplay,
                MouseFilter = MouseFilterEnum.Ignore
            };
            keyLabel.AddThemeFontSizeOverride("font_size", 11);
            WorkspaceThemeManager.SetLabelColor(keyLabel, item.IsEnabled ? palette.TextSecondary : palette.TextMuted);
            keyPill.AddChild(keyLabel);
            hbox.AddChild(keyPill);
        }

        rowPanel.MouseEntered += () => SelectIndex(rowIndex, scrollIntoView: false);
        rowPanel.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                SelectIndex(rowIndex, scrollIntoView: false);
                ExecuteSelected();
                rowPanel.AcceptEvent();
            }
        };

        return rowPanel;
    }

    private void MoveSelection(int delta)
    {
        if (_currentMatches.Count == 0)
            return;

        if (_selectedIndex < 0)
        {
            SelectIndex(0);
            return;
        }

        var next = (_selectedIndex + delta) % _currentMatches.Count;
        if (next < 0)
            next += _currentMatches.Count;
        SelectIndex(next, scrollIntoView: true);
    }

    private void SelectIndex(int index, bool scrollIntoView = true)
    {
        if (_rowPanels.Count == 0)
        {
            _selectedIndex = -1;
            return;
        }

        var clamped = Math.Clamp(index, 0, _rowPanels.Count - 1);
        if (_selectedIndex >= 0 && _selectedIndex < _rowPanels.Count)
            _rowPanels[_selectedIndex].AddThemeStyleboxOverride("panel", _rowNormalStyle);

        _selectedIndex = clamped;
        _rowPanels[_selectedIndex].AddThemeStyleboxOverride("panel", _rowSelectedStyle);

        if (scrollIntoView)
            EnsureSelectedRowVisible();
    }

    private void EnsureSelectedRowVisible()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _rowPanels.Count)
            return;

        var row = _rowPanels[_selectedIndex];
        var rowTop = row.Position.Y;
        var rowBottom = rowTop + MathF.Max(row.Size.Y, 36f);
        var viewTop = (float)_resultsScroll.ScrollVertical;
        var viewHeight = MathF.Max(80f, _resultsScroll.Size.Y);
        var viewBottom = viewTop + viewHeight;

        if (rowTop < viewTop)
            _resultsScroll.ScrollVertical = (int)MathF.Max(0f, rowTop - 4f);
        else if (rowBottom > viewBottom)
            _resultsScroll.ScrollVertical = (int)MathF.Max(0f, rowBottom - viewHeight + 4f);
    }

    private void ExecuteSelected()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _currentMatches.Count)
            return;

        var match = _currentMatches[_selectedIndex];
        if (!match.Item.IsEnabled)
            return;

        if (!_actionsById.TryGetValue(match.Item.Id, out var action))
            return;

        _history.Record(match.Item.Id);
        HidePalette();
        action.Execute();
    }
}
