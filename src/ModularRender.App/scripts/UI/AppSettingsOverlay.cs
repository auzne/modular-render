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
    private readonly CheckBox _showLauncherCheck;
    private readonly CheckBox _nativeDialogsCheck;
    private readonly CheckBox _invertTimelineScrollCheck;
    private readonly CheckBox _confirmExitCheck;
    private readonly CheckBox _defaultGhostsCheck;
    private readonly CheckBox _showPropGizmosCheck;
    private readonly OptionButton _localeOption;
    private readonly List<string> _localeCodes = [];

    // Export & Tools
    private readonly OptionButton _videoEncoderOption;
    private readonly CheckBox _asyncExportCheck;
    private readonly LineEdit _ffmpegPathEdit;
    private readonly Label _ffmpegDetectLabel;
    private readonly OptionButton _defaultProjectFpsOption;
    private readonly LineEdit _defaultExportDirEdit;
    private readonly CheckBox _uncapExportFpsCheck;
    private string? _probingFfmpegPath;

    // Footer
    private readonly Button _restartNowButton;
    private FileDialog? _pickerDialog;
    private bool _suppressUiEvents;

    public AppSettingsOverlay(AppSettingsStore store, string appVersion)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "0.15.1" : appVersion;
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
        _runningMethodRaw = QueryCurrentRenderingMethod();
        _runningBackend = AppSettings.FromGodotRenderingMethod(_runningMethodRaw);

        Name = "AppSettingsOverlay";
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;

        var palette = WorkspaceThemeManager.CurrentPalette;

        // Dimmed backdrop covering the workspace or launcher underneath
        var backdrop = new ColorRect
        {
            Color = new Color(0.03f, 0.04f, 0.06f, 0.80f),
            MouseFilter = MouseFilterEnum.Stop
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Stop };
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);

        var card = new PanelContainer
        {
            CustomMinimumSize = new Vector2(880, 580),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        card.AddThemeStyleboxOverride(
            "panel",
            WorkspaceThemeManager.CreateFlatBox(
                palette.SurfacePanel,
                palette.BorderStrong,
                borderWidth: 1,
                cornerRadius: 8,
                padH: 24,
                padV: 20));
        center.AddChild(card);

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        rootVBox.AddThemeConstantOverride("separation", 14);
        card.AddChild(rootVBox);

        // 1. Header
        var headerRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        headerRow.AddThemeConstantOverride("separation", 12);
        rootVBox.AddChild(headerRow);

        var titleCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        titleCol.AddThemeConstantOverride("separation", 3);
        headerRow.AddChild(titleCol);

        var titleLabel = new Label
        {
            Text = Loc.T("settings.title", "Settings"),
            Modulate = palette.TextPrimary
        };
        titleLabel.AddThemeFontSizeOverride("font_size", 24);
        titleCol.AddChild(titleLabel);

        var subtitleLabel = new Label
        {
            Text = Loc.T("settings.subtitle", "Software-wide graphics, workspace, and export preferences"),
            Modulate = palette.TextSecondary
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
            Text = Loc.FormatFallback("launcher.version_badge", "Version {0}", _appVersion),
            HorizontalAlignment = HorizontalAlignment.Right,
            Modulate = palette.TextMuted
        });

        _activeRendererLabel = new Label
        {
            Text = FormatActiveRendererBadge(),
            HorizontalAlignment = HorizontalAlignment.Right,
            Modulate = palette.AccentHover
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

        var sidebarPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(205, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        sidebarPanel.AddThemeStyleboxOverride(
            "panel",
            WorkspaceThemeManager.CreateFlatBox(
                palette.SurfaceElevated,
                palette.BorderSubtle,
                borderWidth: 1,
                cornerRadius: 6,
                padH: 8,
                padV: 10));
        bodyRow.AddChild(sidebarPanel);

        var sidebarVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        sidebarVBox.AddThemeConstantOverride("separation", 6);
        sidebarPanel.AddChild(sidebarVBox);

        _graphicsTabBtn = CreateCategoryButton(Loc.T("settings.cat_graphics", "Graphics & Viewport"));
        _workspaceTabBtn = CreateCategoryButton(Loc.T("settings.cat_workspace", "Workspace & Controls"));
        _exportTabBtn = CreateCategoryButton(Loc.T("settings.cat_export", "Export & Tools"));
        _graphicsTabBtn.Pressed += () => SelectCategory(0);
        _workspaceTabBtn.Pressed += () => SelectCategory(1);
        _exportTabBtn.Pressed += () => SelectCategory(2);
        sidebarVBox.AddChild(_graphicsTabBtn);
        sidebarVBox.AddChild(_workspaceTabBtn);
        sidebarVBox.AddChild(_exportTabBtn);

        sidebarVBox.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        var settingsPathHint = new Label
        {
            Text = Loc.T("settings.saved_automatically", "Changes are saved automatically."),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = palette.TextMuted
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

        graphicsBox.AddChild(MakeSectionHeader(Loc.T("settings.graphics_section", "Graphics & Viewport")));

        _backendOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _backendOption.AddItem(Loc.T("settings.backend_vulkan", "Vulkan — Forward+ (Default / Recommended)"), (int)GraphicsBackendMode.Vulkan);
        _backendOption.AddItem(Loc.T("settings.backend_opengl", "OpenGL — Compatibility (Fallback for older GPUs / VMs)"), (int)GraphicsBackendMode.OpenGL);
        _backendOption.ItemSelected += _ => CommitFromUi();
        graphicsBox.AddChild(MakeSettingRow(
            Loc.T("settings.backend_label", "Graphics Backend"),
            Loc.T("settings.backend_desc", "Choose between Godot's Forward+ Vulkan renderer or Compatibility OpenGL renderer. Applied on next launch via override.cfg."),
            _backendOption));

        _restartBanner = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _restartBanner.AddThemeStyleboxOverride(
            "panel",
            WorkspaceThemeManager.CreateFlatBox(
                new Color(0.24f, 0.19f, 0.08f, 1.0f),
                palette.SeverityWarning,
                borderWidth: 1,
                cornerRadius: 5,
                padH: 12,
                padV: 8));
        _restartBannerLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = palette.SeverityWarning
        };
        _restartBanner.AddChild(_restartBannerLabel);
        graphicsBox.AddChild(_restartBanner);

        _msaaOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _msaaOption.AddItem(Loc.T("settings.msaa_off", "Off (Fastest)"), (int)ViewportMsaaLevel.Off);
        _msaaOption.AddItem(Loc.T("settings.msaa_2x", "2x MSAA (Balanced)"), (int)ViewportMsaaLevel.Msaa2x);
        _msaaOption.AddItem(Loc.T("settings.msaa_4x", "4x MSAA (High Quality)"), (int)ViewportMsaaLevel.Msaa4x);
        _msaaOption.AddItem(Loc.T("settings.msaa_8x", "8x MSAA (Ultra)"), (int)ViewportMsaaLevel.Msaa8x);
        _msaaOption.ItemSelected += _ => CommitFromUi();
        graphicsBox.AddChild(MakeSettingRow(
            Loc.T("settings.msaa_label", "3D Anti-Aliasing (MSAA)"),
            Loc.T("settings.msaa_desc", "Controls multisample anti-aliasing for both the interactive 3D viewport and deterministic exports."),
            _msaaOption));

        _vsyncCheck = new CheckBox { Text = Loc.T("settings.vsync_check", "Enable Vertical Sync (VSync)") };
        _vsyncCheck.Toggled += _ => CommitFromUi();
        graphicsBox.AddChild(MakeSettingRow(
            Loc.T("settings.vsync_label", "Display VSync"),
            Loc.T("settings.vsync_desc", "Prevents screen tearing during interactive playback. Can be temporarily bypassed during export in Export & Tools."),
            _vsyncCheck));

        _maxFpsOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _maxFpsOption.AddItem(Loc.T("settings.fps_unlimited", "Unlimited (0)"), 0);
        _maxFpsOption.AddItem("30 FPS", 30);
        _maxFpsOption.AddItem("60 FPS", 60);
        _maxFpsOption.AddItem("120 FPS", 120);
        _maxFpsOption.AddItem("144 FPS", 144);
        _maxFpsOption.ItemSelected += _ => CommitFromUi();
        graphicsBox.AddChild(MakeSettingRow(
            Loc.T("settings.max_fps_label", "Viewport Max FPS"),
            Loc.T("settings.max_fps_desc", "Optional frame-rate cap to reduce laptop/GPU heat during idle editing."),
            _maxFpsOption));

        _defaultLookbookOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var preset in LookbookPresetCatalog.AllPresets)
            _defaultLookbookOption.AddItem($"{preset.DisplayName} [{preset.Tier}]", (int)preset.Id);
        _defaultLookbookOption.ItemSelected += _ => CommitFromUi();
        graphicsBox.AddChild(MakeSettingRow(
            Loc.T("settings.default_lookbook_label", "Default Lookbook Preset"),
            Loc.T("settings.default_lookbook_desc", "Starting lighting and shading style used when creating a New Empty Project."),
            _defaultLookbookOption));

        // --- Page 1: Workspace & Controls ---
        var workspaceBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        workspaceBox.AddThemeConstantOverride("separation", 12);
        pagesHost.AddChild(workspaceBox);
        _workspacePage = workspaceBox;

        workspaceBox.AddChild(MakeSectionHeader(Loc.T("settings.workspace_section", "Workspace & Controls")));

        _showLauncherCheck = new CheckBox { Text = Loc.T("settings.show_launcher_check", "Show Project Launcher window on startup") };
        _showLauncherCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.show_launcher_label", "Startup Behavior"),
            Loc.T("settings.show_launcher_desc", "When unchecked, Modular Render opens straight into the workspace."),
            _showLauncherCheck));

        _confirmExitCheck = new CheckBox { Text = Loc.T("settings.confirm_exit_check", "Prompt to save unsaved changes before closing") };
        _confirmExitCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.confirm_exit_label", "Unsaved Changes Guard"),
            Loc.T("settings.confirm_exit_desc", "Protects against accidental data loss when closing the window with unsaved edits."),
            _confirmExitCheck));

        _invertTimelineScrollCheck = new CheckBox { Text = Loc.T("settings.invert_scroll_check", "Scroll timeline horizontally by default (Shift + Wheel for vertical)") };
        _invertTimelineScrollCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.invert_scroll_label", "Timeline Mouse Wheel"),
            Loc.T("settings.invert_scroll_desc", "Default behavior scrolls tracks vertically and uses Shift + Wheel to pan horizontally along time."),
            _invertTimelineScrollCheck));

        _nativeDialogsCheck = new CheckBox { Text = Loc.T("settings.native_dialogs_check", "Use operating system native file dialogs") };
        _nativeDialogsCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.native_dialogs_label", "File Pickers"),
            Loc.T("settings.native_dialogs_desc", "Disable if your desktop environment has issues with native OS file chooser portals."),
            _nativeDialogsCheck));

        _showPropGizmosCheck = new CheckBox { Text = Loc.T("settings.prop_gizmos_check", "Show 3D prop anchor gizmos in viewport") };
        _showPropGizmosCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.prop_gizmos_label", "Viewport Gizmos"),
            Loc.T("settings.prop_gizmos_desc", "Displays interaction seat/grip anchor markers on scene props during editing (always hidden in exports)."),
            _showPropGizmosCheck));

        _defaultGhostsCheck = new CheckBox { Text = Loc.T("settings.default_ghosts_check", "Enable Transition Ghosts (onion-skin) on project load") };
        _defaultGhostsCheck.Toggled += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.default_ghosts_label", "Transition Ghosts"),
            Loc.T("settings.default_ghosts_desc", "Sets the initial state of the viewport Transition Ghosts toggle (hotkey: O)."),
            _defaultGhostsCheck));

        _localeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateLocaleOptions();
        _localeOption.ItemSelected += _ => CommitFromUi();
        workspaceBox.AddChild(MakeSettingRow(
            Loc.T("settings.language_label", "Interface Language"),
            Loc.T("settings.language_desc", "Select from embedded or community locale packs (reopen/restart to refresh all existing UI labels)."),
            _localeOption));

        // --- Page 2: Export & Tools ---
        var exportBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        exportBox.AddThemeConstantOverride("separation", 12);
        pagesHost.AddChild(exportBox);
        _exportPage = exportBox;

        exportBox.AddChild(MakeSectionHeader(Loc.T("settings.export_section", "Export & Tools")));

        _uncapExportFpsCheck = new CheckBox { Text = Loc.T("settings.uncap_export_check", "Disable VSync & FPS cap during deterministic export (Recommended)") };
        _uncapExportFpsCheck.Toggled += _ => CommitFromUi();
        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.uncap_export_label", "Uncap Render Speed"),
            Loc.T("settings.uncap_export_desc", "Temporarily lifts VSync and Max FPS while rendering video or image sequences so the GPU runs faster than 60 fps, restoring your settings afterward."),
            _uncapExportFpsCheck));

        _asyncExportCheck = new CheckBox { Text = Loc.T("settings.async_export_check", "Encode & save frames asynchronously on background threads (Recommended)") };
        _asyncExportCheck.Toggled += _ => CommitFromUi();
        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.async_export_label", "Async Export Queue"),
            Loc.T("settings.async_export_desc", "Buffers rendered frames in a bounded background queue so the GPU can render the next frame while FFmpeg or PNG/EXR compression runs concurrently."),
            _asyncExportCheck));

        _videoEncoderOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateCompatibleEncoders(_videoEncoderOption, capabilities: null, _store.Current.PreferredVideoEncoder);
        _videoEncoderOption.ItemSelected += _ => CommitFromUi();
        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.video_encoder_label", "Preferred Video Encoder"),
            Loc.T("settings.video_encoder_desc", "Offload H.264 / H.265 / VP9 encoding to your GPU media engine when supported, or force CPU software encoding for archival CRF consistency."),
            _videoEncoderOption));

        _defaultProjectFpsOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _defaultProjectFpsOption.AddItem("24 fps (Cinema)", 24);
        _defaultProjectFpsOption.AddItem("30 fps (Standard)", 30);
        _defaultProjectFpsOption.AddItem("60 fps (Smooth)", 60);
        _defaultProjectFpsOption.ItemSelected += _ => CommitFromUi();
        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.default_fps_label", "Default Project & Export FPS"),
            Loc.T("settings.default_fps_desc", "Default frame rate used for newly created projects and the Export dialog (unless overridden in Export)."),
            _defaultProjectFpsOption));

        var ffmpegBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        ffmpegBox.AddThemeConstantOverride("separation", 4);
        var ffmpegRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        ffmpegRow.AddThemeConstantOverride("separation", 6);
        _ffmpegPathEdit = new LineEdit
        {
            PlaceholderText = Loc.T("settings.ffmpeg_placeholder", "Auto-detect from PATH or MODULAR_RENDER_FFMPEG"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _ffmpegPathEdit.TextSubmitted += _ => CommitFromUi();
        _ffmpegPathEdit.FocusExited += CommitFromUi;
        var browseFfmpegBtn = new Button { Text = Loc.T("common.browse", "Browse...") };
        browseFfmpegBtn.Pressed += BrowseForFfmpeg;
        var clearFfmpegBtn = new Button { Text = Loc.T("common.clear", "Clear") };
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
            Modulate = palette.TextMuted
        };
        _ffmpegDetectLabel.AddThemeFontSizeOverride("font_size", 12);
        ffmpegBox.AddChild(_ffmpegDetectLabel);

        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.ffmpeg_label", "FFmpeg Executable"),
            Loc.T("settings.ffmpeg_desc", "Optional explicit path to ffmpeg / ffmpeg.exe used for MP4, WebM, and MKV video exports."),
            ffmpegBox));

        var exportDirRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        exportDirRow.AddThemeConstantOverride("separation", 6);
        _defaultExportDirEdit = new LineEdit
        {
            PlaceholderText = Loc.T("settings.export_dir_placeholder", "System Documents folder (default)"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _defaultExportDirEdit.TextSubmitted += _ => CommitFromUi();
        _defaultExportDirEdit.FocusExited += CommitFromUi;
        var browseExportDirBtn = new Button { Text = Loc.T("common.browse", "Browse...") };
        browseExportDirBtn.Pressed += BrowseForExportDirectory;
        var clearExportDirBtn = new Button { Text = Loc.T("common.clear", "Clear") };
        clearExportDirBtn.Pressed += () =>
        {
            _defaultExportDirEdit.Text = string.Empty;
            CommitFromUi();
        };
        exportDirRow.AddChild(_defaultExportDirEdit);
        exportDirRow.AddChild(browseExportDirBtn);
        exportDirRow.AddChild(clearExportDirBtn);

        exportBox.AddChild(MakeSettingRow(
            Loc.T("settings.export_dir_label", "Default Export Folder"),
            Loc.T("settings.export_dir_desc", "Initial folder used when opening Export for the first time or choosing a new output file."),
            exportDirRow));

        rootVBox.AddChild(new HSeparator());

        // 3. Footer
        var footerRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        footerRow.AddThemeConstantOverride("separation", 8);
        rootVBox.AddChild(footerRow);

        var resetBtn = new Button
        {
            Text = Loc.T("settings.reset_defaults", "Reset Defaults"),
            TooltipText = Loc.T("settings.reset_defaults_tooltip", "Restore all software settings to their recommended defaults")
        };
        resetBtn.Pressed += OnResetDefaultsPressed;
        footerRow.AddChild(resetBtn);

        var configDir = Path.GetDirectoryName(_store.SettingsFilePath) ?? AppPaths.GetConfigDirectory();
        var openFolderBtn = new Button
        {
            Text = Loc.T("settings.open_config_folder", "Open Config Folder"),
            TooltipText = configDir
        };
        openFolderBtn.Pressed += () => OpenConfigFolder(configDir);
        footerRow.AddChild(openFolderBtn);

        footerRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _restartNowButton = new Button
        {
            Text = Loc.T("settings.restart_now", "Restart Now"),
            TooltipText = Loc.T("settings.restart_now_tooltip", "Restart Modular Render immediately using the selected graphics backend"),
            Visible = false
        };
        _restartNowButton.AddThemeStyleboxOverride(
            "normal",
            WorkspaceThemeManager.CreateFlatBox(
                palette.AccentSoft,
                palette.BorderAccent,
                borderWidth: 1,
                cornerRadius: 4,
                padH: 12,
                padV: 5));
        _restartNowButton.Pressed += () => RestartRequested?.Invoke();
        footerRow.AddChild(_restartNowButton);

        var closeBtn = new Button { Text = Loc.T("common.close", "Close") };
        closeBtn.Pressed += HideSettings;
        footerRow.AddChild(closeBtn);

        SelectCategory(0);
        SyncUiFromSettings(_store.Current);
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
            _localeOption.AddItem("English (en)", 0);
            return;
        }

        for (var i = 0; i < locales.Count; i++)
        {
            var meta = locales[i];
            _localeCodes.Add(meta.LocaleCode);
            _localeOption.AddItem($"{meta.DisplayName} ({meta.LocaleCode})", i);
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
            _defaultExportDirEdit.Text = settings.DefaultExportDirectory ?? string.Empty;

            UpdateRestartBanner(settings.GraphicsBackend);
            UpdateFfmpegStatusLabel(settings.FfmpegExecutablePath);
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

        var selectedLocale = _localeOption.Selected >= 0 && _localeOption.Selected < _localeCodes.Count
            ? _localeCodes[_localeOption.Selected]
            : "en";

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
            FfmpegExecutablePath = _ffmpegPathEdit.Text.Trim(),
            DefaultProjectFps = _defaultProjectFpsOption.GetSelectedId(),
            DefaultExportDirectory = _defaultExportDirEdit.Text.Trim(),
            UncapFpsDuringExport = _uncapExportFpsCheck.ButtonPressed,
            AsyncExportPipeline = _asyncExportCheck.ButtonPressed,
            PreferredVideoEncoder = (VideoEncoderBackend)_videoEncoderOption.GetSelectedId(),
            AsyncExportQueueCapacity = _store.Current.AsyncExportQueueCapacity
        };

        var saved = _store.Save(updated);
        UpdateRestartBanner(saved.GraphicsBackend);
        UpdateFfmpegStatusLabel(saved.FfmpegExecutablePath);
        TriggerHardwareProbe(saved.FfmpegExecutablePath);
        SettingsChanged?.Invoke(saved);
    }

    private void OnResetDefaultsPressed()
    {
        var saved = _store.ResetToDefaults();
        SyncUiFromSettings(saved);
        SettingsChanged?.Invoke(saved);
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

    private void UpdateRestartBanner(GraphicsBackendMode selectedBackend)
    {
        var needsRestart = !_isHeadless && _runningBackend is GraphicsBackendMode live && live != selectedBackend;
        _restartBanner.Visible = needsRestart;
        _restartNowButton.Visible = needsRestart;

        if (needsRestart)
        {
            var targetName = selectedBackend == GraphicsBackendMode.Vulkan
                ? "Vulkan (Forward+)"
                : "OpenGL (Compatibility)";
            _restartBannerLabel.Text = Loc.FormatFallback(
                "settings.restart_required",
                "Graphics backend set to {0}. Restart Modular Render to initialize the new renderer.",
                targetName);
        }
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
            _ffmpegDetectLabel.Text = $"{Loc.FormatFallback("settings.ffmpeg_detected", "Active FFmpeg: {0}", resolved)}{gpuSuffix}";
            _ffmpegDetectLabel.Modulate = palette.SeveritySuccess;
        }
        else if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            _ffmpegDetectLabel.Text = Loc.T("settings.ffmpeg_invalid", "Configured FFmpeg path was not found. Clear it to use auto-detection or pick a valid executable.");
            _ffmpegDetectLabel.Modulate = palette.SeverityWarning;
        }
        else
        {
            _ffmpegDetectLabel.Text = Loc.T("settings.ffmpeg_not_found", "FFmpeg not found on PATH. PNG/EXR export still works without FFmpeg.");
            _ffmpegDetectLabel.Modulate = palette.SeverityWarning;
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
        option.AddItem(Loc.T("export.encoder_auto", "Auto (GPU if available)"), (int)VideoEncoderBackend.Auto);
        option.AddItem(Loc.T("export.encoder_cpu", "CPU Software (x264 / x265 / VP9)"), (int)VideoEncoderBackend.CpuSoftware);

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
        VideoEncoderBackend.Auto => Loc.T("export.encoder_auto", "Auto (GPU if available)"),
        VideoEncoderBackend.CpuSoftware => Loc.T("export.encoder_cpu", "CPU Software (x264 / x265 / VP9)"),
        VideoEncoderBackend.Nvenc => Loc.T("export.encoder_nvenc", "NVIDIA NVENC (GPU)"),
        VideoEncoderBackend.Vaapi => Loc.T("export.encoder_vaapi", "VA-API (Linux AMD / Intel GPU)"),
        VideoEncoderBackend.Amf => Loc.T("export.encoder_amf", "AMD AMF (Windows GPU)"),
        VideoEncoderBackend.Qsv => Loc.T("export.encoder_qsv", "Intel Quick Sync (GPU)"),
        VideoEncoderBackend.VideoToolbox => Loc.T("export.encoder_videotoolbox", "Apple VideoToolbox (macOS GPU)"),
        _ => FfmpegHardwareEncoders.GetDisplayName(backend)
    };

    private void BrowseForFfmpeg()
    {
        OpenPicker(
            title: Loc.T("settings.browse_ffmpeg_title", "Select FFmpeg Executable"),
            mode: FileDialog.FileModeEnum.OpenFile,
            initialDir: Path.GetDirectoryName(_ffmpegPathEdit.Text),
            onSelected: path =>
            {
                _ffmpegPathEdit.Text = path;
                CommitFromUi();
            });
    }

    private void BrowseForExportDirectory()
    {
        OpenPicker(
            title: Loc.T("settings.browse_export_dir_title", "Select Default Export Folder"),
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
            return Loc.T("settings.active_renderer_headless", "Active: Headless / Dummy");

        return _runningBackend switch
        {
            GraphicsBackendMode.Vulkan => Loc.T("settings.active_renderer_vulkan", "Active: Vulkan (Forward+)"),
            GraphicsBackendMode.OpenGL => Loc.T("settings.active_renderer_opengl", "Active: OpenGL (Compatibility)"),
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
        var palette = WorkspaceThemeManager.CurrentPalette;
        var btn = new Button
        {
            Text = text,
            ToggleMode = true,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 34)
        };
        btn.AddThemeStyleboxOverride(
            "normal",
            WorkspaceThemeManager.CreateFlatBox(
                Colors.Transparent,
                Colors.Transparent,
                borderWidth: 0,
                cornerRadius: 4,
                padH: 10,
                padV: 6));
        btn.AddThemeStyleboxOverride(
            "hover",
            WorkspaceThemeManager.CreateFlatBox(
                palette.ButtonHover,
                palette.BorderSubtle,
                borderWidth: 1,
                cornerRadius: 4,
                padH: 10,
                padV: 6));
        btn.AddThemeStyleboxOverride(
            "pressed",
            WorkspaceThemeManager.CreateFlatBox(
                palette.AccentSoft,
                palette.BorderAccent,
                borderWidth: 1,
                cornerRadius: 4,
                padH: 10,
                padV: 6));
        return btn;
    }

    private static Label MakeSectionHeader(string text)
    {
        var label = new Label
        {
            Text = text,
            Modulate = WorkspaceThemeManager.CurrentPalette.TextPrimary
        };
        label.AddThemeFontSizeOverride("font_size", 16);
        return label;
    }

    private static Control MakeSettingRow(string labelText, string description, Control control)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride(
            "panel",
            WorkspaceThemeManager.CreateFlatBox(
                palette.SurfaceElevated,
                palette.BorderSubtle,
                borderWidth: 1,
                cornerRadius: 5,
                padH: 12,
                padV: 10));

        var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vbox.AddThemeConstantOverride("separation", 6);
        panel.AddChild(vbox);

        var title = new Label
        {
            Text = labelText,
            Modulate = palette.TextPrimary
        };
        title.AddThemeFontSizeOverride("font_size", 13);
        vbox.AddChild(title);

        vbox.AddChild(control);

        var desc = new Label
        {
            Text = description,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = palette.TextMuted
        };
        desc.AddThemeFontSizeOverride("font_size", 11);
        vbox.AddChild(desc);

        return panel;
    }
}
