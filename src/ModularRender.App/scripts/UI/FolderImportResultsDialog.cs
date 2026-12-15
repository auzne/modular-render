using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// Target library category for a file discovered during recursive folder import.
/// </summary>
public enum FolderImportResultCategory
{
    Character,
    PropOrScenery,
    AnimationPack,
    MmdPoseOrMotion,
    Skipped
}

/// <summary>
/// Dry-run evaluation status for a single file discovered during recursive folder import.
/// </summary>
public enum FolderImportResultStatus
{
    Ready,
    Skipped,
    Error
}

/// <summary>
/// One discovered file entry shown in <see cref="FolderImportResultsDialog"/>.
/// </summary>
public sealed record FolderImportResultEntry(
    int Id,
    string DisplayName,
    string RelativePath,
    string FullPath,
    FolderImportResultCategory Category,
    string TypeLabel,
    FolderImportResultStatus Status,
    string Detail);

/// <summary>
/// One user-approved entry (with its final possibly-renamed display name) returned on Save.
/// </summary>
public sealed record FolderImportSelection(
    int EntryId,
    string DisplayName);

/// <summary>
/// Aggregated dry-run scan report for a recursive folder import operation.
/// </summary>
public sealed record FolderImportReport(
    string RootDirectory,
    string ScopeLabel,
    string SupportedExtensionsHint,
    IReadOnlyList<FolderImportResultEntry> Entries);

/// <summary>
/// Modal dry-run preview dialog listing every compatible file discovered during a recursive folder import,
/// with per-item checkboxes (checked by default), inline asset renaming before saving, an opt-in Path column
/// (hidden by default), category filter chips, live search, and explicit <b>Save</b> / <b>Cancel</b> confirmation.
/// </summary>
public sealed partial class FolderImportResultsDialog : Window
{
    private sealed class EditableEntryState
    {
        public required FolderImportResultEntry Entry { get; init; }
        public bool Selected { get; set; }
        public required string DisplayName { get; set; }
        public bool CanImport => Entry.Status == FolderImportResultStatus.Ready;
    }

    private enum FilterMode
    {
        All,
        Characters,
        Props,
        Packs,
        Mmd,
        SkippedOrError
    }

    private const int ColCheck = 0;
    private const int ColName = 1;
    private const int ColType = 2;

    private const int MenuRename = 1;
    private const int MenuToggleChecked = 2;
    private const int MenuRevealInExplorer = 3;
    private const int MenuCopyRelativePath = 4;
    private const int MenuCopyFullPath = 5;
    private const int MenuTogglePathColumn = 6;

    private readonly Label _folderLabel;
    private readonly Label _summaryLabel;
    private readonly LineEdit _searchEdit;
    private readonly Button _renameBtn;
    private readonly Button _showPathToggle;
    private readonly HBoxContainer _filterBar;
    private readonly Button _selectAllBtn;
    private readonly Button _selectNoneBtn;
    private readonly ResizableColumnTree _tree;
    private readonly Label _emptyStateLabel;
    private readonly Button _openFolderBtn;
    private readonly Button _copySummaryBtn;
    private readonly Button _cancelBtn;
    private readonly Button _saveBtn;
    private readonly PopupMenu _contextMenu;

    private readonly Dictionary<FilterMode, Button> _filterButtons = [];
    private readonly List<EditableEntryState> _entryStates = [];
    private readonly Dictionary<int, EditableEntryState> _stateByEntryId = [];

    private FolderImportReport? _report;
    private Action<IReadOnlyList<FolderImportSelection>>? _onSave;
    private Action? _onCancel;
    private FilterMode _activeFilter = FilterMode.All;
    private EditableEntryState? _contextState;
    private TreeItem? _contextItem;
    private bool _showPathColumn;
    private bool _suppressItemEdited;
    private int? _customNameWidthPx;
    private int? _customTypeWidthPx;
    private int? _customPathWidthPx;

    public FolderImportResultsDialog()
    {
        Title = Loc.T("folder_import.title");
        Size = new Vector2I(960, 640);
        MinSize = new Vector2I(680, 460);
        Exclusive = true;
        Transient = true;
        Visible = false;
        CloseRequested += HandleCancel;

        var palette = WorkspaceThemeManager.CurrentPalette;

        var margin = new MarginContainer();
        margin.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 14);
        margin.AddThemeConstantOverride("margin_right", 14);
        margin.AddThemeConstantOverride("margin_top", 12);
        margin.AddThemeConstantOverride("margin_bottom", 12);
        AddChild(margin);

        var root = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        root.AddThemeConstantOverride("separation", 8);
        margin.AddChild(root);

        // Header card with folder name & summary
        var headerPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        var headerBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        headerBox.AddThemeConstantOverride("separation", 4);
        var headerMargin = new MarginContainer();
        headerMargin.AddThemeConstantOverride("margin_left", 10);
        headerMargin.AddThemeConstantOverride("margin_right", 10);
        headerMargin.AddThemeConstantOverride("margin_top", 8);
        headerMargin.AddThemeConstantOverride("margin_bottom", 8);
        headerMargin.AddChild(headerBox);
        headerPanel.AddChild(headerMargin);
        root.AddChild(headerPanel);

        _folderLabel = new Label
        {
            Text = string.Empty,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        headerBox.AddChild(_folderLabel);

        _summaryLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        headerBox.AddChild(_summaryLabel);

        // Search, Rename, and Show Path toolbar
        var controlsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        controlsRow.AddThemeConstantOverride("separation", 6);
        root.AddChild(controlsRow);

        _searchEdit = new LineEdit
        {
            PlaceholderText = Loc.T("folder_import.filter_placeholder"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _searchEdit.TextChanged += _ => RebuildTree();
        controlsRow.AddChild(_searchEdit);

        _renameBtn = new Button
        {
            Text = Loc.T("folder_import.rename"),
            Disabled = true,
            TooltipText = Loc.T("folder_import.rename_tooltip")
        };
        _renameBtn.Pressed += BeginRenameSelectedItem;
        controlsRow.AddChild(_renameBtn);

        _showPathToggle = new Button
        {
            Text = Loc.T("folder_import.show_path"),
            ToggleMode = true,
            ButtonPressed = false,
            TooltipText = Loc.T("folder_import.show_path_tooltip")
        };
        _showPathToggle.Toggled += SetPathColumnVisible;
        controlsRow.AddChild(_showPathToggle);

        // Category filter chips + Select All / None
        _filterBar = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _filterBar.AddThemeConstantOverride("separation", 4);
        root.AddChild(_filterBar);

        AddFilterButton(FilterMode.All, Loc.T("folder_import.filter_all"));
        AddFilterButton(FilterMode.Characters, Loc.T("folder_import.filter_characters"));
        AddFilterButton(FilterMode.Props, Loc.T("folder_import.filter_props"));
        AddFilterButton(FilterMode.Packs, Loc.T("folder_import.filter_packs"));
        AddFilterButton(FilterMode.Mmd, Loc.T("folder_import.filter_mmd"));
        AddFilterButton(FilterMode.SkippedOrError, Loc.T("folder_import.filter_skipped"));

        _filterBar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _selectAllBtn = new Button
        {
            Text = Loc.T("folder_import.select_all"),
            TooltipText = Loc.T("folder_import.select_all_tooltip")
        };
        _selectAllBtn.Pressed += () => SetVisibleItemsChecked(true);
        _filterBar.AddChild(_selectAllBtn);

        _selectNoneBtn = new Button
        {
            Text = Loc.T("folder_import.select_none"),
            TooltipText = Loc.T("folder_import.select_none_tooltip")
        };
        _selectNoneBtn.Pressed += () => SetVisibleItemsChecked(false);
        _filterBar.AddChild(_selectNoneBtn);

        // Results list tree (Checkbox + Name + Type + [optional Path] + Status)
        _tree = new ResizableColumnTree
        {
            Columns = 4,
            ColumnTitlesVisible = true,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Single,
            AllowRmbSelect = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _tree.SetColumnResizable(ColCheck, false);
        _tree.ColumnResized += OnTreeColumnResized;
        ApplyTreeColumnLayout();

        _tree.ItemEdited += OnTreeItemEdited;
        _tree.ItemSelected += UpdateSelectionButtons;
        _tree.ItemMouseSelected += OnTreeItemMouseSelected;
        root.AddChild(_tree);

        _emptyStateLabel = new Label
        {
            Visible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        root.AddChild(_emptyStateLabel);

        // Footer buttons: utilities on left, Cancel / Save on right
        var footer = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        footer.AddThemeConstantOverride("separation", 8);
        root.AddChild(footer);

        _openFolderBtn = new Button
        {
            Text = Loc.T("folder_import.open_folder"),
            TooltipText = Loc.T("folder_import.open_folder_tooltip")
        };
        _openFolderBtn.Pressed += OpenRootFolder;
        footer.AddChild(_openFolderBtn);

        _copySummaryBtn = new Button
        {
            Text = Loc.T("folder_import.copy_list"),
            TooltipText = Loc.T("folder_import.copy_list_tooltip")
        };
        _copySummaryBtn.Pressed += CopyResultsToClipboard;
        footer.AddChild(_copySummaryBtn);

        footer.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _cancelBtn = new Button
        {
            Text = Loc.T("folder_import.cancel"),
            CustomMinimumSize = new Vector2(96, 0),
            TooltipText = Loc.T("folder_import.cancel_tooltip")
        };
        _cancelBtn.Pressed += HandleCancel;
        footer.AddChild(_cancelBtn);

        _saveBtn = new Button
        {
            Text = Loc.T("folder_import.save"),
            CustomMinimumSize = new Vector2(116, 0),
            TooltipText = Loc.T("folder_import.save_tooltip")
        };
        _saveBtn.Pressed += HandleSave;
        footer.AddChild(_saveBtn);

        _contextMenu = new PopupMenu();
        _contextMenu.AddItem(Loc.T("folder_import.ctx_rename"), MenuRename);
        _contextMenu.AddItem(Loc.T("folder_import.ctx_toggle_include"), MenuToggleChecked);
        _contextMenu.AddSeparator();
        _contextMenu.AddItem(Loc.T("folder_import.ctx_reveal"), MenuRevealInExplorer);
        _contextMenu.AddSeparator();
        _contextMenu.AddItem(Loc.T("folder_import.ctx_copy_rel_path"), MenuCopyRelativePath);
        _contextMenu.AddItem(Loc.T("folder_import.ctx_copy_full_path"), MenuCopyFullPath);
        _contextMenu.AddSeparator();
        _contextMenu.AddCheckItem(Loc.T("folder_import.ctx_show_path_col"), MenuTogglePathColumn);
        _contextMenu.IdPressed += OnContextMenuIdPressed;
        AddChild(_contextMenu);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible)
            return;

        if (@event is InputEventKey key && key.Pressed && !key.Echo)
        {
            if (key.Keycode == Key.Escape)
            {
                HandleCancel();
                GetViewport()?.SetInputAsHandled();
            }
            else if (key.Keycode == Key.F2)
            {
                BeginRenameSelectedItem();
                GetViewport()?.SetInputAsHandled();
            }
        }
    }

    public void SetPathColumnVisible(bool visible)
    {
        if (_showPathColumn == visible)
            return;

        _showPathColumn = visible;
        if (_showPathToggle.ButtonPressed != visible)
            _showPathToggle.SetPressedNoSignal(visible);

        UpdateHeaderFolderLabel();
        ApplyTreeColumnLayout();
        RebuildTree();
    }

    public void ShowReport(
        FolderImportReport report,
        Action<IReadOnlyList<FolderImportSelection>> onSave,
        Action? onCancel = null)
    {
        _report = report ?? throw new ArgumentNullException(nameof(report));
        _onSave = onSave ?? throw new ArgumentNullException(nameof(onSave));
        _onCancel = onCancel;
        _activeFilter = FilterMode.All;
        _searchEdit.Text = string.Empty;

        _entryStates.Clear();
        _stateByEntryId.Clear();
        foreach (var entry in report.Entries)
        {
            var state = new EditableEntryState
            {
                Entry = entry,
                Selected = entry.Status == FolderImportResultStatus.Ready,
                DisplayName = entry.DisplayName
            };
            _entryStates.Add(state);
            _stateByEntryId[entry.Id] = state;
        }

        var folderName = GetFolderDisplayName(report.RootDirectory);
        Title = Loc.Format("folder_import.title_folder", folderName);
        UpdateHeaderFolderLabel();

        _openFolderBtn.Disabled = string.IsNullOrWhiteSpace(report.RootDirectory) || !Directory.Exists(report.RootDirectory);
        _copySummaryBtn.Disabled = report.Entries.Count == 0;

        var total = _entryStates.Count;
        var charsCount = _entryStates.Count(s => s.CanImport && s.Entry.Category == FolderImportResultCategory.Character);
        var propsCount = _entryStates.Count(s => s.CanImport && s.Entry.Category == FolderImportResultCategory.PropOrScenery);
        var packsCount = _entryStates.Count(s => s.CanImport && s.Entry.Category == FolderImportResultCategory.AnimationPack);
        var mmdCount = _entryStates.Count(s => s.CanImport && s.Entry.Category == FolderImportResultCategory.MmdPoseOrMotion);
        var skippedCount = _entryStates.Count(s => !s.CanImport);
        var readyTotal = charsCount + propsCount + packsCount + mmdCount;

        UpdateFilterButton(FilterMode.All, Loc.T("folder_import.filter_all"), total, alwaysVisible: true);
        UpdateFilterButton(FilterMode.Characters, Loc.T("folder_import.filter_characters"), charsCount, alwaysVisible: false);
        UpdateFilterButton(FilterMode.Props, Loc.T("folder_import.filter_props"), propsCount, alwaysVisible: false);
        UpdateFilterButton(FilterMode.Packs, Loc.T("folder_import.filter_packs"), packsCount, alwaysVisible: false);
        UpdateFilterButton(FilterMode.Mmd, Loc.T("folder_import.filter_mmd"), mmdCount, alwaysVisible: false);
        UpdateFilterButton(FilterMode.SkippedOrError, Loc.T("folder_import.filter_skipped"), skippedCount, alwaysVisible: false);
        SyncFilterButtonSelection();

        _filterBar.Visible = total > 0;
        _searchEdit.Visible = total > 0;
        _renameBtn.Visible = total > 0;
        _showPathToggle.Visible = total > 0;
        _selectAllBtn.Visible = readyTotal > 0;
        _selectNoneBtn.Visible = readyTotal > 0;

        UpdateSummaryAndSaveState();
        ApplyTreeColumnLayout();
        RebuildTree();

        PopupCentered();
        if (readyTotal > 0)
            _saveBtn.GrabFocus();
        else
            _cancelBtn.GrabFocus();
    }

    private void UpdateSummaryAndSaveState()
    {
        if (_report is null)
            return;

        var total = _entryStates.Count;
        var readyStates = _entryStates.Where(s => s.CanImport).ToArray();
        var selectedStates = readyStates.Where(s => s.Selected).ToArray();
        var skippedCount = total - readyStates.Length;

        if (total == 0)
        {
            _summaryLabel.Text = Loc.Format("folder_import.summary_none", _report.SupportedExtensionsHint);
        }
        else
        {
            var charsCount = selectedStates.Count(s => s.Entry.Category == FolderImportResultCategory.Character);
            var propsCount = selectedStates.Count(s => s.Entry.Category == FolderImportResultCategory.PropOrScenery);
            var packsCount = selectedStates.Count(s => s.Entry.Category == FolderImportResultCategory.AnimationPack);
            var mmdCount = selectedStates.Count(s => s.Entry.Category == FolderImportResultCategory.MmdPoseOrMotion);

            var breakdown = new List<string>();
            if (charsCount > 0) breakdown.Add(Loc.Format("folder_import.count_characters", charsCount));
            if (propsCount > 0) breakdown.Add(Loc.Format("folder_import.count_props", propsCount));
            if (packsCount > 0) breakdown.Add(Loc.Format("folder_import.count_packs", packsCount));
            if (mmdCount > 0) breakdown.Add(Loc.Format("folder_import.count_mmd", mmdCount));
            if (skippedCount > 0) breakdown.Add(Loc.Format("folder_import.count_skipped", skippedCount));

            var breakdownText = breakdown.Count > 0 ? $" ({string.Join(" · ", breakdown)})" : string.Empty;
            _summaryLabel.Text = Loc.Format("folder_import.summary_found", total, selectedStates.Length, readyStates.Length, breakdownText);
        }

        _saveBtn.Disabled = selectedStates.Length == 0;
        _saveBtn.Text = selectedStates.Length > 0
            ? Loc.Format("folder_import.save_count", selectedStates.Length)
            : Loc.T("folder_import.save");
    }

    private void HandleSave()
    {
        var callback = _onSave;
        var selections = _entryStates
            .Where(s => s.CanImport && s.Selected)
            .Select(s => new FolderImportSelection(s.Entry.Id, s.DisplayName))
            .ToArray();

        _onSave = null;
        _onCancel = null;
        Hide();
        callback?.Invoke(selections);
    }

    private void HandleCancel()
    {
        var callback = _onCancel;
        _onSave = null;
        _onCancel = null;
        Hide();
        callback?.Invoke();
    }

    private void UpdateHeaderFolderLabel()
    {
        if (_report is null)
            return;

        var shownFolder = _showPathColumn
            ? _report.RootDirectory
            : GetFolderDisplayName(_report.RootDirectory);

        _folderLabel.Text = Loc.Format("folder_import.folder_header", shownFolder, _report.ScopeLabel);
        _folderLabel.TooltipText = _report.RootDirectory;
    }

    private static string GetFolderDisplayName(string rootDirectory)
    {
        var name = Path.GetFileName(rootDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrWhiteSpace(name) ? rootDirectory : name;
    }

    private void OnTreeColumnResized(int column, int newWidthPx)
    {
        if (column == ColName)
            _customNameWidthPx = newWidthPx;
        else if (column == ColType)
            _customTypeWidthPx = newWidthPx;
        else if (_showPathColumn && column == 3)
            _customPathWidthPx = newWidthPx;
    }

    private void ApplyTreeColumnLayout()
    {
        _tree.SetColumnResizable(ColCheck, false);
        _tree.SetColumnMinResizeWidth(ColCheck, 34);
        _tree.SetColumnMinResizeWidth(ColName, 100);
        _tree.SetColumnMinResizeWidth(ColType, 95);

        if (_showPathColumn)
        {
            _tree.Columns = 5;
            _tree.SetColumnTitle(ColCheck, string.Empty);
            _tree.SetColumnTitle(ColName, Loc.T("folder_import.col_name"));
            _tree.SetColumnTitle(ColType, Loc.T("folder_import.col_type"));
            _tree.SetColumnTitle(3, Loc.T("folder_import.col_relative_path"));
            _tree.SetColumnTitle(4, Loc.T("folder_import.col_status"));

            _tree.SetColumnMinResizeWidth(3, 110);
            _tree.SetColumnMinResizeWidth(4, 100);

            _tree.SetColumnExpand(ColCheck, false);
            _tree.SetColumnCustomMinimumWidth(ColCheck, 34);

            if (_customNameWidthPx.HasValue)
            {
                _tree.SetColumnExpand(ColName, false);
                _tree.SetColumnCustomMinimumWidth(ColName, _customNameWidthPx.Value);
            }
            else
            {
                _tree.SetColumnExpand(ColName, true);
                _tree.SetColumnExpandRatio(ColName, 26);
                _tree.SetColumnCustomMinimumWidth(ColName, 100);
            }
            _tree.SetColumnClipContent(ColName, true);

            _tree.SetColumnExpand(ColType, false);
            _tree.SetColumnCustomMinimumWidth(ColType, _customTypeWidthPx ?? 145);
            _tree.SetColumnClipContent(ColType, true);

            if (_customPathWidthPx.HasValue)
            {
                _tree.SetColumnExpand(3, false);
                _tree.SetColumnCustomMinimumWidth(3, _customPathWidthPx.Value);
            }
            else
            {
                _tree.SetColumnExpand(3, true);
                _tree.SetColumnExpandRatio(3, 32);
                _tree.SetColumnCustomMinimumWidth(3, 110);
            }
            _tree.SetColumnClipContent(3, true);

            _tree.SetColumnExpand(4, true);
            _tree.SetColumnExpandRatio(4, 24);
            _tree.SetColumnCustomMinimumWidth(4, 100);
            _tree.SetColumnClipContent(4, true);
        }
        else
        {
            _tree.Columns = 4;
            _tree.SetColumnTitle(ColCheck, string.Empty);
            _tree.SetColumnTitle(ColName, Loc.T("folder_import.col_name"));
            _tree.SetColumnTitle(ColType, Loc.T("folder_import.col_type"));
            _tree.SetColumnTitle(3, Loc.T("folder_import.col_status"));

            _tree.SetColumnMinResizeWidth(3, 100);

            _tree.SetColumnExpand(ColCheck, false);
            _tree.SetColumnCustomMinimumWidth(ColCheck, 34);

            if (_customNameWidthPx.HasValue)
            {
                _tree.SetColumnExpand(ColName, false);
                _tree.SetColumnCustomMinimumWidth(ColName, _customNameWidthPx.Value);
            }
            else
            {
                _tree.SetColumnExpand(ColName, true);
                _tree.SetColumnExpandRatio(ColName, 40);
                _tree.SetColumnCustomMinimumWidth(ColName, 100);
            }
            _tree.SetColumnClipContent(ColName, true);

            _tree.SetColumnExpand(ColType, false);
            _tree.SetColumnCustomMinimumWidth(ColType, _customTypeWidthPx ?? 165);
            _tree.SetColumnClipContent(ColType, true);

            _tree.SetColumnExpand(3, true);
            _tree.SetColumnExpandRatio(3, 36);
            _tree.SetColumnCustomMinimumWidth(3, 100);
            _tree.SetColumnClipContent(3, true);
        }
    }

    private void AddFilterButton(FilterMode mode, string label)
    {
        var btn = new Button
        {
            Text = label,
            ToggleMode = true,
            ButtonPressed = mode == FilterMode.All
        };
        btn.Pressed += () =>
        {
            _activeFilter = mode;
            SyncFilterButtonSelection();
            RebuildTree();
        };
        _filterBar.AddChild(btn);
        _filterButtons[mode] = btn;
    }

    private void UpdateFilterButton(FilterMode mode, string label, int count, bool alwaysVisible)
    {
        if (!_filterButtons.TryGetValue(mode, out var btn))
            return;

        btn.Text = Loc.Format("folder_import.filter_count", label, count);
        btn.Visible = alwaysVisible || count > 0;
    }

    private void SyncFilterButtonSelection()
    {
        foreach (var (mode, btn) in _filterButtons)
            btn.SetPressedNoSignal(mode == _activeFilter);
    }

    private void SetVisibleItemsChecked(bool isChecked)
    {
        var query = (_searchEdit.Text ?? string.Empty).Trim();
        var changed = false;
        foreach (var state in _entryStates)
        {
            if (!state.CanImport || !MatchesFilter(state, query))
                continue;

            if (state.Selected != isChecked)
            {
                state.Selected = isChecked;
                changed = true;
            }
        }

        if (!changed)
            return;

        UpdateSummaryAndSaveState();
        RebuildTree();
    }

    private void RebuildTree()
    {
        _suppressItemEdited = true;
        try
        {
            _tree.Clear();
            _renameBtn.Disabled = true;

            if (_report is null || _entryStates.Count == 0)
            {
                _tree.Visible = false;
                _emptyStateLabel.Visible = true;
                _emptyStateLabel.Text = _report is null
                    ? string.Empty
                    : Loc.Format("folder_import.empty_folder", GetFolderDisplayName(_report.RootDirectory), _report.SupportedExtensionsHint);
                return;
            }

            var query = (_searchEdit.Text ?? string.Empty).Trim();
            var filtered = _entryStates.Where(state => MatchesFilter(state, query)).ToArray();

            if (filtered.Length == 0)
            {
                _tree.Visible = false;
                _emptyStateLabel.Visible = true;
                _emptyStateLabel.Text = Loc.T("folder_import.empty_filter");
                return;
            }

            _tree.Visible = true;
            _emptyStateLabel.Visible = false;

            var treeRoot = _tree.CreateItem();

            foreach (var state in filtered)
            {
                var item = _tree.CreateItem(treeRoot);
                item.SetMetadata(ColCheck, state.Entry.Id);

                if (state.CanImport)
                {
                    item.SetCellMode(ColCheck, TreeItem.TreeCellMode.Check);
                    item.SetChecked(ColCheck, state.Selected);
                    item.SetEditable(ColCheck, true);
                    item.SetEditable(ColName, true);
                }
                else
                {
                    item.SetText(ColCheck, "—");
                    item.SetTextAlignment(ColCheck, HorizontalAlignment.Center);
                    item.SetEditable(ColCheck, false);
                    item.SetEditable(ColName, false);
                }

                ApplyRowContentAndColors(item, state);
            }
        }
        finally
        {
            _suppressItemEdited = false;
        }
    }

    private void ApplyRowContentAndColors(TreeItem item, EditableEntryState state)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var entry = state.Entry;
        var statusCol = _showPathColumn ? 4 : 3;
        var colCount = _showPathColumn ? 5 : 4;

        var statusText = entry.Status switch
        {
            FolderImportResultStatus.Ready when !state.Selected => Loc.T("folder_import.status_excluded"),
            FolderImportResultStatus.Ready => string.IsNullOrWhiteSpace(entry.Detail)
                ? Loc.T("folder_import.status_ready")
                : Loc.Format("folder_import.status_ready_detail", entry.Detail),
            FolderImportResultStatus.Skipped => string.IsNullOrWhiteSpace(entry.Detail)
                ? Loc.T("folder_import.status_skipped")
                : Loc.Format("folder_import.status_skipped_detail", entry.Detail),
            _ => string.IsNullOrWhiteSpace(entry.Detail)
                ? Loc.T("folder_import.status_error")
                : Loc.Format("folder_import.status_error_detail", entry.Detail)
        };

        var statusColor = entry.Status switch
        {
            FolderImportResultStatus.Ready when !state.Selected => palette.TextMuted,
            FolderImportResultStatus.Ready => palette.SeveritySuccess,
            FolderImportResultStatus.Skipped => palette.SeverityWarning,
            _ => palette.SeverityError
        };

        var nameColor = state.CanImport && state.Selected
            ? palette.TextPrimary
            : palette.TextMuted;
        var typeColor = state.CanImport && state.Selected
            ? palette.TextSecondary
            : palette.TextMuted;

        if (!state.CanImport)
            item.SetCustomColor(ColCheck, palette.TextMuted);

        item.SetText(ColName, state.DisplayName);
        item.SetText(ColType, entry.TypeLabel);
        item.SetCustomColor(ColName, nameColor);
        item.SetCustomColor(ColType, typeColor);

        if (_showPathColumn)
        {
            item.SetText(3, entry.RelativePath);
            item.SetCustomColor(3, palette.TextMuted);
        }

        item.SetText(statusCol, statusText);
        item.SetCustomColor(statusCol, statusColor);

        var renameHint = state.CanImport ? $"\n{Loc.T("folder_import.rename_tip")}" : string.Empty;
        var tooltip = Loc.Format("folder_import.tooltip_row", state.DisplayName, entry.TypeLabel, entry.FullPath, statusText, renameHint);
        for (var col = 0; col < colCount; col++)
            item.SetTooltipText(col, tooltip);
    }

    private void OnTreeItemEdited()
    {
        if (_suppressItemEdited)
            return;

        var edited = _tree.GetEdited();
        if (edited is null || !TryGetState(edited, out var state) || !state.CanImport)
            return;

        var col = _tree.GetEditedColumn();
        _suppressItemEdited = true;
        try
        {
            if (col == ColCheck)
            {
                state.Selected = edited.IsChecked(ColCheck);
                ApplyRowContentAndColors(edited, state);
                UpdateSummaryAndSaveState();
            }
            else if (col == ColName)
            {
                var proposed = (edited.GetText(ColName) ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(proposed))
                {
                    edited.SetText(ColName, state.DisplayName);
                }
                else
                {
                    state.DisplayName = proposed;
                    ApplyRowContentAndColors(edited, state);
                }
            }
        }
        finally
        {
            _suppressItemEdited = false;
        }
    }

    private void UpdateSelectionButtons()
    {
        var selected = _tree.GetSelected();
        _renameBtn.Disabled = selected is null || !TryGetState(selected, out var state) || !state.CanImport;
    }

    private void BeginRenameSelectedItem()
    {
        var selected = _tree.GetSelected();
        if (selected is null || !TryGetState(selected, out var state) || !state.CanImport)
            return;

        _tree.GrabFocus();
        _tree.SetSelected(selected, ColName);
        _tree.EditSelected(true);
    }

    private bool MatchesFilter(EditableEntryState state, string query)
    {
        var entry = state.Entry;
        var passesCategory = _activeFilter switch
        {
            FilterMode.Characters => state.CanImport && entry.Category == FolderImportResultCategory.Character,
            FilterMode.Props => state.CanImport && entry.Category == FolderImportResultCategory.PropOrScenery,
            FilterMode.Packs => state.CanImport && entry.Category == FolderImportResultCategory.AnimationPack,
            FilterMode.Mmd => state.CanImport && entry.Category == FolderImportResultCategory.MmdPoseOrMotion,
            FilterMode.SkippedOrError => !state.CanImport,
            _ => true
        };

        if (!passesCategory)
            return false;

        if (string.IsNullOrEmpty(query))
            return true;

        return state.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.TypeLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.RelativePath.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.Detail.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.Status.ToString().Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void OnTreeItemMouseSelected(Vector2 position, long mouseButtonIndex)
    {
        UpdateSelectionButtons();

        if ((MouseButton)mouseButtonIndex != MouseButton.Right)
            return;

        var selected = _tree.GetSelected();
        if (selected is null || !TryGetState(selected, out var state))
            return;

        _contextState = state;
        _contextItem = selected;

        var renameIdx = _contextMenu.GetItemIndex(MenuRename);
        if (renameIdx >= 0)
            _contextMenu.SetItemDisabled(renameIdx, !state.CanImport);

        var checkIdx = _contextMenu.GetItemIndex(MenuToggleChecked);
        if (checkIdx >= 0)
        {
            _contextMenu.SetItemDisabled(checkIdx, !state.CanImport);
            _contextMenu.SetItemText(checkIdx, state.Selected ? Loc.T("folder_import.ctx_exclude") : Loc.T("folder_import.ctx_include"));
        }

        var toggleIdx = _contextMenu.GetItemIndex(MenuTogglePathColumn);
        if (toggleIdx >= 0)
            _contextMenu.SetItemChecked(toggleIdx, _showPathColumn);

        var globalPos = DisplayServer.MouseGetPosition();
        _contextMenu.Position = globalPos;
        _contextMenu.ResetSize();
        _contextMenu.Popup();
    }

    private void OnContextMenuIdPressed(long id)
    {
        if (id == MenuTogglePathColumn)
        {
            SetPathColumnVisible(!_showPathColumn);
            return;
        }

        if (_contextState is null)
            return;

        switch (id)
        {
            case MenuRename:
                if (_contextItem is not null && _contextState.CanImport)
                {
                    _tree.GrabFocus();
                    _tree.SetSelected(_contextItem, ColName);
                    _tree.EditSelected(true);
                }
                break;

            case MenuToggleChecked:
                if (_contextItem is not null && _contextState.CanImport)
                {
                    _suppressItemEdited = true;
                    try
                    {
                        _contextState.Selected = !_contextState.Selected;
                        _contextItem.SetChecked(ColCheck, _contextState.Selected);
                        ApplyRowContentAndColors(_contextItem, _contextState);
                        UpdateSummaryAndSaveState();
                    }
                    finally
                    {
                        _suppressItemEdited = false;
                    }
                }
                break;

            case MenuRevealInExplorer:
                RevealFileInExplorer(_contextState.Entry.FullPath);
                break;

            case MenuCopyRelativePath:
                DisplayServer.ClipboardSet(_contextState.Entry.RelativePath);
                break;

            case MenuCopyFullPath:
                DisplayServer.ClipboardSet(_contextState.Entry.FullPath);
                break;
        }
    }

    private bool TryGetState(TreeItem item, out EditableEntryState state)
    {
        state = null!;
        var meta = item.GetMetadata(ColCheck);
        if (meta.VariantType != Variant.Type.Int)
            return false;

        return _stateByEntryId.TryGetValue(meta.AsInt32(), out state!);
    }

    private void OpenRootFolder()
    {
        if (_report is null || string.IsNullOrWhiteSpace(_report.RootDirectory) || !Directory.Exists(_report.RootDirectory))
            return;

        OS.ShellOpen(new Uri(Path.GetFullPath(_report.RootDirectory)).AbsoluteUri);
    }

    private static void RevealFileInExplorer(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return;

        if (File.Exists(fullPath))
        {
            var err = OS.ShellShowInFileManager(fullPath, true);
            if (err == Error.Ok)
                return;
        }

        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            OS.ShellOpen(new Uri(Path.GetFullPath(dir)).AbsoluteUri);
    }

    private void CopyResultsToClipboard()
    {
        if (_report is null)
            return;

        var sb = new StringBuilder();
        sb.AppendLine($"Import Folder Preview: {_report.RootDirectory} ({_report.ScopeLabel})");
        sb.AppendLine(_summaryLabel.Text);
        sb.AppendLine();

        foreach (var state in _entryStates)
        {
            var entry = state.Entry;
            var checkTag = state.CanImport ? (state.Selected ? "[x]" : "[ ]") : "[-]";
            var detail = string.IsNullOrWhiteSpace(entry.Detail) ? string.Empty : $" — {entry.Detail}";
            var pathPart = _showPathColumn ? $" | {entry.RelativePath}" : string.Empty;
            sb.AppendLine($"{checkTag} [{entry.Status}] {entry.TypeLabel} | {state.DisplayName}{pathPart}{detail}");
        }

        DisplayServer.ClipboardSet(sb.ToString());
    }
}
