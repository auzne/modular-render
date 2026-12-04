using System;
using System.IO;
using System.Threading;
using Godot;
using ModularRender.App.Export;
using ModularRender.Core.Export;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Interactive Export dialog for deterministic <c>MP4</c>/<c>WebM</c>/<c>MKV</c> video encoding
/// (via FFmpeg CLI stdin piping) and <c>PNG</c>/<c>EXR</c> image sequence rendering.
/// </summary>
public sealed partial class ExportRenderDialog : Window
{
    private readonly DeterministicSceneRenderer _renderer;
    private readonly Func<CompiledTimeline?> _getCompiledTimeline;
    private readonly Action<string, bool> _reportStatus;
    private readonly Action _restoreViewportAfterRender;
    private readonly Action<bool>? _onRenderActiveChanged;
    private readonly bool _isHeadless;

    private readonly OptionButton _formatOption;
    private readonly OptionButton _resolutionPresetOption;
    private readonly SpinBox _widthSpin;
    private readonly SpinBox _heightSpin;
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

    private CancellationTokenSource? _renderCts;
    private FileDialog? _browseDialog;
    private bool _suppressResEvents;

    public ExportRenderDialog(
        DeterministicSceneRenderer renderer,
        Func<CompiledTimeline?> getCompiledTimeline,
        Action<string, bool> reportStatus,
        Action restoreViewportAfterRender,
        Action<bool>? onRenderActiveChanged = null)
    {
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _getCompiledTimeline = getCompiledTimeline ?? throw new ArgumentNullException(nameof(getCompiledTimeline));
        _reportStatus = reportStatus ?? throw new ArgumentNullException(nameof(reportStatus));
        _restoreViewportAfterRender = restoreViewportAfterRender ?? throw new ArgumentNullException(nameof(restoreViewportAfterRender));
        _onRenderActiveChanged = onRenderActiveChanged;
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        Title = "Export Video / Image Sequence";
        Size = new Vector2I(520, 440);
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
        _formatOption.AddItem("MP4 Video (H.264 / libx264)", 0);
        _formatOption.AddItem("MP4 Video (H.265 / libx265)", 1);
        _formatOption.AddItem("WebM Video (VP9 / libvpx-vp9)", 2);
        _formatOption.AddItem("MKV Video (H.264 / libx264)", 3);
        _formatOption.AddItem("PNG Image Sequence (8-bit)", 4);
        _formatOption.AddItem("EXR Image Sequence (HDR Linear)", 5);
        _formatOption.ItemSelected += _ => UpdateExtensionAndFfmpegBanner();
        root.AddChild(MakeRow("Format", _formatOption));

        _resolutionPresetOption = new OptionButton();
        _resolutionPresetOption.AddItem("1280 x 720 (HD)", 0);
        _resolutionPresetOption.AddItem("1920 x 1080 (Full HD)", 1);
        _resolutionPresetOption.AddItem("854 x 480 (Fast Preview)", 2);
        _resolutionPresetOption.AddItem("Custom", 3);
        root.AddChild(MakeRow("Resolution", _resolutionPresetOption));

        var dimsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _widthSpin = new SpinBox { MinValue = 64, MaxValue = 7680, Step = 2, Value = 1280, Suffix = "px", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _heightSpin = new SpinBox { MinValue = 64, MaxValue = 4320, Step = 2, Value = 720, Suffix = "px", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        dimsRow.AddChild(_widthSpin);
        dimsRow.AddChild(new Label { Text = " x " });
        dimsRow.AddChild(_heightSpin);
        root.AddChild(MakeRow("Size", dimsRow));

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
                    _widthSpin.Value = 854;
                    _heightSpin.Value = 480;
                    break;
            }
            _suppressResEvents = false;
        };
        _widthSpin.ValueChanged += _ => { if (!_suppressResEvents) _resolutionPresetOption.Selected = 3; };
        _heightSpin.ValueChanged += _ => { if (!_suppressResEvents) _resolutionPresetOption.Selected = 3; };

        var fpsCrfRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _fpsSpin = new SpinBox { MinValue = 1, MaxValue = 120, Step = 1, Value = 30, Suffix = "fps", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _crfSpin = new SpinBox { MinValue = 0, MaxValue = 51, Step = 1, Value = 18, Prefix = "CRF ", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        fpsCrfRow.AddChild(_fpsSpin);
        fpsCrfRow.AddChild(_crfSpin);
        root.AddChild(MakeRow("FPS / Quality", fpsCrfRow));

        _lookbookOverrideOption = new OptionButton();
        _lookbookOverrideOption.AddItem("Timeline Default", 0);
        foreach (var preset in LookbookPresetCatalog.AllPresets)
            _lookbookOverrideOption.AddItem($"{preset.DisplayName} [{preset.Tier}]", (int)preset.Id + 1);
        root.AddChild(MakeRow("Lookbook", _lookbookOverrideOption));

        var rangeRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _startSpin = new SpinBox { MinValue = 0, MaxValue = 3600, Step = 0.05, Value = 0, Suffix = "s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _endSpin = new SpinBox { MinValue = 0, MaxValue = 3600, Step = 0.05, Value = 5, Suffix = "s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rangeRow.AddChild(_startSpin);
        rangeRow.AddChild(new Label { Text = " to " });
        rangeRow.AddChild(_endSpin);
        root.AddChild(MakeRow("Time Range", rangeRow));

        var pathRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _outputPathEdit = new LineEdit
        {
            Text = Path.Combine(OS.GetSystemDir(OS.SystemDir.Documents), "modular_render_export.mp4"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        var browseBtn = new Button { Text = "Browse..." };
        browseBtn.Pressed += OnBrowsePressed;
        pathRow.AddChild(_outputPathEdit);
        pathRow.AddChild(browseBtn);
        root.AddChild(MakeRow("Output", pathRow));

        _ffmpegStatusLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.65f, 0.90f, 0.72f)
        };
        root.AddChild(_ffmpegStatusLabel);

        root.AddChild(new HSeparator());

        _progressBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 0 };
        root.AddChild(_progressBar);

        _progressLabel = new Label
        {
            Text = "Ready to export.",
            Modulate = new Color(0.78f, 0.86f, 0.94f),
            ClipText = true
        };
        root.AddChild(_progressLabel);

        var buttonsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        _renderButton = new Button { Text = "Start Render" };
        _renderButton.Pressed += OnStartRenderPressed;
        _cancelButton = new Button { Text = "Cancel Render", Disabled = true };
        _cancelButton.Pressed += () => _renderCts?.Cancel();
        _closeButton = new Button { Text = "Close" };
        _closeButton.Pressed += OnCloseRequested;
        buttonsRow.AddChild(_renderButton);
        buttonsRow.AddChild(_cancelButton);
        buttonsRow.AddChild(_closeButton);
        root.AddChild(buttonsRow);
    }

    public void OpenWithTimeline(CompiledTimeline? timeline)
    {
        if (timeline is not null)
        {
            _fpsSpin.Value = timeline.FrameRate;
            _startSpin.Value = 0;
            _endSpin.Value = MathF.Max(0.1f, timeline.TotalDuration);
        }

        _progressBar.Value = 0;
        _progressLabel.Text = "Ready to export.";
        UpdateExtensionAndFfmpegBanner();
        PopupCentered();
    }

    private void UpdateExtensionAndFfmpegBanner()
    {
        var (kind, _) = GetSelectedFormat();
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

        var ffmpeg = FfmpegCliVideoEncoder.DiscoverFfmpegPath();
        if (!isVideo)
        {
            _ffmpegStatusLabel.Text = "Native Godot 4 image sequence export (no external encoder required).";
            _ffmpegStatusLabel.Modulate = new Color(0.65f, 0.90f, 0.72f);
        }
        else if (ffmpeg is not null)
        {
            _ffmpegStatusLabel.Text = $"FFmpeg detected: {ffmpeg} (direct stdin raw-frame piping).";
            _ffmpegStatusLabel.Modulate = new Color(0.62f, 0.92f, 0.72f);
        }
        else
        {
            _ffmpegStatusLabel.Text = "FFmpeg not found on PATH. Install FFmpeg or set MODULAR_RENDER_FFMPEG to export video.";
            _ffmpegStatusLabel.Modulate = new Color(0.98f, 0.68f, 0.36f);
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
            Title = "Choose Export Output Path",
            FileMode = FileDialog.FileModeEnum.SaveFile,
            Access = FileDialog.AccessEnum.Filesystem,
            Filters = filters,
            UseNativeDialog = !_isHeadless,
            Size = new Vector2I(720, 440)
        };

        var curDir = Path.GetDirectoryName(_outputPathEdit.Text);
        if (!string.IsNullOrWhiteSpace(curDir) && Directory.Exists(curDir))
            dialog.CurrentDir = curDir;

        dialog.FileSelected += selected =>
        {
            _outputPathEdit.Text = selected;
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
            _progressLabel.Text = "Fix timeline compilation errors before exporting.";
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
            VideoCodec = codec
        };

        _renderCts = new CancellationTokenSource();
        _onRenderActiveChanged?.Invoke(true);
        SetBusy(true);
        _progressBar.Value = 0;
        _progressLabel.Text = "Starting deterministic render...";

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
                    _progressLabel.Text = $"Rendering frame {progress.CompletedFrames}/{progress.TotalFrames} (t = {progress.TimestampSeconds:0.00}s)...";
                },
                _renderCts.Token);

            if (result.Succeeded)
            {
                _progressBar.Value = 100;
                var msg = $"Export complete: {result.FramesRendered} frame(s) -> {result.OutputPath}";
                _progressLabel.Text = msg;
                _reportStatus(msg, false);
            }
            else if (result.Cancelled)
            {
                _progressLabel.Text = $"Export cancelled after {result.FramesRendered} frame(s).";
                _reportStatus(_progressLabel.Text, true);
            }
            else
            {
                var err = $"Export failed: {result.ErrorMessage}";
                _progressLabel.Text = err;
                _reportStatus(err, true);
            }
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
        Hide();
    }

    private void SetBusy(bool busy)
    {
        _renderButton.Disabled = busy;
        _cancelButton.Disabled = !busy;
        _closeButton.Disabled = busy;
        _formatOption.Disabled = busy;
        _resolutionPresetOption.Disabled = busy;
        _lookbookOverrideOption.Disabled = busy;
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
