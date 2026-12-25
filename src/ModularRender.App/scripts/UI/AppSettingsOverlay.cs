using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Export;
using ModularRender.Core.Native;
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
    private sealed record SettingItemEntry(
        int CategoryIndex,
        string CategoryName,
        string Title,
        string Description,
        string Keywords,
        Control RowControl);

    private readonly AppSettingsStore _store;
    private readonly string _appVersion;
    private readonly bool _isHeadless;
    private readonly GraphicsBackendMode? _runningBackend;
    private readonly string _runningMethodRaw;
    private readonly string _startupLocaleCode;

    private const float DefaultCardWidth = 1080f;
    private const float DefaultCardHeight = 720f;
    private const float MinCardWidth = 720f;
    private const float MinCardHeight = 480f;
    private const float ViewportMarginX = 24f;
    private const float ViewportMarginTop = 40f;
    private const float ViewportMarginBottom = 24f;
    private const float ResizeEdgeSize = 7f;
    private const float ResizeCornerSize = 14f;

    [Flags]
    private enum CardResizeEdges
    {
        None = 0,
        Left = 1,
        Right = 2,
        Top = 4,
        Bottom = 8
    }

    private readonly ColorRect _backdrop;
    private readonly Control _cardShell;
    private readonly PanelContainer _card;
    private readonly ResizeGripControl _resizeGrip;
    private bool _hasPositionedCard;
    private bool _draggingCard;
    private Vector2 _cardDragOffset;
    private CardResizeEdges _activeResizeEdges = CardResizeEdges.None;
    private Vector2 _resizeStartMouse;
    private Vector2 _resizeStartPos;
    private Vector2 _resizeStartSize;
    private readonly LineEdit _searchEdit;
    private readonly Label _searchCountLabel;
    private readonly PanelContainer _sidebarPanel;
    private readonly Button _graphicsTabBtn;
    private readonly Button _workspaceTabBtn;
    private readonly Button _exportTabBtn;
    private readonly Button _shortcutsTabBtn;
    private readonly Button _pluginsTabBtn;
    private readonly Button _communityTabBtn;
    private readonly Button[] _categoryButtons;
    private readonly string[] _categoryBaseNames;
    private readonly ScrollContainer _rightScroll;
    private readonly Control _graphicsPage;
    private readonly Control _workspacePage;
    private readonly Control _exportPage;
    private readonly Control _shortcutsPage;
    private readonly Control _pluginsPage;
    private readonly Control _communityPage;
    private readonly Control[] _pages;
    private readonly PanelContainer _noResultsPanel;
    private readonly Label _noResultsLabel;
    private readonly List<SettingItemEntry> _settingEntries = [];
    private int _activeCategory;

    // Graphics & Viewport controls
    private readonly OptionButton _backendOption;
    private readonly Label _activeRendererLabel;
    private readonly PanelContainer _restartBanner;
    private readonly Label _restartBannerLabel;
    private readonly OptionButton _msaaOption;
    private readonly CheckBox _vsyncCheck;
    private readonly OptionButton _maxFpsOption;
    private readonly OptionButton _defaultLookbookOption;
    private readonly OptionButton _orbitSensitivityOption;
    private readonly CheckBox _invertOrbitYCheck;
    private readonly CheckBox _showSelectionHighlightCheck;

    // Workspace & Controls
    private readonly OptionButton _themeOption;
    private readonly List<string> _themeIds = [];
    private readonly Label _themeStatusLabel;
    private readonly CheckBox _integratedTitleBarCheck;
    private readonly CheckBox _showLauncherCheck;
    private readonly CheckBox _nativeDialogsCheck;
    private readonly CheckBox _invertTimelineScrollCheck;
    private readonly CheckBox _confirmExitCheck;
    private readonly CheckBox _autoSaveEnabledCheck;
    private readonly SpinBox _autoSaveIntervalSpin;
    private readonly SpinBox _autoSaveMaxBackupsSpin;
    private readonly CheckBox _loopPlaybackDefaultCheck;
    private readonly CheckBox _defaultGhostsCheck;
    private readonly CheckBox _showPropGizmosCheck;
    private readonly CheckBox _graphSnapCheck;
    private readonly OptionButton _graphGridStepOption;
    private readonly OptionButton _maxUndoOption;
    private readonly OptionButton _localeOption;
    private readonly List<string> _localeCodes = [];
    private readonly PanelContainer _localeRestartBanner;
    private readonly Label _localeRestartBannerLabel;

    // Export & Tools
    private readonly OptionButton _videoEncoderOption;
    private readonly CheckBox _preferNativeLibavCheck;
    private readonly Label _nativeModuleStatusLabel;
    private readonly CheckBox _asyncExportCheck;
    private readonly SpinBox _asyncQueueCapacitySpin;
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
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "1.10.1" : appVersion;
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

        // Resizable & draggable Settings window shell
        _cardShell = new Control
        {
            Name = "SettingsCardShell",
            MouseFilter = MouseFilterEnum.Pass,
            Size = new Vector2(DefaultCardWidth, DefaultCardHeight)
        };
        AddChild(_cardShell);

        _card = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Stop
        };
        _card.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _cardShell.AddChild(_card);

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        rootVBox.AddThemeConstantOverride("separation", 14);
        _card.AddChild(rootVBox);

        // 1. Header (also acts as drag bar to reposition the Settings dialog)
        var headerRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Stop
        };
        headerRow.AddThemeConstantOverride("separation", 12);
        headerRow.GuiInput += HandleHeaderDragInput;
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

        // 1b. Search bar across all settings categories
        var searchRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        searchRow.AddThemeConstantOverride("separation", 10);
        rootVBox.AddChild(searchRow);

        _searchEdit = new LineEdit
        {
            PlaceholderText = Loc.T("settings.search_placeholder"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            RightIcon = WorkspaceIcons.Get(WorkspaceIconKind.Search, palette.TextMuted, 14)
        };
        _searchEdit.TextChanged += _ => ApplySearchFilter();
        searchRow.AddChild(_searchEdit);

        _searchCountLabel = new Label
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            VerticalAlignment = VerticalAlignment.Center,
            Visible = false
        };
        searchRow.AddChild(_searchCountLabel);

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
            CustomMinimumSize = new Vector2(215, 0),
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

        _categoryBaseNames =
        [
            Loc.T("settings.cat_graphics"),
            Loc.T("settings.cat_workspace"),
            Loc.T("settings.cat_export"),
            Loc.T("settings.cat_shortcuts"),
            Loc.T("settings.cat_plugins"),
            Loc.T("settings.cat_community")
        ];
        _graphicsTabBtn = CreateCategoryButton(_categoryBaseNames[0]);
        _workspaceTabBtn = CreateCategoryButton(_categoryBaseNames[1]);
        _exportTabBtn = CreateCategoryButton(_categoryBaseNames[2]);
        _shortcutsTabBtn = CreateCategoryButton(_categoryBaseNames[3]);
        _pluginsTabBtn = CreateCategoryButton(_categoryBaseNames[4]);
        _communityTabBtn = CreateCategoryButton(_categoryBaseNames[5]);
        _categoryButtons = [_graphicsTabBtn, _workspaceTabBtn, _exportTabBtn, _shortcutsTabBtn, _pluginsTabBtn, _communityTabBtn];
        _graphicsTabBtn.Pressed += () => OnCategoryTabClicked(0);
        _workspaceTabBtn.Pressed += () => OnCategoryTabClicked(1);
        _exportTabBtn.Pressed += () => OnCategoryTabClicked(2);
        _shortcutsTabBtn.Pressed += () => OnCategoryTabClicked(ShortcutsCategoryIndex);
        _pluginsTabBtn.Pressed += () => OnCategoryTabClicked(PluginsCategoryIndex);
        _communityTabBtn.Pressed += () => OnCategoryTabClicked(CommunityCategoryIndex);
        sidebarVBox.AddChild(_graphicsTabBtn);
        sidebarVBox.AddChild(_workspaceTabBtn);
        sidebarVBox.AddChild(_exportTabBtn);
        sidebarVBox.AddChild(_shortcutsTabBtn);
        sidebarVBox.AddChild(_pluginsTabBtn);
        sidebarVBox.AddChild(_communityTabBtn);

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
        AddSettingRow(
            graphicsBox,
            categoryIndex: 0,
            Loc.T("settings.backend_label"),
            Loc.T("settings.backend_desc"),
            _backendOption,
            "vulkan opengl renderer forward plus compatibility gpu driver override");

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
        AddSettingRow(
            graphicsBox,
            categoryIndex: 0,
            Loc.T("settings.msaa_label"),
            Loc.T("settings.msaa_desc"),
            _msaaOption,
            "msaa antialiasing anti-aliasing jagged edges quality 2x 4x 8x");

        _vsyncCheck = new CheckBox { Text = Loc.T("settings.vsync_check") };
        _vsyncCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            graphicsBox,
            categoryIndex: 0,
            Loc.T("settings.vsync_label"),
            Loc.T("settings.vsync_desc"),
            _vsyncCheck,
            "vsync vertical sync tearing refresh rate display");

        _maxFpsOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _maxFpsOption.AddItem(Loc.T("settings.fps_unlimited"), 0);
        _maxFpsOption.AddItem(Loc.T("settings.fps_30"), 30);
        _maxFpsOption.AddItem(Loc.T("settings.fps_60"), 60);
        _maxFpsOption.AddItem(Loc.T("settings.fps_120"), 120);
        _maxFpsOption.AddItem(Loc.T("settings.fps_144"), 144);
        _maxFpsOption.ItemSelected += _ => CommitFromUi();
        AddSettingRow(
            graphicsBox,
            categoryIndex: 0,
            Loc.T("settings.max_fps_label"),
            Loc.T("settings.max_fps_desc"),
            _maxFpsOption,
            "fps framerate frame rate cap limit power heat unlimited 30 60 120 144");

        _defaultLookbookOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var preset in LookbookPresetCatalog.AllPresets)
            _defaultLookbookOption.AddItem($"{preset.DisplayName} [{preset.Tier}]", (int)preset.Id);
        _defaultLookbookOption.ItemSelected += _ => CommitFromUi();
        AddSettingRow(
            graphicsBox,
            categoryIndex: 0,
            Loc.T("settings.default_lookbook_label"),
            Loc.T("settings.default_lookbook_desc"),
            _defaultLookbookOption,
            "lookbook lighting shading preset pbr anime cel clay noir golden hour");

        _orbitSensitivityOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _orbitSensitivityOption.AddItem(Loc.T("settings.orbit_sens_050"), 50);
        _orbitSensitivityOption.AddItem(Loc.T("settings.orbit_sens_075"), 75);
        _orbitSensitivityOption.AddItem(Loc.T("settings.orbit_sens_100"), 100);
        _orbitSensitivityOption.AddItem(Loc.T("settings.orbit_sens_150"), 150);
        _orbitSensitivityOption.AddItem(Loc.T("settings.orbit_sens_200"), 200);
        _orbitSensitivityOption.ItemSelected += _ => CommitFromUi();
        AddSettingRow(
            graphicsBox,
            categoryIndex: 0,
            Loc.T("settings.orbit_sensitivity_label"),
            Loc.T("settings.orbit_sensitivity_desc"),
            _orbitSensitivityOption,
            "camera orbit pan mouse speed sensitivity 3d viewport navigation");

        _invertOrbitYCheck = new CheckBox { Text = Loc.T("settings.invert_orbit_y_check") };
        _invertOrbitYCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            graphicsBox,
            categoryIndex: 0,
            Loc.T("settings.invert_orbit_y_label"),
            Loc.T("settings.invert_orbit_y_desc"),
            _invertOrbitYCheck,
            "camera invert orbit pitch vertical y axis reverse");

        _showSelectionHighlightCheck = new CheckBox { Text = Loc.T("settings.selection_highlight_check") };
        _showSelectionHighlightCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            graphicsBox,
            categoryIndex: 0,
            Loc.T("settings.selection_highlight_label"),
            Loc.T("settings.selection_highlight_desc"),
            _showSelectionHighlightCheck,
            "selection highlight ring halo gizmo outline viewport");

        // --- Page 1: Workspace & Controls ---
        var workspaceBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        workspaceBox.AddThemeConstantOverride("separation", 12);
        pagesHost.AddChild(workspaceBox);
        _workspacePage = workspaceBox;

        workspaceBox.AddChild(MakeSectionHeader(Loc.T("settings.workspace_section")));

        var themeBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        themeBox.AddThemeConstantOverride("separation", 6);

        _themeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateThemeOptions();
        _themeOption.ItemSelected += _ => CommitFromUi();
        themeBox.AddChild(_themeOption);

        var themeActionsRow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        themeActionsRow.AddThemeConstantOverride("h_separation", 6);
        themeActionsRow.AddThemeConstantOverride("v_separation", 6);
        themeBox.AddChild(themeActionsRow);

        var editThemeBtn = new Button
        {
            Text = Loc.T("settings.theme_customize_btn"),
            TooltipText = Loc.T("settings.theme_customize_tooltip")
        };
        editThemeBtn.Pressed += () => OpenThemeEditorRequested?.Invoke(GetSelectedThemeId(), false);
        themeActionsRow.AddChild(editThemeBtn);

        var newThemeBtn = new Button
        {
            Text = Loc.T("settings.theme_new_btn"),
            TooltipText = Loc.T("settings.theme_new_tooltip")
        };
        newThemeBtn.Pressed += () => OpenThemeEditorRequested?.Invoke(GetSelectedThemeId(), true);
        themeActionsRow.AddChild(newThemeBtn);

        var importThemeBtn = new Button
        {
            Text = Loc.T("theme_editor.import_btn"),
            TooltipText = Loc.T("theme_editor.import_tooltip")
        };
        importThemeBtn.Pressed += BrowseAndImportTheme;
        themeActionsRow.AddChild(importThemeBtn);

        var exportThemeBtn = new Button
        {
            Text = Loc.T("theme_editor.export_btn"),
            TooltipText = Loc.T("theme_editor.export_tooltip")
        };
        exportThemeBtn.Pressed += BrowseAndExportTheme;
        themeActionsRow.AddChild(exportThemeBtn);

        var openThemesFolderBtn = new Button
        {
            Text = Loc.T("common.open_folder"),
            TooltipText = WorkspaceThemeManager.UserThemesDirectory
        };
        openThemesFolderBtn.Pressed += () => OpenConfigFolder(WorkspaceThemeManager.UserThemesDirectory);
        themeActionsRow.AddChild(openThemesFolderBtn);

        var reloadThemesBtn = new Button
        {
            Text = Loc.T("theme_editor.reload_btn"),
            TooltipText = Loc.T("theme_editor.reload_tooltip")
        };
        reloadThemesBtn.Pressed += ReloadUserThemes;
        themeActionsRow.AddChild(reloadThemesBtn);

        _themeStatusLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            Visible = false
        };
        _themeStatusLabel.AddThemeFontSizeOverride("font_size", 11);
        themeBox.AddChild(_themeStatusLabel);

        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.theme_label"),
            Loc.T("settings.theme_desc"),
            themeBox,
            "theme appearance dark light high contrast accessibility custom json colors ui skin editor");

        _integratedTitleBarCheck = new CheckBox { Text = Loc.T("settings.integrated_titlebar_check") };
        _integratedTitleBarCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.integrated_titlebar_label"),
            Loc.T("settings.integrated_titlebar_desc"),
            _integratedTitleBarCheck,
            "window title bar titlebar borderless minimize maximize close header decorations");

        _showLauncherCheck = new CheckBox { Text = Loc.T("settings.show_launcher_check") };
        _showLauncherCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.show_launcher_label"),
            Loc.T("settings.show_launcher_desc"),
            _showLauncherCheck,
            "startup launcher welcome recent projects");

        _confirmExitCheck = new CheckBox { Text = Loc.T("settings.confirm_exit_check") };
        _confirmExitCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.confirm_exit_label"),
            Loc.T("settings.confirm_exit_desc"),
            _confirmExitCheck,
            "unsaved changes confirm quit close exit prompt");

        var autoSaveRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        autoSaveRow.AddThemeConstantOverride("separation", 10);
        _autoSaveEnabledCheck = new CheckBox
        {
            Text = Loc.T("settings.autosave_check"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _autoSaveEnabledCheck.Toggled += _ => CommitFromUi();
        autoSaveRow.AddChild(_autoSaveEnabledCheck);

        _autoSaveIntervalSpin = new SpinBox
        {
            MinValue = 1,
            MaxValue = 60,
            Step = 1,
            Rounded = true,
            Format = Loc.T("settings.autosave_interval_format"),
            CustomMinimumSize = new Vector2(125, 0)
        };
        _autoSaveIntervalSpin.ValueChanged += _ => CommitFromUi();
        autoSaveRow.AddChild(_autoSaveIntervalSpin);

        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.autosave_label"),
            Loc.T("settings.autosave_desc"),
            autoSaveRow,
            "autosave auto-save auto save crash recovery backup snapshot interval minutes");

        var autoSaveRetentionRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        autoSaveRetentionRow.AddThemeConstantOverride("separation", 8);
        _autoSaveMaxBackupsSpin = new SpinBox
        {
            MinValue = 1,
            MaxValue = 20,
            Step = 1,
            Rounded = true,
            Format = Loc.T("settings.autosave_backups_format"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _autoSaveMaxBackupsSpin.ValueChanged += _ => CommitFromUi();
        autoSaveRetentionRow.AddChild(_autoSaveMaxBackupsSpin);

        var openAutoSaveFolderBtn = new Button
        {
            Text = Loc.T("common.open_folder"),
            TooltipText = AppPaths.GetAutoSaveDirectory()
        };
        openAutoSaveFolderBtn.Pressed += () => OpenConfigFolder(AppPaths.GetAutoSaveDirectory());
        autoSaveRetentionRow.AddChild(openAutoSaveFolderBtn);

        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.autosave_retention_label"),
            Loc.T("settings.autosave_retention_desc"),
            autoSaveRetentionRow,
            "autosave auto-save backups retention count snapshots folder crash recovery");

        _loopPlaybackDefaultCheck = new CheckBox { Text = Loc.T("settings.loop_playback_check") };
        _loopPlaybackDefaultCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.loop_playback_label"),
            Loc.T("settings.loop_playback_desc"),
            _loopPlaybackDefaultCheck,
            "playback loop repeat transport play");

        _invertTimelineScrollCheck = new CheckBox { Text = Loc.T("settings.invert_scroll_check") };
        _invertTimelineScrollCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.invert_scroll_label"),
            Loc.T("settings.invert_scroll_desc"),
            _invertTimelineScrollCheck,
            "timeline scroll mouse wheel horizontal vertical shift pan");

        _nativeDialogsCheck = new CheckBox { Text = Loc.T("settings.native_dialogs_check") };
        _nativeDialogsCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.native_dialogs_label"),
            Loc.T("settings.native_dialogs_desc"),
            _nativeDialogsCheck,
            "file picker dialog native os portal chooser");

        _showPropGizmosCheck = new CheckBox { Text = Loc.T("settings.prop_gizmos_check") };
        _showPropGizmosCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.prop_gizmos_label"),
            Loc.T("settings.prop_gizmos_desc"),
            _showPropGizmosCheck,
            "prop anchor gizmos seat grip markers viewport");

        _defaultGhostsCheck = new CheckBox { Text = Loc.T("settings.default_ghosts_check") };
        _defaultGhostsCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.default_ghosts_label"),
            Loc.T("settings.default_ghosts_desc"),
            _defaultGhostsCheck,
            "transition ghosts onion skin preview hotkey");

        var graphGridRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        graphGridRow.AddThemeConstantOverride("separation", 10);
        _graphSnapCheck = new CheckBox
        {
            Text = Loc.T("settings.graph_snap_check"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _graphSnapCheck.Toggled += _ => CommitFromUi();
        graphGridRow.AddChild(_graphSnapCheck);

        _graphGridStepOption = new OptionButton { CustomMinimumSize = new Vector2(115, 0) };
        _graphGridStepOption.AddItem("10 px", 10);
        _graphGridStepOption.AddItem("20 px", 20);
        _graphGridStepOption.AddItem("25 px", 25);
        _graphGridStepOption.AddItem("40 px", 40);
        _graphGridStepOption.ItemSelected += _ => CommitFromUi();
        graphGridRow.AddChild(_graphGridStepOption);

        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.graph_snap_label"),
            Loc.T("settings.graph_snap_desc"),
            graphGridRow,
            "scene flow graph snap grid step size spacing nodes align");

        _maxUndoOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _maxUndoOption.AddItem(Loc.Format("settings.undo_steps_option", 50), 50);
        _maxUndoOption.AddItem(Loc.Format("settings.undo_steps_option", 100), 100);
        _maxUndoOption.AddItem(Loc.Format("settings.undo_steps_option", 200), 200);
        _maxUndoOption.AddItem(Loc.Format("settings.undo_steps_option", 500), 500);
        _maxUndoOption.ItemSelected += _ => CommitFromUi();
        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.undo_limit_label"),
            Loc.T("settings.undo_limit_desc"),
            _maxUndoOption,
            "undo redo history limit depth memory steps");

        _localeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateLocaleOptions();
        _localeOption.ItemSelected += _ => CommitFromUi();
        AddSettingRow(
            workspaceBox,
            categoryIndex: 1,
            Loc.T("settings.language_label"),
            Loc.T("settings.language_desc"),
            _localeOption,
            "language locale translation english portuguese i18n");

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
        AddSettingRow(
            exportBox,
            categoryIndex: 2,
            Loc.T("settings.uncap_export_label"),
            Loc.T("settings.uncap_export_desc"),
            _uncapExportFpsCheck,
            "export render speed uncap vsync fps fast");

        _asyncExportCheck = new CheckBox { Text = Loc.T("settings.async_export_check") };
        _asyncExportCheck.Toggled += _ => CommitFromUi();
        AddSettingRow(
            exportBox,
            categoryIndex: 2,
            Loc.T("settings.async_export_label"),
            Loc.T("settings.async_export_desc"),
            _asyncExportCheck,
            "async export queue background threads channel parallel png exr ffmpeg");

        _asyncQueueCapacitySpin = new SpinBox
        {
            MinValue = 2,
            MaxValue = 16,
            Step = 1,
            Rounded = true,
            Format = Loc.T("settings.async_queue_frames_format"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _asyncQueueCapacitySpin.ValueChanged += _ => CommitFromUi();
        AddSettingRow(
            exportBox,
            categoryIndex: 2,
            Loc.T("settings.async_queue_capacity_label"),
            Loc.T("settings.async_queue_capacity_desc"),
            _asyncQueueCapacitySpin,
            "async queue buffer capacity ram memory frames export");

        _videoEncoderOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateCompatibleEncoders(_videoEncoderOption, capabilities: null, _store.Current.PreferredVideoEncoder);
        _videoEncoderOption.ItemSelected += _ => CommitFromUi();
        AddSettingRow(
            exportBox,
            categoryIndex: 2,
            Loc.T("settings.video_encoder_label"),
            Loc.T("settings.video_encoder_desc"),
            _videoEncoderOption,
            "video encoder gpu hardware nvenc vaapi amf qsv videotoolbox cpu h264 h265 mp4 webm");

        var nativeBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        nativeBox.AddThemeConstantOverride("separation", 4);
        _preferNativeLibavCheck = new CheckBox { Text = Loc.T("settings.native_libav_check") };
        _preferNativeLibavCheck.Toggled += _ => CommitFromUi();
        nativeBox.AddChild(_preferNativeLibavCheck);

        _nativeModuleStatusLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        _nativeModuleStatusLabel.AddThemeFontSizeOverride("font_size", 12);
        nativeBox.AddChild(_nativeModuleStatusLabel);

        AddSettingRow(
            exportBox,
            categoryIndex: 2,
            Loc.T("settings.native_module_label"),
            Loc.T("settings.native_module_desc"),
            nativeBox,
            "native c++ gdextension libav avcodec sph fluid liquid solver video encoder");

        _defaultProjectFpsOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _defaultProjectFpsOption.AddItem(Loc.T("settings.project_fps_24"), 24);
        _defaultProjectFpsOption.AddItem(Loc.T("settings.project_fps_30"), 30);
        _defaultProjectFpsOption.AddItem(Loc.T("settings.project_fps_60"), 60);
        _defaultProjectFpsOption.ItemSelected += _ => CommitFromUi();
        AddSettingRow(
            exportBox,
            categoryIndex: 2,
            Loc.T("settings.default_fps_label"),
            Loc.T("settings.default_fps_desc"),
            _defaultProjectFpsOption,
            "project export fps framerate 24 30 60");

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

        AddSettingRow(
            exportBox,
            categoryIndex: 2,
            Loc.T("settings.ffmpeg_label"),
            Loc.T("settings.ffmpeg_desc"),
            ffmpegBox,
            "ffmpeg executable binary path video encode mp4 webm mkv");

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

        AddSettingRow(
            exportBox,
            categoryIndex: 2,
            Loc.T("settings.blender_label"),
            Loc.T("settings.blender_desc"),
            blenderBox,
            "blender cycles photorealistic alembic fbx usd executable path");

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

        AddSettingRow(
            exportBox,
            categoryIndex: 2,
            Loc.T("settings.export_dir_label"),
            Loc.T("settings.export_dir_desc"),
            exportDirRow,
            "default export output folder directory path");

        _shortcutsPage = BuildShortcutsPage(pagesHost);
        _pluginsPage = BuildPluginsPage(pagesHost);
        _communityPage = BuildCommunityPage(pagesHost);
        _pages = [_graphicsPage, _workspacePage, _exportPage, _shortcutsPage, _pluginsPage, _communityPage];

        // Empty-search-result card
        _noResultsPanel = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel,
            Visible = false
        };
        var noResultsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        noResultsBox.AddThemeConstantOverride("separation", 8);
        _noResultsPanel.AddChild(noResultsBox);

        _noResultsLabel = new Label
        {
            Text = Loc.T("settings.search_no_results"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        noResultsBox.AddChild(_noResultsLabel);

        var clearSearchBtn = new Button
        {
            Text = Loc.T("settings.search_clear"),
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin
        };
        clearSearchBtn.Pressed += () =>
        {
            _searchEdit.Text = string.Empty;
            ApplySearchFilter();
            _searchEdit.GrabFocus();
        };
        noResultsBox.AddChild(clearSearchBtn);
        pagesHost.AddChild(_noResultsPanel);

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

        // Subtle visual corner resize grip + invisible 8-edge resize handles around _cardShell
        _resizeGrip = new ResizeGripControl();
        _cardShell.AddChild(_resizeGrip);
        BuildCardResizeHandles();

        Resized += ClampCardBoundsToViewport;

        RefreshTheme(palette);
        SelectCategory(0);
        SyncUiFromSettings(_store.Current);
    }

    public override void _EnterTree()
    {
        WorkspaceThemeManager.ThemeChanged += RefreshTheme;
        WorkspaceThemeManager.ThemesListChanged += OnThemesListChanged;
        RefreshTheme(WorkspaceThemeManager.CurrentPalette);
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= RefreshTheme;
        WorkspaceThemeManager.ThemesListChanged -= OnThemesListChanged;
    }

    private void OnThemesListChanged()
    {
        _suppressUiEvents = true;
        try
        {
            PopulateThemeOptions();
            var activeId = _store.Current.ThemeId;
            var themeIdx = _themeIds.FindIndex(id => string.Equals(id, activeId, StringComparison.OrdinalIgnoreCase));
            _themeOption.Selected = themeIdx >= 0 ? themeIdx : 0;
        }
        finally
        {
            _suppressUiEvents = false;
        }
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
        _searchEdit.RightIcon = WorkspaceIcons.Get(WorkspaceIconKind.Search, palette.TextMuted, 14);
        _resizeGrip.QueueRedraw();

        UpdateToolStatusLabels();
        RefreshPluginsPage();
    }

    private void UpdateToolStatusLabels()
    {
        UpdateFfmpegStatusLabel(_ffmpegPathEdit.Text);
        UpdateBlenderStatusLabel(_blenderPathEdit.Text);
        UpdateNativeModuleStatusLabel();
    }

    private void UpdateNativeModuleStatusLabel()
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var caps = NativeModuleRuntime.Capabilities;
        if (caps.IsLoaded)
        {
            _nativeModuleStatusLabel.Text = caps.HasLibavEncoder
                ? Loc.Format("settings.native_module_loaded_full", caps.LibavVersion)
                : Loc.T("settings.native_module_loaded_sph_only");
            WorkspaceThemeManager.SetLabelColor(_nativeModuleStatusLabel, palette.SeveritySuccess);
        }
        else
        {
            _nativeModuleStatusLabel.Text = Loc.T("settings.native_module_not_loaded");
            WorkspaceThemeManager.SetLabelColor(_nativeModuleStatusLabel, palette.TextMuted);
        }
    }

    public event Action<AppSettings>? SettingsChanged;
    public event Action? RestartRequested;
    public event Action<string, bool>? OpenThemeEditorRequested;

    public void ShowSettings(int? initialCategoryIndex = null)
    {
        CancelShortcutCapture();
        ClearPendingConflict();
        _searchEdit.Text = string.Empty;
        if (initialCategoryIndex is int catIdx)
            _activeCategory = Math.Clamp(catIdx, 0, _pages.Length - 1);
        ApplySearchFilter();
        _rightScroll.ScrollVertical = 0;
        SyncUiFromSettings(_store.Current);
        RefreshPluginsPage();
        TriggerHardwareProbe(_store.Current.FfmpegExecutablePath);
        Visible = true;
        if (!_hasPositionedCard)
            ResetCardToDefaultCenteredBounds();
        else
            ClampCardBoundsToViewport();
        MoveToFront();
    }

    public void HideSettings()
    {
        CancelShortcutCapture();
        ClearPendingConflict();
        Visible = false;
    }

    public void FocusSearchInput()
    {
        CancelShortcutCapture();
        _searchEdit.GrabFocus();
        _searchEdit.SelectAll();
    }

    /// <summary>
    /// Clears an active search filter if non-empty and returns <c>true</c>; otherwise returns <c>false</c>
    /// so <c>Escape</c> closes the Settings overlay.
    /// </summary>
    public bool TryClearSearchOnEscape()
    {
        if (string.IsNullOrWhiteSpace(_searchEdit.Text))
            return false;

        _searchEdit.Text = string.Empty;
        ApplySearchFilter();
        return true;
    }

    private void OnCategoryTabClicked(int index)
    {
        CancelShortcutCapture();
        if (!string.IsNullOrWhiteSpace(_searchEdit.Text))
            _searchEdit.Text = string.Empty;

        SelectCategory(index);
    }

    private void SelectCategory(int index)
    {
        _activeCategory = Math.Clamp(index, 0, _pages.Length - 1);
        for (var i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = i == _activeCategory;
            _categoryButtons[i].ButtonPressed = i == _activeCategory;
            _categoryButtons[i].Text = _categoryBaseNames[i];
        }

        foreach (var entry in _settingEntries)
            entry.RowControl.Visible = true;

        SetShortcutGroupHeadersVisible(true);
        _noResultsPanel.Visible = false;
        _searchCountLabel.Visible = false;
        _rightScroll.ScrollVertical = 0;
    }

    private void ApplySearchFilter()
    {
        var query = _searchEdit.Text.Trim();
        if (string.IsNullOrEmpty(query))
        {
            SelectCategory(_activeCategory);
            return;
        }

        SetShortcutGroupHeadersVisible(false);
        var tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var perCategoryCounts = new int[_pages.Length];
        var totalMatches = 0;

        foreach (var entry in _settingEntries)
        {
            var matched = true;
            foreach (var token in tokens)
            {
                if (!entry.Title.Contains(token, StringComparison.OrdinalIgnoreCase) &&
                    !entry.Description.Contains(token, StringComparison.OrdinalIgnoreCase) &&
                    !entry.CategoryName.Contains(token, StringComparison.OrdinalIgnoreCase) &&
                    !entry.Keywords.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    matched = false;
                    break;
                }
            }

            entry.RowControl.Visible = matched;
            if (matched)
            {
                perCategoryCounts[entry.CategoryIndex]++;
                totalMatches++;
            }
        }

        for (var i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = perCategoryCounts[i] > 0;
            _categoryButtons[i].ButtonPressed = false;
            _categoryButtons[i].Text = $"{_categoryBaseNames[i]} ({perCategoryCounts[i]})";
        }

        _noResultsPanel.Visible = totalMatches == 0;
        if (totalMatches == 0)
            _noResultsLabel.Text = Loc.Format("settings.search_no_results_query", query);

        _searchCountLabel.Text = Loc.Format("settings.search_matches", totalMatches);
        _searchCountLabel.Visible = true;
        _rightScroll.ScrollVertical = 0;
    }

    private void AddSettingRow(
        VBoxContainer page,
        int categoryIndex,
        string labelText,
        string description,
        Control control,
        string keywords)
    {
        var row = MakeSettingRow(labelText, description, control);
        page.AddChild(row);
        _settingEntries.Add(new SettingItemEntry(
            categoryIndex,
            _categoryBaseNames[categoryIndex],
            labelText,
            description,
            keywords,
            row));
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
            var display = WorkspaceThemeManager.GetDisplayName(theme);
            if (!theme.IsBuiltIn)
                display = Loc.Format("theme.custom_suffix", display);
            _themeOption.AddItem(display, index++);
        }
    }

    private string GetSelectedThemeId() =>
        _themeOption.Selected >= 0 && _themeOption.Selected < _themeIds.Count
            ? _themeIds[_themeOption.Selected]
            : _store.Current.ThemeId;

    private void BrowseAndImportTheme()
    {
        OpenPicker(
            title: Loc.T("theme_editor.import_dialog_title"),
            mode: FileDialog.FileModeEnum.OpenFile,
            initialDir: WorkspaceThemeManager.UserThemesDirectory,
            filters: ["*.mrtheme.json ; Modular Render Theme", "*.json ; JSON Theme"],
            defaultFileName: null,
            onSelected: path =>
            {
                var library = new UserThemeLibrary(WorkspaceThemeManager.UserThemesDirectory);
                var result = library.ImportThemeFile(path, overwriteExisting: false);
                if (!result.Succeeded || result.Theme is null)
                {
                    SetThemeStatusMessage(Loc.Format("theme_editor.error_import_failed", string.Join(" ", result.Errors)), isError: true);
                    return;
                }

                WorkspaceThemeManager.RegisterTheme(result.Theme);
                var saved = _store.Save(_store.Current with { ThemeId = result.Theme.Id });
                SyncUiFromSettings(saved);
                SettingsChanged?.Invoke(saved);
                SetThemeStatusMessage(Loc.Format("theme_editor.status_imported", result.Theme.Name), isError: false);
            });
    }

    private void BrowseAndExportTheme()
    {
        var selectedId = GetSelectedThemeId();
        if (!WorkspaceThemeManager.TryGetDefinition(selectedId, out var def))
            def = BuiltInWorkspaceThemes.Dark;

        var slug = UserThemeLibrary.SanitizeThemeId(def.Id);
        if (string.IsNullOrEmpty(slug))
            slug = "custom-theme";

        OpenPicker(
            title: Loc.T("theme_editor.export_dialog_title"),
            mode: FileDialog.FileModeEnum.SaveFile,
            initialDir: WorkspaceThemeManager.UserThemesDirectory,
            filters: ["*.mrtheme.json ; Modular Render Theme", "*.json ; JSON Theme"],
            defaultFileName: $"{slug}{UserThemeLibrary.ThemeFileExtension}",
            onSelected: path =>
            {
                try
                {
                    var dest = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                        ? path
                        : $"{path}{UserThemeLibrary.ThemeFileExtension}";
                    UserThemeLibrary.ExportThemeFile(def, dest, includeAllTokens: false);
                    SetThemeStatusMessage(Loc.Format("theme_editor.status_exported", Path.GetFileName(dest)), isError: false);
                }
                catch (Exception ex)
                {
                    SetThemeStatusMessage(Loc.Format("theme_editor.error_export_failed", ex.Message), isError: true);
                }
            });
    }

    private void ReloadUserThemes()
    {
        var result = WorkspaceThemeManager.LoadUserThemes();
        var customCount = result.Themes.Count(t => !t.IsBuiltIn);
        OnThemesListChanged();
        SetThemeStatusMessage(
            result.Warnings.Count == 0
                ? Loc.Format("theme_editor.status_reloaded", customCount)
                : Loc.Format("theme_editor.status_reloaded_warnings", customCount, result.Warnings.Count),
            isError: false);
    }

    private void SetThemeStatusMessage(string message, bool isError)
    {
        _themeStatusLabel.Text = message;
        _themeStatusLabel.Visible = !string.IsNullOrWhiteSpace(message);
        var palette = WorkspaceThemeManager.CurrentPalette;
        WorkspaceThemeManager.SetLabelColor(_themeStatusLabel, isError ? palette.SeverityError : palette.SeveritySuccess);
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
            SelectClosestOrbitSensitivity(settings.ViewportOrbitSensitivity);
            _invertOrbitYCheck.ButtonPressed = settings.InvertViewportOrbitY;
            _showSelectionHighlightCheck.ButtonPressed = settings.ShowSelectionHighlight;

            PopulateThemeOptions();
            var themeIdx = _themeIds.FindIndex(id => string.Equals(id, settings.ThemeId, StringComparison.OrdinalIgnoreCase));
            _themeOption.Selected = themeIdx >= 0 ? themeIdx : 0;

            _integratedTitleBarCheck.ButtonPressed = settings.UseIntegratedTitleBar;
            _showLauncherCheck.ButtonPressed = settings.ShowLauncherOnStartup;
            _nativeDialogsCheck.ButtonPressed = settings.UseNativeFileDialogs;
            _invertTimelineScrollCheck.ButtonPressed = settings.InvertTimelineScroll;
            _confirmExitCheck.ButtonPressed = settings.ConfirmUnsavedOnExit;
            _autoSaveEnabledCheck.ButtonPressed = settings.AutoSaveEnabled;
            _autoSaveIntervalSpin.Value = settings.AutoSaveIntervalMinutes;
            _autoSaveIntervalSpin.Editable = settings.AutoSaveEnabled;
            _autoSaveMaxBackupsSpin.Value = settings.AutoSaveMaxBackups;
            _autoSaveMaxBackupsSpin.Editable = settings.AutoSaveEnabled;
            _loopPlaybackDefaultCheck.ButtonPressed = settings.LoopPlaybackByDefault;
            _defaultGhostsCheck.ButtonPressed = settings.ShowTransitionGhostsByDefault;
            _showPropGizmosCheck.ButtonPressed = settings.ShowPropAnchorGizmos;
            _graphSnapCheck.ButtonPressed = settings.SceneFlowSnapToGrid;
            SelectOptionById(_graphGridStepOption, settings.SceneFlowGridStep, fallbackIndex: 1);
            SelectOptionById(_maxUndoOption, settings.MaxUndoHistoryDepth, fallbackIndex: 2);

            var localeIdx = _localeCodes.FindIndex(c => string.Equals(c, settings.LocaleCode, StringComparison.OrdinalIgnoreCase));
            _localeOption.Selected = localeIdx >= 0 ? localeIdx : 0;

            _uncapExportFpsCheck.ButtonPressed = settings.UncapFpsDuringExport;
            _preferNativeLibavCheck.ButtonPressed = settings.PreferNativeLibavEncoder;
            if (_showNsfwCommunityCheck is not null)
                _showNsfwCommunityCheck.ButtonPressed = settings.ShowNsfwCommunityContent;
            _asyncExportCheck.ButtonPressed = settings.AsyncExportPipeline;
            _asyncQueueCapacitySpin.Value = settings.AsyncExportQueueCapacity;
            _asyncQueueCapacitySpin.Editable = settings.AsyncExportPipeline;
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
            SyncShortcutsUiFromSettings(settings);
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
            ViewportOrbitSensitivity = _orbitSensitivityOption.GetSelectedId() / 100f,
            InvertViewportOrbitY = _invertOrbitYCheck.ButtonPressed,
            ShowSelectionHighlight = _showSelectionHighlightCheck.ButtonPressed,
            UseIntegratedTitleBar = _integratedTitleBarCheck.ButtonPressed,
            ShowLauncherOnStartup = _showLauncherCheck.ButtonPressed,
            UseNativeFileDialogs = _nativeDialogsCheck.ButtonPressed,
            InvertTimelineScroll = _invertTimelineScrollCheck.ButtonPressed,
            ConfirmUnsavedOnExit = _confirmExitCheck.ButtonPressed,
            AutoSaveEnabled = _autoSaveEnabledCheck.ButtonPressed,
            AutoSaveIntervalMinutes = (int)Math.Round(_autoSaveIntervalSpin.Value),
            AutoSaveMaxBackups = (int)Math.Round(_autoSaveMaxBackupsSpin.Value),
            LoopPlaybackByDefault = _loopPlaybackDefaultCheck.ButtonPressed,
            ShowTransitionGhostsByDefault = _defaultGhostsCheck.ButtonPressed,
            ShowPropAnchorGizmos = _showPropGizmosCheck.ButtonPressed,
            SceneFlowSnapToGrid = _graphSnapCheck.ButtonPressed,
            SceneFlowGridStep = _graphGridStepOption.GetSelectedId(),
            MaxUndoHistoryDepth = _maxUndoOption.GetSelectedId(),
            LocaleCode = selectedLocale,
            ThemeId = selectedTheme,
            KeyBindings = new KeyBindingOverrides(_store.Current.KeyBindings),
            FfmpegExecutablePath = _ffmpegPathEdit.Text.Trim(),
            BlenderExecutablePath = _blenderPathEdit.Text.Trim(),
            DefaultProjectFps = _defaultProjectFpsOption.GetSelectedId(),
            DefaultExportDirectory = _defaultExportDirEdit.Text.Trim(),
            UncapFpsDuringExport = _uncapExportFpsCheck.ButtonPressed,
            PreferNativeLibavEncoder = _preferNativeLibavCheck.ButtonPressed,
            ShowNsfwCommunityContent = _showNsfwCommunityCheck?.ButtonPressed ?? false,
            AsyncExportPipeline = _asyncExportCheck.ButtonPressed,
            PreferredVideoEncoder = (VideoEncoderBackend)_videoEncoderOption.GetSelectedId(),
            AsyncExportQueueCapacity = (int)Math.Round(_asyncQueueCapacitySpin.Value)
        };

        _autoSaveIntervalSpin.Editable = updated.AutoSaveEnabled;
        _autoSaveMaxBackupsSpin.Editable = updated.AutoSaveEnabled;
        _asyncQueueCapacitySpin.Editable = updated.AsyncExportPipeline;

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
        CancelShortcutCapture();
        ClearPendingConflict();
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

    private void OpenPicker(
        string title,
        FileDialog.FileModeEnum mode,
        string? initialDir,
        Action<string> onSelected,
        string[]? filters = null,
        string? defaultFileName = null)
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

        if (filters is { Length: > 0 })
            dialog.Filters = filters;

        if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
            dialog.CurrentDir = initialDir;

        if (!string.IsNullOrWhiteSpace(defaultFileName))
            dialog.CurrentFile = defaultFileName;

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

    private void SelectClosestOrbitSensitivity(float sensitivity)
    {
        var target = (int)MathF.Round(sensitivity * 100f);
        var bestIdx = 2; // 1.0x default
        var bestDelta = int.MaxValue;
        for (var i = 0; i < _orbitSensitivityOption.ItemCount; i++)
        {
            var id = _orbitSensitivityOption.GetItemId(i);
            var delta = Math.Abs(id - target);
            if (delta < bestDelta)
            {
                bestDelta = delta;
                bestIdx = i;
            }
        }

        _orbitSensitivityOption.Selected = bestIdx;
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

    private void ResetCardToDefaultCenteredBounds()
    {
        var viewportSize = Size.X > 100f && Size.Y > 100f ? Size : GetViewportRect().Size;
        var maxW = MathF.Max(MinCardWidth, viewportSize.X - (ViewportMarginX * 2f));
        var maxH = MathF.Max(MinCardHeight, viewportSize.Y - ViewportMarginTop - ViewportMarginBottom);
        var targetW = MathF.Min(DefaultCardWidth, maxW);
        var targetH = MathF.Min(DefaultCardHeight, maxH);
        var posX = MathF.Max(ViewportMarginX, (viewportSize.X - targetW) * 0.5f);
        var posY = MathF.Max(ViewportMarginTop, ViewportMarginTop + ((viewportSize.Y - ViewportMarginTop - ViewportMarginBottom - targetH) * 0.5f));

        _cardShell.Size = new Vector2(targetW, targetH);
        _cardShell.Position = new Vector2(posX, posY);
        _hasPositionedCard = true;
    }

    private void ClampCardBoundsToViewport()
    {
        if (!_hasPositionedCard)
            return;

        var viewportSize = Size.X > 100f && Size.Y > 100f ? Size : GetViewportRect().Size;
        var availW = MathF.Max(320f, viewportSize.X - (ViewportMarginX * 2f));
        var availH = MathF.Max(240f, viewportSize.Y - ViewportMarginTop - ViewportMarginBottom);
        var minW = MathF.Min(MinCardWidth, availW);
        var minH = MathF.Min(MinCardHeight, availH);

        var w = Math.Clamp(_cardShell.Size.X, minW, availW);
        var h = Math.Clamp(_cardShell.Size.Y, minH, availH);
        var x = Math.Clamp(_cardShell.Position.X, ViewportMarginX, MathF.Max(ViewportMarginX, viewportSize.X - ViewportMarginX - w));
        var y = Math.Clamp(_cardShell.Position.Y, ViewportMarginTop, MathF.Max(ViewportMarginTop, viewportSize.Y - ViewportMarginBottom - h));

        _cardShell.Size = new Vector2(w, h);
        _cardShell.Position = new Vector2(x, y);
    }

    private void HandleHeaderDragInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
        {
            if (mb.Pressed)
            {
                _draggingCard = true;
                _cardDragOffset = GetLocalMousePosition() - _cardShell.Position;
                AcceptEvent();
            }
            else if (_draggingCard)
            {
                _draggingCard = false;
                AcceptEvent();
            }
        }
        else if (_draggingCard && @event is InputEventMouseMotion)
        {
            var mouse = GetLocalMousePosition();
            _cardShell.Position = mouse - _cardDragOffset;
            ClampCardBoundsToViewport();
            AcceptEvent();
        }
    }

    private void BuildCardResizeHandles()
    {
        AddCardResizeStrip("CardResizeLeft", CardResizeEdges.Left, CursorShape.Hsize,
            0f, 0f, 0f, 1f, 0f, ResizeCornerSize, ResizeEdgeSize, -ResizeCornerSize);
        AddCardResizeStrip("CardResizeRight", CardResizeEdges.Right, CursorShape.Hsize,
            1f, 0f, 1f, 1f, -ResizeEdgeSize, ResizeCornerSize, 0f, -ResizeCornerSize);
        AddCardResizeStrip("CardResizeTop", CardResizeEdges.Top, CursorShape.Vsize,
            0f, 0f, 1f, 0f, ResizeCornerSize, 0f, -ResizeCornerSize, ResizeEdgeSize);
        AddCardResizeStrip("CardResizeBottom", CardResizeEdges.Bottom, CursorShape.Vsize,
            0f, 1f, 1f, 1f, ResizeCornerSize, -ResizeEdgeSize, -ResizeCornerSize, 0f);

        AddCardResizeStrip("CardResizeTopLeft", CardResizeEdges.Left | CardResizeEdges.Top, CursorShape.Fdiagsize,
            0f, 0f, 0f, 0f, 0f, 0f, ResizeCornerSize, ResizeCornerSize);
        AddCardResizeStrip("CardResizeTopRight", CardResizeEdges.Right | CardResizeEdges.Top, CursorShape.Bdiagsize,
            1f, 0f, 1f, 0f, -ResizeCornerSize, 0f, 0f, ResizeCornerSize);
        AddCardResizeStrip("CardResizeBottomLeft", CardResizeEdges.Left | CardResizeEdges.Bottom, CursorShape.Bdiagsize,
            0f, 1f, 0f, 1f, 0f, -ResizeCornerSize, ResizeCornerSize, 0f);
        AddCardResizeStrip("CardResizeBottomRight", CardResizeEdges.Right | CardResizeEdges.Bottom, CursorShape.Fdiagsize,
            1f, 1f, 1f, 1f, -ResizeCornerSize, -ResizeCornerSize, 0f, 0f);
    }

    private void AddCardResizeStrip(
        string name,
        CardResizeEdges edges,
        CursorShape cursor,
        float anchorLeft,
        float anchorTop,
        float anchorRight,
        float anchorBottom,
        float offLeft,
        float offTop,
        float offRight,
        float offBottom)
    {
        var strip = new Control
        {
            Name = name,
            AnchorLeft = anchorLeft,
            AnchorTop = anchorTop,
            AnchorRight = anchorRight,
            AnchorBottom = anchorBottom,
            OffsetLeft = offLeft,
            OffsetTop = offTop,
            OffsetRight = offRight,
            OffsetBottom = offBottom,
            MouseFilter = MouseFilterEnum.Stop,
            MouseDefaultCursorShape = cursor
        };

        strip.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
            {
                if (mb.Pressed)
                {
                    _activeResizeEdges = edges;
                    _resizeStartMouse = GetLocalMousePosition();
                    _resizeStartPos = _cardShell.Position;
                    _resizeStartSize = _cardShell.Size;
                    strip.AcceptEvent();
                }
                else if (_activeResizeEdges != CardResizeEdges.None)
                {
                    _activeResizeEdges = CardResizeEdges.None;
                    strip.AcceptEvent();
                }
            }
            else if (_activeResizeEdges != CardResizeEdges.None && @event is InputEventMouseMotion)
            {
                ApplyCardResize(GetLocalMousePosition());
                strip.AcceptEvent();
            }
        };

        _cardShell.AddChild(strip);
    }

    private void ApplyCardResize(Vector2 currentMouse)
    {
        var viewportSize = Size.X > 100f && Size.Y > 100f ? Size : GetViewportRect().Size;
        var minX = ViewportMarginX;
        var minY = ViewportMarginTop;
        var maxRight = viewportSize.X - ViewportMarginX;
        var maxBottom = viewportSize.Y - ViewportMarginBottom;
        var minW = MathF.Min(MinCardWidth, MathF.Max(320f, maxRight - minX));
        var minH = MathF.Min(MinCardHeight, MathF.Max(240f, maxBottom - minY));

        var delta = currentMouse - _resizeStartMouse;
        var left = _resizeStartPos.X;
        var top = _resizeStartPos.Y;
        var right = _resizeStartPos.X + _resizeStartSize.X;
        var bottom = _resizeStartPos.Y + _resizeStartSize.Y;

        if (_activeResizeEdges.HasFlag(CardResizeEdges.Left))
            left = Math.Clamp(_resizeStartPos.X + delta.X, minX, right - minW);

        if (_activeResizeEdges.HasFlag(CardResizeEdges.Right))
            right = Math.Clamp(_resizeStartPos.X + _resizeStartSize.X + delta.X, left + minW, maxRight);

        if (_activeResizeEdges.HasFlag(CardResizeEdges.Top))
            top = Math.Clamp(_resizeStartPos.Y + delta.Y, minY, bottom - minH);

        if (_activeResizeEdges.HasFlag(CardResizeEdges.Bottom))
            bottom = Math.Clamp(_resizeStartPos.Y + _resizeStartSize.Y + delta.Y, top + minH, maxBottom);

        _cardShell.Position = new Vector2(left, top);
        _cardShell.Size = new Vector2(right - left, bottom - top);
    }

    private sealed partial class ResizeGripControl : Control
    {
        public ResizeGripControl()
        {
            Name = "SettingsResizeGrip";
            AnchorLeft = 1f;
            AnchorTop = 1f;
            AnchorRight = 1f;
            AnchorBottom = 1f;
            OffsetLeft = -16f;
            OffsetTop = -16f;
            OffsetRight = -3f;
            OffsetBottom = -3f;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            var c = WorkspaceThemeManager.CurrentPalette.TextMuted;
            var lineColor = new Color(c.R, c.G, c.B, 0.55f);
            DrawLine(new Vector2(Size.X - 3f, Size.Y - 11f), new Vector2(Size.X - 11f, Size.Y - 3f), lineColor, 1.3f, antialiased: true);
            DrawLine(new Vector2(Size.X - 3f, Size.Y - 7f), new Vector2(Size.X - 7f, Size.Y - 3f), lineColor, 1.3f, antialiased: true);
        }
    }
}
