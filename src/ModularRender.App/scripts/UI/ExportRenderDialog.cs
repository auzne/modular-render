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
/// (via FFmpeg CLI stdin piping) and <c>PNG</c>/<c>EXR</c> image sequence rendering.
/// Supports HD/FHD/1440p/4K UHD resolution presets, 24/30/60 FPS presets with manual override,
/// Lookbook overrides, and completion callbacks for the Activity/Notifications dock.
/// </summary>
public sealed partial class ExportRenderDialog : Window
{
    private readonly DeterministicSceneRenderer _renderer;
    private readonly Func<CompiledTimeline?> _getCompiledTimeline;
    private readonly Action<string, bool> _reportStatus;
    private readonly Action _restoreViewportAfterRender;
    private readonly Action<bool>? _onRenderActiveChanged;
    private readonly Action<RenderJobResult>? _onRenderFinished;
    private readonly bool _isHeadless;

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
    private readonly Label _ffmpegStatusLabel;
    private readonly ProgressBar _progressBar;
    private readonly Label _progressLabel;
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
    private string? _defaultExportDirectory;
    private bool _useNativeFileDialogs = true;
    private bool _useAsyncPipeline = true;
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
    private bool _suppressSaveSettings;

    public ExportRenderDialog(
        DeterministicSceneRenderer renderer,
        Func<CompiledTimeline?> getCompiledTimeline,
        Action<string, bool> reportStatus,
        Action restoreViewportAfterRender,
        Action<bool>? onRenderActiveChanged = null,
        Action<RenderJobResult>? onRenderFinished = null)
    {
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _getCompiledTimeline = getCompiledTimeline ?? throw new ArgumentNullException(nameof(getCompiledTimeline));
        _reportStatus = reportStatus ?? throw new ArgumentNullException(nameof(reportStatus));
        _restoreViewportAfterRender = restoreViewportAfterRender ?? throw new ArgumentNullException(nameof(restoreViewportAfterRender));
        _onRenderActiveChanged = onRenderActiveChanged;
        _onRenderFinished = onRenderFinished;
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        Title = Loc.T("export.title", "Export Video / Image Sequence");
        Size = new Vector2I(560, 520);
        Exclusive = false;
        Visible = false;
        CloseRequested += OnCloseRequested;

        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 14);
        margin.AddThemeConstantOverride("margin_right", 14);
        margin.AddThemeConstantOverride("margin_top", 12);
        margin.AddThemeConstantOverride("margin_bottom", 12);
        AddChild(margin);

        var root = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        margin.AddChild(root);

        _formatOption = new OptionButton();
        _formatOption.AddItem(Loc.T("export.format_mp4_h264", "MP4 Video (H.264 / libx264)"), 0);
        _formatOption.AddItem(Loc.T("export.format_mp4_h265", "MP4 Video (H.265 / libx265)"), 1);
        _formatOption.AddItem(Loc.T("export.format_webm_vp9", "WebM Video (VP9 / libvpx-vp9)"), 2);
        _formatOption.AddItem(Loc.T("export.format_mkv_h264", "MKV Video (H.264 / libx264)"), 3);
        _formatOption.AddItem(Loc.T("export.format_png", "PNG Image Sequence (8-bit)"), 4);
        _formatOption.AddItem(Loc.T("export.format_exr", "EXR Image Sequence (HDR Linear)"), 5);
        _formatOption.ItemSelected += _ =>
        {
            UpdateExtensionAndFfmpegBanner();
            TrySavePersistedSettings();
        };
        root.AddChild(MakeRow(Loc.T("export.format_label", "Format"), _formatOption));

        _encoderOption = new OptionButton();
        AppSettingsOverlay.PopulateCompatibleEncoders(_encoderOption, capabilities: null, _desiredEncoderBackend);
        _encoderOption.ItemSelected += _ =>
        {
            _desiredEncoderBackend = GetSelectedEncoderBackend();
            _hasSavedEncoderPreference = true;
            UpdateExtensionAndFfmpegBanner();
            TrySavePersistedSettings();
        };
        root.AddChild(MakeRow(Loc.T("export.encoder_label", "Encoder"), _encoderOption));

        _resolutionPresetOption = new OptionButton();
        _resolutionPresetOption.AddItem(Loc.T("export.res_720p", "1280 x 720 (HD / 720p)"), 0);
        _resolutionPresetOption.AddItem(Loc.T("export.res_1080p", "1920 x 1080 (Full HD / 1080p)"), 1);
        _resolutionPresetOption.AddItem(Loc.T("export.res_1440p", "2560 x 1440 (QHD / 1440p)"), 2);
        _resolutionPresetOption.AddItem(Loc.T("export.res_2160p", "3840 x 2160 (4K UHD / 2160p)"), 3);
        _resolutionPresetOption.AddItem(Loc.T("export.res_480p", "854 x 480 (Fast Preview)"), 4);
        _resolutionPresetOption.AddItem(Loc.T("common.custom", "Custom"), 5);
        root.AddChild(MakeRow(Loc.T("export.resolution_label", "Resolution"), _resolutionPresetOption));

        var dimsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _widthSpin = new SpinBox { MinValue = 64, MaxValue = 7680, Step = 2, Value = 1280, Suffix = "px", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _heightSpin = new SpinBox { MinValue = 64, MaxValue = 4320, Step = 2, Value = 720, Suffix = "px", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        dimsRow.AddChild(_widthSpin);
        dimsRow.AddChild(new Label { Text = " x " });
        dimsRow.AddChild(_heightSpin);
        root.AddChild(MakeRow(Loc.T("export.size_label", "Size"), dimsRow));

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
        _fpsPresetOption.AddItem(Loc.T("export.fps_24", "24 fps (Cinema)"), 24);
        _fpsPresetOption.AddItem(Loc.T("export.fps_30", "30 fps (Standard)"), 30);
        _fpsPresetOption.AddItem(Loc.T("export.fps_60", "60 fps (Smooth)"), 60);
        _fpsPresetOption.AddItem(Loc.T("common.custom", "Custom"), 0);
        _fpsPresetOption.Selected = 1; // 30 fps default
        root.AddChild(MakeRow(Loc.T("export.fps_preset_label", "FPS Preset"), _fpsPresetOption));

        var fpsCrfRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _fpsSpin = new SpinBox { MinValue = 1, MaxValue = 120, Step = 1, Value = 30, Suffix = "fps", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _crfSpin = new SpinBox { MinValue = 0, MaxValue = 51, Step = 1, Value = 18, Prefix = "CRF ", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        fpsCrfRow.AddChild(_fpsSpin);
        fpsCrfRow.AddChild(_crfSpin);
        root.AddChild(MakeRow(Loc.T("export.fps_quality_label", "FPS / Quality"), fpsCrfRow));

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
        _lookbookOverrideOption.AddItem(Loc.T("export.lookbook_default", "Timeline Default"), 0);
        foreach (var preset in LookbookPresetCatalog.AllPresets)
            _lookbookOverrideOption.AddItem($"{preset.DisplayName} [{preset.Tier}]", (int)preset.Id + 1);
        _lookbookOverrideOption.ItemSelected += _ => TrySavePersistedSettings();
        root.AddChild(MakeRow(Loc.T("export.lookbook_label", "Lookbook"), _lookbookOverrideOption));

        var rangeRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _startSpin = new SpinBox { MinValue = 0, MaxValue = 3600, Step = 0.05, Value = 0, Suffix = "s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _endSpin = new SpinBox { MinValue = 0, MaxValue = 3600, Step = 0.05, Value = 5, Suffix = "s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rangeRow.AddChild(_startSpin);
        rangeRow.AddChild(new Label { Text = Loc.T("export.time_to", " to ") });
        rangeRow.AddChild(_endSpin);
        root.AddChild(MakeRow(Loc.T("export.time_range_label", "Time Range"), rangeRow));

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
        var browseBtn = new Button { Text = Loc.T("common.browse", "Browse...") };
        browseBtn.Pressed += OnBrowsePressed;
        pathRow.AddChild(_outputPathEdit);
        pathRow.AddChild(browseBtn);
        root.AddChild(MakeRow(Loc.T("export.output_label", "Output"), pathRow));

        _ffmpegStatusLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = WorkspaceThemeManager.CurrentPalette.SeveritySuccess
        };
        root.AddChild(_ffmpegStatusLabel);

        root.AddChild(new HSeparator());

        _progressBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 0 };
        root.AddChild(_progressBar);

        _progressLabel = new Label
        {
            Text = Loc.T("export.ready", "Ready to export."),
            Modulate = WorkspaceThemeManager.CurrentPalette.TextSecondary,
            ClipText = true
        };
        root.AddChild(_progressLabel);

        var buttonsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        _renderButton = new Button { Text = Loc.T("export.start_render", "Start Render") };
        _renderButton.Pressed += OnStartRenderPressed;
        _cancelButton = new Button { Text = Loc.T("export.cancel_render", "Cancel Render"), Disabled = true };
        _cancelButton.Pressed += () => _renderCts?.Cancel();
        _closeButton = new Button { Text = Loc.T("common.close", "Close") };
        _closeButton.Pressed += OnCloseRequested;
        buttonsRow.AddChild(_renderButton);
        buttonsRow.AddChild(_cancelButton);
        buttonsRow.AddChild(_closeButton);
        root.AddChild(buttonsRow);
    }

    /// <summary>
    /// Enables JSON persistence of the last selected export options (format, resolution, FPS, CRF,
    /// Lookbook override, and output path) across sessions.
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
        _defaultExportDirectory = settings.DefaultExportDirectory;
        _useNativeFileDialogs = settings.UseNativeFileDialogs;
        _useAsyncPipeline = settings.AsyncExportPipeline;
        _asyncQueueCapacity = settings.AsyncExportQueueCapacity;

        var ffmpeg = FfmpegCliVideoEncoder.DiscoverFfmpegPath(_configuredFfmpegPath);
        if (FfmpegHardwareEncoders.TryGetCachedCapabilities(ffmpeg, out var cachedCaps))
            _cachedHwCaps = cachedCaps;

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

        UpdateExtensionAndFfmpegBanner();
    }

    public void OpenWithTimeline(CompiledTimeline? timeline)
    {
        if (!_hasSavedFpsPreference)
            ApplyFpsToUi(_defaultAppFps);

        if (timeline is not null)
        {
            _startSpin.Value = 0;
            _endSpin.Value = MathF.Max(0.1f, timeline.TotalDuration);
        }

        _progressBar.Value = 0;
        _progressLabel.Text = Loc.T("export.ready", "Ready to export.");
        UpdateExtensionAndFfmpegBanner();
        TriggerAsyncHardwareProbe();
        PopupCentered();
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
        _crfSpin.Editable = isVideo;
        _encoderOption.Disabled = !isVideo || _renderCts is not null;

        var palette = WorkspaceThemeManager.CurrentPalette;
        var ffmpeg = FfmpegCliVideoEncoder.DiscoverFfmpegPath(_configuredFfmpegPath);
        if (!isVideo)
        {
            var modeTag = _useAsyncPipeline ? "async multi-threaded save" : "synchronous save";
            _ffmpegStatusLabel.Text = Loc.FormatFallback(
                "export.banner_image_seq_async",
                "Native Godot 4 image sequence export ({0}, no external encoder required).",
                modeTag);
            _ffmpegStatusLabel.Modulate = palette.SeveritySuccess;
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
            var pipeInfo = _useAsyncPipeline ? "async queue" : "sync";
            _ffmpegStatusLabel.Text = $"FFmpeg ready [{resolvedCodec} · {pipeInfo} · {gpuInfo}] — {ffmpeg}";
            _ffmpegStatusLabel.Modulate = palette.SeveritySuccess;
        }
        else
        {
            _ffmpegStatusLabel.Text = Loc.T("export.banner_ffmpeg_missing", "FFmpeg not found on PATH. Install FFmpeg or set MODULAR_RENDER_FFMPEG to export video.");
            _ffmpegStatusLabel.Modulate = palette.SeverityWarning;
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
            Title = Loc.T("export.browse_title", "Choose Export Output Path"),
            FileMode = FileDialog.FileModeEnum.SaveFile,
            Access = FileDialog.AccessEnum.Filesystem,
            Filters = filters,
            UseNativeDialog = !_isHeadless && _useNativeFileDialogs,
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

    private async void OnStartRenderPressed()
    {
        if (_renderCts is not null)
            return;

        var timeline = _getCompiledTimeline();
        if (timeline is null || timeline.HasErrors)
        {
            _progressLabel.Text = Loc.T("export.error_fix_timeline", "Fix timeline compilation errors before exporting.");
            return;
        }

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
            AsyncQueueCapacity = _asyncQueueCapacity
        };

        TrySavePersistedSettings();

        _renderCts = new CancellationTokenSource();
        _onRenderActiveChanged?.Invoke(true);
        SetBusy(true);
        _progressBar.Value = 0;
        _progressLabel.Text = Loc.T("export.starting", "Starting deterministic render...");

        try
        {
            var result = await _renderer.RenderAsync(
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
                        ? $" (encoded {progress.EncodedFrames}/{progress.TotalFrames})"
                        : string.Empty;
                    _progressLabel.Text = $"Rendering frame {progress.CompletedFrames}/{progress.TotalFrames}{encodedTag} (t = {progress.TimestampSeconds:0.00}s{fpsTag}{codecTag})...";
                },
                _renderCts.Token);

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
                _progressLabel.Text = msg;
                _reportStatus(msg, false);
            }
            else if (result.Cancelled)
            {
                _progressLabel.Text = Loc.FormatFallback("export.cancelled", "Export cancelled after {0} frame(s).", result.FramesRendered);
                _reportStatus(_progressLabel.Text, true);
            }
            else
            {
                var err = Loc.FormatFallback("export.failed", "Export failed: {0}", result.ErrorMessage);
                _progressLabel.Text = err;
                _reportStatus(err, true);
            }

            _onRenderFinished?.Invoke(result);
        }
        finally
        {
            _renderCts.Dispose();
            _renderCts = null;
            SetBusy(false);
            _onRenderActiveChanged?.Invoke(false);
            _restoreViewportAfterRender();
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
            try
            {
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
            }
            finally
            {
                _suppressResEvents = false;
                _suppressFpsEvents = false;
                SyncResolutionPresetFromSpinBoxes();
                SyncFpsPresetFromSpinBox((int)Math.Round(_fpsSpin.Value));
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
                Version = 1,
                FormatIndex = _formatOption.Selected,
                EncoderBackend = _hasSavedEncoderPreference ? _encoderOption.GetSelectedId() : null,
                Width = (int)Math.Round(_widthSpin.Value),
                Height = (int)Math.Round(_heightSpin.Value),
                FramesPerSecond = _hasSavedFpsPreference ? (int)Math.Round(_fpsSpin.Value) : null,
                Crf = (int)Math.Round(_crfSpin.Value),
                LookbookOverrideId = _lookbookOverrideOption.GetSelectedId(),
                OutputPath = _hasSavedOutputPath ? _outputPathEdit.Text.Trim() : null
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
        public int Version { get; set; } = 1;
        public int FormatIndex { get; set; }
        public int? EncoderBackend { get; set; }
        public int Width { get; set; } = 1280;
        public int Height { get; set; } = 720;
        public int? FramesPerSecond { get; set; }
        public int Crf { get; set; } = 18;
        public int LookbookOverrideId { get; set; }
        public string? OutputPath { get; set; }
    }

    private void SetBusy(bool busy)
    {
        _renderButton.Disabled = busy;
        _cancelButton.Disabled = !busy;
        _closeButton.Disabled = busy;
        _formatOption.Disabled = busy;
        _encoderOption.Disabled = busy || GetSelectedFormat().Kind is RenderOutputKind.PngSequence or RenderOutputKind.ExrSequence;
        _resolutionPresetOption.Disabled = busy;
        _fpsPresetOption.Disabled = busy;
        _lookbookOverrideOption.Disabled = busy;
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

    private static HBoxContainer MakeRow(string labelText, Control editor)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(new Label
        {
            Text = labelText,
            CustomMinimumSize = new Vector2(105, 0)
        });
        editor.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(editor);
        return row;
    }
}
