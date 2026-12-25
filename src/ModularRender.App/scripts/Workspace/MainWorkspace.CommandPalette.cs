using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.UI;
using ModularRender.App.Viewport;
using ModularRender.Core.Commands;
using ModularRender.Core.Export;
using ModularRender.Core.Packaging;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;

namespace ModularRender.App;

public partial class MainWorkspace
{
    private void RunAutoDirectCameras()
    {
        if (RejectEditWhilePlaying())
            return;

        if (_compiledTimeline is null)
            return;

        var generated = SmartStoryboardGenerator.GenerateShots(_project, _compiledTimeline);
        if (generated.Count == 0)
        {
            SetStatus(Loc.T("palette.auto_direct_empty"), isError: true);
            return;
        }

        var commands = new List<IEditCommand>();
        if (!_project.CameraTrack.Enabled)
            commands.Add(new SetCameraTrackEnabledCommand(_project, true));

        foreach (var existing in _project.CameraTrack.Shots.ToArray())
            commands.Add(new RemoveCameraShotCommand(_project, existing.ShotId));

        foreach (var shot in generated)
            commands.Add(new AddCameraShotCommand(_project, shot));

        _commandHistory.Execute(new CompositeCommand(Loc.T("palette.auto_direct_cameras"), commands), allowMerge: false);
        SetStatus(Loc.Format("palette.auto_direct_done", generated.Count), isError: false);
    }

    private void OpenProjectDoctor()
    {
        if (_projectDoctorDialog is null)
        {
            _projectDoctorDialog = new ProjectDoctorDialog(
                () => ProjectHealthChecker.Inspect(_project, _animationLibrary, _assetResolver, _packageController?.CurrentProjectPath),
                openMarketplace: OpenCommunityMarketplace,
                relinkFile: RelinkProjectDoctorFile,
                installMissingPack: OpenCommunityMarketplaceForPack);
            AddChild(_projectDoctorDialog);
        }

        _projectDoctorDialog.OpenDoctor();
    }

    private void RelinkProjectDoctorFile(ProjectHealthIssue issue, Action onRelinked)
    {
        var brokenPath = issue.QuickFixTargetId ?? issue.TargetPathOrId;
        if (string.IsNullOrWhiteSpace(brokenPath))
            return;

        var title = Loc.Format("project_doctor.relink_dialog_title", Path.GetFileName(brokenPath));
        var filters = ProjectAssetRelinker.GetSuggestedFileFilters(issue);
        OpenLocateFileDialog(title, filters, brokenPath, selectedPath =>
        {
            var cmd = ProjectAssetRelinker.BuildRelinkCommand(
                _project,
                brokenPath,
                selectedPath,
                out var updatedCount,
                _assetResolver);
            if (cmd is null || updatedCount == 0)
            {
                SetStatus(Loc.Format("project_doctor.relink_no_match", Path.GetFileName(brokenPath)), isError: true);
                return;
            }

            _commandHistory.Execute(cmd, allowMerge: false);
            _customShaderStage?.ForceReloadShaderFiles();
            SetStatus(Loc.Format("project_doctor.relink_done", Path.GetFileName(selectedPath), updatedCount), isError: false);
            onRelinked();
        });
    }

    private void OpenCommandPalette(string? initialQuery = null)
    {
        if (_commandPalette is null)
            return;

        if (_commandPalette.Visible)
        {
            _commandPalette.HidePalette();
            return;
        }

        var actions = BuildCommandPaletteActions();
        _commandPalette.ShowPalette(actions, initialQuery);
    }

    private string FormatShortcutHint(string actionId) =>
        GodotKeyBindingHelper.FormatAction(_shortcuts, actionId);

    private bool TryDispatchWorkspaceShortcut(InputEventKey keyEvent)
    {
        if (!GodotKeyBindingHelper.TryFromKeyEvent(keyEvent, out var chord) || chord.IsEmpty)
            return false;

        var focusOwner = GetViewport().GuiGetFocusOwner();
        var isTextInputFocused = focusOwner is LineEdit or TextEdit or CodeEdit;

        // Command Palette works regardless of focus (default Ctrl+Shift+P)
        if (_shortcuts.Matches(ShortcutActionIds.CommandPalette, chord) &&
            (!isTextInputFocused || chord.Primary || chord.Alt || chord.Key.StartsWith('F')))
        {
            OpenCommandPalette();
            return true;
        }

        // Fullscreen exit on Escape (always available even if F11 is rebound)
        if (_isViewportFullscreen && keyEvent.Keycode == Key.Escape && !chord.Primary && !chord.Shift && !chord.Alt)
        {
            SetViewportFullscreen(false);
            return true;
        }

        // Guard bare single-key / Shift-only shortcuts while typing into text inputs
        var isFunctionKey = chord.Key.Length >= 2 && chord.Key[0] == 'F' && char.IsDigit(chord.Key[1]);
        var allowWhenTyping = chord.Primary || chord.Alt || isFunctionKey;

        // --- General & View ---
        if (_shortcuts.Matches(ShortcutActionIds.ToggleFullscreen, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            ToggleViewportFullscreen();
            return true;
        }

        if (_isViewportFullscreen &&
            _shortcuts.Matches(ShortcutActionIds.ToggleFullscreenHud, chord) &&
            (!isTextInputFocused || allowWhenTyping))
        {
            ToggleFullscreenTransportControls();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.OpenSettings, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            _settingsOverlay?.ShowSettings();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.OpenProjectLauncher, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            RefreshLauncherRecoverySessions();
            _launcherOverlay?.ShowLauncher(canReturnToWorkspace: _hasActiveUserSession);
            return true;
        }

        // --- Edit (Undo / Redo) ---
        if ((_shortcuts.Matches(ShortcutActionIds.Redo, chord) ||
             _shortcuts.Matches(ShortcutActionIds.RedoAlt, chord)) &&
            (!isTextInputFocused || allowWhenTyping))
        {
            if (!RejectEditWhilePlaying())
                _graphController?.Redo();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.Undo, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            if (!RejectEditWhilePlaying())
                _graphController?.Undo();
            return true;
        }

        // --- File & Export ---
        if (_shortcuts.Matches(ShortcutActionIds.NewEmptyProject, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            StartNewEmptyProjectWithConfirm();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.SaveSelfContained, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            _packageController?.PromptSaveProject(ProjectBundleMode.SelfContainedBundleAll);
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.SaveProjectAs, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            _packageController?.PromptSaveProject(ProjectBundleMode.ReferenceBuiltinsEmbedCustom);
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.SaveProject, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            _packageController?.QuickSaveOrPrompt();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.OpenProject, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            ConfirmDiscardUnsavedChanges(() => _packageController?.PromptOpenProject());
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.ExportRender, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            _exportDialog?.OpenWithTimeline(_compiledTimeline);
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.ExportCycles, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            _exportDialog?.OpenWithTimeline(_compiledTimeline, RenderEngineKind.BlenderCycles);
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.BatchRenderQueue, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            _batchRenderQueueDialog?.OpenDialog();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.Export3DScene, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            _export3DDialog?.OpenWithTimeline(_compiledTimeline);
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.SaveScenePrefab, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            OpenSaveScenePrefabDialog(ScenePrefabKind.SceneLayout);
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.OpenPackCreator, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            _packCreatorDialog?.OpenCreator();
            return true;
        }

        // --- View / Layout Toggles ---
        if (_shortcuts.Matches(ShortcutActionIds.TogglePathSplines, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            TogglePathSplinesVisibility();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.ToggleLightGizmos, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            ToggleLightGizmosVisibility();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.RetractAllPanels, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            _dockHost?.RetractAll();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.ResetDockLayout, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            _dockHost?.ResetDefaultLayout();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.FlipRenderTier, chord) && (!isTextInputFocused || allowWhenTyping))
        {
            FlipRenderTier();
            return true;
        }

        // Everything below must NOT hijack typing in text fields
        if (isTextInputFocused)
            return false;

        // --- Scene Flow Graph Clipboard & Selection ---
        if (_shortcuts.Matches(ShortcutActionIds.GraphCut, chord) && _graphController?.CutSelectedNodes() == true)
            return true;

        if (_shortcuts.Matches(ShortcutActionIds.GraphCopy, chord) && _graphController?.CopySelectedNodes() == true)
            return true;

        if (_shortcuts.Matches(ShortcutActionIds.GraphPaste, chord) && _graphController?.PasteNodes() == true)
            return true;

        if (_shortcuts.Matches(ShortcutActionIds.GraphDuplicate, chord) && _graphController?.DuplicateSelectedNodes() == true)
            return true;

        if (_shortcuts.Matches(ShortcutActionIds.GraphSelectAll, chord) && _graphController is not null)
        {
            _graphController.SelectAllNodes();
            return true;
        }

        // --- Playback & Camera ---
        if (_shortcuts.Matches(ShortcutActionIds.TogglePlayPause, chord))
        {
            TogglePlayPause();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.RestartPlayback, chord))
        {
            ScrubToTime(0f);
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.ToggleCameraMode, chord))
        {
            ToggleViewportCameraPilot();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.ToggleTransitionGhosts, chord) && _ghostsCheck is not null)
        {
            _ghostsCheck.ButtonPressed = !_ghostsCheck.ButtonPressed;
            return true;
        }

        // --- Timeline & Markers ---
        if (_shortcuts.Matches(ShortcutActionIds.AddMarkerAtPlayhead, chord))
        {
            if (!RejectEditWhilePlaying())
                _sequencerPanel?.AddMarkerAtPlayhead();
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.JumpPrevMarker, chord) &&
            _sequencerPanel?.JumpToRelativeMarker(previous: true) == true)
        {
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.JumpNextMarker, chord) &&
            _sequencerPanel?.JumpToRelativeMarker(previous: false) == true)
        {
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.ToggleSnapToMarkers, chord) && _sequencerPanel is not null)
        {
            _sequencerPanel.SnapToMarkers = !_sequencerPanel.SnapToMarkers;
            return true;
        }

        if (_shortcuts.Matches(ShortcutActionIds.RenameSelectedTimelineItem, chord) &&
            !RejectEditWhilePlaying() &&
            _sequencerPanel?.BeginRenameSelectedItem() == true)
        {
            return true;
        }

        if ((_shortcuts.Matches(ShortcutActionIds.DeleteSelectedTimelineItem, chord) ||
             (keyEvent.Keycode == Key.Backspace && !chord.Primary && !chord.Shift && !chord.Alt &&
              _shortcuts.GetBinding(ShortcutActionIds.DeleteSelectedTimelineItem) == new KeyBinding("Delete"))) &&
            _sequencerPanel?.HasFocusWithin() == true)
        {
            if (!RejectEditWhilePlaying())
                _sequencerPanel.DeleteSelectedItem();
            return true;
        }

        // --- 3D Viewport Transforms & Orbit Reset ---
        if (_shortcuts.Matches(ShortcutActionIds.ViewportResetOrbit, chord) && _orbitCamera is not null)
        {
            ResetOrbitCameraFromAction();
            return true;
        }

        if (_viewportTransform?.HandleKeyInput(keyEvent) == true)
            return true;

        return false;
    }

    private void StartNewEmptyProjectWithConfirm()
    {
        ConfirmDiscardUnsavedChanges(() =>
        {
            _packageController?.ClearCurrentProjectPath();
            _autoSaveCoordinator?.ResetTracking(clearCurrentSessionFiles: true, deleteAdoptedRecovery: true);
            LoadSceneProject(CreateEmptySceneProject(), emitStartupLogs: false);
            _hasActiveUserSession = true;
        });
    }

    private void TogglePathSplinesVisibility()
    {
        if (_pathSplineViewport is null)
            return;

        _pathSplineViewport.Enabled = !_pathSplineViewport.Enabled;
        _pathSplineViewport.UpdateVisuals(_playbackTime);
        RefreshViewMenuItems();
    }

    private void ToggleLightGizmosVisibility()
    {
        if (_lightStage is null)
            return;

        _lightStage.ShowLightGizmos = !_lightStage.ShowLightGizmos;
        RefreshViewMenuItems();
    }

    private void ResetOrbitCameraFromAction()
    {
        _pilotFreeOrbit = true;
        _orbitCamera?.ResetView();
        UpdateCameraModeButton();
        _sequencerPanel?.SetCameraFollowToggleVisual(false);
    }

    private void ApplyBuiltInLutFromPalette(BuiltInLutPresetId preset)
    {
        if (RejectEditWhilePlaying())
            return;

        var current = _project.EnvironmentTrack;
        var nextPostFx = (current.PostFx ?? new EnvironmentPostFxSettings()) with
        {
            LutPreset = preset,
            LutFilePath = preset == BuiltInLutPresetId.CustomCubeFile ? current.PostFx?.LutFilePath : null
        };
        var updatedTrack = current with { PostFx = nextPostFx };
        _commandHistory.Execute(new UpdateEnvironmentTrackCommand(_project, updatedTrack), allowMerge: false);
        SetStatus(Loc.Format("palette.status_lut_applied", BuiltInLutCatalog.GetDisplayName(preset)), isError: false);
    }

    private void RefreshFileMenuItems()
    {
        if (_fileMenuButton is null)
            return;

        var filePopup = _fileMenuButton.GetPopup();
        filePopup.Clear();
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.project_launcher"), _shortcuts, ShortcutActionIds.OpenProjectLauncher), 7);
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.new_empty"), _shortcuts, ShortcutActionIds.NewEmptyProject), 8);
        filePopup.AddItem(Loc.T("menu.file.rename_scene"), 13);
        filePopup.AddSeparator();
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.save"), _shortcuts, ShortcutActionIds.SaveProject), 1);
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.save_as"), _shortcuts, ShortcutActionIds.SaveProjectAs), 2);
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.save_self_contained"), _shortcuts, ShortcutActionIds.SaveSelfContained), 3);
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.open"), _shortcuts, ShortcutActionIds.OpenProject), 4);
        filePopup.AddItem(Loc.T("menu.file.import_character"), 10);
        filePopup.AddItem(Loc.T("menu.file.import_prop"), 12);
        filePopup.AddItem(Loc.T("menu.file.import_liquid_cache"), 18);
        filePopup.AddItem(Loc.T("menu.file.import_scenery"), 9);
        filePopup.AddItem(Loc.T("menu.file.import_mmd_motion"), 14);
        filePopup.AddItem(Loc.T("menu.file.webcam_mocap"), 22);
        filePopup.AddItem(Loc.T("menu.file.import_folder"), 15);
        filePopup.AddSeparator();
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.save_prefab"), _shortcuts, ShortcutActionIds.SaveScenePrefab), 20);
        filePopup.AddItem(Loc.T("menu.file.import_prefab"), 21);
        filePopup.AddSeparator();
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.export"), _shortcuts, ShortcutActionIds.ExportRender), 6);
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.export_cycles"), _shortcuts, ShortcutActionIds.ExportCycles), 17);
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.batch_render_queue"), _shortcuts, ShortcutActionIds.BatchRenderQueue), 19);
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.export_3d"), _shortcuts, ShortcutActionIds.Export3DScene), 16);
        filePopup.AddSeparator();
        filePopup.AddItem(GodotKeyBindingHelper.AppendMenuShortcut(Loc.T("menu.file.settings"), _shortcuts, ShortcutActionIds.OpenSettings), 11);
    }

    private void RefreshShortcutHints()
    {
        RefreshFileMenuItems();
        RefreshViewMenuItems();
        UpdateUndoRedoButtons();
        UpdateLookbookToolbarVisuals(_project.EnvironmentTrack.DefaultPreset);

        if (_settingsButton is not null)
        {
            var hint = FormatShortcutHint(ShortcutActionIds.OpenSettings);
            var baseTip = Loc.T("menu.settings.tooltip");
            _settingsButton.TooltipText = string.IsNullOrEmpty(hint) ? baseTip : $"{baseTip} ({hint})";
        }

        if (_commandPaletteButton is not null)
        {
            var hint = FormatShortcutHint(ShortcutActionIds.CommandPalette);
            _commandPaletteButton.TooltipText = string.IsNullOrEmpty(hint)
                ? Loc.T("menu.palette.tooltip_unbound")
                : Loc.Format("menu.palette.tooltip", hint);
        }
    }

    private List<WorkspacePaletteAction> BuildCommandPaletteActions()
    {
        var actions = new List<WorkspacePaletteAction>();

        void Add(
            string id,
            string category,
            string title,
            Action execute,
            string subtitle = "",
            string keywords = "",
            string? shortcutActionId = null,
            bool isEnabled = true,
            int priority = 0)
        {
            var shortcutDisplay = !string.IsNullOrEmpty(shortcutActionId)
                ? FormatShortcutHint(shortcutActionId)
                : string.Empty;

            actions.Add(new WorkspacePaletteAction(
                new CommandPaletteItem(
                    Id: id,
                    Category: category,
                    Title: title,
                    Subtitle: subtitle,
                    Keywords: keywords,
                    ShortcutDisplay: shortcutDisplay,
                    IsEnabled: isEnabled,
                    BasePriority: priority),
                execute));
        }

        var catFile = Loc.T("palette.cat_file");
        var catEdit = Loc.T("palette.cat_edit");
        var catView = Loc.T("palette.cat_view");
        var catDock = Loc.T("palette.cat_dock");
        var catPlayback = Loc.T("palette.cat_playback");
        var catTimeline = Loc.T("palette.cat_timeline");
        var catViewport = Loc.T("palette.cat_viewport");
        var catPacks = Loc.T("palette.cat_packs");
        var catLookbook = Loc.T("palette.cat_lookbook");
        var catLut = Loc.T("palette.cat_lut");
        var catTheme = Loc.T("palette.cat_theme");
        var catPrefab = Loc.T("palette.cat_prefab");
        var catGraph = Loc.T("palette.cat_graph");
        var catPlugins = Loc.T("palette.cat_plugins");

        // --- File & Export ---
        Add("cmd.file.save", catFile, Loc.T("shortcuts.action_save"), () => _packageController?.QuickSaveOrPrompt(),
            keywords: "save mrender project archive", shortcutActionId: ShortcutActionIds.SaveProject, priority: 30);
        Add("cmd.file.save_as", catFile, Loc.T("shortcuts.action_save_as"), () => _packageController?.PromptSaveProject(ProjectBundleMode.ReferenceBuiltinsEmbedCustom),
            keywords: "save as mrender copy", shortcutActionId: ShortcutActionIds.SaveProjectAs, priority: 20);
        Add("cmd.file.save_self_contained", catFile, Loc.T("shortcuts.action_save_self_contained"), () => _packageController?.PromptSaveProject(ProjectBundleMode.SelfContainedBundleAll),
            keywords: "bundle all self contained portable mrender", shortcutActionId: ShortcutActionIds.SaveSelfContained, priority: 18);
        Add("cmd.file.open", catFile, Loc.T("shortcuts.action_open"), () => ConfirmDiscardUnsavedChanges(() => _packageController?.PromptOpenProject()),
            keywords: "open load mrender project", shortcutActionId: ShortcutActionIds.OpenProject, priority: 28);
        Add("cmd.file.new_empty", catFile, Loc.T("shortcuts.action_new_empty"), StartNewEmptyProjectWithConfirm,
            keywords: "new blank empty project scene", shortcutActionId: ShortcutActionIds.NewEmptyProject, priority: 22);
        Add("cmd.file.launcher", catFile, Loc.T("shortcuts.action_project_launcher"), () =>
            {
                RefreshLauncherRecoverySessions();
                _launcherOverlay?.ShowLauncher(canReturnToWorkspace: _hasActiveUserSession);
            },
            keywords: "launcher recent projects crash recovery", shortcutActionId: ShortcutActionIds.OpenProjectLauncher, priority: 18);
        Add("cmd.file.rename_scene", catFile, Loc.T("menu.file.rename_scene"), OpenRenameSceneDialog,
            keywords: "rename scene title project name", priority: 14);
        Add("cmd.file.export", catFile, Loc.T("shortcuts.action_export"), () => _exportDialog?.OpenWithTimeline(_compiledTimeline),
            keywords: "export render mp4 webm mkv png exr video sequence", shortcutActionId: ShortcutActionIds.ExportRender, priority: 28);
        Add("cmd.file.export_cycles", catFile, Loc.T("shortcuts.action_export_cycles"), () => _exportDialog?.OpenWithTimeline(_compiledTimeline, RenderEngineKind.BlenderCycles),
            keywords: "blender cycles offline photorealistic path trace render", shortcutActionId: ShortcutActionIds.ExportCycles, priority: 24);
        Add("cmd.file.batch_queue", catFile, Loc.T("shortcuts.action_batch_render"), () => _batchRenderQueueDialog?.OpenDialog(),
            keywords: "batch multi shot queue render mrbatch", shortcutActionId: ShortcutActionIds.BatchRenderQueue, priority: 24);
        Add("cmd.file.export_3d", catFile, Loc.T("shortcuts.action_export_3d"), () => _export3DDialog?.OpenWithTimeline(_compiledTimeline),
            keywords: "export 3d scene glb gltf usda usdz fbx", shortcutActionId: ShortcutActionIds.Export3DScene, priority: 24);
        Add("cmd.file.import_character", catFile, Loc.T("menu.file.import_character"), () =>
        {
            _pendingViewportSpawn = null;
            _characterImportDialog?.OpenDialog();
        },
            keywords: "import character glb gltf vrm fbx pmx pmd mmd", priority: 16);
        Add("cmd.file.import_prop", catFile, Loc.T("menu.file.import_prop"), PromptImportCustomProp,
            keywords: "import custom prop object furniture glb fbx", priority: 14);
        Add("cmd.file.import_liquid", catFile, Loc.T("menu.file.import_liquid_cache"), PromptImportLiquidCache,
            keywords: "import liquid water cache alembic abc mantaflow", priority: 12);
        Add("cmd.file.import_scenery", catFile, Loc.T("menu.file.import_scenery"), PromptImportScenery,
            keywords: "import scenery environment stage glb fbx", priority: 14);
        Add("cmd.file.import_motion", catFile, Loc.T("menu.file.import_mmd_motion"), PromptImportMmdMotion,
            keywords: "import motion clip pose bvh mocap cmu bandai mixamo vmd vpd glb fbx trim loop", priority: 14);
        Add("cmd.file.webcam_mocap", catFile, Loc.T("menu.file.webcam_mocap"), PromptWebcamMocap,
            keywords: "webcam video camera pose capture mocap mediapipe bvh mrpose", priority: 16);
        Add("cmd.file.import_folder", catFile, Loc.T("menu.file.import_folder"), () => PromptImportDirectory(DirectoryImportScope.All),
            keywords: "import folder directory batch scan bvh", priority: 14);
        Add("cmd.file.save_prefab", catFile, Loc.T("shortcuts.action_save_prefab"), () => OpenSaveScenePrefabDialog(ScenePrefabKind.SceneLayout),
            keywords: "save scene prefab preset mrprefab", shortcutActionId: ShortcutActionIds.SaveScenePrefab, priority: 16);
        Add("cmd.file.import_prefab", catFile, Loc.T("menu.file.import_prefab"), PromptImportScenePrefab,
            keywords: "import scene prefab preset mrprefab", priority: 12);
        Add("cmd.file.project_doctor", catFile, Loc.T("palette.project_doctor"), OpenProjectDoctor,
            keywords: "project doctor health check diagnostics missing packs broken paths assets", priority: 20);
        Add("cmd.camera.auto_direct", catGraph, Loc.T("palette.auto_direct_cameras"), RunAutoDirectCameras,
            keywords: "auto direct camera shots storyboard smart director cuts", isEnabled: !_isPlaying && _compiledTimeline is not null, priority: 20);
        Add("cmd.file.settings", catFile, Loc.T("shortcuts.action_settings"), () => _settingsOverlay?.ShowSettings(),
            keywords: "settings preferences vulkan opengl msaa theme autosave", shortcutActionId: ShortcutActionIds.OpenSettings, priority: 26);
        Add("cmd.file.shortcuts_settings", catFile, Loc.T("palette.open_shortcuts_settings"), () => _settingsOverlay?.ShowSettings(AppSettingsOverlay.ShortcutsCategoryIndex),
            keywords: "keyboard shortcuts keymap hotkeys rebind customize", priority: 24);
        Add("cmd.file.plugins_settings", catPlugins, Loc.T("palette.manage_plugins"), () => _settingsOverlay?.ShowSettings(AppSettingsOverlay.PluginsCategoryIndex),
            keywords: "plugins extensions addons trust security mrplugin manager", priority: 24);
        Add("cmd.plugins.reload", catPlugins, Loc.T("palette.reload_plugins"), () =>
            {
                _pluginManager?.ReloadPlugins(emitNotifications: true);
                SetStatus(Loc.T("plugins.status_reloaded"), isError: false);
            },
            keywords: "plugins reload refresh extensions", priority: 14);

        // --- Packs ---
        Add("cmd.marketplace.open", catPacks, Loc.T("palette.open_community_marketplace"), OpenCommunityMarketplace,
            keywords: "community marketplace repository browse download packs models scenes animations", priority: 22);
        Add("cmd.marketplace.feeds", catPacks, Loc.T("palette.manage_community_feeds"), () => _settingsOverlay?.ShowSettings(AppSettingsOverlay.CommunityCategoryIndex),
            keywords: "community marketplace feeds repositories url custom cache", priority: 18);
        Add("cmd.packs.creator", catPacks, Loc.T("shortcuts.action_pack_creator"), () => _packCreatorDialog?.OpenCreator(),
            keywords: "pack creator validator mrpack mranim", shortcutActionId: ShortcutActionIds.OpenPackCreator, priority: 16);
        Add("cmd.packs.import", catPacks, Loc.T("menu.packs.import"), () => _packageController?.PromptImportPack(),
            keywords: "import animation pack mrpack mranim", priority: 14);
        Add("cmd.packs.export_selected", catPacks, Loc.T("menu.packs.export_selected"), () => _packageController?.PromptExportSelectedAnimation(),
            keywords: "export selected animation mranim", priority: 10);
        Add("cmd.packs.export_active", catPacks, Loc.T("menu.packs.export_active"), () => _packageController?.PromptExportActivePack(),
            keywords: "export active pack mrpack", priority: 10);

        // --- Edit ---
        Add("cmd.edit.undo", catEdit, Loc.T("shortcuts.action_undo"), () =>
            {
                if (!RejectEditWhilePlaying())
                    _graphController?.Undo();
            },
            subtitle: _commandHistory.CanUndo ? (_commandHistory.UndoDescription ?? string.Empty) : Loc.T("menu.edit.nothing_to_undo"),
            keywords: "undo revert history",
            shortcutActionId: ShortcutActionIds.Undo,
            isEnabled: !_isPlaying && _commandHistory.CanUndo,
            priority: 25);
        Add("cmd.edit.redo", catEdit, Loc.T("shortcuts.action_redo"), () =>
            {
                if (!RejectEditWhilePlaying())
                    _graphController?.Redo();
            },
            subtitle: _commandHistory.CanRedo ? (_commandHistory.RedoDescription ?? string.Empty) : Loc.T("menu.edit.nothing_to_redo"),
            keywords: "redo history",
            shortcutActionId: ShortcutActionIds.Redo,
            isEnabled: !_isPlaying && _commandHistory.CanRedo,
            priority: 24);

        // --- Scene Flow Graph ---
        Add("cmd.graph.arrange_vertical", catGraph, Loc.T("palette.graph_arrange_vertical"), () =>
            {
                if (!RejectEditWhilePlaying())
                    _graphController?.ArrangeNodesVertically();
            },
            keywords: "arrange layout vertical scene flow graph nodes",
            isEnabled: !_isPlaying && _graphController is not null,
            priority: 14);
        Add("cmd.graph.snap_all", catGraph, Loc.T("palette.graph_snap_all"), () =>
            {
                if (!RejectEditWhilePlaying())
                    _graphController?.SnapAllNodesToGrid();
            },
            keywords: "snap grid align graph nodes",
            isEnabled: !_isPlaying && _graphController is not null,
            priority: 12);
        Add("cmd.graph.select_all", catGraph, Loc.T("shortcuts.action_graph_select_all"), () => _graphController?.SelectAllNodes(),
            keywords: "select all graph nodes",
            shortcutActionId: ShortcutActionIds.GraphSelectAll,
            isEnabled: _graphController is not null,
            priority: 10);
        Add("cmd.graph.duplicate", catGraph, Loc.T("shortcuts.action_graph_duplicate"), () => _graphController?.DuplicateSelectedNodes(),
            keywords: "duplicate clone graph nodes",
            shortcutActionId: ShortcutActionIds.GraphDuplicate,
            isEnabled: !_isPlaying && _graphController is not null,
            priority: 10);

        // --- Multi-Object Selection ---
        Add("cmd.select.all_objects", catEdit, Loc.T("multi_select.cmd_select_all_objects"), () =>
            {
                _sequencerPanel?.SetMultiSelection(BatchSceneObjectUpdater.GetAllSceneObjects(_project));
            },
            keywords: "select all objects batch scale resize multi models characters props lights sceneries",
            isEnabled: _sequencerPanel is not null && BatchSceneObjectUpdater.GetAllSceneObjects(_project).Count > 0,
            priority: 18);
        Add("cmd.select.all_characters", catEdit, Loc.T("multi_select.cmd_select_all_chars"), () =>
            {
                var chars = _project.CharacterTracks
                    .Select(c => new SceneObjectRef(SceneObjectKind.Character, c.TrackId))
                    .ToList();
                _sequencerPanel?.SetMultiSelection(chars);
            },
            keywords: "select all characters actors models batch scale resize multi",
            isEnabled: _sequencerPanel is not null && _project.CharacterTracks.Count > 0,
            priority: 16);
        Add("cmd.select.all_props", catEdit, Loc.T("multi_select.cmd_select_all_props"), () =>
            {
                var props = _project.Props
                    .Select(p => new SceneObjectRef(SceneObjectKind.Prop, p.PropId))
                    .ToList();
                _sequencerPanel?.SetMultiSelection(props);
            },
            keywords: "select all props objects furniture batch scale resize multi",
            isEnabled: _sequencerPanel is not null && _project.Props.Count > 0,
            priority: 14);
        Add("cmd.select.clear", catEdit, Loc.T("multi_select.cmd_clear_selection"), () =>
            {
                _sequencerPanel?.SetMultiSelection([]);
            },
            keywords: "clear deselect selection multi objects",
            isEnabled: _sequencerPanel is not null && (_sequencerPanel.SelectedObjects.Count > 0 || _sequencerPanel.CurrentSelection.Kind != SequencerSelectionKind.None),
            priority: 10);

        // --- Playback & Camera ---
        Add("cmd.playback.toggle", catPlayback, Loc.T("shortcuts.action_play_pause"), TogglePlayPause,
            subtitle: _isPlaying ? Loc.T("transport.pause") : Loc.T("transport.play"),
            keywords: "play pause toggle playback transport",
            shortcutActionId: ShortcutActionIds.TogglePlayPause,
            priority: 26);
        Add("cmd.playback.restart", catPlayback, Loc.T("shortcuts.action_restart"), () => ScrubToTime(0f),
            keywords: "restart rewind zero start playback",
            shortcutActionId: ShortcutActionIds.RestartPlayback,
            priority: 18);
        Add("cmd.playback.loop", catPlayback, Loc.T("palette.toggle_loop"), () =>
            {
                if (_loopCheck is not null)
                    _loopCheck.ButtonPressed = !_loopCheck.ButtonPressed;
            },
            subtitle: _loopPlayback ? Loc.T("common.enabled") : Loc.T("common.disabled"),
            keywords: "loop repeat playback",
            priority: 14);
        Add("cmd.playback.camera_mode", catPlayback, Loc.T("shortcuts.action_camera_mode"), ToggleViewportCameraPilot,
            subtitle: _pilotFreeOrbit ? Loc.T("transport.cam_free_orbit_short") : Loc.T("transport.cam_director_short"),
            keywords: "camera director orbit pilot toggle",
            shortcutActionId: ShortcutActionIds.ToggleCameraMode,
            priority: 20);
        Add("cmd.playback.ghosts", catPlayback, Loc.T("shortcuts.action_ghosts"), () =>
            {
                if (_ghostsCheck is not null)
                    _ghostsCheck.ButtonPressed = !_ghostsCheck.ButtonPressed;
            },
            subtitle: _ghostsCheck?.ButtonPressed == true ? Loc.T("common.enabled") : Loc.T("common.disabled"),
            keywords: "transition ghosts onion skin preview",
            shortcutActionId: ShortcutActionIds.ToggleTransitionGhosts,
            priority: 16);

        // --- Timeline & Markers ---
        Add("cmd.timeline.add_marker", catTimeline, Loc.T("shortcuts.action_add_marker"), () =>
            {
                if (!RejectEditWhilePlaying())
                    _sequencerPanel?.AddMarkerAtPlayhead();
            },
            keywords: "add timeline marker bookmark beat",
            shortcutActionId: ShortcutActionIds.AddMarkerAtPlayhead,
            isEnabled: !_isPlaying,
            priority: 18);
        Add("cmd.timeline.prev_marker", catTimeline, Loc.T("shortcuts.action_prev_marker"), () => _sequencerPanel?.JumpToRelativeMarker(previous: true),
            keywords: "previous marker jump seek timeline",
            shortcutActionId: ShortcutActionIds.JumpPrevMarker,
            isEnabled: _project.TimelineMarkers.Count > 0,
            priority: 14);
        Add("cmd.timeline.next_marker", catTimeline, Loc.T("shortcuts.action_next_marker"), () => _sequencerPanel?.JumpToRelativeMarker(previous: false),
            keywords: "next marker jump seek timeline",
            shortcutActionId: ShortcutActionIds.JumpNextMarker,
            isEnabled: _project.TimelineMarkers.Count > 0,
            priority: 14);
        Add("cmd.timeline.snap_markers", catTimeline, Loc.T("shortcuts.action_toggle_snap"), () =>
            {
                if (_sequencerPanel is not null)
                    _sequencerPanel.SnapToMarkers = !_sequencerPanel.SnapToMarkers;
            },
            subtitle: _sequencerPanel?.SnapToMarkers == true ? Loc.T("common.enabled") : Loc.T("common.disabled"),
            keywords: "snap markers magnet timeline",
            shortcutActionId: ShortcutActionIds.ToggleSnapToMarkers,
            priority: 14);

        // --- Deterministic Particle / VFX Emitters ---
        var catVfx = Loc.T("palette.cat_vfx");
        void AddVfxCommand(string idSuffix, ModularRender.Core.Physics.ParticleVfxPreset preset, string labelKey, string kw) =>
            Add($"cmd.vfx.{idSuffix}", catVfx, Loc.Format("palette.add_vfx", Loc.T(labelKey)), () =>
                {
                    if (!RejectEditWhilePlaying())
                        _sequencerPanel?.AddParticleEmitterProp(preset);
                },
                keywords: $"particle vfx emitter prop {kw}",
                isEnabled: !_isPlaying,
                priority: 13);

        AddVfxCommand("rain", ModularRender.Core.Physics.ParticleVfxPreset.Rain, "particles.preset_rain", "rain storm weather drops");
        AddVfxCommand("snow", ModularRender.Core.Physics.ParticleVfxPreset.Snow, "particles.preset_snow", "snow winter flakes weather");
        AddVfxCommand("dust", ModularRender.Core.Physics.ParticleVfxPreset.DustMotes, "particles.preset_dust", "dust motes floating light shaft bokeh");
        AddVfxCommand("sparks", ModularRender.Core.Physics.ParticleVfxPreset.Sparks, "particles.preset_sparks", "sparks embers fire glow bounce");
        AddVfxCommand("fog", ModularRender.Core.Physics.ParticleVfxPreset.FogSmokeCards, "particles.preset_fog", "fog smoke mist cloud cards");

        // --- 3D Viewport & View ---
        Add("cmd.viewport.move", catViewport, Loc.T("shortcuts.action_viewport_move"), () => _viewportTransform?.BeginTransform(ViewportTransformController.TransformMode.Move),
            keywords: "grab move translate 3d viewport",
            shortcutActionId: ShortcutActionIds.ViewportMove,
            isEnabled: !_isPlaying,
            priority: 16);
        Add("cmd.viewport.rotate", catViewport, Loc.T("shortcuts.action_viewport_rotate"), () => _viewportTransform?.BeginTransform(ViewportTransformController.TransformMode.Rotate),
            keywords: "rotate turn 3d viewport",
            shortcutActionId: ShortcutActionIds.ViewportRotate,
            isEnabled: !_isPlaying,
            priority: 16);
        Add("cmd.viewport.scale", catViewport, Loc.T("shortcuts.action_viewport_scale"), () => _viewportTransform?.BeginTransform(ViewportTransformController.TransformMode.Scale),
            keywords: "scale resize 3d viewport",
            shortcutActionId: ShortcutActionIds.ViewportScale,
            isEnabled: !_isPlaying,
            priority: 16);
        Add("cmd.viewport.reset_orbit", catViewport, Loc.T("shortcuts.action_reset_orbit"), ResetOrbitCameraFromAction,
            keywords: "reset orbit focus camera 3d",
            shortcutActionId: ShortcutActionIds.ViewportResetOrbit,
            priority: 18);
        Add("cmd.view.fullscreen", catView, Loc.T("shortcuts.action_fullscreen"), ToggleViewportFullscreen,
            subtitle: _isViewportFullscreen ? Loc.T("common.enabled") : Loc.T("common.disabled"),
            keywords: "fullscreen scene viewer focus",
            shortcutActionId: ShortcutActionIds.ToggleFullscreen,
            priority: 22);
        Add("cmd.view.path_splines", catView, Loc.T("shortcuts.action_toggle_splines"), TogglePathSplinesVisibility,
            subtitle: (_pathSplineViewport?.Enabled ?? true) ? Loc.T("common.enabled") : Loc.T("common.disabled"),
            keywords: "path splines 3d curves dolly gizmos",
            shortcutActionId: ShortcutActionIds.TogglePathSplines,
            priority: 14);
        Add("cmd.view.light_gizmos", catView, Loc.T("shortcuts.action_toggle_lights"), ToggleLightGizmosVisibility,
            subtitle: (_lightStage?.ShowLightGizmos ?? true) ? Loc.T("common.enabled") : Loc.T("common.disabled"),
            keywords: "light gizmos point spot area 3d",
            shortcutActionId: ShortcutActionIds.ToggleLightGizmos,
            priority: 14);
        Add("cmd.view.retract_all", catView, Loc.T("menu.view.retract_all"), () => _dockHost?.RetractAll(),
            keywords: "retract hide all dock panels focus viewport",
            shortcutActionId: ShortcutActionIds.RetractAllPanels,
            priority: 16);
        Add("cmd.view.pin_all", catView, Loc.T("menu.view.pin_all"), () => _dockHost?.PinAll(),
            keywords: "pin show all dock panels",
            priority: 12);
        Add("cmd.view.reset_layout", catView, Loc.T("menu.view.reset_layout"), () => _dockHost?.ResetDefaultLayout(),
            keywords: "reset default dock layout panels",
            shortcutActionId: ShortcutActionIds.ResetDockLayout,
            priority: 14);

        // --- Workspace Docks ---
        if (_dockHost is not null)
        {
            foreach (var panel in _dockHost.Panels)
            {
                var panelId = panel.PanelId;
                var stateTag = panel.State switch
                {
                    DockPanelState.Pinned => Loc.Format("dock.state_pinned", panel.Zone),
                    DockPanelState.OpenFlyout => Loc.Format("dock.state_open", panel.Zone),
                    _ => Loc.Format("dock.state_retracted", panel.Zone)
                };
                Add($"cmd.dock.{panelId}", catDock, Loc.Format("palette.toggle_dock", panel.Title), () => _dockHost.TogglePanel(panelId),
                    subtitle: stateTag,
                    keywords: $"dock panel window toggle show hide {panel.PanelId} {panel.Title} {panel.Zone}",
                    priority: 18);
            }
        }

        // --- Appearance Themes ---
        Add("cmd.theme.open_editor", catTheme, Loc.T("palette.open_theme_editor"), () =>
            {
                _themeEditorDialog?.OpenEditor(WorkspaceThemeManager.CurrentThemeId, startAsNewCopy: false);
            },
            keywords: "theme editor customize colors custom json skin appearance live preview",
            priority: 18);
        Add("cmd.theme.new_custom", catTheme, Loc.T("palette.new_custom_theme"), () =>
            {
                _themeEditorDialog?.OpenEditor(WorkspaceThemeManager.CurrentThemeId, startAsNewCopy: true);
            },
            keywords: "theme new create duplicate custom json skin appearance",
            priority: 15);
        Add("cmd.theme.reload_external", catTheme, Loc.T("palette.reload_user_themes"), () =>
            {
                var result = WorkspaceThemeManager.LoadUserThemes();
                var customCount = result.Themes.Count(t => !t.IsBuiltIn);
                SetStatus(
                    result.Warnings.Count == 0
                        ? Loc.Format("theme_editor.status_reloaded", customCount)
                        : Loc.Format("theme_editor.status_reloaded_warnings", customCount, result.Warnings.Count),
                    isError: false);
            },
            keywords: "theme reload refresh external json user themes folder",
            priority: 12);

        foreach (var theme in WorkspaceThemeManager.AvailableThemes)
        {
            var themeId = theme.Id;
            var themeName = WorkspaceThemeManager.GetDisplayName(theme);
            var isActive = string.Equals(WorkspaceThemeManager.CurrentThemeId, themeId, StringComparison.OrdinalIgnoreCase);
            var accessibilityKw = theme.IsHighContrast ? " high contrast accessibility wcag" : string.Empty;
            var customKw = theme.IsBuiltIn ? string.Empty : " custom user";
            Add($"cmd.theme.{themeId}", catTheme, Loc.Format("palette.switch_theme", themeName), () =>
                {
                    if (_appSettingsStore is not null)
                    {
                        var saved = _appSettingsStore.Save(_appSettingsStore.Current with { ThemeId = themeId });
                        ApplyAppSettings(saved);
                    }
                    else
                    {
                        WorkspaceThemeManager.SetTheme(themeId, this);
                    }
                },
                subtitle: isActive ? Loc.T("palette.active_tag") : (!theme.IsBuiltIn ? Loc.T("theme.custom_tag") : string.Empty),
                keywords: $"theme appearance dark light studio color ui {themeId} {themeName}{accessibilityKw}{customKw}",
                priority: 14);
        }

        // --- Lookbook Studio Presets ---
        var activeLookbook = _project.EnvironmentTrack.DefaultPreset;
        Add("cmd.lookbook.flip_tier", catLookbook, Loc.T("shortcuts.action_flip_tier"), FlipRenderTier,
            subtitle: GetFlipRenderTierLabel(activeLookbook),
            keywords: "lookbook flip tier pbr stylized anime switch",
            shortcutActionId: ShortcutActionIds.FlipRenderTier,
            isEnabled: !_isPlaying,
            priority: 18);

        foreach (var preset in LookbookPresetCatalog.AllPresets)
        {
            var captured = preset.Id;
            var isActive = captured == activeLookbook;
            Add($"cmd.lookbook.{captured}", catLookbook, preset.DisplayName, () => ApplyLookbookQuickPreset(captured),
                subtitle: isActive ? $"{Loc.T("palette.active_tag")} · {preset.ShortSummary}" : preset.ShortSummary,
                keywords: $"lookbook lighting shading preset {preset.Tier} {preset.DisplayName} {preset.ShortSummary}",
                isEnabled: !_isPlaying,
                priority: 16);
        }

        // --- Color Grading Film LUTs ---
        var activeLut = _project.EnvironmentTrack.PostFx?.LutPreset ?? BuiltInLutPresetId.None;
        foreach (var lutPreset in BuiltInLutCatalog.AllPresets)
        {
            if (lutPreset == BuiltInLutPresetId.CustomCubeFile)
                continue;

            var capturedLut = lutPreset;
            var lutName = BuiltInLutCatalog.GetDisplayName(capturedLut);
            var isActive = capturedLut == activeLut;
            Add($"cmd.lut.{capturedLut}", catLut, Loc.Format("palette.apply_lut", lutName), () => ApplyBuiltInLutFromPalette(capturedLut),
                subtitle: isActive ? Loc.T("palette.active_tag") : string.Empty,
                keywords: $"lut color grading cube film postfx grade {lutName} {capturedLut}",
                isEnabled: !_isPlaying,
                priority: 12);
        }

        // --- Reusable Scene Prefabs & Presets (Built-in + User) ---
        var allPrefabs = new List<(ScenePrefabDocument Doc, bool IsUser)>();
        if (_userScenePrefabLibrary is not null)
        {
            foreach (var entry in _userScenePrefabLibrary.Entries)
                allPrefabs.Add((entry, true));
        }
        foreach (var builtin in BuiltInScenePrefabs.All)
            allPrefabs.Add((builtin, false));

        foreach (var (prefab, isUser) in allPrefabs)
        {
            var capturedPrefab = prefab;
            var applyMode = capturedPrefab.Kind switch
            {
                ScenePrefabKind.ShotPreset => ScenePrefabApplyMode.InsertAtPlayhead,
                ScenePrefabKind.CharacterPosePreset => ScenePrefabApplyMode.ApplyToActiveCharacter,
                _ => ScenePrefabApplyMode.Merge
            };
            var kindTag = capturedPrefab.Kind switch
            {
                ScenePrefabKind.ShotPreset => Loc.T("prefabs.kind_shot"),
                ScenePrefabKind.CharacterPosePreset => Loc.T("prefabs.kind_pose"),
                _ => Loc.T("prefabs.kind_layout")
            };
            var sub = string.IsNullOrWhiteSpace(capturedPrefab.Description)
                ? kindTag
                : $"{kindTag} · {capturedPrefab.Description}";

            Add($"cmd.prefab.{(isUser ? "user" : "builtin")}.{capturedPrefab.PrefabId}",
                catPrefab,
                capturedPrefab.Name,
                () => ApplyScenePrefab(capturedPrefab, applyMode),
                subtitle: sub,
                keywords: $"prefab preset template {capturedPrefab.Category} {capturedPrefab.Kind} {string.Join(' ', capturedPrefab.Tags ?? [])}",
                isEnabled: !_isPlaying,
                priority: isUser ? 11 : 9);
        }

        // --- Active User-Created Plugin Actions & Floating Windows ---
        if (_pluginManager is not null)
        {
            foreach (var panel in _pluginManager.GetActivePanels())
            {
                if (panel.Definition.Kind != Core.Plugins.PluginPanelKind.FloatingWindow)
                    continue;

                var capturedPluginId = panel.PluginId;
                var capturedPanelId = panel.Definition.Id;
                Add($"cmd.plugin.panel.{panel.FullPanelId}",
                    catPlugins,
                    Loc.Format("palette.open_plugin_window", panel.Definition.Title),
                    () => _pluginManager.OpenPanel(capturedPluginId, capturedPanelId),
                    subtitle: panel.PluginName,
                    keywords: $"plugin window panel open {panel.PluginId} {panel.PluginName} {panel.Definition.Title}",
                    priority: 15);
            }

            foreach (var action in _pluginManager.GetActiveActions())
            {
                var capturedPluginId = action.PluginId;
                var capturedActionId = action.Definition.Id;
                var actionCategory = string.IsNullOrWhiteSpace(action.Definition.Category)
                    ? catPlugins
                    : $"{catPlugins} · {action.Definition.Category}";
                var enabled = !action.Definition.RequiresProject || _project is not null;
                Add($"cmd.plugin.action.{action.FullActionId}",
                    actionCategory,
                    action.Definition.Title,
                    () => _pluginManager.ExecuteAction(capturedPluginId, capturedActionId),
                    subtitle: string.IsNullOrWhiteSpace(action.Definition.Description)
                        ? action.PluginName
                        : $"{action.PluginName} · {action.Definition.Description}",
                    keywords: $"plugin {action.PluginId} {action.PluginName} {action.Definition.Keywords}",
                    isEnabled: enabled,
                    priority: 16);
            }
        }

        return actions;
    }
}
