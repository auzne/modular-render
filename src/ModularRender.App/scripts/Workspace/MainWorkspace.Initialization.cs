using System;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.Export;
using ModularRender.App.Plugins;
using ModularRender.App.Rigging;
using ModularRender.App.UI;
using ModularRender.App.Viewport;
using ModularRender.Core.Audio;
using ModularRender.Core.Compiler;
using ModularRender.Core.Export;
using ModularRender.Core.Graph;
using ModularRender.Core.Marketplace;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Plugins;
using ModularRender.Core.Rigging;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;

namespace ModularRender.App;

public partial class MainWorkspace
{
    private void InitializeWorkspace(string appVersion, bool showStartupLauncher)
    {
        var rootVBox = GetNode<VBoxContainer>("RootVBox");
        rootVBox.AddThemeConstantOverride("separation", 0);
        rootVBox.GrowHorizontal = GrowDirection.End;
        rootVBox.GrowVertical = GrowDirection.End;
        rootVBox.ClipContents = true;
        var topBar = GetNode<PanelContainer>("RootVBox/TopBar");
        _topBar = topBar;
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
        var sceneNodeGraph = GetNode<GraphEdit>("RootVBox/MainVSplit/TopHSplit/NodeGraph");
        var nodeGraph = new SceneFlowGraphEdit { Name = "NodeGraph" };
        nodeGraph.ShortcutMapProvider = () => _shortcuts;

        // 1. Setup 3D Orbit + Director Camera Rig & Lookbook Studio Controller
        _orbitCamera = new OrbitCameraRig(camera)
        {
            ShortcutMapProvider = () => _shortcuts
        };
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
        _orbitCamera.RightClicked += OnViewportRightClicked;
        InitializeViewportContextMenu(viewportContainer, sceneViewport);

        viewportContainer.FocusMode = FocusModeEnum.Click;
        viewportContainer.GuiInput += @event =>
        {
            if (IsModalUiActive())
                return;

            if (_viewportTransform is not { IsActive: true } &&
                _pathSplineViewport?.HandleViewportGuiInput(@event) == true)
            {
                viewportContainer.AcceptEvent();
                return;
            }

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
        _lookbookController.SkyboxLoadWarning += msg => SetStatus(msg, isError: true);

        // 2. Wrap ViewportContainer + Transport Bar inside ViewportPanel
        viewportPanel.RemoveChild(viewportContainer);
        var viewportVBox = new VBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        viewportVBox.AddThemeConstantOverride("separation", 0);
        viewportPanel.AddChild(viewportVBox);
        viewportContainer.SizeFlagsVertical = SizeFlags.ExpandFill;
        viewportContainer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        viewportVBox.AddChild(viewportContainer);
        BuildFullscreenHudOverlay(viewportContainer);
        viewportVBox.AddChild(BuildTransportBar());

        // 3. Build Chrome-style Integrated Window Chrome & Top Toolbar
        _windowChrome = new WindowChromeController();
        _windowChrome.CloseRequested += RequestCloseWindow;
        BuildTopToolbar(topBar, appVersion);

        // 4. Load Optional Built-in Packs (if present alongside the app; otherwise assets are fetched via Community Marketplace or local imports)
        var starterPackDir = BuiltinPackLocator.FindStarterPackDirectory();
        var humanoidPath = BuiltinPackLocator.FindStarterHumanoidPath();
        string? defaultPackId = null;

        if (starterPackDir is not null)
        {
            var loadResult = AnimationPackLoader.LoadFromDirectory(starterPackDir);
            if (loadResult.IsSuccess && loadResult.Manifest is not null)
            {
                _animationLibrary.RegisterPack(loadResult.Manifest);
                _assetResolver.RegisterDirectoryPack(loadResult.Manifest.PackId, starterPackDir);
                _builtinPackIds.Add(loadResult.Manifest.PackId);
                defaultPackId = loadResult.Manifest.PackId;
            }
            else
            {
                var err = Loc.Format("app.starter_pack_failed", string.Join("; ", loadResult.Errors));
                GD.PushWarning(err);
            }
        }

        // Auto-load any additional built-in CC0 packs located under assets/builtin-packs/.
        foreach (var extraPackDir in BuiltinPackLocator.FindAllBuiltinPackDirectories())
        {
            if (starterPackDir is not null &&
                string.Equals(Path.GetFullPath(extraPackDir), Path.GetFullPath(starterPackDir), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var extraResult = AnimationPackLoader.LoadFromDirectory(extraPackDir);
            if (!extraResult.IsSuccess || extraResult.Manifest is null)
            {
                GD.PushWarning($"Skipped built-in pack '{extraPackDir}': {string.Join("; ", extraResult.Errors)}");
                continue;
            }

            _animationLibrary.RegisterOrReplacePack(extraResult.Manifest);
            _assetResolver.RegisterDirectoryPack(extraResult.Manifest.PackId, extraPackDir);
            _builtinPackIds.Add(extraResult.Manifest.PackId);
            defaultPackId ??= extraResult.Manifest.PackId;
        }

        // Auto-load remembered user-imported animation packs (.mrpack / .mranim) across sessions.
        _userPackLibrary = new UserPackLibrary(ResolveConfigFilePath("imported_packs.json"));
        foreach (var rememberedPack in _userPackLibrary.Entries)
        {
            if (!rememberedPack.Enabled || _builtinPackIds.Contains(rememberedPack.PackId) || !File.Exists(rememberedPack.FilePath))
                continue;

            var importedPackResult = AnimationPackLoader.LoadFromArchive(rememberedPack.FilePath, verifyReferencedFiles: true);
            if (!importedPackResult.IsSuccess || importedPackResult.Manifest is null)
            {
                GD.PushWarning($"Skipped remembered pack '{rememberedPack.FilePath}': {string.Join("; ", importedPackResult.Errors)}");
                continue;
            }

            var manifestToRegister = !string.IsNullOrWhiteSpace(rememberedPack.DisplayName) &&
                                     !string.Equals(rememberedPack.DisplayName, importedPackResult.Manifest.Name, StringComparison.Ordinal)
                ? importedPackResult.Manifest with { Name = rememberedPack.DisplayName }
                : importedPackResult.Manifest;

            _animationLibrary.RegisterOrReplacePack(manifestToRegister);
            _assetResolver.RegisterArchivePack(manifestToRegister.PackId, rememberedPack.FilePath);
        }

        // Auto-load remembered standalone MMD poses (.vpd) and motions (.vmd) across sessions.
        _userMotionLibrary = new UserMotionLibrary(ResolveConfigFilePath("imported_motions.json"));
        SyncUserMotionsPackIntoLibrary();

        _compatibilityGraph = CompatibilityGraph.Build(_animationLibrary);
        _clipMetadataProvider = new GltfClipMetadataProvider(_gltfRigAdapter, _assetResolver);
        _poseContinuityProvider = new GltfPoseContinuityProvider(_gltfRigAdapter, _animationLibrary, _assetResolver);
        _lipSyncDataProvider = new FileLipSyncDataProvider(_assetResolver, defaultPackId);
        _audioWaveformProvider = new AudioWaveformProvider(
            _assetResolver,
            defaultPackId,
            () => _appSettingsStore?.Current.FfmpegExecutablePath);
        _audioWaveformProvider.WaveformReady += _ => CallDeferred(nameof(RedrawSequencerAfterWaveformReady));
        _characterStage = new CharacterStageController(sceneViewport, _rigAdapter, _assetResolver, humanoidPath);
        _propStage = new PropStageController(sceneViewport);
        _propStage.LoadWarning += msg => SetStatus(msg, isError: true);
        _sceneryStage = new SceneryStageController(sceneViewport, _assetResolver, referenceFloor);
        _sceneryStage.LoadWarning += msg => SetStatus(msg, isError: true);
        _lightStage = new LightStageController(sceneViewport);
        _postFxController = new PostFxViewportController(sceneViewport);
        _postFxController.LutLoadWarning += msg => SetStatus(msg, isError: true);
        _customShaderStage = new CustomShaderStageController(sceneViewport);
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
            sceneryStage: _sceneryStage,
            isPlaybackRunning: () => _isPlaying,
            reportStatus: SetStatus,
            getPlayheadTime: () => _playbackTime,
            lightStage: _lightStage);
        _viewportTransform.ShortcutMapProvider = () => _shortcuts;
        _viewportTransform.MultiSelectionProvider = () => _sequencerPanel?.SelectedObjects ?? [];
        _viewportTransform.ToggleSelectItem = sel => _sequencerPanel?.ToggleObjectInSelection(sel);
        _pathSplineViewport = new PathSplineViewportController(
            viewportContainer,
            sceneViewport,
            camera,
            _commandHistory,
            getProject: () => _project,
            getSelection: () => _sequencerPanel?.CurrentSelection ?? default,
            selectItem: sel => _sequencerPanel?.SelectItem(sel),
            refreshLiveViewport: RefreshLiveViewportPreview,
            isPlaybackRunning: () => _isPlaying,
            reportStatus: SetStatus,
            getPlayheadTime: () => _playbackTime);
        _transitionGhosts = new TransitionGhostController(sceneViewport, _rigAdapter, _assetResolver);

        _recentProjects = new RecentProjectsStore(ResolveConfigFilePath("recent_projects.json"));
        _userCharacterLibrary = new UserCharacterLibrary(ResolveConfigFilePath("imported_characters.json"));
        _userPropLibrary = new UserPropLibrary(ResolveConfigFilePath("imported_props.json"));
        _userScenePrefabLibrary = new UserScenePrefabLibrary(ResolveConfigFilePath("scene_prefabs.json"));

        _sceneRenderer = new DeterministicSceneRenderer(
            this,
            sceneViewport,
            camera,
            _orbitCamera,
            _characterStage,
            _lookbookController,
            _transitionGhosts,
            _propStage,
            _selectionHighlight,
            _sceneryStage,
            _customShaderStage,
            () => _project,
            _pathSplineViewport,
            _lightStage,
            _postFxController);
        _scene3DExporter = new Scene3DExporter(
            this,
            camera,
            _orbitCamera,
            _characterStage,
            _lookbookController,
            _propStage,
            _sceneryStage,
            () => _project);
        _cyclesRenderer = new OfflineCyclesRenderer(
            _scene3DExporter,
            _sceneryStage,
            () => _project,
            _assetResolver);
        _exportDialog = new ExportRenderDialog(
            _sceneRenderer,
            () => _compiledTimeline,
            SetStatus,
            () => ApplyPlaybackTime(_playbackTime),
            isRendering => _isRenderingExport = isRendering,
            OnExportRenderFinished,
            _cyclesRenderer);
        _exportDialog.EnableSettingsPersistence(ResolveConfigFilePath("export_settings.json"));
        _exportDialog.AddToBatchQueueRequested += settings =>
        {
            var job = new BatchRenderJob
            {
                JobId = $"job_{Guid.NewGuid():N}"[..16],
                Name = string.IsNullOrWhiteSpace(_project.Name) ? "Render Job" : _project.Name,
                Enabled = true,
                SourceKind = BatchRenderJobSourceKind.CurrentProject,
                Settings = settings
            };
            _batchRenderQueueDialog?.AddJobAndOpen(job);
        };
        AddChild(_exportDialog);
        _export3DDialog = new Export3DSceneDialog(
            _scene3DExporter,
            () => _compiledTimeline,
            SetStatus,
            () => ApplyPlaybackTime(_playbackTime),
            isExporting => _isRenderingExport = isExporting,
            OnExport3DSceneFinished);
        _export3DDialog.EnableSettingsPersistence(ResolveConfigFilePath("export_3d_settings.json"));
        AddChild(_export3DDialog);

        _packageController = new WorkspacePackageController(
            this,
            _animationLibrary,
            _assetResolver,
            _builtinPackIds,
            getCurrentProject: () => _project,
            getSelectedAnimation: GetSelectedNodeAnimation);

        _batchRenderRunner = new BatchRenderQueueRunner(
            _sceneRenderer,
            _cyclesRenderer,
            () => _compiledTimeline,
            path => _packageController.OpenProjectFromPath(path),
            CaptureWorkspaceSnapshotForBatch,
            RestoreWorkspaceSnapshotAfterBatch,
            () => _appSettingsStore?.Current.FfmpegExecutablePath,
            () => _appSettingsStore?.Current.BlenderExecutablePath);
        _batchRenderQueueDialog = new BatchRenderQueueDialog(
            _batchRenderRunner,
            () => _project,
            () => _compiledTimeline,
            CaptureViewportCameraState,
            () => _exportDialog.BuildCurrentSettingsSnapshot(),
            SetStatus,
            () => ApplyPlaybackTime(_playbackTime),
            isRendering => _isRenderingExport = isRendering,
            OnBatchRenderFinished);
        AddChild(_batchRenderQueueDialog);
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
                var dirs = files.Where(Directory.Exists).ToArray();
                var prefabFiles = files.Where(f => File.Exists(f) && ScenePrefabDocument.IsPrefabFilePath(f)).ToArray();
                var mmdMotions = files.Where(f => File.Exists(f) && (MmdMotionParser.IsMmdMotionOrPosePath(f) || BvhMotionParser.IsBvhFilePath(f))).ToArray();
                var remaining = files.Where(f => !Directory.Exists(f) && !MmdMotionParser.IsMmdMotionOrPosePath(f) && !BvhMotionParser.IsBvhFilePath(f) && !ScenePrefabDocument.IsPrefabFilePath(f)).ToArray();

                if (prefabFiles.Length > 0)
                {
                    foreach (var pf in prefabFiles)
                        ImportScenePrefabFromFile(pf);
                }

                if (dirs.Length == 1)
                {
                    ImportCompatibleFilesFromDirectory(dirs[0], DirectoryImportScope.All);
                }
                else if (dirs.Length > 1)
                {
                    var combinedBatch = PrepareMultiFolderImportBatch(dirs, DirectoryImportScope.All);
                    PresentFolderImportBatch(combinedBatch);
                }

                if (mmdMotions.Length > 0)
                {
                    var okCount = 0;
                    foreach (var mf in mmdMotions)
                    {
                        if (TryImportMmdMotionFile(mf, displayNameOverride: null, out _, out _))
                            okCount++;
                    }
                    if (okCount > 0)
                    {
                        SyncUserMotionsPackIntoLibrary();
                        RebuildCompatibilityGraphAndRefresh();
                        SetStatus(Loc.Format("workspace.imported_mmd_count", okCount), isError: false);
                    }
                }

                if (remaining.Length == 0)
                    return;

                var hasProjectFile = remaining.Any(f => f.EndsWith(ProjectPackager.FileExtension, StringComparison.OrdinalIgnoreCase));
                if (hasProjectFile && _hasActiveUserSession && _isProjectDirty)
                    ConfirmDiscardUnsavedChanges(() => _packageController.HandleDroppedFiles(remaining));
                else
                    _packageController.HandleDroppedFiles(remaining);
            };
        }

        _unsavedDialog = new ConfirmationDialog
        {
            Title = Loc.T("unsaved.title"),
            OkButtonText = Loc.T("unsaved.save"),
            CancelButtonText = Loc.T("unsaved.cancel"),
            Exclusive = true,
            Transient = true
        };
        _unsavedDialog.AddButton(Loc.T("unsaved.discard"), right: false, action: "discard");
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
        DialogEscapeHelper.Attach(_unsavedDialog);
        AddChild(_unsavedDialog);

        // 5. Setup Graph Controller, Compatibility Map Spawner, Node Inspector, Timeline, Diagnostics, and Notifications
        _graphController = new AnimationGraphController(
            nodeGraph,
            _animationLibrary,
            _compatibilityGraph,
            _clipMetadataProvider,
            _commandHistory);
        _graphController.SelectionChanged += _ => ApplyPlaybackTime(_playbackTime);
        _graphController.EditBlockedDuringPlayback += msg => SetStatus(msg, isError: false);

        _compatibilityPanel = new CompatibilityMapPanel(_animationLibrary, _compatibilityGraph, _graphController, _poseContinuityProvider);
        _compatibilityPanel.EnableSettingsPersistence(ResolveConfigFilePath("compatibility_map_settings.json"));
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
            _builtinPackIds,
            _userMotionLibrary,
            _userScenePrefabLibrary);
        _assetBrowserPanel.ApplyCharacterToActiveRequested += ApplyCharacterModelToActiveTrack;
        _assetBrowserPanel.SpawnCharacterTrackRequested += asset => SpawnNewCharacterTrack(asset);
        _assetBrowserPanel.ApplyImportedCharacterRequested += record => ApplyImportedCharacterToActiveTrack(ToImportedSpec(record));
        _assetBrowserPanel.SpawnImportedCharacterRequested += record => SpawnImportedCharacterTrack(ToImportedSpec(record));
        _assetBrowserPanel.RemapImportedCharacterRequested += PromptRemapImportedCharacter;
        _assetBrowserPanel.RenameImportedCharacterRequested += PromptRenameImportedCharacter;
        _assetBrowserPanel.LocateImportedCharacterRequested += PromptLocateImportedCharacter;
        _assetBrowserPanel.RemoveImportedCharacterRequested += RemoveImportedCharacterFromLibrary;
        _assetBrowserPanel.ImportCharacterModelRequested += () =>
        {
            _pendingViewportSpawn = null;
            _characterImportDialog?.OpenDialog();
        };
        _assetBrowserPanel.ImportCharacterFolderRequested += () => PromptImportDirectory(DirectoryImportScope.Characters);
        _assetBrowserPanel.AddPropRequested += AddScenePropFromBrowser;
        _assetBrowserPanel.AddParticleEmitterRequested += preset =>
        {
            if (!RejectEditWhilePlaying())
                _sequencerPanel?.AddParticleEmitterProp(preset);
        };
        _assetBrowserPanel.ImportPropModelRequested += PromptImportCustomProp;
        _assetBrowserPanel.ImportSceneryModelRequested += PromptImportScenery;
        _assetBrowserPanel.ImportPropFolderRequested += () => PromptImportDirectory(DirectoryImportScope.PropsAndScenery);
        _assetBrowserPanel.SpawnImportedPropRequested += SpawnImportedPropFromLibrary;
        _assetBrowserPanel.SpawnImportedSceneryRequested += SpawnImportedSceneryFromLibrary;
        _assetBrowserPanel.RenameImportedPropRequested += PromptRenameImportedProp;
        _assetBrowserPanel.LocateImportedPropRequested += PromptLocateImportedProp;
        _assetBrowserPanel.RemoveImportedPropRequested += RemoveImportedPropFromLibrary;
        _assetBrowserPanel.RenameImportedPackRequested += PromptRenameImportedPack;
        _assetBrowserPanel.LocateImportedPackRequested += PromptLocateImportedPack;
        _assetBrowserPanel.RemoveImportedPackRequested += RemoveImportedPackFromLibrary;
        _assetBrowserPanel.SetImportedPackEnabledRequested += SetImportedPackEnabled;
        _assetBrowserPanel.TrimImportedMotionRequested += PromptTrimImportedMotion;
        _assetBrowserPanel.RenameImportedMotionRequested += PromptRenameImportedMotion;
        _assetBrowserPanel.LocateImportedMotionRequested += PromptLocateImportedMotion;
        _assetBrowserPanel.RemoveImportedMotionRequested += RemoveImportedMotionFromLibrary;
        _assetBrowserPanel.OpenPackCreatorRequested += () => _packCreatorDialog?.OpenCreator();
        _assetBrowserPanel.OpenCommunityMarketplaceRequested += OpenCommunityMarketplace;
        _assetBrowserPanel.ImportPackRequested += () => _packageController?.PromptImportPack();
        _assetBrowserPanel.ImportPackFolderRequested += () => PromptImportDirectory(DirectoryImportScope.AnimationsAndPacks);
        _assetBrowserPanel.ImportMmdMotionRequested += PromptImportMmdMotion;
        _assetBrowserPanel.WebcamMocapRequested += PromptWebcamMocap;
        _assetBrowserPanel.ApplyScenePrefabRequested += ApplyScenePrefab;
        _assetBrowserPanel.SaveScenePrefabRequested += () => OpenSaveScenePrefabDialog(ScenePrefabKind.SceneLayout);
        _assetBrowserPanel.ImportScenePrefabRequested += PromptImportScenePrefab;
        _assetBrowserPanel.ExportScenePrefabRequested += PromptExportScenePrefab;
        _assetBrowserPanel.RenameScenePrefabRequested += PromptRenameScenePrefab;
        _assetBrowserPanel.DuplicateScenePrefabRequested += DuplicateScenePrefab;
        _assetBrowserPanel.RemoveScenePrefabRequested += RemoveScenePrefab;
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
        _packCreatorDialog.OpenClipTrimmerRequested += (filePath, clipName, trimStart, trimEnd, loop, neutrals, onApply) =>
        {
            _motionImportDialog?.OpenForPackCreator(filePath, clipName, trimStart, trimEnd, loop, neutrals, onApply);
        };
        AddChild(_packCreatorDialog);

        _characterImportDialog = new CharacterImportDialog(_rigAdapter);
        _characterImportDialog.ImportToLibraryRequested += SaveImportedCharacterToLibrary;
        _characterImportDialog.ApplyToActiveRequested += ApplyImportedCharacterToActiveTrack;
        _characterImportDialog.SpawnNewCharacterRequested += SpawnImportedCharacterTrack;
        _characterImportDialog.CloseRequested += () => _pendingViewportSpawn = null;
        AddChild(_characterImportDialog);

        _boneRemapperDialog = new BoneRemapperDialog(_rigAdapter);
        AddChild(_boneRemapperDialog);

        _motionImportDialog = new MotionImportDialog(_gltfRigAdapter, humanoidPath);
        _motionImportDialog.MotionImported += OnMotionImportedFromTrimmer;
        AddChild(_motionImportDialog);

        _webcamMocapDialog = new WebcamMocapDialog(
            ResolveConfigFilePath("mocap"),
            _isHeadless,
            () => _appSettingsStore?.Current.UseNativeFileDialogs ?? true,
            OnWebcamMocapCaptured);
        AddChild(_webcamMocapDialog);

        _saveScenePrefabDialog = new SaveScenePrefabDialog(
            captureViewportCamera: () =>
            {
                var (pos, target, fov) = CaptureViewportCameraState();
                return new CameraKeyframe
                {
                    LocalTimeSeconds = 0f,
                    Position = pos,
                    LookAtTarget = target,
                    FovDegrees = fov
                };
            },
            useNativeFileDialogs: () => _appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        _saveScenePrefabDialog.PrefabSavedToLibrary += OnScenePrefabSavedToLibrary;
        _saveScenePrefabDialog.PrefabExportedToFile += OnScenePrefabExportedToFile;
        AddChild(_saveScenePrefabDialog);

        _inspectorPanel = new NodeInspectorPanel(_animationLibrary, _graphController);
        _sequencerPanel = new TimelineSequencerPanel(
            _animationLibrary,
            _commandHistory,
            CaptureViewportCameraState);
        _sequencerPanel.ScrubRequested += ScrubToTime;
        _sequencerPanel.ActiveGraphChanged += SwitchActiveGraph;
        _sequencerPanel.SelectionChanged += selection =>
        {
            _selectionHighlight?.SetMultiSelection(selection, _sequencerPanel.SelectedObjects);
            _pathSplineViewport?.UpdateVisuals(_playbackTime);
        };
        _sequencerPanel.MultiSelectionChanged += selectedObjects =>
        {
            _selectionHighlight?.SetMultiSelection(_sequencerPanel.CurrentSelection, selectedObjects);
            _pathSplineViewport?.UpdateVisuals(_playbackTime);
        };
        _sequencerPanel.InspectorPanel.PathWaypointSelected += (ownerKind, ownerId, pathId, wpIdx) =>
        {
            _pathSplineViewport?.SetSelectedWaypoint(ownerKind, ownerId, pathId, wpIdx);
        };
        _sequencerPanel.InspectorPanel.RemapCharacterBonesRequested += PromptRemapCharacterTrackBones;
        _sequencerPanel.InspectorPanel.SaveCameraShotPresetRequested += shotId =>
            OpenSaveScenePrefabDialog(ScenePrefabKind.ShotPreset, preferredShotId: shotId);
        _sequencerPanel.InspectorPanel.SaveCharacterPosePresetRequested += trackId =>
            OpenSaveScenePrefabDialog(ScenePrefabKind.CharacterPosePreset, preferredCharacterTrackId: trackId);
        if (_pathSplineViewport is not null)
        {
            _pathSplineViewport.WaypointSelected += (ownerKind, ownerId, pathId, wpIdx) =>
            {
                _sequencerPanel.InspectorPanel.SelectPathWaypointFromViewport(ownerKind, ownerId, pathId, wpIdx);
            };
        }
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
        _sequencerPanel.ContactImpactProvider = () => _characterStage?.LatestContactImpacts ?? [];
        _sequencerPanel.WaveformProvider = _audioWaveformProvider;
        _sequencerPanel.StatusReported += SetStatus;
        _sequencerPanel.InspectorPanel.EvaluationSampleProvider = () => _lastEvaluationSample;
        _sequencerPanel.InspectorPanel.PostFxStatusProvider = () =>
            (_postFxController?.ActiveLutSummary, _postFxController?.ActiveLutError);
        _sequencerPanel.InspectorPanel.CustomShaderStatusProvider = id => _customShaderStage?.TryGetStatus(id);
        _sequencerPanel.InspectorPanel.LiquidCacheStatusProvider = id =>
            _propStage is not null && _propStage.TryGetLiquidCacheStatus(id, out var src, out var prev)
                ? (src, prev)
                : null;
        _sequencerPanel.InspectorPanel.PropDeformationStatusProvider = id =>
            _propStage is not null && _propStage.TryGetDeformationStatus(id, out var status)
                ? status
                : null;
        _sequencerPanel.InspectorPanel.ParticleActiveCountProvider = id =>
            _propStage is not null && _propStage.TryGetParticleActiveCount(id, out var activeCnt)
                ? activeCnt
                : null;
        _sequencerPanel.ImportLiquidCacheRequested += PromptImportLiquidCache;
        _sequencerPanel.InspectorPanel.ReplaceLiquidCacheFileRequested += PromptReplaceLiquidCacheFile;
        _sequencerPanel.InspectorPanel.BakeAlembicLiquidPreviewRequested += BakeAlembicLiquidPreviewAsync;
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
        _sequencerPanel.RebakeSoftTissueRequested += trackId =>
        {
            _characterStage?.ForceRebakeSoftTissue(trackId);
            ApplyPlaybackTime(_playbackTime);
            _sequencerPanel?.RefreshInspector();
            _notificationsPanel?.Push(
                NotificationLevel.Success,
                "Soft-Tissue Physics Re-Baked",
                $"Re-baked deterministic Soft-Tissue cache for '{trackId}'.");
        };
        _sequencerPanel.RebakeRagdollRequested += trackId =>
        {
            _characterStage?.ForceRebakeRagdoll(trackId);
            ApplyPlaybackTime(_playbackTime);
            _sequencerPanel?.RefreshInspector();
            _sequencerPanel?.QueueCanvasRedraw();
            _notificationsPanel?.Push(
                NotificationLevel.Success,
                "Ragdoll Physics Re-Baked",
                $"Re-baked deterministic Ragdoll (and layered SpringBone) cache for '{trackId}'.");
        };
        _sequencerPanel.RebakeContactPhysicsRequested += () =>
        {
            _characterStage?.ForceRebakeContactPhysics();
            ApplyPlaybackTime(_playbackTime);
            _sequencerPanel?.RefreshInspector();
            _sequencerPanel?.QueueCanvasRedraw();
            var impactCount = _characterStage?.LatestContactImpacts.Count ?? 0;
            _notificationsPanel?.Push(
                NotificationLevel.Success,
                "Contact Physics Re-Baked",
                $"Re-baked deterministic coupled multi-character Contact Physics ({impactCount} impact(s) detected).");
        };
        _sequencerPanel.ReloadCustomShadersRequested += () =>
        {
            _customShaderStage?.ForceReloadShaderFiles();
            ApplyPlaybackTime(_playbackTime);
            _sequencerPanel?.RefreshInspector();
            _notificationsPanel?.Push(
                NotificationLevel.Success,
                "Custom Shaders Reloaded",
                "Reloaded external .gdshader files from disk and recompiled active shaders.");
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
        topHSplit.RemoveChild(sceneNodeGraph);
        sceneNodeGraph.QueueFree();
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
                title: Loc.T("dock.panel_map_title"),
                shortTabLabel: Loc.T("dock.panel_map_tab"),
                content: _compatibilityPanel,
                defaultZone: DockZone.Left,
                defaultState: DockPanelState.Retracted,
                defaultFlyoutExtent: 340f);

            _dockHost.RegisterPanel(
                panelId: "asset_browser",
                title: Loc.T("dock.panel_assets_title"),
                shortTabLabel: Loc.T("dock.panel_assets_tab"),
                content: _assetBrowserPanel,
                defaultZone: DockZone.Left,
                defaultState: DockPanelState.Retracted,
                defaultFlyoutExtent: 340f);

            _dockHost.RegisterPanel(
                panelId: "project_files",
                title: Loc.T("dock.panel_files_title"),
                shortTabLabel: Loc.T("dock.panel_files_tab"),
                content: _filesPanel,
                defaultZone: DockZone.Left,
                defaultState: DockPanelState.Retracted,
                defaultFlyoutExtent: 460f);

            _dockHost.RegisterPanel(
                panelId: "scene_flow_graph",
                title: Loc.T("dock.panel_graph_title"),
                shortTabLabel: Loc.T("dock.panel_graph_tab"),
                content: nodeGraph,
                defaultZone: DockZone.Right,
                defaultState: DockPanelState.Pinned,
                defaultFlyoutExtent: 560f);

            _dockHost.RegisterPanel(
                panelId: "node_inspector",
                title: Loc.T("dock.panel_inspector_title"),
                shortTabLabel: Loc.T("dock.panel_inspector_tab"),
                content: _inspectorPanel,
                defaultZone: DockZone.Right,
                defaultState: DockPanelState.Pinned,
                defaultFlyoutExtent: 330f);

            _dockHost.RegisterPanel(
                panelId: "timeline_properties",
                title: Loc.T("dock.panel_properties_title"),
                shortTabLabel: Loc.T("dock.panel_properties_tab"),
                content: _sequencerPanel.InspectorPanel,
                defaultZone: DockZone.Right,
                defaultState: DockPanelState.Pinned,
                defaultFlyoutExtent: 340f);

            _dockHost.RegisterPanel(
                panelId: "timeline_sequencer",
                title: Loc.T("dock.panel_timeline_title"),
                shortTabLabel: Loc.T("dock.panel_timeline_tab"),
                content: _sequencerPanel,
                defaultZone: DockZone.Bottom,
                defaultState: DockPanelState.Pinned,
                defaultFlyoutExtent: 310f);

            _dockHost.RegisterPanel(
                panelId: "diagnostics",
                title: Loc.T("dock.panel_diagnostics_title"),
                shortTabLabel: Loc.T("dock.panel_diagnostics_tab"),
                content: _diagnosticsPanel,
                defaultZone: DockZone.Bottom,
                defaultState: DockPanelState.Retracted,
                defaultFlyoutExtent: 230f);

            _dockHost.RegisterPanel(
                panelId: "notifications",
                title: Loc.T("dock.panel_notifications_title"),
                shortTabLabel: Loc.T("dock.panel_notifications_tab"),
                content: _notificationsPanel,
                defaultZone: DockZone.Bottom,
                defaultState: DockPanelState.Retracted,
                defaultFlyoutExtent: 240f);
        });

        _dockHost.EnableLayoutPersistence(ResolveConfigFilePath("workspace_layout.json"));
        _commandHistory.HistoryChanged += (_, _) => OnHistoryOrProjectMutated();

        // 7. Load initial empty SceneProject
        LoadSceneProject(CreateEmptySceneProject(), emitStartupLogs: true);

        // 7b. Initialize Auto-Save & Crash Recovery coordinator for interactive desktop sessions
        _autoSaveCoordinator = new AutoSaveCoordinator(this, _isHeadless, _isCliBatchMode, appVersion);
        _autoSaveCoordinator.AutoSaveSucceeded += UpdateWindowTitle;
        _autoSaveCoordinator.AutoSaveFailed += err =>
        {
            var msg = Loc.Format("autosave.failed", err);
            GD.PushWarning(msg);
            _notificationsPanel?.Push(NotificationLevel.Warning, Loc.T("autosave.title"), msg);
            _diagnosticsPanel?.AddRuntimeMessage(DiagnosticSeverity.Warning, "AutoSave", msg, "AUTOSAVE_ERR");
        };
        _autoSaveCoordinator.RecoverySessionsChanged += RefreshLauncherRecoverySessions;

        var recoverableSessions = _autoSaveCoordinator.GetVisibleRecoverySessions();

        // 8. Startup Project Launcher (Godot / VS / Blender style) for interactive desktop launches
        _launcherOverlay = new ProjectLauncherOverlay(appVersion, _recentProjects);
        _launcherOverlay.SetRecoverySessions(recoverableSessions);
        _launcherOverlay.NewEmptyProjectRequested += () =>
        {
            ConfirmDiscardUnsavedChanges(() =>
            {
                _packageController?.ClearCurrentProjectPath();
                _autoSaveCoordinator?.ResetTracking(clearCurrentSessionFiles: true, deleteAdoptedRecovery: true);
                LoadSceneProject(CreateEmptySceneProject(), emitStartupLogs: false);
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
        _launcherOverlay.RecoverSnapshotRequested += RecoverFromAutoSaveSnapshot;
        _launcherOverlay.DiscardRecoverySessionRequested += id => _autoSaveCoordinator?.DiscardRecoverySession(id);
        _launcherOverlay.DiscardAllRecoveryRequested += () => _autoSaveCoordinator?.DiscardAllRecoverySessions();
        _launcherOverlay.SettingsRequested += () => _settingsOverlay?.ShowSettings();
        _launcherOverlay.DismissRequested += () => _launcherOverlay.HideLauncher();
        if (_windowChrome is not null)
            _launcherOverlay.AddChild(_windowChrome.CreateOverlayChromeStrip());
        AddChild(_launcherOverlay);

        // 8b. Fuzzy-search Command Palette overlay (Ctrl+Shift+P by default)
        _commandPalette = new CommandPaletteOverlay();
        _commandPalette.OpenShortcutsSettingsRequested += () =>
            _settingsOverlay?.ShowSettings(AppSettingsOverlay.ShortcutsCategoryIndex);
        AddChild(_commandPalette);

        // 9. Software-wide Settings overlay & Live Theme Editor (mounted above launcher & workspace)
        if (_appSettingsStore is not null)
        {
            _themeEditorDialog = new ThemeEditorDialog(
                useNativeFileDialogs: () => _appSettingsStore?.Current.UseNativeFileDialogs ?? true);
            _themeEditorDialog.ThemeSavedAndApplied += def =>
            {
                if (_appSettingsStore is not null)
                {
                    var saved = _appSettingsStore.Save(_appSettingsStore.Current with { ThemeId = def.Id });
                    ApplyAppSettings(saved);
                }

                SetStatus(
                    Loc.Format("workspace.theme_applied", WorkspaceThemeManager.GetDisplayName(WorkspaceThemeManager.CurrentPalette)),
                    isError: false);
            };
            _themeEditorDialog.ThemeDeleted += deletedId =>
            {
                if (_appSettingsStore is not null &&
                    string.Equals(_appSettingsStore.Current.ThemeId, deletedId, StringComparison.OrdinalIgnoreCase))
                {
                    var saved = _appSettingsStore.Save(_appSettingsStore.Current with { ThemeId = WorkspaceThemeManager.CurrentThemeId });
                    ApplyAppSettings(saved);
                }
            };
            AddChild(_themeEditorDialog);

            _settingsOverlay = new AppSettingsOverlay(_appSettingsStore, appVersion);
            _settingsOverlay.SettingsChanged += ApplyAppSettings;
            _settingsOverlay.RestartRequested += OnSettingsRestartRequested;
            _settingsOverlay.OpenThemeEditorRequested += (themeId, startAsNew) =>
            {
                _settingsOverlay.HideSettings();
                _themeEditorDialog?.OpenEditor(themeId, startAsNew);
            };
            if (_windowChrome is not null)
                _settingsOverlay.AddChild(_windowChrome.CreateOverlayChromeStrip());
            AddChild(_settingsOverlay);

            // 9b. Opt-in User Plugin Manager (all plugins start disabled until explicitly reviewed & trusted)
            if (_dockHost is not null)
            {
                _pluginManager = new PluginManagerService(
                    windowHostNode: this,
                    dockHost: _dockHost,
                    appVersion: appVersion,
                    getProject: () => _project,
                    getCommandHistory: () => _commandHistory,
                    getSelectedTarget: () => _sequencerPanel is not null
                        ? SequencerInspectorPanel.ResolvePluginPropertyTarget(_sequencerPanel.InspectorPanel.CurrentSelection)
                        : PluginPropertyTarget.Project,
                    getPlayheadTime: () => _playbackTime,
                    notify: (msg, isError) => SetStatus(msg, isError: isError),
                    requestWorkspaceRefresh: () =>
                    {
                        RebuildAndSyncAll(emitStartupLogs: false);
                        _sequencerPanel?.InspectorPanel.Refresh();
                        _pluginManager?.RefreshAllPanelViews();
                    });

                if (_sequencerPanel is not null)
                {
                    _sequencerPanel.InspectorPanel.PluginPropertiesProvider =
                        targetKind => _pluginManager.GetInspectorPropertiesForTarget(targetKind);
                    _sequencerPanel.InspectorPanel.PluginPropertyChanged += (pluginId, target, propertyId, value) =>
                    {
                        _pluginManager.NotifyInspectorPropertyChanged(pluginId, target, propertyId, value);
                    };
                }

                _pluginManager.PluginsChanged += () =>
                {
                    _sequencerPanel?.InspectorPanel.Refresh();
                };

                _settingsOverlay.BindPluginManager(_pluginManager);
                _pluginManager.ReloadPlugins(emitNotifications: !_isHeadless && !_isCliBatchMode);
            }

            // Initialize Community Pack Marketplace client (strictly optional — zero startup network requests).
            var marketplaceFeedStore = new MarketplaceFeedStore(AppPaths.GetMarketplaceFeedsFilePath());
            var marketplaceInstalledStore = new MarketplaceInstalledStore(AppPaths.GetMarketplaceInstalledFilePath());
            _marketplaceClient = new MarketplaceCatalogClient(
                marketplaceFeedStore,
                marketplaceInstalledStore,
                AppPaths.GetMarketplaceCacheDirectory(),
                AppPaths.GetCommunityAssetsDirectory());

            _communityMarketplaceDialog = new CommunityMarketplaceDialog(_marketplaceClient)
            {
                IncludeNsfwProvider = () => _appSettingsStore?.Current.ShowNsfwCommunityContent ?? false
            };
            _communityMarketplaceDialog.ItemInstalled += OnMarketplaceItemInstalled;
            _communityMarketplaceDialog.ItemUninstalled += OnMarketplaceItemUninstalled;
            _communityMarketplaceDialog.OpenSceneRequested += OnMarketplaceOpenSceneRequested;
            _communityMarketplaceDialog.ManageFeedsRequested += () =>
            {
                _communityMarketplaceDialog.Hide();
                _settingsOverlay?.ShowSettings(AppSettingsOverlay.CommunityCategoryIndex);
            };
            AddChild(_communityMarketplaceDialog);

            _settingsOverlay?.BindMarketplace(
                _marketplaceClient,
                OpenCommunityMarketplace,
                onFeedsChanged: () => _communityMarketplaceDialog?.NotifyFeedsChanged());

            ApplyAppSettings(_appSettingsStore.Current);
            _loopPlayback = _appSettingsStore.Current.LoopPlaybackByDefault;
            if (_loopCheck is not null)
                _loopCheck.ButtonPressed = _loopPlayback;
            if (_appSettingsStore.Current.ShowTransitionGhostsByDefault && _ghostsCheck is not null)
                _ghostsCheck.ButtonPressed = true;
        }

        // Mount window chrome resize borders & 1px outer border last so they remain above overlays
        if (_windowChrome is not null)
            AddChild(_windowChrome);

        if (showStartupLauncher || recoverableSessions.Count > 0)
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
        topBar.ThemeTypeVariation = WorkspaceThemeVariations.TopBarPanel;
        topBar.MouseFilter = MouseFilterEnum.Stop;
        topBar.ClipContents = true;
        topBar.CustomMinimumSize = Vector2.Zero;

        foreach (var child in topBar.GetChildren())
        {
            topBar.RemoveChild(child);
            child.QueueFree();
        }

        var outerRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Pass
        };
        outerRow.AddThemeConstantOverride("separation", 4);
        topBar.AddChild(outerRow);
        _windowChrome?.AttachDragSurface(topBar);
        _windowChrome?.AttachDragSurface(outerRow);

        // Plain Control host breaks minimum-width propagation so TopBar can NEVER push
        // Left/Right dock rails or Window Minimize/Maximize/Close buttons off-screen.
        var leftSlot = new Control
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(120f, 32f),
            ClipContents = true,
            MouseFilter = MouseFilterEnum.Pass
        };
        outerRow.AddChild(leftSlot);
        _windowChrome?.AttachDragSurface(leftSlot);

        var row = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Pass
        };
        row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        row.AddThemeConstantOverride("separation", 5);
        row.MinimumSizeChanged += () =>
        {
            var h = MathF.Max(32f, row.GetCombinedMinimumSize().Y);
            if (MathF.Abs(leftSlot.CustomMinimumSize.Y - h) > 0.5f)
                leftSlot.CustomMinimumSize = new Vector2(120f, h);
        };
        leftSlot.AddChild(row);
        _windowChrome?.AttachDragSurface(row);

        _topBarTitleLabel = new Label
        {
            Text = Loc.Format("app.header_version", appVersion).TrimEnd(' ', '|'),
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore
        };
        row.AddChild(_topBarTitleLabel);

        _topBarTitleSeparator = new VSeparator { MouseFilter = MouseFilterEnum.Ignore };
        row.AddChild(_topBarTitleSeparator);

        var fileMenu = new MenuButton
        {
            Text = Loc.T("menu.file.title"),
            Flat = false,
            CustomMinimumSize = new Vector2(46f, 0f)
        };
        _fileMenuButton = fileMenu;
        var filePopup = fileMenu.GetPopup();
        RefreshFileMenuItems();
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
                case 6:
                    _exportDialog?.OpenWithTimeline(_compiledTimeline);
                    break;
                case 7:
                    RefreshLauncherRecoverySessions();
                    _launcherOverlay?.ShowLauncher(canReturnToWorkspace: _hasActiveUserSession);
                    break;
                case 8:
                    StartNewEmptyProjectWithConfirm();
                    break;
                case 9:
                    PromptImportScenery();
                    break;
                case 10:
                    _pendingViewportSpawn = null;
                    _characterImportDialog?.OpenDialog();
                    break;
                case 11:
                    _settingsOverlay?.ShowSettings();
                    break;
                case 12:
                    PromptImportCustomProp();
                    break;
                case 13:
                    OpenRenameSceneDialog();
                    break;
                case 14:
                    PromptImportMmdMotion();
                    break;
                case 15:
                    PromptImportDirectory(DirectoryImportScope.All);
                    break;
                case 16:
                    _export3DDialog?.OpenWithTimeline(_compiledTimeline);
                    break;
                case 17:
                    _exportDialog?.OpenWithTimeline(_compiledTimeline, ModularRender.Core.Export.RenderEngineKind.BlenderCycles);
                    break;
                case 18:
                    PromptImportLiquidCache();
                    break;
                case 19:
                    _batchRenderQueueDialog?.OpenDialog();
                    break;
                case 20:
                    OpenSaveScenePrefabDialog(ScenePrefabKind.SceneLayout);
                    break;
                case 21:
                    PromptImportScenePrefab();
                    break;
                case 22:
                    PromptWebcamMocap();
                    break;
            }
        };
        row.AddChild(fileMenu);

        var packsMenu = new MenuButton
        {
            Text = Loc.T("menu.packs.title"),
            Flat = false,
            CustomMinimumSize = new Vector2(54f, 0f)
        };
        var packsPopup = packsMenu.GetPopup();
        packsPopup.AddItem(Loc.T("menu.packs.creator"), 4);
        packsPopup.AddSeparator();
        packsPopup.AddItem(Loc.T("menu.packs.import"), 1);
        packsPopup.AddSeparator();
        packsPopup.AddItem(Loc.T("menu.packs.export_selected"), 2);
        packsPopup.AddItem(Loc.T("menu.packs.export_active"), 3);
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

        var palette = WorkspaceThemeManager.CurrentPalette;
        _undoButton = new Button
        {
            Text = Loc.T("menu.edit.undo"),
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.Undo, palette.TextPrimary, 14),
            Disabled = true
        };
        _undoButton.Pressed += () => _graphController?.Undo();
        row.AddChild(_undoButton);

        _redoButton = new Button
        {
            Text = Loc.T("menu.edit.redo"),
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.Redo, palette.TextPrimary, 14),
            Disabled = true
        };
        _redoButton.Pressed += () => _graphController?.Redo();
        row.AddChild(_redoButton);

        _viewMenuButton = new MenuButton
        {
            Text = Loc.T("menu.view.title"),
            Flat = false,
            CustomMinimumSize = new Vector2(48f, 0f),
            TooltipText = Loc.T("menu.view.tooltip")
        };
        var viewPopup = _viewMenuButton.GetPopup();
        viewPopup.IdPressed += OnViewMenuIdPressed;
        row.AddChild(_viewMenuButton);
        RefreshViewMenuItems();

        _settingsButton = new Button
        {
            Text = Loc.T("menu.settings.title"),
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.Settings, palette.TextPrimary, 14),
            TooltipText = Loc.T("menu.settings.tooltip")
        };
        _settingsButton.Pressed += () => _settingsOverlay?.ShowSettings();
        row.AddChild(_settingsButton);

        _commandPaletteButton = new Button
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.CommandPalette, palette.TextPrimary, 14),
            CustomMinimumSize = new Vector2(28f, 0f),
            TooltipText = Loc.Format("menu.palette.tooltip", FormatShortcutHint(ShortcutActionIds.CommandPalette))
        };
        _commandPaletteButton.Pressed += () => OpenCommandPalette();
        row.AddChild(_commandPaletteButton);

        row.AddChild(new VSeparator { MouseFilter = MouseFilterEnum.Ignore });

        // Compact Lookbook / Style Mode dropdown MenuButton (saves top-bar space at all window widths)
        _lookbookMenuButton = new MenuButton
        {
            Text = Loc.T("menu.lookbook.title"),
            Flat = false,
            CustomMinimumSize = new Vector2(72f, 0f),
            TooltipText = Loc.T("menu.lookbook.tier_flip_tooltip")
        };
        _lookbookMenuButton.AboutToPopup += RefreshLookbookMenuItems;
        _lookbookMenuButton.GetPopup().IdPressed += OnLookbookMenuIdPressed;
        row.AddChild(_lookbookMenuButton);
        UpdateLookbookToolbarVisuals(_project.EnvironmentTrack.DefaultPreset);

        _statusLabel = new Label
        {
            Text = Loc.T("app.initializing"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalAlignment = HorizontalAlignment.Right,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore
        };
        row.AddChild(_statusLabel);

        // Window controls stay anchored on the far right outside leftSlot so they can never clip off-screen.
        if (_windowChrome is not null)
            outerRow.AddChild(_windowChrome.CreateWindowButtonsContainer(includeLeadingSeparator: true));

        topBar.Resized += UpdateResponsiveTopBarLayout;
        CallDeferred(nameof(UpdateResponsiveTopBarLayout));
    }

    private void RefreshLookbookMenuItems()
    {
        if (_lookbookMenuButton is null)
            return;

        var popup = _lookbookMenuButton.GetPopup();
        popup.Clear();

        var active = _project.EnvironmentTrack.DefaultPreset;
        var flipLabel = GodotKeyBindingHelper.AppendMenuShortcut(
            GetFlipRenderTierLabel(active),
            _shortcuts,
            ShortcutActionIds.FlipRenderTier);
        popup.AddItem(flipLabel, 100);
        popup.SetItemDisabled(0, _isPlaying);
        popup.AddSeparator();

        (LookbookPresetId Preset, int Id)[] items =
        [
            (LookbookPresetId.SoftStudioPbr, 1),
            (LookbookPresetId.GoldenHourRim, 2),
            (LookbookPresetId.HighContrastNoir, 3),
            (LookbookPresetId.AnimeCelInkOutlines, 4),
            (LookbookPresetId.ClayMannequin, 5)
        ];

        foreach (var (preset, id) in items)
        {
            popup.AddCheckItem(GetLookbookShortName(preset), id);
            var itemIdx = popup.ItemCount - 1;
            popup.SetItemChecked(itemIdx, preset == active);
            popup.SetItemDisabled(itemIdx, _isPlaying);
        }
    }

    private void OnLookbookMenuIdPressed(long id)
    {
        if (RejectLookbookSwitchWhilePlaying())
            return;

        switch (id)
        {
            case 100:
                FlipRenderTier();
                break;
            case 1:
                ApplyLookbookQuickPreset(LookbookPresetId.SoftStudioPbr);
                break;
            case 2:
                ApplyLookbookQuickPreset(LookbookPresetId.GoldenHourRim);
                break;
            case 3:
                ApplyLookbookQuickPreset(LookbookPresetId.HighContrastNoir);
                break;
            case 4:
                ApplyLookbookQuickPreset(LookbookPresetId.AnimeCelInkOutlines);
                break;
            case 5:
                ApplyLookbookQuickPreset(LookbookPresetId.ClayMannequin);
                break;
        }
    }

    private void UpdateResponsiveTopBarLayout()
    {
        if (_topBar is null)
            return;

        var w = _topBar.Size.X;
        if (w <= 1f)
            return;

        var showStatus = w >= 920f;
        var showTitle = w >= 720f;
        var compactButtons = w < 1040f;

        if (_statusLabel is not null)
            _statusLabel.Visible = showStatus;

        if (_topBarTitleLabel is not null)
        {
            _topBarTitleLabel.Visible = showTitle;
            if (showTitle)
            {
                var maxTitleWidth = MathF.Min(260f, MathF.Max(90f, w - 580f));
                _topBarTitleLabel.CustomMinimumSize = new Vector2(maxTitleWidth, 0f);
            }
        }

        if (_topBarTitleSeparator is not null)
            _topBarTitleSeparator.Visible = showTitle;

        if (_compactTopBarButtons != compactButtons)
        {
            _compactTopBarButtons = compactButtons;
            if (_undoButton is not null)
                _undoButton.Text = compactButtons ? string.Empty : Loc.T("menu.edit.undo");
            if (_redoButton is not null)
                _redoButton.Text = compactButtons ? string.Empty : Loc.T("menu.edit.redo");
            if (_settingsButton is not null)
                _settingsButton.Text = compactButtons ? string.Empty : Loc.T("menu.settings.title");
            UpdateLookbookToolbarVisuals(_project.EnvironmentTrack.DefaultPreset);
        }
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

        popup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.view.command_palette"), _shortcuts, ShortcutActionIds.CommandPalette), 106);
        popup.AddSeparator();

        var panels = _dockHost.Panels;
        for (var i = 0; i < panels.Count; i++)
        {
            var p = panels[i];
            var stateTag = p.State switch
            {
                DockPanelState.Pinned => Loc.Format("dock.state_pinned", p.Zone),
                DockPanelState.OpenFlyout => Loc.Format("dock.state_open", p.Zone),
                _ => Loc.Format("dock.state_retracted", p.Zone)
            };
            popup.AddCheckItem($"{p.Title}  [{stateTag}]", i);
            popup.SetItemChecked(popup.ItemCount - 1, p.State != DockPanelState.Retracted);
        }

        popup.AddSeparator();
        popup.AddCheckItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.view.show_path_splines"), _shortcuts, ShortcutActionIds.TogglePathSplines), 104);
        popup.SetItemChecked(popup.ItemCount - 1, _pathSplineViewport?.Enabled ?? true);
        popup.AddCheckItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.view.show_light_gizmos"), _shortcuts, ShortcutActionIds.ToggleLightGizmos), 105);
        popup.SetItemChecked(popup.ItemCount - 1, _lightStage?.ShowLightGizmos ?? true);
        popup.AddCheckItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.view.fullscreen_viewer"), _shortcuts, ShortcutActionIds.ToggleFullscreen), 103);
        popup.SetItemChecked(popup.ItemCount - 1, _isViewportFullscreen);
        popup.AddSeparator();
        popup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.view.retract_all"), _shortcuts, ShortcutActionIds.RetractAllPanels), 100);
        popup.AddItem(Loc.T("menu.view.pin_all"), 101);
        popup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.view.reset_layout"), _shortcuts, ShortcutActionIds.ResetDockLayout), 102);

        popup.AddSeparator();
        var activeTheme = WorkspaceThemeManager.CurrentPalette;
        var themeDisplay = Loc.T(activeTheme.DisplayNameKey);
        popup.AddItem(Loc.Format("menu.view.theme_label", themeDisplay), 200);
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
            case 103:
                ToggleViewportFullscreen();
                return;
            case 104:
                TogglePathSplinesVisibility();
                return;
            case 105:
                ToggleLightGizmosVisibility();
                return;
            case 106:
                OpenCommandPalette();
                return;
        }

        var panels = _dockHost.Panels;
        if (id >= 0 && id < panels.Count)
            _dockHost.TogglePanel(panels[(int)id].PanelId);
    }

    private Control BuildTransportBar()
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var panel = new PanelContainer
        {
            ThemeTypeVariation = WorkspaceThemeVariations.TransportPanel,
            ClipContents = true,
            CustomMinimumSize = Vector2.Zero
        };
        _transportPanel = panel;
        var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vbox.AddThemeConstantOverride("separation", 6);
        panel.AddChild(vbox);

        // Plain Control host prevents Transport Bar controls from forcing the center viewport wider than the window,
        // while tracking the row's natural vertical height so buttons are never clipped at the bottom.
        var controlsHost = new Control
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(120f, 34f),
            ClipContents = true
        };
        vbox.AddChild(controlsHost);

        var controlsRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        controlsRow.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        controlsRow.AddThemeConstantOverride("separation", 6);
        controlsRow.MinimumSizeChanged += () =>
        {
            var h = MathF.Max(34f, controlsRow.GetCombinedMinimumSize().Y);
            if (MathF.Abs(controlsHost.CustomMinimumSize.Y - h) > 0.5f)
                controlsHost.CustomMinimumSize = new Vector2(120f, h);
        };
        controlsHost.AddChild(controlsRow);

        _playPauseButton = new Button
        {
            Text = Loc.T("transport.play"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentButton,
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.Play, palette.TextOnAccent, 13)
        };
        _playPauseButton.Pressed += TogglePlayPause;
        controlsRow.AddChild(_playPauseButton);

        _restartButton = new Button
        {
            Text = string.Empty,
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.Restart, palette.TextPrimary, 14),
            CustomMinimumSize = new Vector2(28, 0),
            TooltipText = Loc.T("transport.restart_tooltip")
        };
        _restartButton.Pressed += () => ScrubToTime(0f);
        controlsRow.AddChild(_restartButton);

        _loopCheck = new CheckBox { Text = Loc.T("transport.loop"), ButtonPressed = _loopPlayback };
        _loopCheck.Toggled += enabled => _loopPlayback = enabled;
        controlsRow.AddChild(_loopCheck);

        _ghostsCheck = new CheckBox
        {
            Text = Loc.T("transport.ghosts"),
            ButtonPressed = false,
            TooltipText = Loc.T("transport.ghosts_tooltip")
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

        controlsRow.AddChild(new VSeparator());

        _cameraModeButton = new Button
        {
            Text = Loc.T("transport.cam_director"),
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.Camera, palette.TextPrimary, 14),
            TooltipText = Loc.T("transport.cam_tooltip")
        };
        _cameraModeButton.Pressed += ToggleViewportCameraPilot;
        controlsRow.AddChild(_cameraModeButton);

        _resetOrbitButton = new Button
        {
            Text = Loc.T("transport.reset_orbit"),
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.OrbitReset, palette.TextSecondary, 14),
            TooltipText = Loc.T("transport.reset_orbit_tooltip")
        };
        _resetOrbitButton.Pressed += () =>
        {
            _pilotFreeOrbit = true;
            _orbitCamera?.ResetView();
            UpdateCameraModeButton();
            _sequencerPanel?.SetCameraFollowToggleVisual(false);
        };
        controlsRow.AddChild(_resetOrbitButton);

        _scrubSlider = new HSlider
        {
            MinValue = 0.0,
            MaxValue = 1.0,
            Step = 0.01,
            CustomMinimumSize = new Vector2(48f, 0f),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        _scrubSlider.ValueChanged += value =>
        {
            if (_suppressScrubSignal)
                return;

            ScrubToTime((float)value);
        };
        controlsRow.AddChild(_scrubSlider);

        _timeLabel = new Label
        {
            Text = "0.00s / 0.00s",
            CustomMinimumSize = new Vector2(108, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        controlsRow.AddChild(_timeLabel);

        _fullscreenButton = new Button
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.FullscreenEnter, palette.TextPrimary, 14),
            CustomMinimumSize = new Vector2(28, 0),
            FocusMode = FocusModeEnum.None,
            TooltipText = Loc.T("transport.fullscreen_enter_tooltip")
        };
        _fullscreenButton.Pressed += ToggleViewportFullscreen;
        controlsRow.AddChild(_fullscreenButton);

        _activeReadoutLabel = new Label
        {
            Text = "Ready",
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        vbox.AddChild(_activeReadoutLabel);

        panel.Resized += UpdateResponsiveTransportLayout;
        CallDeferred(nameof(UpdateResponsiveTransportLayout));

        return panel;
    }

    private void UpdateResponsiveTransportLayout()
    {
        if (_transportPanel is null)
            return;

        var w = _transportPanel.Size.X;
        if (w <= 1f)
            return;

        var compact = w < 780f;
        var ultraCompact = w < 540f;

        if (_compactTransportControls != compact || _ultraCompactTransportControls != ultraCompact)
        {
            _compactTransportControls = compact;
            _ultraCompactTransportControls = ultraCompact;

            if (_resetOrbitButton is not null)
                _resetOrbitButton.Text = compact ? string.Empty : Loc.T("transport.reset_orbit");
            if (_ghostsCheck is not null)
            {
                _ghostsCheck.Visible = !ultraCompact;
                _ghostsCheck.Text = compact ? Loc.T("transport.ghosts_short") : Loc.T("transport.ghosts");
            }
            if (_timeLabel is not null)
                _timeLabel.CustomMinimumSize = new Vector2(ultraCompact ? 78f : 108f, 0f);

            UpdateCameraModeButton();
            UpdateTransportUi();
        }
    }

    private void OnWorkspaceThemeChanged(WorkspaceThemePalette palette)
    {
        Theme = WorkspaceThemeManager.CurrentTheme;
        if (_undoButton is not null)
            _undoButton.Icon = WorkspaceIcons.Get(WorkspaceIconKind.Undo, palette.TextPrimary, 14);
        if (_redoButton is not null)
            _redoButton.Icon = WorkspaceIcons.Get(WorkspaceIconKind.Redo, palette.TextPrimary, 14);
        if (_settingsButton is not null)
            _settingsButton.Icon = WorkspaceIcons.Get(WorkspaceIconKind.Settings, palette.TextPrimary, 14);
        if (_commandPaletteButton is not null)
            _commandPaletteButton.Icon = WorkspaceIcons.Get(WorkspaceIconKind.CommandPalette, palette.TextPrimary, 14);
        if (_restartButton is not null)
            _restartButton.Icon = WorkspaceIcons.Get(WorkspaceIconKind.Restart, palette.TextPrimary, 14);
        if (_cameraModeButton is not null)
            _cameraModeButton.Icon = WorkspaceIcons.Get(WorkspaceIconKind.Camera, palette.TextPrimary, 14);
        if (_resetOrbitButton is not null)
            _resetOrbitButton.Icon = WorkspaceIcons.Get(WorkspaceIconKind.OrbitReset, palette.TextSecondary, 14);
        if (_playPauseButton is not null)
            _playPauseButton.Icon = WorkspaceIcons.Get(_isPlaying ? WorkspaceIconKind.Pause : WorkspaceIconKind.Play, palette.TextOnAccent, 13);
        UpdateFullscreenUiVisuals(palette);
        if (_statusLabel is not null)
            WorkspaceThemeManager.SetLabelColor(_statusLabel, _lastStatusWasError ? palette.SeverityError : palette.SeveritySuccess);

        _viewportTransform?.RefreshTheme(palette);
        _pathSplineViewport?.RefreshTheme(palette);
        RefreshViewportPlacementMarkerTheme(palette);
        _graphController?.RefreshTheme();
        RefreshViewMenuItems();
    }

    private void BuildFullscreenHudOverlay(Control host)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var pill = new PanelContainer
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Stop,
            ZIndex = 20
        };
        pill.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.Minsize, margin: 12);
        pill.GrowHorizontal = GrowDirection.Begin;
        pill.GrowVertical = GrowDirection.End;
        _fullscreenHudPill = pill;

        var hbox = new HBoxContainer();
        hbox.AddThemeConstantOverride("separation", 6);
        pill.AddChild(hbox);

        var showControlsBtn = new Button
        {
            Text = Loc.T("transport.fullscreen_show_controls"),
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            FocusMode = FocusModeEnum.None
        };
        showControlsBtn.Pressed += ToggleFullscreenTransportControls;
        hbox.AddChild(showControlsBtn);

        _fullscreenHudExitButton = new Button
        {
            Text = Loc.T("transport.fullscreen_exit"),
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.FullscreenExit, palette.TextPrimary, 14),
            FocusMode = FocusModeEnum.None
        };
        _fullscreenHudExitButton.Pressed += () => SetViewportFullscreen(false);
        hbox.AddChild(_fullscreenHudExitButton);

        UpdateFullscreenUiVisuals(palette);
        host.AddChild(pill);
    }

    private void ToggleViewportFullscreen() => SetViewportFullscreen(!_isViewportFullscreen);

    private void RedrawSequencerAfterWaveformReady()
    {
        _sequencerPanel?.QueueCanvasRedraw();
    }

    private void SetViewportFullscreen(bool enabled)
    {
        if (_isViewportFullscreen == enabled)
            return;

        _isViewportFullscreen = enabled;
        _fullscreenTransportVisible = true;

        if (_topBar is not null)
            _topBar.Visible = !enabled;

        _dockHost?.SetCenterFullscreen(enabled);
        _windowChrome?.SetWindowFullscreen(enabled);

        if (_transportPanel is not null)
            _transportPanel.Visible = true;

        if (_fullscreenHudPill is not null)
            _fullscreenHudPill.Visible = false;

        UpdateFullscreenUiVisuals(WorkspaceThemeManager.CurrentPalette);
        RefreshViewMenuItems();
    }

    private void ToggleFullscreenTransportControls()
    {
        if (!_isViewportFullscreen)
            return;

        _fullscreenTransportVisible = !_fullscreenTransportVisible;
        if (_transportPanel is not null)
            _transportPanel.Visible = _fullscreenTransportVisible;
        if (_fullscreenHudPill is not null)
            _fullscreenHudPill.Visible = !_fullscreenTransportVisible;
    }

    private void UpdateFullscreenUiVisuals(WorkspaceThemePalette palette)
    {
        if (_fullscreenButton is not null)
        {
            _fullscreenButton.Icon = WorkspaceIcons.Get(
                _isViewportFullscreen ? WorkspaceIconKind.FullscreenExit : WorkspaceIconKind.FullscreenEnter,
                palette.TextPrimary,
                14);
            _fullscreenButton.TooltipText = Loc.T(
                _isViewportFullscreen ? "transport.fullscreen_exit_tooltip" : "transport.fullscreen_enter_tooltip");
        }

        if (_fullscreenHudExitButton is not null)
            _fullscreenHudExitButton.Icon = WorkspaceIcons.Get(WorkspaceIconKind.FullscreenExit, palette.TextPrimary, 14);

        if (_fullscreenHudPill is not null)
        {
            var bg = new Color(palette.SurfaceElevated.R, palette.SurfaceElevated.G, palette.SurfaceElevated.B, 0.86f);
            _fullscreenHudPill.AddThemeStyleboxOverride(
                "panel",
                WorkspaceThemeManager.CreateFlatBox(bg, palette.BorderStrong, borderWidth: 1, cornerRadius: 6, padH: 8, padV: 4));
        }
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

    private void ApplyAppSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var targetMsaa = settings.ViewportMsaa switch
        {
            ViewportMsaaLevel.Off => Godot.Viewport.Msaa.Disabled,
            ViewportMsaaLevel.Msaa4x => Godot.Viewport.Msaa.Msaa4X,
            ViewportMsaaLevel.Msaa8x => Godot.Viewport.Msaa.Msaa8X,
            _ => Godot.Viewport.Msaa.Msaa2X
        };
        if (_sceneViewport is not null)
            _sceneViewport.Msaa3D = targetMsaa;
        _assetBrowserPanel?.SetPreviewMsaa(targetMsaa);
        _communityMarketplaceDialog?.NotifySettingsChanged();

        if (!_isHeadless && !_disableVSync)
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

        if (_orbitCamera is not null)
        {
            _orbitCamera.OrbitSensitivity = settings.ViewportOrbitSensitivity;
            _orbitCamera.InvertOrbitY = settings.InvertViewportOrbitY;
        }

        if (_selectionHighlight is not null && !_isRenderingExport)
            _selectionHighlight.Enabled = settings.ShowSelectionHighlight;

        _windowChrome?.SetIntegratedChromeEnabled(settings.UseIntegratedTitleBar);
        _commandHistory.MaxHistoryDepth = settings.MaxUndoHistoryDepth;
        _graphController?.ConfigureGrid(settings.SceneFlowSnapToGrid, settings.SceneFlowGridStep);

        if (!settings.AutoSaveEnabled)
            _autoSaveCoordinator?.ResetElapsedTimer();

        if (_sceneRenderer is not null)
            _sceneRenderer.UncapFpsDuringExport = settings.UncapFpsDuringExport;

        if (_packageController is not null)
            _packageController.UseNativeFileDialogs = settings.UseNativeFileDialogs;
        _fileDialogs?.ApplyNativePreference();

        _exportDialog?.ApplyAppSettings(settings);
        _export3DDialog?.ApplyAppSettings(settings);
        _batchRenderQueueDialog?.ApplyAppSettings(settings);
        _shortcuts = new KeyboardShortcutMap(settings.KeyBindings);
        RefreshShortcutHints();
        Loc.SetLocale(settings.LocaleCode);

        if (!string.Equals(WorkspaceThemeManager.CurrentThemeId, settings.ThemeId, StringComparison.OrdinalIgnoreCase))
        {
            if (!WorkspaceThemeManager.SetTheme(settings.ThemeId, this))
                WorkspaceThemeManager.SetTheme(WorkspaceThemeManager.DarkThemeId, this);
        }

        UpdateWindowTitle();
    }

    private void OnSettingsRestartRequested()
    {
        void Relaunch()
        {
            try
            {
                _autoSaveCoordinator?.PerformCleanShutdown();
                var exePath = OS.GetExecutablePath();
                // Godot 4 uses "editor" / "template" feature tags ("standalone" was removed in Godot 4).
                // Exported release templates are compiled with disable_path_overrides=yes and abort if --path is passed.
                string[] args = OS.HasFeature("editor") && !OS.HasFeature("template")
                    ? ["--path", ProjectSettings.GlobalizePath("res://")]
                    : [];
                OS.CreateProcess(exePath, args);
                GetTree().Quit(0);
            }
            catch (Exception ex)
            {
                SetStatus(Loc.Format("workspace.relaunch_failed", ex.Message), isError: true);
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
}
