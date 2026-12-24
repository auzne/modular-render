using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Marketplace;
using ModularRender.Core.Settings;

namespace ModularRender.App.UI;

public sealed partial class AppSettingsOverlay
{
    public const int CommunityCategoryIndex = 5;

    private MarketplaceCatalogClient? _marketplaceClient;
    private Action? _openCommunityMarketplaceAction;
    private Action? _communityFeedsChangedAction;

    private VBoxContainer _communityFeedsHost = null!;
    private Label _communitySummaryLabel = null!;
    private Label _communityStatusLabel = null!;
    private LineEdit _newFeedNameEdit = null!;
    private LineEdit _newFeedUrlEdit = null!;
    private CheckBox _showNsfwCommunityCheck = null!;
    private readonly List<SettingItemEntry> _dynamicCommunitySearchEntries = [];

    public void BindMarketplace(
        MarketplaceCatalogClient client,
        Action openMarketplace,
        Action? onFeedsChanged = null)
    {
        _marketplaceClient = client ?? throw new ArgumentNullException(nameof(client));
        _openCommunityMarketplaceAction = openMarketplace;
        _communityFeedsChangedAction = onFeedsChanged;
        RefreshCommunityPage();
    }

    private Control BuildCommunityPage(VBoxContainer pagesHost)
    {
        var communityBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        communityBox.AddThemeConstantOverride("separation", 10);
        pagesHost.AddChild(communityBox);

        var topRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        topRow.AddThemeConstantOverride("separation", 8);
        communityBox.AddChild(topRow);

        var header = MakeSectionHeader(Loc.T("settings.community_section"));
        header.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        topRow.AddChild(header);

        _communitySummaryLabel = new Label
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            VerticalAlignment = VerticalAlignment.Center
        };
        _communitySummaryLabel.AddThemeFontSizeOverride("font_size", 12);
        topRow.AddChild(_communitySummaryLabel);

        var banner = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };
        var bannerLabel = new Label
        {
            Text = Loc.T("settings.community_banner"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        bannerLabel.AddThemeFontSizeOverride("font_size", 12);
        banner.AddChild(bannerLabel);
        communityBox.AddChild(banner);

        var actionsRow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        actionsRow.AddThemeConstantOverride("h_separation", 8);
        actionsRow.AddThemeConstantOverride("v_separation", 6);
        communityBox.AddChild(actionsRow);

        var openMarketplaceBtn = new Button
        {
            Text = Loc.T("settings.community_open_marketplace_btn"),
            TooltipText = Loc.T("settings.community_open_marketplace_tooltip")
        };
        openMarketplaceBtn.Pressed += () =>
        {
            Hide();
            _openCommunityMarketplaceAction?.Invoke();
        };
        actionsRow.AddChild(openMarketplaceBtn);

        var openAssetsBtn = new Button
        {
            Text = Loc.T("settings.community_open_assets_btn"),
            TooltipText = AppPaths.GetCommunityAssetsDirectory()
        };
        openAssetsBtn.Pressed += () => OpenConfigFolder(_marketplaceClient?.AssetsDirectory ?? AppPaths.GetCommunityAssetsDirectory());
        actionsRow.AddChild(openAssetsBtn);

        var openCacheBtn = new Button
        {
            Text = Loc.T("settings.community_open_cache_btn"),
            TooltipText = AppPaths.GetMarketplaceCacheDirectory()
        };
        openCacheBtn.Pressed += () => OpenConfigFolder(_marketplaceClient?.CacheDirectory ?? AppPaths.GetMarketplaceCacheDirectory());
        actionsRow.AddChild(openCacheBtn);

        var clearCacheBtn = new Button
        {
            Text = Loc.T("settings.community_clear_cache_btn"),
            TooltipText = Loc.T("settings.community_clear_cache_tooltip")
        };
        clearCacheBtn.Pressed += () =>
        {
            _marketplaceClient?.ClearCache();
            SetCommunityStatus(Loc.T("settings.community_status_cache_cleared"), isError: false);
        };
        actionsRow.AddChild(clearCacheBtn);

        // NSFW / Adult content visibility toggle (disabled by default)
        _showNsfwCommunityCheck = new CheckBox
        {
            Text = Loc.T("settings.community_show_nsfw_toggle"),
            ButtonPressed = false
        };
        _showNsfwCommunityCheck.Toggled += _ =>
        {
            if (_suppressUiEvents)
                return;
            CommitFromUi();
            _communityFeedsChangedAction?.Invoke();
        };
        AddSettingRow(
            communityBox,
            categoryIndex: CommunityCategoryIndex,
            Loc.T("settings.community_show_nsfw_label"),
            Loc.T("settings.community_show_nsfw_desc"),
            _showNsfwCommunityCheck,
            "community marketplace nsfw adult 18+ filter mature content");

        // Add Custom Feed form
        var addCard = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };
        var addBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        addBox.AddThemeConstantOverride("separation", 6);
        addCard.AddChild(addBox);

        var addHeader = new Label { Text = Loc.T("settings.community_add_feed_header") };
        addHeader.AddThemeFontSizeOverride("font_size", 13);
        addBox.AddChild(addHeader);

        var addRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        addRow.AddThemeConstantOverride("separation", 6);
        addBox.AddChild(addRow);

        _newFeedNameEdit = new LineEdit
        {
            PlaceholderText = Loc.T("settings.community_feed_name_placeholder"),
            CustomMinimumSize = new Vector2(160, 0)
        };
        addRow.AddChild(_newFeedNameEdit);

        _newFeedUrlEdit = new LineEdit
        {
            PlaceholderText = Loc.T("settings.community_feed_url_placeholder"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        addRow.AddChild(_newFeedUrlEdit);

        var addFeedBtn = new Button { Text = Loc.T("settings.community_add_feed_btn") };
        addFeedBtn.Pressed += OnAddCustomFeedPressed;
        addRow.AddChild(addFeedBtn);

        communityBox.AddChild(addCard);

        _communityStatusLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Visible = false
        };
        _communityStatusLabel.AddThemeFontSizeOverride("font_size", 12);
        communityBox.AddChild(_communityStatusLabel);

        _communityFeedsHost = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _communityFeedsHost.AddThemeConstantOverride("separation", 8);
        communityBox.AddChild(_communityFeedsHost);

        _settingEntries.Add(new SettingItemEntry(
            CommunityCategoryIndex,
            _categoryBaseNames[CommunityCategoryIndex],
            Loc.T("settings.community_section"),
            Loc.T("settings.community_banner"),
            "community marketplace repository feeds packs models scenes animations download cache url",
            banner));

        return communityBox;
    }

    private void OnAddCustomFeedPressed()
    {
        if (_marketplaceClient is null)
            return;

        if (!_marketplaceClient.FeedStore.TryAddCustomFeed(_newFeedNameEdit.Text, _newFeedUrlEdit.Text, out var added, out var error) ||
            added is null)
        {
            SetCommunityStatus(error ?? Loc.T("settings.community_status_add_failed"), isError: true);
            return;
        }

        _newFeedNameEdit.Text = string.Empty;
        _newFeedUrlEdit.Text = string.Empty;
        SetCommunityStatus(Loc.Format("settings.community_status_feed_added", added.Name), isError: false);
        RefreshCommunityPage();
        _communityFeedsChangedAction?.Invoke();
    }

    private void RefreshCommunityPage()
    {
        if (_communityFeedsHost is null)
            return;

        foreach (var entry in _dynamicCommunitySearchEntries)
            _settingEntries.Remove(entry);
        _dynamicCommunitySearchEntries.Clear();

        foreach (var child in _communityFeedsHost.GetChildren())
        {
            _communityFeedsHost.RemoveChild(child);
            child.QueueFree();
        }

        var feeds = _marketplaceClient?.FeedStore.Feeds ?? [];
        var enabledCount = feeds.Count(f => f.Enabled);
        var installedCount = _marketplaceClient?.InstalledStore.Entries.Count ?? 0;
        _communitySummaryLabel.Text = Loc.Format("settings.community_summary", enabledCount, feeds.Count, installedCount);

        foreach (var feed in feeds)
        {
            var card = BuildCommunityFeedCard(feed);
            _communityFeedsHost.AddChild(card);

            var searchEntry = new SettingItemEntry(
                CommunityCategoryIndex,
                _categoryBaseNames[CommunityCategoryIndex],
                feed.Name,
                feed.IndexUrl,
                $"community feed {feed.Id} {feed.Name} {feed.IndexUrl}",
                card);
            _dynamicCommunitySearchEntries.Add(searchEntry);
            _settingEntries.Add(searchEntry);
        }

        if (!string.IsNullOrWhiteSpace(_searchEdit.Text))
            ApplySearchFilter();
    }

    private PanelContainer BuildCommunityFeedCard(MarketplaceFeedConfig feed)
    {
        var card = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };

        var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vbox.AddThemeConstantOverride("separation", 4);
        card.AddChild(vbox);

        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 8);
        vbox.AddChild(row);

        var titleText = feed.IsOfficial
            ? $"{feed.Name} [{Loc.T("settings.community_official_badge")}]"
            : feed.Name;
        var titleLbl = new Label
        {
            Text = titleText,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        titleLbl.AddThemeFontSizeOverride("font_size", 13);
        row.AddChild(titleLbl);

        var enabledCheck = new CheckButton
        {
            Text = Loc.T("settings.community_enabled_toggle"),
            ButtonPressed = feed.Enabled
        };
        enabledCheck.Toggled += pressed =>
        {
            if (_marketplaceClient?.FeedStore.SetEnabled(feed.Id, pressed) == true)
            {
                RefreshCommunityPage();
                _communityFeedsChangedAction?.Invoke();
            }
        };
        row.AddChild(enabledCheck);

        if (!feed.IsOfficial)
        {
            var removeBtn = new Button { Text = Loc.T("settings.community_remove_feed_btn") };
            removeBtn.Pressed += () =>
            {
                if (_marketplaceClient?.FeedStore.Remove(feed.Id) == true)
                {
                    SetCommunityStatus(Loc.Format("settings.community_status_feed_removed", feed.Name), isError: false);
                    RefreshCommunityPage();
                    _communityFeedsChangedAction?.Invoke();
                }
            };
            row.AddChild(removeBtn);
        }

        var urlLbl = new Label
        {
            Text = feed.IndexUrl,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        urlLbl.AddThemeFontSizeOverride("font_size", 11);
        vbox.AddChild(urlLbl);

        return card;
    }

    private void SetCommunityStatus(string message, bool isError)
    {
        _communityStatusLabel.Text = message;
        _communityStatusLabel.ThemeTypeVariation = isError
            ? WorkspaceThemeVariations.ErrorLabel
            : WorkspaceThemeVariations.SecondaryLabel;
        _communityStatusLabel.Visible = !string.IsNullOrWhiteSpace(message);
    }
}
