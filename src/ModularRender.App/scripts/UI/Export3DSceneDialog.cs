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
/// Dedicated interactive modal dialog for deterministic 3D Scene &amp; Animation Export
/// (<c>.glb</c>, <c>.gltf</c>, <c>.usda</c>, <c>.usdz</c>, <c>.fbx</c>) with zero-dependency
/// native writers, optional headless Blender CLI conversion, target presets (Blender/Unreal/Unity),
/// element filters, and optional Step 4.5 scene sidecar manifests (<c>*.mrscene.json</c>).
/// </summary>
public sealed partial class Export3DSceneDialog : Window
{
    private readonly Scene3DExporter _exporter;
    private readonly Func<CompiledTimeline?> _getCompiledTimeline;
    private readonly Action<string, bool> _reportStatus;
    private readonly Action _restoreViewportAfterExport;
    private readonly Action<bool>? _onExportActiveChanged;
    private readonly Action<Scene3DExportResult>? _onExportFinished;
    private readonly bool _isHeadless;

    private readonly OptionButton _formatOption;
    private readonly OptionButton _presetOption;
    private readonly OptionButton _backendOption;
    private readonly Label _backendStatusLabel;
    private readonly OptionButton _fpsPresetOption;
    private readonly SpinBox _fpsSpin;
    private readonly SpinBox _startSpin;
    private readonly SpinBox _endSpin;
    private readonly CheckBox _includeCharsCheck;
    private readonly CheckBox _includePropsCheck;
    private readonly CheckBox _includeSceneryCheck;
    private readonly CheckBox _includeFloorCheck;
    private readonly CheckBox _includeCameraCheck;
    private readonly CheckBox _includeLightsCheck;
    private readonly CheckBox _includeBlendShapesCheck;
    private readonly CheckBox _embedTexturesCheck;
    private readonly CheckBox _writeSidecarCheck;
    private readonly LineEdit _outputPathEdit;
    private readonly Button _browseOutputButton;
    private readonly ProgressBar _progressBar;
    private readonly Label _progressLabel;
    private readonly Button _exportButton;
    private readonly Button _cancelButton;
    private readonly Button _closeButton;

    private static readonly JsonSerializerOptions SettingsJsonOptions = new()
    {
        WriteIndented = true
    };

    private CancellationTokenSource? _exportCts;
    private FileDialog? _browseDialog;
    private string? _settingsPersistencePath;
    private string? _configuredBlenderPath;
    private string? _defaultExportDirectory;
    private bool _useNativeFileDialogs = true;
    private bool _hasSavedOutputPath;
    private bool _hasSavedFpsPreference;
    private int _defaultAppFps = 30;
    private int? _lastAppliedAppFps;
    private string? _lastAppliedExportDirectory;
    private bool _hasAppliedAppSettingsOnce;
    private bool _suppressFpsEvents;
    private bool _suppressSaveSettings;

    public override void _ExitTree()
    {
        if (_exportCts is not null)
        {
            try { _exportCts.Cancel(); } catch (ObjectDisposedException) { }
            _exportCts.Dispose();
            _exportCts = null;
        }
    }

    public Export3DSceneDialog(
        Scene3DExporter exporter,
        Func<CompiledTimeline?> getCompiledTimeline,
        Action<string, bool> reportStatus,
        Action restoreViewportAfterExport,
        Action<bool>? onExportActiveChanged = null,
        Action<Scene3DExportResult>? onExportFinished = null)
    {
        _exporter = exporter ?? throw new ArgumentNullException(nameof(exporter));
        _getCompiledTimeline = getCompiledTimeline ?? throw new ArgumentNullException(nameof(getCompiledTimeline));
        _reportStatus = reportStatus ?? throw new ArgumentNullException(nameof(reportStatus));
        _restoreViewportAfterExport = restoreViewportAfterExport ?? throw new ArgumentNullException(nameof(restoreViewportAfterExport));
        _onExportActiveChanged = onExportActiveChanged;
        _onExportFinished = onExportFinished;
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        Title = Loc.T("export3d.title");
        Size = new Vector2I(660, 660);
        MinSize = new Vector2I(580, 580);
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

        var root = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        root.AddThemeConstantOverride("separation", 6);
        margin.AddChild(root);

        _formatOption = new OptionButton();
        _formatOption.AddItem(Loc.T("export3d.format_glb"), (int)Scene3DExportFormat.Glb);
        _formatOption.AddItem(Loc.T("export3d.format_gltf"), (int)Scene3DExportFormat.Gltf);
        _formatOption.AddItem(Loc.T("export3d.format_usda"), (int)Scene3DExportFormat.Usda);
        _formatOption.AddItem(Loc.T("export3d.format_usdz"), (int)Scene3DExportFormat.Usdz);
        _formatOption.AddItem(Loc.T("export3d.format_fbx"), (int)Scene3DExportFormat.Fbx);
        _formatOption.ItemSelected += _ =>
        {
            UpdateOutputExtension();
            UpdateBackendStatus();
            TrySavePersistedSettings();
        };
        root.AddChild(MakeRow(Loc.T("export3d.format_label"), _formatOption));

        _presetOption = new OptionButton();
        _presetOption.AddItem(Loc.T("export3d.preset_blender"), (int)Scene3DExportTargetPreset.Blender);
        _presetOption.AddItem(Loc.T("export3d.preset_unreal"), (int)Scene3DExportTargetPreset.UnrealEngine);
        _presetOption.AddItem(Loc.T("export3d.preset_unity"), (int)Scene3DExportTargetPreset.Unity);
        _presetOption.AddItem(Loc.T("export3d.preset_generic"), (int)Scene3DExportTargetPreset.Generic);
        _presetOption.ItemSelected += _ => TrySavePersistedSettings();
        root.AddChild(MakeRow(Loc.T("export3d.preset_label"), _presetOption));

        _backendOption = new OptionButton();
        _backendOption.AddItem(Loc.T("export3d.backend_native"), (int)Scene3DExportBackend.Native);
        _backendOption.AddItem(Loc.T("export3d.backend_blender"), (int)Scene3DExportBackend.BlenderCli);
        _backendOption.ItemSelected += _ =>
        {
            UpdateBackendStatus();
            TrySavePersistedSettings();
        };
        root.AddChild(MakeRow(Loc.T("export3d.backend_label"), _backendOption));

        _backendStatusLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _backendStatusLabel.AddThemeFontSizeOverride("font_size", 12);
        root.AddChild(_backendStatusLabel);

        var fpsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _fpsPresetOption = new OptionButton();
        _fpsPresetOption.AddItem(Loc.T("export.fps_24"), 0);
        _fpsPresetOption.AddItem(Loc.T("export.fps_30"), 1);
        _fpsPresetOption.AddItem(Loc.T("export.fps_60"), 2);
        _fpsPresetOption.AddItem(Loc.T("common.custom"), 3);
        _fpsPresetOption.Selected = 1;
        _fpsSpin = new SpinBox { MinValue = 1, MaxValue = 240, Step = 1, Value = 30, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        fpsRow.AddChild(_fpsPresetOption);
        fpsRow.AddChild(_fpsSpin);
        root.AddChild(MakeRow(Loc.T("export3d.fps_label"), fpsRow));

        _fpsPresetOption.ItemSelected += idx =>
        {
            _suppressFpsEvents = true;
            if (idx == 0) _fpsSpin.Value = 24;
            else if (idx == 1) _fpsSpin.Value = 30;
            else if (idx == 2) _fpsSpin.Value = 60;
            _suppressFpsEvents = false;
            _hasSavedFpsPreference = true;
            TrySavePersistedSettings();
        };
        _fpsSpin.ValueChanged += val =>
        {
            if (!_suppressFpsEvents)
            {
                _suppressFpsEvents = true;
                _fpsPresetOption.Selected = (int)Math.Round(val) switch
                {
                    24 => 0,
                    30 => 1,
                    60 => 2,
                    _ => 3
                };
                _suppressFpsEvents = false;
                _hasSavedFpsPreference = true;
                TrySavePersistedSettings();
            }
        };

        var rangeRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _startSpin = new SpinBox { MinValue = 0, MaxValue = 600, Step = 0.05, Value = 0, Format = "%s s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _endSpin = new SpinBox { MinValue = 0, MaxValue = 600, Step = 0.05, Value = 10, Format = "%s s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rangeRow.AddChild(_startSpin);
        rangeRow.AddChild(new Label { Text = Loc.T("export.time_to") });
        rangeRow.AddChild(_endSpin);
        root.AddChild(MakeRow(Loc.T("export.time_range_label"), rangeRow));

        root.AddChild(new HSeparator());

        var includeGrid = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        includeGrid.AddThemeConstantOverride("h_separation", 14);
        includeGrid.AddThemeConstantOverride("v_separation", 4);
        _includeCharsCheck = MakeCheck(Loc.T("export3d.include_characters"), true);
        _includePropsCheck = MakeCheck(Loc.T("export3d.include_props"), true);
        _includeSceneryCheck = MakeCheck(Loc.T("export3d.include_scenery"), true);
        _includeFloorCheck = MakeCheck(Loc.T("export3d.include_floor"), false);
        _includeCameraCheck = MakeCheck(Loc.T("export3d.include_camera"), true);
        _includeLightsCheck = MakeCheck(Loc.T("export3d.include_lights"), true);
        _includeBlendShapesCheck = MakeCheck(Loc.T("export3d.include_blendshapes"), true);
        _embedTexturesCheck = MakeCheck(Loc.T("export3d.embed_textures"), true);
        includeGrid.AddChild(_includeCharsCheck);
        includeGrid.AddChild(_includePropsCheck);
        includeGrid.AddChild(_includeSceneryCheck);
        includeGrid.AddChild(_includeFloorCheck);
        includeGrid.AddChild(_includeCameraCheck);
        includeGrid.AddChild(_includeLightsCheck);
        includeGrid.AddChild(_includeBlendShapesCheck);
        includeGrid.AddChild(_embedTexturesCheck);
        root.AddChild(includeGrid);

        _writeSidecarCheck = MakeCheck(Loc.T("export3d.write_sidecar"), false);
        _writeSidecarCheck.TooltipText = Loc.T("export3d.write_sidecar_tooltip");
        _writeSidecarCheck.ClipText = true;
        _writeSidecarCheck.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        root.AddChild(_writeSidecarCheck);

        root.AddChild(new HSeparator());

        var pathRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _outputPathEdit = new LineEdit
        {
            Text = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "modular_render_scene.glb"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _outputPathEdit.TextChanged += _ =>
        {
            _hasSavedOutputPath = true;
            TrySavePersistedSettings();
        };
        _browseOutputButton = new Button { Text = Loc.T("common.browse") };
        _browseOutputButton.Pressed += OpenBrowseDialog;
        pathRow.AddChild(_outputPathEdit);
        pathRow.AddChild(_browseOutputButton);
        root.AddChild(MakeRow(Loc.T("export.output_label"), pathRow));

        _progressBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 0, ShowPercentage = true };
        root.AddChild(_progressBar);

        _progressLabel = new Label
        {
            Text = Loc.T("export3d.ready"),
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MaxLinesVisible = 3,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        root.AddChild(_progressLabel);

        var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        actions.AddThemeConstantOverride("separation", 8);
        _exportButton = new Button { Text = Loc.T("export3d.start_export") };
        _cancelButton = new Button { Text = Loc.T("common.cancel"), Disabled = true };
        _closeButton = new Button { Text = Loc.T("common.close") };
        _exportButton.Pressed += OnExportPressed;
        _cancelButton.Pressed += OnCancelPressed;
        _closeButton.Pressed += OnCloseRequested;
        actions.AddChild(_exportButton);
        actions.AddChild(_cancelButton);
        actions.AddChild(_closeButton);
        root.AddChild(actions);

        UpdateBackendStatus();
    }

    public void EnableSettingsPersistence(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        _settingsPersistencePath = filePath;
        TryLoadPersistedSettings();
    }

    public void ApplyAppSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var prevAppFps = _lastAppliedAppFps;
        var prevExportDir = _lastAppliedExportDirectory;

        _configuredBlenderPath = settings.BlenderExecutablePath;
        _defaultExportDirectory = settings.DefaultExportDirectory;
        _useNativeFileDialogs = settings.UseNativeFileDialogs;
        _defaultAppFps = Math.Clamp(settings.DefaultProjectFps, 1, 240);

        if (!_hasSavedFpsPreference || (_hasAppliedAppSettingsOnce && prevAppFps is int pf && pf != _defaultAppFps))
        {
            _suppressSaveSettings = true;
            _fpsSpin.Value = _defaultAppFps;
            _suppressSaveSettings = false;
        }

        if (!string.IsNullOrWhiteSpace(_defaultExportDirectory) &&
            (!_hasSavedOutputPath ||
             (_hasAppliedAppSettingsOnce && !string.Equals(prevExportDir, _defaultExportDirectory, StringComparison.Ordinal))))
        {
            var currentFileName = Path.GetFileName(_outputPathEdit.Text.Trim());
            if (string.IsNullOrWhiteSpace(currentFileName))
                currentFileName = "modular_render_scene" + Scene3DExportSettings.GetFileExtension(GetSelectedFormat());
            _suppressSaveSettings = true;
            _outputPathEdit.Text = Path.Combine(_defaultExportDirectory, currentFileName);
            _suppressSaveSettings = false;
        }

        _lastAppliedAppFps = _defaultAppFps;
        _lastAppliedExportDirectory = _defaultExportDirectory;
        _hasAppliedAppSettingsOnce = true;

        UpdateBackendStatus();
    }

    public void OpenWithTimeline(CompiledTimeline? timeline)
    {
        var duration = timeline?.TotalDuration ?? 4.0f;
        _startSpin.Value = 0;
        _endSpin.Value = MathF.Max(0.1f, duration);
        _progressBar.Value = 0;
        _progressLabel.Text = Loc.T("export3d.ready");
        _progressLabel.TooltipText = string.Empty;
        UpdateOutputExtension();
        UpdateBackendStatus();
        PopupCentered();
    }

    private Scene3DExportFormat GetSelectedFormat() =>
        (Scene3DExportFormat)_formatOption.GetSelectedId();

    private Scene3DExportTargetPreset GetSelectedPreset() =>
        (Scene3DExportTargetPreset)_presetOption.GetSelectedId();

    private Scene3DExportBackend GetSelectedBackend() =>
        (Scene3DExportBackend)_backendOption.GetSelectedId();

    private void UpdateOutputExtension()
    {
        var ext = Scene3DExportSettings.GetFileExtension(GetSelectedFormat());
        var current = _outputPathEdit.Text.Trim();
        if (string.IsNullOrWhiteSpace(current))
            return;

        if (!current.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
        {
            _suppressSaveSettings = true;
            _outputPathEdit.Text = Path.ChangeExtension(current, ext);
            _suppressSaveSettings = false;
        }
    }

    private void UpdateBackendStatus()
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var backend = GetSelectedBackend();
        if (backend == Scene3DExportBackend.Native)
        {
            _backendStatusLabel.Text = Loc.T("export3d.status_native");
            WorkspaceThemeManager.SetLabelColor(_backendStatusLabel, palette.SeveritySuccess);
            return;
        }

        var blenderPath = BlenderCliExporter.DiscoverBlenderPath(_configuredBlenderPath);
        if (string.IsNullOrWhiteSpace(blenderPath))
        {
            _backendStatusLabel.Text = Loc.T("export3d.status_blender_missing");
            WorkspaceThemeManager.SetLabelColor(_backendStatusLabel, palette.SeverityError);
        }
        else
        {
            _backendStatusLabel.Text = Loc.Format("export3d.status_blender_found", blenderPath);
            WorkspaceThemeManager.SetLabelColor(_backendStatusLabel, palette.SeveritySuccess);
        }
    }

    private void OpenBrowseDialog()
    {
        if (_browseDialog is not null)
        {
            _browseDialog.QueueFree();
            _browseDialog = null;
        }

        var format = GetSelectedFormat();
        var ext = Scene3DExportSettings.GetFileExtension(format);

        _browseDialog = new FileDialog
        {
            Title = Loc.T("export3d.select_output"),
            FileMode = FileDialog.FileModeEnum.SaveFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = !_isHeadless && _useNativeFileDialogs,
            Exclusive = true,
            Transient = true,
            Size = new Vector2I(720, 460)
        };
        _browseDialog.AddFilter($"*{ext}", $"{format.ToString().ToUpperInvariant()} Scene (*{ext})");

        var existingDir = Path.GetDirectoryName(_outputPathEdit.Text);
        if (!string.IsNullOrWhiteSpace(existingDir) && Directory.Exists(existingDir))
            _browseDialog.CurrentDir = existingDir;
        else if (!string.IsNullOrWhiteSpace(_defaultExportDirectory) && Directory.Exists(_defaultExportDirectory))
            _browseDialog.CurrentDir = _defaultExportDirectory;

        _browseDialog.FileSelected += path =>
        {
            if (!path.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                path += ext;
            _outputPathEdit.Text = path;
            _hasSavedOutputPath = true;
            TrySavePersistedSettings();
        };
        AddChild(_browseDialog);
        _browseDialog.PopupCentered();
    }

    private async void OnExportPressed()
    {
        if (_exportCts is not null)
            return;

        var timeline = _getCompiledTimeline();
        if (timeline is null || timeline.HasErrors)
        {
            _progressLabel.Text = Loc.T("export.error_fix_timeline");
            _reportStatus(Loc.T("export3d.blocked_errors"), true);
            return;
        }

        var settings = new Scene3DExportSettings
        {
            OutputPath = _outputPathEdit.Text.Trim(),
            Format = GetSelectedFormat(),
            TargetPreset = GetSelectedPreset(),
            Backend = GetSelectedBackend(),
            FramesPerSecond = (int)_fpsSpin.Value,
            StartTimeSeconds = (float)_startSpin.Value,
            EndTimeSeconds = (float)_endSpin.Value,
            IncludeCharacters = _includeCharsCheck.ButtonPressed,
            IncludeProps = _includePropsCheck.ButtonPressed,
            IncludeScenery = _includeSceneryCheck.ButtonPressed,
            IncludeReferenceFloor = _includeFloorCheck.ButtonPressed,
            IncludeCamera = _includeCameraCheck.ButtonPressed,
            IncludeLights = _includeLightsCheck.ButtonPressed,
            IncludeBlendShapes = _includeBlendShapesCheck.ButtonPressed,
            EmbedTextures = _embedTexturesCheck.ButtonPressed,
            WriteSidecarManifest = _writeSidecarCheck.ButtonPressed,
            BlenderExecutablePath = _configuredBlenderPath
        };

        var errors = settings.Validate();
        if (errors.Count > 0)
        {
            _progressLabel.Text = string.Join("; ", errors);
            _reportStatus(string.Join("; ", errors), true);
            return;
        }

        TrySavePersistedSettings();

        _exportCts = new CancellationTokenSource();
        SetBusy(true);
        _onExportActiveChanged?.Invoke(true);
        _progressBar.Value = 0;
        _progressLabel.Text = Loc.T("export3d.starting");

        Scene3DExportResult? result = null;
        try
        {
            result = await _exporter.ExportAsync(
                timeline,
                settings,
                progress =>
                {
                    var pct = progress.TotalFrames > 0 ? 100.0 * progress.CompletedFrames / progress.TotalFrames : 100.0;
                    _progressBar.Value = pct;
                    _progressLabel.Text = progress.StageMessage;
                },
                _exportCts.Token);
        }
        catch (Exception ex)
        {
            _progressLabel.Text = ex.Message;
            _reportStatus(ex.Message, true);
            return;
        }
        finally
        {
            _exportCts?.Dispose();
            _exportCts = null;
            SetBusy(false);
            _onExportActiveChanged?.Invoke(false);
            _restoreViewportAfterExport();
        }

        if (result is null)
            return;

        if (result.Succeeded)
        {
            _progressBar.Value = 100;
            var msg = Loc.Format(
                "export3d.complete",
                result.Format.ToString().ToUpperInvariant(),
                result.FramesExported,
                result.OutputPath);
            _progressLabel.Text = msg;
            _progressLabel.TooltipText = msg;
            _reportStatus(msg, false);
        }
        else if (result.Cancelled)
        {
            var msg = Loc.Format("export3d.cancelled", result.FramesExported);
            _progressLabel.Text = msg;
            _progressLabel.TooltipText = msg;
            _reportStatus(msg, false);
        }
        else
        {
            var msg = Loc.Format("export3d.failed", result.ErrorMessage ?? "Unknown error");
            var singleLine = msg.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ').Trim();
            _progressLabel.Text = singleLine;
            _progressLabel.TooltipText = msg;
            _reportStatus(msg, true);
        }

        _onExportFinished?.Invoke(result);
    }

    private void OnCancelPressed()
    {
        _exportCts?.Cancel();
        _progressLabel.Text = Loc.T("export3d.cancelling");
    }

    private void OnCloseRequested()
    {
        if (_exportCts is not null)
        {
            OnCancelPressed();
            return;
        }

        Hide();
    }

    private void SetBusy(bool busy)
    {
        _exportButton.Disabled = busy;
        _cancelButton.Disabled = !busy;
        _closeButton.Disabled = busy;
        _formatOption.Disabled = busy;
        _presetOption.Disabled = busy;
        _backendOption.Disabled = busy;
        _fpsPresetOption.Disabled = busy;
        _fpsSpin.Editable = !busy;
        _startSpin.Editable = !busy;
        _endSpin.Editable = !busy;
        _outputPathEdit.Editable = !busy;
        _browseOutputButton.Disabled = busy;
        _includeCharsCheck.Disabled = busy;
        _includePropsCheck.Disabled = busy;
        _includeSceneryCheck.Disabled = busy;
        _includeFloorCheck.Disabled = busy;
        _includeCameraCheck.Disabled = busy;
        _includeLightsCheck.Disabled = busy;
        _includeBlendShapesCheck.Disabled = busy;
        _embedTexturesCheck.Disabled = busy;
        _writeSidecarCheck.Disabled = busy;
    }

    private CheckBox MakeCheck(string text, bool initial)
    {
        var cb = new CheckBox
        {
            Text = text,
            ButtonPressed = initial,
            ClipText = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        cb.Toggled += _ => TrySavePersistedSettings();
        return cb;
    }

    private static HBoxContainer MakeRow(string labelText, Control control)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var label = new Label { Text = labelText, CustomMinimumSize = new Vector2(145, 0) };
        control.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(label);
        row.AddChild(control);
        return row;
    }

    private sealed class Persisted3DExportPreferences
    {
        public Scene3DExportFormat Format { get; set; } = Scene3DExportFormat.Glb;
        public Scene3DExportTargetPreset TargetPreset { get; set; } = Scene3DExportTargetPreset.Blender;
        public Scene3DExportBackend Backend { get; set; } = Scene3DExportBackend.Native;
        public int Fps { get; set; } = 30;
        public bool IncludeCharacters { get; set; } = true;
        public bool IncludeProps { get; set; } = true;
        public bool IncludeScenery { get; set; } = true;
        public bool IncludeReferenceFloor { get; set; } = false;
        public bool IncludeCamera { get; set; } = true;
        public bool IncludeLights { get; set; } = true;
        public bool IncludeBlendShapes { get; set; } = true;
        public bool EmbedTextures { get; set; } = true;
        public bool WriteSidecarManifest { get; set; } = false;
        public string? OutputPath { get; set; }
    }

    private void TryLoadPersistedSettings()
    {
        if (string.IsNullOrWhiteSpace(_settingsPersistencePath) || !File.Exists(_settingsPersistencePath))
            return;

        try
        {
            var json = File.ReadAllText(_settingsPersistencePath);
            var prefs = JsonSerializer.Deserialize<Persisted3DExportPreferences>(json, SettingsJsonOptions);
            if (prefs is null)
                return;

            _suppressSaveSettings = true;
            SelectOptionById(_formatOption, (int)prefs.Format);
            SelectOptionById(_presetOption, (int)prefs.TargetPreset);
            SelectOptionById(_backendOption, (int)prefs.Backend);
            _fpsSpin.Value = Math.Clamp(prefs.Fps, 1, 240);
            _hasSavedFpsPreference = true;
            _includeCharsCheck.ButtonPressed = prefs.IncludeCharacters;
            _includePropsCheck.ButtonPressed = prefs.IncludeProps;
            _includeSceneryCheck.ButtonPressed = prefs.IncludeScenery;
            _includeFloorCheck.ButtonPressed = prefs.IncludeReferenceFloor;
            _includeCameraCheck.ButtonPressed = prefs.IncludeCamera;
            _includeLightsCheck.ButtonPressed = prefs.IncludeLights;
            _includeBlendShapesCheck.ButtonPressed = prefs.IncludeBlendShapes;
            _embedTexturesCheck.ButtonPressed = prefs.EmbedTextures;
            _writeSidecarCheck.ButtonPressed = prefs.WriteSidecarManifest;
            if (!string.IsNullOrWhiteSpace(prefs.OutputPath))
            {
                _outputPathEdit.Text = prefs.OutputPath;
                _hasSavedOutputPath = true;
            }
            UpdateBackendStatus();
        }
        catch (Exception)
        {
            // Ignore malformed preference file.
        }
        finally
        {
            _suppressSaveSettings = false;
        }
    }

    private void TrySavePersistedSettings()
    {
        if (_suppressSaveSettings || string.IsNullOrWhiteSpace(_settingsPersistencePath))
            return;

        try
        {
            var dir = Path.GetDirectoryName(_settingsPersistencePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var prefs = new Persisted3DExportPreferences
            {
                Format = GetSelectedFormat(),
                TargetPreset = GetSelectedPreset(),
                Backend = GetSelectedBackend(),
                Fps = (int)_fpsSpin.Value,
                IncludeCharacters = _includeCharsCheck.ButtonPressed,
                IncludeProps = _includePropsCheck.ButtonPressed,
                IncludeScenery = _includeSceneryCheck.ButtonPressed,
                IncludeReferenceFloor = _includeFloorCheck.ButtonPressed,
                IncludeCamera = _includeCameraCheck.ButtonPressed,
                IncludeLights = _includeLightsCheck.ButtonPressed,
                IncludeBlendShapes = _includeBlendShapesCheck.ButtonPressed,
                EmbedTextures = _embedTexturesCheck.ButtonPressed,
                WriteSidecarManifest = _writeSidecarCheck.ButtonPressed,
                OutputPath = _outputPathEdit.Text.Trim()
            };
            File.WriteAllText(_settingsPersistencePath, JsonSerializer.Serialize(prefs, SettingsJsonOptions));
        }
        catch (Exception)
        {
            // Ignore read-only config directories.
        }
    }

    private static void SelectOptionById(OptionButton option, int id)
    {
        var idx = option.GetItemIndex(id);
        if (idx >= 0)
            option.Selected = idx;
    }
}
