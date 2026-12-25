using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using Godot;
using ModularRender.App.Export;
using ModularRender.Core.Export;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Interactive Export dialog for deterministic <c>MP4</c>/<c>WebM</c>/<c>MKV</c> video encoding
/// (via FFmpeg CLI) and <c>PNG</c>/<c>EXR</c> image sequence rendering across both
/// <b>Godot 4 Real-Time</b> (Stylized / PBR) and <b>Blender Cycles</b> (Step 4.5 Offline Path-Tracing).
/// </summary>
public sealed partial class ExportRenderDialog : Window
{
    private readonly DeterministicSceneRenderer _renderer;
    private readonly OfflineCyclesRenderer? _cyclesRenderer;
    private readonly Func<CompiledTimeline?> _getCompiledTimeline;
    private readonly Action<string, bool> _reportStatus;
    private readonly Action _restoreViewportAfterRender;
    private readonly Action<bool>? _onRenderActiveChanged;
    private readonly Action<RenderJobResult>? _onRenderFinished;
    private readonly bool _isHeadless;

    private readonly VBoxContainer _contentRoot;
    private readonly VBoxContainer _footerBox;
    private readonly OptionButton _engineOption;
    private readonly OptionButton _formatOption;
    private readonly OptionButton _encoderOption;
    private readonly OptionButton _resolutionPresetOption;
    private readonly SpinBox _widthSpin;
    private readonly SpinBox _heightSpin;
    private readonly OptionButton _fpsPresetOption;
    private readonly SpinBox _fpsSpin;
    private readonly SpinBox _crfSpin;
    private readonly OptionButton _lookbookOverrideOption;
    private readonly SpinBox _startSpin;
    private readonly SpinBox _endSpin;
    private readonly LineEdit _outputPathEdit;
    private readonly Button _browseOutputButton;
    private readonly Label _ffmpegStatusLabel;

    // Step 4.5 Blender Cycles controls
    private readonly VBoxContainer _cyclesPanel;
    private readonly Label _cyclesStatusLabel;
    private readonly OptionButton _cyclesPresetOption;
    private readonly SpinBox _cyclesSamplesSpin;
    private readonly SpinBox _cyclesBouncesSpin;
    private readonly OptionButton _cyclesDeviceOption;
    private readonly OptionButton _cyclesDenoiserOption;
    private readonly OptionButton _cyclesColorMgmtOption;
    private readonly CheckBox _cyclesAdaptiveCheck;
    private readonly CheckBox _cyclesDofCheck;
    private readonly CheckBox _cyclesMotionBlurCheck;
    private readonly CheckBox _cyclesTransparentBgCheck;
    private readonly CheckBox _cyclesIncludeFloorCheck;
    private readonly CheckBox _cyclesKeepStagingCheck;
    private readonly LineEdit _cyclesBlendPathEdit;
    private readonly Button _browseBlendButton;
    private readonly Button _clearBlendButton;

    private readonly ProgressBar _progressBar;
    private readonly Label _progressLabel;
    private readonly Button _addToQueueButton;
    private readonly Button _renderButton;
    private readonly Button _cancelButton;
    private readonly Button _closeButton;

    private static readonly JsonSerializerOptions SettingsJsonOptions = new()
    {
        WriteIndented = true
    };

    private CancellationTokenSource? _renderCts;
    private FileDialog? _browseDialog;
    private string? _settingsPersistencePath;
    private string? _configuredFfmpegPath;
    private string? _configuredBlenderPath;
    private CyclesHardwareCapabilities? _cachedCyclesCaps;
    private string? _probingBlenderPath;
    private CyclesDevicePreference _desiredCyclesDevice = CyclesDevicePreference.AutoGpu;
    private CyclesDenoiserMode _desiredCyclesDenoiser = CyclesDenoiserMode.OpenImageDenoise;
    private string? _defaultExportDirectory;
    private bool _useNativeFileDialogs = true;
    private bool _useAsyncPipeline = true;
    private bool _preferNativeLibavEncoder = true;
    private int _asyncQueueCapacity = 6;
    private bool _hasSavedEncoderPreference;
    private VideoEncoderBackend _desiredEncoderBackend = VideoEncoderBackend.Auto;
    private bool _hasSavedOutputPath;
    private bool _hasSavedFpsPreference;
    private int _defaultAppFps = 30;
    private int? _lastAppliedAppFps;
    private VideoEncoderBackend? _lastAppliedEncoderBackend;
    private string? _lastAppliedExportDirectory;
    private bool _hasAppliedAppSettingsOnce;
    private HardwareEncoderCapabilities? _cachedHwCaps;
    private string? _probingFfmpegPath;
    private bool _suppressResEvents;
    private bool _suppressFpsEvents;
    private bool _suppressCyclesPresetEvents;
    private bool _suppressSaveSettings;

    public ExportRenderDialog(
        DeterministicSceneRenderer renderer,
        Func<CompiledTimeline?> getCompiledTimeline,
        Action<string, bool> reportStatus,
        Action restoreViewportAfterRender,
        Action<bool>? onRenderActiveChanged = null,
        Action<RenderJobResult>? onRenderFinished = null,
        OfflineCyclesRenderer? cyclesRenderer = null)
    {
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _cyclesRenderer = cyclesRenderer;
        _getCompiledTimeline = getCompiledTimeline ?? throw new ArgumentNullException(nameof(getCompiledTimeline));
        _reportStatus = reportStatus ?? throw new ArgumentNullException(nameof(reportStatus));
        _restoreViewportAfterRender = restoreViewportAfterRender ?? throw new ArgumentNullException(nameof(restoreViewportAfterRender));
        _onRenderActiveChanged = onRenderActiveChanged;
        _onRenderFinished = onRenderFinished;
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        Title = Loc.T("export.title");
        Size = new Vector2I(640, 460);
        MinSize = new Vector2I(560, 360);
        Exclusive = true;
        Transient = true;
        Visible = false;
        CloseRequested += OnCloseRequested;

        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 14);
        margin.AddThemeConstantOverride("margin_right", 14);
        margin.AddThemeConstantOverride("margin_top", 12);
        margin.AddThemeConstantOverride("margin_bottom", 12);
        AddChild(margin);

        var outerVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        outerVBox.AddThemeConstantOverride("separation", 6);
        margin.AddChild(outerVBox);

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        outerVBox.AddChild(scroll);

        _contentRoot = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _contentRoot.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(_contentRoot);
        var root = _contentRoot;

        _engineOption = new OptionButton();
        _engineOption.AddItem(Loc.T("export.engine_godot"), (int)RenderEngineKind.GodotRealTime);
        _engineOption.AddItem(Loc.T("export.engine_cycles"), (int)RenderEngineKind.BlenderCycles);
        _engineOption.ItemSelected += _ =>
        {
            UpdateEngineUiVisibility();
            UpdateExtensionAndFfmpegBanner();
            TrySavePersistedSettings();
        };
        root.AddChild(MakeRow(Loc.T("export.engine_label"), _engineOption));

        _formatOption = new OptionButton();
        _formatOption.AddItem(Loc.T("export.format_mp4_h264"), 0);
        _formatOption.AddItem(Loc.T("export.format_mp4_h265"), 1);
        _formatOption.AddItem(Loc.T("export.format_webm_vp9"), 2);
        _formatOption.AddItem(Loc.T("export.format_mkv_h264"), 3);
        _formatOption.AddItem(Loc.T("export.format_png"), 4);
        _formatOption.AddItem(Loc.T("export.format_exr"), 5);
        _formatOption.ItemSelected += _ =>
        {
            UpdateExtensionAndFfmpegBanner();
            TrySavePersistedSettings();
        };
        root.AddChild(MakeRow(Loc.T("export.format_label"), _formatOption));

        _encoderOption = new OptionButton();
        AppSettingsOverlay.PopulateCompatibleEncoders(_encoderOption, capabilities: null, _desiredEncoderBackend);
        _encoderOption.ItemSelected += _ =>
        {
            _desiredEncoderBackend = GetSelectedEncoderBackend();
            _hasSavedEncoderPreference = true;
            UpdateExtensionAndFfmpegBanner();
            TrySavePersistedSettings();
        };
        root.AddChild(MakeRow(Loc.T("export.encoder_label"), _encoderOption));

        _resolutionPresetOption = new OptionButton();
        _resolutionPresetOption.AddItem(Loc.T("export.res_720p"), 0);
        _resolutionPresetOption.AddItem(Loc.T("export.res_1080p"), 1);
        _resolutionPresetOption.AddItem(Loc.T("export.res_1440p"), 2);
        _resolutionPresetOption.AddItem(Loc.T("export.res_2160p"), 3);
        _resolutionPresetOption.AddItem(Loc.T("export.res_480p"), 4);
        _resolutionPresetOption.AddItem(Loc.T("common.custom"), 5);
        root.AddChild(MakeRow(Loc.T("export.resolution_label"), _resolutionPresetOption));

        var dimsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _widthSpin = new SpinBox { MinValue = 64, MaxValue = 7680, Step = 2, Value = 1280, Format = "%s px", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _heightSpin = new SpinBox { MinValue = 64, MaxValue = 4320, Step = 2, Value = 720, Format = "%s px", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        dimsRow.AddChild(_widthSpin);
        dimsRow.AddChild(new Label { Text = " x " });
        dimsRow.AddChild(_heightSpin);
        root.AddChild(MakeRow(Loc.T("export.size_label"), dimsRow));

        _resolutionPresetOption.ItemSelected += idx =>
        {
            _suppressResEvents = true;
            switch (idx)
            {
                case 0:
                    _widthSpin.Value = 1280;
                    _heightSpin.Value = 720;
                    break;
                case 1:
                    _widthSpin.Value = 1920;
                    _heightSpin.Value = 1080;
                    break;
                case 2:
                    _widthSpin.Value = 2560;
                    _heightSpin.Value = 1440;
                    break;
                case 3:
                    _widthSpin.Value = 3840;
                    _heightSpin.Value = 2160;
                    break;
                case 4:
                    _widthSpin.Value = 854;
                    _heightSpin.Value = 480;
                    break;
            }
            _suppressResEvents = false;
            TrySavePersistedSettings();
        };
        _widthSpin.ValueChanged += _ =>
        {
            SyncResolutionPresetFromSpinBoxes();
            TrySavePersistedSettings();
        };
        _heightSpin.ValueChanged += _ =>
        {
            SyncResolutionPresetFromSpinBoxes();
            TrySavePersistedSettings();
        };

        _fpsPresetOption = new OptionButton();
        _fpsPresetOption.AddItem(Loc.T("export.fps_24"), 24);
        _fpsPresetOption.AddItem(Loc.T("export.fps_30"), 30);
        _fpsPresetOption.AddItem(Loc.T("export.fps_60"), 60);
        _fpsPresetOption.AddItem(Loc.T("common.custom"), 0);
        _fpsPresetOption.Selected = 1; // 30 fps default
        root.AddChild(MakeRow(Loc.T("export.fps_preset_label"), _fpsPresetOption));

        var fpsCrfRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _fpsSpin = new SpinBox { MinValue = 1, MaxValue = 120, Step = 1, Value = 30, Format = "%s fps", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _crfSpin = new SpinBox { MinValue = 0, MaxValue = 51, Step = 1, Value = 18, Format = "CRF %s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        fpsCrfRow.AddChild(_fpsSpin);
        fpsCrfRow.AddChild(_crfSpin);
        root.AddChild(MakeRow(Loc.T("export.fps_quality_label"), fpsCrfRow));

        _fpsPresetOption.ItemSelected += idx =>
        {
            var id = _fpsPresetOption.GetItemId((int)idx);
            if (id <= 0)
                return;

            _suppressFpsEvents = true;
            _fpsSpin.Value = id;
            _suppressFpsEvents = false;
            _hasSavedFpsPreference = true;
            TrySavePersistedSettings();
        };
        _fpsSpin.ValueChanged += val =>
        {
            SyncFpsPresetFromSpinBox((int)Math.Round(val));
            if (!_suppressFpsEvents)
            {
                _hasSavedFpsPreference = true;
                TrySavePersistedSettings();
            }
        };
        _crfSpin.ValueChanged += _ => TrySavePersistedSettings();

        _lookbookOverrideOption = new OptionButton();
        _lookbookOverrideOption.AddItem(Loc.T("export.lookbook_default"), 0);
        foreach (var preset in LookbookPresetCatalog.AllPresets)
            _lookbookOverrideOption.AddItem($"{preset.DisplayName} [{preset.Tier}]", (int)preset.Id + 1);
        _lookbookOverrideOption.ItemSelected += _ => TrySavePersistedSettings();
        root.AddChild(MakeRow(Loc.T("export.lookbook_label"), _lookbookOverrideOption));

        var rangeRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _startSpin = new SpinBox { MinValue = 0, MaxValue = 3600, Step = 0.05, Value = 0, Format = "%s s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _endSpin = new SpinBox { MinValue = 0, MaxValue = 3600, Step = 0.05, Value = 5, Format = "%s s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rangeRow.AddChild(_startSpin);
        rangeRow.AddChild(new Label { Text = Loc.T("export.time_to") });
        rangeRow.AddChild(_endSpin);
        root.AddChild(MakeRow(Loc.T("export.time_range_label"), rangeRow));

        var pathRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _outputPathEdit = new LineEdit
        {
            Text = Path.Combine(OS.GetSystemDir(OS.SystemDir.Documents), "modular_render_export.mp4"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _outputPathEdit.TextSubmitted += _ =>
        {
            _hasSavedOutputPath = true;
            TrySavePersistedSettings();
        };
        _outputPathEdit.FocusExited += () =>
        {
            if (!_suppressSaveSettings)
            {
                _hasSavedOutputPath = true;
                TrySavePersistedSettings();
            }
        };
        _browseOutputButton = new Button { Text = Loc.T("common.browse") };
        _browseOutputButton.Pressed += OnBrowsePressed;
        pathRow.AddChild(_outputPathEdit);
        pathRow.AddChild(_browseOutputButton);
        root.AddChild(MakeRow(Loc.T("export.output_label"), pathRow));

        _ffmpegStatusLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SuccessLabel
        };
        _ffmpegStatusLabel.AddThemeFontSizeOverride("font_size", 12);
        root.AddChild(_ffmpegStatusLabel);

        // --- Step 4.5 Contextual Blender Cycles Panel ---
        _cyclesPanel = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Visible = false
        };
        _cyclesPanel.AddThemeConstantOverride("separation", 6);
        root.AddChild(_cyclesPanel);

        _cyclesPanel.AddChild(new HSeparator());
        var cyclesHeader = new Label
        {
            Text = Loc.T("export.cycles_section_title"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        };
        _cyclesPanel.AddChild(cyclesHeader);

        _cyclesStatusLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
        };
        _cyclesStatusLabel.AddThemeFontSizeOverride("font_size", 12);
        _cyclesPanel.AddChild(_cyclesStatusLabel);

        _cyclesPresetOption = new OptionButton();
        _cyclesPresetOption.AddItem(Loc.T("export.cycles_preset_draft"), (int)CyclesQualityPreset.DraftPreview);
        _cyclesPresetOption.AddItem(Loc.T("export.cycles_preset_balanced"), (int)CyclesQualityPreset.Balanced);
        _cyclesPresetOption.AddItem(Loc.T("export.cycles_preset_cinematic"), (int)CyclesQualityPreset.Cinematic);
        _cyclesPresetOption.AddItem(Loc.T("common.custom"), (int)CyclesQualityPreset.Custom);
        _cyclesPresetOption.Selected = 1; // Balanced
        _cyclesPanel.AddChild(MakeRow(Loc.T("export.cycles_preset_label"), _cyclesPresetOption));

        var cyclesSamplesRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _cyclesSamplesSpin = new SpinBox { MinValue = 1, MaxValue = 16384, Step = 1, Rounded = true, Value = 96, Format = "%s spp", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _cyclesBouncesSpin = new SpinBox { MinValue = 0, MaxValue = 64, Step = 1, Rounded = true, Value = 8, Format = "%s bounces", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        cyclesSamplesRow.AddChild(_cyclesSamplesSpin);
        cyclesSamplesRow.AddChild(_cyclesBouncesSpin);
        _cyclesPanel.AddChild(MakeRow(Loc.T("export.cycles_samples_label"), cyclesSamplesRow));

        _cyclesPresetOption.ItemSelected += idx =>
        {
            var preset = (CyclesQualityPreset)_cyclesPresetOption.GetItemId((int)idx);
            if (preset == CyclesQualityPreset.Custom)
                return;

            var p = CyclesRenderSettings.FromPreset(preset);
            _suppressCyclesPresetEvents = true;
            _cyclesSamplesSpin.Value = p.Samples;
            _cyclesBouncesSpin.Value = p.MaxBounces;
            _suppressCyclesPresetEvents = false;
            TrySavePersistedSettings();
        };
        _cyclesSamplesSpin.ValueChanged += _ =>
        {
            if (!_suppressCyclesPresetEvents)
            {
                SyncCyclesPresetFromSpins();
                TrySavePersistedSettings();
            }
        };
        _cyclesBouncesSpin.ValueChanged += _ =>
        {
            if (!_suppressCyclesPresetEvents)
            {
                SyncCyclesPresetFromSpins();
                TrySavePersistedSettings();
            }
        };

        _cyclesDeviceOption = new OptionButton
        {
            FitToLongestItem = false,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        PopulateCompatibleCyclesDevices(caps: null, _desiredCyclesDevice);
        _cyclesDeviceOption.ItemSelected += _ =>
        {
            _desiredCyclesDevice = GetSelectedCyclesDevice();
            TrySavePersistedSettings();
        };
        _cyclesPanel.AddChild(MakeRow(Loc.T("export.cycles_device_label"), _cyclesDeviceOption));

        var denoiseColorRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _cyclesDenoiserOption = new OptionButton
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FitToLongestItem = false,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        PopulateCompatibleCyclesDenoisers(caps: null, _desiredCyclesDenoiser);
        _cyclesDenoiserOption.ItemSelected += _ =>
        {
            _desiredCyclesDenoiser = GetSelectedCyclesDenoiser();
            TrySavePersistedSettings();
        };

        _cyclesColorMgmtOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _cyclesColorMgmtOption.AddItem(Loc.T("export.cycles_color_agx"), (int)CyclesColorManagementMode.AgX);
        _cyclesColorMgmtOption.AddItem(Loc.T("export.cycles_color_filmic"), (int)CyclesColorManagementMode.Filmic);
        _cyclesColorMgmtOption.AddItem(Loc.T("export.cycles_color_standard"), (int)CyclesColorManagementMode.Standard);
        _cyclesColorMgmtOption.ItemSelected += _ => TrySavePersistedSettings();

        denoiseColorRow.AddChild(_cyclesDenoiserOption);
        denoiseColorRow.AddChild(_cyclesColorMgmtOption);
        _cyclesPanel.AddChild(MakeRow(Loc.T("export.cycles_denoise_color_label"), denoiseColorRow));

        var cyclesChecksGrid = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        cyclesChecksGrid.AddThemeConstantOverride("h_separation", 12);
        cyclesChecksGrid.AddThemeConstantOverride("v_separation", 4);
        _cyclesAdaptiveCheck = MakeCyclesCheck(Loc.T("export.cycles_adaptive"), true);
        _cyclesDofCheck = MakeCyclesCheck(Loc.T("export.cycles_dof"), true);
        _cyclesMotionBlurCheck = MakeCyclesCheck(Loc.T("export.cycles_motion_blur"), false);
        _cyclesTransparentBgCheck = MakeCyclesCheck(Loc.T("export.cycles_transparent_bg"), false);
        _cyclesIncludeFloorCheck = MakeCyclesCheck(Loc.T("export.cycles_include_floor"), true);
        _cyclesKeepStagingCheck = MakeCyclesCheck(Loc.T("export.cycles_keep_staging"), false);
        cyclesChecksGrid.AddChild(_cyclesAdaptiveCheck);
        cyclesChecksGrid.AddChild(_cyclesDofCheck);
        cyclesChecksGrid.AddChild(_cyclesMotionBlurCheck);
        cyclesChecksGrid.AddChild(_cyclesTransparentBgCheck);
        cyclesChecksGrid.AddChild(_cyclesIncludeFloorCheck);
        cyclesChecksGrid.AddChild(_cyclesKeepStagingCheck);
        _cyclesPanel.AddChild(cyclesChecksGrid);

        var blendRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _cyclesBlendPathEdit = new LineEdit
        {
            PlaceholderText = Loc.T("export.cycles_save_blend_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _cyclesBlendPathEdit.TextSubmitted += _ => TrySavePersistedSettings();
        _cyclesBlendPathEdit.FocusExited += () =>
        {
            if (!_suppressSaveSettings)
                TrySavePersistedSettings();
        };
        _browseBlendButton = new Button { Text = Loc.T("common.browse") };
        _browseBlendButton.Pressed += OnBrowseBlendPressed;
        _clearBlendButton = new Button { Text = Loc.T("common.clear") };
        _clearBlendButton.Pressed += () =>
        {
            _cyclesBlendPathEdit.Text = string.Empty;
            TrySavePersistedSettings();
        };
        blendRow.AddChild(_cyclesBlendPathEdit);
        blendRow.AddChild(_browseBlendButton);
        blendRow.AddChild(_clearBlendButton);
        _cyclesPanel.AddChild(MakeRow(Loc.T("export.cycles_save_blend_label"), blendRow));

        // --- Footer: Progress & Actions ---
        _footerBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _footerBox.AddThemeConstantOverride("separation", 6);
        outerVBox.AddChild(_footerBox);

        _footerBox.AddChild(new HSeparator());

        _progressBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 0 };
        _footerBox.AddChild(_progressBar);

        _progressLabel = new Label
        {
            Text = Loc.T("export.ready"),
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MaxLinesVisible = 3,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        _footerBox.AddChild(_progressLabel);

        var buttonsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        _addToQueueButton = new Button
        {
            Text = Loc.T("batch_queue.add_from_export_btn"),
            TooltipText = Loc.T("batch_queue.add_from_export_tooltip")
        };
        _addToQueueButton.Pressed += OnAddToQueuePressed;
        _renderButton = new Button { Text = Loc.T("export.start_render") };
        _renderButton.Pressed += OnStartRenderPressed;
        _cancelButton = new Button { Text = Loc.T("export.cancel_render"), Disabled = true };
        _cancelButton.Pressed += () => _renderCts?.Cancel();
        _closeButton = new Button { Text = Loc.T("common.close") };
        _closeButton.Pressed += OnCloseRequested;
        buttonsRow.AddChild(_addToQueueButton);
        buttonsRow.AddChild(_renderButton);
        buttonsRow.AddChild(_cancelButton);
        buttonsRow.AddChild(_closeButton);
        _footerBox.AddChild(buttonsRow);
    }

    public event Action<RenderExportSettings>? AddToBatchQueueRequested;

    public RenderExportSettings BuildCurrentSettingsSnapshot()
    {
        var engine = GetSelectedEngine();
        var (kind, codec) = GetSelectedFormat();
        LookbookPresetId? lookbookOverride = _lookbookOverrideOption.Selected > 0
            ? (LookbookPresetId)(_lookbookOverrideOption.GetSelectedId() - 1)
            : null;

        return new RenderExportSettings
        {
            OutputPath = _outputPathEdit.Text.Trim(),
            OutputKind = kind,
            Width = (int)_widthSpin.Value,
            Height = (int)_heightSpin.Value,
            FramesPerSecond = (int)_fpsSpin.Value,
            Crf = (int)_crfSpin.Value,
            StartTimeSeconds = (float)_startSpin.Value,
            EndTimeSeconds = (float)_endSpin.Value,
            LookbookOverride = lookbookOverride,
            VideoCodec = codec,
            FfmpegExecutablePath = _configuredFfmpegPath,
            EncoderBackend = GetSelectedEncoderBackend(),
            UseAsyncPipeline = _useAsyncPipeline,
            AsyncQueueCapacity = _asyncQueueCapacity,
            PreferNativeLibavEncoder = _preferNativeLibavEncoder,
            RenderEngine = engine,
            CyclesSettings = engine == RenderEngineKind.BlenderCycles ? BuildCyclesSettingsFromUi() : null
        };
    }

    private void OnAddToQueuePressed()
    {
        if (_renderCts is not null)
            return;

        TrySavePersistedSettings();
        var snapshot = BuildCurrentSettingsSnapshot();
        Hide();
        AddToBatchQueueRequested?.Invoke(snapshot);
    }

    /// <summary>
    /// Enables JSON persistence of the last selected export options across sessions.
    /// </summary>
    public void EnableSettingsPersistence(string filePath)
    {
        _settingsPersistencePath = filePath;
        TryLoadPersistedSettings();
    }

    public void ApplyAppSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _configuredFfmpegPath = settings.FfmpegExecutablePath;
        _configuredBlenderPath = settings.BlenderExecutablePath;
        _defaultExportDirectory = settings.DefaultExportDirectory;
        _useNativeFileDialogs = settings.UseNativeFileDialogs;
        _useAsyncPipeline = settings.AsyncExportPipeline;
        _asyncQueueCapacity = settings.AsyncExportQueueCapacity;
        _preferNativeLibavEncoder = settings.PreferNativeLibavEncoder;

        var ffmpeg = FfmpegCliVideoEncoder.DiscoverFfmpegPath(_configuredFfmpegPath);
        if (FfmpegHardwareEncoders.TryGetCachedCapabilities(ffmpeg, out var cachedCaps))
            _cachedHwCaps = cachedCaps;

        var blender = BlenderCliExporter.DiscoverBlenderPath(_configuredBlenderPath);
        if (BlenderCyclesBridge.TryGetCachedCapabilities(blender, out var cachedBlenderCaps))
            _cachedCyclesCaps = cachedBlenderCaps;

        var clearedExportOverride = false;

        var clampedDefaultFps = Math.Clamp(settings.DefaultProjectFps, 1, 120);
        var defaultFpsChanged = _hasAppliedAppSettingsOnce && _lastAppliedAppFps != clampedDefaultFps;
        _defaultAppFps = clampedDefaultFps;
        if (!_hasSavedFpsPreference || defaultFpsChanged)
        {
            ApplyFpsToUi(clampedDefaultFps);
            if (defaultFpsChanged && _hasSavedFpsPreference)
            {
                _hasSavedFpsPreference = false;
                clearedExportOverride = true;
            }
        }
        _lastAppliedAppFps = clampedDefaultFps;

        var encoderDefaultChanged = _hasAppliedAppSettingsOnce && _lastAppliedEncoderBackend != settings.PreferredVideoEncoder;
        if (!_hasSavedEncoderPreference || encoderDefaultChanged)
        {
            _desiredEncoderBackend = settings.PreferredVideoEncoder;
            _suppressSaveSettings = true;
            AppSettingsOverlay.PopulateCompatibleEncoders(_encoderOption, _cachedHwCaps, _desiredEncoderBackend);
            _suppressSaveSettings = false;
            if (encoderDefaultChanged && _hasSavedEncoderPreference)
            {
                _hasSavedEncoderPreference = false;
                clearedExportOverride = true;
            }
        }
        _lastAppliedEncoderBackend = settings.PreferredVideoEncoder;

        var exportDirChanged = _hasAppliedAppSettingsOnce &&
            !string.Equals(_lastAppliedExportDirectory, _defaultExportDirectory, StringComparison.Ordinal);
        if ((!_hasSavedOutputPath || exportDirChanged) &&
            !string.IsNullOrWhiteSpace(_defaultExportDirectory) &&
            Directory.Exists(_defaultExportDirectory))
        {
            var currentName = Path.GetFileName(_outputPathEdit.Text.Trim());
            if (string.IsNullOrWhiteSpace(currentName))
                currentName = "modular_render_export.mp4";
            _outputPathEdit.Text = Path.Combine(_defaultExportDirectory, currentName);
            if (exportDirChanged && _hasSavedOutputPath)
            {
                _hasSavedOutputPath = false;
                clearedExportOverride = true;
            }
        }
        _lastAppliedExportDirectory = _defaultExportDirectory;
        _hasAppliedAppSettingsOnce = true;

        if (clearedExportOverride)
            TrySavePersistedSettings();

        UpdateEngineUiVisibility();
        UpdateExtensionAndFfmpegBanner();
    }

    public void OpenWithTimeline(CompiledTimeline? timeline, RenderEngineKind? initialEngine = null)
    {
        if (!_hasSavedFpsPreference)
            ApplyFpsToUi(_defaultAppFps);

        if (initialEngine.HasValue)
        {
            var engineIdx = _engineOption.GetItemIndex((int)initialEngine.Value);
            if (engineIdx >= 0)
            {
                _suppressSaveSettings = true;
                _engineOption.Selected = engineIdx;
                _suppressSaveSettings = false;
            }
        }

        if (timeline is not null)
        {
            _startSpin.Value = 0;
            _endSpin.Value = MathF.Max(0.1f, timeline.TotalDuration);
        }

        _progressBar.Value = 0;
        SetProgressMessage(Loc.T("export.ready"));
        UpdateExtensionAndFfmpegBanner();
        UpdateEngineUiVisibility(recenterIfVisible: false);
        TriggerAsyncHardwareProbe();
        TriggerAsyncBlenderProbe();
        PopupCentered();
        CallDeferred(nameof(FitDialogSizeToContentDeferred));
    }

    private void FitDialogSizeToContentDeferred()
    {
        if (!Visible)
            return;

        AdjustDialogSizeForEngine(GetSelectedEngine() == RenderEngineKind.BlenderCycles, recenterIfVisible: true);
    }

    private RenderEngineKind GetSelectedEngine()
    {
        var id = _engineOption.GetSelectedId();
        return Enum.IsDefined(typeof(RenderEngineKind), id)
            ? (RenderEngineKind)id
            : RenderEngineKind.GodotRealTime;
    }

    private void UpdateEngineUiVisibility(bool recenterIfVisible = true)
    {
        var isCycles = GetSelectedEngine() == RenderEngineKind.BlenderCycles;
        _cyclesPanel.Visible = isCycles;
        UpdateBlenderStatusLabel();
        AdjustDialogSizeForEngine(isCycles, recenterIfVisible);
        if (Visible)
            CallDeferred(nameof(FitDialogSizeToContentDeferred));
    }

    private void AdjustDialogSizeForEngine(bool isCycles, bool recenterIfVisible)
    {
        // Measure actual visible content + footer height so non-Cycles mode fits snugly with no dead gap.
        var contentH = _contentRoot.GetCombinedMinimumSize().Y;
        var footerH = _footerBox.GetCombinedMinimumSize().Y;
        var measuredH = (int)MathF.Ceiling(contentH + footerH + 48f);

        var target = isCycles
            ? new Vector2I(720, Math.Clamp(measuredH, 760, 960))
            : new Vector2I(640, Math.Clamp(measuredH, 360, 520));

        if (!_isHeadless)
        {
            try
            {
                var usable = DisplayServer.ScreenGetUsableRect(CurrentScreen).Size;
                if (usable.X > 400 && usable.Y > 400)
                {
                    target = new Vector2I(
                        Math.Min(target.X, usable.X - 60),
                        Math.Min(target.Y, usable.Y - 80));
                }
            }
            catch (Exception)
            {
                // Keep measured target size if screen rect is unavailable.
            }
        }

        target = new Vector2I(Math.Max(MinSize.X, target.X), Math.Max(MinSize.Y, target.Y));
        if (Size != target)
        {
            Size = target;
            if (recenterIfVisible && Visible)
                MoveToCenter();
        }
    }

    private void UpdateBlenderStatusLabel()
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var blenderPath = BlenderCliExporter.DiscoverBlenderPath(_configuredBlenderPath);
        if (string.IsNullOrWhiteSpace(blenderPath))
        {
            _cyclesStatusLabel.Text = Loc.T("export.cycles_blender_missing");
            WorkspaceThemeManager.SetLabelColor(_cyclesStatusLabel, palette.SeverityWarning);
            return;
        }

        var activeCaps = _cachedCyclesCaps is not null &&
                         string.Equals(_cachedCyclesCaps.BlenderPath, Path.GetFullPath(blenderPath), StringComparison.OrdinalIgnoreCase)
            ? _cachedCyclesCaps
            : null;
        var versionTag = !string.IsNullOrWhiteSpace(activeCaps?.BlenderVersion)
            ? activeCaps!.BlenderVersion!
            : "Blender";
        var gpuInfo = activeCaps is not null
            ? activeCaps.FormatSummary()
            : "GPU: probing...";
        _cyclesStatusLabel.Text = Loc.Format("export.cycles_blender_ready_detail", versionTag, gpuInfo, blenderPath);
        WorkspaceThemeManager.SetLabelColor(_cyclesStatusLabel, palette.SeveritySuccess);
    }

    private async void TriggerAsyncBlenderProbe()
    {
        var blenderPath = BlenderCliExporter.DiscoverBlenderPath(_configuredBlenderPath);
        if (string.IsNullOrWhiteSpace(blenderPath))
        {
            RefreshCompatibleCyclesOptionsFromCache(null);
            UpdateBlenderStatusLabel();
            return;
        }

        var fullPath = Path.GetFullPath(blenderPath);
        if (BlenderCyclesBridge.TryGetCachedCapabilities(fullPath, out var cached))
        {
            _cachedCyclesCaps = cached;
            RefreshCompatibleCyclesOptionsFromCache(cached);
            UpdateBlenderStatusLabel();
            return;
        }

        if (string.Equals(_probingBlenderPath, fullPath, StringComparison.OrdinalIgnoreCase))
            return;

        _probingBlenderPath = fullPath;
        try
        {
            var caps = await BlenderCyclesBridge.ProbeCapabilitiesAsync(fullPath);
            if (!IsInsideTree())
                return;

            _cachedCyclesCaps = caps;
            RefreshCompatibleCyclesOptionsFromCache(caps);
            UpdateBlenderStatusLabel();
        }
        catch (Exception)
        {
            // Keep discovered path banner on probe failure.
        }
        finally
        {
            if (string.Equals(_probingBlenderPath, fullPath, StringComparison.OrdinalIgnoreCase))
                _probingBlenderPath = null;
        }
    }

    private void RefreshCompatibleCyclesOptionsFromCache(CyclesHardwareCapabilities? caps)
    {
        _suppressSaveSettings = true;
        try
        {
            PopulateCompatibleCyclesDevices(caps, _desiredCyclesDevice);
            PopulateCompatibleCyclesDenoisers(caps, _desiredCyclesDenoiser);
        }
        finally
        {
            _suppressSaveSettings = false;
        }
    }

    private void PopulateCompatibleCyclesDevices(CyclesHardwareCapabilities? caps, CyclesDevicePreference desired)
    {
        _cyclesDeviceOption.Clear();
        var supported = new System.Collections.Generic.List<CyclesDevicePreference>();

        if (caps is null || caps.HasAnyGpu)
        {
            var autoLabel = caps is { HasAnyGpu: true }
                ? Loc.Format("export.cycles_device_auto_detected", caps.FormatSummary())
                : Loc.T("export.cycles_device_auto");
            _cyclesDeviceOption.AddItem(autoLabel, (int)CyclesDevicePreference.AutoGpu);
            supported.Add(CyclesDevicePreference.AutoGpu);
        }

        if (caps is not null)
        {
            foreach (var gpu in caps.AvailableGpuBackends)
            {
                var baseLabel = gpu.Backend switch
                {
                    CyclesDevicePreference.OptiX => Loc.T("export.cycles_device_optix"),
                    CyclesDevicePreference.Cuda => Loc.T("export.cycles_device_cuda"),
                    CyclesDevicePreference.Hip => Loc.T("export.cycles_device_hip"),
                    CyclesDevicePreference.OneApi => Loc.T("export.cycles_device_oneapi"),
                    CyclesDevicePreference.Metal => Loc.T("export.cycles_device_metal"),
                    _ => gpu.BackendCode
                };
                var label = gpu.DeviceNames.Count > 0 ? $"{baseLabel} — {gpu.DeviceNames[0]}" : baseLabel;
                _cyclesDeviceOption.AddItem(label, (int)gpu.Backend);
                supported.Add(gpu.Backend);
            }
        }

        _cyclesDeviceOption.AddItem(Loc.T("export.cycles_device_cpu"), (int)CyclesDevicePreference.Cpu);
        supported.Add(CyclesDevicePreference.Cpu);

        var selected = supported.Contains(desired)
            ? desired
            : (supported.Contains(CyclesDevicePreference.AutoGpu) ? CyclesDevicePreference.AutoGpu : CyclesDevicePreference.Cpu);
        var idx = _cyclesDeviceOption.GetItemIndex((int)selected);
        if (idx >= 0)
            _cyclesDeviceOption.Selected = idx;
    }

    private void PopulateCompatibleCyclesDenoisers(CyclesHardwareCapabilities? caps, CyclesDenoiserMode desired)
    {
        _cyclesDenoiserOption.Clear();
        var supported = new System.Collections.Generic.List<CyclesDenoiserMode>();

        _cyclesDenoiserOption.AddItem(Loc.T("export.cycles_denoiser_oidn"), (int)CyclesDenoiserMode.OpenImageDenoise);
        supported.Add(CyclesDenoiserMode.OpenImageDenoise);

        // Only expose NVIDIA OptiX Denoiser when an OptiX-capable GPU is actually detected.
        if (caps is { SupportsOptiXDenoiser: true })
        {
            _cyclesDenoiserOption.AddItem(Loc.T("export.cycles_denoiser_optix"), (int)CyclesDenoiserMode.OptiX);
            supported.Add(CyclesDenoiserMode.OptiX);
        }

        _cyclesDenoiserOption.AddItem(Loc.T("export.cycles_denoiser_none"), (int)CyclesDenoiserMode.None);
        supported.Add(CyclesDenoiserMode.None);

        var selected = supported.Contains(desired) ? desired : CyclesDenoiserMode.OpenImageDenoise;
        var idx = _cyclesDenoiserOption.GetItemIndex((int)selected);
        if (idx >= 0)
            _cyclesDenoiserOption.Selected = idx;
    }

    private CyclesDevicePreference GetSelectedCyclesDevice()
    {
        var id = _cyclesDeviceOption.GetSelectedId();
        return Enum.IsDefined(typeof(CyclesDevicePreference), id)
            ? (CyclesDevicePreference)id
            : CyclesDevicePreference.AutoGpu;
    }

    private CyclesDenoiserMode GetSelectedCyclesDenoiser()
    {
        var id = _cyclesDenoiserOption.GetSelectedId();
        return Enum.IsDefined(typeof(CyclesDenoiserMode), id)
            ? (CyclesDenoiserMode)id
            : CyclesDenoiserMode.OpenImageDenoise;
    }

    private void SetProgressMessage(string fullMessage, bool isError = false)
    {
        var collapsed = string.IsNullOrWhiteSpace(fullMessage)
            ? string.Empty
            : fullMessage
                .Replace("\r\n", " ", StringComparison.Ordinal)
                .Replace('\n', ' ')
                .Replace('\r', ' ')
                .Trim();
        _progressLabel.Text = collapsed;
        _progressLabel.TooltipText = fullMessage;
        var palette = WorkspaceThemeManager.CurrentPalette;
        WorkspaceThemeManager.SetLabelColor(_progressLabel, isError ? palette.SeverityError : palette.TextSecondary);
    }

    private void ApplyFpsToUi(int fps)
    {
        _suppressSaveSettings = true;
        _suppressFpsEvents = true;
        try
        {
            _fpsSpin.Value = Math.Clamp(fps, 1, 120);
        }
        finally
        {
            _suppressFpsEvents = false;
            SyncFpsPresetFromSpinBox((int)Math.Round(_fpsSpin.Value));
            _suppressSaveSettings = false;
        }
    }

    private void SyncResolutionPresetFromSpinBoxes()
    {
        if (_suppressResEvents)
            return;

        var w = (int)Math.Round(_widthSpin.Value);
        var h = (int)Math.Round(_heightSpin.Value);
        _resolutionPresetOption.Selected = (w, h) switch
        {
            (1280, 720) => 0,
            (1920, 1080) => 1,
            (2560, 1440) => 2,
            (3840, 2160) => 3,
            (854, 480) => 4,
            _ => 5
        };
    }

    private void SyncFpsPresetFromSpinBox(int fps)
    {
        if (_suppressFpsEvents)
            return;

        _fpsPresetOption.Selected = fps switch
        {
            24 => 0,
            30 => 1,
            60 => 2,
            _ => 3
        };
    }

    private void SyncCyclesPresetFromSpins()
    {
        var samples = (int)Math.Round(_cyclesSamplesSpin.Value);
        var bounces = (int)Math.Round(_cyclesBouncesSpin.Value);
        var preset = (samples, bounces) switch
        {
            (32, 4) => CyclesQualityPreset.DraftPreview,
            (96, 8) => CyclesQualityPreset.Balanced,
            (256, 12) => CyclesQualityPreset.Cinematic,
            _ => CyclesQualityPreset.Custom
        };
        var idx = _cyclesPresetOption.GetItemIndex((int)preset);
        if (idx >= 0)
            _cyclesPresetOption.Selected = idx;
    }

    private void UpdateExtensionAndFfmpegBanner()
    {
        var (kind, baseCodec) = GetSelectedFormat();
        var desiredExt = kind switch
        {
            RenderOutputKind.WebMVideo => ".webm",
            RenderOutputKind.MkvVideo => ".mkv",
            RenderOutputKind.PngSequence => ".png",
            RenderOutputKind.ExrSequence => ".exr",
            _ => ".mp4"
        };

        var curPath = _outputPathEdit.Text.Trim();
        if (!string.IsNullOrEmpty(curPath))
            _outputPathEdit.Text = Path.ChangeExtension(curPath, desiredExt);

        var isVideo = kind is RenderOutputKind.Mp4Video or RenderOutputKind.WebMVideo or RenderOutputKind.MkvVideo;
        var isCycles = GetSelectedEngine() == RenderEngineKind.BlenderCycles;
        _crfSpin.Editable = isVideo;
        _encoderOption.Disabled = !isVideo || _renderCts is not null;

        var palette = WorkspaceThemeManager.CurrentPalette;
        var ffmpeg = FfmpegCliVideoEncoder.DiscoverFfmpegPath(_configuredFfmpegPath);
        if (!isVideo)
        {
            if (isCycles)
            {
                _ffmpegStatusLabel.Text = Loc.T("export.cycles_banner_image_seq");
                WorkspaceThemeManager.SetLabelColor(_ffmpegStatusLabel, palette.SeveritySuccess);
            }
            else
            {
                var modeTag = _useAsyncPipeline ? "async multi-threaded save" : "synchronous save";
                _ffmpegStatusLabel.Text = Loc.Format("export.banner_image_seq_async", modeTag);
                WorkspaceThemeManager.SetLabelColor(_ffmpegStatusLabel, palette.SeveritySuccess);
            }
        }
        else if (ffmpeg is not null)
        {
            if (FfmpegHardwareEncoders.TryGetCachedCapabilities(ffmpeg, out var cached))
                _cachedHwCaps = cached;

            var selectedBackend = GetSelectedEncoderBackend();
            var activeCaps = _cachedHwCaps is not null &&
                             string.Equals(_cachedHwCaps.FfmpegPath, ffmpeg, StringComparison.OrdinalIgnoreCase)
                ? _cachedHwCaps
                : null;
            var resolvedCodec = FfmpegHardwareEncoders.ResolveCodec(kind, baseCodec, selectedBackend, activeCaps);
            var gpuInfo = activeCaps is not null
                ? $"GPU: {activeCaps.FormatSummary()}"
                : "GPU: probing...";
            var pipeInfo = isCycles ? "Cycles PNG -> FFmpeg" : (_useAsyncPipeline ? "async queue" : "sync");
            _ffmpegStatusLabel.Text = Loc.Format("export.ffmpeg_ready_detail", resolvedCodec, pipeInfo, gpuInfo, ffmpeg);
            WorkspaceThemeManager.SetLabelColor(_ffmpegStatusLabel, palette.SeveritySuccess);
        }
        else
        {
            _ffmpegStatusLabel.Text = Loc.T("export.banner_ffmpeg_missing");
            WorkspaceThemeManager.SetLabelColor(_ffmpegStatusLabel, palette.SeverityWarning);
        }
    }

    private void OnBrowsePressed()
    {
        if (_browseDialog is not null)
        {
            _browseDialog.QueueFree();
            _browseDialog = null;
        }

        var (kind, _) = GetSelectedFormat();
        string[] filters = kind switch
        {
            RenderOutputKind.WebMVideo => ["*.webm ; WebM Video"],
            RenderOutputKind.MkvVideo => ["*.mkv ; Matroska Video"],
            RenderOutputKind.PngSequence => ["*.png ; PNG Sequence Prefix"],
            RenderOutputKind.ExrSequence => ["*.exr ; EXR HDR Sequence Prefix"],
            _ => ["*.mp4 ; MP4 Video"]
        };

        var dialog = new FileDialog
        {
            Title = Loc.T("export.browse_title"),
            FileMode = FileDialog.FileModeEnum.SaveFile,
            Access = FileDialog.AccessEnum.Filesystem,
            Filters = filters,
            UseNativeDialog = !_isHeadless && _useNativeFileDialogs,
            Exclusive = true,
            Transient = true,
            Size = new Vector2I(720, 440)
        };

        var curDir = Path.GetDirectoryName(_outputPathEdit.Text);
        if (!string.IsNullOrWhiteSpace(curDir) && Directory.Exists(curDir))
            dialog.CurrentDir = curDir;
        else if (!string.IsNullOrWhiteSpace(_defaultExportDirectory) && Directory.Exists(_defaultExportDirectory))
            dialog.CurrentDir = _defaultExportDirectory;

        dialog.FileSelected += selected =>
        {
            _outputPathEdit.Text = selected;
            _hasSavedOutputPath = true;
            TrySavePersistedSettings();
            dialog.QueueFree();
            _browseDialog = null;
        };
        dialog.Canceled += () =>
        {
            dialog.QueueFree();
            _browseDialog = null;
        };

        _browseDialog = dialog;
        AddChild(dialog);
        dialog.PopupCentered();
    }

    private void OnBrowseBlendPressed()
    {
        if (_browseDialog is not null)
        {
            _browseDialog.QueueFree();
            _browseDialog = null;
        }

        var dialog = new FileDialog
        {
            Title = Loc.T("export.cycles_browse_blend_title"),
            FileMode = FileDialog.FileModeEnum.SaveFile,
            Access = FileDialog.AccessEnum.Filesystem,
            Filters = ["*.blend ; Blender Scene File"],
            UseNativeDialog = !_isHeadless && _useNativeFileDialogs,
            Exclusive = true,
            Transient = true,
            Size = new Vector2I(720, 440)
        };

        var curDir = Path.GetDirectoryName(_cyclesBlendPathEdit.Text);
        if (!string.IsNullOrWhiteSpace(curDir) && Directory.Exists(curDir))
            dialog.CurrentDir = curDir;
        else if (!string.IsNullOrWhiteSpace(_defaultExportDirectory) && Directory.Exists(_defaultExportDirectory))
            dialog.CurrentDir = _defaultExportDirectory;

        dialog.FileSelected += selected =>
        {
            if (!selected.EndsWith(".blend", StringComparison.OrdinalIgnoreCase))
                selected += ".blend";
            _cyclesBlendPathEdit.Text = selected;
            TrySavePersistedSettings();
            dialog.QueueFree();
            _browseDialog = null;
        };
        dialog.Canceled += () =>
        {
            dialog.QueueFree();
            _browseDialog = null;
        };

        _browseDialog = dialog;
        AddChild(dialog);
        dialog.PopupCentered();
    }

    private CyclesRenderSettings BuildCyclesSettingsFromUi()
    {
        var preset = (CyclesQualityPreset)_cyclesPresetOption.GetSelectedId();
        var basePreset = CyclesRenderSettings.FromPreset(preset == CyclesQualityPreset.Custom ? CyclesQualityPreset.Balanced : preset);
        var blendPath = _cyclesBlendPathEdit.Text.Trim();
        return basePreset with
        {
            QualityPreset = preset,
            Samples = (int)Math.Round(_cyclesSamplesSpin.Value),
            MaxBounces = (int)Math.Round(_cyclesBouncesSpin.Value),
            UseAdaptiveSampling = _cyclesAdaptiveCheck.ButtonPressed,
            Device = (CyclesDevicePreference)_cyclesDeviceOption.GetSelectedId(),
            Denoiser = (CyclesDenoiserMode)_cyclesDenoiserOption.GetSelectedId(),
            ColorManagement = (CyclesColorManagementMode)_cyclesColorMgmtOption.GetSelectedId(),
            UseDepthOfField = _cyclesDofCheck.ButtonPressed,
            UseMotionBlur = _cyclesMotionBlurCheck.ButtonPressed,
            UseTransparentBackground = _cyclesTransparentBgCheck.ButtonPressed,
            IncludeReferenceFloor = _cyclesIncludeFloorCheck.ButtonPressed,
            KeepIntermediateFiles = _cyclesKeepStagingCheck.ButtonPressed,
            SaveBlendFilePath = string.IsNullOrWhiteSpace(blendPath) ? null : blendPath,
            BlenderExecutablePath = _configuredBlenderPath
        };
    }

    private async void OnStartRenderPressed()
    {
        if (_renderCts is not null)
            return;

        var timeline = _getCompiledTimeline();
        if (timeline is null || timeline.HasErrors)
        {
            SetProgressMessage(Loc.T("export.error_fix_timeline"), isError: true);
            return;
        }

        var engine = GetSelectedEngine();
        var (kind, codec) = GetSelectedFormat();
        LookbookPresetId? lookbookOverride = _lookbookOverrideOption.Selected > 0
            ? (LookbookPresetId)(_lookbookOverrideOption.GetSelectedId() - 1)
            : null;

        var settings = new RenderExportSettings
        {
            OutputPath = _outputPathEdit.Text.Trim(),
            OutputKind = kind,
            Width = (int)_widthSpin.Value,
            Height = (int)_heightSpin.Value,
            FramesPerSecond = (int)_fpsSpin.Value,
            Crf = (int)_crfSpin.Value,
            StartTimeSeconds = (float)_startSpin.Value,
            EndTimeSeconds = (float)_endSpin.Value,
            LookbookOverride = lookbookOverride,
            VideoCodec = codec,
            FfmpegExecutablePath = _configuredFfmpegPath,
            EncoderBackend = GetSelectedEncoderBackend(),
            UseAsyncPipeline = _useAsyncPipeline,
            AsyncQueueCapacity = _asyncQueueCapacity,
            PreferNativeLibavEncoder = _preferNativeLibavEncoder,
            RenderEngine = engine,
            CyclesSettings = engine == RenderEngineKind.BlenderCycles ? BuildCyclesSettingsFromUi() : null
        };

        TrySavePersistedSettings();

        _renderCts = new CancellationTokenSource();
        _onRenderActiveChanged?.Invoke(true);
        SetBusy(true);
        _progressBar.Value = 0;
        SetProgressMessage(engine == RenderEngineKind.BlenderCycles
            ? Loc.T("export.cycles_starting")
            : Loc.T("export.starting"));

        try
        {
            RenderJobResult result;
            if (engine == RenderEngineKind.BlenderCycles)
            {
                if (_cyclesRenderer is null)
                {
                    result = new RenderJobResult
                    {
                        Succeeded = false,
                        Cancelled = false,
                        FramesRendered = 0,
                        OutputPath = settings.OutputPath,
                        UsedHeadlessDummyFallback = false,
                        ErrorMessage = "Offline Blender Cycles renderer is not initialized."
                    };
                }
                else
                {
                    result = await _cyclesRenderer.RenderAsync(
                        timeline,
                        settings,
                        progress =>
                        {
                            Callable.From(() =>
                            {
                                if (!IsInsideTree())
                                    return;
                                _progressBar.Value = Math.Clamp(progress.Percent, 0.0, 100.0);
                                var devTag = !string.IsNullOrWhiteSpace(progress.ResolvedDevice)
                                    ? $" [{progress.ResolvedDevice}]"
                                    : string.Empty;
                                SetProgressMessage($"{progress.StageMessage}{devTag}");
                            }).CallDeferred();
                        },
                        _renderCts.Token);
                }
            }
            else
            {
                result = await _renderer.RenderAsync(
                    timeline,
                    settings,
                    progress =>
                    {
                        _progressBar.Value = progress.TotalFrames > 0
                            ? (progress.CompletedFrames * 100.0) / progress.TotalFrames
                            : 100.0;
                        var fpsTag = progress.FramesPerSecond > 0.5f
                            ? $" · {progress.FramesPerSecond:0.0} fps"
                            : string.Empty;
                        var codecTag = !string.IsNullOrWhiteSpace(progress.ActiveEncoder)
                            ? $" · {progress.ActiveEncoder}"
                            : string.Empty;
                        var encodedTag = _useAsyncPipeline && progress.EncodedFrames < progress.CompletedFrames
                            ? Loc.Format("export.encoded_frames_tag", progress.EncodedFrames, progress.TotalFrames)
                            : string.Empty;
                        SetProgressMessage(Loc.Format(
                            "export.rendering_frame_detail",
                            progress.CompletedFrames,
                            progress.TotalFrames,
                            encodedTag,
                            $"{progress.TimestampSeconds:0.00}",
                            fpsTag,
                            codecTag));
                    },
                    _renderCts.Token);
            }

            if (result.Succeeded)
            {
                _progressBar.Value = 100;
                var avgFps = result.ElapsedSeconds > 0.001
                    ? result.FramesRendered / result.ElapsedSeconds
                    : 0.0;
                var codecSuffix = !string.IsNullOrWhiteSpace(result.ActiveVideoCodec)
                    ? $", {result.ActiveVideoCodec}"
                    : string.Empty;
                var perfSuffix = result.ElapsedSeconds > 0.001
                    ? $" in {result.ElapsedSeconds:0.00}s ({avgFps:0.0} fps{codecSuffix})"
                    : string.Empty;
                var msg = $"Export complete: {result.FramesRendered} frame(s){perfSuffix} -> {result.OutputPath}";
                SetProgressMessage(msg);
                _reportStatus(msg, false);
            }
            else if (result.Cancelled)
            {
                var cancelMsg = Loc.Format("export.cancelled", result.FramesRendered);
                SetProgressMessage(cancelMsg, isError: true);
                _reportStatus(cancelMsg, true);
            }
            else
            {
                var err = Loc.Format("export.failed", result.ErrorMessage);
                SetProgressMessage(err, isError: true);
                _reportStatus(err, true);
            }

            _onRenderFinished?.Invoke(result);
        }
        catch (Exception ex)
        {
            var err = Loc.Format("export.failed", ex.Message);
            SetProgressMessage(err, isError: true);
            _reportStatus(err, true);
        }
        finally
        {
            _renderCts?.Dispose();
            _renderCts = null;
            SetBusy(false);
            _onRenderActiveChanged?.Invoke(false);
            _restoreViewportAfterRender();
        }
    }

    public override void _ExitTree()
    {
        if (_renderCts is not null)
        {
            try { _renderCts.Cancel(); } catch (ObjectDisposedException) { }
            _renderCts.Dispose();
            _renderCts = null;
        }
    }

    private void OnCloseRequested()
    {
        if (_renderCts is not null)
            _renderCts.Cancel();
        TrySavePersistedSettings();
        Hide();
    }

    private void TryLoadPersistedSettings()
    {
        if (string.IsNullOrWhiteSpace(_settingsPersistencePath) || !File.Exists(_settingsPersistencePath))
            return;

        try
        {
            var json = File.ReadAllText(_settingsPersistencePath);
            var saved = JsonSerializer.Deserialize<PersistedExportSettings>(json, SettingsJsonOptions);
            if (saved is null)
                return;

            _suppressSaveSettings = true;
            _suppressResEvents = true;
            _suppressFpsEvents = true;
            _suppressCyclesPresetEvents = true;
            try
            {
                if (saved.RenderEngine.HasValue && Enum.IsDefined(typeof(RenderEngineKind), saved.RenderEngine.Value))
                {
                    var engineIdx = _engineOption.GetItemIndex(saved.RenderEngine.Value);
                    if (engineIdx >= 0)
                        _engineOption.Selected = engineIdx;
                }

                if (saved.FormatIndex >= 0 && saved.FormatIndex < _formatOption.ItemCount)
                    _formatOption.Selected = saved.FormatIndex;

                if (saved.EncoderBackend.HasValue && Enum.IsDefined(typeof(VideoEncoderBackend), saved.EncoderBackend.Value))
                {
                    _desiredEncoderBackend = (VideoEncoderBackend)saved.EncoderBackend.Value;
                    _hasSavedEncoderPreference = true;
                    AppSettingsOverlay.PopulateCompatibleEncoders(_encoderOption, _cachedHwCaps, _desiredEncoderBackend);
                }

                if (saved.Width >= 64 && saved.Width <= 7680)
                    _widthSpin.Value = saved.Width;
                if (saved.Height >= 64 && saved.Height <= 4320)
                    _heightSpin.Value = saved.Height;

                if (saved.FramesPerSecond is >= 1 and <= 120)
                {
                    _fpsSpin.Value = saved.FramesPerSecond.Value;
                    _hasSavedFpsPreference = true;
                }

                if (saved.Crf >= 0 && saved.Crf <= 51)
                    _crfSpin.Value = saved.Crf;

                var lookbookIdx = _lookbookOverrideOption.GetItemIndex(saved.LookbookOverrideId);
                if (lookbookIdx >= 0)
                    _lookbookOverrideOption.Selected = lookbookIdx;

                if (!string.IsNullOrWhiteSpace(saved.OutputPath))
                {
                    _outputPathEdit.Text = saved.OutputPath;
                    _hasSavedOutputPath = true;
                }

                // Step 4.5 Cycles persisted preferences
                if (saved.CyclesSamples is >= 1 and <= 16384)
                    _cyclesSamplesSpin.Value = saved.CyclesSamples.Value;
                if (saved.CyclesMaxBounces is >= 0 and <= 64)
                    _cyclesBouncesSpin.Value = saved.CyclesMaxBounces.Value;
                if (saved.CyclesDevice.HasValue && Enum.IsDefined(typeof(CyclesDevicePreference), saved.CyclesDevice.Value))
                {
                    _desiredCyclesDevice = (CyclesDevicePreference)saved.CyclesDevice.Value;
                    PopulateCompatibleCyclesDevices(_cachedCyclesCaps, _desiredCyclesDevice);
                }
                if (saved.CyclesDenoiser.HasValue && Enum.IsDefined(typeof(CyclesDenoiserMode), saved.CyclesDenoiser.Value))
                {
                    _desiredCyclesDenoiser = (CyclesDenoiserMode)saved.CyclesDenoiser.Value;
                    PopulateCompatibleCyclesDenoisers(_cachedCyclesCaps, _desiredCyclesDenoiser);
                }
                if (saved.CyclesColorManagement.HasValue && Enum.IsDefined(typeof(CyclesColorManagementMode), saved.CyclesColorManagement.Value))
                {
                    var idx = _cyclesColorMgmtOption.GetItemIndex(saved.CyclesColorManagement.Value);
                    if (idx >= 0) _cyclesColorMgmtOption.Selected = idx;
                }
                if (saved.CyclesAdaptiveSampling.HasValue)
                    _cyclesAdaptiveCheck.ButtonPressed = saved.CyclesAdaptiveSampling.Value;
                if (saved.CyclesDepthOfField.HasValue)
                    _cyclesDofCheck.ButtonPressed = saved.CyclesDepthOfField.Value;
                if (saved.CyclesMotionBlur.HasValue)
                    _cyclesMotionBlurCheck.ButtonPressed = saved.CyclesMotionBlur.Value;
                if (saved.CyclesTransparentBackground.HasValue)
                    _cyclesTransparentBgCheck.ButtonPressed = saved.CyclesTransparentBackground.Value;
                if (saved.CyclesIncludeFloor.HasValue)
                    _cyclesIncludeFloorCheck.ButtonPressed = saved.CyclesIncludeFloor.Value;
                if (saved.CyclesKeepStaging.HasValue)
                    _cyclesKeepStagingCheck.ButtonPressed = saved.CyclesKeepStaging.Value;
                if (!string.IsNullOrWhiteSpace(saved.CyclesSaveBlendPath))
                    _cyclesBlendPathEdit.Text = saved.CyclesSaveBlendPath;
            }
            finally
            {
                _suppressResEvents = false;
                _suppressFpsEvents = false;
                _suppressCyclesPresetEvents = false;
                SyncResolutionPresetFromSpinBoxes();
                SyncFpsPresetFromSpinBox((int)Math.Round(_fpsSpin.Value));
                SyncCyclesPresetFromSpins();
                UpdateEngineUiVisibility();
                UpdateExtensionAndFfmpegBanner();
                _suppressSaveSettings = false;
            }
        }
        catch (Exception)
        {
            // Ignore unreadable/corrupt export preferences and keep defaults.
        }
    }

    private void TrySavePersistedSettings()
    {
        if (_suppressSaveSettings || _isHeadless || string.IsNullOrWhiteSpace(_settingsPersistencePath))
            return;

        try
        {
            var dir = Path.GetDirectoryName(_settingsPersistencePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var payload = new PersistedExportSettings
            {
                Version = 2,
                RenderEngine = _engineOption.GetSelectedId(),
                FormatIndex = _formatOption.Selected,
                EncoderBackend = _hasSavedEncoderPreference ? _encoderOption.GetSelectedId() : null,
                Width = (int)Math.Round(_widthSpin.Value),
                Height = (int)Math.Round(_heightSpin.Value),
                FramesPerSecond = _hasSavedFpsPreference ? (int)Math.Round(_fpsSpin.Value) : null,
                Crf = (int)Math.Round(_crfSpin.Value),
                LookbookOverrideId = _lookbookOverrideOption.GetSelectedId(),
                OutputPath = _hasSavedOutputPath ? _outputPathEdit.Text.Trim() : null,
                CyclesSamples = (int)Math.Round(_cyclesSamplesSpin.Value),
                CyclesMaxBounces = (int)Math.Round(_cyclesBouncesSpin.Value),
                CyclesDevice = _cyclesDeviceOption.GetSelectedId(),
                CyclesDenoiser = _cyclesDenoiserOption.GetSelectedId(),
                CyclesColorManagement = _cyclesColorMgmtOption.GetSelectedId(),
                CyclesAdaptiveSampling = _cyclesAdaptiveCheck.ButtonPressed,
                CyclesDepthOfField = _cyclesDofCheck.ButtonPressed,
                CyclesMotionBlur = _cyclesMotionBlurCheck.ButtonPressed,
                CyclesTransparentBackground = _cyclesTransparentBgCheck.ButtonPressed,
                CyclesIncludeFloor = _cyclesIncludeFloorCheck.ButtonPressed,
                CyclesKeepStaging = _cyclesKeepStagingCheck.ButtonPressed,
                CyclesSaveBlendPath = string.IsNullOrWhiteSpace(_cyclesBlendPathEdit.Text) ? null : _cyclesBlendPathEdit.Text.Trim()
            };

            File.WriteAllText(_settingsPersistencePath, JsonSerializer.Serialize(payload, SettingsJsonOptions));
        }
        catch (Exception)
        {
            // Ignore write errors in read-only sandboxes.
        }
    }

    private sealed class PersistedExportSettings
    {
        public int Version { get; set; } = 2;
        public int? RenderEngine { get; set; }
        public int FormatIndex { get; set; }
        public int? EncoderBackend { get; set; }
        public int Width { get; set; } = 1280;
        public int Height { get; set; } = 720;
        public int? FramesPerSecond { get; set; }
        public int Crf { get; set; } = 18;
        public int LookbookOverrideId { get; set; }
        public string? OutputPath { get; set; }
        public int? CyclesSamples { get; set; }
        public int? CyclesMaxBounces { get; set; }
        public int? CyclesDevice { get; set; }
        public int? CyclesDenoiser { get; set; }
        public int? CyclesColorManagement { get; set; }
        public bool? CyclesAdaptiveSampling { get; set; }
        public bool? CyclesDepthOfField { get; set; }
        public bool? CyclesMotionBlur { get; set; }
        public bool? CyclesTransparentBackground { get; set; }
        public bool? CyclesIncludeFloor { get; set; }
        public bool? CyclesKeepStaging { get; set; }
        public string? CyclesSaveBlendPath { get; set; }
    }

    private void SetBusy(bool busy)
    {
        var isVideo = GetSelectedFormat().Kind is RenderOutputKind.Mp4Video or RenderOutputKind.WebMVideo or RenderOutputKind.MkvVideo;
        _addToQueueButton.Disabled = busy;
        _renderButton.Disabled = busy;
        _cancelButton.Disabled = !busy;
        _closeButton.Disabled = busy;
        _engineOption.Disabled = busy;
        _formatOption.Disabled = busy;
        _encoderOption.Disabled = busy || !isVideo;
        _resolutionPresetOption.Disabled = busy;
        _widthSpin.Editable = !busy;
        _heightSpin.Editable = !busy;
        _fpsPresetOption.Disabled = busy;
        _fpsSpin.Editable = !busy;
        _crfSpin.Editable = !busy && isVideo;
        _lookbookOverrideOption.Disabled = busy;
        _startSpin.Editable = !busy;
        _endSpin.Editable = !busy;
        _outputPathEdit.Editable = !busy;
        _browseOutputButton.Disabled = busy;

        _cyclesPresetOption.Disabled = busy;
        _cyclesSamplesSpin.Editable = !busy;
        _cyclesBouncesSpin.Editable = !busy;
        _cyclesDeviceOption.Disabled = busy;
        _cyclesDenoiserOption.Disabled = busy;
        _cyclesColorMgmtOption.Disabled = busy;
        _cyclesAdaptiveCheck.Disabled = busy;
        _cyclesDofCheck.Disabled = busy;
        _cyclesMotionBlurCheck.Disabled = busy;
        _cyclesTransparentBgCheck.Disabled = busy;
        _cyclesIncludeFloorCheck.Disabled = busy;
        _cyclesKeepStagingCheck.Disabled = busy;
        _cyclesBlendPathEdit.Editable = !busy;
        _browseBlendButton.Disabled = busy;
        _clearBlendButton.Disabled = busy;
    }

    private VideoEncoderBackend GetSelectedEncoderBackend()
    {
        var id = _encoderOption.GetSelectedId();
        return Enum.IsDefined(typeof(VideoEncoderBackend), id)
            ? (VideoEncoderBackend)id
            : VideoEncoderBackend.Auto;
    }

    private async void TriggerAsyncHardwareProbe()
    {
        var ffmpeg = FfmpegCliVideoEncoder.DiscoverFfmpegPath(_configuredFfmpegPath);
        if (string.IsNullOrWhiteSpace(ffmpeg))
            return;

        if (FfmpegHardwareEncoders.TryGetCachedCapabilities(ffmpeg, out var cached))
        {
            _cachedHwCaps = cached;
            RefreshCompatibleEncodersFromCache();
            UpdateExtensionAndFfmpegBanner();
            return;
        }

        if (string.Equals(_probingFfmpegPath, ffmpeg, StringComparison.OrdinalIgnoreCase))
            return;

        _probingFfmpegPath = ffmpeg;
        try
        {
            var caps = await FfmpegHardwareEncoders.ProbeCapabilitiesAsync(ffmpeg);
            if (!IsInsideTree())
                return;

            _cachedHwCaps = caps;
            RefreshCompatibleEncodersFromCache();
            UpdateExtensionAndFfmpegBanner();
        }
        catch (Exception)
        {
            // Ignore probe errors; banner remains valid with CPU fallback.
        }
        finally
        {
            if (string.Equals(_probingFfmpegPath, ffmpeg, StringComparison.OrdinalIgnoreCase))
                _probingFfmpegPath = null;
        }
    }

    private void RefreshCompatibleEncodersFromCache()
    {
        _suppressSaveSettings = true;
        try
        {
            AppSettingsOverlay.PopulateCompatibleEncoders(_encoderOption, _cachedHwCaps, _desiredEncoderBackend);
        }
        finally
        {
            _suppressSaveSettings = false;
        }
    }

    private (RenderOutputKind Kind, string? Codec) GetSelectedFormat() => _formatOption.Selected switch
    {
        1 => (RenderOutputKind.Mp4Video, "libx265"),
        2 => (RenderOutputKind.WebMVideo, "libvpx-vp9"),
        3 => (RenderOutputKind.MkvVideo, "libx264"),
        4 => (RenderOutputKind.PngSequence, null),
        5 => (RenderOutputKind.ExrSequence, null),
        _ => (RenderOutputKind.Mp4Video, "libx264")
    };

    private CheckBox MakeCyclesCheck(string text, bool defaultValue)
    {
        var cb = new CheckBox
        {
            Text = text,
            ButtonPressed = defaultValue,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true
        };
        cb.Toggled += _ => TrySavePersistedSettings();
        return cb;
    }

    private static HBoxContainer MakeRow(string labelText, Control editor)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(new Label
        {
            Text = labelText,
            CustomMinimumSize = new Vector2(115, 0)
        });
        editor.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(editor);
        return row;
    }
}
