using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Timeline;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

/// <summary>
/// Docked <b>Files</b> panel displaying every file associated with the active <see cref="SceneProject"/>
/// grouped by category (Project, Characters, Props, Scenery, Audio &amp; Lip-Sync, Packs, Animation Clips)
/// with full absolute paths, live search filtering, missing-file indicators, and a right-click context menu
/// to reveal or open files in the OS file explorer.
/// </summary>
public sealed partial class ProjectFilesDockPanel : PanelContainer
{
    private static readonly ProjectFileCategory[] CategoryOrder =
    [
        ProjectFileCategory.Project,
        ProjectFileCategory.Characters,
        ProjectFileCategory.Props,
        ProjectFileCategory.Scenery,
        ProjectFileCategory.AudioAndLipSync,
        ProjectFileCategory.Packs,
        ProjectFileCategory.AnimationClips
    ];

    private const int MenuRevealInExplorer = 1;
    private const int MenuOpenContainingFolder = 2;
    private const int MenuOpenFile = 3;
    private const int MenuCopyPath = 4;
    private const int MenuCopyFolder = 5;
    private const int MenuRefresh = 6;
    private const int MenuExpandAll = 7;
    private const int MenuCollapseAll = 8;

    private readonly LineEdit _searchEdit;
    private readonly Label _summaryLabel;
    private readonly Tree _tree;
    private readonly PopupMenu _contextMenu;

    private readonly Dictionary<int, ProjectFileEntry> _entryByTreeItemId = [];
    private readonly HashSet<ProjectFileCategory> _collapsedCategories = [];

    private ProjectFileInventorySnapshot _snapshot = new() { Entries = [] };
    private ProjectFileEntry? _contextEntry;
    private int _nextEntryToken = 1;

    private SceneProject? _lastProject;
    private CoreAnimationLibrary? _lastLibrary;
    private MultiPackAssetResolver? _lastResolver;
    private string? _lastProjectPath;

    public ProjectFilesDockPanel()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var root = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        root.AddThemeConstantOverride("separation", 4);
        AddChild(root);

        var toolbar = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        toolbar.AddThemeConstantOverride("separation", 4);
        root.AddChild(toolbar);

        _searchEdit = new LineEdit
        {
            PlaceholderText = Loc.T("files_dock.filter_placeholder", "Filter files or paths..."),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClearButtonEnabled = true
        };
        _searchEdit.TextChanged += _ => RebuildTree();
        toolbar.AddChild(_searchEdit);

        var expandBtn = new Button
        {
            Text = "+",
            TooltipText = Loc.T("files_dock.expand_all", "Expand All Groups")
        };
        expandBtn.Pressed += () => SetAllGroupsCollapsed(false);
        toolbar.AddChild(expandBtn);

        var collapseBtn = new Button
        {
            Text = "-",
            TooltipText = Loc.T("files_dock.collapse_all", "Collapse All Groups")
        };
        collapseBtn.Pressed += () => SetAllGroupsCollapsed(true);
        toolbar.AddChild(collapseBtn);

        var refreshBtn = new Button
        {
            Text = Loc.T("files_dock.refresh", "Refresh"),
            TooltipText = Loc.T("files_dock.refresh_tooltip", "Rescan all files referenced by the current project")
        };
        refreshBtn.Pressed += RefreshFromLastContext;
        toolbar.AddChild(refreshBtn);

        _summaryLabel = new Label
        {
            Text = "0 files",
            Modulate = WorkspaceThemeManager.CurrentPalette.TextSecondary
        };
        root.AddChild(_summaryLabel);

        _tree = new Tree
        {
            Columns = 2,
            HideRoot = true,
            ColumnTitlesVisible = true,
            AllowRmbSelect = true,
            SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        _tree.SetColumnTitle(0, Loc.T("files_dock.col_name", "File / Group"));
        _tree.SetColumnTitle(1, Loc.T("files_dock.col_path", "Absolute Path"));
        _tree.SetColumnExpand(0, true);
        _tree.SetColumnExpandRatio(0, 2);
        _tree.SetColumnExpand(1, true);
        _tree.SetColumnExpandRatio(1, 3);
        _tree.SetColumnClipContent(0, true);
        _tree.SetColumnClipContent(1, true);

        _tree.ItemCollapsed += OnTreeItemCollapsed;
        _tree.ItemActivated += OnTreeItemActivated;
        _tree.ItemMouseSelected += OnTreeItemMouseSelected;
        _tree.EmptyClicked += OnTreeEmptyClicked;
        root.AddChild(_tree);

        _contextMenu = new PopupMenu();
        _contextMenu.IdPressed += OnContextMenuIdPressed;
        AddChild(_contextMenu);
    }

    public event Action<int, int>? FileCountsChanged;

    public void UpdateFromProject(
        SceneProject project,
        CoreAnimationLibrary library,
        MultiPackAssetResolver assetResolver,
        string? currentProjectPath)
    {
        _lastProject = project ?? throw new ArgumentNullException(nameof(project));
        _lastLibrary = library ?? throw new ArgumentNullException(nameof(library));
        _lastResolver = assetResolver ?? throw new ArgumentNullException(nameof(assetResolver));
        _lastProjectPath = currentProjectPath;

        _snapshot = ProjectFileInventory.Collect(project, library, assetResolver, currentProjectPath);
        RebuildTree();
        FileCountsChanged?.Invoke(_snapshot.TotalCount, _snapshot.MissingCount);
    }

    public void RefreshFromLastContext()
    {
        if (_lastProject is not null && _lastLibrary is not null && _lastResolver is not null)
            UpdateFromProject(_lastProject, _lastLibrary, _lastResolver, _lastProjectPath);
    }

    private void RebuildTree()
    {
        _tree.Clear();
        _entryByTreeItemId.Clear();
        _nextEntryToken = 1;

        var filter = _searchEdit.Text?.Trim() ?? string.Empty;
        var hasFilter = !string.IsNullOrEmpty(filter);

        var rootItem = _tree.CreateItem();
        var visibleCount = 0;

        var palette = WorkspaceThemeManager.CurrentPalette;
        var groupColor = palette.AccentHover;
        var pathColor = palette.TextSecondary;
        var missingColor = new Color(0.95f, 0.45f, 0.45f);

        foreach (var category in CategoryOrder)
        {
            var catEntries = _snapshot.GetByCategory(category);
            if (catEntries.Count == 0)
                continue;

            var filtered = hasFilter
                ? catEntries.Where(e =>
                    e.Label.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                    e.AbsolutePath.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(e.Detail) && e.Detail.Contains(filter, StringComparison.OrdinalIgnoreCase)))
                    .ToArray()
                : catEntries;

            if (filtered.Count == 0)
                continue;

            var groupItem = _tree.CreateItem(rootItem);
            var catTitle = ProjectFileInventory.GetCategoryDisplayName(category);
            groupItem.SetText(0, $"{catTitle} ({filtered.Count})");
            groupItem.SetText(1, string.Empty);
            groupItem.SetCustomColor(0, groupColor);
            groupItem.SetSelectable(0, false);
            groupItem.SetSelectable(1, false);
            groupItem.SetMetadata(0, (int)category);
            groupItem.Collapsed = !hasFilter && _collapsedCategories.Contains(category);

            foreach (var entry in filtered)
            {
                var token = _nextEntryToken++;
                _entryByTreeItemId[token] = entry;

                var item = _tree.CreateItem(groupItem);
                var statusPrefix = entry.Exists ? string.Empty : "[Missing] ";
                item.SetText(0, $"{statusPrefix}{entry.Label}");
                item.SetText(1, entry.AbsolutePath);
                item.SetMetadata(0, token);

                var tooltip = string.IsNullOrWhiteSpace(entry.Detail)
                    ? entry.AbsolutePath
                    : $"{entry.Detail}\n{entry.AbsolutePath}";
                if (!entry.Exists)
                    tooltip = $"[Missing on disk]\n{tooltip}";

                item.SetTooltipText(0, tooltip);
                item.SetTooltipText(1, tooltip);

                if (!entry.Exists)
                {
                    item.SetCustomColor(0, missingColor);
                    item.SetCustomColor(1, missingColor);
                }
                else
                {
                    item.SetCustomColor(1, pathColor);
                }

                visibleCount++;
            }
        }

        if (_snapshot.MissingCount > 0)
        {
            _summaryLabel.Text = hasFilter
                ? $"Showing {visibleCount} of {_snapshot.TotalCount} file(s) · {_snapshot.MissingCount} missing"
                : $"{_snapshot.TotalCount} project file(s) · {_snapshot.MissingCount} missing";
            _summaryLabel.Modulate = missingColor;
        }
        else
        {
            _summaryLabel.Text = hasFilter
                ? $"Showing {visibleCount} of {_snapshot.TotalCount} file(s)"
                : $"{_snapshot.TotalCount} project file(s)";
            _summaryLabel.Modulate = palette.TextSecondary;
        }
    }

    private void SetAllGroupsCollapsed(bool collapsed)
    {
        _collapsedCategories.Clear();
        if (collapsed)
        {
            foreach (var c in CategoryOrder)
                _collapsedCategories.Add(c);
        }

        var root = _tree.GetRoot();
        if (root is null)
            return;

        var child = root.GetFirstChild();
        while (child is not null)
        {
            child.Collapsed = collapsed;
            child = child.GetNext();
        }
    }

    private void OnTreeItemCollapsed(TreeItem item)
    {
        if (item.GetParent() != _tree.GetRoot())
            return;

        var meta = item.GetMetadata(0);
        if (meta.VariantType != Variant.Type.Int)
            return;

        var category = (ProjectFileCategory)meta.AsInt32();
        if (item.Collapsed)
            _collapsedCategories.Add(category);
        else
            _collapsedCategories.Remove(category);
    }

    private void OnTreeItemActivated()
    {
        if (TryGetSelectedEntry(out var entry) && entry is not null)
            RevealInFileExplorer(entry);
    }

    private void OnTreeItemMouseSelected(Vector2 _position, long mouseButtonIndex)
    {
        if (mouseButtonIndex != (long)MouseButton.Right)
            return;

        if (!TryGetSelectedEntry(out var entry) || entry is null)
        {
            ShowGeneralContextMenu();
            return;
        }

        ShowEntryContextMenu(entry);
    }

    private void OnTreeEmptyClicked(Vector2 _position, long mouseButtonIndex)
    {
        if (mouseButtonIndex != (long)MouseButton.Right)
            return;

        ShowGeneralContextMenu();
    }

    private void ShowEntryContextMenu(ProjectFileEntry entry)
    {
        _contextEntry = entry;
        _contextMenu.Clear();

        var dir = ResolveContainingDirectory(entry);
        var hasDir = !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir);

        _contextMenu.AddItem(
            entry.IsDirectory
                ? Loc.T("files_dock.open_folder_explorer", "Open Folder in File Explorer")
                : Loc.T("files_dock.reveal_in_explorer", "Open in File Explorer"),
            MenuRevealInExplorer);
        _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuRevealInExplorer), !entry.Exists && !hasDir);

        if (!entry.IsDirectory)
        {
            _contextMenu.AddItem(Loc.T("files_dock.open_containing_folder", "Open Containing Folder"), MenuOpenContainingFolder);
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuOpenContainingFolder), !hasDir);

            _contextMenu.AddItem(Loc.T("files_dock.open_file", "Open File"), MenuOpenFile);
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuOpenFile), !entry.Exists);
        }

        _contextMenu.AddSeparator();
        _contextMenu.AddItem(Loc.T("files_dock.copy_path", "Copy Absolute Path"), MenuCopyPath);
        if (!entry.IsDirectory && !string.IsNullOrWhiteSpace(dir))
            _contextMenu.AddItem(Loc.T("files_dock.copy_folder", "Copy Containing Folder Path"), MenuCopyFolder);

        _contextMenu.AddSeparator();
        _contextMenu.AddItem(Loc.T("files_dock.refresh", "Refresh"), MenuRefresh);

        WorkspaceContextMenuHelper.ShowAtCursor(_contextMenu, _tree);
    }

    private void ShowGeneralContextMenu()
    {
        _contextEntry = null;
        _contextMenu.Clear();
        _contextMenu.AddItem(Loc.T("files_dock.refresh", "Refresh"), MenuRefresh);
        _contextMenu.AddItem(Loc.T("files_dock.expand_all", "Expand All Groups"), MenuExpandAll);
        _contextMenu.AddItem(Loc.T("files_dock.collapse_all", "Collapse All Groups"), MenuCollapseAll);
        WorkspaceContextMenuHelper.ShowAtCursor(_contextMenu, _tree);
    }

    private void OnContextMenuIdPressed(long id)
    {
        switch ((int)id)
        {
            case MenuRevealInExplorer when _contextEntry is not null:
                RevealInFileExplorer(_contextEntry);
                break;
            case MenuOpenContainingFolder when _contextEntry is not null:
                OpenContainingFolder(_contextEntry);
                break;
            case MenuOpenFile when _contextEntry is not null:
                if (File.Exists(_contextEntry.AbsolutePath))
                    OS.ShellOpen(_contextEntry.AbsolutePath);
                break;
            case MenuCopyPath when _contextEntry is not null:
                DisplayServer.ClipboardSet(_contextEntry.AbsolutePath);
                break;
            case MenuCopyFolder when _contextEntry is not null:
                var dir = ResolveContainingDirectory(_contextEntry);
                if (!string.IsNullOrWhiteSpace(dir))
                    DisplayServer.ClipboardSet(dir);
                break;
            case MenuRefresh:
                RefreshFromLastContext();
                break;
            case MenuExpandAll:
                SetAllGroupsCollapsed(false);
                break;
            case MenuCollapseAll:
                SetAllGroupsCollapsed(true);
                break;
        }
    }

    private bool TryGetSelectedEntry(out ProjectFileEntry? entry)
    {
        entry = null;
        var selected = _tree.GetSelected();
        if (selected is null || selected.GetParent() == _tree.GetRoot())
            return false;

        var meta = selected.GetMetadata(0);
        if (meta.VariantType != Variant.Type.Int)
            return false;

        return _entryByTreeItemId.TryGetValue(meta.AsInt32(), out entry);
    }

    private static void RevealInFileExplorer(ProjectFileEntry entry)
    {
        if (entry.IsDirectory && Directory.Exists(entry.AbsolutePath))
        {
            OS.ShellOpen(entry.AbsolutePath);
            return;
        }

        if (File.Exists(entry.AbsolutePath))
        {
            var err = OS.ShellShowInFileManager(entry.AbsolutePath, true);
            if (err == Error.Ok)
                return;
        }

        OpenContainingFolder(entry);
    }

    private static void OpenContainingFolder(ProjectFileEntry entry)
    {
        var dir = ResolveContainingDirectory(entry);
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            OS.ShellOpen(dir);
    }

    private static string? ResolveContainingDirectory(ProjectFileEntry entry)
    {
        if (entry.IsDirectory)
            return entry.AbsolutePath;

        return Path.GetDirectoryName(entry.AbsolutePath);
    }
}
