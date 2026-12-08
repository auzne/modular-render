using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.Export;
using ModularRender.App.Rigging;
using ModularRender.App.UI;
using ModularRender.App.Viewport;
using ModularRender.Core.Animations;
using ModularRender.Core.Audio;
using ModularRender.Core.Commands;
using ModularRender.Core.Compiler;
using ModularRender.Core.Export;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App;

public partial class MainWorkspace : Control
{
    private static readonly SceneColor[] CharacterAccentPalette =
    [
        new(0.84f, 0.88f, 0.95f),
        new(0.46f, 0.78f, 0.96f),
        new(0.95f, 0.64f, 0.44f),
        new(0.56f, 0.90f, 0.68f),
        new(0.88f, 0.62f, 0.94f)
    ];

    private readonly GltfHumanoidRigAdapter _gltfRigAdapter = new();
    private readonly IGodotCharacterRigAdapter _rigAdapter;
    private readonly CoreAnimationLibrary _animationLibrary = new();
    private readonly MultiPackAssetResolver _assetResolver = new();
    private readonly HashSet<string> _builtinPackIds = new(StringComparer.Ordinal);
    private readonly CommandHistory _commandHistory = new();
    private readonly Dictionary<LookbookPresetId, Button> _lookbookButtons = [];

    private CompatibilityGraph? _compatibilityGraph;
    private GltfClipMetadataProvider? _clipMetadataProvider;
    private GltfPoseContinuityProvider? _poseContinuityProvider;
    private FileLipSyncDataProvider? _lipSyncDataProvider;
    private OrbitCameraRig? _orbitCamera;
    private CharacterStageController? _characterStage;
    private PropStageController? _propStage;
    private SceneryStageController? _sceneryStage;
    private SelectionHighlightController? _selectionHighlight;
    private ViewportTransformController? _viewportTransform;
    private TransitionGhostController? _transitionGhosts;
    private TimelineEvaluationSample? _lastEvaluationSample;
    private FileDialog? _sceneryFileDialog;
    private FileDialog? _propFileDialog;
    private LookbookViewportController? _lookbookController;
    private AnimationGraphController? _graphController;
    private CompatibilityMapPanel? _compatibilityPanel;
    private AssetBrowserPanel? _assetBrowserPanel;
    private PackCreatorDialog? _packCreatorDialog;
    private CharacterImportDialog? _characterImportDialog;
    private NodeInspectorPanel? _inspectorPanel;
    private TimelineSequencerPanel? _sequencerPanel;
    private DiagnosticsDockPanel? _diagnosticsPanel;
    private NotificationsDockPanel? _notificationsPanel;
    private ProjectFilesDockPanel? _filesPanel;
    private WorkspaceDockHost? _dockHost;
    private RecentProjectsStore? _recentProjects;
    private UserCharacterLibrary? _userCharacterLibrary;
    private UserPropLibrary? _userPropLibrary;
    private UserPackLibrary? _userPackLibrary;
    private AppSettingsStore? _appSettingsStore;
    private SubViewport? _sceneViewport;
    private ProjectLauncherOverlay? _launcherOverlay;
    private AppSettingsOverlay? _settingsOverlay;
    private MenuButton? _viewMenuButton;
    private WorkspacePackageController? _packageController;
    private DeterministicSceneRenderer? _sceneRenderer;
    private ExportRenderDialog? _exportDialog;

    private SceneProject _project = new("starter_scene", "Starter Studio Scene", frameRate: 30);
    private CompiledTimeline? _compiledTimeline;
    private RagdollWorldColliderSet? _cachedRagdollColliders;
    private string? _activeCharacterTrackId;
    private string? _activeLayerId;

    private LookbookPresetId _lastPbrPreset = LookbookPresetId.SoftStudioPbr;
    private LookbookPresetId _lastStylizedPreset = LookbookPresetId.AnimeCelInkOutlines;
    private bool _pilotFreeOrbit;
    private int _addedActorCounter = 3;

    private Button? _undoButton;
    private Button? _redoButton;
    private LineEdit? _sceneNameEdit;
    private Button? _tierFlipButton;
    private Label? _statusLabel;
    private Button? _playPauseButton;
    private CheckBox? _loopCheck;
    private CheckBox? _ghostsCheck;
    private Button? _cameraModeButton;
    private HSlider? _scrubSlider;
    private Label? _timeLabel;
    private Label? _activeReadoutLabel;

    private float _playbackTime;
    private bool _isPlaying;
    private bool _loopPlayback = true;
    private bool _suppressScrubSignal;
    private bool _isRebuildingProjectState;
    private bool _isRenderingExport;
    private bool _hasActiveUserSession;
    private string _appVersion = "0.13.1";
    private bool _isHeadless;
    private string _cleanProjectJson = string.Empty;
    private bool _isProjectDirty;
    private ConfirmationDialog? _unsavedDialog;
    private Action? _pendingActionAfterSavePrompt;
    private bool _awaitingSaveBeforePendingAction;

    public MainWorkspace()
    {
        _rigAdapter = new CompositeCharacterRigAdapter(_gltfRigAdapter, new MmdCharacterRigAdapter(_gltfRigAdapter));
    }

    public override void _Ready()
    {
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        _appSettingsStore = new AppSettingsStore(
            ResolveConfigFilePath("app_settings.json"),
            ResolveGodotUserDataFilePath("override.cfg"));
        var appSettings = _appSettingsStore.Load();
        if (!_isHeadless)
            _appSettingsStore.SyncGodotOverrideCfg();

        Loc.Initialize(appSettings.LocaleCode);
        WorkspaceThemeManager.ApplyTo(this);

        _appVersion = ProjectSettings.GetSetting("application/config/version", "0.13.1").AsString();
        GD.Print($"Modular Render v{_appVersion} initialized (ModularAnimation schema v{ModularAnimation.CurrentSchemaVersion}).");

        string[] cliArgs = [.. OS.GetCmdlineUserArgs(), .. OS.GetCmdlineArgs()];
        var parsedCli = CliRenderArguments.Parse(cliArgs);

        if (!_isHeadless && !parsedCli.IsRenderCommand)
            GetTree().AutoAcceptQuit = false;

        InitializeWorkspace(
            _appVersion,
            showStartupLauncher: !parsedCli.IsRenderCommand && !_isHeadless && appSettings.ShowLauncherOnStartup);

        if (parsedCli.IsRenderCommand)
        {
            _isPlaying = false;
            RunCliRenderAndQuit(parsedCli);
        }
    }

    public override void _Notification(int what)
    {
        if (what == (int)NotificationWMCloseRequest)
        {
            var confirmOnExit = _appSettingsStore?.Current.ConfirmUnsavedOnExit ?? true;
            if (_isHeadless || !_hasActiveUserSession || !_isProjectDirty || !confirmOnExit)
            {
                GetTree().Quit(0);
                return;
            }

            ConfirmDiscardUnsavedChanges(() => GetTree().Quit(0));
        }
    }

    public override void _Process(double delta)
    {
        if (!_isPlaying || _isRenderingExport || _compiledTimeline is not { TotalDuration: > 0f } timeline)
            return;

        _playbackTime += (float)delta;
        if (_playbackTime > timeline.TotalDuration)
        {
            if (_loopPlayback)
            {
                _playbackTime %= timeline.TotalDuration;
            }
            else
            {
                _playbackTime = timeline.TotalDuration;
                _isPlaying = false;
                UpdateTransportUi();
            }
        }

        ApplyPlaybackTime(_playbackTime);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false } keyEvent)
            return;

        if (_settingsOverlay is { Visible: true })
        {
            if (keyEvent.Keycode == Key.Escape)
            {
                _settingsOverlay.HideSettings();
                GetViewport().SetInputAsHandled();
            }

            return;
        }

        if (_viewportTransform is { IsActive: true } && _viewportTransform.HandleKeyInput(keyEvent))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (keyEvent.IsCommandOrControlPressed())
        {
            if (keyEvent.Keycode == Key.Z && keyEvent.ShiftPressed)
            {
                _graphController?.Redo();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.Keycode == Key.Z)
            {
                _graphController?.Undo();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.Keycode == Key.Y)
            {
                _graphController?.Redo();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.Keycode == Key.S && keyEvent.ShiftPressed)
            {
                _packageController?.PromptSaveProject(ProjectBundleMode.SelfContainedBundleAll);
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.Keycode == Key.S)
            {
                _packageController?.QuickSaveOrPrompt();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.Keycode == Key.O)
            {
                ConfirmDiscardUnsavedChanges(() => _packageController?.PromptOpenProject());
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.Keycode == Key.E)
            {
                _exportDialog?.OpenWithTimeline(_compiledTimeline);
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.Keycode == Key.Comma)
            {
                _settingsOverlay?.ShowSettings();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (GetViewport().GuiGetFocusOwner() is not (LineEdit or TextEdit))
            {
                if (keyEvent.Keycode == Key.X && _graphController?.CutSelectedNodes() == true)
                {
                    GetViewport().SetInputAsHandled();
                    return;
                }

                if (keyEvent.Keycode == Key.C && _graphController?.CopySelectedNodes() == true)
                {
                    GetViewport().SetInputAsHandled();
                    return;
                }

                if (keyEvent.Keycode == Key.V && _graphController?.PasteNodes() == true)
                {
                    GetViewport().SetInputAsHandled();
                    return;
                }

                if (keyEvent.Keycode == Key.D && _graphController?.DuplicateSelectedNodes() == true)
                {
                    GetViewport().SetInputAsHandled();
                    return;
                }

                if (keyEvent.Keycode == Key.A && _graphController is not null)
                {
                    _graphController.SelectAllNodes();
                    GetViewport().SetInputAsHandled();
                    return;
                }
            }

            return;
        }

        if (keyEvent.AltPressed || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
            return;

        if (keyEvent.Keycode == Key.Space)
        {
            TogglePlayPause();
            GetViewport().SetInputAsHandled();
        }
        else if (keyEvent.Keycode == Key.C)
        {
            ToggleViewportCameraPilot();
            GetViewport().SetInputAsHandled();
        }
        else if (keyEvent.Keycode == Key.O && _ghostsCheck is not null)
        {
            _ghostsCheck.ButtonPressed = !_ghostsCheck.ButtonPressed;
            GetViewport().SetInputAsHandled();
        }
        else if (keyEvent.Keycode == Key.F2 && _sequencerPanel?.BeginRenameSelectedItem() == true)
        {
            GetViewport().SetInputAsHandled();
        }
        else if ((keyEvent.Keycode is Key.Delete or Key.Backspace) &&
                 _sequencerPanel?.HasFocusWithin() == true &&
                 _sequencerPanel.DeleteSelectedItem())
        {
            GetViewport().SetInputAsHandled();
        }
        else if (_viewportTransform?.HandleKeyInput(keyEvent) == true)
        {
            GetViewport().SetInputAsHandled();
        }
    }

    private void InitializeWorkspace(string appVersion, bool showStartupLauncher)
    {
        var rootVBox = GetNode<VBoxContainer>("RootVBox");
        var topBar = GetNode<PanelContainer>("RootVBox/TopBar");
        var mainVSplit = GetNode<VSplitContainer>("RootVBox/MainVSplit");
        var topHSplit = GetNode<HSplitContainer>("RootVBox/MainVSplit/TopHSplit");
        var viewportPanel = GetNode<PanelContainer>("RootVBox/MainVSplit/TopHSplit/ViewportPanel");
        var viewportContainer = GetNode<SubViewportContainer>("RootVBox/MainVSplit/TopHSplit/ViewportPanel/ViewportContainer");
        var sceneViewport = GetNode<SubViewport>("RootVBox/MainVSplit/TopHSplit/ViewportPanel/ViewportContainer/SceneViewport");
        _sceneViewport = sceneViewport;
        var worldEnvironment = GetNode<WorldEnvironment>("RootVBox/MainVSplit/TopHSplit/ViewportPanel/ViewportContainer/SceneViewport/WorldEnvironment");
        var camera = GetNode<Camera3D>("RootVBox/MainVSplit/TopHSplit/ViewportPanel/ViewportContainer/SceneViewport/Camera3D");
        var keyLight = GetNode<DirectionalLight3D>("RootVBox/MainVSplit/TopHSplit/ViewportPanel/ViewportContainer/SceneViewport/DirectionalLight3D");
        var referenceFloor = GetNode<MeshInstance3D>("RootVBox/MainVSplit/TopHSplit/ViewportPanel/ViewportContainer/SceneViewport/ReferenceFloor");
        var nodeGraph = GetNode<GraphEdit>("RootVBox/MainVSplit/TopHSplit/NodeGraph");

        // 1. Setup 3D Orbit + Director Camera Rig & Lookbook Studio Controller
        _orbitCamera = new OrbitCameraRig(camera);
        _orbitCamera.ManualInteractionStarted += () =>
        {
            if (!_pilotFreeOrbit)
            {
                _orbitCamera.SyncFromCamera();
                _pilotFreeOrbit = true;
                UpdateCameraModeButton();
                _sequencerPanel?.SetCameraFollowToggleVisual(false);
            }
        };

        viewportContainer.FocusMode = FocusModeEnum.Click;
        viewportContainer.GuiInput += @event =>
        {
            if (_viewportTransform?.HandleViewportGuiInput(@event) == true)
            {
                viewportContainer.AcceptEvent();
                return;
            }

            _orbitCamera.HandleViewportGuiInput(@event);
        };

        _lookbookController = new LookbookViewportController(
            sceneViewport,
            worldEnvironment,
            camera,
            keyLight,
            referenceFloor);

        // 2. Wrap ViewportContainer + Transport Bar inside ViewportPanel
        viewportPanel.RemoveChild(viewportContainer);
        var viewportVBox = new VBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        viewportPanel.AddChild(viewportVBox);
        viewportContainer.SizeFlagsVertical = SizeFlags.ExpandFill;
        viewportContainer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        viewportVBox.AddChild(viewportContainer);
        viewportVBox.AddChild(BuildTransportBar());

        // 3. Build Top Toolbar (Undo/Redo + 1-Click Stylized <-> PBR Lookbook Studio Presets)
        BuildTopToolbar(topBar, appVersion);

        // 4. Load Built-in Starter Humanoid Pack
        var starterPackDir = BuiltinPackLocator.FindStarterPackDirectory();
        var humanoidPath = BuiltinPackLocator.FindStarterHumanoidPath();
        if (starterPackDir is null || humanoidPath is null)
        {
            SetStatus("Starter humanoid pack not found.", isError: true);
            GD.PushWarning("Starter humanoid pack not found; skipping default character preview.");
            return;
        }

        var loadResult = AnimationPackLoader.LoadFromDirectory(starterPackDir);
        if (!loadResult.IsSuccess || loadResult.Manifest is null)
        {
            var err = $"Failed to load starter pack: {string.Join("; ", loadResult.Errors)}";
            SetStatus(err, isError: true);
            GD.PushError(err);
            return;
        }

        _animationLibrary.RegisterPack(loadResult.Manifest);
        _assetResolver.RegisterDirectoryPack(loadResult.Manifest.PackId, starterPackDir);
        _builtinPackIds.Add(loadResult.Manifest.PackId);

        // Auto-load any additional built-in CC0 packs located under assets/builtin-packs/.
        foreach (var extraPackDir in BuiltinPackLocator.FindAllBuiltinPackDirectories())
        {
            if (string.Equals(Path.GetFullPath(extraPackDir), Path.GetFullPath(starterPackDir), StringComparison.OrdinalIgnoreCase))
                continue;

            var extraResult = AnimationPackLoader.LoadFromDirectory(extraPackDir);
            if (!extraResult.IsSuccess || extraResult.Manifest is null)
            {
                GD.PushWarning($"Skipped built-in pack '{extraPackDir}': {string.Join("; ", extraResult.Errors)}");
                continue;
            }

            _animationLibrary.RegisterOrReplacePack(extraResult.Manifest);
            _assetResolver.RegisterDirectoryPack(extraResult.Manifest.PackId, extraPackDir);
            _builtinPackIds.Add(extraResult.Manifest.PackId);
        }

        // Auto-load remembered user-imported animation packs (.mrpack / .mranim) across sessions.
        _userPackLibrary = new UserPackLibrary(ResolveConfigFilePath("imported_packs.json"));
        foreach (var rememberedPack in _userPackLibrary.Entries)
        {
            if (_builtinPackIds.Contains(rememberedPack.PackId) || !File.Exists(rememberedPack.FilePath))
                continue;

            var importedPackResult = AnimationPackLoader.LoadFromArchive(rememberedPack.FilePath, verifyReferencedFiles: true);
            if (!importedPackResult.IsSuccess || importedPackResult.Manifest is null)
            {
                GD.PushWarning($"Skipped remembered pack '{rememberedPack.FilePath}': {string.Join("; ", importedPackResult.Errors)}");
                continue;
            }

            _animationLibrary.RegisterOrReplacePack(importedPackResult.Manifest);
            _assetResolver.RegisterArchivePack(importedPackResult.Manifest.PackId, rememberedPack.FilePath);
        }

        _compatibilityGraph = CompatibilityGraph.Build(_animationLibrary);
        _clipMetadataProvider = new GltfClipMetadataProvider(_gltfRigAdapter, _assetResolver);
        _poseContinuityProvider = new GltfPoseContinuityProvider(_gltfRigAdapter, _animationLibrary, _assetResolver);
        _lipSyncDataProvider = new FileLipSyncDataProvider(_assetResolver, loadResult.Manifest.PackId);
        _characterStage = new CharacterStageController(sceneViewport, _rigAdapter, _assetResolver, humanoidPath);
        _propStage = new PropStageController(sceneViewport);
        _propStage.LoadWarning += msg => SetStatus(msg, isError: true);
        _sceneryStage = new SceneryStageController(sceneViewport, _assetResolver, referenceFloor);
        _sceneryStage.LoadWarning += msg => SetStatus(msg, isError: true);
        _characterStage.WorldColliderProvider = BuildRagdollWorldColliders;
        _selectionHighlight = new SelectionHighlightController(
            sceneViewport,
            getPropWorldBounds: propId => _propStage.TryGetWorldBounds(propId, out var bounds) ? bounds : null,
            getSceneryWorldBounds: sceneryId => _sceneryStage.TryGetWorldBounds(sceneryId, out var bounds) ? bounds : null);
        _viewportTransform = new ViewportTransformController(
            viewportContainer,
            sceneViewport,
            camera,
            _commandHistory,
            getProject: () => _project,
            getLastSample: () => _lastEvaluationSample,
            getSelection: () => _sequencerPanel?.CurrentSelection ?? default,
            selectItem: sel => _sequencerPanel?.SelectItem(sel),
            refreshLiveViewport: RefreshLiveViewportPreview,
            characterStage: _characterStage,
            propStage: _propStage,
            sceneryStage: _sceneryStage);
        _transitionGhosts = new TransitionGhostController(sceneViewport, _rigAdapter, _assetResolver);

        _recentProjects = new RecentProjectsStore(ResolveConfigFilePath("recent_projects.json"));
        _userCharacterLibrary = new UserCharacterLibrary(ResolveConfigFilePath("imported_characters.json"));
        _userPropLibrary = new UserPropLibrary(ResolveConfigFilePath("imported_props.json"));

        _sceneRenderer = new DeterministicSceneRenderer(
            this,
            sceneViewport,
            camera,
            _orbitCamera,
            _characterStage,
            _lookbookController,
            _transitionGhosts,
            _propStage,
            _selectionHighlight);
        _exportDialog = new ExportRenderDialog(
            _sceneRenderer,
            () => _compiledTimeline,
            SetStatus,
            () => ApplyPlaybackTime(_playbackTime),
            isRendering => _isRenderingExport = isRendering,
            OnExportRenderFinished);
        _exportDialog.EnableSettingsPersistence(ResolveConfigFilePath("export_settings.json"));
        AddChild(_exportDialog);

        _packageController = new WorkspacePackageController(
            this,
            _animationLibrary,
            _assetResolver,
            _builtinPackIds,
            getCurrentProject: () => _project,
            getSelectedAnimation: GetSelectedNodeAnimation);
        _packageController.StatusReported += OnPackageStatusReported;
        _packageController.LibraryPacksUpdated += OnLibraryPacksUpdated;
        _packageController.PackArchiveImported += RememberImportedPackArchive;
        _packageController.ProjectLoaded += OnProjectLoadedFromArchive;
        _packageController.ProjectSaved += OnProjectSavedToArchive;
        _packageController.SaveAborted += () =>
        {
            _awaitingSaveBeforePendingAction = false;
            _pendingActionAfterSavePrompt = null;
        };

        if (GetWindow() is Window window)
        {
            window.FilesDropped += files =>
            {
                var hasProjectFile = files.Any(f => f.EndsWith(ProjectPackager.FileExtension, StringComparison.OrdinalIgnoreCase));
                if (hasProjectFile && _hasActiveUserSession && _isProjectDirty)
                    ConfirmDiscardUnsavedChanges(() => _packageController.HandleDroppedFiles(files));
                else
                    _packageController.HandleDroppedFiles(files);
            };
        }

        _unsavedDialog = new ConfirmationDialog
        {
            Title = Loc.T("unsaved.title", "Unsaved Changes"),
            OkButtonText = Loc.T("unsaved.save", "Save"),
            CancelButtonText = Loc.T("unsaved.cancel", "Cancel")
        };
        _unsavedDialog.AddButton(Loc.T("unsaved.discard", "Don't Save"), right: false, action: "discard");
        _unsavedDialog.Confirmed += () =>
        {
            _awaitingSaveBeforePendingAction = true;
            _packageController?.QuickSaveOrPrompt();
        };
        _unsavedDialog.CustomAction += action =>
        {
            if (string.Equals(action.ToString(), "discard", StringComparison.Ordinal))
            {
                _unsavedDialog.Hide();
                var next = _pendingActionAfterSavePrompt;
                _pendingActionAfterSavePrompt = null;
                _awaitingSaveBeforePendingAction = false;
                next?.Invoke();
            }
        };
        _unsavedDialog.Canceled += () =>
        {
            _pendingActionAfterSavePrompt = null;
            _awaitingSaveBeforePendingAction = false;
        };
        AddChild(_unsavedDialog);

        // 5. Setup Graph Controller, Compatibility Map Spawner, Node Inspector, Timeline, Diagnostics, and Notifications
        _graphController = new AnimationGraphController(
            nodeGraph,
            _animationLibrary,
            _compatibilityGraph,
            _clipMetadataProvider,
            _commandHistory);
        _graphController.SelectionChanged += _ => ApplyPlaybackTime(_playbackTime);

        _compatibilityPanel = new CompatibilityMapPanel(_animationLibrary, _compatibilityGraph, _graphController, _poseContinuityProvider);
        _assetBrowserPanel = new AssetBrowserPanel(
            _animationLibrary,
            _rigAdapter,
            _assetResolver,
            humanoidPath,
            _graphController,
            _poseContinuityProvider,
            _clipMetadataProvider,
            _userCharacterLibrary,
            _userPropLibrary,
            _userPackLibrary,
            _builtinPackIds);
        _assetBrowserPanel.ApplyCharacterToActiveRequested += ApplyCharacterModelToActiveTrack;
        _assetBrowserPanel.SpawnCharacterTrackRequested += asset => SpawnNewCharacterTrack(asset);
        _assetBrowserPanel.ApplyImportedCharacterRequested += record => ApplyImportedCharacterToActiveTrack(ToImportedSpec(record));
        _assetBrowserPanel.SpawnImportedCharacterRequested += record => SpawnImportedCharacterTrack(ToImportedSpec(record));
        _assetBrowserPanel.RemoveImportedCharacterRequested += RemoveImportedCharacterFromLibrary;
        _assetBrowserPanel.ImportCharacterModelRequested += () => _characterImportDialog?.OpenDialog();
        _assetBrowserPanel.AddPropRequested += AddScenePropFromBrowser;
        _assetBrowserPanel.ImportPropModelRequested += PromptImportCustomProp;
        _assetBrowserPanel.ImportSceneryModelRequested += PromptImportScenery;
        _assetBrowserPanel.SpawnImportedPropRequested += SpawnImportedPropFromLibrary;
        _assetBrowserPanel.SpawnImportedSceneryRequested += SpawnImportedSceneryFromLibrary;
        _assetBrowserPanel.RemoveImportedPropRequested += RemoveImportedPropFromLibrary;
        _assetBrowserPanel.RemoveImportedPackRequested += RemoveImportedPackFromLibrary;
        _assetBrowserPanel.OpenPackCreatorRequested += () => _packCreatorDialog?.OpenCreator();
        _assetBrowserPanel.ImportPackRequested += () => _packageController?.PromptImportPack();
        _graphController.SelectionChanged += _ => _assetBrowserPanel?.Refresh();

        _packCreatorDialog = new PackCreatorDialog(
            _animationLibrary,
            _gltfRigAdapter,
            _assetResolver,
            _poseContinuityProvider);
        _packCreatorDialog.StatusReported += OnPackageStatusReported;
        _packCreatorDialog.PackExportedAndRequestedImport += archivePath =>
        {
            if (_packageController is null)
                return;

            if (_packageController.TryImportPackArchive(archivePath, out var summary, out var err))
                OnLibraryPacksUpdated(summary);
            else if (!string.IsNullOrWhiteSpace(err))
                OnPackageStatusReported(err, isError: true);
        };
        AddChild(_packCreatorDialog);

        _characterImportDialog = new CharacterImportDialog(_rigAdapter);
        _characterImportDialog.ImportToLibraryRequested += SaveImportedCharacterToLibrary;
        _characterImportDialog.ApplyToActiveRequested += ApplyImportedCharacterToActiveTrack;
        _characterImportDialog.SpawnNewCharacterRequested += SpawnImportedCharacterTrack;
        AddChild(_characterImportDialog);

        _inspectorPanel = new NodeInspectorPanel(_animationLibrary, _graphController);
        _sequencerPanel = new TimelineSequencerPanel(
            _animationLibrary,
            _commandHistory,
            CaptureViewportCameraState);
        _sequencerPanel.ScrubRequested += ScrubToTime;
        _sequencerPanel.ActiveGraphChanged += SwitchActiveGraph;
        _sequencerPanel.SelectionChanged += selection => _selectionHighlight?.SetSelection(selection);
        _sequencerPanel.GraphNodeFocusRequested += (trackId, layerId, nodeId) =>
        {
            SwitchActiveGraph(trackId, layerId);
            _graphController.SelectNode(nodeId);
        };
        _sequencerPanel.AddCharacterRequested += () => SpawnNewCharacterTrack();
        _sequencerPanel.ImportPropRequested += PromptImportCustomProp;
        _sequencerPanel.ImportSceneryRequested += PromptImportScenery;
        _sequencerPanel.SecondaryMotionStatusProvider = trackId =>
            _characterStage is not null && _characterStage.TryGetSecondaryMotionStatus(trackId, out var status)
                ? status
                : null;
        _sequencerPanel.RebakeSecondaryMotionRequested += trackId =>
        {
            _characterStage?.ForceRebakeSecondaryMotion(trackId);
            ApplyPlaybackTime(_playbackTime);
            _sequencerPanel?.RefreshInspector();
            _notificationsPanel?.Push(
                NotificationLevel.Success,
                "Secondary Motion Re-Baked",
                $"Re-baked deterministic SpringBone cache for '{trackId}'.");
        };
        _sequencerPanel.RebakeRagdollRequested += trackId =>
        {
            _characterStage?.ForceRebakeRagdoll(trackId);
            ApplyPlaybackTime(_playbackTime);
            _sequencerPanel?.RefreshInspector();
            _notificationsPanel?.Push(
                NotificationLevel.Success,
                "Ragdoll Physics Re-Baked",
                $"Re-baked deterministic Ragdoll (and layered SpringBone) cache for '{trackId}'.");
        };
        _sequencerPanel.CameraFollowChanged += enabled =>
        {
            _pilotFreeOrbit = !enabled;
            if (_pilotFreeOrbit)
                _orbitCamera.SyncFromCamera();
            UpdateCameraModeButton();
            ApplyPlaybackTime(_playbackTime);
        };

        _diagnosticsPanel = new DiagnosticsDockPanel();
        _diagnosticsPanel.DiagnosticActivated += (trackId, layerId, nodeId) =>
        {
            if (!string.IsNullOrEmpty(trackId))
                SwitchActiveGraph(trackId, layerId);
            if (!string.IsNullOrEmpty(nodeId))
            {
                _dockHost?.RevealPanel("scene_flow_graph");
                _graphController?.SelectNode(nodeId);
            }
        };
        _diagnosticsPanel.CountsChanged += (errs, warns, _) =>
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var count = errs > 0 ? errs : warns;
            Color? color = errs > 0 ? palette.SeverityError : (warns > 0 ? palette.SeverityWarning : null);
            _dockHost?.SetPanelBadge("diagnostics", count, color);
        };

        _notificationsPanel = new NotificationsDockPanel();
        _notificationsPanel.UnreadCountChanged += unread =>
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            _dockHost?.SetPanelBadge("notifications", unread, unread > 0 ? palette.AccentHover : null);
        };

        _filesPanel = new ProjectFilesDockPanel();
        _filesPanel.FileCountsChanged += (total, missing) =>
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var badgeCount = missing > 0 ? missing : total;
            Color? badgeColor = missing > 0 ? palette.SeverityError : null;
            _dockHost?.SetPanelBadge("project_files", badgeCount, badgeColor);
        };

        // 6. Mount Visual Studio–style Retractable & Movable Dock Host around the 3D Viewport
        topHSplit.RemoveChild(viewportPanel);
        topHSplit.RemoveChild(nodeGraph);
        rootVBox.RemoveChild(mainVSplit);
        mainVSplit.QueueFree();

        nodeGraph.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        nodeGraph.SizeFlagsVertical = SizeFlags.ExpandFill;

        _dockHost = new WorkspaceDockHost(viewportPanel);
        _dockHost.LayoutChanged += OnDockLayoutChanged;
        rootVBox.AddChild(_dockHost);

        _dockHost.ApplyBatch(() =>
        {
            _dockHost.RegisterPanel(
                panelId: "compatibility_map",
                title: Loc.T("dock.panel_map_title", "Compatibility Map"),
                shortTabLabel: Loc.T("dock.panel_map_tab", "Map"),
                content: _compatibilityPanel,
                defaultZone: DockZone.Left,
                defaultState: DockPanelState.Retracted,
                defaultFlyoutExtent: 340f);

            _dockHost.RegisterPanel(
                panelId: "asset_browser",
                title: Loc.T("dock.panel_assets_title", "Asset Browser"),
                shortTabLabel: Loc.T("dock.panel_assets_tab", "Assets"),
                content: _assetBrowserPanel,
                defaultZone: DockZone.Left,
                defaultState: DockPanelState.Retracted,
                defaultFlyoutExtent: 340f);

            _dockHost.RegisterPanel(
                panelId: "project_files",
                title: Loc.T("dock.panel_files_title", "Files"),
                shortTabLabel: Loc.T("dock.panel_files_tab", "Files"),
                content: _filesPanel,
                defaultZone: DockZone.Left,
                defaultState: DockPanelState.Retracted,
                defaultFlyoutExtent: 460f);

            _dockHost.RegisterPanel(
                panelId: "scene_flow_graph",
                title: Loc.T("dock.panel_graph_title", "Scene Flow Graph"),
                shortTabLabel: Loc.T("dock.panel_graph_tab", "Graph"),
                content: nodeGraph,
                defaultZone: DockZone.Right,
                defaultState: DockPanelState.Pinned,
                defaultFlyoutExtent: 560f);

            _dockHost.RegisterPanel(
                panelId: "node_inspector",
                title: Loc.T("dock.panel_inspector_title", "Node & Transition Inspector"),
                shortTabLabel: Loc.T("dock.panel_inspector_tab", "Inspector"),
                content: _inspectorPanel,
                defaultZone: DockZone.Right,
                defaultState: DockPanelState.Pinned,
                defaultFlyoutExtent: 330f);

            _dockHost.RegisterPanel(
                panelId: "timeline_properties",
                title: Loc.T("dock.panel_properties_title", "Timeline Properties"),
                shortTabLabel: Loc.T("dock.panel_properties_tab", "Properties"),
                content: _sequencerPanel.InspectorPanel,
                defaultZone: DockZone.Right,
                defaultState: DockPanelState.Pinned,
                defaultFlyoutExtent: 340f);

            _dockHost.RegisterPanel(
                panelId: "timeline_sequencer",
                title: Loc.T("dock.panel_timeline_title", "Timeline Sequencer"),
                shortTabLabel: Loc.T("dock.panel_timeline_tab", "Timeline"),
                content: _sequencerPanel,
                defaultZone: DockZone.Bottom,
                defaultState: DockPanelState.Pinned,
                defaultFlyoutExtent: 310f);

            _dockHost.RegisterPanel(
                panelId: "diagnostics",
                title: Loc.T("dock.panel_diagnostics_title", "Diagnostics"),
                shortTabLabel: Loc.T("dock.panel_diagnostics_tab", "Problems"),
                content: _diagnosticsPanel,
                defaultZone: DockZone.Bottom,
                defaultState: DockPanelState.Retracted,
                defaultFlyoutExtent: 230f);

            _dockHost.RegisterPanel(
                panelId: "notifications",
                title: Loc.T("dock.panel_notifications_title", "Notifications"),
                shortTabLabel: Loc.T("dock.panel_notifications_tab", "Activity"),
                content: _notificationsPanel,
                defaultZone: DockZone.Bottom,
                defaultState: DockPanelState.Retracted,
                defaultFlyoutExtent: 240f);
        });

        _dockHost.EnableLayoutPersistence(ResolveConfigFilePath("workspace_layout.json"));
        _commandHistory.HistoryChanged += (_, _) => OnHistoryOrProjectMutated();

        // 7. Load initial starter demo SceneProject from assets/examples/starter_demo.mrender
        LoadSceneProject(LoadStarterDemoProject(), emitStartupLogs: true);

        // 8. Startup Project Launcher (Godot / VS / Blender style) for interactive desktop launches
        _launcherOverlay = new ProjectLauncherOverlay(appVersion, _recentProjects);
        _launcherOverlay.NewEmptyProjectRequested += () =>
        {
            ConfirmDiscardUnsavedChanges(() =>
            {
                _packageController?.ClearCurrentProjectPath();
                LoadSceneProject(CreateEmptySceneProject(), emitStartupLogs: false);
                _hasActiveUserSession = true;
                _launcherOverlay.HideLauncher();
            });
        };
        _launcherOverlay.StarterDemoRequested += () =>
        {
            ConfirmDiscardUnsavedChanges(() =>
            {
                _packageController?.ClearCurrentProjectPath();
                LoadSceneProject(LoadStarterDemoProject(), emitStartupLogs: false);
                _hasActiveUserSession = true;
                _launcherOverlay.HideLauncher();
            });
        };
        _launcherOverlay.OpenProjectDialogRequested += () =>
            ConfirmDiscardUnsavedChanges(() => _packageController?.PromptOpenProject());
        _launcherOverlay.OpenRecentProjectRequested += path =>
        {
            ConfirmDiscardUnsavedChanges(() =>
            {
                if (_packageController?.OpenProjectFromPath(path) == true)
                    _launcherOverlay.HideLauncher();
            });
        };
        _launcherOverlay.SettingsRequested += () => _settingsOverlay?.ShowSettings();
        _launcherOverlay.DismissRequested += () => _launcherOverlay.HideLauncher();
        AddChild(_launcherOverlay);

        // 9. Software-wide Settings overlay (mounted above launcher & workspace)
        if (_appSettingsStore is not null)
        {
            _settingsOverlay = new AppSettingsOverlay(_appSettingsStore, appVersion);
            _settingsOverlay.SettingsChanged += ApplyAppSettings;
            _settingsOverlay.RestartRequested += OnSettingsRestartRequested;
            AddChild(_settingsOverlay);

            ApplyAppSettings(_appSettingsStore.Current);
            if (_appSettingsStore.Current.ShowTransitionGhostsByDefault && _ghostsCheck is not null)
                _ghostsCheck.ButtonPressed = true;
        }

        if (showStartupLauncher)
        {
            _isPlaying = false;
            UpdateTransportUi();
            _launcherOverlay.ShowLauncher(canReturnToWorkspace: false);
        }
        else
        {
            _hasActiveUserSession = true;
            _launcherOverlay.HideLauncher();
        }
    }

    private void BuildTopToolbar(PanelContainer topBar, string appVersion)
    {
        foreach (var child in topBar.GetChildren())
        {
            topBar.RemoveChild(child);
            child.QueueFree();
        }

        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        topBar.AddChild(row);

        row.AddChild(new Label
        {
            Text = Loc.FormatFallback("app.header_version", "Modular Render v{0} |", appVersion),
            Modulate = WorkspaceThemeManager.CurrentPalette.TextPrimary
        });

        var fileMenu = new MenuButton { Text = Loc.T("menu.file.title", "File"), Flat = false };
        var filePopup = fileMenu.GetPopup();
        filePopup.AddItem(Loc.T("menu.file.project_launcher", "Project Launcher..."), 7);
        filePopup.AddItem(Loc.T("menu.file.new_empty", "New Empty Project"), 8);
        filePopup.AddItem(Loc.T("menu.file.rename_scene", "Rename Scene..."), 13);
        filePopup.AddSeparator();
        filePopup.AddItem(Loc.T("menu.file.save", "Save Project (.mrender)  [Ctrl+S]"), 1);
        filePopup.AddItem(Loc.T("menu.file.save_as", "Save As (.mrender)..."), 2);
        filePopup.AddItem(Loc.T("menu.file.save_self_contained", "Save Self-Contained (Bundle All)..."), 3);
        filePopup.AddItem(Loc.T("menu.file.open", "Open Project (.mrender)...  [Ctrl+O]"), 4);
        filePopup.AddItem(Loc.T("menu.file.import_character", "Import Character Model (.glb / .gltf / .vrm / .fbx / .pmx / .pmd)..."), 10);
        filePopup.AddItem(Loc.T("menu.file.import_prop", "Import Custom Prop (.glb / .gltf / .fbx)..."), 12);
        filePopup.AddItem(Loc.T("menu.file.import_scenery", "Import Scenery (.glb / .gltf / .fbx)..."), 9);
        filePopup.AddSeparator();
        filePopup.AddItem(Loc.T("menu.file.export", "Export Video / Image Sequence...  [Ctrl+E]"), 6);
        filePopup.AddSeparator();
        filePopup.AddItem(Loc.T("menu.file.settings", "Settings...  [Ctrl+,]"), 11);
        filePopup.AddItem(Loc.T("menu.file.reset_demo", "Reset Demo Scene"), 5);
        filePopup.IdPressed += id =>
        {
            switch (id)
            {
                case 1:
                    _packageController?.QuickSaveOrPrompt();
                    break;
                case 2:
                    _packageController?.PromptSaveProject(ProjectBundleMode.ReferenceBuiltinsEmbedCustom);
                    break;
                case 3:
                    _packageController?.PromptSaveProject(ProjectBundleMode.SelfContainedBundleAll);
                    break;
                case 4:
                    ConfirmDiscardUnsavedChanges(() => _packageController?.PromptOpenProject());
                    break;
                case 5:
                    ConfirmDiscardUnsavedChanges(() =>
                    {
                        _packageController?.ClearCurrentProjectPath();
                        LoadSceneProject(LoadStarterDemoProject(), emitStartupLogs: false);
                    });
                    break;
                case 6:
                    _exportDialog?.OpenWithTimeline(_compiledTimeline);
                    break;
                case 7:
                    _launcherOverlay?.ShowLauncher(canReturnToWorkspace: _hasActiveUserSession);
                    break;
                case 8:
                    ConfirmDiscardUnsavedChanges(() =>
                    {
                        _packageController?.ClearCurrentProjectPath();
                        LoadSceneProject(CreateEmptySceneProject(), emitStartupLogs: false);
                        _hasActiveUserSession = true;
                    });
                    break;
                case 9:
                    PromptImportScenery();
                    break;
                case 10:
                    _characterImportDialog?.OpenDialog();
                    break;
                case 11:
                    _settingsOverlay?.ShowSettings();
                    break;
                case 12:
                    PromptImportCustomProp();
                    break;
                case 13:
                    FocusSceneNameEditor();
                    break;
            }
        };
        row.AddChild(fileMenu);

        _sceneNameEdit = new LineEdit
        {
            Text = _project.Name,
            PlaceholderText = Loc.T("toolbar.scene_name_placeholder", "Scene Name"),
            TooltipText = Loc.T("toolbar.scene_name_tooltip", "Scene name (click to rename, Enter to apply)"),
            CustomMinimumSize = new Vector2(150, 0),
            SelectAllOnFocus = true,
            CaretBlink = true
        };
        _sceneNameEdit.TextSubmitted += _ =>
        {
            CommitSceneNameFromToolbar();
            _sceneNameEdit.ReleaseFocus();
        };
        _sceneNameEdit.FocusExited += CommitSceneNameFromToolbar;
        row.AddChild(_sceneNameEdit);

        var packsMenu = new MenuButton { Text = Loc.T("menu.packs.title", "Packs"), Flat = false };
        var packsPopup = packsMenu.GetPopup();
        packsPopup.AddItem(Loc.T("menu.packs.creator", "Pack Creator & Validator (.mrpack / .mranim)..."), 4);
        packsPopup.AddSeparator();
        packsPopup.AddItem(Loc.T("menu.packs.import", "Import Pack / Animation (.mrpack, .mranim)..."), 1);
        packsPopup.AddSeparator();
        packsPopup.AddItem(Loc.T("menu.packs.export_selected", "Export Selected Animation (.mranim)..."), 2);
        packsPopup.AddItem(Loc.T("menu.packs.export_active", "Export Active Pack (.mrpack)..."), 3);
        packsPopup.IdPressed += id =>
        {
            switch (id)
            {
                case 1:
                    _packageController?.PromptImportPack();
                    break;
                case 2:
                    _packageController?.PromptExportSelectedAnimation();
                    break;
                case 3:
                    _packageController?.PromptExportActivePack();
                    break;
                case 4:
                    _packCreatorDialog?.OpenCreator();
                    break;
            }
        };
        row.AddChild(packsMenu);

        _undoButton = new Button { Text = Loc.T("menu.edit.undo", "Undo"), Disabled = true };
        _undoButton.Pressed += () => _graphController?.Undo();
        row.AddChild(_undoButton);

        _redoButton = new Button { Text = Loc.T("menu.edit.redo", "Redo"), Disabled = true };
        _redoButton.Pressed += () => _graphController?.Redo();
        row.AddChild(_redoButton);

        _viewMenuButton = new MenuButton
        {
            Text = Loc.T("menu.view.title", "View"),
            Flat = false,
            TooltipText = Loc.T("menu.view.tooltip", "Show, retract, pin, or reset retractable workspace dock panels")
        };
        var viewPopup = _viewMenuButton.GetPopup();
        viewPopup.IdPressed += OnViewMenuIdPressed;
        row.AddChild(_viewMenuButton);
        RefreshViewMenuItems();

        var settingsBtn = new Button
        {
            Text = Loc.T("menu.settings.title", "Settings"),
            TooltipText = Loc.T("menu.settings.tooltip", "Configure software-wide graphics backend (Vulkan / OpenGL), viewport, and export settings (Ctrl+,)")
        };
        settingsBtn.Pressed += () => _settingsOverlay?.ShowSettings();
        row.AddChild(settingsBtn);

        row.AddChild(new VSeparator());

        // Instant Stylized <-> Real-Time PBR toggle + 5 1-Click Lookbook Studio Presets
        _tierFlipButton = new Button
        {
            Text = Loc.T("menu.lookbook.mode_pbr_to_stylized", "Mode: PBR -> Stylized"),
            TooltipText = Loc.T("menu.lookbook.tier_flip_tooltip", "Instant runtime switch between Real-Time PBR and Lightweight/Stylized shading")
        };
        _tierFlipButton.Pressed += FlipRenderTier;
        row.AddChild(_tierFlipButton);

        _lookbookButtons.Clear();
        AddLookbookQuickButton(row, LookbookPresetId.SoftStudioPbr, Loc.T("menu.lookbook.studio_pbr", "Studio PBR"));
        AddLookbookQuickButton(row, LookbookPresetId.GoldenHourRim, Loc.T("menu.lookbook.golden_hour", "Golden Hour"));
        AddLookbookQuickButton(row, LookbookPresetId.HighContrastNoir, Loc.T("menu.lookbook.noir", "Noir"));
        AddLookbookQuickButton(row, LookbookPresetId.AnimeCelInkOutlines, Loc.T("menu.lookbook.anime_cel", "Anime Cel"));
        AddLookbookQuickButton(row, LookbookPresetId.ClayMannequin, Loc.T("menu.lookbook.clay", "Clay"));

        _statusLabel = new Label
        {
            Text = Loc.T("app.initializing", "Initializing..."),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalAlignment = HorizontalAlignment.Right,
            ClipText = true
        };
        row.AddChild(_statusLabel);
    }

    private void OnDockLayoutChanged()
    {
        RefreshViewMenuItems();

        if (_dockHost is not null &&
            _notificationsPanel is not null &&
            _dockHost.Panels.Any(p => p.PanelId == "notifications" && p.State != DockPanelState.Retracted))
        {
            _notificationsPanel.MarkAllRead();
        }
    }

    private void RefreshViewMenuItems()
    {
        if (_viewMenuButton is null || _dockHost is null)
            return;

        var popup = _viewMenuButton.GetPopup();
        popup.Clear();

        var panels = _dockHost.Panels;
        for (var i = 0; i < panels.Count; i++)
        {
            var p = panels[i];
            var stateTag = p.State switch
            {
                DockPanelState.Pinned => Loc.FormatFallback("dock.state_pinned", "Pinned - {0}", p.Zone),
                DockPanelState.OpenFlyout => Loc.FormatFallback("dock.state_open", "Open - {0}", p.Zone),
                _ => Loc.FormatFallback("dock.state_retracted", "Retracted - {0}", p.Zone)
            };
            popup.AddCheckItem($"{p.Title}  [{stateTag}]", i);
            popup.SetItemChecked(popup.ItemCount - 1, p.State != DockPanelState.Retracted);
        }

        popup.AddSeparator();
        popup.AddItem(Loc.T("menu.view.retract_all", "Retract All Panels (Focus 3D Viewport)"), 100);
        popup.AddItem(Loc.T("menu.view.pin_all", "Pin All Panels"), 101);
        popup.AddItem(Loc.T("menu.view.reset_layout", "Reset Default Layout"), 102);

        popup.AddSeparator();
        var activeTheme = WorkspaceThemeManager.CurrentPalette;
        var themeDisplay = Loc.T(activeTheme.DisplayNameKey, activeTheme.DefaultDisplayName);
        popup.AddItem(Loc.FormatFallback("menu.view.theme_label", "Theme: {0}", themeDisplay), 200);
        popup.SetItemDisabled(popup.ItemCount - 1, true);
    }

    private void OnViewMenuIdPressed(long id)
    {
        if (_dockHost is null)
            return;

        switch (id)
        {
            case 100:
                _dockHost.RetractAll();
                return;
            case 101:
                _dockHost.PinAll();
                return;
            case 102:
                _dockHost.ResetDefaultLayout();
                return;
        }

        var panels = _dockHost.Panels;
        if (id >= 0 && id < panels.Count)
            _dockHost.TogglePanel(panels[(int)id].PanelId);
    }

    private void AddLookbookQuickButton(HBoxContainer parent, LookbookPresetId preset, string shortLabel)
    {
        var def = LookbookPresetCatalog.Get(preset);
        var btn = new Button
        {
            Text = shortLabel,
            ToggleMode = true,
            TooltipText = $"{def.DisplayName} ({def.Tier}): {def.ShortSummary}"
        };
        btn.Pressed += () => ApplyLookbookQuickPreset(preset);
        parent.AddChild(btn);
        _lookbookButtons[preset] = btn;
    }

    private Control BuildTransportBar()
    {
        var panel = new PanelContainer();
        var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddChild(vbox);

        var controlsRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vbox.AddChild(controlsRow);

        _playPauseButton = new Button { Text = Loc.T("transport.play", "Play") };
        _playPauseButton.Pressed += TogglePlayPause;
        controlsRow.AddChild(_playPauseButton);

        var restartBtn = new Button { Text = "|<" };
        restartBtn.TooltipText = Loc.T("transport.restart_tooltip", "Restart playback at 0.00s");
        restartBtn.Pressed += () => ScrubToTime(0f);
        controlsRow.AddChild(restartBtn);

        _loopCheck = new CheckBox { Text = Loc.T("transport.loop", "Loop"), ButtonPressed = _loopPlayback };
        _loopCheck.Toggled += enabled => _loopPlayback = enabled;
        controlsRow.AddChild(_loopCheck);

        _ghostsCheck = new CheckBox
        {
            Text = Loc.T("transport.ghosts", "Ghosts (O)"),
            ButtonPressed = false,
            TooltipText = Loc.T("transport.ghosts_tooltip", "Toggle translucent Amber (outgoing) + Cyan (incoming) Transition Onion-Skin Ghosts")
        };
        _ghostsCheck.Toggled += enabled =>
        {
            if (_transitionGhosts is not null)
            {
                _transitionGhosts.Enabled = enabled;
                ApplyPlaybackTime(_playbackTime);
            }
        };
        controlsRow.AddChild(_ghostsCheck);

        _cameraModeButton = new Button
        {
            Text = Loc.T("transport.cam_director", "Cam: Director (C)"),
            TooltipText = Loc.T("transport.cam_tooltip", "Click or press C to toggle between Timeline Director Camera and Free Viewport Orbit (or right-drag in viewport)")
        };
        _cameraModeButton.Pressed += ToggleViewportCameraPilot;
        controlsRow.AddChild(_cameraModeButton);

        var resetOrbitBtn = new Button
        {
            Text = Loc.T("transport.reset_orbit", "Reset Orbit (F)"),
            TooltipText = Loc.T("transport.reset_orbit_tooltip", "Switch to Free Orbit and reset framing")
        };
        resetOrbitBtn.Pressed += () =>
        {
            _pilotFreeOrbit = true;
            _orbitCamera?.ResetView();
            UpdateCameraModeButton();
            _sequencerPanel?.SetCameraFollowToggleVisual(false);
        };
        controlsRow.AddChild(resetOrbitBtn);

        _scrubSlider = new HSlider
        {
            MinValue = 0.0,
            MaxValue = 1.0,
            Step = 0.01,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _scrubSlider.ValueChanged += value =>
        {
            if (_suppressScrubSignal)
                return;

            ScrubToTime((float)value);
        };
        controlsRow.AddChild(_scrubSlider);

        _timeLabel = new Label { Text = "0.00s / 0.00s", CustomMinimumSize = new Vector2(108, 0) };
        controlsRow.AddChild(_timeLabel);

        _activeReadoutLabel = new Label
        {
            Text = "Ready",
            Modulate = new Color(0.75f, 0.86f, 0.94f),
            ClipText = true
        };
        vbox.AddChild(_activeReadoutLabel);

        return panel;
    }

    private ModularAnimation? GetSelectedNodeAnimation()
    {
        if (_graphController?.SelectedNodeId is string nodeId &&
            _graphController.Graph.Nodes.TryGetValue(nodeId, out var node) &&
            _animationLibrary.TryGetAnimation(node.AnimationId, out var anim))
        {
            return anim;
        }

        return null;
    }

    private void OnPackageStatusReported(string message, bool isError)
    {
        SetStatus(message, isError);
        _diagnosticsPanel?.AddRuntimeMessage(
            isError ? DiagnosticSeverity.Error : DiagnosticSeverity.Info,
            "Package",
            message,
            isError ? "PKG_ERR" : "PKG");
    }

    private void OnExportRenderFinished(RenderJobResult result)
    {
        if (result.Succeeded)
        {
            _notificationsPanel?.Push(
                NotificationLevel.Success,
                Loc.T("export.title", "Export Video / Image Sequence"),
                Loc.FormatFallback("export.complete", "Export complete: {0} frame(s) -> {1}", result.FramesRendered, result.OutputPath),
                revealPath: result.OutputPath);
        }
        else if (result.Cancelled)
        {
            _notificationsPanel?.Push(
                NotificationLevel.Warning,
                Loc.T("export.title", "Export Video / Image Sequence"),
                Loc.FormatFallback("export.cancelled", "Export cancelled after {0} frame(s).", result.FramesRendered));
        }
        else
        {
            var err = Loc.FormatFallback("export.failed", "Export failed: {0}", result.ErrorMessage);
            _notificationsPanel?.Push(
                NotificationLevel.Error,
                Loc.T("export.title", "Export Video / Image Sequence"),
                err);
            _diagnosticsPanel?.AddRuntimeMessage(DiagnosticSeverity.Error, "Export", err, "EXPORT_ERR");
        }
    }

    private void OnLibraryPacksUpdated(string summaryMessage)
    {
        RebuildCompatibilityGraphAndRefresh();
        SetStatus(summaryMessage, isError: false);
        _notificationsPanel?.Push(NotificationLevel.Success, Loc.T("menu.packs.title", "Packs"), summaryMessage);
    }

    private void OnProjectSavedToArchive(SceneProject savedProject, string archivePath)
    {
        MarkProjectClean();
        _filesPanel?.UpdateFromProject(_project, _animationLibrary, _assetResolver, archivePath, ResolveFilesRelativeFallbackBase());
        _recentProjects?.Record(savedProject.Name, archivePath);
        _launcherOverlay?.RefreshRecentProjects();
        _notificationsPanel?.Push(
            NotificationLevel.Success,
            Loc.T("menu.file.title", "File"),
            Loc.FormatFallback("package.saved_project", "Saved project '{0}' ({1})", savedProject.Name, Path.GetFileName(archivePath)),
            revealPath: archivePath);

        if (_awaitingSaveBeforePendingAction)
        {
            var next = _pendingActionAfterSavePrompt;
            _awaitingSaveBeforePendingAction = false;
            _pendingActionAfterSavePrompt = null;
            next?.Invoke();
        }
    }

    private void ConfirmDiscardUnsavedChanges(Action proceedAction)
    {
        if (_isHeadless || !_hasActiveUserSession || !_isProjectDirty || _unsavedDialog is null)
        {
            proceedAction();
            return;
        }

        _pendingActionAfterSavePrompt = proceedAction;
        _awaitingSaveBeforePendingAction = false;
        _unsavedDialog.DialogText = Loc.FormatFallback(
            "unsaved.message",
            "Project '{0}' has unsaved changes. Would you like to save before continuing?",
            _project.Name);
        _unsavedDialog.PopupCentered();
    }

    private void MarkProjectClean()
    {
        _cleanProjectJson = _project.ToJson();
        _isProjectDirty = false;
        UpdateWindowTitle();
    }

    private void RefreshDirtyState()
    {
        var dirtyNow = !string.Equals(_project.ToJson(), _cleanProjectJson, StringComparison.Ordinal);
        if (dirtyNow != _isProjectDirty)
        {
            _isProjectDirty = dirtyNow;
            UpdateWindowTitle();
        }
    }

    private void UpdateWindowTitle()
    {
        if (_sceneNameEdit is not null && !_sceneNameEdit.HasFocus() &&
            !string.Equals(_sceneNameEdit.Text, _project.Name, StringComparison.Ordinal))
        {
            _sceneNameEdit.Text = _project.Name;
        }

        if (_isHeadless)
            return;

        if (GetWindow() is Window window)
        {
            window.Title = _isProjectDirty
                ? Loc.FormatFallback("unsaved.window_title_dirty", "Modular Render v{0} — {1} *", _appVersion, _project.Name)
                : Loc.FormatFallback("unsaved.window_title", "Modular Render v{0} — {1}", _appVersion, _project.Name);
        }
    }

    private void FocusSceneNameEditor()
    {
        if (_sceneNameEdit is null)
            return;

        _sceneNameEdit.GrabFocus();
        _sceneNameEdit.SelectAll();
    }

    private void CommitSceneNameFromToolbar()
    {
        if (_sceneNameEdit is null || _isRebuildingProjectState)
            return;

        var trimmed = (_sceneNameEdit.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            _sceneNameEdit.Text = _project.Name;
            return;
        }

        if (string.Equals(trimmed, _project.Name, StringComparison.Ordinal))
            return;

        _commandHistory.Execute(
            new UpdateProjectSettingsCommand(_project, trimmed, _project.FrameRate, _project.DurationOverrideSeconds),
            allowMerge: false);
        UpdateWindowTitle();
        SetStatus($"Renamed scene to '{trimmed}'.", isError: false);
    }

    private void OnProjectLoadedFromArchive(SceneProject loadedProject, string archivePath, ProjectLoadResult loadResult)
    {
        if (loadResult.LoadedEmbeddedPackIds.Count > 0)
            RebuildCompatibilityGraphAndRefresh();

        LoadSceneProject(loadedProject, emitStartupLogs: false);
        _hasActiveUserSession = true;
        _launcherOverlay?.HideLauncher();

        _recentProjects?.Record(loadedProject.Name, archivePath);
        _launcherOverlay?.RefreshRecentProjects();
        _notificationsPanel?.Push(
            NotificationLevel.Info,
            Loc.T("menu.file.title", "File"),
            Loc.FormatFallback("package.opened_project", "Opened project '{0}' ({1} embedded pack(s) loaded)", loadedProject.Name, loadResult.LoadedEmbeddedPackIds.Count),
            revealPath: archivePath);
    }

    private void RebuildCompatibilityGraphAndRefresh()
    {
        _poseContinuityProvider?.Invalidate();
        _compatibilityGraph = CompatibilityGraph.Build(_animationLibrary);
        _graphController?.UpdateCompatibilityGraph(_compatibilityGraph);
        _compatibilityPanel?.UpdateCompatibilityGraph(_compatibilityGraph);
        _assetBrowserPanel?.Refresh();
        _sequencerPanel?.RefreshAnimationLibraryMenus();
        RebuildAndSyncAll(emitStartupLogs: false);
    }

    private void LoadSceneProject(SceneProject project, bool emitStartupLogs)
    {
        _project = project;
        var firstTrack = _project.CharacterTracks.FirstOrDefault();
        _activeCharacterTrackId = firstTrack?.TrackId;
        _activeLayerId = firstTrack?.EffectiveTimelines.FirstOrDefault()?.LayerId;
        _pilotFreeOrbit = false;
        _playbackTime = 0f;
        _isPlaying = false;
        _addedActorCounter = _project.CharacterTracks.Count + 1;

        _commandHistory.Clear();
        RebuildAndSyncAll(emitStartupLogs);
        UpdateTransportUi();
        UpdateUndoRedoButtons();
        MarkProjectClean();
    }

    private void OnHistoryOrProjectMutated()
    {
        if (_isRebuildingProjectState)
            return;

        RebuildAndSyncAll(emitStartupLogs: false);
        UpdateUndoRedoButtons();
        RefreshDirtyState();
        UpdateWindowTitle();
    }

    private void RebuildAndSyncAll(bool emitStartupLogs)
    {
        if (_characterStage is null || _graphController is null || _sequencerPanel is null)
            return;

        _isRebuildingProjectState = true;
        try
        {
            // Ensure active character track ID and timeline layer ID remain valid after Undo/Redo.
            if (_activeCharacterTrackId is null || _project.TryGetCharacterTrack(_activeCharacterTrackId) is null)
            {
                _activeCharacterTrackId = _project.CharacterTracks.FirstOrDefault()?.TrackId;
                _activeLayerId = null;
            }

            if (_activeCharacterTrackId is not null &&
                _project.TryGetCharacterTrack(_activeCharacterTrackId) is CharacterTrack activeTrack)
            {
                if (_activeLayerId is null ||
                    !activeTrack.EffectiveTimelines.Any(l => string.Equals(l.LayerId, _activeLayerId, StringComparison.Ordinal)))
                {
                    _activeLayerId = activeTrack.EffectiveTimelines[0].LayerId;
                }

                var activeGraph = _project.GetGraphForLayer(_activeCharacterTrackId, _activeLayerId);
                if (!ReferenceEquals(_graphController.Graph, activeGraph))
                    _graphController.BindGraph(activeGraph, clearHistory: false);
            }

            _compiledTimeline = TimelineCompiler.Compile(
                _project,
                _animationLibrary,
                _compatibilityGraph,
                _clipMetadataProvider,
                lipSyncDataProvider: _lipSyncDataProvider);

            _propStage?.SyncProps(_project);
            _sceneryStage?.SyncSceneries(_project);
            _characterStage.SyncTracks(_project, _compiledTimeline);
            _inspectorPanel?.BindProject(_project);

            if (emitStartupLogs && _activeCharacterTrackId is not null)
            {
                if (_characterStage.TryGetRig(_activeCharacterTrackId) is LoadedCharacterRig rig)
                {
                    GD.Print(
                        $"Loaded character '{rig.BoneMapping.CharacterName}' via {_rigAdapter.FormatName}: " +
                        $"{rig.BoneMapping.MappedBones.Count}/{rig.BoneMapping.AllSkeletonBones.Count} bones mapped " +
                        $"(valid humanoid: {rig.BoneMapping.IsValidHumanoid}).");
                }

                var firstTrack = _compiledTimeline.CharacterTracks.FirstOrDefault()?.CompiledGraphTrack;
                if (firstTrack is not null)
                {
                    GD.Print(
                        $"SceneFlowGraph compiled: {firstTrack.Segments.Count} segments, {firstTrack.Crossfades.Count} crossfades, " +
                        $"{firstTrack.ResolvedBridges.Count} auto-bridge(s), duration={firstTrack.TotalDuration:0.00}s.");
                }

                GD.Print(
                    $"Timeline compiled: {_compiledTimeline.CharacterTracks.Count} character track(s), " +
                    $"{_compiledTimeline.CameraTrack.Shots.Count} camera shot(s), " +
                    $"lookbook={_project.EnvironmentTrack.DefaultPreset}, duration={_compiledTimeline.TotalDuration:0.00}s.");
            }

            _playbackTime = _compiledTimeline.TotalDuration > 0f
                ? Mathf.Clamp(_playbackTime, 0f, _compiledTimeline.TotalDuration)
                : 0f;

            if (_scrubSlider is not null)
            {
                _suppressScrubSignal = true;
                _scrubSlider.MaxValue = Math.Max(0.01, _compiledTimeline.TotalDuration);
                _scrubSlider.Value = _playbackTime;
                _suppressScrubSignal = false;
            }

            _sequencerPanel.BindTimeline(_project, _compiledTimeline, _activeCharacterTrackId, _activeLayerId);
        if (_assetBrowserPanel is not null)
        {
            var activeChar = _activeCharacterTrackId is not null ? _project.TryGetCharacterTrack(_activeCharacterTrackId) : null;
            _assetBrowserPanel.ActiveCharacterBodyTypes = activeChar?.BodyTypes ?? [];
            _assetBrowserPanel.Refresh();
        }
            _diagnosticsPanel?.UpdateFromCompiledTimeline(_project, _compiledTimeline, _poseContinuityProvider);
            _filesPanel?.UpdateFromProject(_project, _animationLibrary, _assetResolver, _packageController?.CurrentProjectPath, ResolveFilesRelativeFallbackBase());
            UpdateLookbookToolbarVisuals(_project.EnvironmentTrack.DefaultPreset);
            UpdateCameraModeButton();

            if (_compiledTimeline.HasErrors)
            {
                var firstErr = _compiledTimeline.Diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
                SetStatus($"Error: {firstErr?.Message ?? "Invalid timeline"}", isError: true);
            }
            else
            {
                var presetDef = LookbookPresetCatalog.Get(_project.EnvironmentTrack.DefaultPreset);
                SetStatus(
                    $"{_compiledTimeline.CharacterTracks.Count} Actor(s) | " +
                    $"{_compiledTimeline.CameraTrack.Shots.Count} Shot(s) | " +
                    $"{presetDef.DisplayName} [{presetDef.Tier}] | {_compiledTimeline.TotalDuration:0.00}s",
                    isError: false);
            }

            ApplyPlaybackTime(_playbackTime);
            _sequencerPanel.RefreshInspector();
        }
        finally
        {
            _isRebuildingProjectState = false;
        }
    }

    private void SwitchActiveGraph(string characterTrackId, string? layerId)
    {
        if (_graphController is null || _project.TryGetCharacterTrack(characterTrackId) is not CharacterTrack track)
            return;

        var resolvedLayerId = !string.IsNullOrWhiteSpace(layerId) &&
                              track.EffectiveTimelines.Any(l => string.Equals(l.LayerId, layerId, StringComparison.Ordinal))
            ? layerId
            : track.EffectiveTimelines[0].LayerId;

        _activeCharacterTrackId = characterTrackId;
        _activeLayerId = resolvedLayerId;
        var graph = _project.GetGraphForLayer(characterTrackId, resolvedLayerId);
        _graphController.BindGraph(graph, clearHistory: false);
        ApplyPlaybackTime(_playbackTime);
    }

    private void ApplyCharacterModelToActiveTrack(PackCharacterAsset characterAsset)
    {
        var targetTrackId = _activeCharacterTrackId ?? _project.CharacterTracks.FirstOrDefault()?.TrackId;
        if (targetTrackId is null || _project.TryGetCharacterTrack(targetTrackId) is not CharacterTrack existing)
            return;

        var updated = existing with
        {
            PackId = characterAsset.PackId,
            CharacterAssetPath = characterAsset.Entry.File,
            BodyTypes = characterAsset.Entry.BodyTypes.Count > 0 ? characterAsset.Entry.BodyTypes : existing.BodyTypes,
            InitialTransform = existing.InitialTransform with { Scale = characterAsset.Entry.DefaultScale }
        };

        _commandHistory.Execute(new UpdateCharacterTrackCommand(_project, updated), allowMerge: false);
        SetStatus($"Applied '{characterAsset.Entry.DisplayName}' to '{existing.DisplayName}'.", isError: false);
    }

    private static CharacterImportDialog.ImportedCharacterSpec ToImportedSpec(ImportedCharacterRecord record)
        => new(record.FilePath, record.DisplayName, record.Scale, record.BodyTypes, record.FormatLabel);

    private void RememberImportedCharacter(CharacterImportDialog.ImportedCharacterSpec spec)
    {
        _userCharacterLibrary?.Upsert(
            spec.FilePath,
            spec.DisplayName,
            spec.Scale,
            spec.BodyTypes,
            spec.FormatLabel);
        _assetBrowserPanel?.Refresh();
    }

    private void SaveImportedCharacterToLibrary(CharacterImportDialog.ImportedCharacterSpec spec)
    {
        RememberImportedCharacter(spec);
        SetStatus($"Saved '{spec.DisplayName}' to your workspace Assets library.", isError: false);
    }

    private void RemoveImportedCharacterFromLibrary(ImportedCharacterRecord record)
    {
        if (_userCharacterLibrary is not null && _userCharacterLibrary.Remove(record.FilePath))
        {
            _assetBrowserPanel?.Refresh();
            SetStatus($"Removed '{record.DisplayName}' from workspace Assets library.", isError: false);
        }
    }

    private void ApplyImportedCharacterToActiveTrack(CharacterImportDialog.ImportedCharacterSpec spec)
    {
        RememberImportedCharacter(spec);
        var targetTrackId = _activeCharacterTrackId ?? _project.CharacterTracks.FirstOrDefault()?.TrackId;
        if (targetTrackId is null || _project.TryGetCharacterTrack(targetTrackId) is not CharacterTrack existing)
            return;

        var updated = existing with
        {
            PackId = null,
            CharacterAssetPath = spec.FilePath,
            BodyTypes = spec.BodyTypes,
            InitialTransform = existing.InitialTransform with { Scale = spec.Scale }
        };

        _commandHistory.Execute(new UpdateCharacterTrackCommand(_project, updated), allowMerge: false);
        SetStatus($"Applied imported model '{spec.DisplayName}' to '{existing.DisplayName}'.", isError: false);
    }

    private void SpawnImportedCharacterTrack(CharacterImportDialog.ImportedCharacterSpec spec)
    {
        RememberImportedCharacter(spec);
        var idx = _addedActorCounter++;
        var trackId = $"char_actor_{idx}";
        var graphId = $"graph_actor_{idx}";

        var existingCount = _project.CharacterTracks.Count;
        var side = existingCount % 2 == 0 ? -1f : 1f;
        var ring = (existingCount + 1) / 2;
        var pos = new SceneVec3(side * 1.15f * ring, 0f, -0.4f * ring);
        var yaw = side < 0f ? 20f : -20f;
        var tint = CharacterAccentPalette[existingCount % CharacterAccentPalette.Length];

        var newGraph = new SceneFlowGraph(graphId);
        newGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_stand",
            AnimationId = "builtin_starter/idle:stand_relaxed",
            Label = "Relaxed Stand",
            Position = new GraphPosition(40f, 110f),
            Parameters = new NodeParameters { DurationSeconds = 2.0f }
        });
        newGraph.SetEntryNode("n_stand");

        var newTrack = new CharacterTrack
        {
            TrackId = trackId,
            DisplayName = spec.DisplayName,
            GraphId = graphId,
            PackId = null,
            CharacterAssetPath = spec.FilePath,
            BodyTypes = spec.BodyTypes,
            StartOffsetSeconds = MathF.Round(_playbackTime, 2),
            InitialTransform = new SceneTransform(pos, yawDegrees: yaw, scale: spec.Scale),
            TintColor = tint
        };

        _activeCharacterTrackId = trackId;
        _commandHistory.Execute(new AddCharacterTrackCommand(_project, newTrack, newGraph), allowMerge: false);
        SetStatus($"Imported character '{spec.DisplayName}' ({Path.GetFileName(spec.FilePath)}).", isError: false);
    }

    private void AddScenePropFromBrowser(ScenePropKind kind)
    {
        var propIdx = _project.Props.Count + 1;
        var propId = $"prop_{kind.ToString().ToLowerInvariant()}_{propIdx}";
        while (_project.TryGetProp(propId) is not null)
            propId = $"prop_{kind.ToString().ToLowerInvariant()}_{++propIdx}";

        var offsetX = (propIdx - 1) * 0.9f;
        var prop = SceneProp.CreatePreset(
            propId,
            kind,
            new SceneTransform(new SceneVec3(offsetX, 0f, 1.5f), yawDegrees: 180f, scale: 1.0f));
        _commandHistory.Execute(new AddScenePropCommand(_project, prop), allowMerge: false);
        _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: propId));
    }

    private void PromptImportCustomProp()
    {
        if (_propFileDialog is null)
        {
            _propFileDialog = new FileDialog
            {
                Title = "Import Custom Prop (.glb / .gltf / .fbx)",
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true),
                Filters = ["*.glb, *.gltf, *.fbx ; 3D Props (glTF 2.0 / FBX)"],
                Size = new Vector2I(760, 500)
            };
            _propFileDialog.FileSelected += ImportCustomPropFromFile;
            AddChild(_propFileDialog);
        }
        else
        {
            _propFileDialog.UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        }

        _propFileDialog.PopupCentered();
    }

    private void ImportCustomPropFromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            SetStatus($"Prop file not found: {filePath}", isError: true);
            return;
        }

        var fullPath = Path.GetFullPath(filePath);
        var displayName = Path.GetFileNameWithoutExtension(fullPath);
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = $"Prop {_project.Props.Count + 1}";

        _userPropLibrary?.Upsert(fullPath, displayName, ImportedPropRole.Prop);
        SpawnCustomMeshProp(fullPath, displayName, scale: 1.0f);
        _assetBrowserPanel?.Refresh();
    }

    private void SpawnImportedPropFromLibrary(ImportedPropRecord record)
    {
        if (!File.Exists(record.FilePath))
        {
            SetStatus($"Prop file not found: {record.FilePath}", isError: true);
            return;
        }

        SpawnCustomMeshProp(record.FilePath, record.DisplayName, record.Scale);
    }

    private void SpawnCustomMeshProp(string filePath, string displayName, float scale)
    {
        var idx = _project.Props.Count + 1;
        var propId = $"prop_{idx}";
        while (_project.TryGetProp(propId) is not null)
            propId = $"prop_{++idx}";

        var offsetX = (_project.Props.Count % 2 == 0 ? 1f : -1f) * (0.9f + (_project.Props.Count / 2) * 0.8f);
        var prop = SceneProp.CreatePreset(
            propId,
            ScenePropKind.CustomMesh,
            new SceneTransform(new SceneVec3(offsetX, 0f, 1.2f), yawDegrees: 0f, scale: Math.Clamp(scale, 0.05f, 100f)),
            displayName) with
        {
            CustomAssetPath = Path.GetFullPath(filePath)
        };

        _commandHistory.Execute(new AddScenePropCommand(_project, prop), allowMerge: false);
        _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: propId));
        SetStatus($"Imported custom prop '{displayName}' ({Path.GetFileName(filePath)}).", isError: false);
    }

    private void SpawnImportedSceneryFromLibrary(ImportedPropRecord record)
    {
        if (!File.Exists(record.FilePath))
        {
            SetStatus($"Scenery file not found: {record.FilePath}", isError: true);
            return;
        }

        ImportSceneryFromFile(record.FilePath);
    }

    private void RemoveImportedPropFromLibrary(ImportedPropRecord record)
    {
        if (_userPropLibrary is not null && _userPropLibrary.Remove(record.FilePath))
        {
            _assetBrowserPanel?.Refresh();
            SetStatus($"Removed '{record.DisplayName}' from workspace imported props.", isError: false);
        }
    }

    private void RememberImportedPackArchive(string archivePath, AnimationPackManifest manifest)
    {
        if (_userPackLibrary is null || _builtinPackIds.Contains(manifest.PackId))
            return;

        _userPackLibrary.Upsert(
            archivePath,
            manifest.PackId,
            manifest.Name,
            manifest.Version,
            manifest.Animations.Count,
            manifest.Characters.Count);
        _assetBrowserPanel?.Refresh();
    }

    private void RemoveImportedPackFromLibrary(ImportedPackRecord record)
    {
        if (_userPackLibrary is null)
            return;

        var removedStore = _userPackLibrary.Remove(record.PackId) || _userPackLibrary.Remove(record.FilePath);
        var unloaded = false;
        if (!_builtinPackIds.Contains(record.PackId))
        {
            unloaded = _animationLibrary.UnregisterPack(record.PackId);
            _assetResolver.UnregisterPack(record.PackId);
        }

        if (removedStore || unloaded)
        {
            RebuildCompatibilityGraphAndRefresh();
            SetStatus($"Removed remembered pack '{record.DisplayName}' from workspace library.", isError: false);
        }
    }

    private void PromptImportScenery()
    {
        if (_sceneryFileDialog is null)
        {
            _sceneryFileDialog = new FileDialog
            {
                Title = "Import Scenery (.glb / .gltf / .fbx)",
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true),
                Filters = ["*.glb, *.gltf, *.fbx ; 3D Scenery (glTF 2.0 / FBX)"],
                Size = new Vector2I(760, 500)
            };
            _sceneryFileDialog.FileSelected += ImportSceneryFromFile;
            AddChild(_sceneryFileDialog);
        }
        else
        {
            _sceneryFileDialog.UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        }

        _sceneryFileDialog.PopupCentered();
    }

    private void ImportSceneryFromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            SetStatus($"Scenery file not found: {filePath}", isError: true);
            return;
        }

        var idx = _project.Sceneries.Count + 1;
        var sceneryId = $"scenery_{idx}";
        while (_project.TryGetScenery(sceneryId) is not null)
            sceneryId = $"scenery_{++idx}";

        var displayName = Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = $"Scenery {idx}";

        var fullPath = Path.GetFullPath(filePath);
        _userPropLibrary?.Upsert(fullPath, displayName, ImportedPropRole.Scenery);

        var scenery = new SceneScenery
        {
            SceneryId = sceneryId,
            DisplayName = displayName,
            AssetPath = fullPath,
            Transform = SceneTransform.Identity,
            Visible = true,
            HideReferenceFloor = true
        };

        _commandHistory.Execute(new AddSceneSceneryCommand(_project, scenery), allowMerge: false);
        _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: sceneryId));
        _assetBrowserPanel?.Refresh();
        SetStatus($"Imported scenery '{displayName}' ({Path.GetFileName(filePath)}).", isError: false);
    }

    private void SpawnNewCharacterTrack(PackCharacterAsset? characterAsset = null)
    {
        var idx = _addedActorCounter++;
        var trackId = $"char_actor_{idx}";
        var graphId = $"graph_actor_{idx}";

        // Place new actors in an alternating studio arc so they never overlap existing characters.
        var existingCount = _project.CharacterTracks.Count;
        var side = existingCount % 2 == 0 ? -1f : 1f;
        var ring = (existingCount + 1) / 2;
        var pos = new SceneVec3(side * 1.15f * ring, 0f, -0.4f * ring);
        var yaw = side < 0f ? 20f : -20f;
        var tint = CharacterAccentPalette[existingCount % CharacterAccentPalette.Length];

        var newGraph = new SceneFlowGraph(graphId);
        newGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_stand",
            AnimationId = "builtin_starter/idle:stand_relaxed",
            Label = "Relaxed Stand",
            Position = new GraphPosition(40f, 110f),
            Parameters = new NodeParameters { DurationSeconds = 1.4f }
        });
        newGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_wave",
            AnimationId = "builtin_starter/emote:wave_hello",
            Label = "Wave Hello",
            Position = new GraphPosition(310f, 110f)
        });
        newGraph.AddLink(new SceneFlowLink { LinkId = "l_init", FromNodeId = "n_stand", ToNodeId = "n_wave" });
        newGraph.SetEntryNode("n_stand");

        var newTrack = new CharacterTrack
        {
            TrackId = trackId,
            DisplayName = characterAsset is not null ? $"{characterAsset.Entry.DisplayName} {idx}" : $"Actor {idx}",
            GraphId = graphId,
            PackId = characterAsset?.PackId ?? "builtin_starter",
            CharacterAssetPath = characterAsset?.Entry.File ?? "characters/humanoid_mannequin.glb",
            BodyTypes = characterAsset?.Entry.BodyTypes is { Count: > 0 } bts ? bts : ["humanoid"],
            StartOffsetSeconds = MathF.Round(_playbackTime, 2),
            InitialTransform = new SceneTransform(pos, yawDegrees: yaw, scale: characterAsset?.Entry.DefaultScale ?? 1.0f),
            TintColor = tint
        };

        _activeCharacterTrackId = trackId;
        _commandHistory.Execute(new AddCharacterTrackCommand(_project, newTrack, newGraph), allowMerge: false);
    }

    private void ApplyLookbookQuickPreset(LookbookPresetId preset)
    {
        var def = LookbookPresetCatalog.Get(preset);
        if (def.Tier == RenderTier.Stylized)
            _lastStylizedPreset = preset;
        else if (def.Tier == RenderTier.RealTimePbr)
            _lastPbrPreset = preset;

        if (_project.EnvironmentTrack.DefaultPreset != preset)
            _commandHistory.Execute(new SetDefaultLookbookPresetCommand(_project, preset), allowMerge: false);
        else
            UpdateLookbookToolbarVisuals(preset);
    }

    private void FlipRenderTier()
    {
        var currentDef = LookbookPresetCatalog.Get(_project.EnvironmentTrack.DefaultPreset);
        var target = currentDef.Tier == RenderTier.Stylized ? _lastPbrPreset : _lastStylizedPreset;
        ApplyLookbookQuickPreset(target);
    }

    private void UpdateLookbookToolbarVisuals(LookbookPresetId activeDefaultPreset)
    {
        foreach (var (preset, btn) in _lookbookButtons)
            btn.ButtonPressed = preset == activeDefaultPreset;

        if (_tierFlipButton is not null)
        {
            var def = LookbookPresetCatalog.Get(activeDefaultPreset);
            _tierFlipButton.Text = def.Tier == RenderTier.Stylized
                ? Loc.T("menu.lookbook.mode_stylized_to_pbr", "Mode: Stylized -> PBR")
                : Loc.T("menu.lookbook.mode_pbr_to_stylized", "Mode: PBR -> Stylized");
        }
    }

    private void RefreshLiveViewportPreview()
    {
        if (_animationLibrary is null || _compatibilityGraph is null)
            return;

        _propStage?.SyncProps(_project);
        _sceneryStage?.SyncSceneries(_project);
        _compiledTimeline = TimelineCompiler.Compile(
            _project,
            _animationLibrary,
            _compatibilityGraph,
            _clipMetadataProvider,
            lipSyncDataProvider: _lipSyncDataProvider);
        ApplyPlaybackTime(_playbackTime);
    }

    private void ScrubToTime(float timeSeconds)
    {
        var maxDur = _compiledTimeline?.TotalDuration ?? 0f;
        _playbackTime = maxDur > 0f ? Mathf.Clamp(timeSeconds, 0f, maxDur) : 0f;
        ApplyPlaybackTime(_playbackTime);
    }

    private void ApplyPlaybackTime(float timeSeconds)
    {
        if (_compiledTimeline is null || _characterStage is null || _lookbookController is null)
            return;

        // Pass 1: Evaluate character tracks and pose all 3D skeletons to extract exact world Head/Chest bone anchors.
        var initialSample = _compiledTimeline.Evaluate(timeSeconds);
        var liveBoneAnchors = _characterStage.ApplyCharacterStates(initialSample);

        // Pass 2: Evaluate full scene with live Head/Chest bone anchors so Director Assist cameras track animated poses!
        var sample = _compiledTimeline.Evaluate(timeSeconds, liveBoneAnchors);
        _lastEvaluationSample = sample;

        if (!_pilotFreeOrbit && sample.Camera.IsTrackEnabled && sample.Camera.HasActiveShot)
            _orbitCamera?.ApplyEvaluatedCamera(sample.Camera);

        _lookbookController.Apply(sample.Environment, sample.Camera, _characterStage.EnumerateActorMeshes());
        _propStage?.ApplyLookbookStyle(sample.Environment);
        _selectionHighlight?.Update(sample, _project);

        if (_transitionGhosts is not null)
        {
            var activeCompiledChar = _activeCharacterTrackId is not null
                ? _compiledTimeline.CharacterTracks.FirstOrDefault(
                    ct => string.Equals(ct.Track.TrackId, _activeCharacterTrackId, StringComparison.Ordinal))
                : null;
            var modelPath = activeCompiledChar is not null
                ? _characterStage.ResolveCharacterModelPath(activeCompiledChar.Track)
                : null;
            _transitionGhosts.Update(
                activeCompiledChar,
                modelPath,
                sample.TimeSeconds,
                _graphController?.SelectedNodeId,
                _activeLayerId);
        }

        if (_scrubSlider is not null)
        {
            _suppressScrubSignal = true;
            _scrubSlider.Value = sample.TimeSeconds;
            _suppressScrubSignal = false;
        }

        if (_timeLabel is not null)
            _timeLabel.Text = $"{sample.TimeSeconds:0.00}s / {_compiledTimeline.TotalDuration:0.00}s";

        _sequencerPanel?.SetPlayheadTime(sample.TimeSeconds, sample.FrameIndex);
        UpdateActiveReadout(sample);
    }

    private void UpdateActiveReadout(TimelineEvaluationSample sample)
    {
        if (_activeReadoutLabel is null)
            return;

        var charSummary = "No active character";
        if (_activeCharacterTrackId is not null &&
            sample.CharactersByTrackId.TryGetValue(_activeCharacterTrackId, out var charState))
        {
            if (charState.PoseSample?.Primary is SegmentSample primary)
            {
                charSummary = charState.PoseSample.Secondary is SegmentSample secondary
                    ? $"{charState.DisplayName}: Crossfade ({charState.PoseSample.BlendWeight * 100f:0}%) {primary.Segment.Clip.Clip} -> {secondary.Segment.Clip.Clip}"
                    : $"{charState.DisplayName}: {primary.Segment.Clip.Clip} [{primary.Segment.Role}]";
            }
            else
            {
                charSummary = $"{charState.DisplayName}: Standby";
            }
        }

        var camSummary = _pilotFreeOrbit || !sample.Camera.IsTrackEnabled
            ? "Cam: Free Orbit"
            : sample.Camera.HasActiveShot && sample.Camera.Preset is DirectorShotPreset preset
                ? $"Cam: {CameraShot.GetPresetDisplayName(preset)} [{sample.Camera.TargetBone}]"
                : "Cam: Unassigned";

        var envDef = LookbookPresetCatalog.Get(sample.Environment.ActivePreset);
        var ghostTag = _transitionGhosts is { LastActiveSummary.Length: > 0 }
            ? $" | {_transitionGhosts.LastActiveSummary}"
            : string.Empty;
        var audioTag = sample.ActiveAudioClips.Count > 0
            ? $" | Audio: {sample.ActiveAudioClips.Count} active"
            : string.Empty;

        var lipSyncTag = string.Empty;
        if (_activeCharacterTrackId is not null &&
            sample.CharactersByTrackId.TryGetValue(_activeCharacterTrackId, out var activeLipState) &&
            activeLipState.LipSyncPose is { IsActive: true } activeLip)
        {
            lipSyncTag = $" | LipSync: {activeLip.ActiveViseme}";
        }

        _activeReadoutLabel.Text = $"{charSummary}  |  {camSummary}  |  Look: {envDef.DisplayName}{ghostTag}{audioTag}{lipSyncTag}";
    }

    private void ToggleViewportCameraPilot()
    {
        _pilotFreeOrbit = !_pilotFreeOrbit;
        if (_pilotFreeOrbit)
        {
            _orbitCamera?.SyncFromCamera();
        }
        else
        {
            if (!_project.CameraTrack.Enabled)
                _commandHistory.Execute(new SetCameraTrackEnabledCommand(_project, true), allowMerge: false);
            ApplyPlaybackTime(_playbackTime);
        }

        UpdateCameraModeButton();
        _sequencerPanel?.SetCameraFollowToggleVisual(!_pilotFreeOrbit && _project.CameraTrack.Enabled);
    }

    private void UpdateCameraModeButton()
    {
        if (_cameraModeButton is null)
            return;

        var followingDirector = !_pilotFreeOrbit && _project.CameraTrack.Enabled;
        _cameraModeButton.Text = followingDirector
            ? Loc.T("transport.cam_director", "Cam: Director (C)")
            : Loc.T("transport.cam_free_orbit", "Cam: Free Orbit (C)");
    }

    private (SceneVec3 Position, SceneVec3 Target, float FovDegrees) CaptureViewportCameraState()
    {
        if (_orbitCamera is null)
            return (new SceneVec3(0f, 1.6f, 4.0f), new SceneVec3(0f, 1.1f, 0f), 50f);

        var p = _orbitCamera.Camera.GlobalPosition;
        var t = _orbitCamera.Target;
        return (new SceneVec3(p.X, p.Y, p.Z), new SceneVec3(t.X, t.Y, t.Z), _orbitCamera.Camera.Fov);
    }

    private void TogglePlayPause()
    {
        _isPlaying = !_isPlaying;
        UpdateTransportUi();
    }

    private void UpdateTransportUi()
    {
        if (_playPauseButton is not null)
            _playPauseButton.Text = _isPlaying ? Loc.T("transport.pause", "Pause") : Loc.T("transport.play", "Play");
    }

    private void UpdateUndoRedoButtons()
    {
        if (_undoButton is not null)
        {
            _undoButton.Disabled = !_commandHistory.CanUndo;
            _undoButton.TooltipText = _commandHistory.CanUndo
                ? Loc.FormatFallback("menu.edit.undo_tooltip", "Undo: {0} (Ctrl/Cmd+Z)", _commandHistory.UndoDescription)
                : Loc.T("menu.edit.nothing_to_undo", "Nothing to undo");
        }

        if (_redoButton is not null)
        {
            _redoButton.Disabled = !_commandHistory.CanRedo;
            _redoButton.TooltipText = _commandHistory.CanRedo
                ? Loc.FormatFallback("menu.edit.redo_tooltip", "Redo: {0} (Ctrl/Cmd+Y)", _commandHistory.RedoDescription)
                : Loc.T("menu.edit.nothing_to_redo", "Nothing to redo");
        }
    }

    private void SetStatus(string text, bool isError)
    {
        if (_statusLabel is null)
            return;

        _statusLabel.Text = text;
        _statusLabel.Modulate = isError
            ? new Color(0.98f, 0.45f, 0.45f)
            : new Color(0.58f, 0.92f, 0.72f);
    }

    private async void RunCliRenderAndQuit(CliRenderParseResult parsed)
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        if (!parsed.IsValid || parsed.Request is null)
        {
            foreach (var err in parsed.Errors)
                GD.PushError($"CLI --render argument error: {err}");
            GetTree().Quit(2);
            return;
        }

        if (_sceneRenderer is null || _packageController is null)
        {
            GD.PushError("CLI --render aborted: workspace renderer or packager failed to initialize.");
            GetTree().Quit(1);
            return;
        }

        var request = parsed.Request;
        var useStarterDemo = string.Equals(request.ProjectArchivePath, "demo", StringComparison.OrdinalIgnoreCase) &&
                             !File.Exists(request.ProjectArchivePath);

        if (!useStarterDemo)
        {
            if (!_packageController.OpenProjectFromPath(request.ProjectArchivePath))
            {
                GD.PushError($"CLI --render failed: could not open project archive '{request.ProjectArchivePath}'.");
                GetTree().Quit(1);
                return;
            }
        }

        if (_compiledTimeline is null || _compiledTimeline.HasErrors)
        {
            var errSummary = _compiledTimeline is null
                ? "No compiled timeline available."
                : string.Join("; ", _compiledTimeline.Diagnostics
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => d.Message));
            GD.PushError($"CLI --render failed: timeline compilation error(s): {errSummary}");
            GetTree().Quit(1);
            return;
        }

        GD.Print(
            $"CLI render starting: '{request.ProjectArchivePath}' -> '{request.Settings.OutputPath}' " +
            $"({request.Settings.OutputKind}, {request.Settings.Width}x{request.Settings.Height} @ {request.Settings.FramesPerSecond} fps).");

        var result = await _sceneRenderer.RenderAsync(
            _compiledTimeline,
            request.Settings,
            progress =>
            {
                if (progress.CompletedFrames == 1 ||
                    progress.CompletedFrames == progress.TotalFrames ||
                    progress.CompletedFrames % Math.Max(1, request.Settings.FramesPerSecond) == 0)
                {
                    GD.Print($"CLI render progress: {progress.CompletedFrames}/{progress.TotalFrames} (t={progress.TimestampSeconds:0.00}s)");
                }
            });

        if (!result.Succeeded)
        {
            GD.PushError($"CLI render failed: {result.ErrorMessage}");
            GetTree().Quit(1);
            return;
        }

        var avgFps = result.ElapsedSeconds > 0.001 ? result.FramesRendered / result.ElapsedSeconds : 0.0;
        var codecTag = !string.IsNullOrWhiteSpace(result.ActiveVideoCodec) ? $", {result.ActiveVideoCodec}" : string.Empty;
        GD.Print($"CLI render complete: {result.FramesRendered} frame(s) in {result.ElapsedSeconds:0.00}s ({avgFps:0.0} fps{codecTag}) -> {result.OutputPath}");
        GetTree().Quit(0);
    }

    private static string ResolveConfigFilePath(string fileName) => AppPaths.GetConfigFilePath(fileName);

    private static string ResolveGodotUserDataFilePath(string fileName)
    {
        try
        {
            return ProjectSettings.GlobalizePath($"user://{fileName}");
        }
        catch (Exception)
        {
            return Path.Combine(Path.GetTempPath(), AppPaths.AppDirectoryName, fileName);
        }
    }

    private SceneProject CreateEmptySceneProject()
    {
        var defaultFps = _appSettingsStore?.Current.DefaultProjectFps ?? 30;
        var defaultLookbook = _appSettingsStore?.Current.DefaultLookbookPreset ?? LookbookPresetId.SoftStudioPbr;
        var project = new SceneProject("untitled_scene", "Untitled Scene", frameRate: defaultFps);

        var actorGraph = new SceneFlowGraph("graph_actor_1");
        actorGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_idle",
            AnimationId = "builtin_starter/idle:stand_relaxed",
            Label = "Relaxed Stand",
            Position = new GraphPosition(60, 120),
            Parameters = new NodeParameters { DurationSeconds = 2.0f }
        });
        actorGraph.SetEntryNode("n_idle");

        project.AddCharacterTrack(
            new CharacterTrack
            {
                TrackId = "char_actor_1",
                DisplayName = "Actor 1",
                GraphId = "graph_actor_1",
                StartOffsetSeconds = 0.0f,
                InitialTransform = new SceneTransform(new SceneVec3(0f, 0f, 0f), yawDegrees: 0f, scale: 1.0f),
                TintColor = CharacterAccentPalette[0]
            },
            actorGraph);

        project.SetDefaultLookbookPreset(defaultLookbook);
        return project;
    }

    private void ApplyAppSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (_sceneViewport is not null)
        {
            _sceneViewport.Msaa3D = settings.ViewportMsaa switch
            {
                ViewportMsaaLevel.Off => Godot.Viewport.Msaa.Disabled,
                ViewportMsaaLevel.Msaa4x => Godot.Viewport.Msaa.Msaa4X,
                ViewportMsaaLevel.Msaa8x => Godot.Viewport.Msaa.Msaa8X,
                _ => Godot.Viewport.Msaa.Msaa2X
            };
        }

        if (!_isHeadless)
        {
            try
            {
                DisplayServer.WindowSetVsyncMode(
                    settings.VSyncEnabled
                        ? DisplayServer.VSyncMode.Enabled
                        : DisplayServer.VSyncMode.Disabled);
                Engine.MaxFps = settings.ViewportMaxFps;
            }
            catch (Exception)
            {
                // Ignore display server errors in restricted environments.
            }
        }

        if (_sequencerPanel is not null)
            _sequencerPanel.InvertScrollAxes = settings.InvertTimelineScroll;

        if (_propStage is not null)
            _propStage.ShowAnchorGizmos = settings.ShowPropAnchorGizmos;

        if (_sceneRenderer is not null)
            _sceneRenderer.UncapFpsDuringExport = settings.UncapFpsDuringExport;

        if (_packageController is not null)
            _packageController.UseNativeFileDialogs = settings.UseNativeFileDialogs;

        _exportDialog?.ApplyAppSettings(settings);
        Loc.SetLocale(settings.LocaleCode);
    }

    private void OnSettingsRestartRequested()
    {
        void Relaunch()
        {
            try
            {
                var exePath = OS.GetExecutablePath();
                string[] args = OS.HasFeature("standalone")
                    ? []
                    : ["--path", ProjectSettings.GlobalizePath("res://")];
                OS.CreateProcess(exePath, args);
                GetTree().Quit(0);
            }
            catch (Exception ex)
            {
                SetStatus($"Could not relaunch automatically ({ex.Message}). Please close and reopen Modular Render.", isError: true);
            }
        }

        var confirmOnExit = _appSettingsStore?.Current.ConfirmUnsavedOnExit ?? true;
        if (!_isHeadless && _hasActiveUserSession && _isProjectDirty && confirmOnExit)
        {
            _settingsOverlay?.HideSettings();
            ConfirmDiscardUnsavedChanges(Relaunch);
        }
        else
        {
            Relaunch();
        }
    }

    private SceneProject LoadStarterDemoProject()
    {
        var demoPath = BuiltinPackLocator.FindStarterDemoProjectPath();
        if (demoPath is not null)
        {
            var result = ProjectPackager.LoadFromArchive(demoPath, _animationLibrary, _assetResolver);
            if (result.IsSuccess && result.Project is not null)
                return result.Project;

            GD.PushWarning($"Failed to load starter demo '{demoPath}': {string.Join("; ", result.Errors)}. Falling back to empty scene.");
        }
        else
        {
            GD.PushWarning($"Starter demo project '{BuiltinPackLocator.StarterDemoFileName}' not found under assets/examples/. Falling back to empty scene.");
        }

        return CreateEmptySceneProject();
    }

    private static string ResolveFilesRelativeFallbackBase()
    {
        var packsDir = BuiltinPackLocator.FindBuiltinPacksDirectory();
        if (!string.IsNullOrWhiteSpace(packsDir))
        {
            var assetsDir = Directory.GetParent(packsDir)?.FullName;
            var repoOrAppRoot = !string.IsNullOrWhiteSpace(assetsDir) ? Directory.GetParent(assetsDir)?.FullName : null;
            if (!string.IsNullOrWhiteSpace(repoOrAppRoot))
                return repoOrAppRoot;
        }

        var exeDir = OS.GetExecutablePath().GetBaseDir();
        return !string.IsNullOrWhiteSpace(exeDir) ? exeDir : System.Environment.CurrentDirectory;
    }

    private RagdollWorldColliderSet BuildRagdollWorldColliders()
    {
        var propsFingerprint = ScenePropColliderExtractor.ComputePropsFingerprint(_project.Props);
        var (sceneryTris, sceneryFingerprint) = _sceneryStage?.GetCollisionTriangles()
            ?? (Array.Empty<RagdollTriangleCollider>(), string.Empty);
        var combinedFingerprint = $"{propsFingerprint}||{sceneryFingerprint}";

        if (_cachedRagdollColliders is not null &&
            string.Equals(_cachedRagdollColliders.Fingerprint, combinedFingerprint, StringComparison.Ordinal))
        {
            return _cachedRagdollColliders;
        }

        var propBoxes = ScenePropColliderExtractor.ExtractPropColliders(_project.Props);
        _cachedRagdollColliders = new RagdollWorldColliderSet(propBoxes, sceneryTris, combinedFingerprint);
        return _cachedRagdollColliders;
    }
}
