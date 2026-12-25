using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using ModularRender.Core.Localization;
using ModularRender.Core.Rigging;

namespace ModularRender.App.UI;

/// <summary>
/// Interactive dialog for capturing 3D body poses from a live webcam, extracting 3D poses from a video file
/// (via optional Python + OpenCV + MediaPipe), or converting a <c>.mrpose.json</c> file directly in pure C#
/// into a portable <c>.bvh</c> motion capture clip.
/// </summary>
public sealed partial class WebcamMocapDialog : Window
{
    private readonly string _mocapOutputDirectory;
    private readonly bool _isHeadless;
    private readonly Func<bool> _useNativeFileDialogs;
    private readonly Action<string, string, bool> _onCaptureReady;

    private Label _envStatusLabel = null!;
    private Button _recheckEnvBtn = null!;
    private OptionButton _sourceModeOption = null!;
    private HBoxContainer _cameraRow = null!;
    private SpinBox _cameraIndexSpin = null!;
    private SpinBox _maxDurationSpin = null!;
    private CheckBox _showPreviewCheck = null!;
    private HBoxContainer _fileRow = null!;
    private LineEdit _sourceFileEdit = null!;
    private Button _browseSourceBtn = null!;

    private LineEdit _clipNameEdit = null!;
    private SpinBox _fpsSpin = null!;
    private OptionButton _smoothingOption = null!;
    private CheckBox _mirrorCheck = null!;
    private CheckBox _rootMotionCheck = null!;
    private CheckBox _openTrimmerCheck = null!;

    private ProgressBar _progressBar = null!;
    private Label _statusLabel = null!;
    private Button _startBtn = null!;
    private Button _stopBtn = null!;
    private Button _closeBtn = null!;

    private FileDialog? _sourceFileDialog;
    private CancellationTokenSource? _captureCts;
    private bool _isCapturing;
    private WebcamMocapEnvironmentStatus? _lastEnvStatus;

    public WebcamMocapDialog(
        string mocapOutputDirectory,
        bool isHeadless,
        Func<bool> useNativeFileDialogs,
        Action<string, string, bool> onCaptureReady)
    {
        _mocapOutputDirectory = mocapOutputDirectory ?? throw new ArgumentNullException(nameof(mocapOutputDirectory));
        _isHeadless = isHeadless;
        _useNativeFileDialogs = useNativeFileDialogs ?? throw new ArgumentNullException(nameof(useNativeFileDialogs));
        _onCaptureReady = onCaptureReady ?? throw new ArgumentNullException(nameof(onCaptureReady));

        Title = Loc.T("mocap.title");
        Size = new Vector2I(760, 580);
        MinSize = new Vector2I(680, 500);
        Transient = true;
        Exclusive = false;
        WrapControls = false;
        Visible = false;

        BuildUi();
        CloseRequested += OnCloseRequested;
    }

    public override void _ExitTree()
    {
        if (_captureCts is not null)
        {
            try { _captureCts.Cancel(); } catch (ObjectDisposedException) { }
            _captureCts.Dispose();
            _captureCts = null;
        }
    }

    public void OpenDialog()
    {
        if (string.IsNullOrWhiteSpace(_clipNameEdit.Text))
            _clipNameEdit.Text = $"Webcam_Mocap_{DateTime.Now:yyyyMMdd_HHmm}";
        UpdateSourceModeUi();
        PopupCentered();
        StartEnvironmentProbeAsync();
    }

    private void BuildUi()
    {
        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 16);
        margin.AddThemeConstantOverride("margin_right", 16);
        margin.AddThemeConstantOverride("margin_top", 14);
        margin.AddThemeConstantOverride("margin_bottom", 14);
        AddChild(margin);

        var root = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        root.AddThemeConstantOverride("separation", 10);
        margin.AddChild(root);

        var subtitle = new Label
        {
            Text = Loc.T("mocap.subtitle"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        root.AddChild(subtitle);

        // Environment probe status banner
        var envPanel = new PanelContainer();
        var envRow = new HBoxContainer();
        envRow.AddThemeConstantOverride("separation", 8);
        envPanel.AddChild(envRow);

        _envStatusLabel = new Label
        {
            Text = Loc.T("mocap.env_checking"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        envRow.AddChild(_envStatusLabel);

        _recheckEnvBtn = new Button { Text = Loc.T("mocap.recheck_btn") };
        _recheckEnvBtn.Pressed += StartEnvironmentProbeAsync;
        envRow.AddChild(_recheckEnvBtn);
        root.AddChild(envPanel);

        // Source mode row
        var sourceRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        sourceRow.AddThemeConstantOverride("separation", 8);
        sourceRow.AddChild(new Label { Text = Loc.T("mocap.source_label"), CustomMinimumSize = new Vector2(125, 0) });

        _sourceModeOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _sourceModeOption.AddItem(Loc.T("mocap.source_webcam"), (int)WebcamMocapSourceMode.LiveWebcam);
        _sourceModeOption.AddItem(Loc.T("mocap.source_video"), (int)WebcamMocapSourceMode.VideoFile);
        _sourceModeOption.AddItem(Loc.T("mocap.source_pose_json"), (int)WebcamMocapSourceMode.PoseJsonFile);
        _sourceModeOption.ItemSelected += _ => UpdateSourceModeUi();
        sourceRow.AddChild(_sourceModeOption);
        root.AddChild(sourceRow);

        // Live camera options row
        _cameraRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _cameraRow.AddThemeConstantOverride("separation", 8);
        _cameraRow.AddChild(new Label { Text = Loc.T("mocap.camera_idx_label"), CustomMinimumSize = new Vector2(125, 0) });
        _cameraIndexSpin = new SpinBox { MinValue = 0, MaxValue = 8, Step = 1, Value = 0, CustomMinimumSize = new Vector2(72, 0) };
        _cameraRow.AddChild(_cameraIndexSpin);

        _cameraRow.AddChild(new Label { Text = Loc.T("mocap.max_sec_label") });
        _maxDurationSpin = new SpinBox { MinValue = 3, MaxValue = 180, Step = 1, Value = 15, CustomMinimumSize = new Vector2(88, 0) };
        _cameraRow.AddChild(_maxDurationSpin);

        _showPreviewCheck = new CheckBox { Text = Loc.T("mocap.show_preview"), ButtonPressed = true };
        _cameraRow.AddChild(_showPreviewCheck);
        root.AddChild(_cameraRow);

        // Video / JSON file row
        _fileRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _fileRow.AddThemeConstantOverride("separation", 8);
        _fileRow.AddChild(new Label { Text = Loc.T("mocap.file_label"), CustomMinimumSize = new Vector2(125, 0) });
        _sourceFileEdit = new LineEdit
        {
            PlaceholderText = Loc.T("mocap.file_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _fileRow.AddChild(_sourceFileEdit);
        _browseSourceBtn = new Button { Text = Loc.T("common.browse") };
        _browseSourceBtn.Pressed += OpenSourceFileDialog;
        _fileRow.AddChild(_browseSourceBtn);
        root.AddChild(_fileRow);

        root.AddChild(new HSeparator());

        // Clip Name & FPS
        var nameRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        nameRow.AddThemeConstantOverride("separation", 8);
        nameRow.AddChild(new Label { Text = Loc.T("mocap.clip_name_label"), CustomMinimumSize = new Vector2(125, 0) });
        _clipNameEdit = new LineEdit
        {
            PlaceholderText = "Webcam_Mocap",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        nameRow.AddChild(_clipNameEdit);

        nameRow.AddChild(new Label { Text = Loc.T("mocap.fps_label") });
        _fpsSpin = new SpinBox { MinValue = 15, MaxValue = 60, Step = 1, Value = 30, CustomMinimumSize = new Vector2(76, 0) };
        nameRow.AddChild(_fpsSpin);
        root.AddChild(nameRow);

        // Smoothing preset
        var smoothRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        smoothRow.AddThemeConstantOverride("separation", 8);
        smoothRow.AddChild(new Label { Text = Loc.T("mocap.smoothing_label"), CustomMinimumSize = new Vector2(125, 0) });
        _smoothingOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _smoothingOption.AddItem(Loc.T("mocap.smooth_off"), (int)PoseSmoothingPreset.Off);
        _smoothingOption.AddItem(Loc.T("mocap.smooth_low"), (int)PoseSmoothingPreset.Low);
        _smoothingOption.AddItem(Loc.T("mocap.smooth_balanced"), (int)PoseSmoothingPreset.Balanced);
        _smoothingOption.AddItem(Loc.T("mocap.smooth_high"), (int)PoseSmoothingPreset.Smooth);
        _smoothingOption.Select((int)PoseSmoothingPreset.Balanced);
        smoothRow.AddChild(_smoothingOption);
        root.AddChild(smoothRow);

        // Checkboxes
        var flagsBox = new VBoxContainer();
        flagsBox.AddThemeConstantOverride("separation", 4);
        _mirrorCheck = new CheckBox { Text = Loc.T("mocap.mirror_check"), ButtonPressed = true };
        _rootMotionCheck = new CheckBox { Text = Loc.T("mocap.root_motion_check"), ButtonPressed = false };
        _openTrimmerCheck = new CheckBox { Text = Loc.T("mocap.open_trimmer_check"), ButtonPressed = true };
        flagsBox.AddChild(_mirrorCheck);
        flagsBox.AddChild(_rootMotionCheck);
        flagsBox.AddChild(_openTrimmerCheck);
        root.AddChild(flagsBox);

        root.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });

        // Progress & Status
        _progressBar = new ProgressBar
        {
            MinValue = 0,
            MaxValue = 100,
            Value = 0,
            ShowPercentage = true,
            CustomMinimumSize = new Vector2(0, 22)
        };
        root.AddChild(_progressBar);

        _statusLabel = new Label
        {
            Text = Loc.T("mocap.status_ready"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        root.AddChild(_statusLabel);

        // Footer buttons
        var footer = new HBoxContainer();
        footer.AddThemeConstantOverride("separation", 8);

        _startBtn = new Button
        {
            Text = Loc.T("mocap.start_btn"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _startBtn.Pressed += OnStartPressed;
        footer.AddChild(_startBtn);

        _stopBtn = new Button
        {
            Text = Loc.T("mocap.stop_btn"),
            Disabled = true
        };
        _stopBtn.Pressed += OnStopPressed;
        footer.AddChild(_stopBtn);

        _closeBtn = new Button { Text = Loc.T("common.close") };
        _closeBtn.Pressed += OnCloseRequested;
        footer.AddChild(_closeBtn);
        root.AddChild(footer);

        UpdateSourceModeUi();
    }

    private WebcamMocapSourceMode SelectedSourceMode =>
        (WebcamMocapSourceMode)_sourceModeOption.GetSelectedId();

    private void UpdateSourceModeUi()
    {
        var mode = SelectedSourceMode;
        _cameraRow.Visible = mode == WebcamMocapSourceMode.LiveWebcam;
        _fileRow.Visible = mode != WebcamMocapSourceMode.LiveWebcam;
        _startBtn.Text = mode switch
        {
            WebcamMocapSourceMode.LiveWebcam => Loc.T("mocap.start_webcam_btn"),
            WebcamMocapSourceMode.VideoFile => Loc.T("mocap.start_video_btn"),
            _ => Loc.T("mocap.start_json_btn")
        };

        UpdateEnvironmentBanner();
    }

    private void StartEnvironmentProbeAsync()
    {
        _envStatusLabel.Text = Loc.T("mocap.env_checking");
        _recheckEnvBtn.Disabled = true;

        _ = Task.Run(() =>
        {
            var status = WebcamMocapBridge.ProbeEnvironment();
            Callable.From(() =>
            {
                _lastEnvStatus = status;
                _recheckEnvBtn.Disabled = _isCapturing;
                UpdateEnvironmentBanner();
            }).CallDeferred();
        });
    }

    private void UpdateEnvironmentBanner()
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        if (SelectedSourceMode == WebcamMocapSourceMode.PoseJsonFile)
        {
            _envStatusLabel.Text = Loc.T("mocap.env_json_ready");
            WorkspaceThemeManager.SetLabelColor(_envStatusLabel, palette.SeveritySuccess);
            return;
        }

        if (_lastEnvStatus is null)
        {
            _envStatusLabel.Text = Loc.T("mocap.env_checking");
            WorkspaceThemeManager.SetLabelColor(_envStatusLabel, palette.TextSecondary);
            return;
        }

        _envStatusLabel.Text = _lastEnvStatus.Message;
        WorkspaceThemeManager.SetLabelColor(
            _envStatusLabel,
            _lastEnvStatus.IsReady ? palette.SeveritySuccess : palette.SeverityWarning);
    }

    private void OpenSourceFileDialog()
    {
        var isJson = SelectedSourceMode == WebcamMocapSourceMode.PoseJsonFile;
        if (_sourceFileDialog is null)
        {
            _sourceFileDialog = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                Exclusive = true,
                Transient = true,
                Size = new Vector2I(760, 500)
            };
            _sourceFileDialog.FileSelected += path =>
            {
                _sourceFileEdit.Text = path;
                if (string.IsNullOrWhiteSpace(_clipNameEdit.Text) ||
                    _clipNameEdit.Text.StartsWith("Webcam_Mocap_", StringComparison.Ordinal))
                {
                    var stem = Path.GetFileNameWithoutExtension(path);
                    if (stem.EndsWith(".mrpose", StringComparison.OrdinalIgnoreCase))
                        stem = stem[..^".mrpose".Length];
                    if (!string.IsNullOrWhiteSpace(stem))
                        _clipNameEdit.Text = stem;
                }
            };
            AddChild(_sourceFileDialog);
        }

        _sourceFileDialog.UseNativeDialog = !_isHeadless && _useNativeFileDialogs();
        _sourceFileDialog.Title = isJson
            ? Loc.T("mocap.pick_json_title")
            : Loc.T("mocap.pick_video_title");
        _sourceFileDialog.Filters = isJson
            ? ["*.mrpose.json, *.json ; 3D Pose Landmarks JSON (.mrpose.json / .json)"]
            : ["*.mp4, *.mov, *.mkv, *.webm, *.avi ; Video Files (.mp4 / .mov / .mkv / .webm / .avi)"];
        _sourceFileDialog.PopupCentered();
    }

    private void OnStartPressed()
    {
        if (_isCapturing)
            return;

        var mode = SelectedSourceMode;
        var sourceFile = _sourceFileEdit.Text.Trim();
        if (mode != WebcamMocapSourceMode.LiveWebcam &&
            (string.IsNullOrWhiteSpace(sourceFile) || !File.Exists(sourceFile)))
        {
            _statusLabel.Text = Loc.T("mocap.err_missing_file");
            return;
        }

        var clipName = string.IsNullOrWhiteSpace(_clipNameEdit.Text)
            ? $"Webcam_Mocap_{DateTime.Now:yyyyMMdd_HHmmss}"
            : _clipNameEdit.Text.Trim();

        Directory.CreateDirectory(_mocapOutputDirectory);
        var safeFileName = SanitizeFileName(clipName);
        var outputBvhPath = Path.Combine(_mocapOutputDirectory, $"{safeFileName}.bvh");
        if (File.Exists(outputBvhPath))
            outputBvhPath = Path.Combine(_mocapOutputDirectory, $"{safeFileName}_{DateTime.Now:HHmmss}.bvh");

        var options = new WebcamPoseConversionOptions(
            TargetFps: (float)_fpsSpin.Value,
            MirrorLeftRight: _mirrorCheck.ButtonPressed,
            RootMotion: _rootMotionCheck.ButtonPressed,
            Smoothing: (PoseSmoothingPreset)_smoothingOption.GetSelectedId());

        var request = new WebcamMocapCaptureRequest(
            SourceMode: mode,
            OutputBvhPath: outputBvhPath,
            ClipName: clipName,
            CameraIndex: (int)_cameraIndexSpin.Value,
            VideoOrJsonFilePath: mode == WebcamMocapSourceMode.LiveWebcam ? null : sourceFile,
            MaxDurationSeconds: (float)_maxDurationSpin.Value,
            ConversionOptions: options,
            ShowPreviewWindow: _showPreviewCheck.ButtonPressed);

        SetCapturingState(true);
        _progressBar.Value = 0;
        _statusLabel.Text = Loc.T("mocap.status_capturing");

        _captureCts?.Dispose();
        _captureCts = new CancellationTokenSource();
        var ct = _captureCts.Token;
        var openInTrimmer = _openTrimmerCheck.ButtonPressed;
        var maxSec = (float)_maxDurationSpin.Value;

        _ = Task.Run(async () =>
        {
            var result = await WebcamMocapBridge.CaptureToBvhAsync(
                request,
                progress =>
                {
                    Callable.From(() => OnCaptureProgress(progress, mode, maxSec)).CallDeferred();
                },
                ct);

            Callable.From(() => OnCaptureFinished(result, clipName, openInTrimmer)).CallDeferred();
        });
    }

    private void OnStopPressed()
    {
        if (!_isCapturing)
            return;
        _statusLabel.Text = Loc.T("mocap.status_stopping");
        _stopBtn.Disabled = true;
        _captureCts?.Cancel();
    }

    private void OnCaptureProgress(WebcamMocapProgress progress, WebcamMocapSourceMode mode, float maxSec)
    {
        if (!string.IsNullOrWhiteSpace(progress.StatusMessage))
            _statusLabel.Text = progress.StatusMessage;

        if (progress.CapturedFrames > 0)
        {
            if (mode == WebcamMocapSourceMode.VideoFile && progress.TotalFrames > 0)
            {
                _progressBar.Value = Math.Clamp(100.0 * progress.CapturedFrames / progress.TotalFrames, 0.0, 99.0);
                _statusLabel.Text = Loc.Format(
                    "mocap.progress_video",
                    progress.CapturedFrames,
                    progress.TotalFrames);
            }
            else
            {
                var pct = maxSec > 0.1f ? Math.Clamp(100.0 * progress.ElapsedSeconds / maxSec, 0.0, 99.0) : 50.0;
                _progressBar.Value = pct;
                _statusLabel.Text = Loc.Format(
                    "mocap.progress_webcam",
                    progress.CapturedFrames,
                    $"{progress.ElapsedSeconds:0.0}");
            }
        }
    }

    private void OnCaptureFinished(WebcamMocapCaptureResult result, string clipName, bool openInTrimmer)
    {
        SetCapturingState(false);

        if (!result.IsSuccess || string.IsNullOrWhiteSpace(result.OutputBvhPath))
        {
            _statusLabel.Text = Loc.Format("mocap.status_failed", result.Message);
            return;
        }

        _progressBar.Value = 100;
        _statusLabel.Text = Loc.Format("mocap.status_done", result.CapturedFrames, Path.GetFileName(result.OutputBvhPath));
        Hide();
        _onCaptureReady(result.OutputBvhPath, clipName, openInTrimmer);
    }

    private void SetCapturingState(bool capturing)
    {
        _isCapturing = capturing;
        _startBtn.Disabled = capturing;
        _stopBtn.Disabled = !capturing;
        _recheckEnvBtn.Disabled = capturing;
        _sourceModeOption.Disabled = capturing;
        _browseSourceBtn.Disabled = capturing;
        _clipNameEdit.Editable = !capturing;
    }

    private void OnCloseRequested()
    {
        if (_isCapturing)
        {
            _captureCts?.Cancel();
            return;
        }
        Hide();
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (Array.IndexOf(invalid, ch) >= 0 || char.IsWhiteSpace(ch))
                sb.Append('_');
            else
                sb.Append(ch);
        }
        var cleaned = sb.ToString().Trim('_');
        return string.IsNullOrWhiteSpace(cleaned) ? "webcam_mocap" : cleaned;
    }
}
