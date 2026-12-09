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
    string DisplayName,
    string RelativePath,
    string FullPath,
    FolderImportResultCategory Category,
    string TypeLabel,
    FolderImportResultStatus Status,
    string Detail);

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
/// with an opt-in Path column (hidden by default), category filter chips, live search, status/reason details,
/// file reveal, and explicit <b>Save</b> / <b>Cancel</b> confirmation.
/// </summary>
public sealed partial class FolderImportResultsDialog : Window
{
    private enum FilterMode
    {
        All,
        Characters,
        Props,
        Packs,
        Mmd,
        SkippedOrError
    }

    private const int MenuRevealInExplorer = 1;
    private const int MenuCopyRelativePath = 2;
    private const int MenuCopyFullPath = 3;
    private const int MenuTogglePathColumn = 4;

    private readonly Label _folderLabel;
    private readonly Label _summaryLabel;
    private readonly LineEdit _searchEdit;
    private readonly Button _showPathToggle;
    private readonly HBoxContainer _filterBar;
    private readonly Tree _tree;
    private readonly Label _emptyStateLabel;
    private readonly Button _openFolderBtn;
    private readonly Button _copySummaryBtn;
    private readonly Button _cancelBtn;
    private readonly Button _saveBtn;
    private readonly PopupMenu _contextMenu;

    private readonly Dictionary<FilterMode, Button> _filterButtons = [];
    private readonly Dictionary<int, FolderImportResultEntry> _entryByToken = [];

    private FolderImportReport? _report;
    private Action? _onSave;
    private Action? _onCancel;
    private FilterMode _activeFilter = FilterMode.All;
    private FolderImportResultEntry? _contextEntry;
    private int _nextToken = 1;
    private bool _showPathColumn;

    public FolderImportResultsDialog()
    {
        Title = "Import Folder Preview";
        Size = new Vector2I(780, 540);
        MinSize = new Vector2I(580, 380);
        Exclusive = false;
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
            Modulate = palette.TextSecondary
        };
        headerBox.AddChild(_folderLabel);

        _summaryLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Modulate = palette.TextPrimary
        };
        headerBox.AddChild(_summaryLabel);

        // Search & Show Path toggle bar
        var controlsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        controlsRow.AddThemeConstantOverride("separation", 6);
        root.AddChild(controlsRow);

        _searchEdit = new LineEdit
        {
            PlaceholderText = "Filter results by name, type, path, or status...",
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _searchEdit.TextChanged += _ => RebuildTree();
        controlsRow.AddChild(_searchEdit);

        _showPathToggle = new Button
        {
            Text = "Show Path",
            ToggleMode = true,
            ButtonPressed = false,
            TooltipText = "Show or hide the Path column"
        };
        _showPathToggle.Toggled += SetPathColumnVisible;
        controlsRow.AddChild(_showPathToggle);

        _filterBar = new HBoxContainer();
        _filterBar.AddThemeConstantOverride("separation", 4);
        root.AddChild(_filterBar);

        AddFilterButton(FilterMode.All, "All");
        AddFilterButton(FilterMode.Characters, "Characters");
        AddFilterButton(FilterMode.Props, "Props");
        AddFilterButton(FilterMode.Packs, "Packs");
        AddFilterButton(FilterMode.Mmd, "MMD");
        AddFilterButton(FilterMode.SkippedOrError, "Skipped / Errors");

        // Results list tree (Path column hidden by default)
        _tree = new Tree
        {
            Columns = 3,
            ColumnTitlesVisible = true,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Row,
            AllowRmbSelect = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        ApplyTreeColumnLayout();

        _tree.ItemActivated += OnTreeItemActivated;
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
            Modulate = palette.TextMuted
        };
        root.AddChild(_emptyStateLabel);

        // Footer buttons: utilities on left, Cancel / Save on right
        var footer = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        footer.AddThemeConstantOverride("separation", 8);
        root.AddChild(footer);

        _openFolderBtn = new Button
        {
            Text = "Open Folder",
            TooltipText = "Open the scanned folder in the system file explorer"
        };
        _openFolderBtn.Pressed += OpenRootFolder;
        footer.AddChild(_openFolderBtn);

        _copySummaryBtn = new Button
        {
            Text = "Copy List",
            TooltipText = "Copy the discovered file list to the clipboard"
        };
        _copySummaryBtn.Pressed += CopyResultsToClipboard;
        footer.AddChild(_copySummaryBtn);

        footer.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _cancelBtn = new Button
        {
            Text = "Cancel",
            CustomMinimumSize = new Vector2(96, 0),
            TooltipText = "Discard this scan without adding any assets"
        };
        _cancelBtn.Pressed += HandleCancel;
        footer.AddChild(_cancelBtn);

        _saveBtn = new Button
        {
            Text = "Save",
            CustomMinimumSize = new Vector2(116, 0),
            TooltipText = "Add all ready assets to your workspace libraries"
        };
        _saveBtn.Pressed += HandleSave;
        footer.AddChild(_saveBtn);

        _contextMenu = new PopupMenu();
        _contextMenu.AddItem("Reveal in File Explorer", MenuRevealInExplorer);
        _contextMenu.AddSeparator();
        _contextMenu.AddItem("Copy Relative Path", MenuCopyRelativePath);
        _contextMenu.AddItem("Copy Full Path", MenuCopyFullPath);
        _contextMenu.AddSeparator();
        _contextMenu.AddCheckItem("Show Path Column", MenuTogglePathColumn);
        _contextMenu.IdPressed += OnContextMenuIdPressed;
        AddChild(_contextMenu);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible)
            return;

        if (@event is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.Escape)
        {
            HandleCancel();
            GetViewport()?.SetInputAsHandled();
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

    public void ShowReport(FolderImportReport report, Action onSave, Action? onCancel = null)
    {
        _report = report ?? throw new ArgumentNullException(nameof(report));
        _onSave = onSave ?? throw new ArgumentNullException(nameof(onSave));
        _onCancel = onCancel;
        _activeFilter = FilterMode.All;
        _searchEdit.Text = string.Empty;

        var folderName = GetFolderDisplayName(report.RootDirectory);
        Title = $"Import Folder Preview — {folderName}";
        UpdateHeaderFolderLabel();

        _openFolderBtn.Disabled = string.IsNullOrWhiteSpace(report.RootDirectory) || !Directory.Exists(report.RootDirectory);
        _copySummaryBtn.Disabled = report.Entries.Count == 0;

        var total = report.Entries.Count;
        var charsCount = report.Entries.Count(e => e.Status == FolderImportResultStatus.Ready && e.Category == FolderImportResultCategory.Character);
        var propsCount = report.Entries.Count(e => e.Status == FolderImportResultStatus.Ready && e.Category == FolderImportResultCategory.PropOrScenery);
        var packsCount = report.Entries.Count(e => e.Status == FolderImportResultStatus.Ready && e.Category == FolderImportResultCategory.AnimationPack);
        var mmdCount = report.Entries.Count(e => e.Status == FolderImportResultStatus.Ready && e.Category == FolderImportResultCategory.MmdPoseOrMotion);
        var skippedCount = report.Entries.Count(e => e.Status != FolderImportResultStatus.Ready);
        var readyTotal = charsCount + propsCount + packsCount + mmdCount;

        if (total == 0)
        {
            _summaryLabel.Text = $"No compatible assets found. Supported extensions for this scope: {report.SupportedExtensionsHint}.";
        }
        else
        {
            var breakdown = new List<string>();
            if (charsCount > 0) breakdown.Add($"{charsCount} Character{(charsCount == 1 ? string.Empty : "s")}");
            if (propsCount > 0) breakdown.Add($"{propsCount} Prop{(propsCount == 1 ? string.Empty : "s")}");
            if (packsCount > 0) breakdown.Add($"{packsCount} Pack{(packsCount == 1 ? string.Empty : "s")}");
            if (mmdCount > 0) breakdown.Add($"{mmdCount} MMD");
            if (skippedCount > 0) breakdown.Add($"{skippedCount} Skipped/Failed");

            _summaryLabel.Text = $"Found {total} compatible file{(total == 1 ? string.Empty : "s")} — {readyTotal} ready to import"
                + (breakdown.Count > 0 ? $" ({string.Join(" · ", breakdown)})" : string.Empty)
                + ". Click Save to add them or Cancel to discard.";
        }

        _saveBtn.Disabled = readyTotal == 0;
        _saveBtn.Text = readyTotal > 0 ? $"Save ({readyTotal})" : "Save";

        UpdateFilterButton(FilterMode.All, "All", total, alwaysVisible: true);
        UpdateFilterButton(FilterMode.Characters, "Characters", charsCount, alwaysVisible: false);
        UpdateFilterButton(FilterMode.Props, "Props", propsCount, alwaysVisible: false);
        UpdateFilterButton(FilterMode.Packs, "Packs", packsCount, alwaysVisible: false);
        UpdateFilterButton(FilterMode.Mmd, "MMD", mmdCount, alwaysVisible: false);
        UpdateFilterButton(FilterMode.SkippedOrError, "Skipped / Errors", skippedCount, alwaysVisible: false);
        SyncFilterButtonSelection();

        _filterBar.Visible = total > 0;
        _searchEdit.Visible = total > 0;
        _showPathToggle.Visible = total > 0;

        ApplyTreeColumnLayout();
        RebuildTree();

        PopupCentered();
        if (readyTotal > 0)
            _saveBtn.GrabFocus();
        else
            _cancelBtn.GrabFocus();
    }

    private void HandleSave()
    {
        var callback = _onSave;
        _onSave = null;
        _onCancel = null;
        Hide();
        callback?.Invoke();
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

        _folderLabel.Text = $"Folder: {shownFolder}   ({_report.ScopeLabel})";
        _folderLabel.TooltipText = _report.RootDirectory;
    }

    private static string GetFolderDisplayName(string rootDirectory)
    {
        var name = Path.GetFileName(rootDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrWhiteSpace(name) ? rootDirectory : name;
    }

    private void ApplyTreeColumnLayout()
    {
        if (_showPathColumn)
        {
            _tree.Columns = 4;
            _tree.SetColumnTitle(0, "Name");
            _tree.SetColumnTitle(1, "Type");
            _tree.SetColumnTitle(2, "Relative Path");
            _tree.SetColumnTitle(3, "Status");

            _tree.SetColumnExpand(0, true);
            _tree.SetColumnExpandRatio(0, 26);
            _tree.SetColumnClipContent(0, true);

            _tree.SetColumnExpand(1, false);
            _tree.SetColumnCustomMinimumWidth(1, 145);
            _tree.SetColumnClipContent(1, true);

            _tree.SetColumnExpand(2, true);
            _tree.SetColumnExpandRatio(2, 34);
            _tree.SetColumnClipContent(2, true);

            _tree.SetColumnExpand(3, true);
            _tree.SetColumnExpandRatio(3, 24);
            _tree.SetColumnClipContent(3, true);
        }
        else
        {
            _tree.Columns = 3;
            _tree.SetColumnTitle(0, "Name");
            _tree.SetColumnTitle(1, "Type");
            _tree.SetColumnTitle(2, "Status");

            _tree.SetColumnExpand(0, true);
            _tree.SetColumnExpandRatio(0, 40);
            _tree.SetColumnClipContent(0, true);

            _tree.SetColumnExpand(1, false);
            _tree.SetColumnCustomMinimumWidth(1, 165);
            _tree.SetColumnClipContent(1, true);

            _tree.SetColumnExpand(2, true);
            _tree.SetColumnExpandRatio(2, 36);
            _tree.SetColumnClipContent(2, true);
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

        btn.Text = $"{label} ({count})";
        btn.Visible = alwaysVisible || count > 0;
    }

    private void SyncFilterButtonSelection()
    {
        foreach (var (mode, btn) in _filterButtons)
            btn.SetPressedNoSignal(mode == _activeFilter);
    }

    private void RebuildTree()
    {
        _tree.Clear();
        _entryByToken.Clear();
        _nextToken = 1;

        if (_report is null || _report.Entries.Count == 0)
        {
            _tree.Visible = false;
            _emptyStateLabel.Visible = true;
            _emptyStateLabel.Text = _report is null
                ? string.Empty
                : $"No compatible files were found inside:\n{GetFolderDisplayName(_report.RootDirectory)}\n\nSupported formats: {_report.SupportedExtensionsHint}";
            return;
        }

        var query = (_searchEdit.Text ?? string.Empty).Trim();
        var filtered = _report.Entries.Where(entry => MatchesFilter(entry, query)).ToArray();

        if (filtered.Length == 0)
        {
            _tree.Visible = false;
            _emptyStateLabel.Visible = true;
            _emptyStateLabel.Text = "No results match the current filter.";
            return;
        }

        _tree.Visible = true;
        _emptyStateLabel.Visible = false;

        var palette = WorkspaceThemeManager.CurrentPalette;
        var treeRoot = _tree.CreateItem();
        var colCount = _showPathColumn ? 4 : 3;

        foreach (var entry in filtered)
        {
            var item = _tree.CreateItem(treeRoot);
            var token = _nextToken++;
            _entryByToken[token] = entry;
            item.SetMetadata(0, token);

            var statusText = entry.Status switch
            {
                FolderImportResultStatus.Ready => string.IsNullOrWhiteSpace(entry.Detail)
                    ? "Ready"
                    : $"Ready — {entry.Detail}",
                FolderImportResultStatus.Skipped => string.IsNullOrWhiteSpace(entry.Detail)
                    ? "Skipped"
                    : $"Skipped — {entry.Detail}",
                _ => string.IsNullOrWhiteSpace(entry.Detail)
                    ? "Error"
                    : $"Error — {entry.Detail}"
            };

            var statusColor = entry.Status switch
            {
                FolderImportResultStatus.Ready => palette.SeveritySuccess,
                FolderImportResultStatus.Skipped => palette.SeverityWarning,
                _ => palette.SeverityError
            };

            item.SetText(0, entry.DisplayName);
            item.SetText(1, entry.TypeLabel);
            item.SetCustomColor(0, entry.Status == FolderImportResultStatus.Ready ? palette.TextPrimary : palette.TextSecondary);
            item.SetCustomColor(1, palette.TextSecondary);

            if (_showPathColumn)
            {
                item.SetText(2, entry.RelativePath);
                item.SetCustomColor(2, palette.TextMuted);
                item.SetText(3, statusText);
                item.SetCustomColor(3, statusColor);
            }
            else
            {
                item.SetText(2, statusText);
                item.SetCustomColor(2, statusColor);
            }

            var tooltip = $"{entry.DisplayName}\nType: {entry.TypeLabel}\nPath: {entry.FullPath}\nStatus: {statusText}";
            for (var col = 0; col < colCount; col++)
                item.SetTooltipText(col, tooltip);
        }
    }

    private bool MatchesFilter(FolderImportResultEntry entry, string query)
    {
        var passesCategory = _activeFilter switch
        {
            FilterMode.Characters => entry.Status == FolderImportResultStatus.Ready && entry.Category == FolderImportResultCategory.Character,
            FilterMode.Props => entry.Status == FolderImportResultStatus.Ready && entry.Category == FolderImportResultCategory.PropOrScenery,
            FilterMode.Packs => entry.Status == FolderImportResultStatus.Ready && entry.Category == FolderImportResultCategory.AnimationPack,
            FilterMode.Mmd => entry.Status == FolderImportResultStatus.Ready && entry.Category == FolderImportResultCategory.MmdPoseOrMotion,
            FilterMode.SkippedOrError => entry.Status != FolderImportResultStatus.Ready,
            _ => true
        };

        if (!passesCategory)
            return false;

        if (string.IsNullOrEmpty(query))
            return true;

        return entry.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.TypeLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.RelativePath.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.Detail.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.Status.ToString().Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void OnTreeItemActivated()
    {
        var selected = _tree.GetSelected();
        if (selected is null)
            return;

        if (TryGetEntry(selected, out var entry))
            RevealFileInExplorer(entry.FullPath);
    }

    private void OnTreeItemMouseSelected(Vector2 position, long mouseButtonIndex)
    {
        if ((MouseButton)mouseButtonIndex != MouseButton.Right)
            return;

        var selected = _tree.GetSelected();
        if (selected is null || !TryGetEntry(selected, out var entry))
            return;

        _contextEntry = entry;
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

        if (_contextEntry is null)
            return;

        switch (id)
        {
            case MenuRevealInExplorer:
                RevealFileInExplorer(_contextEntry.FullPath);
                break;
            case MenuCopyRelativePath:
                DisplayServer.ClipboardSet(_contextEntry.RelativePath);
                break;
            case MenuCopyFullPath:
                DisplayServer.ClipboardSet(_contextEntry.FullPath);
                break;
        }
    }

    private bool TryGetEntry(TreeItem item, out FolderImportResultEntry entry)
    {
        entry = null!;
        var meta = item.GetMetadata(0);
        if (meta.VariantType != Variant.Type.Int)
            return false;

        return _entryByToken.TryGetValue(meta.AsInt32(), out entry!);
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

        foreach (var entry in _report.Entries)
        {
            var detail = string.IsNullOrWhiteSpace(entry.Detail) ? string.Empty : $" — {entry.Detail}";
            var pathPart = _showPathColumn ? $" | {entry.RelativePath}" : string.Empty;
            sb.AppendLine($"[{entry.Status}] {entry.TypeLabel} | {entry.DisplayName}{pathPart}{detail}");
        }

        DisplayServer.ClipboardSet(sb.ToString());
    }
}
