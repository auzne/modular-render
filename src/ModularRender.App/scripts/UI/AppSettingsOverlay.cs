using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Export;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Software-wide Settings overlay window styled consistently with <see cref="ProjectLauncherOverlay"/>.
/// Persists application preferences via <see cref="AppSettingsStore"/>, applies live viewport/workspace
/// options immediately, and writes <c>user://override.cfg</c> for Vulkan / OpenGL backend switching.
/// </summary>
public sealed partial class AppSettingsOverlay : Control
{
    private readonly AppSettingsStore _store;
    private readonly string _appVersion;
    private readonly bool _isHeadless;
    private readonly GraphicsBackendMode? _runningBackend;
    private readonly string _runningMethodRaw;
    private readonly string _startupLocaleCode;

    private readonly ColorRect _backdrop;
    private readonly PanelContainer _card;
    private readonly PanelContainer _sidebarPanel;
    private readonly Button _graphicsTabBtn;
    private readonly Button _workspaceTabBtn;
    private readonly Button _exportTabBtn;
    private readonly ScrollContainer _rightScroll;
    private readonly Control _graphicsPage;
    private readonly Control _workspacePage;
    private readonly Control _exportPage;

    // Graphics & Viewport controls
    private readonly OptionButton _backendOption;
    private readonly Label _activeRendererLabel;
    private readonly PanelContainer _restartBanner;
    private readonly Label _restartBannerLabel;
    private readonly OptionButton _msaaOption;
    private readonly CheckBox _vsyncCheck;
    private readonly OptionButton _maxFpsOption;
    private readonly OptionButton _defaultLookbookOption;

    // Workspace & Controls
    private readonly OptionButton _themeOption;
    private readonly List<string> _themeIds = [];
    private readonly CheckBox _showLauncherCheck;
    private readonly CheckBox _nativeDialogsCheck;
    private readonly CheckBox _invertTimelineScrollCheck;
    private readonly CheckBox _confirmExitCheck;
    private readonly CheckBox _defaultGhostsCheck;
    private readonly CheckBox _showPropGizmosCheck;
    private readonly OptionButton _localeOption;
    private readonly List<string> _localeCodes = [];
    private readonly PanelContainer _localeRestartBanner;
    private readonly Label _localeRestartBannerLabel;

    // Export & Tools
    private readonly OptionButton _videoEncoderOption;
    private readonly CheckBox _asyncExportCheck;
    private readonly LineEdit _ffmpegPathEdit;
    private readonly Label _ffmpegDetectLabel;
    private readonly LineEdit _blenderPathEdit;
    private readonly Label _blenderDetectLabel;
    private readonly OptionButton _defaultProjectFpsOption;
    private readonly LineEdit _defaultExportDirEdit;
    private readonly CheckBox _uncapExportFpsCheck;
    private string? _probingFfmpegPath;

    // Footer
    private readonly Button _restartNowButton;
    private ConfirmationDialog? _languageRestartDialog;
    private FileDialog? _pickerDialog;
    private bool _suppressUiEvents;

    public AppSettingsOverlay(AppSettingsStore store, string appVersion)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "0.20.0" : appVersion;
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
        _runningMethodRaw = QueryCurrentRenderingMethod();
        _runningBackend = AppSettings.FromGodotRenderingMethod(_runningMethodRaw);
        _startupLocaleCode = string.IsNullOrWhiteSpace(Loc.CurrentLocale) ? "en" : Loc.CurrentLocale;

        Name = "AppSettingsOverlay";
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;

        var palette = WorkspaceThemeManager.CurrentPalette;

        // Dimmed backdrop covering the workspace or launcher underneath
        _backdrop = new ColorRect
        {
            Color = palette.SurfaceOverlayBackdrop,
            MouseFilter = MouseFilterEnum.Stop
        };
        _backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_backdrop);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Stop };
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);

        _card = new PanelContainer
        {
            CustomMinimumSize = new Vector2(880, 580),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        center.AddChild(_card);

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        rootVBox.AddThemeConstantOverride("separation", 14);
        _card.AddChild(rootVBox);

        // 1. Header
        var headerRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        headerRow.AddThemeConstantOverride("separation", 12);
        rootVBox.AddChild(headerRow);

        var titleCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        titleCol.AddThemeConstantOverride("separation", 3);
        headerRow.AddChild(titleCol);

        var titleLabel = new Label
        {
            Text = Loc.T("settings.title")
        };
        titleLabel.AddThemeFontSizeOverride("font_size", 24);
        titleCol.AddChild(titleLabel);

        var subtitleLabel = new Label
        {
            Text = Loc.T("settings.subtitle"),
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        titleCol.AddChild(subtitleLabel);

        var metaCol = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = SizeFlags.ShrinkEnd
        };
        metaCol.AddThemeConstantOverride("separation", 2);
        headerRow.AddChild(metaCol);

        metaCol.AddChild(new Label
        {
            Text = Loc.Format("launcher.version_badge", _appVersion),
            HorizontalAlignment = HorizontalAlignment.Right,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        });

        _activeRendererLabel = new Label
        {
            Text = FormatActiveRendererBadge(),
            HorizontalAlignment = HorizontalAlignment.Right,
            ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
        };
        metaCol.AddChild(_activeRendererLabel);

        rootVBox.AddChild(new HSeparator());

        // 2. Body: Left Category Sidebar + Right Scrollable Settings Page
        var bodyRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        bodyRow.AddThemeConstantOverride("separation", 18);
        rootVBox.AddChild(bodyRow);

        _sidebarPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(205, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };
        bodyRow.AddChild(_sidebarPanel);

        var sidebarVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        sidebarVBox.AddThemeConstantOverride("separation", 6);
        _sidebarPanel.AddChild(sidebarVBox);

        _graphicsTabBtn = CreateCategoryButton(Loc.T("settings.cat_graphics"));
        _workspaceTabBtn = CreateCategoryButton(Loc.T("settings.cat_workspace"));
        _exportTabBtn = CreateCategoryButton(Loc.T("settings.cat_export"));
        _graphicsTabBtn.Pressed += () => SelectCategory(0);
        _workspaceTabBtn.Pressed += () => SelectCategory(1);
        _exportTabBtn.Pressed += () => SelectCategory(2);
        sidebarVBox.AddChild(_graphicsTabBtn);
        sidebarVBox.AddChild(_workspaceTabBtn);
        sidebarVBox.AddChild(_exportTabBtn);

        sidebarVBox.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        var settingsPathHint = new Label
        {
            Text = Loc.T("settings.saved_automatically"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        settingsPathHint.AddThemeFontSizeOverride("font_size", 11);
        sidebarVBox.AddChild(settingsPathHint);

        _rightScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        bodyRow.AddChild(_rightScroll);

        var pagesHost = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        pagesHost.AddThemeConstantOverride("separation", 12);
        _rightScroll.AddChild(pagesHost);

        // --- Page 0: Graphics & Viewport ---
        var graphicsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        graphicsBox.AddThemeConstantOverride("separation", 12);
        pagesHost.AddChild(graphicsBox);
        _graphicsPage = graphicsBox;

        graphicsBox.AddChild(MakeSectionHeader(Loc.T("settings.graphics_section")));

        _backendOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _backendOption.AddItem(Loc.T("settings.backend_vulkan"), (int)GraphicsBackendMode.Vulkan);
        _backendOption.AddItem(Loc.T("settings.backend_opengl"), (int)GraphicsBackendMode.OpenGL);
        _backendOption.ItemSelected += _ => CommitFromUi();
        graphicsBox.AddChild(MakeSettingRow(
            Loc.T("settings.backend_label"),
            Loc.T("settings.backend_desc"),
            _backendOption));

        _restartBanner = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningBannerPanel,
            Visible = false
        };
        _restartBannerLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
        };
        _restartBanner.AddChild(_restartBannerLabel);
        graphicsBox.AddChild(_restartBanner);

        _msaaOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _msaaOption.AddItem(Loc.T("settings.msaa_off"), (int)ViewportMsaaLevel.Off);
        _msaaOption.AddItem(Loc.T("settings.msaa_2x"), (int)ViewportMsaaLevel.Msaa2x);
        _msaaOption.AddItem(Loc.T("settings.msaa_4x"), (int)ViewportMsaaLevel.Msaa4x);
        _msaaOption.AddItem(Loc.T("settings.msaa_8x"), (int)ViewportMsaaLevel.Msaa8x);
        _msaaOption.ItemSelected += _ => CommitFromUi();
        graphicsBox.AddChild(MakeSettingRow(
            Loc.T("settings.msaa_label"),
            Loc.T("settings.msaa_desc"),
            _msaaOption));

        _vsyncCheck = new CheckBox { Text = Loc.T("settings.vsync_check") };
        _vsyncCheck.Toggled += _ => CommitFromUi();
        graphicsBox.AddChild(MakeSettingRow(
            Loc.T("settings.vsync_label"),
            Loc.T("settings.vsync_desc"),
            _vsyncCheck));

        _maxFpsOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _maxFpsOption.AddItem(Loc.T("settings.fps_unlimited"), 0);
        _maxFpsOption.AddItem(Loc.T("settings.fps_30"), 30);
        _maxFpsOption.AddItem(Loc.T("settings.fps_60"), 60);
        _maxFpsOption.AddItem(Loc.T("settings.fps_120"), 120);
        _maxFpsOption.AddItem(Loc.T("settings.fps_144"), 144);
        _maxFpsOption.ItemSelected += _ => CommitFromUi();
        graphicsBox.AddChild(MakeSettingRow(
            Loc.T("settings.max_fps_label"),
            Loc.T("settings.max_fps_desc"),
            _maxFpsOption));

        _defaultLookbookOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var preset in LookbookPresetCatalog.AllPresets)
            _defaultLookbookOption.AddItem($"{preset.DisplayName} [{preset.Tier}]", (int)preset.Id);
        _defaultLookbookOption.ItemSelected += _ => CommitFromUi();
        graphicsBox.AddChild(MakeSettingRow(
            Loc.T("settings.default_lookbook_label"),
            Loc.T("settings.default_lookbook_desc"),
            _defaultLookbookOption));

        // --- Page 1: Workspace & Controls ---
        var workspaceBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        workspaceBox.AddThemeConstantOverride("separation", 12);
        pagesHost.AddChild(workspaceBox);
        _workspacePage = workspaceBox;

        workspaceBox.AddChild(MakeSectionHeader(Loc.T("settings.workspace_section")));

        _themeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateThemeOptions();
        _themeOption.ItemSelected += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.theme_label"),
            Loc.T("settings.theme_desc"),
            _themeOption));

        _showLauncherCheck = new CheckBox { Text = Loc.T("settings.show_launcher_check") };
        _showLauncherCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.show_launcher_label"),
            Loc.T("settings.show_launcher_desc"),
            _showLauncherCheck));

        _confirmExitCheck = new CheckBox { Text = Loc.T("settings.confirm_exit_check") };
        _confirmExitCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.confirm_exit_label"),
            Loc.T("settings.confirm_exit_desc"),
            _confirmExitCheck));

        _invertTimelineScrollCheck = new CheckBox { Text = Loc.T("settings.invert_scroll_check") };
        _invertTimelineScrollCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.invert_scroll_label"),
            Loc.T("settings.invert_scroll_desc"),
            _invertTimelineScrollCheck));

        _nativeDialogsCheck = new CheckBox { Text = Loc.T("settings.native_dialogs_check") };
        _nativeDialogsCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.native_dialogs_label"),
            Loc.T("settings.native_dialogs_desc"),
            _nativeDialogsCheck));

        _showPropGizmosCheck = new CheckBox { Text = Loc.T("settings.prop_gizmos_check") };
        _showPropGizmosCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.prop_gizmos_label"),
            Loc.T("settings.prop_gizmos_desc"),
            _showPropGizmosCheck));

        _defaultGhostsCheck = new CheckBox { Text = Loc.T("settings.default_ghosts_check") };
        _defaultGhostsCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.default_ghosts_label"),
            Loc.T("settings.default_ghosts_desc"),
            _defaultGhostsCheck));

        _localeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateLocaleOptions();
        _localeOption.ItemSelected += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.language_label"),
            Loc.T("settings.language_desc"),
            _localeOption));

        _localeRestartBanner = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningBannerPanel,
            Visible = false
        };
        _localeRestartBannerLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
        };
        _localeRestartBanner.AddChild(_localeRestartBannerLabel);
        workspaceBox.AddChild(_localeRestartBanner);

        // --- Page 2: Export & Tools ---
        var exportBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        exportBox.AddThemeConstantOverride("separation", 12);
        pagesHost.AddChild(exportBox);
        _exportPage = exportBox;

        exportBox.AddChild(MakeSectionHeader(Loc.T("settings.export_section")));

        _uncapExportFpsCheck = new CheckBox { Text = Loc.T("settings.uncap_export_check") };
        _uncapExportFpsCheck.Toggled += _ => CommitFromUi();
        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.uncap_export_label"),
            Loc.T("settings.uncap_export_desc"),
            _uncapExportFpsCheck));

        _asyncExportCheck = new CheckBox { Text = Loc.T("settings.async_export_check") };
        _asyncExportCheck.Toggled += _ => CommitFromUi();
        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.async_export_label"),
            Loc.T("settings.async_export_desc"),
            _asyncExportCheck));

        _videoEncoderOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateCompatibleEncoders(_videoEncoderOption, capabilities: null, _store.Current.PreferredVideoEncoder);
        _videoEncoderOption.ItemSelected += _ => CommitFromUi();
        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.video_encoder_label"),
            Loc.T("settings.video_encoder_desc"),
            _videoEncoderOption));

        _defaultProjectFpsOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _defaultProjectFpsOption.AddItem(Loc.T("settings.project_fps_24"), 24);
        _defaultProjectFpsOption.AddItem(Loc.T("settings.project_fps_30"), 30);
        _defaultProjectFpsOption.AddItem(Loc.T("settings.project_fps_60"), 60);
        _defaultProjectFpsOption.ItemSelected += _ => CommitFromUi();
        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.default_fps_label"),
            Loc.T("settings.default_fps_desc"),
            _defaultProjectFpsOption));

        var ffmpegBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        ffmpegBox.AddThemeConstantOverride("separation", 4);
        var ffmpegRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        ffmpegRow.AddThemeConstantOverride("separation", 6);
        _ffmpegPathEdit = new LineEdit
        {
            PlaceholderText = Loc.T("settings.ffmpeg_placeholder"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _ffmpegPathEdit.TextSubmitted += _ => CommitFromUi();
        _ffmpegPathEdit.FocusExited += CommitFromUi;
        var browseFfmpegBtn = new Button { Text = Loc.T("common.browse") };
        browseFfmpegBtn.Pressed += BrowseForFfmpeg;
        var clearFfmpegBtn = new Button { Text = Loc.T("common.clear") };
        clearFfmpegBtn.Pressed += () =>
        {
            _ffmpegPathEdit.Text = string.Empty;
            CommitFromUi();
        };
        ffmpegRow.AddChild(_ffmpegPathEdit);
        ffmpegRow.AddChild(browseFfmpegBtn);
        ffmpegRow.AddChild(clearFfmpegBtn);
        ffmpegBox.AddChild(ffmpegRow);

        _ffmpegDetectLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        _ffmpegDetectLabel.AddThemeFontSizeOverride("font_size", 12);
        ffmpegBox.AddChild(_ffmpegDetectLabel);

        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.ffmpeg_label"),
            Loc.T("settings.ffmpeg_desc"),
            ffmpegBox));

        var blenderBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        blenderBox.AddThemeConstantOverride("separation", 4);
        var blenderRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        blenderRow.AddThemeConstantOverride("separation", 6);
        _blenderPathEdit = new LineEdit
        {
            PlaceholderText = Loc.T("settings.blender_placeholder"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _blenderPathEdit.TextSubmitted += _ => CommitFromUi();
        _blenderPathEdit.FocusExited += CommitFromUi;
        var browseBlenderBtn = new Button { Text = Loc.T("common.browse") };
        browseBlenderBtn.Pressed += BrowseForBlender;
        var clearBlenderBtn = new Button { Text = Loc.T("common.clear") };
        clearBlenderBtn.Pressed += () =>
        {
            _blenderPathEdit.Text = string.Empty;
            CommitFromUi();
        };
        blenderRow.AddChild(_blenderPathEdit);
        blenderRow.AddChild(browseBlenderBtn);
        blenderRow.AddChild(clearBlenderBtn);
        blenderBox.AddChild(blenderRow);

        _blenderDetectLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        _blenderDetectLabel.AddThemeFontSizeOverride("font_size", 12);
        blenderBox.AddChild(_blenderDetectLabel);

        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.blender_label"),
            Loc.T("settings.blender_desc"),
            blenderBox));

        var exportDirRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        exportDirRow.AddThemeConstantOverride("separation", 6);
        _defaultExportDirEdit = new LineEdit
        {
            PlaceholderText = Loc.T("settings.export_dir_placeholder"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _defaultExportDirEdit.TextSubmitted += _ => CommitFromUi();
        _defaultExportDirEdit.FocusExited += CommitFromUi;
        var browseExportDirBtn = new Button { Text = Loc.T("common.browse") };
        browseExportDirBtn.Pressed += BrowseForExportDirectory;
        var clearExportDirBtn = new Button { Text = Loc.T("common.clear") };
        clearExportDirBtn.Pressed += () =>
        {
            _defaultExportDirEdit.Text = string.Empty;
            CommitFromUi();
        };
        exportDirRow.AddChild(_defaultExportDirEdit);
        exportDirRow.AddChild(browseExportDirBtn);
        exportDirRow.AddChild(clearExportDirBtn);

        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.export_dir_label"),
            Loc.T("settings.export_dir_desc"),
            exportDirRow));

        rootVBox.AddChild(new HSeparator());

        // 3. Footer
        var footerRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        footerRow.AddThemeConstantOverride("separation", 8);
        rootVBox.AddChild(footerRow);

        var resetBtn = new Button
        {
            Text = Loc.T("settings.reset_defaults"),
            TooltipText = Loc.T("settings.reset_defaults_tooltip")
        };
        resetBtn.Pressed += OnResetDefaultsPressed;
        footerRow.AddChild(resetBtn);

        var configDir = Path.GetDirectoryName(_store.SettingsFilePath) ?? AppPaths.GetConfigDirectory();
        var openFolderBtn = new Button
        {
            Text = Loc.T("settings.open_config_folder"),
            TooltipText = configDir
        };
        openFolderBtn.Pressed += () => OpenConfigFolder(configDir);
        footerRow.AddChild(openFolderBtn);

        footerRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _restartNowButton = new Button
        {
            Text = Loc.T("settings.restart_now"),
            TooltipText = Loc.T("settings.restart_now_tooltip"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentButton,
            Visible = false
        };
        _restartNowButton.Pressed += () => RestartRequested?.Invoke();
        footerRow.AddChild(_restartNowButton);

        var closeBtn = new Button { Text = Loc.T("common.close") };
        closeBtn.Pressed += HideSettings;
        footerRow.AddChild(closeBtn);

        RefreshTheme(palette);
        SelectCategory(0);
        SyncUiFromSettings(_store.Current);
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
        _backdrop.Color = palette.SurfaceOverlayBackdrop;
        var cardStyle = WorkspaceThemeManager.CreateFlatBox(
            palette.SurfacePanel,
            palette.BorderStrong,
            borderWidth: 1,
            cornerRadius: 8,
            padH: 24,
            padV: 20);
        cardStyle.ShadowSize = 18;
        cardStyle.ShadowColor = palette.ShadowColor;
        _card.AddThemeStyleboxOverride("panel", cardStyle);

        UpdateToolStatusLabels();
    }

    private void UpdateToolStatusLabels()
    {
        UpdateFfmpegStatusLabel(_ffmpegPathEdit.Text);
        UpdateBlenderStatusLabel(_blenderPathEdit.Text);
    }

    public event Action<AppSettings>? SettingsChanged;
    public event Action? RestartRequested;

    public void ShowSettings()
    {
        _rightScroll.ScrollVertical = 0;
        SyncUiFromSettings(_store.Current);
        TriggerHardwareProbe(_store.Current.FfmpegExecutablePath);
        Visible = true;
        MoveToFront();
    }

    public void HideSettings()
    {
        Visible = false;
    }

    private void SelectCategory(int index)
    {
        _graphicsPage.Visible = index == 0;
        _workspacePage.Visible = index == 1;
        _exportPage.Visible = index == 2;

        _graphicsTabBtn.ButtonPressed = index == 0;
        _workspaceTabBtn.ButtonPressed = index == 1;
        _exportTabBtn.ButtonPressed = index == 2;

        _rightScroll.ScrollVertical = 0;
    }

    private void PopulateLocaleOptions()
    {
        _localeOption.Clear();
        _localeCodes.Clear();

        var locales = Loc.AvailableLocales
            .OrderBy(l => l.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (locales.Count == 0)
        {
            _localeCodes.Add("en");
            _localeOption.AddItem(Loc.T("settings.locale_english"), 0);
            return;
        }

        for (var i = 0; i < locales.Count; i++)
        {
            var meta = locales[i];
            _localeCodes.Add(meta.LocaleCode);
            _localeOption.AddItem($"{meta.DisplayName} ({meta.LocaleCode})", i);
        }
    }

    private void PopulateThemeOptions()
    {
        _themeOption.Clear();
        _themeIds.Clear();

        var index = 0;
        foreach (var theme in WorkspaceThemeManager.AvailableThemes)
        {
            _themeIds.Add(theme.Id);
            var display = Loc.T(theme.DisplayNameKey);
            if (string.IsNullOrWhiteSpace(display))
                display = theme.DefaultDisplayName;
            _themeOption.AddItem(display, index++);
        }
    }

    private void SyncUiFromSettings(AppSettings settings)
    {
        _suppressUiEvents = true;
        try
        {
            SelectOptionById(_backendOption, (int)settings.GraphicsBackend);
            SelectOptionById(_msaaOption, (int)settings.ViewportMsaa);
            _vsyncCheck.ButtonPressed = settings.VSyncEnabled;
            SelectOptionById(_maxFpsOption, settings.ViewportMaxFps, fallbackIndex: 0);
            SelectOptionById(_defaultLookbookOption, (int)settings.DefaultLookbookPreset, fallbackIndex: 0);

            var themeIdx = _themeIds.FindIndex(id => string.Equals(id, settings.ThemeId, StringComparison.OrdinalIgnoreCase));
            _themeOption.Selected = themeIdx >= 0 ? themeIdx : 0;

            _showLauncherCheck.ButtonPressed = settings.ShowLauncherOnStartup;
            _nativeDialogsCheck.ButtonPressed = settings.UseNativeFileDialogs;
            _invertTimelineScrollCheck.ButtonPressed = settings.InvertTimelineScroll;
            _confirmExitCheck.ButtonPressed = settings.ConfirmUnsavedOnExit;
            _defaultGhostsCheck.ButtonPressed = settings.ShowTransitionGhostsByDefault;
            _showPropGizmosCheck.ButtonPressed = settings.ShowPropAnchorGizmos;

            var localeIdx = _localeCodes.FindIndex(c => string.Equals(c, settings.LocaleCode, StringComparison.OrdinalIgnoreCase));
            _localeOption.Selected = localeIdx >= 0 ? localeIdx : 0;

            _uncapExportFpsCheck.ButtonPressed = settings.UncapFpsDuringExport;
            _asyncExportCheck.ButtonPressed = settings.AsyncExportPipeline;
            var ffmpegForSync = FfmpegCliVideoEncoder.DiscoverFfmpegPath(settings.FfmpegExecutablePath);
            FfmpegHardwareEncoders.TryGetCachedCapabilities(ffmpegForSync, out var cachedCaps);
            PopulateCompatibleEncoders(_videoEncoderOption, cachedCaps, settings.PreferredVideoEncoder);
            SelectOptionById(_defaultProjectFpsOption, settings.DefaultProjectFps, fallbackIndex: 1);
            _ffmpegPathEdit.Text = settings.FfmpegExecutablePath ?? string.Empty;
            _blenderPathEdit.Text = settings.BlenderExecutablePath ?? string.Empty;
            _defaultExportDirEdit.Text = settings.DefaultExportDirectory ?? string.Empty;

            UpdateRestartBanner(settings.GraphicsBackend, settings.LocaleCode);
            UpdateFfmpegStatusLabel(settings.FfmpegExecutablePath);
            UpdateBlenderStatusLabel(settings.BlenderExecutablePath);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void CommitFromUi()
    {
        if (_suppressUiEvents)
            return;

        var previousLocale = _store.Current.LocaleCode;
        var selectedLocale = _localeOption.Selected >= 0 && _localeOption.Selected < _localeCodes.Count
            ? _localeCodes[_localeOption.Selected]
            : "en";
        var selectedTheme = _themeOption.Selected >= 0 && _themeOption.Selected < _themeIds.Count
            ? _themeIds[_themeOption.Selected]
            : AppSettings.DefaultThemeId;

        var updated = new AppSettings
        {
            GraphicsBackend = (GraphicsBackendMode)_backendOption.GetSelectedId(),
            ViewportMsaa = (ViewportMsaaLevel)_msaaOption.GetSelectedId(),
            VSyncEnabled = _vsyncCheck.ButtonPressed,
            ViewportMaxFps = _maxFpsOption.GetSelectedId(),
            DefaultLookbookPreset = (LookbookPresetId)_defaultLookbookOption.GetSelectedId(),
            ShowLauncherOnStartup = _showLauncherCheck.ButtonPressed,
            UseNativeFileDialogs = _nativeDialogsCheck.ButtonPressed,
            InvertTimelineScroll = _invertTimelineScrollCheck.ButtonPressed,
            ConfirmUnsavedOnExit = _confirmExitCheck.ButtonPressed,
            ShowTransitionGhostsByDefault = _defaultGhostsCheck.ButtonPressed,
            ShowPropAnchorGizmos = _showPropGizmosCheck.ButtonPressed,
            LocaleCode = selectedLocale,
            ThemeId = selectedTheme,
            FfmpegExecutablePath = _ffmpegPathEdit.Text.Trim(),
            BlenderExecutablePath = _blenderPathEdit.Text.Trim(),
            DefaultProjectFps = _defaultProjectFpsOption.GetSelectedId(),
            DefaultExportDirectory = _defaultExportDirEdit.Text.Trim(),
            UncapFpsDuringExport = _uncapExportFpsCheck.ButtonPressed,
            AsyncExportPipeline = _asyncExportCheck.ButtonPressed,
            PreferredVideoEncoder = (VideoEncoderBackend)_videoEncoderOption.GetSelectedId(),
            AsyncExportQueueCapacity = _store.Current.AsyncExportQueueCapacity
        };

        var saved = _store.Save(updated);
        UpdateFfmpegStatusLabel(saved.FfmpegExecutablePath);
        UpdateBlenderStatusLabel(saved.BlenderExecutablePath);
        TriggerHardwareProbe(saved.FfmpegExecutablePath);
        SettingsChanged?.Invoke(saved);
        UpdateRestartBanner(saved.GraphicsBackend, saved.LocaleCode);

        var localeChanged = !string.Equals(previousLocale, saved.LocaleCode, StringComparison.OrdinalIgnoreCase);
        var localeDiffersFromStartup = !string.Equals(_startupLocaleCode, saved.LocaleCode, StringComparison.OrdinalIgnoreCase);
        if (localeChanged && localeDiffersFromStartup && !_isHeadless)
            PromptRestartForLanguage(saved.LocaleCode);
    }

    private void OnResetDefaultsPressed()
    {
        var previousLocale = _store.Current.LocaleCode;
        var saved = _store.ResetToDefaults();
        SyncUiFromSettings(saved);
        SettingsChanged?.Invoke(saved);
        UpdateRestartBanner(saved.GraphicsBackend, saved.LocaleCode);

        var localeChanged = !string.Equals(previousLocale, saved.LocaleCode, StringComparison.OrdinalIgnoreCase);
        var localeDiffersFromStartup = !string.Equals(_startupLocaleCode, saved.LocaleCode, StringComparison.OrdinalIgnoreCase);
        if (localeChanged && localeDiffersFromStartup && !_isHeadless)
            PromptRestartForLanguage(saved.LocaleCode);
    }

    private static void OpenConfigFolder(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
            return;

        try
        {
            Directory.CreateDirectory(directoryPath);
            OS.ShellOpen(new Uri(Path.GetFullPath(directoryPath)).AbsoluteUri);
        }
        catch (Exception)
        {
            // Ignore shell open failures on headless/minimal environments.
        }
    }

    private void UpdateRestartBanner(GraphicsBackendMode selectedBackend, string selectedLocaleCode)
    {
        var needsBackendRestart = !_isHeadless && _runningBackend is GraphicsBackendMode live && live != selectedBackend;
        var needsLocaleRestart = !_isHeadless &&
            !string.Equals(_startupLocaleCode, selectedLocaleCode, StringComparison.OrdinalIgnoreCase);

        _restartBanner.Visible = needsBackendRestart;
        if (needsBackendRestart)
        {
            var targetName = selectedBackend == GraphicsBackendMode.Vulkan
                ? "Vulkan (Forward+)"
                : "OpenGL (Compatibility)";
            _restartBannerLabel.Text = Loc.Format("settings.restart_required", targetName);
        }

        _localeRestartBanner.Visible = needsLocaleRestart;
        if (needsLocaleRestart)
            _localeRestartBannerLabel.Text = Loc.Format("settings.language_restart_required", FormatLocaleDisplayName(selectedLocaleCode));

        _restartNowButton.Visible = needsBackendRestart || needsLocaleRestart;
    }

    private void PromptRestartForLanguage(string localeCode)
    {
        if (_languageRestartDialog is null)
        {
            _languageRestartDialog = new ConfirmationDialog
            {
                Exclusive = true,
                Transient = true
            };
            _languageRestartDialog.Confirmed += () => RestartRequested?.Invoke();
            AddChild(_languageRestartDialog);
        }

        var displayName = FormatLocaleDisplayName(localeCode);
        _languageRestartDialog.Title = Loc.T("settings.language_restart_dialog_title");
        _languageRestartDialog.DialogText = Loc.Format("settings.language_restart_dialog_body", displayName);
        _languageRestartDialog.OkButtonText = Loc.T("settings.restart_now");
        _languageRestartDialog.CancelButtonText = Loc.T("settings.restart_later");
        _languageRestartDialog.PopupCentered(new Vector2I(460, 170));
    }

    private static string FormatLocaleDisplayName(string localeCode)
    {
        var meta = Loc.AvailableLocales.FirstOrDefault(
            l => string.Equals(l.LocaleCode, localeCode, StringComparison.OrdinalIgnoreCase));
        return meta is not null
            ? $"{meta.DisplayName} ({meta.LocaleCode})"
            : localeCode;
    }

    private void UpdateFfmpegStatusLabel(string? configuredPath)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var resolved = FfmpegCliVideoEncoder.DiscoverFfmpegPath(configuredPath);
        if (resolved is not null)
        {
            var gpuSuffix = FfmpegHardwareEncoders.TryGetCachedCapabilities(resolved, out var caps) && caps is not null
                ? $"  |  GPU encoders: {caps.FormatSummary()}"
                : "  |  GPU encoders: probing...";
            _ffmpegDetectLabel.Text = $"{Loc.Format("settings.ffmpeg_detected", resolved)}{gpuSuffix}";
            WorkspaceThemeManager.SetLabelColor(_ffmpegDetectLabel, palette.SeveritySuccess);
        }
        else if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            _ffmpegDetectLabel.Text = Loc.T("settings.ffmpeg_invalid");
            WorkspaceThemeManager.SetLabelColor(_ffmpegDetectLabel, palette.SeverityWarning);
        }
        else
        {
            _ffmpegDetectLabel.Text = Loc.T("settings.ffmpeg_not_found");
            WorkspaceThemeManager.SetLabelColor(_ffmpegDetectLabel, palette.SeverityWarning);
        }
    }

    private void UpdateBlenderStatusLabel(string? configuredPath)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var resolved = BlenderCliExporter.DiscoverBlenderPath(configuredPath);
        if (resolved is not null)
        {
            _blenderDetectLabel.Text = Loc.Format("settings.blender_detected", resolved);
            WorkspaceThemeManager.SetLabelColor(_blenderDetectLabel, palette.SeveritySuccess);
        }
        else if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            _blenderDetectLabel.Text = Loc.T("settings.blender_invalid");
            WorkspaceThemeManager.SetLabelColor(_blenderDetectLabel, palette.SeverityWarning);
        }
        else
        {
            _blenderDetectLabel.Text = Loc.T("settings.blender_not_found");
            WorkspaceThemeManager.SetLabelColor(_blenderDetectLabel, palette.TextMuted);
        }
    }

    private async void TriggerHardwareProbe(string? configuredPath)
    {
        var resolved = FfmpegCliVideoEncoder.DiscoverFfmpegPath(configuredPath);
        if (string.IsNullOrWhiteSpace(resolved))
            return;

        if (FfmpegHardwareEncoders.TryGetCachedCapabilities(resolved, out var cached))
        {
            RefreshEncoderDropdownAfterProbe(cached);
            UpdateFfmpegStatusLabel(configuredPath);
            return;
        }

        if (string.Equals(_probingFfmpegPath, resolved, StringComparison.OrdinalIgnoreCase))
            return;

        _probingFfmpegPath = resolved;
        try
        {
            var caps = await FfmpegHardwareEncoders.ProbeCapabilitiesAsync(resolved);
            if (IsInsideTree())
            {
                RefreshEncoderDropdownAfterProbe(caps);
                UpdateFfmpegStatusLabel(_store.Current.FfmpegExecutablePath);
            }
        }
        catch (Exception)
        {
            // Ignore probe failures.
        }
        finally
        {
            if (string.Equals(_probingFfmpegPath, resolved, StringComparison.OrdinalIgnoreCase))
                _probingFfmpegPath = null;
        }
    }

    private void RefreshEncoderDropdownAfterProbe(HardwareEncoderCapabilities? capabilities)
    {
        _suppressUiEvents = true;
        try
        {
            PopulateCompatibleEncoders(_videoEncoderOption, capabilities, _store.Current.PreferredVideoEncoder);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    internal static void PopulateCompatibleEncoders(
        OptionButton option,
        HardwareEncoderCapabilities? capabilities,
        VideoEncoderBackend desiredSelection)
    {
        option.Clear();
        option.AddItem(Loc.T("export.encoder_auto"), (int)VideoEncoderBackend.Auto);
        option.AddItem(Loc.T("export.encoder_cpu"), (int)VideoEncoderBackend.CpuSoftware);

        if (capabilities is not null)
        {
            foreach (var backend in capabilities.VerifiedBackends)
                option.AddItem(GetEncoderLocalizedLabel(backend), (int)backend);
        }
        else if (desiredSelection is not (VideoEncoderBackend.Auto or VideoEncoderBackend.CpuSoftware))
        {
            // Keep previously saved GPU choice temporarily until hardware probe completes.
            option.AddItem(GetEncoderLocalizedLabel(desiredSelection), (int)desiredSelection);
        }

        SelectOptionById(option, (int)desiredSelection, fallbackIndex: 0);
    }

    internal static string GetEncoderLocalizedLabel(VideoEncoderBackend backend) => backend switch
    {
        VideoEncoderBackend.Auto => Loc.T("export.encoder_auto"),
        VideoEncoderBackend.CpuSoftware => Loc.T("export.encoder_cpu"),
        VideoEncoderBackend.Nvenc => Loc.T("export.encoder_nvenc"),
        VideoEncoderBackend.Vaapi => Loc.T("export.encoder_vaapi"),
        VideoEncoderBackend.Amf => Loc.T("export.encoder_amf"),
        VideoEncoderBackend.Qsv => Loc.T("export.encoder_qsv"),
        VideoEncoderBackend.VideoToolbox => Loc.T("export.encoder_videotoolbox"),
        _ => FfmpegHardwareEncoders.GetDisplayName(backend)
    };

    private void BrowseForFfmpeg()
    {
        OpenPicker(
            title: Loc.T("settings.browse_ffmpeg_title"),
            mode: FileDialog.FileModeEnum.OpenFile,
            initialDir: Path.GetDirectoryName(_ffmpegPathEdit.Text),
            onSelected: path =>
            {
                _ffmpegPathEdit.Text = path;
                CommitFromUi();
            });
    }

    private void BrowseForBlender()
    {
        OpenPicker(
            title: Loc.T("settings.browse_blender_title"),
            mode: FileDialog.FileModeEnum.OpenFile,
            initialDir: Path.GetDirectoryName(_blenderPathEdit.Text),
            onSelected: path =>
            {
                _blenderPathEdit.Text = path;
                CommitFromUi();
            });
    }

    private void BrowseForExportDirectory()
    {
        OpenPicker(
            title: Loc.T("settings.browse_export_dir_title"),
            mode: FileDialog.FileModeEnum.OpenDir,
            initialDir: _defaultExportDirEdit.Text,
            onSelected: dir =>
            {
                _defaultExportDirEdit.Text = dir;
                CommitFromUi();
            });
    }

    private void OpenPicker(string title, FileDialog.FileModeEnum mode, string? initialDir, Action<string> onSelected)
    {
        if (_pickerDialog is not null)
        {
            _pickerDialog.QueueFree();
            _pickerDialog = null;
        }

        var dialog = new FileDialog
        {
            Title = title,
            FileMode = mode,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = !_isHeadless && _store.Current.UseNativeFileDialogs,
            Exclusive = true,
            Transient = true,
            Size = new Vector2I(720, 440)
        };

        if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
            dialog.CurrentDir = initialDir;

        void Cleanup()
        {
            dialog.QueueFree();
            if (_pickerDialog == dialog)
                _pickerDialog = null;
        }

        dialog.FileSelected += path =>
        {
            onSelected(path);
            Cleanup();
        };
        dialog.DirSelected += dir =>
        {
            onSelected(dir);
            Cleanup();
        };
        dialog.Canceled += Cleanup;

        _pickerDialog = dialog;
        AddChild(dialog);
        dialog.PopupCentered();
    }

    private string FormatActiveRendererBadge()
    {
        if (_isHeadless || string.Equals(_runningMethodRaw, "dummy", StringComparison.OrdinalIgnoreCase))
            return Loc.T("settings.active_renderer_headless");

        return _runningBackend switch
        {
            GraphicsBackendMode.Vulkan => Loc.T("settings.active_renderer_vulkan"),
            GraphicsBackendMode.OpenGL => Loc.T("settings.active_renderer_opengl"),
            _ => $"Active: {_runningMethodRaw}"
        };
    }

    private static string QueryCurrentRenderingMethod()
    {
        try
        {
            return RenderingServer.GetCurrentRenderingMethod();
        }
        catch (Exception)
        {
            return "forward_plus";
        }
    }

    private static void SelectOptionById(OptionButton option, int id, int fallbackIndex = 0)
    {
        var idx = option.GetItemIndex(id);
        option.Selected = idx >= 0 ? idx : Math.Clamp(fallbackIndex, 0, Math.Max(0, option.ItemCount - 1));
    }

    private static Button CreateCategoryButton(string text)
    {
        return new Button
        {
            Text = text,
            ToggleMode = true,
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 34)
        };
    }

    private static Label MakeSectionHeader(string text)
    {
        var label = new Label
        {
            Text = text
        };
        label.AddThemeFontSizeOverride("font_size", 16);
        return label;
    }

    private static Control MakeSettingRow(string labelText, string description, Control control)
    {
        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };

        var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vbox.AddThemeConstantOverride("separation", 6);
        panel.AddChild(vbox);

        var title = new Label
        {
            Text = labelText
        };
        title.AddThemeFontSizeOverride("font_size", 13);
        vbox.AddChild(title);

        vbox.AddChild(control);

        var desc = new Label
        {
            Text = description,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        desc.AddThemeFontSizeOverride("font_size", 11);
        vbox.AddChild(desc);

        return panel;
    }
}
