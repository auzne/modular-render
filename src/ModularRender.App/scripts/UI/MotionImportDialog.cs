using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using ModularRender.Core.Packaging;
using ModularRender.Core.Rigging;

namespace ModularRender.App.UI;

/// <summary>
/// Step 6.6 interactive Clip Trimmer, Loop Slicer &amp; Neutral-Point Auto-Detection modal for
/// importing standalone motions (<c>.glb</c>, <c>.gltf</c>, <c>.fbx</c>, <c>.vmd</c>, <c>.vpd</c>),
/// re-trimming existing library motions, and slicing/analyzing clips inside <see cref="PackCreatorDialog"/>.
/// </summary>
public sealed partial class MotionImportDialog : Window
{
    public sealed record ImportedMotionSpec(
        string FilePath,
        string ClipName,
        string DisplayName,
        string FormatLabel,
        bool IsPose,
        float SourceDurationSeconds,
        float? TrimStartSeconds,
        float? TrimEndSeconds,
        float EffectiveDurationSeconds,
        bool Loop,
        IReadOnlyList<float> NeutralPoints,
        string GroupId,
        MotionMode MotionMode,
        string? ExistingRecordId = null,
        bool AddToGraphImmediately = false);

    private readonly GltfHumanoidRigAdapter _rigAdapter;
    private readonly string? _previewCharacterPath;
    private readonly bool _isHeadless;

    // File & Metadata controls
    private readonly LineEdit _filePathEdit;
    private readonly Button _browseBtn;
    private readonly OptionButton _clipOption;
    private readonly LineEdit _displayNameEdit;
    private readonly LineEdit _groupEdit;
    private readonly OptionButton _motionModeOption;
    private readonly CheckBox _loopCheck;
    private readonly LineEdit _neutralPointsEdit;

    // 3D Preview
    private readonly SubViewportContainer _previewContainer;
    private readonly SubViewport _previewViewport;
    private readonly Node3D _previewStageRoot;
    private readonly Camera3D _previewCamera;
    private LoadedCharacterRig? _previewRig;
    private Animation? _previewAnimation;
    private float _orbitYaw = 25f;
    private float _orbitPitch = 14f;
    private float _orbitDistance = 3.1f;
    private bool _orbitDragging;
    private Vector2 _lastOrbitMouse;

    // Trimmer & Analysis controls
    private readonly ClipTrimmerBar _trimmerBar;
    private readonly Button _playPauseBtn;
    private readonly Label _timeReadoutLabel;
    private readonly SpinBox _trimStartSpin;
    private readonly SpinBox _trimEndSpin;
    private readonly Label _durationSummaryLabel;
    private readonly Label _seamQualityLabel;
    private readonly Button _autoTrimIdleBtn;
    private readonly Button _findLoopsBtn;
    private readonly OptionButton _loopCandidatesOption;
    private readonly Button _autoNeutralsBtn;
    private readonly Button _addNeutralAtPlayheadBtn;
    private readonly Button _resetTrimBtn;
    private readonly Label _analysisSummaryLabel;

    // Submit buttons
    private readonly Button _saveLibraryBtn;
    private readonly Button _saveAndAddBtn;
    private readonly Button _applyPackCreatorBtn;
    private FileDialog? _fileDialog;

    // Active clip state
    private string? _currentFilePath;
    private string _currentFormatLabel = "GLB";
    private bool _currentIsPose;
    private string? _editingRecordId;
    private Action<ImportedMotionSpec>? _packCreatorCallback;
    private IReadOnlyList<(string ClipName, float DurationSeconds)> _availableClips = [];
    private IReadOnlyList<ClipPoseFrame> _sampledFrames = [];
    private float[] _energyCurve = [];
    private IReadOnlyList<LoopSliceCandidate> _loopCandidates = [];
    private List<float> _neutralPoints = [0.0f];

    private float _sourceDuration = 1.0f;
    private float _trimStart;
    private float _trimEnd = 1.0f;
    private float _playheadTime;
    private bool _isPlaying;
    private bool _suppressUiEvents;

    public MotionImportDialog(
        GltfHumanoidRigAdapter rigAdapter,
        string? previewCharacterPath)
    {
        _rigAdapter = rigAdapter ?? throw new ArgumentNullException(nameof(rigAdapter));
        _previewCharacterPath = string.IsNullOrWhiteSpace(previewCharacterPath) ? null : previewCharacterPath;
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        Title = Loc.T("clip_trimmer.title");
        Size = new Vector2I(1080, 780);
        MinSize = new Vector2I(860, 620);
        Exclusive = true;
        Transient = true;
        Visible = false;
        CloseRequested += OnCloseRequested;

        var margin = new MarginContainer();
        margin.SetAnchorsPreset(Control.LayoutPreset.FullRect);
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
        root.AddThemeConstantOverride("separation", 8);
        margin.AddChild(root);

        root.AddChild(new Label
        {
            Text = Loc.T("clip_trimmer.description"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        });

        // File selector row
        var fileRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        fileRow.AddThemeConstantOverride("separation", 6);
        _filePathEdit = new LineEdit
        {
            PlaceholderText = Loc.T("clip_trimmer.file_placeholder"),
            Editable = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        fileRow.AddChild(_filePathEdit);

        _browseBtn = new Button { Text = Loc.T("common.browse") };
        _browseBtn.Pressed += OpenFileBrowser;
        fileRow.AddChild(_browseBtn);
        root.AddChild(fileRow);

        // Top Split: Left 3D Preview | Right Metadata & Properties
        var topSplit = new HSplitContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SplitOffsets = [380]
        };
        root.AddChild(topSplit);

        // Left: 3D Preview Viewport
        var previewFrame = new PanelContainer
        {
            CustomMinimumSize = new Vector2(300, 260),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        topSplit.AddChild(previewFrame);

        _previewContainer = new SubViewportContainer
        {
            Stretch = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _previewContainer.GuiInput += OnPreviewGuiInput;
        previewFrame.AddChild(_previewContainer);

        _previewViewport = new SubViewport
        {
            OwnWorld3D = true,
            TransparentBg = false,
            Size = new Vector2I(360, 280),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        _previewContainer.AddChild(_previewViewport);

        _previewStageRoot = new Node3D { Name = "ClipPreviewStage" };
        _previewViewport.AddChild(_previewStageRoot);

        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.11f, 0.12f, 0.15f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.85f, 0.88f, 0.95f),
            AmbientLightEnergy = 0.7f
        };
        _previewStageRoot.AddChild(new WorldEnvironment { Environment = env });

        var sun = new DirectionalLight3D
        {
            LightEnergy = 1.4f,
            RotationDegrees = new Vector3(-42f, 35f, 0f)
        };
        _previewStageRoot.AddChild(sun);

        var floorMesh = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(4.5f, 4.5f) },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.18f, 0.20f, 0.24f),
                Roughness = 0.85f
            }
        };
        _previewStageRoot.AddChild(floorMesh);

        _previewCamera = new Camera3D { Fov = 40f };
        _previewStageRoot.AddChild(_previewCamera);
        UpdatePreviewCamera();

        // Right: Clip Settings & Analysis Form
        var rightCol = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        rightCol.AddThemeConstantOverride("separation", 6);
        topSplit.AddChild(rightCol);

        var metaGrid = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        metaGrid.AddThemeConstantOverride("h_separation", 8);
        metaGrid.AddThemeConstantOverride("v_separation", 6);
        rightCol.AddChild(metaGrid);

        metaGrid.AddChild(new Label { Text = Loc.T("clip_trimmer.clip_label") });
        _clipOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Disabled = true };
        _clipOption.ItemSelected += idx => SelectClipByIndex((int)idx);
        metaGrid.AddChild(_clipOption);

        metaGrid.AddChild(new Label { Text = Loc.T("clip_trimmer.display_name") });
        _displayNameEdit = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        metaGrid.AddChild(_displayNameEdit);

        metaGrid.AddChild(new Label { Text = Loc.T("clip_trimmer.group_id") });
        _groupEdit = new LineEdit { Text = "custom_motion", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        metaGrid.AddChild(_groupEdit);

        metaGrid.AddChild(new Label { Text = Loc.T("clip_trimmer.motion_mode") });
        _motionModeOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _motionModeOption.AddItem(Loc.T("clip_trimmer.mode_in_place"), (int)MotionMode.InPlace);
        _motionModeOption.AddItem(Loc.T("clip_trimmer.mode_root_motion"), (int)MotionMode.RootMotion);
        metaGrid.AddChild(_motionModeOption);

        metaGrid.AddChild(new Label { Text = Loc.T("clip_trimmer.loop_label") });
        _loopCheck = new CheckBox { Text = Loc.T("clip_trimmer.loop_checkbox"), ButtonPressed = true };
        _loopCheck.Toggled += _ => UpdateSeamQualityBadge();
        metaGrid.AddChild(_loopCheck);

        metaGrid.AddChild(new Label { Text = Loc.T("clip_trimmer.neutral_points") });
        _neutralPointsEdit = new LineEdit
        {
            Text = "0.0",
            PlaceholderText = "0.0, 0.5",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _neutralPointsEdit.TextSubmitted += _ => ParseNeutralPointsFromEdit();
        _neutralPointsEdit.FocusExited += ParseNeutralPointsFromEdit;
        metaGrid.AddChild(_neutralPointsEdit);

        rightCol.AddChild(new HSeparator());

        // Smart Analysis Tools
        rightCol.AddChild(new Label
        {
            Text = Loc.T("clip_trimmer.smart_tools_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        var toolsRow1 = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        toolsRow1.AddThemeConstantOverride("separation", 6);
        rightCol.AddChild(toolsRow1);

        _autoTrimIdleBtn = new Button
        {
            Text = Loc.T("clip_trimmer.auto_trim_idle"),
            TooltipText = Loc.T("clip_trimmer.auto_trim_idle_tooltip"),
            Disabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _autoTrimIdleBtn.Pressed += OnAutoTrimIdlePressed;
        toolsRow1.AddChild(_autoTrimIdleBtn);

        _findLoopsBtn = new Button
        {
            Text = Loc.T("clip_trimmer.find_best_loop"),
            TooltipText = Loc.T("clip_trimmer.find_best_loop_tooltip"),
            Disabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _findLoopsBtn.Pressed += OnFindBestLoopsPressed;
        toolsRow1.AddChild(_findLoopsBtn);

        var toolsRow2 = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        toolsRow2.AddThemeConstantOverride("separation", 6);
        rightCol.AddChild(toolsRow2);

        _autoNeutralsBtn = new Button
        {
            Text = Loc.T("clip_trimmer.auto_neutrals"),
            TooltipText = Loc.T("clip_trimmer.auto_neutrals_tooltip"),
            Disabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _autoNeutralsBtn.Pressed += OnAutoDetectNeutralsPressed;
        toolsRow2.AddChild(_autoNeutralsBtn);

        _addNeutralAtPlayheadBtn = new Button
        {
            Text = Loc.T("clip_trimmer.add_neutral_playhead"),
            TooltipText = Loc.T("clip_trimmer.add_neutral_playhead_tooltip"),
            Disabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _addNeutralAtPlayheadBtn.Pressed += OnAddNeutralAtPlayheadPressed;
        toolsRow2.AddChild(_addNeutralAtPlayheadBtn);

        var loopCandRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        loopCandRow.AddThemeConstantOverride("separation", 6);
        loopCandRow.AddChild(new Label { Text = Loc.T("clip_trimmer.loop_slices_label") });
        _loopCandidatesOption = new OptionButton
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Disabled = true
        };
        _loopCandidatesOption.ItemSelected += OnLoopCandidateSelected;
        loopCandRow.AddChild(_loopCandidatesOption);
        rightCol.AddChild(loopCandRow);

        _analysisSummaryLabel = new Label
        {
            Text = Loc.T("clip_trimmer.analysis_prompt"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        rightCol.AddChild(_analysisSummaryLabel);

        // Bottom: Interactive Trim & Neutral-Point Scrubber Section
        root.AddChild(new HSeparator());

        var transportRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        transportRow.AddThemeConstantOverride("separation", 8);
        root.AddChild(transportRow);

        _playPauseBtn = new Button
        {
            Text = Loc.T("clip_trimmer.play"),
            CustomMinimumSize = new Vector2(74, 0),
            Disabled = true
        };
        _playPauseBtn.Pressed += TogglePlayPause;
        transportRow.AddChild(_playPauseBtn);

        _timeReadoutLabel = new Label
        {
            Text = "0.00s / 0.00s",
            CustomMinimumSize = new Vector2(120, 0)
        };
        transportRow.AddChild(_timeReadoutLabel);

        transportRow.AddChild(new Label { Text = Loc.T("clip_trimmer.trim_start") });
        _trimStartSpin = new SpinBox
        {
            MinValue = 0.0,
            MaxValue = 600.0,
            Step = 0.01,
            Format = "%s s",
            CustomMinimumSize = new Vector2(96, 0),
            Editable = false
        };
        _trimStartSpin.ValueChanged += val => ApplyTrimRange((float)val, _trimEnd, syncSpins: false);
        transportRow.AddChild(_trimStartSpin);

        transportRow.AddChild(new Label { Text = Loc.T("clip_trimmer.trim_end") });
        _trimEndSpin = new SpinBox
        {
            MinValue = 0.05,
            MaxValue = 600.0,
            Step = 0.01,
            Format = "%s s",
            CustomMinimumSize = new Vector2(96, 0),
            Editable = false
        };
        _trimEndSpin.ValueChanged += val => ApplyTrimRange(_trimStart, (float)val, syncSpins: false);
        transportRow.AddChild(_trimEndSpin);

        _resetTrimBtn = new Button
        {
            Text = Loc.T("clip_trimmer.reset_trim"),
            Disabled = true
        };
        _resetTrimBtn.Pressed += () => ApplyTrimRange(0f, _sourceDuration, syncSpins: true);
        transportRow.AddChild(_resetTrimBtn);

        transportRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _durationSummaryLabel = new Label { Text = string.Empty };
        transportRow.AddChild(_durationSummaryLabel);

        _seamQualityLabel = new Label { Text = string.Empty };
        transportRow.AddChild(_seamQualityLabel);

        var trimmerPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(0, 88),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        root.AddChild(trimmerPanel);

        _trimmerBar = new ClipTrimmerBar
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 84)
        };
        _trimmerBar.TrimRangeChanged += (s, e) => ApplyTrimRange(s, e, syncSpins: true);
        _trimmerBar.PlayheadScrubbed += t =>
        {
            _isPlaying = false;
            _playPauseBtn.Text = Loc.T("clip_trimmer.play");
            SetPlayheadTime(t);
        };
        _trimmerBar.NeutralPointAdded += norm =>
        {
            AddNeutralPointNormalized(norm);
        };
        _trimmerBar.NeutralPointRemoved += idx =>
        {
            if (idx >= 0 && idx < _neutralPoints.Count && _neutralPoints.Count > 1)
            {
                _neutralPoints.RemoveAt(idx);
                SyncNeutralPointsUi();
            }
        };
        trimmerPanel.AddChild(_trimmerBar);

        // Footer action buttons
        var footer = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        footer.AddThemeConstantOverride("separation", 8);
        root.AddChild(footer);

        footer.AddChild(new Label
        {
            Text = Loc.T("clip_trimmer.scrubber_hint"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        });

        _saveLibraryBtn = new Button
        {
            Text = Loc.T("clip_trimmer.save_library"),
            Disabled = true
        };
        _saveLibraryBtn.Pressed += () => Submit(addToGraph: false);
        footer.AddChild(_saveLibraryBtn);

        _saveAndAddBtn = new Button
        {
            Text = Loc.T("clip_trimmer.save_and_add"),
            Disabled = true
        };
        _saveAndAddBtn.Pressed += () => Submit(addToGraph: true);
        footer.AddChild(_saveAndAddBtn);

        _applyPackCreatorBtn = new Button
        {
            Text = Loc.T("clip_trimmer.apply_to_pack"),
            Visible = false,
            Disabled = true
        };
        _applyPackCreatorBtn.Pressed += () => Submit(addToGraph: false);
        footer.AddChild(_applyPackCreatorBtn);

        var cancelBtn = new Button { Text = Loc.T("common.cancel") };
        cancelBtn.Pressed += OnCloseRequested;
        footer.AddChild(cancelBtn);
    }

    public event Action<ImportedMotionSpec>? MotionImported;

    public void OpenForNewImport(string? initialFilePath = null)
    {
        _editingRecordId = null;
        _packCreatorCallback = null;
        ConfigureFooterForMode(isPackCreator: false);
        Title = Loc.T("clip_trimmer.title");
        PopupCentered();
        EnablePreviewViewport(true);

        if (!string.IsNullOrWhiteSpace(initialFilePath) && File.Exists(initialFilePath))
            LoadMotionFile(initialFilePath);
        else
            OpenFileBrowser();
    }

    public void OpenForEditRecord(ImportedMotionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        _editingRecordId = record.Id;
        _packCreatorCallback = null;
        ConfigureFooterForMode(isPackCreator: false);
        Title = Loc.Format("clip_trimmer.title_edit", record.DisplayName);
        PopupCentered();
        EnablePreviewViewport(true);

        if (!File.Exists(record.FilePath))
        {
            _analysisSummaryLabel.Text = Loc.Format("clip_trimmer.file_missing", record.FilePath);
            return;
        }

        LoadMotionFile(
            record.FilePath,
            preferredClipName: record.ClipName,
            displayNameOverride: record.DisplayName,
            trimStartOverride: record.TrimStartSeconds,
            trimEndOverride: record.TrimEndSeconds,
            loopOverride: record.Loop ?? record.IsPose,
            neutralPointsOverride: record.NeutralPoints,
            groupOverride: record.GroupId,
            motionModeOverride: record.MotionMode);
    }

    public void OpenForPackCreator(
        string filePath,
        string? clipName,
        float? trimStartSeconds,
        float? trimEndSeconds,
        bool loop,
        IReadOnlyList<float>? neutralPoints,
        Action<ImportedMotionSpec> onApply)
    {
        _editingRecordId = null;
        _packCreatorCallback = onApply ?? throw new ArgumentNullException(nameof(onApply));
        ConfigureFooterForMode(isPackCreator: true);
        Title = Loc.T("clip_trimmer.title_pack_creator");
        PopupCentered();
        EnablePreviewViewport(true);

        if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
        {
            LoadMotionFile(
                filePath,
                preferredClipName: clipName,
                displayNameOverride: null,
                trimStartOverride: trimStartSeconds,
                trimEndOverride: trimEndSeconds,
                loopOverride: loop,
                neutralPointsOverride: neutralPoints);
        }
        else
        {
            OpenFileBrowser();
        }
    }

    public void OpenForFile(string filePath, string? displayNameOverride = null, string? groupOverride = null)
    {
        _editingRecordId = null;
        _packCreatorCallback = null;
        ConfigureFooterForMode(isPackCreator: false);
        Title = Loc.T("clip_trimmer.title");
        PopupCentered();
        EnablePreviewViewport(true);
        LoadMotionFile(filePath, displayNameOverride: displayNameOverride, groupOverride: groupOverride);
    }

    public override void _Process(double delta)
    {
        if (!Visible || !_isPlaying || _previewAnimation is null)
            return;

        var span = MathF.Max(0.05f, _trimEnd - _trimStart);
        var nextTime = _playheadTime + (float)delta;
        if (nextTime >= _trimEnd)
        {
            if (_loopCheck.ButtonPressed)
            {
                var overflow = (nextTime - _trimStart) % span;
                nextTime = _trimStart + overflow;
            }
            else
            {
                nextTime = _trimEnd;
                _isPlaying = false;
                _playPauseBtn.Text = Loc.T("clip_trimmer.play");
            }
        }

        SetPlayheadTime(nextTime);
    }

    private void ConfigureFooterForMode(bool isPackCreator)
    {
        _saveLibraryBtn.Visible = !isPackCreator;
        _saveAndAddBtn.Visible = !isPackCreator;
        _applyPackCreatorBtn.Visible = isPackCreator;
        _displayNameEdit.Editable = !isPackCreator;
        _groupEdit.Editable = !isPackCreator;
    }

    private void OnCloseRequested()
    {
        _isPlaying = false;
        _playPauseBtn.Text = Loc.T("clip_trimmer.play");
        EnablePreviewViewport(false);
        Hide();
    }

    private void EnablePreviewViewport(bool enabled)
    {
        if (_isHeadless)
            return;

        _previewViewport.RenderTargetUpdateMode = enabled
            ? SubViewport.UpdateMode.WhenVisible
            : SubViewport.UpdateMode.Disabled;

        if (enabled && _previewRig is null && !string.IsNullOrWhiteSpace(_previewCharacterPath) && File.Exists(_previewCharacterPath))
        {
            try
            {
                _previewRig = _rigAdapter.LoadCharacter(_previewCharacterPath);
                _previewStageRoot.AddChild(_previewRig.RootNode);
            }
            catch (Exception)
            {
                // Ignore preview rig failure in constrained environments.
            }
        }
    }

    private void OpenFileBrowser()
    {
        if (_fileDialog is null)
        {
            _fileDialog = new FileDialog
            {
                Title = Loc.T("clip_trimmer.picker_title"),
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !_isHeadless,
                Exclusive = true,
                Transient = true,
                Filters =
                [
                    "*.glb, *.gltf, *.fbx, *.vmd, *.vpd, *.bvh ; Motion & Animation Files (glTF / FBX / MMD / BVH)",
                    "*.bvh ; BVH Motion Capture (.bvh)",
                    "*.fbx ; Autodesk FBX Animations (.fbx)",
                    "*.glb, *.gltf ; glTF 2.0 Animations (.glb / .gltf)",
                    "*.vmd, *.vpd ; MMD Motions & Poses (.vmd / .vpd)"
                ],
                Size = new Vector2I(780, 520)
            };
            _fileDialog.FileSelected += path => LoadMotionFile(path);
            AddChild(_fileDialog);
        }

        _fileDialog.PopupCentered();
    }

    private void LoadMotionFile(
        string filePath,
        string? preferredClipName = null,
        string? displayNameOverride = null,
        float? trimStartOverride = null,
        float? trimEndOverride = null,
        bool? loopOverride = null,
        IReadOnlyList<float>? neutralPointsOverride = null,
        string? groupOverride = null,
        MotionMode? motionModeOverride = null)
    {
        _isPlaying = false;
        _playPauseBtn.Text = Loc.T("clip_trimmer.play");
        _currentFilePath = null;
        _availableClips = [];
        _sampledFrames = [];
        _energyCurve = [];
        _loopCandidates = [];
        _previewAnimation = null;
        SetControlsEnabled(false);

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            _analysisSummaryLabel.Text = Loc.Format("clip_trimmer.file_missing", filePath);
            return;
        }

        var fullPath = Path.GetFullPath(filePath);
        _filePathEdit.Text = fullPath;

        try
        {
            var ext = Path.GetExtension(fullPath).ToLowerInvariant();
            _currentIsPose = ext == ".vpd";
            _currentFormatLabel = ext.TrimStart('.').ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(_currentFormatLabel))
                _currentFormatLabel = "CLIP";

            _rigAdapter.InvalidateClipCache(fullPath);
            var clips = _rigAdapter.ListClipSummaries(fullPath);
            if (clips.Count == 0)
            {
                _analysisSummaryLabel.Text = Loc.Format("clip_trimmer.no_clips_found", Path.GetFileName(fullPath));
                return;
            }

            _currentFilePath = fullPath;
            _availableClips = clips;

            _suppressUiEvents = true;
            _clipOption.Clear();
            var selectIdx = 0;
            for (var i = 0; i < clips.Count; i++)
            {
                var c = clips[i];
                _clipOption.AddItem($"{c.ClipName} ({c.DurationSeconds:0.00}s)");
                if (!string.IsNullOrWhiteSpace(preferredClipName) &&
                    string.Equals(c.ClipName, preferredClipName, StringComparison.OrdinalIgnoreCase))
                {
                    selectIdx = i;
                }
            }

            _clipOption.Select(selectIdx);
            _clipOption.Disabled = clips.Count <= 1;

            _displayNameEdit.Text = !string.IsNullOrWhiteSpace(displayNameOverride)
                ? displayNameOverride.Trim()
                : Path.GetFileNameWithoutExtension(fullPath);

            _groupEdit.Text = !string.IsNullOrWhiteSpace(groupOverride)
                ? groupOverride.Trim()
                : _currentIsPose
                    ? "mmd_pose"
                    : ext is ".vmd"
                        ? "mmd_motion"
                        : ext is ".bvh" ? "bvh_mocap" : "custom_motion";

            var targetMode = motionModeOverride ?? MotionMode.InPlace;
            _motionModeOption.Select(targetMode == MotionMode.RootMotion ? 1 : 0);
            _loopCheck.ButtonPressed = loopOverride ?? !_currentIsPose;
            _suppressUiEvents = false;

            SelectClipByIndex(selectIdx, trimStartOverride, trimEndOverride, neutralPointsOverride);
            SetControlsEnabled(true);
        }
        catch (Exception ex)
        {
            _analysisSummaryLabel.Text = Loc.Format("clip_trimmer.load_failed", ex.Message);
        }
    }

    private void SelectClipByIndex(
        int clipIdx,
        float? trimStartOverride = null,
        float? trimEndOverride = null,
        IReadOnlyList<float>? neutralPointsOverride = null)
    {
        if (_currentFilePath is null || clipIdx < 0 || clipIdx >= _availableClips.Count)
            return;

        var (clipName, rawDuration) = _availableClips[clipIdx];
        _sourceDuration = MathF.Max(0.05f, rawDuration);

        // Retarget onto live preview rig
        _previewAnimation = _previewRig is not null
            ? _rigAdapter.LoadAndRetargetClip(_currentFilePath, clipName, _previewRig, mirror: false)
            : null;

        // Sample canonical pose sequence for energy sparkline, loop slicing & neutral-point detection
        _sampledFrames = _rigAdapter.SampleClipPoseSequence(_currentFilePath, clipName, sampleFps: 20f);
        _energyCurve = _sampledFrames.Count > 1
            ? ClipAnalysisSolver.ComputeMotionEnergyCurve(_sampledFrames)
            : [];

        _loopCandidates = [];
        _loopCandidatesOption.Clear();
        _loopCandidatesOption.AddItem(Loc.T("clip_trimmer.loop_slices_none"));
        _loopCandidatesOption.Disabled = true;

        var initialStart = trimStartOverride is float ts && float.IsFinite(ts)
            ? Math.Clamp(ts, 0f, MathF.Max(0f, _sourceDuration - 0.05f))
            : 0f;
        var initialEnd = trimEndOverride is float te && float.IsFinite(te) && te > initialStart + 0.04f
            ? Math.Clamp(te, initialStart + 0.05f, _sourceDuration)
            : _sourceDuration;

        _suppressUiEvents = true;
        _trimStartSpin.MinValue = 0.0;
        _trimStartSpin.MaxValue = MathF.Max(0.05f, _sourceDuration - 0.05f);
        _trimEndSpin.MinValue = 0.05;
        _trimEndSpin.MaxValue = _sourceDuration;
        _suppressUiEvents = false;

        _neutralPoints = neutralPointsOverride is { Count: > 0 }
            ? neutralPointsOverride.Select(p => MathF.Round(Math.Clamp(p, 0f, 1f), 3)).Distinct().OrderBy(p => p).ToList()
            : [0.0f];

        ApplyTrimRange(initialStart, initialEnd, syncSpins: true);
        SyncNeutralPointsUi();
        SetPlayheadTime(_trimStart);

        _analysisSummaryLabel.Text = Loc.Format(
            "clip_trimmer.clip_loaded_summary",
            clipName,
            $"{_sourceDuration:0.00}",
            _sampledFrames.Count);
    }

    private void SetControlsEnabled(bool enabled)
    {
        _playPauseBtn.Disabled = !enabled;
        _trimStartSpin.Editable = enabled;
        _trimEndSpin.Editable = enabled;
        _resetTrimBtn.Disabled = !enabled;
        _autoTrimIdleBtn.Disabled = !enabled;
        _findLoopsBtn.Disabled = !enabled;
        _autoNeutralsBtn.Disabled = !enabled;
        _addNeutralAtPlayheadBtn.Disabled = !enabled;
        _saveLibraryBtn.Disabled = !enabled;
        _saveAndAddBtn.Disabled = !enabled;
        _applyPackCreatorBtn.Disabled = !enabled;
    }

    private void ApplyTrimRange(float startSeconds, float endSeconds, bool syncSpins)
    {
        const float minSpan = 0.05f;
        var clampedStart = Math.Clamp(startSeconds, 0f, MathF.Max(0f, _sourceDuration - minSpan));
        var clampedEnd = Math.Clamp(endSeconds, clampedStart + minSpan, _sourceDuration);

        _trimStart = MathF.Round(clampedStart, 3);
        _trimEnd = MathF.Round(clampedEnd, 3);

        if (syncSpins)
        {
            _suppressUiEvents = true;
            _trimStartSpin.Value = _trimStart;
            _trimEndSpin.Value = _trimEnd;
            _suppressUiEvents = false;
        }

        if (_playheadTime < _trimStart || _playheadTime > _trimEnd)
            SetPlayheadTime(_trimStart);

        var trimmedDur = MathF.Max(0.05f, _trimEnd - _trimStart);
        _durationSummaryLabel.Text = Loc.Format("clip_trimmer.trimmed_duration", $"{trimmedDur:0.00}", $"{_sourceDuration:0.00}");
        UpdateSeamQualityBadge();
        UpdateTrimmerBarState();
    }

    private void UpdateSeamQualityBadge()
    {
        if (_currentFilePath is null || _availableClips.Count == 0)
        {
            _seamQualityLabel.Text = string.Empty;
            return;
        }

        if (!_loopCheck.ButtonPressed)
        {
            _seamQualityLabel.Text = Loc.T("clip_trimmer.non_loop_badge");
            WorkspaceThemeManager.SetLabelColor(_seamQualityLabel, WorkspaceThemeManager.CurrentPalette.TextSecondary);
            return;
        }

        var clipName = _availableClips[Math.Clamp(_clipOption.Selected, 0, _availableClips.Count - 1)].ClipName;
        var startPose = _rigAdapter.SampleCanonicalPoseAtTime(_currentFilePath, clipName, _trimStart);
        var endPose = _rigAdapter.SampleCanonicalPoseAtTime(_currentFilePath, clipName, _trimEnd);
        if (startPose is null || endPose is null)
        {
            _seamQualityLabel.Text = string.Empty;
            return;
        }

        var score = PoseContinuityEvaluator.Evaluate("trim_end", "trim_start", endPose, startPose);
        var palette = WorkspaceThemeManager.CurrentPalette;
        _seamQualityLabel.Text = Loc.Format("clip_trimmer.loop_seam_badge", score.ShortBadge);
        var col = score.Rating switch
        {
            PoseContinuityRating.Smooth => palette.SeveritySuccess,
            PoseContinuityRating.MinorPop => palette.SeverityWarning,
            PoseContinuityRating.HardCut => palette.SeverityError,
            _ => palette.TextSecondary
        };
        WorkspaceThemeManager.SetLabelColor(_seamQualityLabel, col);
    }

    private void OnAutoTrimIdlePressed()
    {
        if (_sampledFrames.Count < 3)
            return;

        var range = ClipAnalysisSolver.DetectActiveMotionRange(_sampledFrames);
        if (!range.TrimmedLeadingIdle && !range.TrimmedTrailingIdle)
        {
            _analysisSummaryLabel.Text = Loc.T("clip_trimmer.no_idle_detected");
            return;
        }

        ApplyTrimRange(range.StartTimeSeconds, range.EndTimeSeconds, syncSpins: true);
        _analysisSummaryLabel.Text = Loc.Format(
            "clip_trimmer.idle_trimmed_summary",
            $"{range.StartTimeSeconds:0.00}",
            $"{range.EndTimeSeconds:0.00}");
    }

    private void OnFindBestLoopsPressed()
    {
        if (_sampledFrames.Count < 4)
            return;

        var minLoop = MathF.Min(0.4f, _sourceDuration * 0.4f);
        var candidates = ClipAnalysisSolver.FindBestLoopSlices(_sampledFrames, minLoopDurationSeconds: minLoop, maxCandidates: 5);
        _loopCandidates = candidates;

        _suppressUiEvents = true;
        _loopCandidatesOption.Clear();
        if (candidates.Count == 0)
        {
            _loopCandidatesOption.AddItem(Loc.T("clip_trimmer.loop_slices_none"));
            _loopCandidatesOption.Disabled = true;
            _suppressUiEvents = false;
            _analysisSummaryLabel.Text = Loc.T("clip_trimmer.no_loop_slices");
            return;
        }

        for (var i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            _loopCandidatesOption.AddItem(
                $"#{i + 1}: {c.StartTimeSeconds:0.00}s–{c.EndTimeSeconds:0.00}s ({c.DurationSeconds:0.00}s) • {c.Rating} ({c.SeamMeanAngleDegrees:0.0}°)");
        }

        _loopCandidatesOption.Select(0);
        _loopCandidatesOption.Disabled = false;
        _loopCheck.ButtonPressed = true;
        _suppressUiEvents = false;

        var best = candidates[0];
        ApplyTrimRange(best.StartTimeSeconds, best.EndTimeSeconds, syncSpins: true);
        _analysisSummaryLabel.Text = Loc.Format(
            "clip_trimmer.loop_found_summary",
            candidates.Count,
            $"{best.StartTimeSeconds:0.00}",
            $"{best.EndTimeSeconds:0.00}",
            best.Rating.ToString(),
            $"{best.SeamMeanAngleDegrees:0.0}");
    }

    private void OnLoopCandidateSelected(long idx)
    {
        if (_suppressUiEvents)
            return;

        var i = (int)idx;
        if (i < 0 || i >= _loopCandidates.Count)
            return;

        var chosen = _loopCandidates[i];
        _loopCheck.ButtonPressed = true;
        ApplyTrimRange(chosen.StartTimeSeconds, chosen.EndTimeSeconds, syncSpins: true);
    }

    private void OnAutoDetectNeutralsPressed()
    {
        if (_sampledFrames.Count < 3)
            return;

        var detected = ClipAnalysisSolver.DetectNeutralPoints(
            _sampledFrames,
            _trimStart,
            _trimEnd,
            isLoop: _loopCheck.ButtonPressed,
            maxNeutralPoints: 4);

        _neutralPoints = detected
            .Select(c => c.NormalizedTime)
            .Distinct()
            .OrderBy(p => p)
            .ToList();
        if (_neutralPoints.Count == 0)
            _neutralPoints.Add(0.0f);

        SyncNeutralPointsUi();
        _analysisSummaryLabel.Text = Loc.Format(
            "clip_trimmer.neutrals_detected_summary",
            detected.Count,
            string.Join(", ", detected.Select(c => $"{c.NormalizedTime:0.00} ({c.Reason})")));
    }

    private void OnAddNeutralAtPlayheadPressed()
    {
        var span = MathF.Max(1e-4f, _trimEnd - _trimStart);
        var norm = Math.Clamp((_playheadTime - _trimStart) / span, 0f, 1f);
        AddNeutralPointNormalized(norm);
    }

    private void AddNeutralPointNormalized(float norm)
    {
        var rounded = MathF.Round(Math.Clamp(norm, 0f, 1f), 3);
        if (!_neutralPoints.Any(p => MathF.Abs(p - rounded) < 0.01f))
        {
            _neutralPoints.Add(rounded);
            _neutralPoints.Sort();
            SyncNeutralPointsUi();
        }
    }

    private void ParseNeutralPointsFromEdit()
    {
        var parsed = new List<float>();
        foreach (var token in _neutralPointsEdit.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) &&
                float.IsFinite(v) && v >= 0f && v <= 1f)
            {
                var r = MathF.Round(v, 3);
                if (!parsed.Any(p => MathF.Abs(p - r) < 0.005f))
                    parsed.Add(r);
            }
        }

        if (parsed.Count == 0)
            parsed.Add(0.0f);
        parsed.Sort();
        _neutralPoints = parsed;
        SyncNeutralPointsUi();
    }

    private void SyncNeutralPointsUi()
    {
        _neutralPointsEdit.Text = string.Join(", ", _neutralPoints.Select(p => p.ToString("0.###", CultureInfo.InvariantCulture)));
        UpdateTrimmerBarState();
    }

    private void UpdateTrimmerBarState()
    {
        _trimmerBar.SetState(
            _sourceDuration,
            _trimStart,
            _trimEnd,
            _playheadTime,
            _energyCurve,
            _neutralPoints);
    }

    private void TogglePlayPause()
    {
        if (_previewAnimation is null)
            return;

        _isPlaying = !_isPlaying;
        if (_isPlaying && _playheadTime >= _trimEnd - 0.01f)
            SetPlayheadTime(_trimStart);

        _playPauseBtn.Text = _isPlaying ? Loc.T("clip_trimmer.pause") : Loc.T("clip_trimmer.play");
    }

    private void SetPlayheadTime(float timeSeconds)
    {
        _playheadTime = Math.Clamp(timeSeconds, 0f, _sourceDuration);
        var rel = MathF.Max(0f, _playheadTime - _trimStart);
        var span = MathF.Max(0.05f, _trimEnd - _trimStart);
        _timeReadoutLabel.Text = $"{_playheadTime:0.00}s ({rel:0.00}/{span:0.00}s)";
        ApplyPreviewPoseAtTime(_playheadTime);
        UpdateTrimmerBarState();
    }

    private void ApplyPreviewPoseAtTime(float rawClipTimeSeconds)
    {
        if (_previewRig is null || _previewAnimation is null)
            return;

        var skel = _previewRig.Skeleton;
        skel.ResetBonePoses();
        var clamped = Mathf.Clamp(rawClipTimeSeconds, 0f, _previewAnimation.Length);
        var trackCount = _previewAnimation.GetTrackCount();
        for (var t = 0; t < trackCount; t++)
        {
            var trackType = _previewAnimation.TrackGetType(t);
            if (trackType is not (Animation.TrackType.Position3D or Animation.TrackType.Rotation3D or Animation.TrackType.Scale3D))
                continue;

            var boneName = _previewAnimation.TrackGetPath(t).GetConcatenatedSubNames().ToString();
            var boneIdx = skel.FindBone(boneName);
            if (boneIdx < 0)
                continue;

            switch (trackType)
            {
                case Animation.TrackType.Position3D:
                    skel.SetBonePosePosition(boneIdx, _previewAnimation.PositionTrackInterpolate(t, clamped));
                    break;
                case Animation.TrackType.Rotation3D:
                    skel.SetBonePoseRotation(boneIdx, _previewAnimation.RotationTrackInterpolate(t, clamped).Normalized());
                    break;
                case Animation.TrackType.Scale3D:
                    skel.SetBonePoseScale(boneIdx, _previewAnimation.ScaleTrackInterpolate(t, clamped));
                    break;
            }
        }
    }

    private void OnPreviewGuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Left)
            {
                _orbitDragging = mb.Pressed;
                _lastOrbitMouse = mb.Position;
            }
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp)
            {
                _orbitDistance = Math.Clamp(_orbitDistance * 0.9f, 1.2f, 8.0f);
                UpdatePreviewCamera();
            }
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown)
            {
                _orbitDistance = Math.Clamp(_orbitDistance * 1.1f, 1.2f, 8.0f);
                UpdatePreviewCamera();
            }
        }
        else if (@event is InputEventMouseMotion mm && _orbitDragging)
        {
            var delta = mm.Position - _lastOrbitMouse;
            _lastOrbitMouse = mm.Position;
            _orbitYaw -= delta.X * 0.45f;
            _orbitPitch = Math.Clamp(_orbitPitch + (delta.Y * 0.35f), -35f, 65f);
            UpdatePreviewCamera();
        }
    }

    private void UpdatePreviewCamera()
    {
        var target = new Vector3(0f, 0.95f, 0f);
        var yawRad = Mathf.DegToRad(_orbitYaw);
        var pitchRad = Mathf.DegToRad(_orbitPitch);
        var horiz = _orbitDistance * MathF.Cos(pitchRad);
        var offset = new Vector3(
            horiz * MathF.Sin(yawRad),
            _orbitDistance * MathF.Sin(pitchRad),
            horiz * MathF.Cos(yawRad));
        _previewCamera.LookAtFromPosition(target + offset, target, Vector3.Up);
    }

    private void Submit(bool addToGraph)
    {
        if (string.IsNullOrWhiteSpace(_currentFilePath) || _availableClips.Count == 0)
            return;

        ParseNeutralPointsFromEdit();
        var clipIdx = Math.Clamp(_clipOption.Selected, 0, _availableClips.Count - 1);
        var clipName = _availableClips[clipIdx].ClipName;
        var displayName = string.IsNullOrWhiteSpace(_displayNameEdit.Text)
            ? Path.GetFileNameWithoutExtension(_currentFilePath)
            : _displayNameEdit.Text.Trim();
        var groupId = string.IsNullOrWhiteSpace(_groupEdit.Text)
            ? "custom_motion"
            : _groupEdit.Text.Trim();
        var motionMode = _motionModeOption.Selected == 1 ? MotionMode.RootMotion : MotionMode.InPlace;

        var hasCustomTrimStart = _trimStart > 0.005f;
        var hasCustomTrimEnd = _trimEnd < _sourceDuration - 0.005f;
        float? trimStart = hasCustomTrimStart ? _trimStart : null;
        float? trimEnd = (hasCustomTrimStart || hasCustomTrimEnd) ? _trimEnd : null;
        var effDur = MathF.Max(0.05f, _trimEnd - _trimStart);

        var spec = new ImportedMotionSpec(
            FilePath: _currentFilePath,
            ClipName: clipName,
            DisplayName: displayName,
            FormatLabel: _currentFormatLabel,
            IsPose: _currentIsPose,
            SourceDurationSeconds: _sourceDuration,
            TrimStartSeconds: trimStart,
            TrimEndSeconds: trimEnd,
            EffectiveDurationSeconds: effDur,
            Loop: _loopCheck.ButtonPressed,
            NeutralPoints: _neutralPoints.ToArray(),
            GroupId: groupId,
            MotionMode: motionMode,
            ExistingRecordId: _editingRecordId,
            AddToGraphImmediately: addToGraph);

        var packCb = _packCreatorCallback;
        _packCreatorCallback = null;
        OnCloseRequested();

        if (packCb is not null)
            packCb.Invoke(spec);
        else
            MotionImported?.Invoke(spec);
    }

    /// <summary>
    /// Custom-drawn interactive clip trim bar displaying the motion-energy sparkline,
    /// draggable Start/End trim handles, Playhead needle, and clickable Neutral Point diamonds.
    /// </summary>
    private sealed partial class ClipTrimmerBar : Control
    {
        private enum DragMode { None, TrimStart, TrimEnd, Playhead }

        private const float PadX = 12f;
        private const float RulerHeight = 18f;

        private float _duration = 1f;
        private float _trimStart;
        private float _trimEnd = 1f;
        private float _playhead;
        private float[] _energy = [];
        private IReadOnlyList<float> _neutralPoints = [0f];
        private DragMode _dragMode = DragMode.None;

        public event Action<float, float>? TrimRangeChanged;
        public event Action<float>? PlayheadScrubbed;
        public event Action<float>? NeutralPointAdded;
        public event Action<int>? NeutralPointRemoved;

        public void SetState(
            float duration,
            float trimStart,
            float trimEnd,
            float playhead,
            float[] energyCurve,
            IReadOnlyList<float> neutralPoints)
        {
            _duration = MathF.Max(0.05f, duration);
            _trimStart = Math.Clamp(trimStart, 0f, _duration);
            _trimEnd = Math.Clamp(trimEnd, _trimStart, _duration);
            _playhead = Math.Clamp(playhead, 0f, _duration);
            _energy = energyCurve ?? [];
            _neutralPoints = neutralPoints ?? [0f];
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent @event)
        {
            var trackW = MathF.Max(20f, Size.X - (PadX * 2f));

            if (@event is InputEventMouseButton mb)
            {
                if (mb.ButtonIndex == MouseButton.Right && mb.Pressed)
                {
                    var hitNp = HitTestNeutralPoint(mb.Position, trackW);
                    if (hitNp >= 0)
                    {
                        NeutralPointRemoved?.Invoke(hitNp);
                        AcceptEvent();
                    }
                    return;
                }

                if (mb.ButtonIndex == MouseButton.Left)
                {
                    if (!mb.Pressed)
                    {
                        _dragMode = DragMode.None;
                        return;
                    }

                    if (mb.DoubleClick)
                    {
                        var clickTime = XToTime(mb.Position.X, trackW);
                        var span = MathF.Max(1e-4f, _trimEnd - _trimStart);
                        if (clickTime >= _trimStart && clickTime <= _trimEnd)
                        {
                            NeutralPointAdded?.Invoke(Math.Clamp((clickTime - _trimStart) / span, 0f, 1f));
                            AcceptEvent();
                            return;
                        }
                    }

                    var xStart = TimeToX(_trimStart, trackW);
                    var xEnd = TimeToX(_trimEnd, trackW);

                    if (MathF.Abs(mb.Position.X - xStart) <= 9f)
                        _dragMode = DragMode.TrimStart;
                    else if (MathF.Abs(mb.Position.X - xEnd) <= 9f)
                        _dragMode = DragMode.TrimEnd;
                    else
                    {
                        _dragMode = DragMode.Playhead;
                        PlayheadScrubbed?.Invoke(XToTime(mb.Position.X, trackW));
                    }

                    AcceptEvent();
                }
            }
            else if (@event is InputEventMouseMotion mm && _dragMode != DragMode.None)
            {
                var t = XToTime(mm.Position.X, trackW);
                switch (_dragMode)
                {
                    case DragMode.TrimStart:
                        TrimRangeChanged?.Invoke(Math.Clamp(t, 0f, _trimEnd - 0.05f), _trimEnd);
                        break;
                    case DragMode.TrimEnd:
                        TrimRangeChanged?.Invoke(_trimStart, Math.Clamp(t, _trimStart + 0.05f, _duration));
                        break;
                    case DragMode.Playhead:
                        PlayheadScrubbed?.Invoke(t);
                        break;
                }

                AcceptEvent();
            }
        }

        public override void _Draw()
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            DrawRect(new Rect2(Vector2.Zero, Size), palette.BackgroundBase, filled: true);

            var trackW = MathF.Max(20f, Size.X - (PadX * 2f));
            var bodyTop = RulerHeight;
            var bodyH = MathF.Max(24f, Size.Y - bodyTop - 6f);
            var bodyRect = new Rect2(PadX, bodyTop, trackW, bodyH);

            // Track background
            DrawRect(bodyRect, palette.SurfaceElevated, filled: true);

            // Ruler ticks
            var font = ThemeDB.FallbackFont;
            var tickStep = _duration <= 2f ? 0.25f : _duration <= 8f ? 1.0f : _duration <= 25f ? 2.0f : 5.0f;
            for (var t = 0f; t <= _duration + 1e-4f; t += tickStep)
            {
                var tx = TimeToX(t, trackW);
                DrawLine(new Vector2(tx, 2f), new Vector2(tx, bodyTop), palette.BorderSubtle, 1f);
                if (font is not null)
                    DrawString(font, new Vector2(tx + 3f, 13f), $"{t:0.##}s", HorizontalAlignment.Left, -1, 10, palette.TextMuted);
            }

            // Motion energy sparkline
            if (_energy.Length >= 2)
            {
                var maxEnergy = MathF.Max(5f, _energy.Max());
                var curveColor = new Color(palette.AccentPrimary.R, palette.AccentPrimary.G, palette.AccentPrimary.B, 0.72f);
                var fillColor = new Color(palette.AccentPrimary.R, palette.AccentPrimary.G, palette.AccentPrimary.B, 0.16f);
                var pts = new Vector2[_energy.Length];
                for (var i = 0; i < _energy.Length; i++)
                {
                    var u = (float)i / (_energy.Length - 1);
                    var px = PadX + (u * trackW);
                    var normE = Math.Clamp(_energy[i] / maxEnergy, 0f, 1f);
                    var py = bodyTop + bodyH - 4f - (normE * (bodyH - 12f));
                    pts[i] = new Vector2(px, py);
                }

                for (var i = 0; i < pts.Length - 1; i++)
                {
                    var poly = new Vector2[]
                    {
                        new(pts[i].X, bodyTop + bodyH),
                        pts[i],
                        pts[i + 1],
                        new(pts[i + 1].X, bodyTop + bodyH)
                    };
                    DrawColoredPolygon(poly, fillColor);
                    DrawLine(pts[i], pts[i + 1], curveColor, 1.5f, antialiased: true);
                }
            }

            // Dimmed excluded regions outside [TrimStart, TrimEnd]
            var xStart = TimeToX(_trimStart, trackW);
            var xEnd = TimeToX(_trimEnd, trackW);
            var dimColor = new Color(0f, 0f, 0f, 0.45f);
            if (xStart > PadX)
                DrawRect(new Rect2(PadX, bodyTop, xStart - PadX, bodyH), dimColor, filled: true);
            if (xEnd < PadX + trackW)
                DrawRect(new Rect2(xEnd, bodyTop, (PadX + trackW) - xEnd, bodyH), dimColor, filled: true);

            // Active trim window outline & handles
            var trimColor = palette.SeveritySuccess;
            DrawRect(new Rect2(xStart, bodyTop, MathF.Max(2f, xEnd - xStart), bodyH), trimColor, filled: false, width: 2f);
            DrawRect(new Rect2(xStart - 4f, bodyTop, 8f, bodyH), trimColor, filled: true);
            DrawRect(new Rect2(xEnd - 4f, bodyTop, 8f, bodyH), trimColor, filled: true);

            // Neutral point diamonds inside [TrimStart, TrimEnd]
            var trimSpan = MathF.Max(1e-4f, _trimEnd - _trimStart);
            var npY = bodyTop + 12f;
            foreach (var np in _neutralPoints)
            {
                var npTime = _trimStart + (Math.Clamp(np, 0f, 1f) * trimSpan);
                var nx = TimeToX(npTime, trackW);
                var diamond = new Vector2[]
                {
                    new(nx, npY - 6f),
                    new(nx + 5f, npY),
                    new(nx, npY + 6f),
                    new(nx - 5f, npY)
                };
                DrawColoredPolygon(diamond, palette.SeverityWarning);
                DrawLine(new Vector2(nx, npY + 6f), new Vector2(nx, bodyTop + bodyH), new Color(palette.SeverityWarning.R, palette.SeverityWarning.G, palette.SeverityWarning.B, 0.4f), 1f);
            }

            // Playhead needle
            var xPlay = TimeToX(_playhead, trackW);
            DrawLine(new Vector2(xPlay, 0f), new Vector2(xPlay, Size.Y), palette.TextPrimary, 2f);
            var headTri = new Vector2[]
            {
                new(xPlay - 5f, 0f),
                new(xPlay + 5f, 0f),
                new(xPlay, 8f)
            };
            DrawColoredPolygon(headTri, palette.TextPrimary);
        }

        private float TimeToX(float time, float trackW)
            => PadX + (Math.Clamp(time / _duration, 0f, 1f) * trackW);

        private float XToTime(float x, float trackW)
            => Math.Clamp((x - PadX) / trackW, 0f, 1f) * _duration;

        private int HitTestNeutralPoint(Vector2 pos, float trackW)
        {
            var trimSpan = MathF.Max(1e-4f, _trimEnd - _trimStart);
            var npY = RulerHeight + 12f;
            for (var i = 0; i < _neutralPoints.Count; i++)
            {
                var npTime = _trimStart + (Math.Clamp(_neutralPoints[i], 0f, 1f) * trimSpan);
                var nx = TimeToX(npTime, trackW);
                if (MathF.Abs(pos.X - nx) <= 8f && MathF.Abs(pos.Y - npY) <= 10f)
                    return i;
            }

            return -1;
        }
    }
}
