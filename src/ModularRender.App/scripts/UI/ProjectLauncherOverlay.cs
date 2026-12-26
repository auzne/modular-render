using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ModularRender.Core.Packaging;

namespace ModularRender.App.UI;

/// <summary>
/// Startup Project Launcher screen (inspired by Godot, Visual Studio, and Blender) allowing
/// users to recover unsaved projects after an unexpected exit, create a clean empty project,
/// open an existing <c>.mrender</c> project, or reopen recently used projects.
/// </summary>
public sealed partial class ProjectLauncherOverlay : Control
{
    public const string RepositoryUrl = "https://github.com/auzne/modular-render";

    private readonly RecentProjectsStore _recentStore;
    private readonly ColorRect _backdrop;
    private readonly PanelContainer _card;
    private readonly PanelContainer _recoveryBanner;
    private readonly ScrollContainer _recoveryScroll;
    private readonly VBoxContainer _recoveryListBox;
    private readonly Button _discardAllRecoveryBtn;
    private readonly PanelContainer _newEmptyCard;
    private readonly PanelContainer _openExistingCard;
    private readonly VBoxContainer _recentListBox;
    private readonly Button _returnWorkspaceButton;

    private IReadOnlyList<AutoSaveRecoverySession> _recoverySessions = [];

    public ProjectLauncherOverlay(string appVersion, RecentProjectsStore recentStore)
    {
        _recentStore = recentStore ?? throw new ArgumentNullException(nameof(recentStore));

        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var palette = WorkspaceThemeManager.CurrentPalette;

        // Dimmed backdrop covering the editor workspace cleanly
        _backdrop = new ColorRect
        {
            Color = new Color(palette.BackgroundBase.R, palette.BackgroundBase.G, palette.BackgroundBase.B, 0.96f),
            MouseFilter = MouseFilterEnum.Stop
        };
        _backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_backdrop);

        var centerContainer = new CenterContainer();
        centerContainer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(centerContainer);

        _card = new PanelContainer
        {
            CustomMinimumSize = new Vector2(860f, 520f)
        };
        centerContainer.AddChild(_card);

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        rootVBox.AddThemeConstantOverride("separation", 14);
        _card.AddChild(rootVBox);

        // 1. Header Row (Branding, Version Badge, Repository Link)
        var headerRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rootVBox.AddChild(headerRow);

        var titleCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        headerRow.AddChild(titleCol);

        var titleLabel = new Label
        {
            Text = Loc.T("app.title")
        };
        titleLabel.AddThemeFontSizeOverride("font_size", 24);
        titleCol.AddChild(titleLabel);

        titleCol.AddChild(new Label
        {
            Text = Loc.T("launcher.subtitle"),
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        });

        var metaCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        metaCol.AddThemeConstantOverride("separation", 6);
        headerRow.AddChild(metaCol);

        var versionLabel = new Label
        {
            Text = Loc.Format("launcher.version_badge", appVersion),
            HorizontalAlignment = HorizontalAlignment.Right,
            ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
        };
        metaCol.AddChild(versionLabel);

        var repoBtn = new Button
        {
            Text = Loc.T("launcher.repo_button"),
            TooltipText = Loc.T("launcher.repo_tooltip")
        };
        repoBtn.Pressed += () =>
        {
            try
            {
                OS.ShellOpen(RepositoryUrl);
            }
            catch (Exception)
            {
                // Ignore browser launch errors in restricted environments.
            }
        };
        metaCol.AddChild(repoBtn);

        rootVBox.AddChild(new HSeparator());

        // 1b. Crash Recovery Prompt (shown automatically when unsaved backup snapshots exist after an unexpected exit)
        _recoveryBanner = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningBannerPanel,
            Visible = false
        };
        rootVBox.AddChild(_recoveryBanner);

        var recoveryRoot = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        recoveryRoot.AddThemeConstantOverride("separation", 8);
        _recoveryBanner.AddChild(recoveryRoot);

        var recoveryHeaderRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        recoveryHeaderRow.AddThemeConstantOverride("separation", 8);
        recoveryRoot.AddChild(recoveryHeaderRow);

        var recoveryTitleCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        recoveryTitleCol.AddThemeConstantOverride("separation", 2);
        recoveryHeaderRow.AddChild(recoveryTitleCol);

        var recoveryTitle = new Label
        {
            Text = Loc.T("launcher.recovery_title"),
            ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
        };
        recoveryTitle.AddThemeFontSizeOverride("font_size", 14);
        recoveryTitleCol.AddChild(recoveryTitle);

        recoveryTitleCol.AddChild(new Label
        {
            Text = Loc.T("launcher.recovery_subtitle"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        });

        _discardAllRecoveryBtn = new Button
        {
            Text = Loc.T("launcher.recovery_discard_all"),
            Flat = true,
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        _discardAllRecoveryBtn.Pressed += () => DiscardAllRecoveryRequested?.Invoke();
        recoveryHeaderRow.AddChild(_discardAllRecoveryBtn);

        _recoveryScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(0f, 64f)
        };
        recoveryRoot.AddChild(_recoveryScroll);

        _recoveryListBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _recoveryListBox.AddThemeConstantOverride("separation", 6);
        _recoveryScroll.AddChild(_recoveryListBox);

        // 2. Body Columns (Left: Start Actions | Right: Recent Projects)
        var bodyColumns = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        bodyColumns.AddThemeConstantOverride("separation", 20);
        rootVBox.AddChild(bodyColumns);

        var startCol = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(330f, 0f),
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        startCol.AddThemeConstantOverride("separation", 10);
        bodyColumns.AddChild(startCol);

        var startHeader = new Label
        {
            Text = Loc.T("launcher.start_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        startHeader.AddThemeFontSizeOverride("font_size", 15);
        startCol.AddChild(startHeader);

        _newEmptyCard = BuildActionCard(
            Loc.T("launcher.new_empty_title"),
            Loc.T("launcher.new_empty_desc"),
            palette.AccentPrimary,
            () => NewEmptyProjectRequested?.Invoke());
        startCol.AddChild(_newEmptyCard);

        _openExistingCard = BuildActionCard(
            Loc.T("launcher.open_existing_title"),
            Loc.T("launcher.open_existing_desc"),
            palette.BorderStrong,
            () => OpenProjectDialogRequested?.Invoke());
        startCol.AddChild(_openExistingCard);

        bodyColumns.AddChild(new VSeparator());

        var recentCol = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        recentCol.AddThemeConstantOverride("separation", 8);
        bodyColumns.AddChild(recentCol);

        var recentHeaderRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        recentCol.AddChild(recentHeaderRow);

        var recentHeader = new Label
        {
            Text = Loc.T("launcher.recent_section"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        recentHeader.AddThemeFontSizeOverride("font_size", 15);
        recentHeaderRow.AddChild(recentHeader);

        var clearRecentBtn = new Button
        {
            Text = Loc.T("launcher.clear_recent"),
            Flat = true
        };
        clearRecentBtn.Pressed += () =>
        {
            _recentStore.Clear();
            RefreshRecentProjects();
        };
        recentHeaderRow.AddChild(clearRecentBtn);

        var recentScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        recentCol.AddChild(recentScroll);

        _recentListBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _recentListBox.AddThemeConstantOverride("separation", 6);
        recentScroll.AddChild(_recentListBox);

        // 3. Footer (Settings on the left, Return to Current Scene on the right when reopened from File menu)
        var footerRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        rootVBox.AddChild(footerRow);

        var settingsBtn = new Button
        {
            Text = Loc.T("launcher.settings_button"),
            TooltipText = Loc.T("launcher.settings_tooltip")
        };
        settingsBtn.Pressed += () => SettingsRequested?.Invoke();
        footerRow.AddChild(settingsBtn);

        footerRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _returnWorkspaceButton = new Button
        {
            Text = Loc.T("launcher.return_workspace"),
            Visible = false
        };
        _returnWorkspaceButton.Pressed += () => DismissRequested?.Invoke();
        footerRow.AddChild(_returnWorkspaceButton);

        RefreshTheme(palette);
        RefreshRecentProjects();
        RefreshRecoverySessions();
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

    private void RefreshTheme(WorkspaceThemePalette palette)
    {
        _backdrop.Color = new Color(palette.BackgroundBase.R, palette.BackgroundBase.G, palette.BackgroundBase.B, 0.96f);
        var cardStyle = WorkspaceThemeManager.CreateFlatBox(
            palette.SurfacePanel,
            palette.BorderStrong,
            borderWidth: 1,
            cornerRadius: 8,
            padH: 22,
            padV: 18);
        cardStyle.ShadowSize = 18;
        cardStyle.ShadowColor = palette.ShadowColor;
        _card.AddThemeStyleboxOverride("panel", cardStyle);

        _newEmptyCard.AddThemeStyleboxOverride(
            "panel",
            WorkspaceThemeManager.CreateFlatBox(palette.SurfaceElevated, palette.AccentPrimary, borderWidth: 1, cornerRadius: 6, padH: 12, padV: 10));
        _openExistingCard.AddThemeStyleboxOverride(
            "panel",
            WorkspaceThemeManager.CreateFlatBox(palette.SurfaceElevated, palette.BorderStrong, borderWidth: 1, cornerRadius: 6, padH: 12, padV: 10));

        RefreshRecoverySessions();
        RefreshRecentProjects();
    }

    public event Action? NewEmptyProjectRequested;
    public event Action? OpenProjectDialogRequested;
    public event Action<string>? OpenRecentProjectRequested;

    /// <summary>
    /// Dismisses the launcher back to the active workspace on <c>Escape</c> when returning is allowed.
    /// </summary>
    public bool TryDismissOnEscape()
    {
        if (!_returnWorkspaceButton.Visible)
            return false;

        DismissRequested?.Invoke();
        return true;
    }
    public event Action<AutoSaveRecoveryEntry>? RecoverSnapshotRequested;
    public event Action<string>? DiscardRecoverySessionRequested;
    public event Action? DiscardAllRecoveryRequested;
    public event Action? SettingsRequested;
    public event Action? DismissRequested;

    public void SetRecoverySessions(IReadOnlyList<AutoSaveRecoverySession>? sessions)
    {
        _recoverySessions = sessions ?? [];
        RefreshRecoverySessions();
    }

    public void ShowLauncher(bool canReturnToWorkspace)
    {
        _returnWorkspaceButton.Visible = canReturnToWorkspace;
        RefreshRecoverySessions();
        RefreshRecentProjects();
        Visible = true;
    }

    public void HideLauncher()
    {
        Visible = false;
    }

    private void RefreshRecoverySessions()
    {
        foreach (var child in _recoveryListBox.GetChildren())
        {
            _recoveryListBox.RemoveChild(child);
            child.QueueFree();
        }

        var hasRecovery = _recoverySessions.Count > 0;
        _recoveryBanner.Visible = hasRecovery;
        _card.CustomMinimumSize = hasRecovery ? new Vector2(880f, 610f) : new Vector2(860f, 520f);
        if (!hasRecovery)
            return;

        _discardAllRecoveryBtn.Visible = _recoverySessions.Count > 1;
        _recoveryScroll.CustomMinimumSize = new Vector2(0f, MathF.Min(136f, _recoverySessions.Count * 58f + 4f));

        var palette = WorkspaceThemeManager.CurrentPalette;
        foreach (var session in _recoverySessions)
        {
            var latest = session.Latest;
            var meta = latest.Metadata;

            var rowPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            rowPanel.AddThemeStyleboxOverride(
                "panel",
                WorkspaceThemeManager.CreateFlatBox(
                    palette.SurfaceElevated,
                    palette.SeverityWarning,
                    borderWidth: 1,
                    cornerRadius: 4,
                    padH: 10,
                    padV: 6));

            var hbox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            hbox.AddThemeConstantOverride("separation", 8);
            rowPanel.AddChild(hbox);

            var infoCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            hbox.AddChild(infoCol);

            var sourceTag = !string.IsNullOrWhiteSpace(meta.SourceProjectPath)
                ? Path.GetFileName(meta.SourceProjectPath)
                : Loc.T("launcher.recovery_unsaved_project");
            var nameLbl = new Label
            {
                Text = $"{meta.ProjectName}  ({sourceTag})",
                ClipText = true
            };
            infoCol.AddChild(nameLbl);

            var detailsText = Loc.Format(
                "launcher.recovery_item_meta",
                AutoSaveManager.FormatSnapshotTimestamp(meta.SavedUtc),
                meta.CharacterCount,
                meta.DurationSeconds);
            infoCol.AddChild(new Label
            {
                Text = detailsText,
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
                ClipText = true
            });

            var selectedSnapshot = latest;
            if (session.Snapshots.Count > 1)
            {
                var snapPicker = new OptionButton
                {
                    CustomMinimumSize = new Vector2(150f, 0f),
                    SizeFlagsVertical = SizeFlags.ShrinkCenter,
                    TooltipText = Loc.T("launcher.recovery_snapshot_picker_tooltip")
                };
                for (var i = 0; i < session.Snapshots.Count; i++)
                {
                    var snap = session.Snapshots[i];
                    var timeStr = snap.Metadata.SavedUtc.ToLocalTime().ToString("HH:mm:ss");
                    var label = i == 0
                        ? Loc.Format("launcher.recovery_snapshot_latest", timeStr)
                        : Loc.Format("launcher.recovery_snapshot_older", timeStr);
                    snapPicker.AddItem(label, i);
                }

                var capturedSession = session;
                snapPicker.ItemSelected += idx =>
                {
                    var chosen = (int)idx;
                    if (chosen >= 0 && chosen < capturedSession.Snapshots.Count)
                        selectedSnapshot = capturedSession.Snapshots[chosen];
                };
                hbox.AddChild(snapPicker);
            }

            var recoverBtn = new Button
            {
                Text = Loc.T("launcher.recovery_recover"),
                ThemeTypeVariation = WorkspaceThemeVariations.AccentButton,
                SizeFlagsVertical = SizeFlags.ShrinkCenter
            };
            recoverBtn.Pressed += () => RecoverSnapshotRequested?.Invoke(selectedSnapshot);
            hbox.AddChild(recoverBtn);

            var capturedSessionId = session.SessionId;
            var discardBtn = new Button
            {
                Text = Loc.T("launcher.recovery_discard"),
                Flat = true,
                SizeFlagsVertical = SizeFlags.ShrinkCenter
            };
            discardBtn.Pressed += () => DiscardRecoverySessionRequested?.Invoke(capturedSessionId);
            hbox.AddChild(discardBtn);

            _recoveryListBox.AddChild(rowPanel);
        }
    }

    public void RefreshRecentProjects()
    {
        foreach (var child in _recentListBox.GetChildren())
        {
            _recentListBox.RemoveChild(child);
            child.QueueFree();
        }

        var palette = WorkspaceThemeManager.CurrentPalette;
        if (_recentStore.Entries.Count == 0)
        {
            _recentListBox.AddChild(new Label
            {
                Text = Loc.T("launcher.recent_empty"),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
            });
            return;
        }

        foreach (var entry in _recentStore.Entries)
        {
            var exists = File.Exists(entry.FilePath);
            var rowPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            rowPanel.AddThemeStyleboxOverride(
                "panel",
                WorkspaceThemeManager.CreateFlatBox(
                    palette.SurfaceElevated,
                    exists ? palette.BorderSubtle : palette.SeverityWarning,
                    borderWidth: 1,
                    cornerRadius: 4,
                    padH: 10,
                    padV: 6));

            var hbox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            rowPanel.AddChild(hbox);

            var infoCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            hbox.AddChild(infoCol);

            var nameText = exists
                ? entry.ProjectName
                : $"{entry.ProjectName}  {Loc.T("launcher.recent_missing")}";
            var nameLbl = new Label
            {
                Text = nameText,
                ClipText = true
            };
            if (!exists)
                nameLbl.ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel;
            infoCol.AddChild(nameLbl);

            infoCol.AddChild(new Label
            {
                Text = $"{entry.FilePath}  ·  {Loc.Format("launcher.recent_opened_at", entry.LastOpenedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"))}",
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
                ClipText = true
            });

            var capturedPath = entry.FilePath;
            var openBtn = new Button
            {
                Text = Loc.T("common.open"),
                Disabled = !exists,
                SizeFlagsVertical = SizeFlags.ShrinkCenter
            };
            openBtn.Pressed += () => OpenRecentProjectRequested?.Invoke(capturedPath);
            hbox.AddChild(openBtn);

            var removeBtn = new Button
            {
                Text = "x",
                Flat = true,
                TooltipText = Loc.T("common.remove"),
                SizeFlagsVertical = SizeFlags.ShrinkCenter
            };
            removeBtn.Pressed += () =>
            {
                _recentStore.Remove(capturedPath);
                RefreshRecentProjects();
            };
            hbox.AddChild(removeBtn);

            _recentListBox.AddChild(rowPanel);
        }
    }

    private static PanelContainer BuildActionCard(string title, string description, Color accentColor, Action onClick)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride(
            "panel",
            WorkspaceThemeManager.CreateFlatBox(palette.SurfaceElevated, accentColor, borderWidth: 1, cornerRadius: 5, padH: 12, padV: 10));

        var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vbox.AddThemeConstantOverride("separation", 4);
        panel.AddChild(vbox);

        var btn = new Button
        {
            Text = title,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        btn.Pressed += onClick;
        vbox.AddChild(btn);

        vbox.AddChild(new Label
        {
            Text = description,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        });

        return panel;
    }
}
