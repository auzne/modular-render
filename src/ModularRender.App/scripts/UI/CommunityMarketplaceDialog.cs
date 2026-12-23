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
///   Refresh/Manage Feeds, and dynamic horizontal category filter tabs.
/// - Right Main (Blue + Details): Scrollable asset list with double-click install/update
///   paired with the selected item's detail &amp; action pane.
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

    // Right top: Global search + Feed/Actions + Category pills (Green)
    private readonly LineEdit _globalSearchEdit;
    private readonly OptionButton _feedOption;
    private readonly Button _refreshBtn;
    private readonly Button _manageFeedsBtn;
    private readonly HFlowContainer _categoryBar;

    private readonly PanelContainer _statusBanner;
    private readonly Label _statusBannerLabel;

    // Right main: Asset list (Blue) + Details pane
    private readonly Label _resultsCountLabel;
    private readonly VBoxContainer _listBox;

    private readonly Label _detailTitleLabel;
    private readonly Label _detailMetaLabel;
    private readonly Label _detailDescLabel;
    private readonly Label _detailExtraLabel;
    private readonly ProgressBar _downloadProgress;
    private readonly Label _actionStatusLabel;
    private readonly Button _installOrUpdateBtn;
    private readonly Button _openSceneBtn;
    private readonly Button _uninstallBtn;

    private readonly List<string?> _feedFilterIds = [];
    private SidebarScope _activeScope = SidebarScope.AllAuthors;
    private string? _selectedAuthor;
    private MarketplaceCategory? _selectedCategory;

    private IReadOnlyList<MarketplaceCatalogEntry> _currentEntries = [];
    private MarketplaceCatalogEntry? _selectedEntry;
    private bool _hasRefreshedOnce;
    private bool _isBusy;
    private CancellationTokenSource? _activeCts;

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
        detailVBox.AddThemeConstantOverride("separation", 8);
        detailMargin.AddChild(detailVBox);

        _detailTitleLabel = new Label
        {
            Text = Loc.T("marketplace.select_item_hint"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _detailTitleLabel.AddThemeFontSizeOverride("font_size", 16);
        detailVBox.AddChild(_detailTitleLabel);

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
                TriggerInstallEntry(_selectedEntry);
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

        RebuildFeedFilterOptions();
    }

    public void OpenMarketplace()
    {
        RebuildFeedFilterOptions();
        _client.LoadCachedFeeds();
        RefreshViewFromLocalState();

        PopupCentered();
        GrabFocus();

        if (!_hasRefreshedOnce)
            TriggerRefreshFeeds();
    }

    public void NotifyFeedsChanged()
    {
        RebuildFeedFilterOptions();
        if (Visible)
            TriggerRefreshFeeds();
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

        // Global search always searches across ALL users (overriding single-author scope).
        if (!string.IsNullOrEmpty(globalText))
        {
            return new MarketplaceSearchQuery
            {
                Text = globalText,
                FeedId = feedId,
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
                StateFilter = MarketplaceItemState.Installed
            },
            SidebarScope.UpdatesAvailable => new MarketplaceSearchQuery
            {
                FeedId = feedId,
                StateFilter = MarketplaceItemState.UpdateAvailable
            },
            SidebarScope.Author when !string.IsNullOrWhiteSpace(_selectedAuthor) => new MarketplaceSearchQuery
            {
                FeedId = feedId,
                Author = _selectedAuthor
            },
            _ => new MarketplaceSearchQuery
            {
                FeedId = feedId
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
        var allFeedItems = _client.Search(new MarketplaceSearchQuery { FeedId = feedId });
        var totalCount = allFeedItems.Count;
        var installedCount = allFeedItems.Count(e => e.Installed is not null);
        var updatesCount = allFeedItems.Count(e => e.State == MarketplaceItemState.UpdateAvailable);

        // Pinned scopes at the top of the Red vertical sidebar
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

        // Authors filtered ONLY by the Orange author search bar
        var authors = _client.GetAuthors(feedId, _authorSearchEdit.Text);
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

        // Selecting a specific author clears global search so that author's catalog is shown immediately.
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

        // If previously selected category has 0 items in the newly chosen author/scope, reset to All.
        if (_selectedCategory is MarketplaceCategory activeCat &&
            (!counts.TryGetValue(activeCat, out var activeCount) || activeCount == 0))
        {
            _selectedCategory = null;
        }

        AddCategoryPill(
            $"{Loc.T("marketplace.cat_all")} ({totalForScope})",
            category: null);

        // Hide 0-count categories so the Green bar stays clean and focused.
        foreach (var cat in CategoryDisplayOrder)
        {
            if (!counts.TryGetValue(cat, out var count) || count <= 0)
                continue;

            AddCategoryPill($"{FormatCategoryPlural(cat)} ({count})", cat);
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

        foreach (var child in _listBox.GetChildren())
        {
            _listBox.RemoveChild(child);
            child.QueueFree();
        }

        MarketplaceCatalogEntry? restoredSelection = null;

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
                var card = BuildItemRow(entry);
                _listBox.AddChild(card);

                if (prevSelectedId is not null &&
                    string.Equals(entry.Item.Id, prevSelectedId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(entry.Feed.Id, prevSelectedFeed, StringComparison.OrdinalIgnoreCase))
                {
                    restoredSelection = entry;
                }
            }
        }

        SelectEntry(restoredSelection ?? _currentEntries.FirstOrDefault());
    }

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

    private Button BuildItemRow(MarketplaceCatalogEntry entry)
    {
        var stateTag = entry.State switch
        {
            MarketplaceItemState.Installed => $" [{Loc.T("marketplace.badge_installed")}]",
            MarketplaceItemState.UpdateAvailable => $" [{Loc.T("marketplace.badge_update")}]",
            _ => string.Empty
        };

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

        var btn = new Button
        {
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = false,
            TooltipText = tooltip,
            Text = $"{entry.Item.Name}{stateTag}\n{catLabel}{subTag} • v{entry.Item.Version} • {entry.Item.Author} • {licenseText} • {sizeText}"
        };

        btn.Pressed += () => SelectEntry(entry);
        btn.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, DoubleClick: true })
            {
                SelectEntry(entry);
                HandleItemDoubleClicked(entry);
                btn.AcceptEvent();
            }
        };
        return btn;
    }

    private void HandleItemDoubleClicked(MarketplaceCatalogEntry entry)
    {
        if (_isBusy)
            return;

        if (entry.State is MarketplaceItemState.NotInstalled or MarketplaceItemState.UpdateAvailable)
        {
            TriggerInstallEntry(entry);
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

        if (entry is null)
        {
            _detailTitleLabel.Text = Loc.T("marketplace.select_item_hint");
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

    private void TriggerInstallEntry(MarketplaceCatalogEntry targetEntry)
    {
        if (_isBusy)
            return;

        SetBusy(true);
        _downloadProgress.Visible = true;
        _downloadProgress.Value = 0;
        SetActionStatus(Loc.Format("marketplace.status_downloading", targetEntry.Item.Name), isError: false);

        CancelActiveOperation();
        _activeCts = new CancellationTokenSource();
        var token = _activeCts.Token;

        var progress = new Progress<double>(pct =>
        {
            Callable.From(() => _downloadProgress.Value = Math.Clamp(pct * 100.0, 0.0, 100.0)).CallDeferred();
        });

        _ = Task.Run(async () =>
        {
            var result = await _client.DownloadAndInstallAsync(targetEntry, progress, token).ConfigureAwait(false);
            Callable.From(() => OnInstallCompleted(targetEntry, result)).CallDeferred();
        });
    }

    private void OnInstallCompleted(MarketplaceCatalogEntry entry, MarketplaceInstallResult result)
    {
        SetBusy(false);
        _downloadProgress.Visible = false;

        if (!result.Success || result.Record is null)
        {
            SetActionStatus(Loc.Format("marketplace.status_install_failed", result.ErrorMessage ?? "Unknown error"), isError: true);
            return;
        }

        ItemInstalled?.Invoke(result.Record);
        RefreshViewFromLocalState();
        SetActionStatus(Loc.Format("marketplace.status_installed", entry.Item.Name, entry.Item.Version), isError: false);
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
