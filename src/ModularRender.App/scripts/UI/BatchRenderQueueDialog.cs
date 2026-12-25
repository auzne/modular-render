using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Godot;
using ModularRender.App.Export;
using ModularRender.Core.Export;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Step 6.7 interactive Multi-Shot / Batch Render Queue modal allowing users to queue multiple
/// camera angles, timeline shots, time ranges, Lookbook studio variants, or external <c>.mrender</c>
/// projects for unattended sequential rendering in Godot Real-Time or headless Blender Cycles,
/// plus saving/loading portable <c>.mrbatch.json</c> queues.
/// </summary>
public sealed partial class BatchRenderQueueDialog : Window
{
    private readonly BatchRenderQueueRunner _runner;
    private readonly Func<SceneProject> _getCurrentProject;
    private readonly Func<CompiledTimeline?> _getCompiledTimeline;
    private readonly Func<(SceneVec3 Position, SceneVec3 Target, float FovDegrees)> _captureViewportCamera;
    private readonly Func<RenderExportSettings> _buildTemplateSettings;
    private readonly Action<string, bool> _reportStatus;
    private readonly Action _restoreViewportAfterRender;
    private readonly Action<bool>? _onBatchActiveChanged;
    private readonly Action<BatchRenderRunSummary>? _onBatchFinished;
    private readonly bool _isHeadless;

    // Toolbar buttons
    private readonly Button _addCurrentBtn;
    private readonly Button _addShotsBtn;
    private readonly Button _addLookbooksBtn;
    private readonly Button _addAnglesBtn;
    private readonly Button _addProjectsBtn;
    private readonly Button _saveQueueBtn;
    private readonly Button _loadQueueBtn;

    // Queue list & list action buttons
    private readonly Tree _queueTree;
    private readonly Button _moveUpBtn;
    private readonly Button _moveDownBtn;
    private readonly Button _dupBtn;
    private readonly Button _removeBtn;
    private readonly Button _clearDoneBtn;
    private readonly Button _resetStatusBtn;

    // Selected Job Inspector controls
    private readonly VBoxContainer _inspectorBox;
    private readonly Label _inspectorEmptyLabel;
    private readonly LineEdit _jobNameEdit;
    private readonly CheckBox _jobEnabledCheck;
    private readonly Label _jobSourceLabel;
    private readonly OptionButton _jobEngineOption;
    private readonly OptionButton _jobFormatOption;
    private readonly SpinBox _jobWidthSpin;
    private readonly SpinBox _jobHeightSpin;
    private readonly SpinBox _jobFpsSpin;
    private readonly SpinBox _jobCrfSpin;
    private readonly SpinBox _jobStartSpin;
    private readonly SpinBox _jobEndSpin;
    private readonly Button _jobFullRangeBtn;
    private readonly OptionButton _jobCameraOption;
    private readonly Button _jobCaptureViewportCamBtn;
    private readonly OptionButton _jobLookbookOption;
    private readonly VBoxContainer _jobCyclesBox;
    private readonly OptionButton _jobCyclesPresetOption;
    private readonly SpinBox _jobCyclesSamplesSpin;
    private readonly LineEdit _jobOutputEdit;
    private readonly Button _jobBrowseOutputBtn;

    // Footer & Progress
    private readonly CheckBox _stopOnErrorCheck;
    private readonly ProgressBar _overallProgressBar;
    private readonly ProgressBar _jobProgressBar;
    private readonly Label _statusLabel;
    private readonly Button _startBtn;
    private readonly Button _cancelBtn;
    private readonly Button _openOutFolderBtn;
    private readonly Button _closeBtn;

    private readonly List<BatchRenderJob> _jobs = [];
    private readonly List<CameraRenderOverride?> _cameraDropdownValues = [];
    private int _selectedIndex = -1;
    private bool _suppressInspectorEvents;
    private bool _suppressTreeEvents;
    private CancellationTokenSource? _runCts;
    private FileDialog? _activeFileDialog;
    private string? _defaultExportDirectory;
    private bool _useNativeFileDialogs = true;
    private string? _lastOutputDirectory;

    public BatchRenderQueueDialog(
        BatchRenderQueueRunner runner,
        Func<SceneProject> getCurrentProject,
        Func<CompiledTimeline?> getCompiledTimeline,
        Func<(SceneVec3 Position, SceneVec3 Target, float FovDegrees)> captureViewportCamera,
        Func<RenderExportSettings> buildTemplateSettings,
        Action<string, bool> reportStatus,
        Action restoreViewportAfterRender,
        Action<bool>? onBatchActiveChanged = null,
        Action<BatchRenderRunSummary>? onBatchFinished = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _getCurrentProject = getCurrentProject ?? throw new ArgumentNullException(nameof(getCurrentProject));
        _getCompiledTimeline = getCompiledTimeline ?? throw new ArgumentNullException(nameof(getCompiledTimeline));
        _captureViewportCamera = captureViewportCamera ?? throw new ArgumentNullException(nameof(captureViewportCamera));
        _buildTemplateSettings = buildTemplateSettings ?? throw new ArgumentNullException(nameof(buildTemplateSettings));
        _reportStatus = reportStatus ?? throw new ArgumentNullException(nameof(reportStatus));
        _restoreViewportAfterRender = restoreViewportAfterRender ?? throw new ArgumentNullException(nameof(restoreViewportAfterRender));
        _onBatchActiveChanged = onBatchActiveChanged;
        _onBatchFinished = onBatchFinished;
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        Title = Loc.T("batch_queue.title");
        Size = new Vector2I(1240, 780);
        MinSize = new Vector2I(960, 580);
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
            Text = Loc.T("batch_queue.description"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        });

        // Quick-add & Queue file toolbar
        var topBar = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        topBar.AddThemeConstantOverride("separation", 6);
        root.AddChild(topBar);

        _addCurrentBtn = new Button
        {
            Text = Loc.T("batch_queue.add_current"),
            TooltipText = Loc.T("batch_queue.add_current_tooltip")
        };
        _addCurrentBtn.Pressed += OnAddCurrentScenePressed;
        topBar.AddChild(_addCurrentBtn);

        _addShotsBtn = new Button
        {
            Text = Loc.T("batch_queue.add_shots"),
            TooltipText = Loc.T("batch_queue.add_shots_tooltip")
        };
        _addShotsBtn.Pressed += OnAddAllShotsPressed;
        topBar.AddChild(_addShotsBtn);

        _addLookbooksBtn = new Button
        {
            Text = Loc.T("batch_queue.add_lookbooks"),
            TooltipText = Loc.T("batch_queue.add_lookbooks_tooltip")
        };
        _addLookbooksBtn.Pressed += OnAddLookbookVariantsPressed;
        topBar.AddChild(_addLookbooksBtn);

        _addAnglesBtn = new Button
        {
            Text = Loc.T("batch_queue.add_angles"),
            TooltipText = Loc.T("batch_queue.add_angles_tooltip")
        };
        _addAnglesBtn.Pressed += OnAddCameraAnglesPressed;
        topBar.AddChild(_addAnglesBtn);

        _addProjectsBtn = new Button
        {
            Text = Loc.T("batch_queue.add_projects"),
            TooltipText = Loc.T("batch_queue.add_projects_tooltip")
        };
        _addProjectsBtn.Pressed += OnAddProjectsPressed;
        topBar.AddChild(_addProjectsBtn);

        topBar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _loadQueueBtn = new Button { Text = Loc.T("batch_queue.load_queue") };
        _loadQueueBtn.Pressed += OnLoadQueuePressed;
        topBar.AddChild(_loadQueueBtn);

        _saveQueueBtn = new Button { Text = Loc.T("batch_queue.save_queue") };
        _saveQueueBtn.Pressed += OnSaveQueuePressed;
        topBar.AddChild(_saveQueueBtn);

        // Main Split: Left Queue Table | Right Selected Job Inspector
        var split = new HSplitContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SplitOffsets = [640]
        };
        root.AddChild(split);

        // Left: Queue list + controls
        var leftCol = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        leftCol.AddThemeConstantOverride("separation", 6);
        split.AddChild(leftCol);

        _queueTree = new Tree
        {
            Columns = 5,
            ColumnTitlesVisible = true,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _queueTree.SetColumnTitle(0, Loc.T("batch_queue.col_on"));
        _queueTree.SetColumnTitle(1, Loc.T("batch_queue.col_job"));
        _queueTree.SetColumnTitle(2, Loc.T("batch_queue.col_engine"));
        _queueTree.SetColumnTitle(3, Loc.T("batch_queue.col_output"));
        _queueTree.SetColumnTitle(4, Loc.T("batch_queue.col_status"));
        _queueTree.SetColumnCustomMinimumWidth(0, 38);
        _queueTree.SetColumnExpand(0, false);
        _queueTree.SetColumnCustomMinimumWidth(1, 180);
        _queueTree.SetColumnCustomMinimumWidth(2, 82);
        _queueTree.SetColumnExpand(2, false);
        _queueTree.SetColumnCustomMinimumWidth(3, 180);
        _queueTree.SetColumnCustomMinimumWidth(4, 130);
        _queueTree.ItemSelected += OnQueueItemSelected;
        _queueTree.ItemEdited += OnQueueItemEdited;
        leftCol.AddChild(_queueTree);

        var listActions = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        listActions.AddThemeConstantOverride("separation", 6);
        leftCol.AddChild(listActions);

        _moveUpBtn = new Button { Text = "↑", TooltipText = Loc.T("batch_queue.move_up_tooltip") };
        _moveUpBtn.Pressed += () => MoveSelectedJob(-1);
        listActions.AddChild(_moveUpBtn);

        _moveDownBtn = new Button { Text = "↓", TooltipText = Loc.T("batch_queue.move_down_tooltip") };
        _moveDownBtn.Pressed += () => MoveSelectedJob(1);
        listActions.AddChild(_moveDownBtn);

        _dupBtn = new Button { Text = Loc.T("batch_queue.duplicate") };
        _dupBtn.Pressed += DuplicateSelectedJob;
        listActions.AddChild(_dupBtn);

        _removeBtn = new Button { Text = Loc.T("batch_queue.remove") };
        _removeBtn.Pressed += RemoveSelectedJob;
        listActions.AddChild(_removeBtn);

        listActions.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _resetStatusBtn = new Button { Text = Loc.T("batch_queue.reset_status") };
        _resetStatusBtn.Pressed += ResetAllStatuses;
        listActions.AddChild(_resetStatusBtn);

        _clearDoneBtn = new Button { Text = Loc.T("batch_queue.clear_completed") };
        _clearDoneBtn.Pressed += ClearCompletedJobs;
        listActions.AddChild(_clearDoneBtn);

        // Right: Selected Job Inspector
        var inspectorScroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(330, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        split.AddChild(inspectorScroll);

        var inspectorRoot = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        inspectorRoot.AddThemeConstantOverride("separation", 6);
        inspectorScroll.AddChild(inspectorRoot);

        inspectorRoot.AddChild(new Label
        {
            Text = Loc.T("batch_queue.inspector_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _inspectorEmptyLabel = new Label
        {
            Text = Loc.T("batch_queue.inspector_empty"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        inspectorRoot.AddChild(_inspectorEmptyLabel);

        _inspectorBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = false };
        _inspectorBox.AddThemeConstantOverride("separation", 6);
        inspectorRoot.AddChild(_inspectorBox);

        _jobNameEdit = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobNameEdit.TextChanged += _ => ApplyInspectorToSelectedJob();
        _inspectorBox.AddChild(MakeRow(Loc.T("batch_queue.field_name"), _jobNameEdit));

        _jobEnabledCheck = new CheckBox { Text = Loc.T("batch_queue.field_enabled_check") };
        _jobEnabledCheck.Toggled += _ => ApplyInspectorToSelectedJob();
        _inspectorBox.AddChild(_jobEnabledCheck);

        _jobSourceLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _inspectorBox.AddChild(MakeRow(Loc.T("batch_queue.field_source"), _jobSourceLabel));

        _jobEngineOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobEngineOption.AddItem(Loc.T("export.engine_godot"), (int)RenderEngineKind.GodotRealTime);
        _jobEngineOption.AddItem(Loc.T("export.engine_cycles"), (int)RenderEngineKind.BlenderCycles);
        _jobEngineOption.ItemSelected += _ =>
        {
            ApplyInspectorToSelectedJob();
            UpdateCyclesBoxVisibility();
        };
        _inspectorBox.AddChild(MakeRow(Loc.T("export.engine_label"), _jobEngineOption));

        _jobFormatOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobFormatOption.AddItem(Loc.T("export.format_mp4_h264"), 0);
        _jobFormatOption.AddItem(Loc.T("export.format_mp4_h265"), 1);
        _jobFormatOption.AddItem(Loc.T("export.format_webm_vp9"), 2);
        _jobFormatOption.AddItem(Loc.T("export.format_mkv_h264"), 3);
        _jobFormatOption.AddItem(Loc.T("export.format_png"), 4);
        _jobFormatOption.AddItem(Loc.T("export.format_exr"), 5);
        _jobFormatOption.ItemSelected += _ =>
        {
            SyncJobOutputExtension();
            ApplyInspectorToSelectedJob();
        };
        _inspectorBox.AddChild(MakeRow(Loc.T("export.format_label"), _jobFormatOption));

        var dimsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobWidthSpin = new SpinBox { MinValue = 64, MaxValue = 7680, Step = 2, Value = 1280, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobHeightSpin = new SpinBox { MinValue = 64, MaxValue = 4320, Step = 2, Value = 720, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobWidthSpin.ValueChanged += _ => ApplyInspectorToSelectedJob();
        _jobHeightSpin.ValueChanged += _ => ApplyInspectorToSelectedJob();
        dimsRow.AddChild(_jobWidthSpin);
        dimsRow.AddChild(new Label { Text = " x " });
        dimsRow.AddChild(_jobHeightSpin);
        _inspectorBox.AddChild(MakeRow(Loc.T("export.size_label"), dimsRow));

        var fpsCrfRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobFpsSpin = new SpinBox { MinValue = 1, MaxValue = 240, Step = 1, Value = 30, Format = "%s fps", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobCrfSpin = new SpinBox { MinValue = 0, MaxValue = 51, Step = 1, Value = 18, Format = "CRF %s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobFpsSpin.ValueChanged += _ => ApplyInspectorToSelectedJob();
        _jobCrfSpin.ValueChanged += _ => ApplyInspectorToSelectedJob();
        fpsCrfRow.AddChild(_jobFpsSpin);
        fpsCrfRow.AddChild(_jobCrfSpin);
        _inspectorBox.AddChild(MakeRow(Loc.T("batch_queue.field_fps_crf"), fpsCrfRow));

        var rangeRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobStartSpin = new SpinBox { MinValue = 0, MaxValue = 3600, Step = 0.05, Format = "%s s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobEndSpin = new SpinBox { MinValue = 0, MaxValue = 3600, Step = 0.05, Format = "%s s", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobFullRangeBtn = new Button { Text = Loc.T("batch_queue.full_range_btn"), TooltipText = Loc.T("batch_queue.full_range_tooltip") };
        _jobStartSpin.ValueChanged += _ => ApplyInspectorToSelectedJob();
        _jobEndSpin.ValueChanged += _ => ApplyInspectorToSelectedJob();
        _jobFullRangeBtn.Pressed += OnSetFullRangePressed;
        rangeRow.AddChild(_jobStartSpin);
        rangeRow.AddChild(new Label { Text = "–" });
        rangeRow.AddChild(_jobEndSpin);
        rangeRow.AddChild(_jobFullRangeBtn);
        _inspectorBox.AddChild(MakeRow(Loc.T("batch_queue.field_range"), rangeRow));

        var camRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobCameraOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true };
        _jobCameraOption.ItemSelected += _ => ApplyInspectorToSelectedJob();
        _jobCaptureViewportCamBtn = new Button
        {
            Text = Loc.T("batch_queue.capture_cam_btn"),
            TooltipText = Loc.T("batch_queue.capture_cam_tooltip")
        };
        _jobCaptureViewportCamBtn.Pressed += OnCaptureViewportCameraForJob;
        camRow.AddChild(_jobCameraOption);
        camRow.AddChild(_jobCaptureViewportCamBtn);
        _inspectorBox.AddChild(MakeRow(Loc.T("batch_queue.field_camera"), camRow));

        _jobLookbookOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobLookbookOption.AddItem(Loc.T("export.lookbook_default"), 0);
        foreach (var preset in LookbookPresetCatalog.AllPresets)
            _jobLookbookOption.AddItem(preset.DisplayName, (int)preset.Id + 1);
        _jobLookbookOption.ItemSelected += _ => ApplyInspectorToSelectedJob();
        _inspectorBox.AddChild(MakeRow(Loc.T("export.lookbook_label"), _jobLookbookOption));

        // Contextual Cycles settings
        _jobCyclesBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = false };
        _jobCyclesBox.AddThemeConstantOverride("separation", 6);
        _inspectorBox.AddChild(_jobCyclesBox);

        _jobCyclesSamplesSpin = new SpinBox { MinValue = 4, MaxValue = 4096, Step = 8, Value = 128, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobCyclesSamplesSpin.ValueChanged += _ => ApplyInspectorToSelectedJob();

        _jobCyclesPresetOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobCyclesPresetOption.AddItem(Loc.T("export.cycles_preset_draft"), (int)CyclesQualityPreset.DraftPreview);
        _jobCyclesPresetOption.AddItem(Loc.T("export.cycles_preset_balanced"), (int)CyclesQualityPreset.Balanced);
        _jobCyclesPresetOption.AddItem(Loc.T("export.cycles_preset_cinematic"), (int)CyclesQualityPreset.Cinematic);
        _jobCyclesPresetOption.ItemSelected += _ =>
        {
            if (_suppressInspectorEvents)
                return;
            var preset = (CyclesQualityPreset)_jobCyclesPresetOption.GetSelectedId();
            var baseCycles = CyclesRenderSettings.FromPreset(preset);
            _suppressInspectorEvents = true;
            _jobCyclesSamplesSpin.Value = baseCycles.Samples;
            _suppressInspectorEvents = false;
            ApplyInspectorToSelectedJob();
        };
        _jobCyclesBox.AddChild(MakeRow(Loc.T("export.cycles_preset_label"), _jobCyclesPresetOption));
        _jobCyclesBox.AddChild(MakeRow(Loc.T("export.cycles_samples_label"), _jobCyclesSamplesSpin));

        var outRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobOutputEdit = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _jobOutputEdit.TextChanged += _ => ApplyInspectorToSelectedJob();
        _jobBrowseOutputBtn = new Button { Text = "..." };
        _jobBrowseOutputBtn.Pressed += OnBrowseJobOutputPressed;
        outRow.AddChild(_jobOutputEdit);
        outRow.AddChild(_jobBrowseOutputBtn);
        _inspectorBox.AddChild(MakeRow(Loc.T("export.output_label"), outRow));

        // Footer: progress & start/cancel
        root.AddChild(new HSeparator());

        var progGrid = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        progGrid.AddThemeConstantOverride("h_separation", 8);
        progGrid.AddThemeConstantOverride("v_separation", 4);
        root.AddChild(progGrid);

        progGrid.AddChild(new Label { Text = Loc.T("batch_queue.overall_progress") });
        _overallProgressBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 0, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        progGrid.AddChild(_overallProgressBar);

        progGrid.AddChild(new Label { Text = Loc.T("batch_queue.job_progress") });
        _jobProgressBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 0, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        progGrid.AddChild(_jobProgressBar);

        _statusLabel = new Label
        {
            Text = Loc.T("batch_queue.ready"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        root.AddChild(_statusLabel);

        var footer = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        footer.AddThemeConstantOverride("separation", 8);
        root.AddChild(footer);

        _stopOnErrorCheck = new CheckBox
        {
            Text = Loc.T("batch_queue.stop_on_error"),
            ButtonPressed = false
        };
        footer.AddChild(_stopOnErrorCheck);

        footer.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _openOutFolderBtn = new Button
        {
            Text = Loc.T("batch_queue.open_output_folder"),
            Disabled = true
        };
        _openOutFolderBtn.Pressed += () =>
        {
            if (!string.IsNullOrWhiteSpace(_lastOutputDirectory) && Directory.Exists(_lastOutputDirectory))
                OS.ShellOpen(_lastOutputDirectory);
        };
        footer.AddChild(_openOutFolderBtn);

        _startBtn = new Button { Text = Loc.T("batch_queue.start_batch") };
        _startBtn.Pressed += OnStartBatchPressed;
        footer.AddChild(_startBtn);

        _cancelBtn = new Button { Text = Loc.T("batch_queue.cancel_batch"), Disabled = true };
        _cancelBtn.Pressed += () => _runCts?.Cancel();
        footer.AddChild(_cancelBtn);

        _closeBtn = new Button { Text = Loc.T("common.close") };
        _closeBtn.Pressed += OnCloseRequested;
        footer.AddChild(_closeBtn);

        UpdateActionButtonStates();
    }

    public void ApplyAppSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _defaultExportDirectory = settings.DefaultExportDirectory;
        _useNativeFileDialogs = settings.UseNativeFileDialogs;
    }

    public void OpenDialog()
    {
        RefreshCameraDropdownOptions();
        RebuildQueueTree();
        RefreshInspectorFromSelection();
        UpdateActionButtonStates();
        PopupCentered();
    }

    public void AddJobAndOpen(BatchRenderJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        var used = new HashSet<string>(_jobs.Select(j => j.Settings.OutputPath), StringComparer.OrdinalIgnoreCase);
        var uniqueOut = BatchRenderQueuePlanner.ResolveUniqueOutputPath(job.Settings.OutputPath, used);
        _jobs.Add(job with { Settings = job.Settings with { OutputPath = uniqueOut } });
        _selectedIndex = _jobs.Count - 1;
        OpenDialog();
        SetStatusMessage(Loc.Format("batch_queue.added_single_job", job.Name), isError: false);
    }

    private string ResolveOutputDirectory()
    {
        if (!string.IsNullOrWhiteSpace(_defaultExportDirectory))
            return _defaultExportDirectory;

        var docs = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrWhiteSpace(docs))
            docs = System.Environment.GetFolderPath(System.Environment.SpecialFolder.Personal);
        return string.IsNullOrWhiteSpace(docs) ? Directory.GetCurrentDirectory() : docs;
    }

    private void OnAddCurrentScenePressed()
    {
        var proj = _getCurrentProject();
        var timeline = _getCompiledTimeline();
        var template = _buildTemplateSettings();
        var outDir = ResolveOutputDirectory();
        var prefix = BatchRenderQueuePlanner.SanitizeFileToken(proj.Name, "scene");
        var ext = BatchRenderQueuePlanner.GetOutputExtension(template.OutputKind);
        var used = new HashSet<string>(_jobs.Select(j => j.Settings.OutputPath), StringComparer.OrdinalIgnoreCase);
        var outPath = BatchRenderQueuePlanner.ResolveUniqueOutputPath(Path.Combine(outDir, $"{prefix}{ext}"), used);

        var job = new BatchRenderJob
        {
            JobId = $"job_{Guid.NewGuid():N}"[..16],
            Name = string.IsNullOrWhiteSpace(proj.Name) ? "Current Scene" : proj.Name,
            Enabled = true,
            SourceKind = BatchRenderJobSourceKind.CurrentProject,
            Settings = template with
            {
                OutputPath = outPath,
                StartTimeSeconds = 0f,
                EndTimeSeconds = timeline is { TotalDuration: > 0f } ? MathF.Round(timeline.TotalDuration, 2) : template.EndTimeSeconds
            }
        };

        _jobs.Add(job);
        _selectedIndex = _jobs.Count - 1;
        RebuildQueueTree();
        RefreshInspectorFromSelection();
        SetStatusMessage(Loc.Format("batch_queue.added_single_job", job.Name), isError: false);
    }

    private void OnAddAllShotsPressed()
    {
        var proj = _getCurrentProject();
        var template = _buildTemplateSettings();
        var existingPaths = _jobs.Select(j => j.Settings.OutputPath);
        var shotJobs = BatchRenderQueuePlanner.BuildShotJobs(proj, template, ResolveOutputDirectory(), proj.Name, existingPaths);
        if (shotJobs.Count == 0)
        {
            SetStatusMessage(Loc.T("batch_queue.no_shots_found"), isError: true);
            return;
        }

        _jobs.AddRange(shotJobs);
        _selectedIndex = _jobs.Count - 1;
        RebuildQueueTree();
        RefreshInspectorFromSelection();
        SetStatusMessage(Loc.Format("batch_queue.added_shots_status", shotJobs.Count), isError: false);
    }

    private void OnAddLookbookVariantsPressed()
    {
        var proj = _getCurrentProject();
        var timeline = _getCompiledTimeline();
        var template = _buildTemplateSettings();
        if (timeline is { TotalDuration: > 0f } && !template.EndTimeSeconds.HasValue)
            template = template with { EndTimeSeconds = MathF.Round(timeline.TotalDuration, 2) };

        var existingPaths = _jobs.Select(j => j.Settings.OutputPath);
        var jobs = BatchRenderQueuePlanner.BuildLookbookVariantJobs(template, ResolveOutputDirectory(), proj.Name, existingOutputPaths: existingPaths);
        _jobs.AddRange(jobs);
        _selectedIndex = _jobs.Count - 1;
        RebuildQueueTree();
        RefreshInspectorFromSelection();
        SetStatusMessage(Loc.Format("batch_queue.added_lookbooks_status", jobs.Count), isError: false);
    }

    private void OnAddCameraAnglesPressed()
    {
        var proj = _getCurrentProject();
        var timeline = _getCompiledTimeline();
        var template = _buildTemplateSettings();
        if (timeline is { TotalDuration: > 0f } && !template.EndTimeSeconds.HasValue)
            template = template with { EndTimeSeconds = MathF.Round(timeline.TotalDuration, 2) };

        var existingPaths = _jobs.Select(j => j.Settings.OutputPath);
        var firstCharId = proj.CharacterTracks.FirstOrDefault()?.TrackId;
        var jobs = BatchRenderQueuePlanner.BuildCameraAngleVariantJobs(
            template,
            ResolveOutputDirectory(),
            proj.Name,
            targetCharacterTrackId: firstCharId,
            existingOutputPaths: existingPaths);

        _jobs.AddRange(jobs);
        _selectedIndex = _jobs.Count - 1;
        RebuildQueueTree();
        RefreshInspectorFromSelection();
        SetStatusMessage(Loc.Format("batch_queue.added_angles_status", jobs.Count), isError: false);
    }

    private void OnAddProjectsPressed()
    {
        OpenFileDialog(
            FileDialog.FileModeEnum.OpenFiles,
            Loc.T("batch_queue.pick_projects_title"),
            ["*.mrender ; Modular Render Projects (.mrender)"],
            onMultiSelected: paths =>
            {
                if (paths.Length == 0)
                    return;

                var template = _buildTemplateSettings();
                var existingPaths = _jobs.Select(j => j.Settings.OutputPath);
                var jobs = BatchRenderQueuePlanner.BuildProjectFileJobs(paths, template, ResolveOutputDirectory(), existingPaths);
                _jobs.AddRange(jobs);
                _selectedIndex = _jobs.Count - 1;
                RebuildQueueTree();
                RefreshInspectorFromSelection();
                SetStatusMessage(Loc.Format("batch_queue.added_projects_status", jobs.Count), isError: false);
            });
    }

    private void OnSaveQueuePressed()
    {
        if (_jobs.Count == 0)
        {
            SetStatusMessage(Loc.T("batch_queue.queue_empty_error"), isError: true);
            return;
        }

        OpenFileDialog(
            FileDialog.FileModeEnum.SaveFile,
            Loc.T("batch_queue.save_queue_title"),
            ["*.mrbatch.json ; Modular Render Batch Queue (.mrbatch.json)"],
            suggestedFileName: "render_queue.mrbatch.json",
            onSingleSelected: path =>
            {
                try
                {
                    if (!path.EndsWith(BatchRenderQueueDocument.FileExtension, StringComparison.OrdinalIgnoreCase))
                        path += BatchRenderQueueDocument.FileExtension;

                    var doc = new BatchRenderQueueDocument
                    {
                        QueueName = Path.GetFileNameWithoutExtension(path),
                        StopOnError = _stopOnErrorCheck.ButtonPressed,
                        Jobs = _jobs.ToArray()
                    };
                    doc.SaveToFile(path);
                    SetStatusMessage(Loc.Format("batch_queue.saved_queue_status", _jobs.Count, Path.GetFileName(path)), isError: false);
                }
                catch (Exception ex)
                {
                    SetStatusMessage(Loc.Format("batch_queue.save_queue_failed", ex.Message), isError: true);
                }
            });
    }

    private void OnLoadQueuePressed()
    {
        OpenFileDialog(
            FileDialog.FileModeEnum.OpenFile,
            Loc.T("batch_queue.load_queue_title"),
            ["*.mrbatch.json, *.json ; Modular Render Batch Queue (.mrbatch.json)"],
            onSingleSelected: path =>
            {
                try
                {
                    var doc = BatchRenderQueueDocument.LoadFromFile(path);
                    _jobs.Clear();
                    _jobs.AddRange(doc.Jobs);
                    _stopOnErrorCheck.ButtonPressed = doc.StopOnError;
                    _selectedIndex = _jobs.Count > 0 ? 0 : -1;
                    RebuildQueueTree();
                    RefreshInspectorFromSelection();
                    SetStatusMessage(Loc.Format("batch_queue.loaded_queue_status", _jobs.Count, Path.GetFileName(path)), isError: false);
                }
                catch (Exception ex)
                {
                    SetStatusMessage(Loc.Format("batch_queue.load_queue_failed", ex.Message), isError: true);
                }
            });
    }

    private void RebuildQueueTree()
    {
        _suppressTreeEvents = true;
        try
        {
            _queueTree.Clear();
            var treeRoot = _queueTree.CreateItem();
            var palette = WorkspaceThemeManager.CurrentPalette;

            for (var i = 0; i < _jobs.Count; i++)
            {
                var job = _jobs[i];
                var item = _queueTree.CreateItem(treeRoot);
                item.SetMetadata(0, i);

                item.SetCellMode(0, TreeItem.TreeCellMode.Check);
                item.SetChecked(0, job.Enabled);
                item.SetEditable(0, _runCts is null);

                item.SetText(1, job.Name);
                item.SetText(2, job.Settings.RenderEngine == RenderEngineKind.BlenderCycles ? "Cycles" : "Godot");
                item.SetText(3, Path.GetFileName(job.Settings.OutputPath));
                item.SetTooltipText(3, job.Settings.OutputPath);

                var statusText = FormatJobStatus(job);
                item.SetText(4, statusText);
                if (!string.IsNullOrWhiteSpace(job.StatusDetail))
                    item.SetTooltipText(4, job.StatusDetail);

                var statusColor = job.Status switch
                {
                    BatchRenderJobStatus.Succeeded => palette.SeveritySuccess,
                    BatchRenderJobStatus.Running => palette.AccentPrimary,
                    BatchRenderJobStatus.Failed => palette.SeverityError,
                    BatchRenderJobStatus.Cancelled => palette.SeverityWarning,
                    BatchRenderJobStatus.Skipped => palette.TextMuted,
                    _ => palette.TextSecondary
                };
                item.SetCustomColor(4, statusColor);

                if (i == _selectedIndex)
                    item.Select(1);
            }
        }
        finally
        {
            _suppressTreeEvents = false;
        }

        UpdateActionButtonStates();
    }

    private void UpdateSingleTreeRow(int index, BatchRenderJob job)
    {
        if (index < 0 || index >= _jobs.Count)
            return;

        _jobs[index] = job;
        var treeRoot = _queueTree.GetRoot();
        if (treeRoot is null)
            return;

        var child = treeRoot.GetFirstChild();
        var cursor = 0;
        while (child is not null)
        {
            if (cursor == index)
            {
                var palette = WorkspaceThemeManager.CurrentPalette;
                child.SetText(4, FormatJobStatus(job));
                if (!string.IsNullOrWhiteSpace(job.StatusDetail))
                    child.SetTooltipText(4, job.StatusDetail);
                var col = job.Status switch
                {
                    BatchRenderJobStatus.Succeeded => palette.SeveritySuccess,
                    BatchRenderJobStatus.Running => palette.AccentPrimary,
                    BatchRenderJobStatus.Failed => palette.SeverityError,
                    BatchRenderJobStatus.Cancelled => palette.SeverityWarning,
                    BatchRenderJobStatus.Skipped => palette.TextMuted,
                    _ => palette.TextSecondary
                };
                child.SetCustomColor(4, col);
                return;
            }

            child = child.GetNext();
            cursor++;
        }
    }

    private static string FormatJobStatus(BatchRenderJob job) => job.Status switch
    {
        BatchRenderJobStatus.Pending => Loc.T("batch_queue.status_pending"),
        BatchRenderJobStatus.Running => Loc.Format("batch_queue.status_running", $"{job.ProgressPercent:0}"),
        BatchRenderJobStatus.Succeeded => Loc.Format("batch_queue.status_done", $"{job.ElapsedSeconds:0.1}"),
        BatchRenderJobStatus.Failed => Loc.T("batch_queue.status_failed"),
        BatchRenderJobStatus.Cancelled => Loc.T("batch_queue.status_cancelled"),
        BatchRenderJobStatus.Skipped => Loc.T("batch_queue.status_skipped"),
        _ => job.Status.ToString()
    };

    private void OnQueueItemSelected()
    {
        if (_suppressTreeEvents)
            return;

        var selected = _queueTree.GetSelected();
        _selectedIndex = selected is not null ? selected.GetMetadata(0).AsInt32() : -1;
        RefreshInspectorFromSelection();
        UpdateActionButtonStates();
    }

    private void OnQueueItemEdited()
    {
        if (_suppressTreeEvents || _runCts is not null)
            return;

        var edited = _queueTree.GetEdited();
        if (edited is null)
            return;

        var idx = edited.GetMetadata(0).AsInt32();
        if (idx < 0 || idx >= _jobs.Count)
            return;

        _jobs[idx] = _jobs[idx] with { Enabled = edited.IsChecked(0) };
        if (idx == _selectedIndex)
            RefreshInspectorFromSelection();
        UpdateActionButtonStates();
    }

    private void MoveSelectedJob(int delta)
    {
        var target = _selectedIndex + delta;
        if (_selectedIndex < 0 || _selectedIndex >= _jobs.Count || target < 0 || target >= _jobs.Count)
            return;

        (_jobs[_selectedIndex], _jobs[target]) = (_jobs[target], _jobs[_selectedIndex]);
        _selectedIndex = target;
        RebuildQueueTree();
    }

    private void DuplicateSelectedJob()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _jobs.Count)
            return;

        var src = _jobs[_selectedIndex];
        var used = new HashSet<string>(_jobs.Select(j => j.Settings.OutputPath), StringComparer.OrdinalIgnoreCase);
        var uniqueOut = BatchRenderQueuePlanner.ResolveUniqueOutputPath(src.Settings.OutputPath, used);
        var copy = src with
        {
            JobId = $"job_{Guid.NewGuid():N}"[..16],
            Name = $"{src.Name} (Copy)",
            Status = BatchRenderJobStatus.Pending,
            ProgressPercent = 0.0,
            FramesRendered = 0,
            ElapsedSeconds = 0.0,
            StatusDetail = null,
            Settings = src.Settings with { OutputPath = uniqueOut }
        };

        _jobs.Insert(_selectedIndex + 1, copy);
        _selectedIndex++;
        RebuildQueueTree();
        RefreshInspectorFromSelection();
    }

    private void RemoveSelectedJob()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _jobs.Count)
            return;

        _jobs.RemoveAt(_selectedIndex);
        if (_selectedIndex >= _jobs.Count)
            _selectedIndex = _jobs.Count - 1;
        RebuildQueueTree();
        RefreshInspectorFromSelection();
    }

    private void ResetAllStatuses()
    {
        for (var i = 0; i < _jobs.Count; i++)
        {
            _jobs[i] = _jobs[i] with
            {
                Status = BatchRenderJobStatus.Pending,
                ProgressPercent = 0.0,
                FramesRendered = 0,
                ElapsedSeconds = 0.0,
                StatusDetail = null
            };
        }

        _overallProgressBar.Value = 0;
        _jobProgressBar.Value = 0;
        RebuildQueueTree();
    }

    private void ClearCompletedJobs()
    {
        _jobs.RemoveAll(j => j.Status == BatchRenderJobStatus.Succeeded);
        if (_selectedIndex >= _jobs.Count)
            _selectedIndex = _jobs.Count - 1;
        RebuildQueueTree();
        RefreshInspectorFromSelection();
    }

    private void RefreshCameraDropdownOptions()
    {
        _jobCameraOption.Clear();
        _cameraDropdownValues.Clear();

        _jobCameraOption.AddItem(Loc.T("batch_queue.cam_timeline_default"));
        _cameraDropdownValues.Add(null);

        var proj = _getCurrentProject();
        foreach (var shot in proj.CameraTrack.Shots.OrderBy(s => s.StartTime))
        {
            _jobCameraOption.AddItem(Loc.Format("batch_queue.cam_shot_item", shot.EffectiveLabel, $"{shot.StartTime:0.0}", $"{shot.EndTime:0.0}"));
            _cameraDropdownValues.Add(new CameraRenderOverride { ShotId = shot.ShotId });
        }

        var firstChar = proj.CharacterTracks.FirstOrDefault()?.TrackId;
        DirectorShotPreset[] presets =
        [
            DirectorShotPreset.EstablishingWide,
            DirectorShotPreset.MediumTracking,
            DirectorShotPreset.OverTheShoulder,
            DirectorShotPreset.CloseUpPortrait,
            DirectorShotPreset.HeroOrbit
        ];
        foreach (var preset in presets)
        {
            _jobCameraOption.AddItem(Loc.Format("batch_queue.cam_preset_item", CameraShot.GetPresetDisplayName(preset)));
            _cameraDropdownValues.Add(new CameraRenderOverride
            {
                DirectorPreset = preset,
                TargetCharacterTrackId = firstChar
            });
        }
    }

    private void RefreshInspectorFromSelection()
    {
        var hasSelection = _selectedIndex >= 0 && _selectedIndex < _jobs.Count;
        _inspectorEmptyLabel.Visible = !hasSelection;
        _inspectorBox.Visible = hasSelection;
        if (!hasSelection)
            return;

        _suppressInspectorEvents = true;
        try
        {
            var job = _jobs[_selectedIndex];
            var s = job.Settings;

            _jobNameEdit.Text = job.Name;
            _jobEnabledCheck.ButtonPressed = job.Enabled;
            _jobSourceLabel.Text = job.SourceKind == BatchRenderJobSourceKind.ProjectFile
                ? (job.ProjectArchivePath ?? string.Empty)
                : Loc.T("batch_queue.source_current_scene");

            var engIdx = _jobEngineOption.GetItemIndex((int)s.RenderEngine);
            _jobEngineOption.Selected = engIdx >= 0 ? engIdx : 0;

            _jobFormatOption.Selected = FormatIndexFromSettings(s);
            _jobWidthSpin.Value = s.Width;
            _jobHeightSpin.Value = s.Height;
            _jobFpsSpin.Value = s.FramesPerSecond;
            _jobCrfSpin.Value = s.Crf;
            _jobStartSpin.Value = s.StartTimeSeconds;
            _jobEndSpin.Value = s.EndTimeSeconds ?? (_getCompiledTimeline()?.TotalDuration ?? 0f);

            RefreshCameraDropdownOptions();
            SelectCameraOverrideInDropdown(s.CameraOverride);

            _jobLookbookOption.Selected = s.LookbookOverride is LookbookPresetId lb
                ? Math.Max(0, _jobLookbookOption.GetItemIndex((int)lb + 1))
                : 0;

            var cycles = s.CyclesSettings ?? new CyclesRenderSettings();
            var cpIdx = _jobCyclesPresetOption.GetItemIndex((int)(cycles.QualityPreset == CyclesQualityPreset.Custom ? CyclesQualityPreset.Balanced : cycles.QualityPreset));
            _jobCyclesPresetOption.Selected = cpIdx >= 0 ? cpIdx : 1;
            _jobCyclesSamplesSpin.Value = cycles.Samples;
            UpdateCyclesBoxVisibility();

            _jobOutputEdit.Text = s.OutputPath;
        }
        finally
        {
            _suppressInspectorEvents = false;
        }
    }

    private void SelectCameraOverrideInDropdown(CameraRenderOverride? ov)
    {
        if (ov is null || !ov.HasOverride)
        {
            _jobCameraOption.Selected = 0;
            return;
        }

        if (ov.FixedPosition.HasValue && ov.FixedTarget.HasValue)
        {
            var label = Loc.Format("batch_queue.cam_captured_item", $"{ov.FixedPosition.Value.X:0.0}", $"{ov.FixedPosition.Value.Y:0.0}", $"{ov.FixedPosition.Value.Z:0.0}");
            _jobCameraOption.AddItem(label);
            _cameraDropdownValues.Add(ov);
            _jobCameraOption.Selected = _cameraDropdownValues.Count - 1;
            return;
        }

        for (var i = 1; i < _cameraDropdownValues.Count; i++)
        {
            var cand = _cameraDropdownValues[i];
            if (cand is null)
                continue;
            if (!string.IsNullOrWhiteSpace(ov.ShotId) && string.Equals(cand.ShotId, ov.ShotId, StringComparison.Ordinal))
            {
                _jobCameraOption.Selected = i;
                return;
            }
            if (ov.DirectorPreset.HasValue && cand.DirectorPreset == ov.DirectorPreset)
            {
                _jobCameraOption.Selected = i;
                return;
            }
        }

        _jobCameraOption.Selected = 0;
    }

    private void UpdateCyclesBoxVisibility()
    {
        _jobCyclesBox.Visible = (RenderEngineKind)_jobEngineOption.GetSelectedId() == RenderEngineKind.BlenderCycles;
    }

    private void ApplyInspectorToSelectedJob()
    {
        if (_suppressInspectorEvents || _selectedIndex < 0 || _selectedIndex >= _jobs.Count)
            return;

        var existing = _jobs[_selectedIndex];
        var engine = (RenderEngineKind)_jobEngineOption.GetSelectedId();
        var (outKind, codec) = SettingsFromFormatIndex(_jobFormatOption.Selected);
        var startSec = (float)_jobStartSpin.Value;
        var endVal = (float)_jobEndSpin.Value;
        float? endSec = endVal > startSec + 0.01f ? endVal : null;
        var camIdx = Math.Clamp(_jobCameraOption.Selected, 0, Math.Max(0, _cameraDropdownValues.Count - 1));
        var camOverride = _cameraDropdownValues.Count > 0 ? _cameraDropdownValues[camIdx] : null;
        LookbookPresetId? lookbook = _jobLookbookOption.Selected > 0
            ? (LookbookPresetId)(_jobLookbookOption.GetSelectedId() - 1)
            : null;

        CyclesRenderSettings? cycles = null;
        if (engine == RenderEngineKind.BlenderCycles)
        {
            var baseCycles = existing.Settings.CyclesSettings ?? CyclesRenderSettings.FromPreset((CyclesQualityPreset)_jobCyclesPresetOption.GetSelectedId());
            cycles = baseCycles with
            {
                QualityPreset = (CyclesQualityPreset)_jobCyclesPresetOption.GetSelectedId(),
                Samples = (int)Math.Round(_jobCyclesSamplesSpin.Value)
            };
        }

        var updated = existing with
        {
            Name = string.IsNullOrWhiteSpace(_jobNameEdit.Text) ? existing.Name : _jobNameEdit.Text.Trim(),
            Enabled = _jobEnabledCheck.ButtonPressed,
            Settings = existing.Settings with
            {
                RenderEngine = engine,
                OutputKind = outKind,
                VideoCodec = codec,
                Width = (int)_jobWidthSpin.Value,
                Height = (int)_jobHeightSpin.Value,
                FramesPerSecond = (int)_jobFpsSpin.Value,
                Crf = (int)_jobCrfSpin.Value,
                StartTimeSeconds = startSec,
                EndTimeSeconds = endSec,
                CameraOverride = camOverride,
                LookbookOverride = lookbook,
                CyclesSettings = cycles,
                OutputPath = _jobOutputEdit.Text.Trim()
            }
        };

        _jobs[_selectedIndex] = updated;
        RebuildQueueTree();
    }

    private void SyncJobOutputExtension()
    {
        if (_suppressInspectorEvents)
            return;

        var (kind, _) = SettingsFromFormatIndex(_jobFormatOption.Selected);
        var cur = _jobOutputEdit.Text.Trim();
        if (string.IsNullOrWhiteSpace(cur))
            return;

        var desiredExt = BatchRenderQueuePlanner.GetOutputExtension(kind);
        var updated = Path.ChangeExtension(cur, desiredExt);
        _suppressInspectorEvents = true;
        _jobOutputEdit.Text = updated;
        _suppressInspectorEvents = false;
    }

    private void OnSetFullRangePressed()
    {
        var dur = _getCompiledTimeline()?.TotalDuration ?? 0f;
        _suppressInspectorEvents = true;
        _jobStartSpin.Value = 0.0;
        _jobEndSpin.Value = dur > 0f ? MathF.Round(dur, 2) : 0.0;
        _suppressInspectorEvents = false;
        ApplyInspectorToSelectedJob();
    }

    private void OnCaptureViewportCameraForJob()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _jobs.Count)
            return;

        var (pos, target, fov) = _captureViewportCamera();
        var fixedCam = new CameraRenderOverride
        {
            FixedPosition = pos,
            FixedTarget = target,
            FixedFovDegrees = fov
        };
        var existing = _jobs[_selectedIndex];
        _jobs[_selectedIndex] = existing with
        {
            Settings = existing.Settings with { CameraOverride = fixedCam }
        };
        RefreshInspectorFromSelection();
        SetStatusMessage(Loc.T("batch_queue.captured_viewport_cam_status"), isError: false);
    }

    private void OnBrowseJobOutputPressed()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _jobs.Count)
            return;

        var (kind, _) = SettingsFromFormatIndex(_jobFormatOption.Selected);
        var ext = BatchRenderQueuePlanner.GetOutputExtension(kind);
        var filter = $"*{ext} ; Render Output (*{ext})";
        OpenFileDialog(
            FileDialog.FileModeEnum.SaveFile,
            Loc.T("batch_queue.browse_output_title"),
            [filter],
            suggestedFileName: Path.GetFileName(_jobOutputEdit.Text),
            onSingleSelected: selected =>
            {
                if (!selected.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    selected += ext;
                _jobOutputEdit.Text = selected;
                ApplyInspectorToSelectedJob();
            });
    }

    private async void OnStartBatchPressed()
    {
        if (_runCts is not null)
            return;

        var doc = new BatchRenderQueueDocument
        {
            QueueName = "Active Batch",
            StopOnError = _stopOnErrorCheck.ButtonPressed,
            Jobs = _jobs.ToArray()
        };

        var errors = doc.Validate();
        if (errors.Count > 0)
        {
            SetStatusMessage(string.Join(" | ", errors.Take(3)), isError: true);
            return;
        }

        if (!_jobs.Any(j => j.Enabled))
        {
            SetStatusMessage(Loc.T("batch_queue.no_enabled_jobs"), isError: true);
            return;
        }

        _runCts = new CancellationTokenSource();
        _onBatchActiveChanged?.Invoke(true);
        SetBusy(true);
        _overallProgressBar.Value = 0;
        _jobProgressBar.Value = 0;
        SetStatusMessage(Loc.T("batch_queue.starting"), isError: false);

        try
        {
            var summary = await _runner.RunAsync(
                _jobs,
                _stopOnErrorCheck.ButtonPressed,
                onProgress: p =>
                {
                    _overallProgressBar.Value = p.OverallPercent;
                    _jobProgressBar.Value = p.JobPercent;
                    SetStatusMessage($"[{p.ActiveEnabledOrder}/{p.TotalEnabledJobs}] {p.JobName}: {p.Message}", isError: p.JobStatus == BatchRenderJobStatus.Failed);
                },
                onJobUpdated: UpdateSingleTreeRow,
                cancellationToken: _runCts.Token);

            _lastOutputDirectory = summary.FirstOutputDirectory;
            _openOutFolderBtn.Disabled = string.IsNullOrWhiteSpace(_lastOutputDirectory) || !Directory.Exists(_lastOutputDirectory);
            _overallProgressBar.Value = summary.CancelledCount > 0 ? _overallProgressBar.Value : 100.0;

            var summaryText = Loc.Format(
                "batch_queue.finished_summary",
                summary.SucceededCount,
                summary.TotalEnabledJobs,
                summary.FailedCount,
                summary.CancelledCount + summary.SkippedCount,
                $"{summary.TotalElapsedSeconds:0.1}");

            SetStatusMessage(summaryText, isError: summary.FailedCount > 0);
            _reportStatus(summaryText, summary.FailedCount > 0);
            _onBatchFinished?.Invoke(summary);
        }
        catch (Exception ex)
        {
            SetStatusMessage(ex.Message, isError: true);
            _reportStatus(ex.Message, true);
        }
        finally
        {
            _runCts?.Dispose();
            _runCts = null;
            SetBusy(false);
            _onBatchActiveChanged?.Invoke(false);
            _restoreViewportAfterRender();
            RebuildQueueTree();
        }
    }

    public override void _ExitTree()
    {
        if (_runCts is not null)
        {
            try { _runCts.Cancel(); } catch (ObjectDisposedException) { }
            _runCts.Dispose();
            _runCts = null;
        }
    }

    private void SetBusy(bool busy)
    {
        _addCurrentBtn.Disabled = busy;
        _addShotsBtn.Disabled = busy;
        _addLookbooksBtn.Disabled = busy;
        _addAnglesBtn.Disabled = busy;
        _addProjectsBtn.Disabled = busy;
        _loadQueueBtn.Disabled = busy;
        _saveQueueBtn.Disabled = busy;
        _moveUpBtn.Disabled = busy;
        _moveDownBtn.Disabled = busy;
        _dupBtn.Disabled = busy;
        _removeBtn.Disabled = busy;
        _clearDoneBtn.Disabled = busy;
        _resetStatusBtn.Disabled = busy;
        _stopOnErrorCheck.Disabled = busy;
        _startBtn.Disabled = busy;
        _cancelBtn.Disabled = !busy;
        _closeBtn.Disabled = busy;

        _jobNameEdit.Editable = !busy;
        _jobEnabledCheck.Disabled = busy;
        _jobEngineOption.Disabled = busy;
        _jobFormatOption.Disabled = busy;
        _jobWidthSpin.Editable = !busy;
        _jobHeightSpin.Editable = !busy;
        _jobFpsSpin.Editable = !busy;
        _jobCrfSpin.Editable = !busy;
        _jobStartSpin.Editable = !busy;
        _jobEndSpin.Editable = !busy;
        _jobFullRangeBtn.Disabled = busy;
        _jobCameraOption.Disabled = busy;
        _jobCaptureViewportCamBtn.Disabled = busy;
        _jobLookbookOption.Disabled = busy;
        _jobCyclesPresetOption.Disabled = busy;
        _jobCyclesSamplesSpin.Editable = !busy;
        _jobOutputEdit.Editable = !busy;
        _jobBrowseOutputBtn.Disabled = busy;

        if (!busy)
            UpdateActionButtonStates();
    }

    private void UpdateActionButtonStates()
    {
        if (_runCts is not null)
            return;

        var hasSel = _selectedIndex >= 0 && _selectedIndex < _jobs.Count;
        _moveUpBtn.Disabled = !hasSel || _selectedIndex <= 0;
        _moveDownBtn.Disabled = !hasSel || _selectedIndex >= _jobs.Count - 1;
        _dupBtn.Disabled = !hasSel;
        _removeBtn.Disabled = !hasSel;
        _clearDoneBtn.Disabled = !_jobs.Any(j => j.Status == BatchRenderJobStatus.Succeeded);
        _resetStatusBtn.Disabled = _jobs.Count == 0;
        _startBtn.Disabled = !_jobs.Any(j => j.Enabled);
        _saveQueueBtn.Disabled = _jobs.Count == 0;
    }

    private void OnCloseRequested()
    {
        if (_runCts is not null)
        {
            _runCts.Cancel();
            return;
        }

        Hide();
    }

    private void SetStatusMessage(string message, bool isError)
    {
        _statusLabel.Text = message;
        var palette = WorkspaceThemeManager.CurrentPalette;
        WorkspaceThemeManager.SetLabelColor(_statusLabel, isError ? palette.SeverityError : palette.TextSecondary);
    }

    private void OpenFileDialog(
        FileDialog.FileModeEnum mode,
        string title,
        string[] filters,
        string? suggestedFileName = null,
        Action<string>? onSingleSelected = null,
        Action<string[]>? onMultiSelected = null)
    {
        if (_activeFileDialog is not null)
        {
            _activeFileDialog.QueueFree();
            _activeFileDialog = null;
        }

        var dialog = new FileDialog
        {
            Title = title,
            FileMode = mode,
            Access = FileDialog.AccessEnum.Filesystem,
            Filters = filters,
            UseNativeDialog = !_isHeadless && _useNativeFileDialogs,
            Exclusive = true,
            Transient = true,
            Size = new Vector2I(760, 480)
        };

        var dir = ResolveOutputDirectory();
        if (Directory.Exists(dir))
            dialog.CurrentDir = dir;
        if (!string.IsNullOrWhiteSpace(suggestedFileName))
            dialog.CurrentFile = suggestedFileName;

        dialog.FileSelected += path =>
        {
            dialog.QueueFree();
            if (ReferenceEquals(_activeFileDialog, dialog))
                _activeFileDialog = null;
            onSingleSelected?.Invoke(path);
        };
        dialog.FilesSelected += paths =>
        {
            dialog.QueueFree();
            if (ReferenceEquals(_activeFileDialog, dialog))
                _activeFileDialog = null;
            onMultiSelected?.Invoke(paths);
        };
        dialog.Canceled += () =>
        {
            dialog.QueueFree();
            if (ReferenceEquals(_activeFileDialog, dialog))
                _activeFileDialog = null;
        };

        _activeFileDialog = dialog;
        AddChild(dialog);
        dialog.PopupCentered();
    }

    private static HBoxContainer MakeRow(string labelText, Control control)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 6);
        row.AddChild(new Label
        {
            Text = labelText,
            CustomMinimumSize = new Vector2(92, 0),
            ClipText = true
        });
        control.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(control);
        return row;
    }

    private static int FormatIndexFromSettings(RenderExportSettings s) => s.OutputKind switch
    {
        RenderOutputKind.Mp4Video when string.Equals(s.VideoCodec, "libx265", StringComparison.OrdinalIgnoreCase) => 1,
        RenderOutputKind.WebMVideo => 2,
        RenderOutputKind.MkvVideo => 3,
        RenderOutputKind.PngSequence => 4,
        RenderOutputKind.ExrSequence => 5,
        _ => 0
    };

    private static (RenderOutputKind Kind, string? Codec) SettingsFromFormatIndex(int idx) => idx switch
    {
        1 => (RenderOutputKind.Mp4Video, "libx265"),
        2 => (RenderOutputKind.WebMVideo, "libvpx-vp9"),
        3 => (RenderOutputKind.MkvVideo, "libx264"),
        4 => (RenderOutputKind.PngSequence, null),
        5 => (RenderOutputKind.ExrSequence, null),
        _ => (RenderOutputKind.Mp4Video, "libx264")
    };
}
