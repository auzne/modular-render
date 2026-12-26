using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularRender.App.Export;
using ModularRender.App.Plugins;
using ModularRender.App.Rigging;
using ModularRender.App.UI;
using ModularRender.App.Viewport;
using ModularRender.Core.Animations;
using ModularRender.Core.Audio;
using ModularRender.Core.Commands;
using ModularRender.Core.Export;
using ModularRender.Core.Graph;
using ModularRender.Core.Marketplace;
using ModularRender.Core.Native;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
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

    private CompatibilityGraph? _compatibilityGraph;
    private GltfClipMetadataProvider? _clipMetadataProvider;
    private GltfPoseContinuityProvider? _poseContinuityProvider;
    private FileLipSyncDataProvider? _lipSyncDataProvider;
    private AudioWaveformProvider? _audioWaveformProvider;
    private OrbitCameraRig? _orbitCamera;
    private CharacterStageController? _characterStage;
    private PropStageController? _propStage;
    private SceneryStageController? _sceneryStage;
    private LightStageController? _lightStage;
    private SelectionHighlightController? _selectionHighlight;
    private ViewportTransformController? _viewportTransform;
    private PathSplineViewportController? _pathSplineViewport;
    private TransitionGhostController? _transitionGhosts;
    private TimelineEvaluationSample? _lastEvaluationSample;
    private FileDialogCoordinator? _fileDialogs;
    private string? _pendingReplaceLiquidCachePropId;
    private FolderImportResultsDialog? _folderImportResultsDialog;
    private ConfirmationDialog? _textPromptDialog;
    private Label? _textPromptLabel;
    private LineEdit? _textPromptEdit;
    private Action<string>? _textPromptOnConfirm;

    private enum DirectoryImportScope
    {
        All,
        Characters,
        PropsAndScenery,
        AnimationsAndPacks
    }

    private const string UserMmdMotionsPackId = "user_mmd_motions";
    private LookbookViewportController? _lookbookController;
    private PostFxViewportController? _postFxController;
    private CustomShaderStageController? _customShaderStage;
    private AnimationGraphController? _graphController;
    private CompatibilityMapPanel? _compatibilityPanel;
    private AssetBrowserPanel? _assetBrowserPanel;
    private PackCreatorDialog? _packCreatorDialog;
    private CharacterImportDialog? _characterImportDialog;
    private BoneRemapperDialog? _boneRemapperDialog;
    private MotionImportDialog? _motionImportDialog;
    private WebcamMocapDialog? _webcamMocapDialog;
    private SaveScenePrefabDialog? _saveScenePrefabDialog;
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
    private UserMotionLibrary? _userMotionLibrary;
    private UserScenePrefabLibrary? _userScenePrefabLibrary;
    private AppSettingsStore? _appSettingsStore;
    private KeyboardShortcutMap _shortcuts = KeyboardShortcutMap.Default;
    private SubViewport? _sceneViewport;
    private SubViewportContainer? _viewportContainer;
    private ProjectLauncherOverlay? _launcherOverlay;
    private AppSettingsOverlay? _settingsOverlay;
    private ThemeEditorDialog? _themeEditorDialog;
    private PluginManagerService? _pluginManager;
    private MarketplaceCatalogClient? _marketplaceClient;
    private CommunityMarketplaceDialog? _communityMarketplaceDialog;
    private ProjectDoctorDialog? _projectDoctorDialog;
    private CommandPaletteOverlay? _commandPalette;
    private WindowChromeController? _windowChrome;
    private PanelContainer? _topBar;
    private PanelContainer? _transportPanel;
    private Button? _fullscreenButton;
    private PanelContainer? _fullscreenHudPill;
    private Button? _fullscreenHudExitButton;
    private bool _isViewportFullscreen;
    private bool _fullscreenTransportVisible = true;
    private Label? _topBarTitleLabel;
    private VSeparator? _topBarTitleSeparator;
    private MenuButton? _lookbookMenuButton;
    private MenuButton? _fileMenuButton;
    private MenuButton? _viewMenuButton;
    private bool _compactTopBarButtons;
    private bool _compactTransportControls;
    private bool _ultraCompactTransportControls;
    private WorkspacePackageController? _packageController;
    private DeterministicSceneRenderer? _sceneRenderer;
    private OfflineCyclesRenderer? _cyclesRenderer;
    private ExportRenderDialog? _exportDialog;
    private BatchRenderQueueRunner? _batchRenderRunner;
    private BatchRenderQueueDialog? _batchRenderQueueDialog;
    private Scene3DExporter? _scene3DExporter;
    private Export3DSceneDialog? _export3DDialog;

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
    private Button? _settingsButton;
    private Button? _commandPaletteButton;
    private Label? _statusLabel;
    private bool _lastStatusWasError;
    private Button? _playPauseButton;
    private Button? _restartButton;
    private CheckBox? _loopCheck;
    private CheckBox? _ghostsCheck;
    private Button? _cameraModeButton;
    private Button? _resetOrbitButton;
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
    private string _appVersion = "1.15.1";
    private bool _isHeadless;
    private bool _isCliBatchMode;
    private bool _disableVSync;
    private AutoSaveCoordinator? _autoSaveCoordinator;
    private string _cleanProjectJson = string.Empty;
    private bool _isProjectDirty;
    private ConfirmationDialog? _unsavedDialog;
    private Action? _pendingActionAfterSavePrompt;
    private bool _awaitingSaveBeforePendingAction;

    public MainWorkspace()
    {
        _rigAdapter = new CompositeCharacterRigAdapter(
            _gltfRigAdapter,
            new MmdCharacterRigAdapter(_gltfRigAdapter),
            new ColladaCharacterRigAdapter(_gltfRigAdapter));
    }

    public override void _Ready()
    {
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        _appSettingsStore = new AppSettingsStore(
            ResolveConfigFilePath("app_settings.json"),
            ResolveGodotUserDataFilePath("override.cfg"));
        FileDialogHelper.GlobalUseNativeFileDialogsProvider =
            () => _appSettingsStore?.Current.UseNativeFileDialogs ?? true;
        _fileDialogs = new FileDialogCoordinator(
            this,
            _isHeadless,
            () => _appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        var appSettings = _appSettingsStore.Load();
        if (!_isHeadless)
            _appSettingsStore.SyncGodotOverrideCfg();

        Loc.Initialize(appSettings.LocaleCode);
        var loadedThemes = WorkspaceThemeManager.LoadUserThemes(AppPaths.GetUserThemesDirectory());
        foreach (var themeWarning in loadedThemes.Warnings)
            GD.PushWarning($"[Themes] {themeWarning}");

        if (!WorkspaceThemeManager.SetTheme(appSettings.ThemeId, this))
            WorkspaceThemeManager.SetTheme(WorkspaceThemeManager.DarkThemeId, this);
        WorkspaceThemeManager.ThemeChanged += OnWorkspaceThemeChanged;

        _appVersion = ProjectSettings.GetSetting("application/config/version", "1.15.1").AsString();
        GD.Print($"Modular Render v{_appVersion} initialized (ModularAnimation schema v{ModularAnimation.CurrentSchemaVersion}).");

        var nativeCaps = NativeModuleRuntime.Initialize();
        var gdExtLoaded = ClassDB.ClassExists("MrNativeRuntime");
        if (nativeCaps.IsLoaded)
            GD.Print($"Native C++ GDExtension ready ({nativeCaps.BuildInfo}, ClassDB={gdExtLoaded}).");
        else
            GD.Print($"Native C++ GDExtension not present; using managed C# SPH fallback & FFmpeg CLI (ClassDB={gdExtLoaded}).");

        string[] cliArgs = [.. OS.GetCmdlineUserArgs(), .. OS.GetCmdlineArgs()];
        var cliCommands = CliStartupCommands.Parse(cliArgs);
        var isCliBatchMode = cliCommands.IsBatchMode;
        _isCliBatchMode = isCliBatchMode;
        _disableVSync = cliCommands.DisableVSync;

        if (!_isHeadless && !isCliBatchMode)
            GetTree().AutoAcceptQuit = false;

        InitializeWorkspace(
            _appVersion,
            showStartupLauncher: !isCliBatchMode && !_isHeadless && appSettings.ShowLauncherOnStartup);

        if (isCliBatchMode)
        {
            _isPlaying = false;
            var cliRunner = new CliRunner(
                this,
                getPackageController: () => _packageController,
                getCompiledTimeline: () => _compiledTimeline,
                getSceneRenderer: () => _sceneRenderer,
                getCyclesRenderer: () => _cyclesRenderer,
                getScene3DExporter: () => _scene3DExporter,
                getBatchRenderRunner: () => _batchRenderRunner,
                getAppSettings: () => _appSettingsStore?.Current);
            cliRunner.TryDispatchAndQuit(cliCommands);
        }
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= OnWorkspaceThemeChanged;
        _pluginManager?.Dispose();
        _marketplaceClient?.Dispose();
        _customShaderStage?.Dispose();
        _postFxController?.Dispose();
        _lookbookController?.Dispose();
        _propStage?.Dispose();
    }

    public override void _Notification(int what)
    {
        if (what == (int)NotificationWMCloseRequest)
            RequestCloseWindow();
    }

    private void RequestCloseWindow()
    {
        var confirmOnExit = _appSettingsStore?.Current.ConfirmUnsavedOnExit ?? true;
        if (_isHeadless || !_hasActiveUserSession || !_isProjectDirty || !confirmOnExit)
        {
            _autoSaveCoordinator?.PerformCleanShutdown();
            GetTree().Quit(0);
            return;
        }

        ConfirmDiscardUnsavedChanges(() =>
        {
            _autoSaveCoordinator?.PerformCleanShutdown();
            GetTree().Quit(0);
        });
    }

    public override void _Process(double delta)
    {
        TickAutoSave(delta);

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
            if (DialogEscapeHelper.HasVisibleChildWindow(_settingsOverlay))
                return;

            if (_settingsOverlay.TryHandleShortcutCaptureKey(keyEvent))
            {
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.IsCommandOrControlPressed() && keyEvent.Keycode == Key.F)
            {
                _settingsOverlay.FocusSearchInput();
                GetViewport().SetInputAsHandled();
            }
            else if (keyEvent.Keycode == Key.Escape &&
                     !keyEvent.CtrlPressed && !keyEvent.AltPressed && !keyEvent.ShiftPressed && !keyEvent.MetaPressed)
            {
                if (!_settingsOverlay.TryClearSearchOnEscape())
                    _settingsOverlay.HideSettings();
                GetViewport().SetInputAsHandled();
            }

            return;
        }

        if (_launcherOverlay is { Visible: true })
        {
            if (!DialogEscapeHelper.HasVisibleChildWindow(this) &&
                keyEvent.Keycode == Key.Escape &&
                !keyEvent.CtrlPressed && !keyEvent.AltPressed && !keyEvent.ShiftPressed && !keyEvent.MetaPressed &&
                _launcherOverlay.TryDismissOnEscape())
            {
                GetViewport().SetInputAsHandled();
            }

            return;
        }

        if (_commandPalette is { Visible: true })
        {
            if (GodotKeyBindingHelper.TryFromKeyEvent(keyEvent, out var paletteChord) &&
                _shortcuts.Matches(ShortcutActionIds.CommandPalette, paletteChord))
            {
                _commandPalette.HidePalette();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (_commandPalette.HandleKeyInput(keyEvent))
                GetViewport().SetInputAsHandled();

            return;
        }

        if (IsModalUiActive())
            return;

        if (_pathSplineViewport is { IsDragging: true } && _pathSplineViewport.HandleKeyInput(keyEvent))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (_viewportTransform is { IsActive: true } && _viewportTransform.HandleKeyInput(keyEvent))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (keyEvent.Keycode == Key.Escape &&
            !keyEvent.CtrlPressed && !keyEvent.AltPressed && !keyEvent.ShiftPressed && !keyEvent.MetaPressed &&
            !_isViewportFullscreen &&
            DialogEscapeHelper.TryCloseTopmostVisibleDialog(this))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (TryDispatchWorkspaceShortcut(keyEvent))
            GetViewport().SetInputAsHandled();
    }

    private bool IsModalUiActive()
    {
        if (_launcherOverlay is { Visible: true } ||
            _settingsOverlay is { Visible: true } ||
            _commandPalette is { Visible: true })
        {
            return true;
        }

        return HasVisibleModalWindow(this);
    }

    private static bool HasVisibleModalWindow(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            if (child is Window win && win.Visible && win.Exclusive)
                return true;

            if (child.GetChildCount() > 0 && HasVisibleModalWindow(child))
                return true;
        }

        return false;
    }
}
