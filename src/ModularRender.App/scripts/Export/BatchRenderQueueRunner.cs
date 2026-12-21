using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ModularRender.Core.Export;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Export;

/// <summary>
/// Live progress payload emitted during sequential execution of a <see cref="BatchRenderQueueDocument"/>.
/// </summary>
public readonly record struct BatchRenderProgressUpdate(
    int ActiveJobIndex,
    int ActiveEnabledOrder,
    int TotalEnabledJobs,
    string JobId,
    string JobName,
    BatchRenderJobStatus JobStatus,
    double JobPercent,
    double OverallPercent,
    string Message,
    int FramesRendered = 0,
    double ElapsedSeconds = 0.0);

/// <summary>
/// Final summary returned after executing a batch render queue.
/// </summary>
public sealed record BatchRenderRunSummary(
    int TotalEnabledJobs,
    int SucceededCount,
    int FailedCount,
    int CancelledCount,
    int SkippedCount,
    double TotalElapsedSeconds,
    IReadOnlyList<BatchRenderJob> FinalJobs,
    string? FirstOutputDirectory);

/// <summary>
/// Unattended sequential batch renderer executing queued multi-shot, multi-camera,
/// Lookbook-variant, and multi-<c>.mrender</c> project jobs across both Godot Real-Time
/// and headless Blender Cycles, safely restoring the user's open scene afterward.
/// </summary>
public sealed class BatchRenderQueueRunner
{
    private readonly DeterministicSceneRenderer _godotRenderer;
    private readonly OfflineCyclesRenderer? _cyclesRenderer;
    private readonly Func<CompiledTimeline?> _getCompiledTimeline;
    private readonly Func<string, bool> _openProjectArchive;
    private readonly Func<object?> _captureWorkspaceSnapshot;
    private readonly Action<object?> _restoreWorkspaceSnapshot;
    private readonly Func<string?> _getDefaultFfmpegPath;
    private readonly Func<string?> _getDefaultBlenderPath;

    public BatchRenderQueueRunner(
        DeterministicSceneRenderer godotRenderer,
        OfflineCyclesRenderer? cyclesRenderer,
        Func<CompiledTimeline?> getCompiledTimeline,
        Func<string, bool> openProjectArchive,
        Func<object?> captureWorkspaceSnapshot,
        Action<object?> restoreWorkspaceSnapshot,
        Func<string?> getDefaultFfmpegPath,
        Func<string?> getDefaultBlenderPath)
    {
        _godotRenderer = godotRenderer ?? throw new ArgumentNullException(nameof(godotRenderer));
        _cyclesRenderer = cyclesRenderer;
        _getCompiledTimeline = getCompiledTimeline ?? throw new ArgumentNullException(nameof(getCompiledTimeline));
        _openProjectArchive = openProjectArchive ?? throw new ArgumentNullException(nameof(openProjectArchive));
        _captureWorkspaceSnapshot = captureWorkspaceSnapshot ?? throw new ArgumentNullException(nameof(captureWorkspaceSnapshot));
        _restoreWorkspaceSnapshot = restoreWorkspaceSnapshot ?? throw new ArgumentNullException(nameof(restoreWorkspaceSnapshot));
        _getDefaultFfmpegPath = getDefaultFfmpegPath ?? throw new ArgumentNullException(nameof(getDefaultFfmpegPath));
        _getDefaultBlenderPath = getDefaultBlenderPath ?? throw new ArgumentNullException(nameof(getDefaultBlenderPath));
    }

    public async Task<BatchRenderRunSummary> RunAsync(
        IReadOnlyList<BatchRenderJob> jobs,
        bool stopOnError,
        Action<BatchRenderProgressUpdate>? onProgress = null,
        Action<int, BatchRenderJob>? onJobUpdated = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jobs);

        var working = jobs.Select(j => j with
        {
            Status = j.Enabled ? BatchRenderJobStatus.Pending : BatchRenderJobStatus.Skipped,
            ProgressPercent = 0.0,
            FramesRendered = 0,
            ElapsedSeconds = 0.0,
            StatusDetail = null
        }).ToList();

        var enabledIndices = new List<int>();
        for (var i = 0; i < working.Count; i++)
        {
            if (working[i].Enabled)
                enabledIndices.Add(i);
            onJobUpdated?.Invoke(i, working[i]);
        }

        var totalEnabled = enabledIndices.Count;
        var totalSw = Stopwatch.StartNew();
        var succeeded = 0;
        var failed = 0;
        var cancelled = 0;
        var skipped = 0;
        string? firstOutputDir = null;

        if (totalEnabled == 0)
        {
            totalSw.Stop();
            return new BatchRenderRunSummary(0, 0, 0, 0, 0, 0.0, working, null);
        }

        var needsExternalProjects = enabledIndices.Any(idx => working[idx].SourceKind == BatchRenderJobSourceKind.ProjectFile);
        object? workspaceSnapshot = needsExternalProjects ? _captureWorkspaceSnapshot() : null;
        string? currentlyLoadedExternalArchive = null;
        var loadedAnyExternalProject = false;
        var aborted = false;

        try
        {
            for (var order = 0; order < enabledIndices.Count; order++)
            {
                var idx = enabledIndices[order];
                var job = working[idx];

                if (aborted || cancellationToken.IsCancellationRequested)
                {
                    working[idx] = job with
                    {
                        Status = BatchRenderJobStatus.Skipped,
                        StatusDetail = cancellationToken.IsCancellationRequested ? "Cancelled before start" : "Skipped after previous error"
                    };
                    skipped++;
                    onJobUpdated?.Invoke(idx, working[idx]);
                    continue;
                }

                var jobSw = Stopwatch.StartNew();
                working[idx] = job with
                {
                    Status = BatchRenderJobStatus.Running,
                    ProgressPercent = 0.0,
                    StatusDetail = "Preparing..."
                };
                onJobUpdated?.Invoke(idx, working[idx]);

                var baseOverall = (order * 100.0) / totalEnabled;
                onProgress?.Invoke(new BatchRenderProgressUpdate(
                    idx, order + 1, totalEnabled, job.JobId, job.Name,
                    BatchRenderJobStatus.Running, 0.0, baseOverall,
                    $"Starting [{order + 1}/{totalEnabled}] {job.Name}..."));

                try
                {
                    // Resolve target timeline (restore original workspace if switching back from an external project)
                    if (job.SourceKind == BatchRenderJobSourceKind.ProjectFile)
                    {
                        var archivePath = job.ProjectArchivePath ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
                        {
                            throw new FileNotFoundException($"Project archive not found: '{archivePath}'.");
                        }

                        var fullArchive = Path.GetFullPath(archivePath);
                        if (!string.Equals(currentlyLoadedExternalArchive, fullArchive, StringComparison.OrdinalIgnoreCase))
                        {
                            if (!_openProjectArchive(fullArchive))
                                throw new InvalidOperationException($"Failed to open project archive '{fullArchive}'.");

                            currentlyLoadedExternalArchive = fullArchive;
                            loadedAnyExternalProject = true;
                        }
                    }
                    else if (loadedAnyExternalProject)
                    {
                        _restoreWorkspaceSnapshot(workspaceSnapshot);
                        currentlyLoadedExternalArchive = null;
                        loadedAnyExternalProject = false;
                    }

                    var timeline = _getCompiledTimeline();
                    if (timeline is null || timeline.HasErrors)
                    {
                        var diagMsg = timeline is null
                            ? "No compiled timeline available."
                            : string.Join("; ", timeline.Diagnostics
                                .Where(d => d.Severity == ModularRender.Core.Compiler.DiagnosticSeverity.Error)
                                .Select(d => d.Message));
                        throw new InvalidOperationException($"Timeline has compilation errors: {diagMsg}");
                    }

                    var effectiveSettings = ApplyDefaultToolPaths(job.Settings);
                    var validationErrors = effectiveSettings.Validate();
                    if (validationErrors.Count > 0)
                        throw new InvalidOperationException(string.Join("; ", validationErrors));

                    RenderJobResult result;
                    if (effectiveSettings.RenderEngine == RenderEngineKind.BlenderCycles)
                    {
                        if (_cyclesRenderer is null)
                            throw new InvalidOperationException("Offline Blender Cycles renderer is not available.");

                        result = await _cyclesRenderer.RenderAsync(
                            timeline,
                            effectiveSettings,
                            p =>
                            {
                                var jobPct = Math.Clamp(p.Percent, 0.0, 100.0);
                                var overall = ((order + (jobPct / 100.0)) * 100.0) / totalEnabled;
                                working[idx] = working[idx] with
                                {
                                    ProgressPercent = jobPct,
                                    FramesRendered = p.CompletedFrames,
                                    ElapsedSeconds = jobSw.Elapsed.TotalSeconds,
                                    StatusDetail = p.StageMessage
                                };
                                onJobUpdated?.Invoke(idx, working[idx]);
                                onProgress?.Invoke(new BatchRenderProgressUpdate(
                                    idx, order + 1, totalEnabled, job.JobId, job.Name,
                                    BatchRenderJobStatus.Running, jobPct, overall,
                                    p.StageMessage, p.CompletedFrames, jobSw.Elapsed.TotalSeconds));
                            },
                            cancellationToken);
                    }
                    else
                    {
                        result = await _godotRenderer.RenderAsync(
                            timeline,
                            effectiveSettings,
                            p =>
                            {
                                var jobPct = p.TotalFrames > 0 ? Math.Clamp((p.CompletedFrames * 100.0) / p.TotalFrames, 0.0, 100.0) : 100.0;
                                var overall = ((order + (jobPct / 100.0)) * 100.0) / totalEnabled;
                                var msg = $"Frame {p.CompletedFrames}/{p.TotalFrames} (t={p.TimestampSeconds:0.00}s)";
                                working[idx] = working[idx] with
                                {
                                    ProgressPercent = jobPct,
                                    FramesRendered = p.CompletedFrames,
                                    ElapsedSeconds = jobSw.Elapsed.TotalSeconds,
                                    StatusDetail = msg
                                };
                                onJobUpdated?.Invoke(idx, working[idx]);
                                onProgress?.Invoke(new BatchRenderProgressUpdate(
                                    idx, order + 1, totalEnabled, job.JobId, job.Name,
                                    BatchRenderJobStatus.Running, jobPct, overall,
                                    msg, p.CompletedFrames, jobSw.Elapsed.TotalSeconds));
                            },
                            cancellationToken);
                    }

                    jobSw.Stop();

                    if (result.Cancelled)
                    {
                        cancelled++;
                        working[idx] = working[idx] with
                        {
                            Status = BatchRenderJobStatus.Cancelled,
                            ElapsedSeconds = jobSw.Elapsed.TotalSeconds,
                            StatusDetail = result.ErrorMessage ?? "Cancelled"
                        };
                        aborted = true;
                    }
                    else if (result.Succeeded)
                    {
                        succeeded++;
                        firstOutputDir ??= ResolveOutputDirectory(result.OutputPath);
                        working[idx] = working[idx] with
                        {
                            Status = BatchRenderJobStatus.Succeeded,
                            ProgressPercent = 100.0,
                            FramesRendered = result.FramesRendered,
                            ElapsedSeconds = jobSw.Elapsed.TotalSeconds,
                            StatusDetail = $"{result.FramesRendered} frames ({jobSw.Elapsed.TotalSeconds:0.1}s)"
                        };
                    }
                    else
                    {
                        failed++;
                        working[idx] = working[idx] with
                        {
                            Status = BatchRenderJobStatus.Failed,
                            ElapsedSeconds = jobSw.Elapsed.TotalSeconds,
                            StatusDetail = result.ErrorMessage ?? "Render failed"
                        };
                        if (stopOnError)
                            aborted = true;
                    }
                }
                catch (OperationCanceledException)
                {
                    jobSw.Stop();
                    cancelled++;
                    working[idx] = working[idx] with
                    {
                        Status = BatchRenderJobStatus.Cancelled,
                        ElapsedSeconds = jobSw.Elapsed.TotalSeconds,
                        StatusDetail = "Cancelled"
                    };
                    aborted = true;
                }
                catch (Exception ex)
                {
                    jobSw.Stop();
                    failed++;
                    working[idx] = working[idx] with
                    {
                        Status = BatchRenderJobStatus.Failed,
                        ElapsedSeconds = jobSw.Elapsed.TotalSeconds,
                        StatusDetail = ex.Message
                    };
                    if (stopOnError)
                        aborted = true;
                }

                onJobUpdated?.Invoke(idx, working[idx]);
                var doneOverall = ((order + 1) * 100.0) / totalEnabled;
                onProgress?.Invoke(new BatchRenderProgressUpdate(
                    idx, order + 1, totalEnabled, job.JobId, job.Name,
                    working[idx].Status, working[idx].ProgressPercent, doneOverall,
                    working[idx].StatusDetail ?? working[idx].Status.ToString(),
                    working[idx].FramesRendered, working[idx].ElapsedSeconds));
            }
        }
        finally
        {
            if (loadedAnyExternalProject)
                _restoreWorkspaceSnapshot(workspaceSnapshot);
        }

        totalSw.Stop();
        return new BatchRenderRunSummary(
            TotalEnabledJobs: totalEnabled,
            SucceededCount: succeeded,
            FailedCount: failed,
            CancelledCount: cancelled,
            SkippedCount: skipped,
            TotalElapsedSeconds: totalSw.Elapsed.TotalSeconds,
            FinalJobs: working,
            FirstOutputDirectory: firstOutputDir);
    }

    private RenderExportSettings ApplyDefaultToolPaths(RenderExportSettings settings)
    {
        var updated = settings;
        if (string.IsNullOrWhiteSpace(updated.FfmpegExecutablePath))
        {
            var ff = _getDefaultFfmpegPath();
            if (!string.IsNullOrWhiteSpace(ff))
                updated = updated with { FfmpegExecutablePath = ff };
        }

        if (updated.RenderEngine == RenderEngineKind.BlenderCycles)
        {
            var cycles = updated.CyclesSettings ?? new CyclesRenderSettings();
            if (string.IsNullOrWhiteSpace(cycles.BlenderExecutablePath))
            {
                var bl = _getDefaultBlenderPath();
                if (!string.IsNullOrWhiteSpace(bl))
                    updated = updated with { CyclesSettings = cycles with { BlenderExecutablePath = bl } };
            }
        }

        return updated;
    }

    private static string? ResolveOutputDirectory(string? outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
            return null;
        try
        {
            var full = Path.GetFullPath(outputPath);
            return Directory.Exists(full) ? full : Path.GetDirectoryName(full);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
