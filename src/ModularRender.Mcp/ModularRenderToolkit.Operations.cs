using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularRender.Core.Audio;
using ModularRender.Core.Export;
using ModularRender.Core.Packaging;
using ModularRender.Core.Timeline;

namespace ModularRender.Mcp;

public sealed partial class ModularRenderToolkit
{
    // --- Project Doctor, Asset Relinking, File Inventory, Audio Analysis & Image Regression ---

    public object CheckProjectHealth(string projectPath)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);
        var report = ProjectHealthChecker.Inspect(project, ctx.Library, ctx.AssetResolver, fullIn);

        return new
        {
            project_id = report.ProjectId,
            project_name = report.ProjectName,
            is_healthy = report.IsHealthy,
            total_duration_seconds = report.TotalDurationSeconds,
            total_tracked_files = report.TotalTrackedFiles,
            missing_file_count = report.MissingFileCount,
            error_count = report.ErrorCount,
            warning_count = report.WarningCount,
            missing_pack_ids = report.MissingPackIds,
            issues = report.Issues.Select(i => new
            {
                severity = i.Severity.ToString().ToLowerInvariant(),
                code = i.Code,
                category = i.Category,
                message = i.Message,
                target = i.TargetPathOrId,
                suggested_fix = i.SuggestedFix,
                quick_fix_kind = i.QuickFixKind.ToString(),
                quick_fix_target = i.QuickFixTargetId
            }).ToArray()
        };
    }

    public object RelinkProjectAsset(
        string projectPath,
        string brokenPath,
        string replacementPath,
        string? savePath = null)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var fullOut = string.IsNullOrWhiteSpace(savePath) ? fullIn : Environment.ResolveWorkspacePath(savePath);
        var fullReplacement = Environment.ResolveWorkspacePath(replacementPath);
        if (!File.Exists(fullReplacement))
            throw new FileNotFoundException($"Replacement file does not exist: '{fullReplacement}'.", fullReplacement);

        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);

        var cmd = ProjectAssetRelinker.BuildRelinkCommand(
            project,
            brokenPath,
            fullReplacement,
            out var updatedRefs,
            ctx.AssetResolver);

        if (cmd is not null && updatedRefs > 0)
        {
            cmd.Execute();
            SaveProject(project, fullOut, ctx);
        }

        return new
        {
            saved_path = fullOut,
            relinked = cmd is not null && updatedRefs > 0,
            updated_reference_count = updatedRefs,
            broken_path = brokenPath,
            replacement_path = fullReplacement
        };
    }

    public object InspectProjectFiles(string projectPath)
    {
        var fullIn = Environment.ResolveWorkspacePath(projectPath);
        var ctx = Environment.LoadPacks();
        var project = LoadProject(fullIn, ctx);
        var inv = ProjectFileInventory.Collect(project, ctx.Library, ctx.AssetResolver, fullIn);

        return new
        {
            project_path = fullIn,
            total_count = inv.TotalCount,
            missing_count = inv.MissingCount,
            files = inv.Entries.Select(e => new
            {
                category = e.Category.ToString(),
                label = e.Label,
                absolute_path = e.AbsolutePath,
                relative_path = e.RelativePath,
                exists = e.Exists,
                is_directory = e.IsDirectory,
                detail = e.Detail,
                pack_id = e.PackId,
                related_file_count = e.RelatedFiles.Count
            }).ToArray()
        };
    }

    public object CompareImages(
        string expectedPngPath,
        string actualPngPath,
        double? maxMae = null,
        double? minPsnrDb = null,
        int? maxDhash = null,
        double? minLumaStdDev = null)
    {
        var fullExpected = Environment.ResolveWorkspacePath(expectedPngPath);
        var fullActual = Environment.ResolveWorkspacePath(actualPngPath);

        var defaults = new ImageRegressionThresholds();
        var thresholds = new ImageRegressionThresholds(
            MaxMeanAbsoluteError: maxMae ?? defaults.MaxMeanAbsoluteError,
            MinPsnrDb: minPsnrDb ?? defaults.MinPsnrDb,
            MaxPerceptualHashDistance: maxDhash ?? defaults.MaxPerceptualHashDistance,
            MinLumaStdDev: minLumaStdDev ?? defaults.MinLumaStdDev);

        var report = ImageRegressionComparer.EvaluatePngFiles(fullExpected, fullActual, thresholds);
        return new
        {
            passed = report.Passed,
            width = report.Width,
            height = report.Height,
            mean_absolute_error = double.IsFinite(report.Metrics.MeanAbsoluteError)
                ? Math.Round(report.Metrics.MeanAbsoluteError, 4)
                : (double?)null,
            psnr_db = double.IsPositiveInfinity(report.Metrics.PsnrDb)
                ? (object)"Infinity"
                : (double.IsFinite(report.Metrics.PsnrDb) ? Math.Round(report.Metrics.PsnrDb, 3) : null),
            perceptual_hash_distance = report.Metrics.PerceptualHashDistance,
            expected_luma_stddev = Math.Round(report.ExpectedLumaStdDev, 3),
            actual_luma_stddev = Math.Round(report.ActualLumaStdDev, 3),
            thresholds = new
            {
                max_mae = thresholds.MaxMeanAbsoluteError,
                min_psnr_db = thresholds.MinPsnrDb,
                max_dhash = thresholds.MaxPerceptualHashDistance,
                min_luma_stddev = thresholds.MinLumaStdDev
            },
            failure_reasons = report.FailureReasons
        };
    }

    public object AnalyzeAudioWav(
        string wavFilePath,
        float beatSensitivity = 0.5f,
        float minBeatSpacingSeconds = 0.25f,
        int maxBeats = 200)
    {
        var fullWav = Environment.ResolveWorkspacePath(wavFilePath);
        if (!AudioWaveformExtractor.TryExtractFromWavFile(fullWav, out var waveform, out var err) || waveform is null)
            throw new InvalidDataException(err ?? $"Failed to decode WAV file '{fullWav}'.");

        var beats = AudioWaveformExtractor.DetectBeatTimestamps(
            waveform,
            beatSensitivity,
            minBeatSpacingSeconds,
            maxBeats);

        var peakRms = waveform.Buckets.Count > 0 ? waveform.Buckets.Max(b => b.Rms) : 0f;
        var peakAmp = waveform.Buckets.Count > 0 ? waveform.Buckets.Max(b => MathF.Max(MathF.Abs(b.Min), MathF.Abs(b.Max))) : 0f;

        return new
        {
            file_path = fullWav,
            sample_rate = waveform.SampleRate,
            channels = waveform.Channels,
            duration_seconds = Math.Round(waveform.DurationSeconds, 3),
            bucket_count = waveform.Buckets.Count,
            peak_rms = Math.Round(peakRms, 4),
            peak_amplitude = Math.Round(peakAmp, 4),
            beat_count = beats.Count,
            beat_timestamps_seconds = beats.Select(b => Math.Round(b, 3)).ToArray()
        };
    }

    // --- Batch Render Queue Creation & Headless Render / Export ---

    public object CreateBatchRenderQueue(
        string outputQueuePath,
        string mode,
        string outputDirectory,
        string? projectPath = null,
        IReadOnlyList<string>? projectPaths = null,
        string? filePrefix = null,
        string? format = null,
        int width = 1280,
        int height = 720,
        int fps = 30,
        string? engine = null,
        bool stopOnError = false)
    {
        var fullQueueOut = Environment.ResolveWorkspacePath(outputQueuePath);
        var fullOutDir = Environment.ResolveWorkspacePath(outputDirectory);
        var outputKind = (format ?? "mp4").Trim().ToLowerInvariant() switch
        {
            "png" => RenderOutputKind.PngSequence,
            "exr" => RenderOutputKind.ExrSequence,
            "webm" => RenderOutputKind.WebMVideo,
            "mkv" => RenderOutputKind.MkvVideo,
            _ => RenderOutputKind.Mp4Video
        };

        var renderEngine = string.Equals(engine, "cycles", StringComparison.OrdinalIgnoreCase)
            ? RenderEngineKind.BlenderCycles
            : RenderEngineKind.GodotRealTime;

        var templateSettings = new RenderExportSettings
        {
            OutputPath = Path.Combine(fullOutDir, "placeholder.mp4"),
            OutputKind = outputKind,
            Width = Math.Clamp(width, 64, 7680),
            Height = Math.Clamp(height, 64, 4320),
            FramesPerSecond = Math.Clamp(fps, 1, 240),
            RenderEngine = renderEngine,
            CyclesSettings = renderEngine == RenderEngineKind.BlenderCycles
                ? CyclesRenderSettings.FromPreset(CyclesQualityPreset.Balanced)
                : null
        };

        var prefix = string.IsNullOrWhiteSpace(filePrefix) ? "scene" : filePrefix.Trim();
        var normMode = mode.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal);
        IReadOnlyList<BatchRenderJob> jobs;

        switch (normMode)
        {
            case "shots":
            case "per_shot":
            {
                if (string.IsNullOrWhiteSpace(projectPath))
                    throw new ArgumentException("project_path is required when mode is 'shots'.", nameof(projectPath));
                var fullProj = Environment.ResolveWorkspacePath(projectPath);
                var ctx = Environment.LoadPacks();
                var project = LoadProject(fullProj, ctx);
                jobs = BatchRenderQueuePlanner.BuildShotJobs(project, templateSettings, fullOutDir, prefix)
                    .Select(j => j with { SourceKind = BatchRenderJobSourceKind.ProjectFile, ProjectArchivePath = fullProj })
                    .ToArray();
                break;
            }
            case "lookbooks":
            case "lookbook_variants":
            {
                if (string.IsNullOrWhiteSpace(projectPath))
                    throw new ArgumentException("project_path is required when mode is 'lookbooks'.", nameof(projectPath));
                var fullProj = Environment.ResolveWorkspacePath(projectPath);
                jobs = BatchRenderQueuePlanner.BuildLookbookVariantJobs(templateSettings, fullOutDir, prefix)
                    .Select(j => j with { SourceKind = BatchRenderJobSourceKind.ProjectFile, ProjectArchivePath = fullProj })
                    .ToArray();
                break;
            }
            case "camera_angles":
            case "angles":
            {
                if (string.IsNullOrWhiteSpace(projectPath))
                    throw new ArgumentException("project_path is required when mode is 'camera_angles'.", nameof(projectPath));
                var fullProj = Environment.ResolveWorkspacePath(projectPath);
                jobs = BatchRenderQueuePlanner.BuildCameraAngleVariantJobs(templateSettings, fullOutDir, prefix)
                    .Select(j => j with { SourceKind = BatchRenderJobSourceKind.ProjectFile, ProjectArchivePath = fullProj })
                    .ToArray();
                break;
            }
            case "projects":
            case "project_files":
            {
                if (projectPaths is null || projectPaths.Count == 0)
                    throw new ArgumentException("project_paths is required when mode is 'projects'.", nameof(projectPaths));
                var resolvedProjects = projectPaths.Select(Environment.ResolveWorkspacePath).ToArray();
                jobs = BatchRenderQueuePlanner.BuildProjectFileJobs(resolvedProjects, templateSettings, fullOutDir);
                break;
            }
            default:
                throw new ArgumentException($"Unsupported batch queue mode '{mode}'. Expected: shots, lookbooks, camera_angles, or projects.", nameof(mode));
        }

        var doc = new BatchRenderQueueDocument
        {
            QueueName = Path.GetFileNameWithoutExtension(fullQueueOut),
            StopOnError = stopOnError,
            Jobs = jobs
        };
        var errors = doc.Validate();
        if (errors.Count > 0)
            throw new ArgumentException(string.Join("; ", errors));

        doc.SaveToFile(fullQueueOut);
        return new
        {
            saved_path = fullQueueOut,
            mode = normMode,
            job_count = jobs.Count,
            jobs = jobs.Select(j => new
            {
                job_id = j.JobId,
                name = j.Name,
                output_path = j.Settings.OutputPath,
                lookbook_override = j.Settings.LookbookOverride?.ToString(),
                start_time = j.Settings.StartTimeSeconds,
                end_time = j.Settings.EndTimeSeconds
            }).ToArray()
        };
    }

    public HeadlessExecutionResult InvokeBatchRender(
        string queueFilePath,
        bool? stopOnError = null,
        bool dryRun = false,
        int timeoutSeconds = 1800)
    {
        var fullQueue = Environment.ResolveWorkspacePath(queueFilePath);
        var appArgs = HeadlessProcessRunner.BuildBatchRenderAppArguments(fullQueue, stopOnError);
        var parsed = CliBatchRenderArguments.Parse(appArgs);
        if (!parsed.IsValid)
        {
            return new HeadlessExecutionResult(
                Succeeded: false,
                DryRun: dryRun,
                ExitCode: null,
                ExecutablePath: null,
                Arguments: appArgs,
                CommandLinePreview: string.Join(' ', appArgs),
                StdOut: string.Empty,
                StdErr: "Invalid render-batch arguments.",
                ValidationErrors: parsed.Errors,
                CompileDiagnostics: []);
        }

        return HeadlessProcessRunner.Execute(Environment, appArgs, dryRun, timeoutSeconds, []);
    }

    public HeadlessExecutionResult InvokeRender(
        string projectPath,
        string outputPath,
        string? format = null,
        int? width = null,
        int? height = null,
        int? fps = null,
        string? engine = null,
        string? lookbook = null,
        string? encoder = null,
        string? cyclesPreset = null,
        int? samples = null,
        float? startSeconds = null,
        float? endSeconds = null,
        bool dryRun = false,
        int timeoutSeconds = 600,
        string? frameRange = null,
        bool noVsync = false,
        int? crf = null,
        string? codec = null,
        string? cyclesDevice = null,
        string? denoiser = null,
        string? colorManagement = null,
        bool transparentBg = false,
        bool motionBlur = false,
        string? saveBlendPath = null)
    {
        var fullProject = Environment.ResolveWorkspacePath(projectPath);
        var fullOutput = Environment.ResolveWorkspacePath(outputPath);
        var fullBlend = string.IsNullOrWhiteSpace(saveBlendPath) ? null : Environment.ResolveWorkspacePath(saveBlendPath);

        var appArgs = HeadlessProcessRunner.BuildRenderAppArguments(
            fullProject, fullOutput, format, width, height, fps, engine, lookbook, encoder, cyclesPreset, samples,
            startSeconds, endSeconds, frameRange, noVsync, crf, codec, cyclesDevice, denoiser, colorManagement,
            transparentBg, motionBlur, fullBlend);

        var parsed = CliRenderArguments.Parse(appArgs);
        if (!parsed.IsValid)
        {
            return new HeadlessExecutionResult(
                Succeeded: false,
                DryRun: dryRun,
                ExitCode: null,
                ExecutablePath: null,
                Arguments: appArgs,
                CommandLinePreview: string.Join(' ', appArgs),
                StdOut: string.Empty,
                StdErr: "Invalid render arguments.",
                ValidationErrors: parsed.Errors,
                CompileDiagnostics: []);
        }

        var compileDiag = CollectCompileErrorStrings(fullProject);
        return HeadlessProcessRunner.Execute(Environment, appArgs, dryRun, timeoutSeconds, compileDiag);
    }

    public HeadlessExecutionResult InvokeExport3D(
        string projectPath,
        string outputPath,
        string? format = null,
        string? preset = null,
        string? backend = null,
        int? fps = null,
        bool writeSidecar = false,
        float? startSeconds = null,
        float? endSeconds = null,
        bool dryRun = false,
        int timeoutSeconds = 300,
        bool includeFloor = false,
        bool noCharacters = false,
        bool noProps = false,
        bool noScenery = false,
        bool noCamera = false,
        bool noLights = false,
        bool noBlendshapes = false)
    {
        var fullProject = Environment.ResolveWorkspacePath(projectPath);
        var fullOutput = Environment.ResolveWorkspacePath(outputPath);

        var appArgs = HeadlessProcessRunner.BuildExport3DAppArguments(
            fullProject, fullOutput, format, preset, backend, fps, writeSidecar, startSeconds, endSeconds,
            includeFloor, noCharacters, noProps, noScenery, noCamera, noLights, noBlendshapes);

        var parsed = CliExport3DArguments.Parse(appArgs);
        if (!parsed.IsValid)
        {
            return new HeadlessExecutionResult(
                Succeeded: false,
                DryRun: dryRun,
                ExitCode: null,
                ExecutablePath: null,
                Arguments: appArgs,
                CommandLinePreview: string.Join(' ', appArgs),
                StdOut: string.Empty,
                StdErr: "Invalid export-3d arguments.",
                ValidationErrors: parsed.Errors,
                CompileDiagnostics: []);
        }

        var compileDiag = CollectCompileErrorStrings(fullProject);
        return HeadlessProcessRunner.Execute(Environment, appArgs, dryRun, timeoutSeconds, compileDiag);
    }
}
