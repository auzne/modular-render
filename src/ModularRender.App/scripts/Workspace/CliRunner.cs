using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularRender.App.Export;
using ModularRender.App.UI;
using ModularRender.Core.Compiler;
using ModularRender.Core.Export;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;

namespace ModularRender.App;

/// <summary>
/// Parsed startup CLI command bundle (--render, --render-batch, --export-3d).
/// </summary>
public readonly record struct CliStartupCommands(
    CliRenderParseResult Render,
    CliBatchRenderParseResult BatchRender,
    CliExport3DParseResult Export3D,
    bool DisableVSync = false)
{
    public bool IsBatchMode =>
        Render.IsRenderCommand ||
        BatchRender.IsBatchRenderCommand ||
        Export3D.IsExport3DCommand;

    public static CliStartupCommands Parse(string[] cliArgs)
    {
        var disableVSync = false;
        for (var i = 0; i < cliArgs.Length; i++)
        {
            if (string.Equals(cliArgs[i], "--no-vsync", StringComparison.OrdinalIgnoreCase))
            {
                disableVSync = true;
                break;
            }
        }

        return new(
            CliRenderArguments.Parse(cliArgs),
            CliBatchRenderArguments.Parse(cliArgs),
            CliExport3DArguments.Parse(cliArgs),
            disableVSync);
    }
}

/// <summary>
/// Executes non-interactive headless/CLI commands (<c>--render</c>, <c>--render-batch</c>, <c>--export-3d</c>)
/// against workspace services and terminates the Godot <see cref="SceneTree"/> with the appropriate exit code.
/// </summary>
public sealed class CliRunner
{
    private readonly Node _hostNode;
    private readonly Func<WorkspacePackageController?> _getPackageController;
    private readonly Func<CompiledTimeline?> _getCompiledTimeline;
    private readonly Func<DeterministicSceneRenderer?> _getSceneRenderer;
    private readonly Func<OfflineCyclesRenderer?> _getCyclesRenderer;
    private readonly Func<Scene3DExporter?> _getScene3DExporter;
    private readonly Func<BatchRenderQueueRunner?> _getBatchRenderRunner;
    private readonly Func<AppSettings?> _getAppSettings;

    public CliRunner(
        Node hostNode,
        Func<WorkspacePackageController?> getPackageController,
        Func<CompiledTimeline?> getCompiledTimeline,
        Func<DeterministicSceneRenderer?> getSceneRenderer,
        Func<OfflineCyclesRenderer?> getCyclesRenderer,
        Func<Scene3DExporter?> getScene3DExporter,
        Func<BatchRenderQueueRunner?> getBatchRenderRunner,
        Func<AppSettings?> getAppSettings)
    {
        _hostNode = hostNode ?? throw new ArgumentNullException(nameof(hostNode));
        _getPackageController = getPackageController ?? throw new ArgumentNullException(nameof(getPackageController));
        _getCompiledTimeline = getCompiledTimeline ?? throw new ArgumentNullException(nameof(getCompiledTimeline));
        _getSceneRenderer = getSceneRenderer ?? throw new ArgumentNullException(nameof(getSceneRenderer));
        _getCyclesRenderer = getCyclesRenderer ?? throw new ArgumentNullException(nameof(getCyclesRenderer));
        _getScene3DExporter = getScene3DExporter ?? throw new ArgumentNullException(nameof(getScene3DExporter));
        _getBatchRenderRunner = getBatchRenderRunner ?? throw new ArgumentNullException(nameof(getBatchRenderRunner));
        _getAppSettings = getAppSettings ?? throw new ArgumentNullException(nameof(getAppSettings));
    }

    public bool TryDispatchAndQuit(CliStartupCommands commands)
    {
        if (commands.BatchRender.IsBatchRenderCommand)
        {
            RunBatchRenderAndQuit(commands.BatchRender);
            return true;
        }

        if (commands.Export3D.IsExport3DCommand)
        {
            RunExport3DAndQuit(commands.Export3D);
            return true;
        }

        if (commands.Render.IsRenderCommand)
        {
            RunRenderAndQuit(commands.Render, commands.DisableVSync);
            return true;
        }

        return false;
    }

    private async void RunRenderAndQuit(CliRenderParseResult parsed, bool disableVSync)
    {
        try
        {
            await RunRenderAndQuitCoreAsync(parsed, disableVSync);
        }
        catch (Exception ex)
        {
            GD.PushError($"CLI --render unexpected error: {ex}");
            _hostNode.GetTree().Quit(1);
        }
    }

    private async Task RunRenderAndQuitCoreAsync(CliRenderParseResult parsed, bool disableVSync)
    {
        await _hostNode.ToSignal(_hostNode.GetTree(), SceneTree.SignalName.ProcessFrame);

        if (!parsed.IsValid || parsed.Request is null)
        {
            foreach (var err in parsed.Errors)
                GD.PushError($"CLI --render argument error: {err}");
            _hostNode.GetTree().Quit(2);
            return;
        }

        var sceneRenderer = _getSceneRenderer();
        var packageController = _getPackageController();
        if (sceneRenderer is null || packageController is null)
        {
            GD.PushError("CLI --render aborted: workspace renderer or packager failed to initialize.");
            _hostNode.GetTree().Quit(1);
            return;
        }

        var request = parsed.Request;
        if (!packageController.OpenProjectFromPath(request.ProjectArchivePath))
        {
            GD.PushError($"CLI --render failed: could not open project archive '{request.ProjectArchivePath}'.");
            _hostNode.GetTree().Quit(1);
            return;
        }

        var compiledTimeline = _getCompiledTimeline();
        if (compiledTimeline is null || compiledTimeline.HasErrors)
        {
            var errSummary = compiledTimeline is null
                ? "No compiled timeline available."
                : string.Join("; ", compiledTimeline.Diagnostics
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => d.Message));
            GD.PushError($"CLI --render failed: timeline compilation error(s): {errSummary}");
            _hostNode.GetTree().Quit(1);
            return;
        }

        var settings = _getAppSettings();
        var effectiveRenderSettings = request.Settings;
        if (string.IsNullOrWhiteSpace(effectiveRenderSettings.FfmpegExecutablePath) &&
            !string.IsNullOrWhiteSpace(settings?.FfmpegExecutablePath))
        {
            effectiveRenderSettings = effectiveRenderSettings with
            {
                FfmpegExecutablePath = settings.FfmpegExecutablePath
            };
        }

        if (effectiveRenderSettings.RenderEngine == RenderEngineKind.BlenderCycles)
        {
            var cyclesSettings = effectiveRenderSettings.CyclesSettings ?? new CyclesRenderSettings();
            if (string.IsNullOrWhiteSpace(cyclesSettings.BlenderExecutablePath) &&
                !string.IsNullOrWhiteSpace(settings?.BlenderExecutablePath))
            {
                cyclesSettings = cyclesSettings with
                {
                    BlenderExecutablePath = settings.BlenderExecutablePath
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
            var cyclesRenderer = _getCyclesRenderer();
            if (cyclesRenderer is null)
            {
                GD.PushError("CLI --render aborted: offline Blender Cycles renderer failed to initialize.");
                _hostNode.GetTree().Quit(1);
                return;
            }

            var lastLoggedFrame = -1;
            result = await cyclesRenderer.RenderAsync(
                compiledTimeline,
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
            var priorUncap = sceneRenderer.UncapFpsDuringExport;
            if (disableVSync)
                sceneRenderer.UncapFpsDuringExport = false;
            try
            {
                result = await sceneRenderer.RenderAsync(
                    compiledTimeline,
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
            finally
            {
                sceneRenderer.UncapFpsDuringExport = priorUncap;
            }
        }

        if (!result.Succeeded)
        {
            GD.PushError($"CLI render failed: {result.ErrorMessage}");
            _hostNode.GetTree().Quit(1);
            return;
        }

        var avgFps = result.ElapsedSeconds > 0.001 ? result.FramesRendered / result.ElapsedSeconds : 0.0;
        var codecTag = !string.IsNullOrWhiteSpace(result.ActiveVideoCodec) ? $", {result.ActiveVideoCodec}" : string.Empty;
        var rendererTag = result.UsedHeadlessDummyFallback ? "dummy-fallback" : "gpu";
        GD.Print($"CLI render complete: {result.FramesRendered} frame(s) in {result.ElapsedSeconds:0.00}s ({avgFps:0.0} fps{codecTag}, renderer={rendererTag}) -> {result.OutputPath}");
        _hostNode.GetTree().Quit(0);
    }

    private async void RunExport3DAndQuit(CliExport3DParseResult parsed)
    {
        try
        {
            await RunExport3DAndQuitCoreAsync(parsed);
        }
        catch (Exception ex)
        {
            GD.PushError($"CLI --export-3d unexpected error: {ex}");
            _hostNode.GetTree().Quit(1);
        }
    }

    private async Task RunExport3DAndQuitCoreAsync(CliExport3DParseResult parsed)
    {
        await _hostNode.ToSignal(_hostNode.GetTree(), SceneTree.SignalName.ProcessFrame);

        if (!parsed.IsValid || parsed.Request is null)
        {
            foreach (var err in parsed.Errors)
                GD.PushError($"CLI --export-3d argument error: {err}");
            _hostNode.GetTree().Quit(2);
            return;
        }

        var scene3DExporter = _getScene3DExporter();
        var packageController = _getPackageController();
        if (scene3DExporter is null || packageController is null)
        {
            GD.PushError("CLI --export-3d aborted: workspace 3D exporter or packager failed to initialize.");
            _hostNode.GetTree().Quit(1);
            return;
        }

        var request = parsed.Request;
        if (!packageController.OpenProjectFromPath(request.ProjectArchivePath))
        {
            GD.PushError($"CLI --export-3d failed: could not open project archive '{request.ProjectArchivePath}'.");
            _hostNode.GetTree().Quit(1);
            return;
        }

        var compiledTimeline = _getCompiledTimeline();
        if (compiledTimeline is null || compiledTimeline.HasErrors)
        {
            var errSummary = compiledTimeline is null
                ? "No compiled timeline available."
                : string.Join("; ", compiledTimeline.Diagnostics
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => d.Message));
            GD.PushError($"CLI --export-3d failed: timeline compilation error(s): {errSummary}");
            _hostNode.GetTree().Quit(1);
            return;
        }

        var settings = _getAppSettings();
        var effectiveSettings = request.Settings;
        if (string.IsNullOrWhiteSpace(effectiveSettings.BlenderExecutablePath) &&
            !string.IsNullOrWhiteSpace(settings?.BlenderExecutablePath))
        {
            effectiveSettings = effectiveSettings with { BlenderExecutablePath = settings.BlenderExecutablePath };
        }

        GD.Print(
            $"CLI 3D export starting: '{request.ProjectArchivePath}' -> '{effectiveSettings.OutputPath}' " +
            $"({effectiveSettings.Format}, backend={effectiveSettings.Backend}, preset={effectiveSettings.TargetPreset} @ {effectiveSettings.FramesPerSecond} fps).");

        var result = await scene3DExporter.ExportAsync(
            compiledTimeline,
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
            _hostNode.GetTree().Quit(1);
            return;
        }

        var sidecarSuffix = !string.IsNullOrWhiteSpace(result.SidecarPath) ? $" (+ sidecar: {result.SidecarPath})" : string.Empty;
        GD.Print($"CLI 3D export complete: {result.FramesExported} frame(s) in {result.ElapsedSeconds:0.00}s -> {result.OutputPath}{sidecarSuffix}");
        _hostNode.GetTree().Quit(0);
    }

    private async void RunBatchRenderAndQuit(CliBatchRenderParseResult parsed)
    {
        try
        {
            await RunBatchRenderAndQuitCoreAsync(parsed);
        }
        catch (Exception ex)
        {
            GD.PushError($"CLI --render-batch unexpected error: {ex}");
            _hostNode.GetTree().Quit(1);
        }
    }

    private async Task RunBatchRenderAndQuitCoreAsync(CliBatchRenderParseResult parsed)
    {
        await _hostNode.ToSignal(_hostNode.GetTree(), SceneTree.SignalName.ProcessFrame);

        if (!parsed.IsValid || parsed.Request is null)
        {
            foreach (var err in parsed.Errors)
                GD.PushError($"CLI --render-batch argument error: {err}");
            _hostNode.GetTree().Quit(2);
            return;
        }

        var batchRenderRunner = _getBatchRenderRunner();
        if (batchRenderRunner is null)
        {
            GD.PushError("CLI --render-batch aborted: batch render runner failed to initialize.");
            _hostNode.GetTree().Quit(1);
            return;
        }

        var req = parsed.Request;
        if (!File.Exists(req.QueueFilePath))
        {
            GD.PushError($"CLI --render-batch failed: queue file not found '{req.QueueFilePath}'.");
            _hostNode.GetTree().Quit(1);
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
            _hostNode.GetTree().Quit(1);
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

        var summary = await batchRenderRunner.RunAsync(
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
        _hostNode.GetTree().Quit(summary.FailedCount > 0 ? 1 : 0);
    }
}
