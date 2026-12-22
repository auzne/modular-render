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
/// updating, and uninstalling optional community packs, models, scenes, and animations
/// across the official community feed and any user-configured third-party feeds.
/// </summary>
public sealed partial class CommunityMarketplaceDialog : Window
{
    private readonly MarketplaceCatalogClient _client;

    private readonly LineEdit _searchEdit;
    private readonly OptionButton _categoryOption;
    private readonly OptionButton _feedOption;
    private readonly OptionButton _stateOption;
    private readonly Button _refreshBtn;
    private readonly Button _manageFeedsBtn;

    private readonly PanelContainer _statusBanner;
    private readonly Label _statusBannerLabel;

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
        Size = new Vector2I(980, 640);
        MinSize = new Vector2I(740, 480);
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

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        rootVBox.AddThemeConstantOverride("separation", 10);
        margin.AddChild(rootVBox);

        // 1. Top Toolbar: Search + Filters + Refresh + Manage Feeds
        var toolbar = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        toolbar.AddThemeConstantOverride("separation", 8);
        rootVBox.AddChild(toolbar);

        _searchEdit = new LineEdit
        {
            PlaceholderText = Loc.T("marketplace.search_placeholder"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _searchEdit.TextChanged += _ => RebuildCatalogList();
        toolbar.AddChild(_searchEdit);

        _categoryOption = new OptionButton { CustomMinimumSize = new Vector2(125, 0) };
        _categoryOption.AddItem(Loc.T("marketplace.cat_all"), 0);
        _categoryOption.AddItem(Loc.T("marketplace.cat_packs"), 1);
        _categoryOption.AddItem(Loc.T("marketplace.cat_models"), 2);
        _categoryOption.AddItem(Loc.T("marketplace.cat_scenes"), 3);
        _categoryOption.AddItem(Loc.T("marketplace.cat_animations"), 4);
        _categoryOption.ItemSelected += _ => RebuildCatalogList();
        toolbar.AddChild(_categoryOption);

        _feedOption = new OptionButton
        {
            CustomMinimumSize = new Vector2(150, 0),
            ClipText = true,
            FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        _feedOption.ItemSelected += _ => RebuildCatalogList();
        toolbar.AddChild(_feedOption);

        _stateOption = new OptionButton { CustomMinimumSize = new Vector2(125, 0) };
        _stateOption.AddItem(Loc.T("marketplace.state_all"), 0);
        _stateOption.AddItem(Loc.T("marketplace.state_installed"), 1);
        _stateOption.AddItem(Loc.T("marketplace.state_updates"), 2);
        _stateOption.ItemSelected += _ => RebuildCatalogList();
        toolbar.AddChild(_stateOption);

        _refreshBtn = new Button
        {
            Text = Loc.T("marketplace.refresh_btn"),
            TooltipText = Loc.T("marketplace.refresh_tooltip")
        };
        _refreshBtn.Pressed += TriggerRefreshFeeds;
        toolbar.AddChild(_refreshBtn);

        _manageFeedsBtn = new Button
        {
            Text = Loc.T("marketplace.manage_feeds_btn"),
            TooltipText = Loc.T("marketplace.manage_feeds_tooltip")
        };
        _manageFeedsBtn.Pressed += () => ManageFeedsRequested?.Invoke();
        toolbar.AddChild(_manageFeedsBtn);

        // 2. Non-blocking Status / Offline Banner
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
        rootVBox.AddChild(_statusBanner);

        // 3. Main Split: Catalog List (left) + Selected Asset Details (right)
        var split = new HSplitContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SplitOffsets = [520]
        };
        rootVBox.AddChild(split);

        var leftCol = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(360, 0)
        };
        leftCol.AddThemeConstantOverride("separation", 6);
        split.AddChild(leftCol);

        _resultsCountLabel = new Label
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        _resultsCountLabel.AddThemeFontSizeOverride("font_size", 12);
        leftCol.AddChild(_resultsCountLabel);

        var listScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        leftCol.AddChild(listScroll);

        _listBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _listBox.AddThemeConstantOverride("separation", 6);
        listScroll.AddChild(_listBox);

        var detailPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(300, 0),
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };
        split.AddChild(detailPanel);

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
        _installOrUpdateBtn.Pressed += TriggerInstallSelected;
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
        RebuildCatalogList();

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

    private void RebuildFeedFilterOptions()
    {
        var previousSelection = _feedOption.Selected >= 0 && _feedOption.Selected < _feedFilterIds.Count
            ? _feedFilterIds[_feedOption.Selected]
            : null;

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

        RebuildCatalogList();
    }

    private void RebuildCatalogList()
    {
        var query = new MarketplaceSearchQuery
        {
            Text = _searchEdit.Text,
            Category = _categoryOption.Selected switch
            {
                1 => MarketplaceCategory.Pack,
                2 => MarketplaceCategory.Model,
                3 => MarketplaceCategory.Scene,
                4 => MarketplaceCategory.Animation,
                _ => null
            },
            FeedId = _feedOption.Selected >= 0 && _feedOption.Selected < _feedFilterIds.Count
                ? _feedFilterIds[_feedOption.Selected]
                : null,
            StateFilter = _stateOption.Selected switch
            {
                1 => MarketplaceItemState.Installed,
                2 => MarketplaceItemState.UpdateAvailable,
                _ => null
            }
        };

        var prevSelectedId = _selectedEntry?.Item.Id;
        var prevSelectedFeed = _selectedEntry?.Feed.Id;

        _currentEntries = _client.Search(query);
        _resultsCountLabel.Text = Loc.Format("marketplace.items_count", _currentEntries.Count);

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

        var catLabel = FormatCategory(entry.Category);
        var sizeText = MarketplaceVersionHelper.FormatBytes(entry.Item.SizeBytes);

        var btn = new Button
        {
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = false,
            Text = $"{entry.Item.Name}{stateTag}\n{catLabel} • v{entry.Item.Version} • {entry.Item.Author} • {licenseText} • {sizeText}"
        };
        btn.Pressed += () => SelectEntry(entry);
        return btn;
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

        _detailTitleLabel.Text = item.Name;
        _detailMetaLabel.Text = Loc.Format(
            "marketplace.detail_meta",
            FormatCategory(entry.Category),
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

    private void TriggerInstallSelected()
    {
        if (_isBusy || _selectedEntry is null)
            return;

        var targetEntry = _selectedEntry;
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
        RebuildCatalogList();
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
            RebuildCatalogList();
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

    private static string FormatCategory(MarketplaceCategory category) => category switch
    {
        MarketplaceCategory.Pack => Loc.T("marketplace.cat_pack_singular"),
        MarketplaceCategory.Model => Loc.T("marketplace.cat_model_singular"),
        MarketplaceCategory.Scene => Loc.T("marketplace.cat_scene_singular"),
        MarketplaceCategory.Animation => Loc.T("marketplace.cat_animation_singular"),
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
