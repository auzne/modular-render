using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using ModularRender.Core.Marketplace;

namespace ModularRender.App.UI;

/// <summary>
/// Floating studio dialog for browsing, searching, downloading, SHA-256 verifying,
/// updating, and uninstalling optional community assets across the official community feed
/// and user-configured third-party feeds.
/// Layout:
/// - Left (Orange + Red): Author-only search bar above vertical sidebar with pinned scopes
///   (All Authors, Installed, Updates Available) and per-author groups.
/// - Right Top (Global Search + Green): Global search across all users, Feed selector,
///   Refresh/Manage Feeds, and theme-colored horizontal category filter tabs.
/// - Right Main (Blue + Details): Scrollable color-coded asset cards with double-click
///   install/update (with dependency warning dialog) paired with the detail &amp; action pane.
/// </summary>
public sealed partial class CommunityMarketplaceDialog : Window
{
    private enum SidebarScope
    {
        AllAuthors = 0,
        Installed = 1,
        UpdatesAvailable = 2,
        Author = 3
    }

    private static readonly MarketplaceCategory[] CategoryDisplayOrder =
    [
        MarketplaceCategory.Pack,
        MarketplaceCategory.Model,
        MarketplaceCategory.Prop,
        MarketplaceCategory.Animation,
        MarketplaceCategory.Scene,
        MarketplaceCategory.Prefab,
        MarketplaceCategory.Shader,
        MarketplaceCategory.Lut,
        MarketplaceCategory.Theme,
        MarketplaceCategory.Skybox,
        MarketplaceCategory.Audio
    ];

    private readonly MarketplaceCatalogClient _client;

    // Left panel: Author search (Orange) + Vertical Author/Scope sidebar (Red)
    private readonly LineEdit _authorSearchEdit;
    private readonly VBoxContainer _authorListBox;

    // Right top: Global search + Sort + Feed/Actions + Category pills (Green)
    private readonly LineEdit _globalSearchEdit;
    private readonly OptionButton _sortOption;
    private readonly OptionButton _feedOption;
    private readonly Button _refreshBtn;
    private readonly Button _manageFeedsBtn;
    private readonly HFlowContainer _categoryBar;

    private readonly PanelContainer _statusBanner;
    private readonly Label _statusBannerLabel;

    // Right main: Asset list (Blue) + Details pane
    private readonly Label _resultsCountLabel;
    private readonly VBoxContainer _listBox;
    private readonly Dictionary<string, PanelContainer> _itemCardMap = new(StringComparer.OrdinalIgnoreCase);

    private readonly Label _detailTitleLabel;
    private readonly Label _detailCategoryLabel;
    private readonly Label _detailMetaLabel;
    private readonly Label _detailDescLabel;
    private readonly Label _detailExtraLabel;
    private readonly ProgressBar _downloadProgress;
    private readonly Label _actionStatusLabel;
    private readonly Button _installOrUpdateBtn;
    private readonly Button _openSceneBtn;
    private readonly Button _uninstallBtn;

    // Dependency warning dialog
    private readonly Window _depsDialog;
    private readonly Label _depsHeaderLabel;
    private readonly VBoxContainer _depsListBox;
    private readonly Label _depsUnresolvedLabel;
    private readonly Button _depsInstallOnlyBtn;
    private readonly Button _depsInstallAllBtn;
    private MarketplaceDependencyPlan? _pendingDepPlan;

    private readonly List<string?> _feedFilterIds = [];
    private SidebarScope _activeScope = SidebarScope.AllAuthors;
    private string? _selectedAuthor;
    private MarketplaceCategory? _selectedCategory;

    private IReadOnlyList<MarketplaceCatalogEntry> _currentEntries = [];
    private MarketplaceCatalogEntry? _selectedEntry;
    private bool _hasRefreshedOnce;
    private bool _isBusy;
    private CancellationTokenSource? _activeCts;
    private string? _pendingHighlightItemId;

    public Func<bool>? IncludeNsfwProvider { get; set; }

    public event Action<InstalledMarketplaceItemRecord>? ItemInstalled;
    public event Action<InstalledMarketplaceItemRecord>? ItemUninstalled;
    public event Action<InstalledMarketplaceItemRecord>? OpenSceneRequested;
    public event Action? ManageFeedsRequested;

    public CommunityMarketplaceDialog(MarketplaceCatalogClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));

        Title = Loc.T("marketplace.title");
        Size = new Vector2I(1240, 780);
        MinSize = new Vector2I(940, 580);
        WrapControls = false;
        Exclusive = false;
        Transient = true;
        Visible = false;

        CloseRequested += () =>
        {
            CancelActiveOperation();
            Hide();
        };
        DialogEscapeHelper.Attach(this);

        var rootPanel = new PanelContainer();
        rootPanel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(rootPanel);

        var margin = new MarginContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        margin.AddThemeConstantOverride("margin_left", 14);
        margin.AddThemeConstantOverride("margin_right", 14);
        margin.AddThemeConstantOverride("margin_top", 12);
        margin.AddThemeConstantOverride("margin_bottom", 12);
        rootPanel.AddChild(margin);

        // Outer horizontal split: Left Author/Scope Sidebar (Orange + Red) | Right Content (Green + Blue + Details)
        var outerSplit = new HSplitContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SplitOffsets = [255]
        };
        margin.AddChild(outerSplit);

        // --- LEFT COLUMN: Author Search (Orange) + Vertical Sidebar (Red) ---
        var leftSidebarCol = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(220, 0),
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        leftSidebarCol.AddThemeConstantOverride("separation", 8);
        outerSplit.AddChild(leftSidebarCol);

        _authorSearchEdit = new LineEdit
        {
            PlaceholderText = Loc.T("marketplace.search_authors_placeholder"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _authorSearchEdit.TextChanged += _ => RebuildAuthorSidebar();
        leftSidebarCol.AddChild(_authorSearchEdit);

        var sidebarPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };
        leftSidebarCol.AddChild(sidebarPanel);

        var authorScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        sidebarPanel.AddChild(authorScroll);

        _authorListBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _authorListBox.AddThemeConstantOverride("separation", 4);
        authorScroll.AddChild(_authorListBox);

        // --- RIGHT COLUMN: Global Search + Category Bar (Green) + Asset List (Blue) + Details ---
        var rightMainCol = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        rightMainCol.AddThemeConstantOverride("separation", 8);
        outerSplit.AddChild(rightMainCol);

        // Top toolbar: Global Search (searches all users) + Feed Selector + Refresh + Manage Feeds
        var topToolbar = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        topToolbar.AddThemeConstantOverride("separation", 8);
        rightMainCol.AddChild(topToolbar);

        _globalSearchEdit = new LineEdit
        {
            PlaceholderText = Loc.T("marketplace.search_placeholder"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _globalSearchEdit.TextChanged += _ => RefreshViewFromLocalState();
        topToolbar.AddChild(_globalSearchEdit);

        _sortOption = new OptionButton
        {
            CustomMinimumSize = new Vector2(145, 0),
            TooltipText = Loc.T("marketplace.sort_tooltip")
        };
        _sortOption.AddItem(Loc.T("marketplace.sort_name"), (int)MarketplaceSortOrder.NameAsc);
        _sortOption.AddItem(Loc.T("marketplace.sort_recent"), (int)MarketplaceSortOrder.RecentlyUpdated);
        _sortOption.AddItem(Loc.T("marketplace.sort_smallest"), (int)MarketplaceSortOrder.SmallestFirst);
        _sortOption.AddItem(Loc.T("marketplace.sort_largest"), (int)MarketplaceSortOrder.LargestFirst);
        _sortOption.ItemSelected += _ => RefreshViewFromLocalState();
        topToolbar.AddChild(_sortOption);

        _feedOption = new OptionButton
        {
            CustomMinimumSize = new Vector2(160, 0),
            ClipText = true,
            FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        _feedOption.ItemSelected += _ => RefreshViewFromLocalState();
        topToolbar.AddChild(_feedOption);

        _refreshBtn = new Button
        {
            Text = Loc.T("marketplace.refresh_btn"),
            TooltipText = Loc.T("marketplace.refresh_tooltip")
        };
        _refreshBtn.Pressed += TriggerRefreshFeeds;
        topToolbar.AddChild(_refreshBtn);

        _manageFeedsBtn = new Button
        {
            Text = Loc.T("marketplace.manage_feeds_btn"),
            TooltipText = Loc.T("marketplace.manage_feeds_tooltip")
        };
        _manageFeedsBtn.Pressed += () => ManageFeedsRequested?.Invoke();
        topToolbar.AddChild(_manageFeedsBtn);

        // Category Filter Bar (Green)
        _categoryBar = new HFlowContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _categoryBar.AddThemeConstantOverride("h_separation", 6);
        _categoryBar.AddThemeConstantOverride("v_separation", 6);
        rightMainCol.AddChild(_categoryBar);

        // Non-blocking Status / Offline Banner
        _statusBanner = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel,
            Visible = false
        };
        _statusBannerLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _statusBannerLabel.AddThemeFontSizeOverride("font_size", 12);
        _statusBanner.AddChild(_statusBannerLabel);
        rightMainCol.AddChild(_statusBanner);

        // Inner split: Asset List (Blue) | Selected Item Details Pane
        var contentSplit = new HSplitContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SplitOffsets = [610]
        };
        rightMainCol.AddChild(contentSplit);

        var assetListCol = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(380, 0)
        };
        assetListCol.AddThemeConstantOverride("separation", 6);
        contentSplit.AddChild(assetListCol);

        _resultsCountLabel = new Label
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        _resultsCountLabel.AddThemeFontSizeOverride("font_size", 12);
        assetListCol.AddChild(_resultsCountLabel);

        var listScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        assetListCol.AddChild(listScroll);

        _listBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _listBox.AddThemeConstantOverride("separation", 6);
        listScroll.AddChild(_listBox);

        // Details Pane
        var detailPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(300, 0),
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };
        contentSplit.AddChild(detailPanel);

        var detailMargin = new MarginContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        detailMargin.AddThemeConstantOverride("margin_left", 10);
        detailMargin.AddThemeConstantOverride("margin_right", 10);
        detailMargin.AddThemeConstantOverride("margin_top", 10);
        detailMargin.AddThemeConstantOverride("margin_bottom", 10);
        detailPanel.AddChild(detailMargin);

        var detailVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        detailVBox.AddThemeConstantOverride("separation", 6);
        detailMargin.AddChild(detailVBox);

        _detailTitleLabel = new Label
        {
            Text = Loc.T("marketplace.select_item_hint"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _detailTitleLabel.AddThemeFontSizeOverride("font_size", 16);
        detailVBox.AddChild(_detailTitleLabel);

        _detailCategoryLabel = new Label
        {
            Text = string.Empty,
            Visible = false
        };
        _detailCategoryLabel.AddThemeFontSizeOverride("font_size", 12);
        detailVBox.AddChild(_detailCategoryLabel);

        _detailMetaLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        _detailMetaLabel.AddThemeFontSizeOverride("font_size", 12);
        detailVBox.AddChild(_detailMetaLabel);

        detailVBox.AddChild(new HSeparator());

        var detailScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        detailVBox.AddChild(detailScroll);

        var detailBodyBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        detailBodyBox.AddThemeConstantOverride("separation", 8);
        detailScroll.AddChild(detailBodyBox);

        _detailDescLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        detailBodyBox.AddChild(_detailDescLabel);

        _detailExtraLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        _detailExtraLabel.AddThemeFontSizeOverride("font_size", 12);
        detailBodyBox.AddChild(_detailExtraLabel);

        _downloadProgress = new ProgressBar
        {
            MinValue = 0,
            MaxValue = 100,
            Value = 0,
            Visible = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        detailVBox.AddChild(_downloadProgress);

        _actionStatusLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Visible = false
        };
        _actionStatusLabel.AddThemeFontSizeOverride("font_size", 12);
        detailVBox.AddChild(_actionStatusLabel);

        var actionRow = new HFlowContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        actionRow.AddThemeConstantOverride("h_separation", 8);
        actionRow.AddThemeConstantOverride("v_separation", 6);
        detailVBox.AddChild(actionRow);

        _installOrUpdateBtn = new Button
        {
            Text = Loc.T("marketplace.install_btn"),
            Disabled = true
        };
        _installOrUpdateBtn.Pressed += () =>
        {
            if (_selectedEntry is not null)
                RequestInstallWithDependencyCheck(_selectedEntry);
        };
        actionRow.AddChild(_installOrUpdateBtn);

        _openSceneBtn = new Button
        {
            Text = Loc.T("marketplace.open_scene_btn"),
            Visible = false
        };
        _openSceneBtn.Pressed += () =>
        {
            if (_selectedEntry?.Installed is InstalledMarketplaceItemRecord rec)
                OpenSceneRequested?.Invoke(rec);
        };
        actionRow.AddChild(_openSceneBtn);

        _uninstallBtn = new Button
        {
            Text = Loc.T("marketplace.uninstall_btn"),
            Visible = false
        };
        _uninstallBtn.Pressed += UninstallSelected;
        actionRow.AddChild(_uninstallBtn);

        // --- Dependency Warning Dialog ---
        _depsDialog = new Window
        {
            Title = Loc.T("marketplace.deps_dialog_title"),
            Size = new Vector2I(720, 480),
            MinSize = new Vector2I(600, 380),
            Exclusive = true,
            Transient = true,
            Visible = false
        };
        _depsDialog.CloseRequested += () =>
        {
            _pendingDepPlan = null;
            _depsDialog.Hide();
        };
        DialogEscapeHelper.Attach(_depsDialog);
        AddChild(_depsDialog);

        var depsPanel = new PanelContainer();
        depsPanel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _depsDialog.AddChild(depsPanel);

        var depsMargin = new MarginContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        depsMargin.AddThemeConstantOverride("margin_left", 14);
        depsMargin.AddThemeConstantOverride("margin_right", 14);
        depsMargin.AddThemeConstantOverride("margin_top", 12);
        depsMargin.AddThemeConstantOverride("margin_bottom", 12);
        depsPanel.AddChild(depsMargin);

        var depsVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        depsVBox.AddThemeConstantOverride("separation", 10);
        depsMargin.AddChild(depsVBox);

        _depsHeaderLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        depsVBox.AddChild(_depsHeaderLabel);

        var depsScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        depsVBox.AddChild(depsScroll);

        _depsListBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _depsListBox.AddThemeConstantOverride("separation", 6);
        depsScroll.AddChild(_depsListBox);

        _depsUnresolvedLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel,
            Visible = false
        };
        _depsUnresolvedLabel.AddThemeFontSizeOverride("font_size", 12);
        depsVBox.AddChild(_depsUnresolvedLabel);

        var depsBtnRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        depsBtnRow.AddThemeConstantOverride("separation", 8);
        depsVBox.AddChild(depsBtnRow);

        var depsCancelBtn = new Button { Text = Loc.T("common.cancel") };
        depsCancelBtn.Pressed += () =>
        {
            _pendingDepPlan = null;
            _depsDialog.Hide();
        };
        depsBtnRow.AddChild(depsCancelBtn);

        depsBtnRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _depsInstallOnlyBtn = new Button { Text = Loc.T("marketplace.deps_install_only_btn") };
        _depsInstallOnlyBtn.Pressed += () =>
        {
            var plan = _pendingDepPlan;
            _pendingDepPlan = null;
            _depsDialog.Hide();
            if (plan is not null)
                TriggerInstallBatch([plan.TargetEntry]);
        };
        depsBtnRow.AddChild(_depsInstallOnlyBtn);

        _depsInstallAllBtn = new Button
        {
            Text = Loc.T("marketplace.deps_install_all_btn"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentButton
        };
        _depsInstallAllBtn.Pressed += () =>
        {
            var plan = _pendingDepPlan;
            _pendingDepPlan = null;
            _depsDialog.Hide();
            if (plan is not null)
            {
                var batch = new List<MarketplaceCatalogEntry>(plan.MissingDependencies.Count + 1);
                batch.AddRange(plan.MissingDependencies);
                batch.Add(plan.TargetEntry);
                TriggerInstallBatch(batch);
            }
        };
        depsBtnRow.AddChild(_depsInstallAllBtn);

        WorkspaceThemeManager.ThemeChanged += OnWorkspaceThemeChanged;

        RebuildFeedFilterOptions();
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= OnWorkspaceThemeChanged;
        CancelActiveOperation();
    }

    private void OnWorkspaceThemeChanged(WorkspaceThemePalette _)
    {
        if (IsInsideTree() && Visible)
            RefreshViewFromLocalState();
    }

    public void OpenMarketplace()
    {
        _pendingHighlightItemId = null;
        RebuildFeedFilterOptions();
        _client.LoadCachedFeeds();
        RefreshViewFromLocalState();

        PopupCentered();
        GrabFocus();

        if (!_hasRefreshedOnce)
            TriggerRefreshFeeds();
    }

    /// <summary>
    /// Opens the Community Marketplace pre-filtered to a missing pack/asset ID from Project Doctor
    /// and automatically highlights the matching catalog entry once feeds are loaded.
    /// </summary>
    public void OpenMarketplaceForPack(string packId)
    {
        if (string.IsNullOrWhiteSpace(packId))
        {
            OpenMarketplace();
            return;
        }

        var trimmed = packId.Trim();
        _pendingHighlightItemId = trimmed;
        _activeScope = SidebarScope.AllAuthors;
        _selectedAuthor = null;
        _selectedCategory = null;
        _authorSearchEdit.Text = string.Empty;
        _globalSearchEdit.Text = trimmed;

        RebuildFeedFilterOptions();
        _client.LoadCachedFeeds();
        RefreshViewFromLocalState();

        PopupCentered();
        GrabFocus();

        if (!_hasRefreshedOnce || _currentEntries.Count == 0)
            TriggerRefreshFeeds();
    }

    public void NotifyFeedsChanged()
    {
        RebuildFeedFilterOptions();
        if (Visible)
            TriggerRefreshFeeds();
    }

    public void NotifySettingsChanged()
    {
        if (Visible)
            RefreshViewFromLocalState();
    }

    private bool IncludeNsfwEnabled() => IncludeNsfwProvider?.Invoke() ?? false;

    private MarketplaceSortOrder GetSelectedSortOrder() =>
        _sortOption.Selected >= 0 && _sortOption.Selected < _sortOption.ItemCount
            ? (MarketplaceSortOrder)_sortOption.GetItemId(_sortOption.Selected)
            : MarketplaceSortOrder.NameAsc;

    private static Color GetCategoryColor(MarketplaceCategory category)
    {
        var p = WorkspaceThemeManager.CurrentPalette;
        return category switch
        {
            MarketplaceCategory.Pack => p.MarketplacePack,
            MarketplaceCategory.Model => p.MarketplaceModel,
            MarketplaceCategory.Prop => p.MarketplaceProp,
            MarketplaceCategory.Animation => p.MarketplaceAnimation,
            MarketplaceCategory.Scene => p.MarketplaceScene,
            MarketplaceCategory.Prefab => p.MarketplacePrefab,
            MarketplaceCategory.Shader => p.MarketplaceShader,
            MarketplaceCategory.Lut => p.MarketplaceLut,
            MarketplaceCategory.Theme => p.MarketplaceTheme,
            MarketplaceCategory.Skybox => p.MarketplaceSkybox,
            MarketplaceCategory.Audio => p.MarketplaceAudio,
            _ => p.AccentPrimary
        };
    }

    private string? GetSelectedFeedId() =>
        _feedOption.Selected >= 0 && _feedOption.Selected < _feedFilterIds.Count
            ? _feedFilterIds[_feedOption.Selected]
            : null;

    private bool IsGlobalSearchActive() => !string.IsNullOrWhiteSpace(_globalSearchEdit.Text);

    private MarketplaceSearchQuery BuildBaseQueryWithoutCategory()
    {
        var feedId = GetSelectedFeedId();
        var globalText = _globalSearchEdit.Text?.Trim();
        var includeNsfw = IncludeNsfwEnabled();
        var sortOrder = GetSelectedSortOrder();

        // Global search always searches across ALL users (overriding single-author scope).
        if (!string.IsNullOrEmpty(globalText))
        {
            return new MarketplaceSearchQuery
            {
                Text = globalText,
                FeedId = feedId,
                IncludeNsfw = includeNsfw,
                SortOrder = sortOrder,
                StateFilter = _activeScope switch
                {
                    SidebarScope.Installed => MarketplaceItemState.Installed,
                    SidebarScope.UpdatesAvailable => MarketplaceItemState.UpdateAvailable,
                    _ => null
                }
            };
        }

        return _activeScope switch
        {
            SidebarScope.Installed => new MarketplaceSearchQuery
            {
                FeedId = feedId,
                IncludeNsfw = includeNsfw,
                SortOrder = sortOrder,
                StateFilter = MarketplaceItemState.Installed
            },
            SidebarScope.UpdatesAvailable => new MarketplaceSearchQuery
            {
                FeedId = feedId,
                IncludeNsfw = includeNsfw,
                SortOrder = sortOrder,
                StateFilter = MarketplaceItemState.UpdateAvailable
            },
            SidebarScope.Author when !string.IsNullOrWhiteSpace(_selectedAuthor) => new MarketplaceSearchQuery
            {
                FeedId = feedId,
                IncludeNsfw = includeNsfw,
                SortOrder = sortOrder,
                Author = _selectedAuthor
            },
            _ => new MarketplaceSearchQuery
            {
                FeedId = feedId,
                IncludeNsfw = includeNsfw,
                SortOrder = sortOrder
            }
        };
    }

    private void RefreshViewFromLocalState()
    {
        RebuildAuthorSidebar();
        RebuildCategoryBar();
        RebuildCatalogList();
    }

    private void RebuildFeedFilterOptions()
    {
        var previousSelection = GetSelectedFeedId();

        _feedOption.Clear();
        _feedFilterIds.Clear();

        _feedOption.AddItem(Loc.T("marketplace.feed_all"), 0);
        _feedFilterIds.Add(null);

        var selectIdx = 0;
        var nextId = 1;
        foreach (var feed in _client.FeedStore.Feeds)
        {
            if (!feed.Enabled)
                continue;
            _feedOption.AddItem(feed.Name, nextId++);
            _feedFilterIds.Add(feed.Id);
            if (string.Equals(feed.Id, previousSelection, StringComparison.OrdinalIgnoreCase))
                selectIdx = _feedFilterIds.Count - 1;
        }

        _feedOption.Select(selectIdx);
    }

    private void RebuildAuthorSidebar()
    {
        foreach (var child in _authorListBox.GetChildren())
        {
            _authorListBox.RemoveChild(child);
            child.QueueFree();
        }

        var feedId = GetSelectedFeedId();
        var includeNsfw = IncludeNsfwEnabled();
        var allFeedItems = _client.Search(new MarketplaceSearchQuery { FeedId = feedId, IncludeNsfw = includeNsfw });
        var totalCount = allFeedItems.Count;
        var installedCount = allFeedItems.Count(e => e.Installed is not null);
        var updatesCount = allFeedItems.Count(e => e.State == MarketplaceItemState.UpdateAvailable);

        AddScopeButton(
            Loc.Format("marketplace.scope_all_authors", totalCount),
            isSelected: _activeScope == SidebarScope.AllAuthors && !IsGlobalSearchActive(),
            onClick: () => SelectScope(SidebarScope.AllAuthors, null));

        AddScopeButton(
            Loc.Format("marketplace.scope_installed", installedCount),
            isSelected: _activeScope == SidebarScope.Installed,
            onClick: () => SelectScope(SidebarScope.Installed, null));

        AddScopeButton(
            Loc.Format("marketplace.scope_updates", updatesCount),
            isSelected: _activeScope == SidebarScope.UpdatesAvailable,
            onClick: () => SelectScope(SidebarScope.UpdatesAvailable, null));

        _authorListBox.AddChild(new HSeparator());

        var authors = _client.GetAuthors(feedId, _authorSearchEdit.Text, includeNsfw);
        if (authors.Count == 0)
        {
            _authorListBox.AddChild(new Label
            {
                Text = Loc.T("marketplace.no_authors_match"),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
            });
            return;
        }

        foreach (var author in authors)
        {
            var isSelected = _activeScope == SidebarScope.Author &&
                             !IsGlobalSearchActive() &&
                             string.Equals(_selectedAuthor, author.Author, StringComparison.OrdinalIgnoreCase);

            var badgeSuffix = author.UpdateCount > 0
                ? $" [↑{author.UpdateCount}]"
                : author.InstalledCount > 0
                    ? $" [✓{author.InstalledCount}]"
                    : string.Empty;

            var label = Loc.Format("marketplace.author_row", author.DisplayName, author.ItemCount) + badgeSuffix;
            var capturedAuthor = author.Author;
            var btn = AddScopeButton(
                label,
                isSelected: isSelected,
                onClick: () => SelectScope(SidebarScope.Author, capturedAuthor));

            if (!string.IsNullOrWhiteSpace(author.Bio))
                btn.TooltipText = author.Bio;
        }
    }

    private Button AddScopeButton(string text, bool isSelected, Action onClick)
    {
        var btn = new Button
        {
            Text = text,
            Alignment = HorizontalAlignment.Left,
            ToggleMode = true,
            ButtonPressed = isSelected,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        btn.Pressed += onClick;
        _authorListBox.AddChild(btn);
        return btn;
    }

    private void SelectScope(SidebarScope scope, string? author)
    {
        _activeScope = scope;
        _selectedAuthor = author;

        if (scope == SidebarScope.Author && !string.IsNullOrEmpty(_globalSearchEdit.Text))
            _globalSearchEdit.Text = string.Empty;

        RefreshViewFromLocalState();
    }

    private void RebuildCategoryBar()
    {
        foreach (var child in _categoryBar.GetChildren())
        {
            _categoryBar.RemoveChild(child);
            child.QueueFree();
        }

        var baseQuery = BuildBaseQueryWithoutCategory();
        var counts = _client.GetCategoryCounts(baseQuery);
        var totalForScope = counts.Values.Sum();

        if (_selectedCategory is MarketplaceCategory activeCat &&
            (!counts.TryGetValue(activeCat, out var activeCount) || activeCount == 0))
        {
            _selectedCategory = null;
        }

        AddCategoryPill(
            $"{Loc.T("marketplace.cat_all")} ({totalForScope})",
            category: null);

        foreach (var cat in CategoryDisplayOrder)
        {
            if (!counts.TryGetValue(cat, out var count) || count <= 0)
                continue;

            AddCategoryPill($"● {FormatCategoryPlural(cat)} ({count})", cat);
        }
    }

    private void AddCategoryPill(string label, MarketplaceCategory? category)
    {
        var btn = new Button
        {
            Text = label,
            ToggleMode = true,
            ButtonPressed = _selectedCategory == category
        };

        if (category is MarketplaceCategory cat)
        {
            var catColor = GetCategoryColor(cat);
            btn.AddThemeColorOverride("font_color", catColor);
            btn.AddThemeColorOverride("font_hover_color", catColor);
            btn.AddThemeColorOverride("font_pressed_color", catColor);
            btn.AddThemeColorOverride("font_focus_color", catColor);
        }

        btn.Pressed += () =>
        {
            _selectedCategory = category;
            RebuildCategoryBar();
            RebuildCatalogList();
        };
        _categoryBar.AddChild(btn);
    }

    private void TriggerRefreshFeeds()
    {
        if (_isBusy)
            return;

        _hasRefreshedOnce = true;
        SetBusy(true);
        SetBanner(Loc.T("marketplace.status_refreshing"), isError: false);

        CancelActiveOperation();
        _activeCts = new CancellationTokenSource();
        var token = _activeCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                var results = await _client.RefreshAllEnabledFeedsAsync(token).ConfigureAwait(false);
                Callable.From(() => OnRefreshCompleted(results)).CallDeferred();
            }
            catch (OperationCanceledException)
            {
                Callable.From(() => SetBusy(false)).CallDeferred();
            }
            catch (Exception ex)
            {
                Callable.From(() =>
                {
                    SetBusy(false);
                    SetBanner(Loc.Format("marketplace.status_refresh_failed", ex.Message), isError: true);
                }).CallDeferred();
            }
        });
    }

    private void OnRefreshCompleted(IReadOnlyList<MarketplaceFeedRefreshResult> results)
    {
        SetBusy(false);

        if (results.Count == 0)
        {
            SetBanner(Loc.T("marketplace.no_enabled_feeds"), isError: false);
        }
        else
        {
            var errors = results.Where(r => !r.Success).ToList();
            var okCount = results.Count - errors.Count;
            if (errors.Count == 0)
            {
                SetBanner(Loc.Format("marketplace.status_refreshed_ok", okCount), isError: false);
            }
            else
            {
                var summary = string.Join("; ", errors.Select(e => $"{e.Feed.Name}: {e.ErrorMessage}"));
                SetBanner(Loc.Format("marketplace.status_refreshed_partial", okCount, results.Count, summary), isError: true);
            }
        }

        RefreshViewFromLocalState();
    }

    private void RebuildCatalogList()
    {
        var query = BuildBaseQueryWithoutCategory() with { Category = _selectedCategory };

        var prevSelectedId = _selectedEntry?.Item.Id;
        var prevSelectedFeed = _selectedEntry?.Feed.Id;

        _currentEntries = _client.Search(query);
        _resultsCountLabel.Text = BuildResultsHeaderText(_currentEntries.Count);

        _itemCardMap.Clear();
        foreach (var child in _listBox.GetChildren())
        {
            _listBox.RemoveChild(child);
            child.QueueFree();
        }

        MarketplaceCatalogEntry? restoredSelection = null;
        MarketplaceCatalogEntry? pendingMatch = null;

        if (_currentEntries.Count == 0)
        {
            var emptyLbl = new Label
            {
                Text = Loc.T("marketplace.empty_results"),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
            };
            _listBox.AddChild(emptyLbl);
        }
        else
        {
            foreach (var entry in _currentEntries)
            {
                var card = BuildItemCard(entry);
                _listBox.AddChild(card);
                _itemCardMap[MakeEntryKey(entry)] = card;

                if (_pendingHighlightItemId is not null &&
                    string.Equals(entry.Item.Id, _pendingHighlightItemId, StringComparison.OrdinalIgnoreCase))
                {
                    pendingMatch = entry;
                }

                if (prevSelectedId is not null &&
                    string.Equals(entry.Item.Id, prevSelectedId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(entry.Feed.Id, prevSelectedFeed, StringComparison.OrdinalIgnoreCase))
                {
                    restoredSelection = entry;
                }
            }
        }

        if (pendingMatch is not null)
        {
            _pendingHighlightItemId = null;
            SelectEntry(pendingMatch);
        }
        else
        {
            SelectEntry(restoredSelection ?? _currentEntries.FirstOrDefault());
        }
    }

    private static string MakeEntryKey(MarketplaceCatalogEntry entry) => $"{entry.Feed.Id}::{entry.Item.Id}";

    private string BuildResultsHeaderText(int count)
    {
        var hint = Loc.T("marketplace.double_click_hint");
        if (IsGlobalSearchActive())
            return $"{Loc.Format("marketplace.results_global_search", count)} • {hint}";

        var scopeLabel = _activeScope switch
        {
            SidebarScope.Installed => Loc.T("marketplace.state_installed"),
            SidebarScope.UpdatesAvailable => Loc.T("marketplace.state_updates"),
            SidebarScope.Author when !string.IsNullOrWhiteSpace(_selectedAuthor) => _selectedAuthor!,
            _ => Loc.T("marketplace.cat_all")
        };

        return $"{Loc.Format("marketplace.results_scope_header", scopeLabel, count)} • {hint}";
    }

    private PanelContainer BuildItemCard(MarketplaceCatalogEntry entry)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var catColor = GetCategoryColor(entry.Category);

        var licenseText = string.IsNullOrWhiteSpace(entry.Item.License)
            ? Loc.T("marketplace.license_unspecified")
            : entry.Item.License.Trim();

        var catLabel = FormatCategorySingular(entry.Category);
        var subTag = string.IsNullOrWhiteSpace(entry.Item.Subcategory)
            ? string.Empty
            : $" ({entry.Item.Subcategory.Replace('_', ' ')})";
        var sizeText = MarketplaceVersionHelper.FormatBytes(entry.Item.SizeBytes);

        var tooltip = entry.State switch
        {
            MarketplaceItemState.NotInstalled => Loc.T("marketplace.double_click_install_tooltip"),
            MarketplaceItemState.UpdateAvailable => Loc.T("marketplace.double_click_update_tooltip"),
            _ when entry.Category == MarketplaceCategory.Scene &&
                   entry.Installed?.LocalPath.EndsWith(".mrender", StringComparison.OrdinalIgnoreCase) == true
                => Loc.T("marketplace.double_click_open_tooltip"),
            _ => Loc.T("marketplace.badge_installed")
        };

        var card = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel,
            MouseFilter = Control.MouseFilterEnum.Stop,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            TooltipText = tooltip
        };

        var innerMargin = new MarginContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        innerMargin.AddThemeConstantOverride("margin_left", 8);
        innerMargin.AddThemeConstantOverride("margin_right", 8);
        innerMargin.AddThemeConstantOverride("margin_top", 6);
        innerMargin.AddThemeConstantOverride("margin_bottom", 6);
        card.AddChild(innerMargin);

        var vbox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        vbox.AddThemeConstantOverride("separation", 3);
        innerMargin.AddChild(vbox);

        // Row 1: Item Name + Optional Deps Badge + Install/Update Badge
        var topRow = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        topRow.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(topRow);

        var titleLbl = new Label
        {
            Text = entry.Item.Name,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        topRow.AddChild(titleLbl);

        if (entry.Item.Nsfw)
        {
            var nsfwLbl = new Label
            {
                Text = $"[{Loc.T("marketplace.badge_nsfw")}]",
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            nsfwLbl.AddThemeFontSizeOverride("font_size", 11);
            WorkspaceThemeManager.SetLabelColor(nsfwLbl, palette.SeverityError);
            topRow.AddChild(nsfwLbl);
        }

        if (entry.Item.Dependencies is { Count: > 0 })
        {
            var depsLbl = new Label
            {
                Text = $"[{Loc.Format("marketplace.deps_badge", entry.Item.Dependencies.Count)}]",
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            depsLbl.AddThemeFontSizeOverride("font_size", 11);
            WorkspaceThemeManager.SetLabelColor(depsLbl, palette.SeverityWarning);
            topRow.AddChild(depsLbl);
        }

        if (entry.State is MarketplaceItemState.Installed or MarketplaceItemState.UpdateAvailable)
        {
            var badgeLbl = new Label
            {
                Text = entry.State == MarketplaceItemState.UpdateAvailable
                    ? $"[{Loc.T("marketplace.badge_update")}]"
                    : $"[{Loc.T("marketplace.badge_installed")}]",
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            badgeLbl.AddThemeFontSizeOverride("font_size", 11);
            WorkspaceThemeManager.SetLabelColor(
                badgeLbl,
                entry.State == MarketplaceItemState.UpdateAvailable ? palette.SeverityInfo : palette.SeveritySuccess);
            topRow.AddChild(badgeLbl);
        }

        // Row 2: Color-coded Category Name + Metadata
        var metaRow = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        metaRow.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(metaRow);

        var catLbl = new Label
        {
            Text = $"{catLabel}{subTag}",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        catLbl.AddThemeFontSizeOverride("font_size", 12);
        WorkspaceThemeManager.SetLabelColor(catLbl, catColor);
        metaRow.AddChild(catLbl);

        var metaLbl = new Label
        {
            Text = $"• v{entry.Item.Version} • {entry.Item.Author} • {licenseText} • {sizeText}",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        metaLbl.AddThemeFontSizeOverride("font_size", 12);
        metaRow.AddChild(metaLbl);

        card.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb)
            {
                SelectEntry(entry);
                if (mb.DoubleClick)
                    HandleItemDoubleClicked(entry);
                card.AcceptEvent();
            }
        };

        return card;
    }

    private void ApplyCardSelectionVisuals()
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var selectedKey = _selectedEntry is not null ? MakeEntryKey(_selectedEntry) : null;

        foreach (var (key, card) in _itemCardMap)
        {
            if (string.Equals(key, selectedKey, StringComparison.OrdinalIgnoreCase))
            {
                card.AddThemeStyleboxOverride(
                    "panel",
                    WorkspaceThemeManager.CreateFlatBox(palette.SelectionFill, palette.SelectionBorder, borderWidth: 1, cornerRadius: 6, padH: 0, padV: 0));
            }
            else
            {
                card.RemoveThemeStyleboxOverride("panel");
            }
        }
    }

    private void HandleItemDoubleClicked(MarketplaceCatalogEntry entry)
    {
        if (_isBusy)
            return;

        if (entry.State is MarketplaceItemState.NotInstalled or MarketplaceItemState.UpdateAvailable)
        {
            RequestInstallWithDependencyCheck(entry);
        }
        else if (entry.Category == MarketplaceCategory.Scene &&
                 entry.Installed is InstalledMarketplaceItemRecord rec &&
                 rec.LocalPath.EndsWith(".mrender", StringComparison.OrdinalIgnoreCase))
        {
            OpenSceneRequested?.Invoke(rec);
        }
    }

    private void SelectEntry(MarketplaceCatalogEntry? entry)
    {
        _selectedEntry = entry;
        _actionStatusLabel.Visible = false;
        ApplyCardSelectionVisuals();

        if (entry is null)
        {
            _detailTitleLabel.Text = Loc.T("marketplace.select_item_hint");
            _detailCategoryLabel.Visible = false;
            _detailMetaLabel.Text = string.Empty;
            _detailDescLabel.Text = string.Empty;
            _detailExtraLabel.Text = string.Empty;
            _installOrUpdateBtn.Disabled = true;
            _installOrUpdateBtn.Text = Loc.T("marketplace.install_btn");
            _openSceneBtn.Visible = false;
            _uninstallBtn.Visible = false;
            return;
        }

        var item = entry.Item;
        var licenseText = string.IsNullOrWhiteSpace(item.License)
            ? Loc.T("marketplace.license_unspecified")
            : item.License.Trim();

        var catDisplay = FormatCategorySingular(entry.Category);
        if (!string.IsNullOrWhiteSpace(item.Subcategory))
            catDisplay = $"{catDisplay} / {item.Subcategory.Replace('_', ' ')}";

        _detailTitleLabel.Text = item.Name;
        _detailCategoryLabel.Text = $"● {catDisplay}";
        _detailCategoryLabel.Visible = true;
        WorkspaceThemeManager.SetLabelColor(_detailCategoryLabel, GetCategoryColor(entry.Category));

        _detailMetaLabel.Text = Loc.Format(
            "marketplace.detail_meta",
            catDisplay,
            item.Version,
            string.IsNullOrWhiteSpace(item.Author) ? Loc.T("marketplace.author_unknown") : item.Author,
            licenseText);

        _detailDescLabel.Text = string.IsNullOrWhiteSpace(item.Description)
            ? Loc.T("marketplace.no_description")
            : item.Description;

        var extraLines = new List<string>
        {
            Loc.Format("marketplace.detail_feed", entry.Feed.Name),
            Loc.Format("marketplace.detail_format_size", item.Format, MarketplaceVersionHelper.FormatBytes(item.SizeBytes)),
            Loc.Format("marketplace.detail_sha256", item.Sha256.Length > 16 ? item.Sha256[..16] + "..." : item.Sha256)
        };

        if (entry.Installed is not null)
            extraLines.Add(Loc.Format("marketplace.detail_installed_version", entry.Installed.InstalledVersion));

        if (item.Nsfw)
        {
            var warnText = item.ContentWarnings is { Count: > 0 }
                ? Loc.Format("marketplace.detail_nsfw_warnings", string.Join(", ", item.ContentWarnings))
                : Loc.T("marketplace.detail_nsfw_marked");
            extraLines.Add(warnText);
        }

        if (item.Dependencies is { Count: > 0 })
        {
            var depPlan = _client.ResolveDependencies(entry, IncludeNsfwEnabled());
            var missingIds = new HashSet<string>(depPlan.MissingDependencies.Select(d => d.Item.Id), StringComparer.OrdinalIgnoreCase);
            var unresolvedIds = new HashSet<string>(depPlan.UnresolvedDependencyIds, StringComparer.OrdinalIgnoreCase);

            var depParts = new List<string>(item.Dependencies.Count);
            foreach (var depId in item.Dependencies)
            {
                var status = unresolvedIds.Contains(depId)
                    ? Loc.T("marketplace.deps_status_unresolved")
                    : missingIds.Contains(depId)
                        ? Loc.T("marketplace.deps_status_missing")
                        : Loc.T("marketplace.deps_status_installed");
                depParts.Add($"{depId} ({status})");
            }
            extraLines.Add(Loc.Format("marketplace.detail_dependencies", string.Join(", ", depParts)));
        }

        if (item.Tags is { Count: > 0 })
            extraLines.Add(Loc.Format("marketplace.detail_tags", string.Join(", ", item.Tags)));

        if (item.BodyTypes is { Count: > 0 })
            extraLines.Add(Loc.Format("marketplace.detail_body_types", string.Join(", ", item.BodyTypes)));

        _detailExtraLabel.Text = string.Join("\n", extraLines);

        _installOrUpdateBtn.Disabled = _isBusy || entry.State == MarketplaceItemState.Installed;
        _installOrUpdateBtn.Text = entry.State switch
        {
            MarketplaceItemState.UpdateAvailable => Loc.T("marketplace.update_btn"),
            MarketplaceItemState.Installed => Loc.T("marketplace.installed_btn"),
            _ => Loc.T("marketplace.install_btn")
        };

        var isInstalled = entry.Installed is not null;
        _uninstallBtn.Visible = isInstalled;
        _uninstallBtn.Disabled = _isBusy;

        _openSceneBtn.Visible = isInstalled &&
                                entry.Category == MarketplaceCategory.Scene &&
                                entry.Installed!.LocalPath.EndsWith(".mrender", StringComparison.OrdinalIgnoreCase);
        _openSceneBtn.Disabled = _isBusy;
    }

    private void RequestInstallWithDependencyCheck(MarketplaceCatalogEntry targetEntry)
    {
        if (_isBusy)
            return;

        var plan = _client.ResolveDependencies(targetEntry, IncludeNsfwEnabled());
        if (!plan.HasWarnings)
        {
            TriggerInstallBatch([targetEntry]);
            return;
        }

        ShowDependencyWarningDialog(plan);
    }

    private void ShowDependencyWarningDialog(MarketplaceDependencyPlan plan)
    {
        _pendingDepPlan = plan;
        _depsHeaderLabel.Text = Loc.Format("marketplace.deps_warning_header", plan.TargetEntry.Item.Name);

        foreach (var child in _depsListBox.GetChildren())
        {
            _depsListBox.RemoveChild(child);
            child.QueueFree();
        }

        foreach (var dep in plan.MissingDependencies)
        {
            var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 6);
            _depsListBox.AddChild(row);

            var catLbl = new Label { Text = $"[{FormatCategorySingular(dep.Category)}]" };
            catLbl.AddThemeFontSizeOverride("font_size", 12);
            WorkspaceThemeManager.SetLabelColor(catLbl, GetCategoryColor(dep.Category));
            row.AddChild(catLbl);

            var infoLbl = new Label
            {
                Text = $"{dep.Item.Name} (v{dep.Item.Version} • {dep.Item.Author} • {MarketplaceVersionHelper.FormatBytes(dep.Item.SizeBytes)})",
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            infoLbl.AddThemeFontSizeOverride("font_size", 12);
            row.AddChild(infoLbl);
        }

        if (plan.UnresolvedDependencyIds.Count > 0)
        {
            _depsUnresolvedLabel.Text = Loc.Format(
                "marketplace.deps_unresolved_warning",
                string.Join(", ", plan.UnresolvedDependencyIds));
            _depsUnresolvedLabel.Visible = true;
        }
        else
        {
            _depsUnresolvedLabel.Visible = false;
        }

        _depsInstallOnlyBtn.Text = Loc.T("marketplace.deps_install_only_btn");
        var totalCount = plan.MissingDependencies.Count + 1;
        var totalBytes = plan.TotalMissingBytes + Math.Max(0L, plan.TargetEntry.Item.SizeBytes);
        _depsInstallAllBtn.Text = Loc.Format(
            "marketplace.deps_install_all_summary",
            totalCount,
            MarketplaceVersionHelper.FormatBytes(totalBytes));
        _depsInstallAllBtn.Visible = plan.MissingDependencies.Count > 0;

        _depsDialog.PopupCentered();
        _depsDialog.GrabFocus();
    }

    private void TriggerInstallBatch(IReadOnlyList<MarketplaceCatalogEntry> batch)
    {
        if (_isBusy || batch.Count == 0)
            return;

        SetBusy(true);
        _downloadProgress.Visible = true;
        _downloadProgress.Value = 0;
        SetActionStatus(Loc.Format("marketplace.status_downloading", batch[0].Item.Name), isError: false);

        CancelActiveOperation();
        _activeCts = new CancellationTokenSource();
        var token = _activeCts.Token;

        var progress = new Progress<(int Index, int Total, string Name, double ItemProgress)>(p =>
        {
            Callable.From(() =>
            {
                if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
                    return;
                var overall = (p.Index + Math.Clamp(p.ItemProgress, 0.0, 1.0)) / Math.Max(1, p.Total);
                _downloadProgress.Value = Math.Clamp(overall * 100.0, 0.0, 100.0);
                if (p.Total > 1)
                    SetActionStatus(Loc.Format("marketplace.status_downloading_batch", p.Index + 1, p.Total, p.Name), isError: false);
            }).CallDeferred();
        });

        _ = Task.Run(async () =>
        {
            MarketplaceBatchInstallResult result;
            try
            {
                result = await _client.DownloadAndInstallBatchAsync(batch, progress, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                result = new MarketplaceBatchInstallResult
                {
                    Success = false,
                    FailedItemName = batch.Count > 0 ? batch[0].Item.Name : string.Empty,
                    ErrorMessage = "Cancelled."
                };
            }
            catch (Exception ex)
            {
                result = new MarketplaceBatchInstallResult
                {
                    Success = false,
                    FailedItemName = batch.Count > 0 ? batch[0].Item.Name : string.Empty,
                    ErrorMessage = ex.Message
                };
            }

            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(this) && IsInsideTree())
                    OnBatchInstallCompleted(batch, result);
            }).CallDeferred();
        });
    }

    private void OnBatchInstallCompleted(IReadOnlyList<MarketplaceCatalogEntry> batch, MarketplaceBatchInstallResult result)
    {
        SetBusy(false);
        _downloadProgress.Visible = false;

        foreach (var rec in result.InstalledRecords)
            ItemInstalled?.Invoke(rec);

        RefreshViewFromLocalState();

        if (!result.Success)
        {
            SetActionStatus(
                Loc.Format("marketplace.status_install_failed", $"{result.FailedItemName}: {result.ErrorMessage ?? "Unknown error"}"),
                isError: true);
            return;
        }

        if (batch.Count == 1)
        {
            SetActionStatus(Loc.Format("marketplace.status_installed", batch[0].Item.Name, batch[0].Item.Version), isError: false);
        }
        else
        {
            SetActionStatus(
                Loc.Format("marketplace.status_installed_batch", batch.Count, batch[^1].Item.Name),
                isError: false);
        }
    }

    private void UninstallSelected()
    {
        if (_isBusy || _selectedEntry is null)
            return;

        var entry = _selectedEntry;
        if (_client.Uninstall(entry.Feed.Id, entry.Item.Id, out var removed) && removed is not null)
        {
            ItemUninstalled?.Invoke(removed);
            RefreshViewFromLocalState();
            SetActionStatus(Loc.Format("marketplace.status_uninstalled", entry.Item.Name), isError: false);
        }
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        _refreshBtn.Disabled = busy;
        _manageFeedsBtn.Disabled = busy;
        _installOrUpdateBtn.Disabled = busy || _selectedEntry is null || _selectedEntry.State == MarketplaceItemState.Installed;
        _uninstallBtn.Disabled = busy;
        _openSceneBtn.Disabled = busy;
    }

    private void SetBanner(string message, bool isError)
    {
        _statusBannerLabel.Text = message;
        _statusBannerLabel.ThemeTypeVariation = isError
            ? WorkspaceThemeVariations.ErrorLabel
            : WorkspaceThemeVariations.SecondaryLabel;
        _statusBanner.Visible = !string.IsNullOrWhiteSpace(message);
    }

    private void SetActionStatus(string message, bool isError)
    {
        _actionStatusLabel.Text = message;
        _actionStatusLabel.ThemeTypeVariation = isError
            ? WorkspaceThemeVariations.ErrorLabel
            : WorkspaceThemeVariations.SecondaryLabel;
        _actionStatusLabel.Visible = !string.IsNullOrWhiteSpace(message);
    }

    private static string FormatCategoryPlural(MarketplaceCategory category) => category switch
    {
        MarketplaceCategory.Pack => Loc.T("marketplace.cat_packs"),
        MarketplaceCategory.Model => Loc.T("marketplace.cat_models"),
        MarketplaceCategory.Prop => Loc.T("marketplace.cat_props"),
        MarketplaceCategory.Animation => Loc.T("marketplace.cat_animations"),
        MarketplaceCategory.Scene => Loc.T("marketplace.cat_scenes"),
        MarketplaceCategory.Prefab => Loc.T("marketplace.cat_prefabs"),
        MarketplaceCategory.Shader => Loc.T("marketplace.cat_shaders"),
        MarketplaceCategory.Lut => Loc.T("marketplace.cat_luts"),
        MarketplaceCategory.Theme => Loc.T("marketplace.cat_themes"),
        MarketplaceCategory.Skybox => Loc.T("marketplace.cat_skyboxes"),
        MarketplaceCategory.Audio => Loc.T("marketplace.cat_audio"),
        _ => category.ToString()
    };

    private static string FormatCategorySingular(MarketplaceCategory category) => category switch
    {
        MarketplaceCategory.Pack => Loc.T("marketplace.cat_pack_singular"),
        MarketplaceCategory.Model => Loc.T("marketplace.cat_model_singular"),
        MarketplaceCategory.Prop => Loc.T("marketplace.cat_prop_singular"),
        MarketplaceCategory.Animation => Loc.T("marketplace.cat_animation_singular"),
        MarketplaceCategory.Scene => Loc.T("marketplace.cat_scene_singular"),
        MarketplaceCategory.Prefab => Loc.T("marketplace.cat_prefab_singular"),
        MarketplaceCategory.Shader => Loc.T("marketplace.cat_shader_singular"),
        MarketplaceCategory.Lut => Loc.T("marketplace.cat_lut_singular"),
        MarketplaceCategory.Theme => Loc.T("marketplace.cat_theme_singular"),
        MarketplaceCategory.Skybox => Loc.T("marketplace.cat_skybox_singular"),
        MarketplaceCategory.Audio => Loc.T("marketplace.cat_audio_singular"),
        _ => category.ToString()
    };

    private void CancelActiveOperation()
    {
        if (_activeCts is not null)
        {
            try { _activeCts.Cancel(); } catch (ObjectDisposedException) { }
            _activeCts.Dispose();
            _activeCts = null;
        }
    }
}
