using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using ModularRender.Core.Plugins;

namespace ModularRender.App.UI;

/// <summary>
/// Explicit opt-in trust review window displaying a plugin's metadata, declared capabilities + risk badges,
/// complete SHA-256 bundle digest, and every file inside the plugin directory before the user decides to trust it.
/// </summary>
public sealed partial class PluginTrustReviewDialog : Window
{
    private readonly PanelContainer _rootPanel;
    private readonly Label _headerTitle;
    private readonly Label _headerSubtitle;
    private readonly PanelContainer _warningBanner;
    private readonly Label _warningLabel;
    private readonly Label _metaLabel;
    private readonly VBoxContainer _capabilitiesBox;
    private readonly LineEdit _shaEdit;
    private readonly Label _previousShaLabel;
    private readonly TextEdit _filesListEdit;
    private readonly Button _cancelBtn;
    private readonly Button _trustOnlyBtn;
    private readonly Button _trustEnableBtn;

    private DiscoveredPlugin? _currentPlugin;

    public PluginTrustReviewDialog()
    {
        Title = Loc.T("plugins.review_title");
        Size = new Vector2I(680, 620);
        MinSize = new Vector2I(520, 440);
        Exclusive = true;
        Transient = true;
        Visible = false;
        CloseRequested += Hide;
        DialogEscapeHelper.Attach(this);

        _rootPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _rootPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_rootPanel);

        var margin = new MarginContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        margin.AddThemeConstantOverride("margin_left", 18);
        margin.AddThemeConstantOverride("margin_right", 18);
        margin.AddThemeConstantOverride("margin_top", 16);
        margin.AddThemeConstantOverride("margin_bottom", 16);
        _rootPanel.AddChild(margin);

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        rootVBox.AddThemeConstantOverride("separation", 10);
        margin.AddChild(rootVBox);

        _headerTitle = new Label
        {
            Text = Loc.T("plugins.review_title")
        };
        _headerTitle.AddThemeFontSizeOverride("font_size", 20);
        rootVBox.AddChild(_headerTitle);

        _headerSubtitle = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        rootVBox.AddChild(_headerSubtitle);

        _warningBanner = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };
        _warningLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _warningBanner.AddChild(_warningLabel);
        rootVBox.AddChild(_warningBanner);

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        rootVBox.AddChild(scroll);

        var content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(content);

        _metaLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        content.AddChild(_metaLabel);

        content.AddChild(new HSeparator());

        var capHeader = new Label
        {
            Text = Loc.T("plugins.review_capabilities_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
        };
        content.AddChild(capHeader);

        _capabilitiesBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _capabilitiesBox.AddThemeConstantOverride("separation", 4);
        content.AddChild(_capabilitiesBox);

        content.AddChild(new HSeparator());

        var shaHeader = new Label
        {
            Text = Loc.T("plugins.review_fingerprint_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
        };
        content.AddChild(shaHeader);

        _shaEdit = new LineEdit
        {
            Editable = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        content.AddChild(_shaEdit);

        _previousShaLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Visible = false
        };
        _previousShaLabel.AddThemeFontSizeOverride("font_size", 11);
        content.AddChild(_previousShaLabel);

        var filesHeader = new Label
        {
            Text = Loc.T("plugins.review_files_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
        };
        content.AddChild(filesHeader);

        _filesListEdit = new TextEdit
        {
            Editable = false,
            CustomMinimumSize = new Vector2(0, 140),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        content.AddChild(_filesListEdit);

        rootVBox.AddChild(new HSeparator());

        var footer = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        footer.AddThemeConstantOverride("separation", 8);
        rootVBox.AddChild(footer);

        footer.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _cancelBtn = new Button { Text = Loc.T("common.cancel") };
        _cancelBtn.Pressed += Hide;
        footer.AddChild(_cancelBtn);

        _trustOnlyBtn = new Button { Text = Loc.T("plugins.review_trust_only_btn") };
        _trustOnlyBtn.Pressed += () => ConfirmTrust(enableImmediately: false);
        footer.AddChild(_trustOnlyBtn);

        _trustEnableBtn = new Button
        {
            Text = Loc.T("plugins.review_trust_enable_btn"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentButton
        };
        _trustEnableBtn.Pressed += () => ConfirmTrust(enableImmediately: true);
        footer.AddChild(_trustEnableBtn);
    }

    public event Action<string, bool>? PluginTrusted;

    public override void _EnterTree()
    {
        WorkspaceThemeManager.ThemeChanged += OnThemeChanged;
        ApplyTheme();
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(WorkspaceThemePalette _) => ApplyTheme();

    private void ApplyTheme()
    {
        Theme = WorkspaceThemeManager.CurrentTheme;
        if (_currentPlugin is not null)
            Populate(_currentPlugin);
    }

    public void OpenForPlugin(DiscoveredPlugin plugin)
    {
        _currentPlugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
        Theme = WorkspaceThemeManager.CurrentTheme;
        Populate(plugin);
        PopupCentered();
    }

    private void Populate(DiscoveredPlugin plugin)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var manifest = plugin.Manifest;

        _headerTitle.Text = manifest is not null
            ? Loc.Format("plugins.review_heading", manifest.Name, manifest.Version)
            : plugin.PluginId;
        _headerSubtitle.Text = manifest?.Description ?? string.Empty;

        var isModified = plugin.TrustState == PluginTrustState.FingerprintChanged;
        var isAssembly = manifest?.IsAssemblyPlugin == true;
        if (isModified)
        {
            _warningLabel.Text = Loc.T("plugins.review_warning_modified");
            WorkspaceThemeManager.SetLabelColor(_warningLabel, palette.SeverityWarning);
        }
        else if (isAssembly || plugin.HasHighRiskCapabilities)
        {
            _warningLabel.Text = Loc.T("plugins.review_warning_code_execution");
            WorkspaceThemeManager.SetLabelColor(_warningLabel, palette.SeverityWarning);
        }
        else
        {
            _warningLabel.Text = Loc.T("plugins.review_warning_declarative");
            WorkspaceThemeManager.SetLabelColor(_warningLabel, palette.TextPrimary);
        }

        var kindText = isAssembly
            ? Loc.Format("plugins.kind_csharp_assembly", manifest!.EntryAssembly ?? string.Empty)
            : Loc.T("plugins.kind_declarative");

        var authorText = string.IsNullOrWhiteSpace(manifest?.Author)
            ? Loc.T("plugins.author_unknown")
            : manifest.Author;

        _metaLabel.Text = Loc.Format(
            "plugins.review_meta_summary",
            plugin.PluginId,
            authorText,
            kindText,
            plugin.DirectoryPath);

        foreach (var child in _capabilitiesBox.GetChildren())
        {
            _capabilitiesBox.RemoveChild(child);
            child.QueueFree();
        }

        var capabilities = manifest?.Capabilities ?? [];
        if (capabilities.Count == 0)
        {
            _capabilitiesBox.AddChild(new Label
            {
                Text = Loc.T("plugins.review_no_capabilities"),
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
            });
        }
        else
        {
            foreach (var cap in capabilities)
            {
                var risk = PluginCapabilityIds.GetRisk(cap);
                var riskLabel = risk switch
                {
                    PluginCapabilityRisk.High => Loc.T("plugins.risk_high"),
                    PluginCapabilityRisk.Medium => Loc.T("plugins.risk_medium"),
                    _ => Loc.T("plugins.risk_low")
                };
                var riskColor = risk switch
                {
                    PluginCapabilityRisk.High => palette.SeverityError,
                    PluginCapabilityRisk.Medium => palette.SeverityWarning,
                    _ => palette.SeveritySuccess
                };

                var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                row.AddThemeConstantOverride("separation", 8);

                var badge = new Label
                {
                    Text = $"[{riskLabel}]",
                    CustomMinimumSize = new Vector2(76, 0)
                };
                WorkspaceThemeManager.SetLabelColor(badge, riskColor);
                row.AddChild(badge);

                var desc = new Label
                {
                    Text = $"{cap} — {DescribeCapability(cap)}",
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
                };
                row.AddChild(desc);

                _capabilitiesBox.AddChild(row);
            }
        }

        _shaEdit.Text = plugin.Fingerprint.BundleSha256Hex;
        if (isModified && plugin.TrustRecord is not null)
        {
            _previousShaLabel.Text = Loc.Format("plugins.review_previous_sha", plugin.TrustRecord.TrustedSha256);
            WorkspaceThemeManager.SetLabelColor(_previousShaLabel, palette.SeverityWarning);
            _previousShaLabel.Visible = true;
        }
        else
        {
            _previousShaLabel.Visible = false;
        }

        var lines = new List<string>(plugin.Fingerprint.Files.Count);
        foreach (var f in plugin.Fingerprint.Files)
        {
            lines.Add(string.Format(
                CultureInfo.InvariantCulture,
                "{0}  ({1} bytes)  sha256:{2}",
                f.RelativePath,
                f.SizeBytes,
                f.Sha256Hex));
        }

        _filesListEdit.Text = lines.Count > 0
            ? string.Join('\n', lines)
            : Loc.T("plugins.review_no_files");

        var canTrust = manifest is not null && plugin.ValidationErrors.Count == 0;
        _trustOnlyBtn.Disabled = !canTrust;
        _trustEnableBtn.Disabled = !canTrust;
    }

    private void ConfirmTrust(bool enableImmediately)
    {
        if (_currentPlugin is null)
            return;

        var pluginId = _currentPlugin.PluginId;
        Hide();
        PluginTrusted?.Invoke(pluginId, enableImmediately);
    }

    private static string DescribeCapability(string cap) => cap.ToLowerInvariant() switch
    {
        PluginCapabilityIds.UiDock => Loc.T("plugins.cap_ui_dock"),
        PluginCapabilityIds.UiWindow => Loc.T("plugins.cap_ui_window"),
        PluginCapabilityIds.InspectorProperties => Loc.T("plugins.cap_inspector_properties"),
        PluginCapabilityIds.ActionsCommandPalette => Loc.T("plugins.cap_actions_palette"),
        PluginCapabilityIds.SceneRead => Loc.T("plugins.cap_scene_read"),
        PluginCapabilityIds.SceneWrite => Loc.T("plugins.cap_scene_write"),
        PluginCapabilityIds.Filesystem => Loc.T("plugins.cap_filesystem"),
        PluginCapabilityIds.Network => Loc.T("plugins.cap_network"),
        PluginCapabilityIds.Process => Loc.T("plugins.cap_process"),
        _ => Loc.T("plugins.cap_unknown")
    };
}
