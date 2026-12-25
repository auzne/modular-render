using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularRender.App.Export;
using ModularRender.App.Rigging;
using ModularRender.App.UI;
using ModularRender.App.Viewport;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Export;
using ModularRender.Core.Graph;
using ModularRender.Core.Packaging;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;

namespace ModularRender.App;

public partial class MainWorkspace
{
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

    private sealed record BatchWorkspaceSnapshot(
        string ProjectJson,
        string? CurrentProjectPath,
        bool WasDirty,
        float PlaybackTime);

    private object CaptureWorkspaceSnapshotForBatch()
    {
        return new BatchWorkspaceSnapshot(
            _project.ToJson(),
            _packageController?.CurrentProjectPath,
            _isProjectDirty,
            _playbackTime);
    }

    private void RestoreWorkspaceSnapshotAfterBatch(object? rawSnapshot)
    {
        if (rawSnapshot is not BatchWorkspaceSnapshot snap)
            return;

        try
        {
            var restored = SceneProject.FromJson(snap.ProjectJson);
            LoadSceneProject(restored, emitStartupLogs: false);
            if (!string.IsNullOrWhiteSpace(snap.CurrentProjectPath))
                _packageController?.SetCurrentProjectPath(snap.CurrentProjectPath);
            else
                _packageController?.ClearCurrentProjectPath();
            _isProjectDirty = snap.WasDirty;
            _playbackTime = snap.PlaybackTime;
            ApplyPlaybackTime(_playbackTime);
            UpdateWindowTitle();
        }
        catch (Exception ex)
        {
            GD.PushWarning($"Failed to restore workspace after batch render: {ex.Message}");
        }
    }

    private void OnBatchRenderFinished(BatchRenderRunSummary summary)
    {
        var msg = Loc.Format(
            "batch_queue.finished_summary",
            summary.SucceededCount,
            summary.TotalEnabledJobs,
            summary.FailedCount,
            summary.CancelledCount + summary.SkippedCount,
            $"{summary.TotalElapsedSeconds:0.1}");

        var level = summary.FailedCount > 0
            ? NotificationLevel.Error
            : summary.CancelledCount > 0
                ? NotificationLevel.Warning
                : NotificationLevel.Success;

        _notificationsPanel?.Push(
            level,
            Loc.T("batch_queue.title"),
            msg,
            revealPath: summary.FirstOutputDirectory);
    }

    private void OnExportRenderFinished(RenderJobResult result)
    {
        if (result.Succeeded)
        {
            _notificationsPanel?.Push(
                NotificationLevel.Success,
                Loc.T("export.title"),
                Loc.Format("export.complete", result.FramesRendered, result.OutputPath),
                revealPath: result.OutputPath);
        }
        else if (result.Cancelled)
        {
            _notificationsPanel?.Push(
                NotificationLevel.Warning,
                Loc.T("export.title"),
                Loc.Format("export.cancelled", result.FramesRendered));
        }
        else
        {
            var err = Loc.Format("export.failed", result.ErrorMessage);
            _notificationsPanel?.Push(
                NotificationLevel.Error,
                Loc.T("export.title"),
                err);
            _diagnosticsPanel?.AddRuntimeMessage(DiagnosticSeverity.Error, "Export", err, "EXPORT_ERR");
        }
    }

    private void OnExport3DSceneFinished(Scene3DExportResult result)
    {
        if (result.Succeeded)
        {
            _notificationsPanel?.Push(
                NotificationLevel.Success,
                Loc.T("export3d.title"),
                Loc.Format(
                    "export3d.complete",
                    result.Format.ToString().ToUpperInvariant(),
                    result.FramesExported,
                    result.OutputPath),
                revealPath: result.OutputPath);
        }
        else if (result.Cancelled)
        {
            _notificationsPanel?.Push(
                NotificationLevel.Warning,
                Loc.T("export3d.title"),
                Loc.Format("export3d.cancelled", result.FramesExported));
        }
        else
        {
            var err = Loc.Format("export3d.failed", result.ErrorMessage ?? "Unknown error");
            _notificationsPanel?.Push(
                NotificationLevel.Error,
                Loc.T("export3d.title"),
                err);
            _diagnosticsPanel?.AddRuntimeMessage(DiagnosticSeverity.Error, "Export3D", err, "EXPORT3D_ERR");
        }
    }

    private void OnLibraryPacksUpdated(string summaryMessage)
    {
        RebuildCompatibilityGraphAndRefresh();
        SetStatus(summaryMessage, isError: false);
        _notificationsPanel?.Push(NotificationLevel.Success, Loc.T("menu.packs.title"), summaryMessage);
    }

    private void OnProjectSavedToArchive(SceneProject savedProject, string archivePath)
    {
        MarkProjectClean();
        ResetAutoSaveTracking(clearCurrentSessionFiles: true, deleteAdoptedRecovery: true);
        _filesPanel?.UpdateFromProject(_project, _animationLibrary, _assetResolver, archivePath, ResolveFilesRelativeFallbackBase());
        _recentProjects?.Record(savedProject.Name, archivePath);
        _launcherOverlay?.RefreshRecentProjects();
        _notificationsPanel?.Push(
            NotificationLevel.Success,
            Loc.T("menu.file.title"),
            Loc.Format("package.saved_project", savedProject.Name, Path.GetFileName(archivePath)),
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
        _unsavedDialog.DialogText = Loc.Format("unsaved.message", _project.Name);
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
        var formattedTitle = _isProjectDirty
            ? Loc.Format("unsaved.window_title_dirty", _appVersion, _project.Name)
            : Loc.Format("unsaved.window_title", _appVersion, _project.Name);

        if (_topBarTitleLabel is not null)
        {
            var baseHeader = Loc.Format("app.header_version", _appVersion).TrimEnd(' ', '|');
            _topBarTitleLabel.Text = _windowChrome is { IsIntegratedChromeEnabled: true }
                ? (_isProjectDirty
                    ? $"{baseHeader} · {_project.Name} *"
                    : $"{baseHeader} · {_project.Name}")
                : baseHeader;
            var tooltip = _lastAutoSaveLocalTime is DateTime savedAt
                ? $"{formattedTitle} · {Loc.Format("autosave.tooltip_last_saved", savedAt.ToString("HH:mm"))}"
                : formattedTitle;
            _topBarTitleLabel.TooltipText = tooltip;
        }

        if (_isHeadless)
            return;

        if (GetWindow() is Window window)
            window.Title = formattedTitle;
    }

    private void OpenRenameSceneDialog()
    {
        if (RejectEditWhilePlaying())
            return;

        PromptTextDialog(
            title: Loc.T("menu.file.rename_scene"),
            promptLabel: Loc.T("workspace.scene_name_prompt"),
            initialValue: _project.Name,
            onConfirm: newName =>
            {
                var trimmed = newName.Trim();
                if (string.IsNullOrWhiteSpace(trimmed) || string.Equals(trimmed, _project.Name, StringComparison.Ordinal))
                    return;

                _commandHistory.Execute(
                    new UpdateProjectSettingsCommand(_project, trimmed, _project.FrameRate, _project.DurationOverrideSeconds),
                    allowMerge: false);
                UpdateWindowTitle();
                SetStatus(Loc.Format("workspace.renamed_scene", trimmed), isError: false);
            });
    }

    private void PromptTextDialog(string title, string promptLabel, string initialValue, Action<string> onConfirm)
    {
        if (_textPromptDialog is null)
        {
            _textPromptDialog = new ConfirmationDialog
            {
                Size = new Vector2I(420, 130),
                OkButtonText = Loc.T("workspace.apply"),
                CancelButtonText = Loc.T("common.cancel"),
                Exclusive = true,
                Transient = true
            };

            var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _textPromptLabel = new Label();
            vbox.AddChild(_textPromptLabel);

            _textPromptEdit = new LineEdit
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SelectAllOnFocus = true,
                CaretBlink = true
            };
            _textPromptEdit.TextSubmitted += _ => ConfirmTextPromptDialog();
            vbox.AddChild(_textPromptEdit);

            _textPromptDialog.AddChild(vbox);
            _textPromptDialog.Confirmed += ConfirmTextPromptDialog;
            _textPromptDialog.Canceled += () => _textPromptOnConfirm = null;
            AddChild(_textPromptDialog);
        }

        _textPromptDialog.Title = title;
        if (_textPromptLabel is not null)
            _textPromptLabel.Text = promptLabel;
        if (_textPromptEdit is not null)
            _textPromptEdit.Text = initialValue;
        _textPromptOnConfirm = onConfirm;

        _textPromptDialog.PopupCentered();
        _textPromptEdit?.GrabFocus();
        _textPromptEdit?.SelectAll();
    }

    private void ConfirmTextPromptDialog()
    {
        var callback = _textPromptOnConfirm;
        _textPromptOnConfirm = null;
        var text = _textPromptEdit?.Text ?? string.Empty;
        _textPromptDialog?.Hide();
        callback?.Invoke(text);
    }

    private void OnProjectLoadedFromArchive(SceneProject loadedProject, string archivePath, ProjectLoadResult loadResult)
    {
        if (loadResult.LoadedEmbeddedPackIds.Count > 0)
            RebuildCompatibilityGraphAndRefresh();

        ResetAutoSaveTracking(clearCurrentSessionFiles: true, deleteAdoptedRecovery: true);
        LoadSceneProject(loadedProject, emitStartupLogs: false);
        _hasActiveUserSession = true;
        _launcherOverlay?.HideLauncher();

        _recentProjects?.Record(loadedProject.Name, archivePath);
        _launcherOverlay?.RefreshRecentProjects();
        _notificationsPanel?.Push(
            NotificationLevel.Info,
            Loc.T("menu.file.title"),
            Loc.Format("package.opened_project", loadedProject.Name, loadResult.LoadedEmbeddedPackIds.Count),
            revealPath: archivePath);
    }

    private IReadOnlyList<AutoSaveRecoverySession> GetVisibleRecoverySessions()
    {
        if (_autoSaveManager is null)
            return [];

        var discovered = _autoSaveManager.DiscoverRecoverableSessions();
        if (string.IsNullOrWhiteSpace(_adoptedRecoverySessionId))
            return discovered;

        return discovered
            .Where(s => !string.Equals(s.SessionId, _adoptedRecoverySessionId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    private void RefreshLauncherRecoverySessions()
    {
        _launcherOverlay?.SetRecoverySessions(GetVisibleRecoverySessions());
    }

    private void TickAutoSave(double delta)
    {
        if (_pendingAutoSaveSucceeded)
        {
            _pendingAutoSaveSucceeded = false;
            _lastAutoSaveLocalTime = DateTime.Now;
            UpdateWindowTitle();
        }

        if (_pendingAutoSaveError is string pendingErr)
        {
            _pendingAutoSaveError = null;
            var msg = Loc.Format("autosave.failed", pendingErr);
            GD.PushWarning(msg);
            _notificationsPanel?.Push(NotificationLevel.Warning, Loc.T("autosave.title"), msg);
            _diagnosticsPanel?.AddRuntimeMessage(DiagnosticSeverity.Warning, "AutoSave", msg, "AUTOSAVE_ERR");
        }

        if (_isHeadless || _isCliBatchMode || _autoSaveManager is null || !_hasActiveUserSession || _isRenderingExport || _autoSaveInFlight)
            return;

        var settings = _appSettingsStore?.Current;
        if (settings is null || !settings.AutoSaveEnabled)
        {
            _autoSaveElapsedSeconds = 0;
            return;
        }

        if (!_isProjectDirty)
        {
            _autoSaveElapsedSeconds = 0;
            return;
        }

        _autoSaveElapsedSeconds += delta;
        var intervalSeconds = Math.Max(60.0, settings.AutoSaveIntervalMinutes * 60.0);
        if (_autoSaveElapsedSeconds < intervalSeconds)
            return;

        _autoSaveElapsedSeconds = 0;

        var projectJson = _project.ToJson();
        if (string.Equals(projectJson, _lastAutoSavedProjectJson, StringComparison.Ordinal))
            return;

        var manager = _autoSaveManager;
        var projectId = _project.ProjectId;
        var projectName = _project.Name;
        var sourcePath = _packageController?.CurrentProjectPath;
        var characterCount = _project.CharacterTracks.Count;
        var durationSeconds = _compiledTimeline?.TotalDuration ?? 0f;
        var maxBackups = settings.AutoSaveMaxBackups;

        _autoSaveInFlight = true;
        _activeAutoSaveTask = Task.Run(() =>
        {
            try
            {
                var entry = manager.WriteSnapshot(
                    projectId,
                    projectName,
                    projectJson,
                    sourcePath,
                    characterCount,
                    durationSeconds,
                    maxBackups);
                _lastAutoSavedProjectJson = projectJson;
                _pendingAutoSaveSucceeded = true;
                GD.Print($"Auto-saved recovery snapshot '{Path.GetFileName(entry.FilePath)}' for '{projectName}'.");
            }
            catch (Exception ex)
            {
                _pendingAutoSaveError = ex.Message;
            }
            finally
            {
                _autoSaveInFlight = false;
            }
        });
    }

    private void RecoverFromAutoSaveSnapshot(AutoSaveRecoveryEntry entry)
    {
        if (entry is null)
            return;

        ConfirmDiscardUnsavedChanges(() =>
        {
            var result = AutoSaveManager.LoadSnapshotForRecovery(
                entry.FilePath,
                _animationLibrary,
                _assetResolver);

            if (!result.IsSuccess || result.Project is null)
            {
                var err = Loc.Format("autosave.recover_failed", string.Join("; ", result.Errors));
                SetStatus(err, isError: true);
                _notificationsPanel?.Push(NotificationLevel.Error, Loc.T("autosave.title"), err);
                _diagnosticsPanel?.AddRuntimeMessage(DiagnosticSeverity.Error, "AutoSave", err, "AUTOSAVE_RECOVER_ERR");
                return;
            }

            if (result.LoadedEmbeddedPackIds.Count > 0)
                RebuildCompatibilityGraphAndRefresh();

            ResetAutoSaveTracking(clearCurrentSessionFiles: true, deleteAdoptedRecovery: true);
            LoadSceneProject(result.Project, emitStartupLogs: false);

            var sourcePath = result.Metadata?.SourceProjectPath;
            if (!string.IsNullOrWhiteSpace(sourcePath) && File.Exists(sourcePath))
                _packageController?.SetCurrentProjectPath(sourcePath);
            else
                _packageController?.ClearCurrentProjectPath();

            // Recovered state has unsaved changes relative to disk; keep it dirty so Ctrl+S saves
            // and closing prompts the user to save.
            _cleanProjectJson = string.Empty;
            _isProjectDirty = true;
            _adoptedRecoverySessionId = entry.Metadata.SessionId;
            _lastAutoSavedProjectJson = result.Project.ToJson();
            _hasActiveUserSession = true;
            UpdateWindowTitle();

            _filesPanel?.UpdateFromProject(
                _project,
                _animationLibrary,
                _assetResolver,
                _packageController?.CurrentProjectPath,
                ResolveFilesRelativeFallbackBase());

            RefreshLauncherRecoverySessions();
            _launcherOverlay?.HideLauncher();

            var timestamp = AutoSaveManager.FormatSnapshotTimestamp(entry.Metadata.SavedUtc);
            var statusMsg = Loc.Format("autosave.recovered_status", result.Project.Name, timestamp);
            SetStatus(statusMsg, isError: false);
            _notificationsPanel?.Push(NotificationLevel.Success, Loc.T("autosave.title"), statusMsg);

            foreach (var warning in result.Warnings)
                _diagnosticsPanel?.AddRuntimeMessage(DiagnosticSeverity.Warning, "AutoSave", warning, "AUTOSAVE_WARN");
        });
    }

    private void DiscardAutoSaveRecoverySession(string sessionId)
    {
        if (_autoSaveManager is null || string.IsNullOrWhiteSpace(sessionId))
            return;

        _autoSaveManager.DeleteSessionSnapshots(sessionId);
        if (string.Equals(_adoptedRecoverySessionId, sessionId, StringComparison.OrdinalIgnoreCase))
            _adoptedRecoverySessionId = null;
        RefreshLauncherRecoverySessions();
    }

    private void DiscardAllAutoSaveRecoverySessions()
    {
        if (_autoSaveManager is null)
            return;

        foreach (var session in GetVisibleRecoverySessions())
            _autoSaveManager.DeleteSessionSnapshots(session.SessionId);
        RefreshLauncherRecoverySessions();
    }

    private void ResetAutoSaveTracking(bool clearCurrentSessionFiles, bool deleteAdoptedRecovery = false)
    {
        _autoSaveElapsedSeconds = 0;
        _lastAutoSaveLocalTime = null;
        _lastAutoSavedProjectJson = string.Empty;

        if (_autoSaveManager is null)
            return;

        var mgr = _autoSaveManager;
        var adoptedId = deleteAdoptedRecovery && !string.IsNullOrWhiteSpace(_adoptedRecoverySessionId)
            ? _adoptedRecoverySessionId
            : null;
        if (adoptedId is not null)
            _adoptedRecoverySessionId = null;

        void PerformCleanup()
        {
            if (clearCurrentSessionFiles)
                mgr.ClearCurrentSessionSnapshots();
            if (adoptedId is not null)
                mgr.DeleteSessionSnapshots(adoptedId);
        }

        if (_activeAutoSaveTask is { IsCompleted: false } inFlight)
        {
            // Avoid blocking the Godot UI thread; defer snapshot cleanup until the background save completes.
            _ = inFlight.ContinueWith(_ =>
            {
                try { PerformCleanup(); }
                catch (Exception) { /* Ignore background cleanup errors. */ }

                if (adoptedId is not null)
                {
                    Callable.From(() =>
                    {
                        if (GodotObject.IsInstanceValid(this) && IsInsideTree())
                            RefreshLauncherRecoverySessions();
                    }).CallDeferred();
                }
            }, TaskScheduler.Default);
            return;
        }

        PerformCleanup();
        if (adoptedId is not null)
            RefreshLauncherRecoverySessions();
    }

    private void PerformCleanAutoSaveShutdown()
    {
        if (_autoSaveManager is null)
            return;

        var mgr = _autoSaveManager;
        var adoptedId = _adoptedRecoverySessionId;
        _adoptedRecoverySessionId = null;

        if (_activeAutoSaveTask is { IsCompleted: false } inFlight)
        {
            // Keep shutdown responsive without blocking the UI thread for multi-second I/O.
            _ = inFlight.ContinueWith(_ =>
            {
                try { mgr.MarkCleanShutdown(adoptedId); }
                catch (Exception) { /* Ignore shutdown cleanup errors. */ }
            }, TaskScheduler.Default);
            return;
        }

        mgr.MarkCleanShutdown(adoptedId);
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
        _orbitCamera?.ResetView();
        _playbackTime = 0f;
        _isPlaying = false;
        _addedActorCounter = _project.CharacterTracks.Count + 1;

        _commandHistory.Clear();
        RebuildAndSyncAll(emitStartupLogs);
        _pluginManager?.RefreshAllPanelViews();
        UpdateTransportUi();
        UpdateUndoRedoButtons();
        MarkProjectClean();
    }

    private void OnHistoryOrProjectMutated()
    {
        if (_isRebuildingProjectState)
            return;

        RebuildAndSyncAll(emitStartupLogs: false);
        _pluginManager?.RefreshAllPanelViews();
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
            _lightStage?.SyncLights(_project);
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
            _sequencerPanel.QueueCanvasRedraw();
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

    private void ApplyLookbookQuickPreset(LookbookPresetId preset)
    {
        if (RejectLookbookSwitchWhilePlaying())
            return;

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
        if (RejectLookbookSwitchWhilePlaying())
            return;

        var currentDef = LookbookPresetCatalog.Get(_project.EnvironmentTrack.DefaultPreset);
        var target = currentDef.Tier == RenderTier.Stylized ? _lastPbrPreset : _lastStylizedPreset;
        ApplyLookbookQuickPreset(target);
    }

    private static string GetFlipRenderTierLabel(LookbookPresetId activePreset)
    {
        var def = LookbookPresetCatalog.Get(activePreset);
        return def.Tier == RenderTier.Stylized
            ? Loc.T("menu.lookbook.mode_stylized_to_pbr")
            : Loc.T("menu.lookbook.mode_pbr_to_stylized");
    }

    private static string GetLookbookShortName(LookbookPresetId preset)
    {
        return preset switch
        {
            LookbookPresetId.SoftStudioPbr => Loc.T("menu.lookbook.studio_pbr"),
            LookbookPresetId.GoldenHourRim => Loc.T("menu.lookbook.golden_hour"),
            LookbookPresetId.HighContrastNoir => Loc.T("menu.lookbook.noir"),
            LookbookPresetId.AnimeCelInkOutlines => Loc.T("menu.lookbook.anime_cel"),
            LookbookPresetId.ClayMannequin => Loc.T("menu.lookbook.clay"),
            _ => LookbookPresetCatalog.Get(preset).DisplayName
        };
    }

    private void UpdateLookbookToolbarVisuals(LookbookPresetId activeDefaultPreset)
    {
        if (_lookbookMenuButton is null)
            return;

        _lookbookMenuButton.Text = _compactTopBarButtons
            ? Loc.T("menu.lookbook.title")
            : Loc.Format("menu.lookbook.menu_label", GetLookbookShortName(activeDefaultPreset));
        _lookbookMenuButton.Disabled = _isPlaying;

        if (_isPlaying)
        {
            _lookbookMenuButton.GetPopup().Hide();
            _lookbookMenuButton.TooltipText = Loc.T("menu.lookbook.playback_locked");
        }
        else
        {
            var def = LookbookPresetCatalog.Get(activeDefaultPreset);
            var flipHint = FormatShortcutHint(ShortcutActionIds.FlipRenderTier);
            _lookbookMenuButton.TooltipText = string.IsNullOrEmpty(flipHint)
                ? Loc.Format("menu.lookbook.menu_tooltip_plain", def.DisplayName, def.ShortSummary)
                : Loc.Format("menu.lookbook.menu_tooltip", def.DisplayName, def.ShortSummary, flipHint);
        }
    }

    private void RefreshLiveViewportPreview()
    {
        if (_animationLibrary is null || _compatibilityGraph is null)
            return;

        _propStage?.SyncProps(_project);
        _sceneryStage?.SyncSceneries(_project);
        _lightStage?.SyncLights(_project);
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

        var eval = SceneStageEvaluator.EvaluateAndApply(
            _compiledTimeline,
            timeSeconds,
            _characterStage,
            _lookbookController,
            orbitCamera: _orbitCamera,
            propStage: _propStage,
            sceneryStage: _sceneryStage,
            lightStage: _lightStage,
            postFxController: _postFxController,
            customShaderStage: _customShaderStage,
            project: _project,
            fallbackCameraWorldPos: _orbitCamera?.Camera.GlobalPosition,
            applyCamera: !_pilotFreeOrbit);

        var sample = eval.Sample;
        _lastEvaluationSample = sample;
        _selectionHighlight?.Update(sample, _project);
        _pathSplineViewport?.UpdateVisuals(sample.TimeSeconds);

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
        if (!_isPlaying)
            _sequencerPanel?.InspectorPanel.RefreshForPlayheadTime();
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
        try
        {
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
        }
        finally
        {
            UpdateCameraModeButton();
            _sequencerPanel?.SetCameraFollowToggleVisual(!_pilotFreeOrbit && _project.CameraTrack.Enabled);
        }
    }

    private void UpdateCameraModeButton()
    {
        if (_cameraModeButton is null)
            return;

        var followingDirector = !_pilotFreeOrbit && _project.CameraTrack.Enabled;
        if (_compactTransportControls)
        {
            _cameraModeButton.Text = followingDirector
                ? Loc.T("transport.cam_director_short")
                : Loc.T("transport.cam_free_orbit_short");
        }
        else
        {
            _cameraModeButton.Text = followingDirector
                ? Loc.T("transport.cam_director")
                : Loc.T("transport.cam_free_orbit");
        }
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
        if (!_isPlaying)
        {
            _playbackTime = TransformCueEvaluator.NormalizeCueTime(_playbackTime);
            ApplyPlaybackTime(_playbackTime);
        }
    }

    private void UpdateTransportUi()
    {
        if (_playPauseButton is not null)
        {
            _playPauseButton.Text = _ultraCompactTransportControls
                ? string.Empty
                : (_isPlaying ? Loc.T("transport.pause") : Loc.T("transport.play"));
            _playPauseButton.Icon = WorkspaceIcons.Get(
                _isPlaying ? WorkspaceIconKind.Pause : WorkspaceIconKind.Play,
                WorkspaceThemeManager.CurrentPalette.TextOnAccent,
                13);
        }

        SyncPlaybackLockState();
    }

    private void SyncPlaybackLockState()
    {
        if (_isPlaying)
        {
            _viewportTransform?.CancelTransform();
            HideViewportCreateMenuAndMarker();
        }

        _graphController?.SetPlaybackEditLocked(_isPlaying);
        _sequencerPanel?.SetPlaybackEditLocked(_isPlaying);
        _sequencerPanel?.InspectorPanel.SetPlaybackEditLocked(_isPlaying);
        _inspectorPanel?.SetPlaybackEditLocked(_isPlaying);
        UpdateUndoRedoButtons();
        UpdateLookbookToolbarVisuals(_project.EnvironmentTrack.DefaultPreset);
    }

    private bool RejectLookbookSwitchWhilePlaying()
    {
        if (!_isPlaying)
            return false;

        SetStatus(Loc.T("menu.lookbook.playback_locked"), isError: false);
        return true;
    }

    private bool RejectEditWhilePlaying()
    {
        if (!_isPlaying)
            return false;

        SetStatus(Loc.T("workspace.playback_edit_locked"), isError: false);
        return true;
    }

    private void UpdateUndoRedoButtons()
    {
        if (_undoButton is not null)
        {
            _undoButton.Disabled = _isPlaying || !_commandHistory.CanUndo;
            var undoHint = FormatShortcutHint(ShortcutActionIds.Undo);
            _undoButton.TooltipText = _isPlaying
                ? Loc.T("workspace.playback_edit_locked")
                : _commandHistory.CanUndo
                    ? (string.IsNullOrEmpty(undoHint)
                        ? Loc.Format("menu.edit.undo_tooltip_plain", _commandHistory.UndoDescription)
                        : Loc.Format("menu.edit.undo_tooltip", _commandHistory.UndoDescription, undoHint))
                    : Loc.T("menu.edit.nothing_to_undo");
        }

        if (_redoButton is not null)
        {
            _redoButton.Disabled = _isPlaying || !_commandHistory.CanRedo;
            var redoHint = FormatShortcutHint(ShortcutActionIds.Redo);
            _redoButton.TooltipText = _isPlaying
                ? Loc.T("workspace.playback_edit_locked")
                : _commandHistory.CanRedo
                    ? (string.IsNullOrEmpty(redoHint)
                        ? Loc.Format("menu.edit.redo_tooltip_plain", _commandHistory.RedoDescription)
                        : Loc.Format("menu.edit.redo_tooltip", _commandHistory.RedoDescription, redoHint))
                    : Loc.T("menu.edit.nothing_to_redo");
        }
    }

    private void SetStatus(string text, bool isError)
    {
        if (_statusLabel is null)
            return;

        _lastStatusWasError = isError;
        var palette = WorkspaceThemeManager.CurrentPalette;
        _statusLabel.Text = text;
        WorkspaceThemeManager.SetLabelColor(_statusLabel, isError ? palette.SeverityError : palette.SeveritySuccess);
    }

    private async void RunCliRenderAndQuit(CliRenderParseResult parsed)
    {
        try
        {
            await RunCliRenderAndQuitCoreAsync(parsed);
        }
        catch (Exception ex)
        {
            GD.PushError($"CLI --render unexpected error: {ex}");
            GetTree().Quit(1);
        }
    }

    private async Task RunCliRenderAndQuitCoreAsync(CliRenderParseResult parsed)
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
        if (!_packageController.OpenProjectFromPath(request.ProjectArchivePath))
        {
            GD.PushError($"CLI --render failed: could not open project archive '{request.ProjectArchivePath}'.");
            GetTree().Quit(1);
            return;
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

        var effectiveRenderSettings = request.Settings;
        if (string.IsNullOrWhiteSpace(effectiveRenderSettings.FfmpegExecutablePath) &&
            !string.IsNullOrWhiteSpace(_appSettingsStore?.Current.FfmpegExecutablePath))
        {
            effectiveRenderSettings = effectiveRenderSettings with
            {
                FfmpegExecutablePath = _appSettingsStore.Current.FfmpegExecutablePath
            };
        }

        if (effectiveRenderSettings.RenderEngine == RenderEngineKind.BlenderCycles)
        {
            var cyclesSettings = effectiveRenderSettings.CyclesSettings ?? new CyclesRenderSettings();
            if (string.IsNullOrWhiteSpace(cyclesSettings.BlenderExecutablePath) &&
                !string.IsNullOrWhiteSpace(_appSettingsStore?.Current.BlenderExecutablePath))
            {
                cyclesSettings = cyclesSettings with
                {
                    BlenderExecutablePath = _appSettingsStore.Current.BlenderExecutablePath
                };
                effectiveRenderSettings = effectiveRenderSettings with { CyclesSettings = cyclesSettings };
            }
        }

        GD.Print(
            $"CLI render starting: '{request.ProjectArchivePath}' -> '{effectiveRenderSettings.OutputPath}' " +
            $"(engine={effectiveRenderSettings.RenderEngine}, {effectiveRenderSettings.OutputKind}, " +
            $"{effectiveRenderSettings.Width}x{effectiveRenderSettings.Height} @ {effectiveRenderSettings.FramesPerSecond} fps).");

        RenderJobResult result;
        if (effectiveRenderSettings.RenderEngine == RenderEngineKind.BlenderCycles)
        {
            if (_cyclesRenderer is null)
            {
                GD.PushError("CLI --render aborted: offline Blender Cycles renderer failed to initialize.");
                GetTree().Quit(1);
                return;
            }

            var lastLoggedFrame = -1;
            result = await _cyclesRenderer.RenderAsync(
                _compiledTimeline,
                effectiveRenderSettings,
                progress =>
                {
                    if (progress.Stage != CyclesRenderStage.RenderingFrames ||
                        progress.CompletedFrames != lastLoggedFrame)
                    {
                        lastLoggedFrame = progress.CompletedFrames;
                        GD.Print($"CLI Cycles render progress: {progress.Percent:0.0}% — {progress.StageMessage}");
                    }
                });
        }
        else
        {
            result = await _sceneRenderer.RenderAsync(
                _compiledTimeline,
                effectiveRenderSettings,
                progress =>
                {
                    if (progress.CompletedFrames == 1 ||
                        progress.CompletedFrames == progress.TotalFrames ||
                        progress.CompletedFrames % Math.Max(1, effectiveRenderSettings.FramesPerSecond) == 0)
                    {
                        GD.Print($"CLI render progress: {progress.CompletedFrames}/{progress.TotalFrames} (t={progress.TimestampSeconds:0.00}s)");
                    }
                });
        }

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

    private async void RunCliExport3DAndQuit(CliExport3DParseResult parsed)
    {
        try
        {
            await RunCliExport3DAndQuitCoreAsync(parsed);
        }
        catch (Exception ex)
        {
            GD.PushError($"CLI --export-3d unexpected error: {ex}");
            GetTree().Quit(1);
        }
    }

    private async Task RunCliExport3DAndQuitCoreAsync(CliExport3DParseResult parsed)
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        if (!parsed.IsValid || parsed.Request is null)
        {
            foreach (var err in parsed.Errors)
                GD.PushError($"CLI --export-3d argument error: {err}");
            GetTree().Quit(2);
            return;
        }

        if (_scene3DExporter is null || _packageController is null)
        {
            GD.PushError("CLI --export-3d aborted: workspace 3D exporter or packager failed to initialize.");
            GetTree().Quit(1);
            return;
        }

        var request = parsed.Request;
        if (!_packageController.OpenProjectFromPath(request.ProjectArchivePath))
        {
            GD.PushError($"CLI --export-3d failed: could not open project archive '{request.ProjectArchivePath}'.");
            GetTree().Quit(1);
            return;
        }

        if (_compiledTimeline is null || _compiledTimeline.HasErrors)
        {
            var errSummary = _compiledTimeline is null
                ? "No compiled timeline available."
                : string.Join("; ", _compiledTimeline.Diagnostics
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => d.Message));
            GD.PushError($"CLI --export-3d failed: timeline compilation error(s): {errSummary}");
            GetTree().Quit(1);
            return;
        }

        var effectiveSettings = request.Settings;
        if (string.IsNullOrWhiteSpace(effectiveSettings.BlenderExecutablePath) &&
            !string.IsNullOrWhiteSpace(_appSettingsStore?.Current.BlenderExecutablePath))
        {
            effectiveSettings = effectiveSettings with { BlenderExecutablePath = _appSettingsStore.Current.BlenderExecutablePath };
        }

        GD.Print(
            $"CLI 3D export starting: '{request.ProjectArchivePath}' -> '{effectiveSettings.OutputPath}' " +
            $"({effectiveSettings.Format}, backend={effectiveSettings.Backend}, preset={effectiveSettings.TargetPreset} @ {effectiveSettings.FramesPerSecond} fps).");

        var result = await _scene3DExporter.ExportAsync(
            _compiledTimeline,
            effectiveSettings,
            progress =>
            {
                if (progress.CompletedFrames == 1 ||
                    progress.CompletedFrames == progress.TotalFrames ||
                    progress.CompletedFrames % Math.Max(1, effectiveSettings.FramesPerSecond) == 0)
                {
                    GD.Print($"CLI 3D export progress: {progress.StageMessage}");
                }
            });

        if (!result.Succeeded)
        {
            GD.PushError($"CLI 3D export failed: {result.ErrorMessage}");
            GetTree().Quit(1);
            return;
        }

        var sidecarSuffix = !string.IsNullOrWhiteSpace(result.SidecarPath) ? $" (+ sidecar: {result.SidecarPath})" : string.Empty;
        GD.Print($"CLI 3D export complete: {result.FramesExported} frame(s) in {result.ElapsedSeconds:0.00}s -> {result.OutputPath}{sidecarSuffix}");
        GetTree().Quit(0);
    }

    private async void RunCliBatchRenderAndQuit(CliBatchRenderParseResult parsed)
    {
        try
        {
            await RunCliBatchRenderAndQuitCoreAsync(parsed);
        }
        catch (Exception ex)
        {
            GD.PushError($"CLI --render-batch unexpected error: {ex}");
            GetTree().Quit(1);
        }
    }

    private async Task RunCliBatchRenderAndQuitCoreAsync(CliBatchRenderParseResult parsed)
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        if (!parsed.IsValid || parsed.Request is null)
        {
            foreach (var err in parsed.Errors)
                GD.PushError($"CLI --render-batch argument error: {err}");
            GetTree().Quit(2);
            return;
        }

        if (_batchRenderRunner is null)
        {
            GD.PushError("CLI --render-batch aborted: batch render runner failed to initialize.");
            GetTree().Quit(1);
            return;
        }

        var req = parsed.Request;
        if (!File.Exists(req.QueueFilePath))
        {
            GD.PushError($"CLI --render-batch failed: queue file not found '{req.QueueFilePath}'.");
            GetTree().Quit(1);
            return;
        }

        BatchRenderQueueDocument doc;
        try
        {
            doc = BatchRenderQueueDocument.LoadFromFile(req.QueueFilePath);
        }
        catch (Exception ex)
        {
            GD.PushError($"CLI --render-batch failed to parse queue '{req.QueueFilePath}': {ex.Message}");
            GetTree().Quit(1);
            return;
        }

        var jobs = doc.Jobs.Select(j =>
        {
            var s = j.Settings;
            if (!string.IsNullOrWhiteSpace(req.FfmpegExecutablePath))
                s = s with { FfmpegExecutablePath = req.FfmpegExecutablePath };
            if (!string.IsNullOrWhiteSpace(req.BlenderExecutablePath) && s.RenderEngine == RenderEngineKind.BlenderCycles)
            {
                var c = s.CyclesSettings ?? new CyclesRenderSettings();
                s = s with { CyclesSettings = c with { BlenderExecutablePath = req.BlenderExecutablePath } };
            }

            return j with { Settings = s };
        }).ToArray();

        var stopOnError = req.StopOnErrorOverride ?? doc.StopOnError;
        GD.Print($"CLI batch render starting: '{req.QueueFilePath}' ({jobs.Count(j => j.Enabled)} enabled job(s), stopOnError={stopOnError}).");

        var summary = await _batchRenderRunner.RunAsync(
            jobs,
            stopOnError,
            onProgress: p =>
            {
                if (p.JobStatus != BatchRenderJobStatus.Running || p.JobPercent <= 1.0 || p.JobPercent >= 99.9)
                    GD.Print($"CLI batch [{p.ActiveEnabledOrder}/{p.TotalEnabledJobs}] {p.JobName}: {p.JobStatus} — {p.Message}");
            });

        GD.Print(
            $"CLI batch render complete: {summary.SucceededCount}/{summary.TotalEnabledJobs} succeeded, " +
            $"{summary.FailedCount} failed, {summary.CancelledCount + summary.SkippedCount} skipped/cancelled in {summary.TotalElapsedSeconds:0.2}s.");
        GetTree().Quit(summary.FailedCount > 0 ? 1 : 0);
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
            Position = new GraphPosition(AnimationGraphController.DefaultOriginX, AnimationGraphController.DefaultOriginY),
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
