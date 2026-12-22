using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.App.Plugins;
using ModularRender.Core.Plugins;
using ModularRender.Core.Settings;

namespace ModularRender.App.UI;

public sealed partial class AppSettingsOverlay
{
    public const int PluginsCategoryIndex = 4;

    private PluginManagerService? _pluginManager;
    private VBoxContainer _pluginsListHost = null!;
    private Label _pluginsSummaryLabel = null!;
    private Label _pluginsStatusLabel = null!;
    private PluginTrustReviewDialog? _pluginTrustDialog;
    private ConfirmationDialog? _pluginUninstallDialog;
    private string? _pendingUninstallPluginId;
    private readonly List<SettingItemEntry> _dynamicPluginSearchEntries = [];

    public void BindPluginManager(PluginManagerService pluginManager)
    {
        if (_pluginManager is not null)
            _pluginManager.PluginsChanged -= RefreshPluginsPage;

        _pluginManager = pluginManager ?? throw new ArgumentNullException(nameof(pluginManager));
        _pluginManager.PluginsChanged += RefreshPluginsPage;
        RefreshPluginsPage();
    }

    private Control BuildPluginsPage(VBoxContainer pagesHost)
    {
        var pluginsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        pluginsBox.AddThemeConstantOverride("separation", 10);
        pagesHost.AddChild(pluginsBox);

        var topRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        topRow.AddThemeConstantOverride("separation", 8);
        pluginsBox.AddChild(topRow);

        var header = MakeSectionHeader(Loc.T("settings.plugins_section"));
        header.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        topRow.AddChild(header);

        _pluginsSummaryLabel = new Label
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            VerticalAlignment = VerticalAlignment.Center
        };
        _pluginsSummaryLabel.AddThemeFontSizeOverride("font_size", 12);
        topRow.AddChild(_pluginsSummaryLabel);

        var trustBanner = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };
        var trustBannerLabel = new Label
        {
            Text = Loc.T("plugins.opt_in_banner"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        trustBannerLabel.AddThemeFontSizeOverride("font_size", 12);
        trustBanner.AddChild(trustBannerLabel);
        pluginsBox.AddChild(trustBanner);

        var actionsRow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        actionsRow.AddThemeConstantOverride("h_separation", 8);
        actionsRow.AddThemeConstantOverride("v_separation", 6);
        pluginsBox.AddChild(actionsRow);

        var installArchiveBtn = new Button
        {
            Text = Loc.T("plugins.install_archive_btn"),
            TooltipText = Loc.T("plugins.install_archive_tooltip")
        };
        installArchiveBtn.Pressed += BrowseAndInstallPluginArchive;
        actionsRow.AddChild(installArchiveBtn);

        var installFolderBtn = new Button
        {
            Text = Loc.T("plugins.install_folder_btn"),
            TooltipText = Loc.T("plugins.install_folder_tooltip")
        };
        installFolderBtn.Pressed += BrowseAndInstallPluginFolder;
        actionsRow.AddChild(installFolderBtn);

        var createSampleBtn = new Button
        {
            Text = Loc.T("plugins.create_sample_btn"),
            TooltipText = Loc.T("plugins.create_sample_tooltip")
        };
        createSampleBtn.Pressed += OnCreateSamplePluginPressed;
        actionsRow.AddChild(createSampleBtn);

        var openFolderBtn = new Button
        {
            Text = Loc.T("common.open_folder"),
            TooltipText = AppPaths.GetUserPluginsDirectory()
        };
        openFolderBtn.Pressed += () => OpenConfigFolder(_pluginManager?.PluginsDirectory ?? AppPaths.GetUserPluginsDirectory());
        actionsRow.AddChild(openFolderBtn);

        var reloadBtn = new Button
        {
            Text = Loc.T("plugins.reload_btn"),
            TooltipText = Loc.T("plugins.reload_tooltip")
        };
        reloadBtn.Pressed += () =>
        {
            _pluginManager?.ReloadPlugins(emitNotifications: false);
            SetPluginsStatus(Loc.T("plugins.status_reloaded"), isError: false);
            RefreshPluginsPage();
        };
        actionsRow.AddChild(reloadBtn);

        _pluginsStatusLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Visible = false
        };
        _pluginsStatusLabel.AddThemeFontSizeOverride("font_size", 12);
        pluginsBox.AddChild(_pluginsStatusLabel);

        _pluginsListHost = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _pluginsListHost.AddThemeConstantOverride("separation", 8);
        pluginsBox.AddChild(_pluginsListHost);

        // Register a baseline search entry so typing "plugin" always finds the Plugins tab even when empty.
        _settingEntries.Add(new SettingItemEntry(
            PluginsCategoryIndex,
            _categoryBaseNames[PluginsCategoryIndex],
            Loc.T("settings.plugins_section"),
            Loc.T("plugins.opt_in_banner"),
            "plugin plugins extensions addon trust security mrplugin dock window inspector actions",
            trustBanner));

        _pluginTrustDialog = new PluginTrustReviewDialog();
        _pluginTrustDialog.PluginTrusted += (pluginId, enableImmediately) =>
        {
            if (_pluginManager is null)
                return;

            var record = _pluginManager.TrustPlugin(pluginId, enableImmediately);
            if (record is not null)
            {
                SetPluginsStatus(
                    enableImmediately
                        ? Loc.Format("plugins.status_trusted_enabled", pluginId)
                        : Loc.Format("plugins.status_trusted_disabled", pluginId),
                    isError: false);
            }
            RefreshPluginsPage();
        };
        AddChild(_pluginTrustDialog);

        _pluginUninstallDialog = new ConfirmationDialog
        {
            Title = Loc.T("plugins.uninstall_confirm_title"),
            OkButtonText = Loc.T("plugins.uninstall_btn")
        };
        _pluginUninstallDialog.Confirmed += () =>
        {
            if (!string.IsNullOrWhiteSpace(_pendingUninstallPluginId) && _pluginManager is not null)
            {
                var id = _pendingUninstallPluginId;
                _pendingUninstallPluginId = null;
                if (_pluginManager.UninstallPlugin(id))
                    SetPluginsStatus(Loc.Format("plugins.status_uninstalled", id), isError: false);
                RefreshPluginsPage();
            }
        };
        AddChild(_pluginUninstallDialog);

        return pluginsBox;
    }

    private void RefreshPluginsPage()
    {
        if (_pluginsListHost is null)
            return;

        foreach (var entry in _dynamicPluginSearchEntries)
            _settingEntries.Remove(entry);
        _dynamicPluginSearchEntries.Clear();

        foreach (var child in _pluginsListHost.GetChildren())
        {
            _pluginsListHost.RemoveChild(child);
            child.QueueFree();
        }

        var plugins = _pluginManager?.DiscoveredPlugins ?? [];
        var enabledCount = plugins.Count(p => p.TrustState == PluginTrustState.TrustedEnabled);
        _pluginsSummaryLabel.Text = Loc.Format("plugins.summary_count", enabledCount, plugins.Count);

        if (plugins.Count == 0)
        {
            var emptyCard = new PanelContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
            };
            emptyCard.AddChild(new Label
            {
                Text = Loc.Format("plugins.empty_list", _pluginManager?.PluginsDirectory ?? AppPaths.GetUserPluginsDirectory()),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
            });
            _pluginsListHost.AddChild(emptyCard);
            return;
        }

        foreach (var plugin in plugins)
        {
            var card = BuildPluginCard(plugin);
            _pluginsListHost.AddChild(card);

            var searchEntry = new SettingItemEntry(
                PluginsCategoryIndex,
                _categoryBaseNames[PluginsCategoryIndex],
                plugin.Manifest?.Name ?? plugin.PluginId,
                plugin.Manifest?.Description ?? string.Empty,
                $"plugin {plugin.PluginId} {plugin.Manifest?.Author} {string.Join(' ', plugin.Manifest?.Capabilities ?? [])} {string.Join(' ', plugin.Manifest?.Tags ?? [])}",
                card);
            _dynamicPluginSearchEntries.Add(searchEntry);
            _settingEntries.Add(searchEntry);
        }

        if (!string.IsNullOrWhiteSpace(_searchEdit.Text))
            ApplySearchFilter();
    }

    private PanelContainer BuildPluginCard(DiscoveredPlugin plugin)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var manifest = plugin.Manifest;

        var card = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };

        var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vbox.AddThemeConstantOverride("separation", 6);
        card.AddChild(vbox);

        // Header row: Name + Version + Status Badge
        var topRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        topRow.AddThemeConstantOverride("separation", 8);
        vbox.AddChild(topRow);

        var titleLbl = new Label
        {
            Text = manifest is not null ? $"{manifest.Name}  v{manifest.Version}" : plugin.PluginId,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        titleLbl.AddThemeFontSizeOverride("font_size", 14);
        topRow.AddChild(titleLbl);

        var (statusText, statusColor) = plugin.TrustState switch
        {
            PluginTrustState.TrustedEnabled => (Loc.T("plugins.state_enabled"), palette.SeveritySuccess),
            PluginTrustState.TrustedDisabled => (Loc.T("plugins.state_trusted_disabled"), palette.TextSecondary),
            PluginTrustState.FingerprintChanged => (Loc.T("plugins.state_modified"), palette.SeverityWarning),
            PluginTrustState.InvalidManifest => (Loc.T("plugins.state_invalid"), palette.SeverityError),
            PluginTrustState.LoadError => (Loc.T("plugins.state_load_error"), palette.SeverityError),
            _ => (Loc.T("plugins.state_untrusted"), palette.SeverityWarning)
        };

        var statusBadge = new Label
        {
            Text = $"[{statusText}]"
        };
        WorkspaceThemeManager.SetLabelColor(statusBadge, statusColor);
        topRow.AddChild(statusBadge);

        if (!string.IsNullOrWhiteSpace(manifest?.Description))
        {
            vbox.AddChild(new Label
            {
                Text = manifest.Description,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
            });
        }

        var kindShort = manifest?.IsAssemblyPlugin == true
            ? Loc.T("plugins.badge_csharp")
            : Loc.T("plugins.badge_declarative");
        var capsSummary = manifest is { Capabilities.Count: > 0 }
            ? string.Join(", ", manifest.Capabilities)
            : Loc.T("plugins.capabilities_none");

        var metaLbl = new Label
        {
            Text = Loc.Format(
                "plugins.card_meta",
                plugin.PluginId,
                kindShort,
                plugin.Fingerprint.ShortFingerprint,
                capsSummary),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        metaLbl.AddThemeFontSizeOverride("font_size", 11);
        vbox.AddChild(metaLbl);

        if (plugin.ValidationErrors.Count > 0)
        {
            var errLbl = new Label
            {
                Text = string.Join("\n", plugin.ValidationErrors),
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            WorkspaceThemeManager.SetLabelColor(errLbl, palette.SeverityError);
            errLbl.AddThemeFontSizeOverride("font_size", 11);
            vbox.AddChild(errLbl);
        }
        else if (!string.IsNullOrWhiteSpace(plugin.RuntimeError))
        {
            var errLbl = new Label
            {
                Text = Loc.Format("plugins.runtime_error_prefix", plugin.RuntimeError),
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            WorkspaceThemeManager.SetLabelColor(errLbl, palette.SeverityError);
            errLbl.AddThemeFontSizeOverride("font_size", 11);
            vbox.AddChild(errLbl);
        }

        // Action buttons row
        var btnRow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        btnRow.AddThemeConstantOverride("h_separation", 8);
        btnRow.AddThemeConstantOverride("v_separation", 4);
        vbox.AddChild(btnRow);

        var captured = plugin;
        var needsReview = plugin.TrustState is PluginTrustState.Untrusted or PluginTrustState.FingerprintChanged;

        if (plugin.ValidationErrors.Count == 0 && manifest is not null)
        {
            var reviewBtn = new Button
            {
                Text = plugin.TrustState == PluginTrustState.FingerprintChanged
                    ? Loc.T("plugins.re_review_trust_btn")
                    : needsReview
                        ? Loc.T("plugins.review_trust_btn")
                        : Loc.T("plugins.inspect_trust_btn"),
                ThemeTypeVariation = needsReview ? WorkspaceThemeVariations.AccentButton : string.Empty
            };
            reviewBtn.Pressed += () => _pluginTrustDialog?.OpenForPlugin(captured);
            btnRow.AddChild(reviewBtn);

            var isTrustedCurrent = plugin.TrustState is PluginTrustState.TrustedEnabled or PluginTrustState.TrustedDisabled or PluginTrustState.LoadError;
            if (isTrustedCurrent)
            {
                var isEnabled = plugin.TrustRecord?.Enabled == true;
                var toggleBtn = new Button
                {
                    Text = isEnabled ? Loc.T("plugins.disable_btn") : Loc.T("plugins.enable_btn")
                };
                toggleBtn.Pressed += () =>
                {
                    if (_pluginManager?.SetPluginEnabled(captured.PluginId, !isEnabled) == true)
                    {
                        SetPluginsStatus(
                            !isEnabled
                                ? Loc.Format("plugins.status_enabled", captured.PluginId)
                                : Loc.Format("plugins.status_disabled", captured.PluginId),
                            isError: false);
                    }
                    RefreshPluginsPage();
                };
                btnRow.AddChild(toggleBtn);

                var revokeBtn = new Button
                {
                    Text = Loc.T("plugins.revoke_trust_btn")
                };
                revokeBtn.Pressed += () =>
                {
                    _pluginManager?.RevokePluginTrust(captured.PluginId);
                    SetPluginsStatus(Loc.Format("plugins.status_revoked", captured.PluginId), isError: false);
                    RefreshPluginsPage();
                };
                btnRow.AddChild(revokeBtn);
            }
        }

        var uninstallBtn = new Button
        {
            Text = Loc.T("plugins.uninstall_btn")
        };
        uninstallBtn.Pressed += () =>
        {
            _pendingUninstallPluginId = captured.PluginId;
            if (_pluginUninstallDialog is not null)
            {
                _pluginUninstallDialog.DialogText = Loc.Format(
                    "plugins.uninstall_confirm_body",
                    captured.Manifest?.Name ?? captured.PluginId);
                _pluginUninstallDialog.PopupCentered();
            }
        };
        btnRow.AddChild(uninstallBtn);

        return card;
    }

    private void BrowseAndInstallPluginArchive()
    {
        if (_isHeadless || _pluginManager is null)
            return;

        var dialog = new FileDialog
        {
            Title = Loc.T("plugins.install_archive_dialog_title"),
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = _store.Current.UseNativeFileDialogs
        };
        dialog.AddFilter("*.mrplugin,*.zip", Loc.T("plugins.archive_filter_label"));
        dialog.FileSelected += path =>
        {
            dialog.QueueFree();
            var result = _pluginManager.InstallFromPath(path);
            HandlePluginInstallResult(result);
        };
        dialog.Canceled += () => dialog.QueueFree();
        AddChild(dialog);
        dialog.PopupCenteredRatio(0.6f);
    }

    private void BrowseAndInstallPluginFolder()
    {
        if (_isHeadless || _pluginManager is null)
            return;

        var dialog = new FileDialog
        {
            Title = Loc.T("plugins.install_folder_dialog_title"),
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = _store.Current.UseNativeFileDialogs
        };
        dialog.DirSelected += dir =>
        {
            dialog.QueueFree();
            var result = _pluginManager.InstallFromPath(dir);
            HandlePluginInstallResult(result);
        };
        dialog.Canceled += () => dialog.QueueFree();
        AddChild(dialog);
        dialog.PopupCenteredRatio(0.6f);
    }

    private void OnCreateSamplePluginPressed()
    {
        if (_pluginManager is null)
            return;

        var result = _pluginManager.CreateSamplePlugin();
        HandlePluginInstallResult(result);
    }

    private void HandlePluginInstallResult(PluginInstallResult result)
    {
        RefreshPluginsPage();
        if (!result.Succeeded || result.Plugin is null)
        {
            SetPluginsStatus(string.Join("; ", result.Errors), isError: true);
            return;
        }

        SetPluginsStatus(
            Loc.Format("plugins.status_installed_untrusted", result.Plugin.Manifest?.Name ?? result.Plugin.PluginId),
            isError: false);
    }

    private void SetPluginsStatus(string message, bool isError)
    {
        if (_pluginsStatusLabel is null)
            return;

        var palette = WorkspaceThemeManager.CurrentPalette;
        _pluginsStatusLabel.Text = message;
        WorkspaceThemeManager.SetLabelColor(
            _pluginsStatusLabel,
            isError ? palette.SeverityError : palette.SeveritySuccess);
        _pluginsStatusLabel.Visible = !string.IsNullOrWhiteSpace(message);
    }
}
