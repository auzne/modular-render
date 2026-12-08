using System;
using System.IO;
using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// Startup Project Launcher screen (inspired by Godot, Visual Studio, and Blender) allowing
/// users to create a clean empty project, launch the interactive Starter Demo, open an existing
/// <c>.mrender</c> project, or reopen recently used projects.
/// </summary>
public sealed partial class ProjectLauncherOverlay : Control
{
    public const string RepositoryUrl = "https://github.com/auzne/modular-render";

    private readonly RecentProjectsStore _recentStore;
    private readonly VBoxContainer _recentListBox;
    private readonly Button _returnWorkspaceButton;

    public ProjectLauncherOverlay(string appVersion, RecentProjectsStore recentStore)
    {
        _recentStore = recentStore ?? throw new ArgumentNullException(nameof(recentStore));

        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var palette = WorkspaceThemeManager.CurrentPalette;

        // Dimmed backdrop covering the editor workspace cleanly
        var backdrop = new ColorRect
        {
            Color = new Color(palette.BackgroundBase.R, palette.BackgroundBase.G, palette.BackgroundBase.B, 0.96f),
            MouseFilter = MouseFilterEnum.Stop
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        var centerContainer = new CenterContainer();
        centerContainer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(centerContainer);

        var card = new PanelContainer
        {
            CustomMinimumSize = new Vector2(860f, 520f)
        };
        var cardStyle = WorkspaceThemeManager.CreateFlatBox(
            palette.SurfacePanel,
            palette.BorderStrong,
            borderWidth: 1,
            cornerRadius: 8,
            padH: 22,
            padV: 18);
        cardStyle.ShadowSize = 18;
        cardStyle.ShadowColor = new Color(0f, 0f, 0f, 0.55f);
        card.AddThemeStyleboxOverride("panel", cardStyle);
        centerContainer.AddChild(card);

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        rootVBox.AddThemeConstantOverride("separation", 14);
        card.AddChild(rootVBox);

        // 1. Header Row (Branding, Version Badge, Repository Link)
        var headerRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rootVBox.AddChild(headerRow);

        var titleCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        headerRow.AddChild(titleCol);

        var titleLabel = new Label
        {
            Text = Loc.T("app.title", "Modular Render"),
            Modulate = palette.TextPrimary
        };
        titleLabel.AddThemeFontSizeOverride("font_size", 24);
        titleCol.AddChild(titleLabel);

        titleCol.AddChild(new Label
        {
            Text = Loc.T("launcher.subtitle", "Open-source no-code 3D modular animation & rendering studio"),
            Modulate = palette.TextSecondary
        });

        var metaCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        metaCol.AddThemeConstantOverride("separation", 6);
        headerRow.AddChild(metaCol);

        var versionLabel = new Label
        {
            Text = Loc.FormatFallback("launcher.version_badge", "Version {0}", appVersion),
            HorizontalAlignment = HorizontalAlignment.Right,
            Modulate = palette.AccentHover
        };
        metaCol.AddChild(versionLabel);

        var repoBtn = new Button
        {
            Text = Loc.T("launcher.repo_button", "GitHub Repository"),
            TooltipText = Loc.T("launcher.repo_tooltip", "Open the Modular Render GitHub repository in your browser")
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
            Text = Loc.T("launcher.start_section", "Start"),
            Modulate = palette.TextSecondary
        };
        startHeader.AddThemeFontSizeOverride("font_size", 15);
        startCol.AddChild(startHeader);

        startCol.AddChild(BuildActionCard(
            Loc.T("launcher.new_empty_title", "New Empty Project"),
            Loc.T("launcher.new_empty_desc", "Start from a clean studio stage with one customizable actor ready for your own Scene Flow Graph."),
            palette.AccentPrimary,
            () => NewEmptyProjectRequested?.Invoke()));

        startCol.AddChild(BuildActionCard(
            Loc.T("launcher.starter_demo_title", "Open Starter Demo"),
            Loc.T("launcher.starter_demo_desc", "Explore the 2-character auto-bridged demo with Director Assist camera shots and Lookbook presets."),
            palette.SeveritySuccess,
            () => StarterDemoRequested?.Invoke()));

        startCol.AddChild(BuildActionCard(
            Loc.T("launcher.open_existing_title", "Open Project (.mrender)..."),
            Loc.T("launcher.open_existing_desc", "Load a saved portable or self-contained Modular Render project archive from disk."),
            palette.BorderStrong,
            () => OpenProjectDialogRequested?.Invoke()));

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
            Text = Loc.T("launcher.recent_section", "Recent Projects"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Modulate = palette.TextSecondary
        };
        recentHeader.AddThemeFontSizeOverride("font_size", 15);
        recentHeaderRow.AddChild(recentHeader);

        var clearRecentBtn = new Button
        {
            Text = Loc.T("launcher.clear_recent", "Clear History"),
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
            Text = Loc.T("launcher.settings_button", "Settings..."),
            TooltipText = Loc.T("launcher.settings_tooltip", "Configure Vulkan/OpenGL backend, viewport, and export preferences (Ctrl+,)")
        };
        settingsBtn.Pressed += () => SettingsRequested?.Invoke();
        footerRow.AddChild(settingsBtn);

        footerRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _returnWorkspaceButton = new Button
        {
            Text = Loc.T("launcher.return_workspace", "Return to Current Scene"),
            Visible = false
        };
        _returnWorkspaceButton.Pressed += () => DismissRequested?.Invoke();
        footerRow.AddChild(_returnWorkspaceButton);

        RefreshRecentProjects();
    }

    public event Action? NewEmptyProjectRequested;
    public event Action? StarterDemoRequested;
    public event Action? OpenProjectDialogRequested;
    public event Action<string>? OpenRecentProjectRequested;
    public event Action? SettingsRequested;
    public event Action? DismissRequested;

    public void ShowLauncher(bool canReturnToWorkspace)
    {
        _returnWorkspaceButton.Visible = canReturnToWorkspace;
        RefreshRecentProjects();
        Visible = true;
    }

    public void HideLauncher()
    {
        Visible = false;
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
                Text = Loc.T("launcher.recent_empty", "No recent projects yet. Save or open a .mrender file to see it listed here."),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                Modulate = palette.TextMuted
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
                : $"{entry.ProjectName}  {Loc.T("launcher.recent_missing", "(File not found)")}";
            infoCol.AddChild(new Label
            {
                Text = nameText,
                Modulate = exists ? palette.TextPrimary : palette.SeverityWarning,
                ClipText = true
            });

            infoCol.AddChild(new Label
            {
                Text = $"{entry.FilePath}  ·  {Loc.FormatFallback("launcher.recent_opened_at", "Opened {0}", entry.LastOpenedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"))}",
                Modulate = palette.TextMuted,
                ClipText = true
            });

            var capturedPath = entry.FilePath;
            var openBtn = new Button
            {
                Text = Loc.T("common.open", "Open"),
                Disabled = !exists,
                SizeFlagsVertical = SizeFlags.ShrinkCenter
            };
            openBtn.Pressed += () => OpenRecentProjectRequested?.Invoke(capturedPath);
            hbox.AddChild(openBtn);

            var removeBtn = new Button
            {
                Text = "x",
                Flat = true,
                TooltipText = Loc.T("common.remove", "Remove"),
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
            Modulate = palette.TextMuted
        });

        return panel;
    }
}
