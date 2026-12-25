using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularRender.Core.Packaging;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;

namespace ModularRender.App;

/// <summary>
/// Coordinates periodic background auto-save snapshots, crash-recovery session tracking,
/// and non-blocking cleanup on project switch or application shutdown.
/// </summary>
public sealed class AutoSaveCoordinator
{
    private readonly Node _hostNode;
    private readonly bool _isHeadless;
    private readonly bool _isCliBatchMode;
    private readonly AutoSaveManager? _manager;

    private double _elapsedSeconds;
    private string _lastAutoSavedProjectJson = string.Empty;
    private volatile bool _inFlight;
    private Task? _activeTask;
    private string? _adoptedRecoverySessionId;
    private DateTime? _lastAutoSaveLocalTime;
    private string? _pendingError;
    private bool _pendingSucceeded;

    public AutoSaveCoordinator(Node hostNode, bool isHeadless, bool isCliBatchMode, string appVersion)
    {
        _hostNode = hostNode ?? throw new ArgumentNullException(nameof(hostNode));
        _isHeadless = isHeadless;
        _isCliBatchMode = isCliBatchMode;

        if (!_isHeadless && !_isCliBatchMode)
            _manager = new AutoSaveManager(AppPaths.GetAutoSaveDirectory(), appVersion);
    }

    public DateTime? LastAutoSaveLocalTime => _lastAutoSaveLocalTime;

    public event Action? AutoSaveSucceeded;
    public event Action<string>? AutoSaveFailed;
    public event Action? RecoverySessionsChanged;

    public IReadOnlyList<AutoSaveRecoverySession> GetVisibleRecoverySessions()
    {
        if (_manager is null)
            return [];

        var discovered = _manager.DiscoverRecoverableSessions();
        if (string.IsNullOrWhiteSpace(_adoptedRecoverySessionId))
            return discovered;

        return discovered
            .Where(s => !string.Equals(s.SessionId, _adoptedRecoverySessionId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public void ResetElapsedTimer()
    {
        _elapsedSeconds = 0;
    }

    public void MarkRecoveredSessionAdopted(string sessionId, string recoveredProjectJson)
    {
        _adoptedRecoverySessionId = sessionId;
        _lastAutoSavedProjectJson = recoveredProjectJson;
        RecoverySessionsChanged?.Invoke();
    }

    public void DiscardRecoverySession(string sessionId)
    {
        if (_manager is null || string.IsNullOrWhiteSpace(sessionId))
            return;

        _manager.DeleteSessionSnapshots(sessionId);
        if (string.Equals(_adoptedRecoverySessionId, sessionId, StringComparison.OrdinalIgnoreCase))
            _adoptedRecoverySessionId = null;
        RecoverySessionsChanged?.Invoke();
    }

    public void DiscardAllRecoverySessions()
    {
        if (_manager is null)
            return;

        foreach (var session in GetVisibleRecoverySessions())
            _manager.DeleteSessionSnapshots(session.SessionId);
        RecoverySessionsChanged?.Invoke();
    }

    public void Tick(
        double delta,
        bool hasActiveUserSession,
        bool isRenderingExport,
        bool isProjectDirty,
        AppSettings? settings,
        SceneProject project,
        string? sourceProjectPath,
        float timelineDurationSeconds)
    {
        if (_pendingSucceeded)
        {
            _pendingSucceeded = false;
            _lastAutoSaveLocalTime = DateTime.Now;
            AutoSaveSucceeded?.Invoke();
        }

        if (_pendingError is string pendingErr)
        {
            _pendingError = null;
            AutoSaveFailed?.Invoke(pendingErr);
        }

        if (_isHeadless || _isCliBatchMode || _manager is null || !hasActiveUserSession || isRenderingExport || _inFlight)
            return;

        if (settings is null || !settings.AutoSaveEnabled)
        {
            _elapsedSeconds = 0;
            return;
        }

        if (!isProjectDirty)
        {
            _elapsedSeconds = 0;
            return;
        }

        _elapsedSeconds += delta;
        var intervalSeconds = Math.Max(60.0, settings.AutoSaveIntervalMinutes * 60.0);
        if (_elapsedSeconds < intervalSeconds)
            return;

        _elapsedSeconds = 0;

        var projectJson = project.ToJson();
        if (string.Equals(projectJson, _lastAutoSavedProjectJson, StringComparison.Ordinal))
            return;

        var manager = _manager;
        var projectId = project.ProjectId;
        var projectName = project.Name;
        var characterCount = project.CharacterTracks.Count;
        var maxBackups = settings.AutoSaveMaxBackups;

        _inFlight = true;
        _activeTask = Task.Run(() =>
        {
            try
            {
                var entry = manager.WriteSnapshot(
                    projectId,
                    projectName,
                    projectJson,
                    sourceProjectPath,
                    characterCount,
                    timelineDurationSeconds,
                    maxBackups);
                _lastAutoSavedProjectJson = projectJson;
                _pendingSucceeded = true;
                GD.Print($"Auto-saved recovery snapshot '{Path.GetFileName(entry.FilePath)}' for '{projectName}'.");
            }
            catch (Exception ex)
            {
                _pendingError = ex.Message;
            }
            finally
            {
                _inFlight = false;
            }
        });
    }

    public void ResetTracking(bool clearCurrentSessionFiles, bool deleteAdoptedRecovery = false)
    {
        _elapsedSeconds = 0;
        _lastAutoSaveLocalTime = null;
        _lastAutoSavedProjectJson = string.Empty;

        if (_manager is null)
            return;

        var mgr = _manager;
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

        if (_activeTask is { IsCompleted: false } inFlight)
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
                        if (GodotObject.IsInstanceValid(_hostNode) && _hostNode.IsInsideTree())
                            RecoverySessionsChanged?.Invoke();
                    }).CallDeferred();
                }
            }, TaskScheduler.Default);
            return;
        }

        PerformCleanup();
        if (adoptedId is not null)
            RecoverySessionsChanged?.Invoke();
    }

    public void PerformCleanShutdown()
    {
        if (_manager is null)
            return;

        var mgr = _manager;
        var adoptedId = _adoptedRecoverySessionId;
        _adoptedRecoverySessionId = null;

        if (_activeTask is { IsCompleted: false } inFlight)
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
}
