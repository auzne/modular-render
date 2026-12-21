using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using ModularRender.App.Viewport;
using ModularRender.Core.Export;
using ModularRender.Core.Packs;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Export;

/// <summary>
/// Live progress payload emitted across all 3 stages of an offline headless Blender Cycles render:
/// (1) deterministic 3D scene baking, (2) Cycles path-tracing frames, and (3) FFmpeg video assembly.
/// </summary>
public readonly record struct CyclesRenderProgressUpdate(
    CyclesRenderStage Stage,
    double Percent,
    int CompletedFrames,
    int TotalFrames,
    int CurrentFrame,
    int CurrentSample,
    int TotalSamples,
    string StageMessage,
    string? ResolvedDevice = null);

/// <summary>
/// Step 4.5 Offline Photorealistic Render Coordinator driving headless Blender Cycles from Step 4.4's
/// deterministic <see cref="Scene3DExporter"/> (<c>.glb</c> + <c>*.mrscene.json</c> sidecar),
/// preserving all layered animations, Contact IK, multi-character sync, MMD D-bones, Ragdoll,
/// Contact Physics, SpringBone Hair/Cloth, Soft-Tissue squash-and-stretch, BlendShapes, Lookbook lighting,
/// and camera FOV/DOF curves.
/// </summary>
public sealed class OfflineCyclesRenderer
{
    private readonly Scene3DExporter _scene3DExporter;
    private readonly SceneryStageController? _sceneryStage;
    private readonly Func<SceneProject>? _getProject;
    private readonly IPackAssetResolver? _assetResolver;

    public OfflineCyclesRenderer(
        Scene3DExporter scene3DExporter,
        SceneryStageController? sceneryStage = null,
        Func<SceneProject>? getProject = null,
        IPackAssetResolver? assetResolver = null)
    {
        _scene3DExporter = scene3DExporter ?? throw new ArgumentNullException(nameof(scene3DExporter));
        _sceneryStage = sceneryStage;
        _getProject = getProject;
        _assetResolver = assetResolver;
    }

    public async Task<RenderJobResult> RenderAsync(
        CompiledTimeline timeline,
        RenderExportSettings settings,
        Action<CyclesRenderProgressUpdate>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(settings);

        var cycles = settings.CyclesSettings ?? new CyclesRenderSettings();
        var validationErrors = settings.Validate();
        if (validationErrors.Count > 0)
        {
            return new RenderJobResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesRendered = 0,
                OutputPath = settings.OutputPath,
                UsedHeadlessDummyFallback = false,
                ErrorMessage = string.Join("; ", validationErrors)
            };
        }

        var blenderPath = BlenderCliExporter.DiscoverBlenderPath(cycles.BlenderExecutablePath);
        if (string.IsNullOrWhiteSpace(blenderPath))
        {
            return new RenderJobResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesRendered = 0,
                OutputPath = settings.OutputPath,
                UsedHeadlessDummyFallback = false,
                ErrorMessage = "Blender executable was not found. Install Blender 3.6+ and configure Blender Path in Settings (or set MODULAR_RENDER_BLENDER)."
            };
        }

        if (settings.IsVideo)
        {
            var ffmpegPath = FfmpegCliVideoEncoder.DiscoverFfmpegPath(settings.FfmpegExecutablePath);
            if (string.IsNullOrWhiteSpace(ffmpegPath))
            {
                return new RenderJobResult
                {
                    Succeeded = false,
                    Cancelled = false,
                    FramesRendered = 0,
                    OutputPath = settings.OutputPath,
                    UsedHeadlessDummyFallback = false,
                    ErrorMessage = "FFmpeg executable was not found on PATH or via Settings. Install FFmpeg to assemble Cycles video output."
                };
            }
        }

        var schedule = RenderExportPlanner.BuildFrameSchedule(timeline.TotalDuration, settings);
        var totalFrames = Math.Max(1, schedule.Count);
        var stopwatch = Stopwatch.StartNew();

        var stagingRoot = ResolveStagingDirectory(settings.OutputPath, cycles.KeepIntermediateFiles);
        Directory.CreateDirectory(stagingRoot);

        var glbPath = Path.Combine(stagingRoot, "scene_baked.glb");
        var framesRendered = 0;
        string? resolvedDevice = null;

        try
        {
            // Stage 1: Deterministically sample & bake the scene to .glb + *.mrscene.json (0% -> 15%)
            var includeFloor = cycles.IncludeReferenceFloor &&
                               (_sceneryStage?.ReferenceFloor is not MeshInstance3D floor ||
                                !GodotObject.IsInstanceValid(floor) ||
                                floor.Visible);

            var export3DSettings = new Scene3DExportSettings
            {
                OutputPath = glbPath,
                Format = Scene3DExportFormat.Glb,
                TargetPreset = Scene3DExportTargetPreset.Blender,
                Backend = Scene3DExportBackend.Native,
                FramesPerSecond = settings.FramesPerSecond,
                StartTimeSeconds = settings.StartTimeSeconds,
                EndTimeSeconds = settings.EndTimeSeconds,
                IncludeCharacters = true,
                IncludeProps = true,
                IncludeScenery = true,
                IncludeReferenceFloor = includeFloor,
                IncludeCamera = true,
                IncludeLights = true,
                IncludeBlendShapes = true,
                EmbedTextures = true,
                WriteSidecarManifest = true,
                LookbookOverride = settings.LookbookOverride,
                CameraOverride = settings.CameraOverride,
                BlenderExecutablePath = blenderPath
            };

            onProgress?.Invoke(new CyclesRenderProgressUpdate(
                CyclesRenderStage.ExportingScene,
                Percent: 1.0,
                CompletedFrames: 0,
                TotalFrames: totalFrames,
                CurrentFrame: 0,
                CurrentSample: 0,
                TotalSamples: cycles.Samples,
                StageMessage: "Stage 1/3: Baking deterministic 3D scene & physics caches..."));

            var exportResult = await _scene3DExporter.ExportAsync(
                timeline,
                export3DSettings,
                p =>
                {
                    var frac = p.TotalFrames > 0 ? Math.Clamp((double)p.CompletedFrames / p.TotalFrames, 0.0, 1.0) : 1.0;
                    onProgress?.Invoke(new CyclesRenderProgressUpdate(
                        CyclesRenderStage.ExportingScene,
                        Percent: 1.0 + (frac * 14.0),
                        CompletedFrames: 0,
                        TotalFrames: totalFrames,
                        CurrentFrame: p.CompletedFrames,
                        CurrentSample: 0,
                        TotalSamples: cycles.Samples,
                        StageMessage: $"Stage 1/3: {p.StageMessage}"));
                },
                cancellationToken);

            if (exportResult.Cancelled)
            {
                stopwatch.Stop();
                return new RenderJobResult
                {
                    Succeeded = false,
                    Cancelled = true,
                    FramesRendered = 0,
                    OutputPath = settings.OutputPath,
                    UsedHeadlessDummyFallback = false,
                    ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                    ErrorMessage = "Cycles render cancelled during scene export."
                };
            }

            if (!exportResult.Succeeded || string.IsNullOrWhiteSpace(exportResult.SidecarPath))
            {
                stopwatch.Stop();
                return new RenderJobResult
                {
                    Succeeded = false,
                    Cancelled = false,
                    FramesRendered = 0,
                    OutputPath = settings.OutputPath,
                    UsedHeadlessDummyFallback = false,
                    ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                    ErrorMessage = $"Scene export failed before Cycles render: {exportResult.ErrorMessage ?? "Missing sidecar manifest."}"
                };
            }

            // Stage 2: Execute headless Blender Cycles path-tracing (15% -> 92% for video, 15% -> 100% for sequence)
            string framesDir;
            string framePrefix;
            if (settings.IsImageSequence)
            {
                (framesDir, framePrefix) = BlenderCyclesBridge.ResolveSequenceOutputDirectoryAndPrefix(settings);
            }
            else
            {
                framesDir = Path.Combine(stagingRoot, "frames");
                framePrefix = "frame_";
            }

            Directory.CreateDirectory(framesDir);
            var renderWeight = settings.IsVideo ? 77.0 : 85.0;

            onProgress?.Invoke(new CyclesRenderProgressUpdate(
                CyclesRenderStage.RenderingFrames,
                Percent: 15.0,
                CompletedFrames: 0,
                TotalFrames: totalFrames,
                CurrentFrame: 1,
                CurrentSample: 0,
                TotalSamples: cycles.Samples,
                StageMessage: $"Stage 2/{(settings.IsVideo ? 3 : 2)}: Starting headless Blender Cycles ({cycles.Samples} spp)..."));

            var cyclesResult = await BlenderCyclesBridge.RenderFramesAsync(
                inputGlbPath: glbPath,
                sidecarManifestPath: exportResult.SidecarPath,
                outputFramesDirectory: framesDir,
                outputFilenamePrefix: framePrefix,
                expectedFrameCount: totalFrames,
                renderSettings: settings,
                cyclesSettings: cycles with { BlenderExecutablePath = blenderPath },
                onProgress: ev =>
                {
                    framesRendered = Math.Max(framesRendered, ev.CompletedFrames);
                    if (!string.IsNullOrWhiteSpace(ev.ResolvedDevice))
                        resolvedDevice = ev.ResolvedDevice;

                    var sampleFrac = ev.TotalSamples > 0 ? Math.Clamp((double)ev.CurrentSample / ev.TotalSamples, 0.0, 1.0) : 0.0;
                    var frameProgress = ev.CompletedFrames >= ev.TotalFrames
                        ? 1.0
                        : Math.Clamp(((ev.CurrentFrame - 1) + sampleFrac) / Math.Max(1, ev.TotalFrames), 0.0, 1.0);
                    var pct = 15.0 + (frameProgress * renderWeight);
                    onProgress?.Invoke(new CyclesRenderProgressUpdate(
                        CyclesRenderStage.RenderingFrames,
                        Percent: pct,
                        CompletedFrames: ev.CompletedFrames,
                        TotalFrames: ev.TotalFrames,
                        CurrentFrame: ev.CurrentFrame,
                        CurrentSample: ev.CurrentSample,
                        TotalSamples: ev.TotalSamples,
                        StageMessage: ev.StageMessage ?? $"Cycles rendering frame {ev.CurrentFrame}/{ev.TotalFrames}...",
                        ResolvedDevice: resolvedDevice));
                },
                cancellationToken: cancellationToken);

            framesRendered = Math.Max(framesRendered, cyclesResult.FramesRendered);
            if (!string.IsNullOrWhiteSpace(cyclesResult.ResolvedDevice))
                resolvedDevice = cyclesResult.ResolvedDevice;

            if (cyclesResult.Cancelled)
            {
                stopwatch.Stop();
                return new RenderJobResult
                {
                    Succeeded = false,
                    Cancelled = true,
                    FramesRendered = framesRendered,
                    OutputPath = settings.OutputPath,
                    UsedHeadlessDummyFallback = false,
                    ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                    ActiveVideoCodec = FormatEngineBadge(resolvedDevice, cycles.Samples, videoCodec: null),
                    ErrorMessage = cyclesResult.ErrorMessage ?? "Cycles render cancelled by user."
                };
            }

            if (!cyclesResult.Succeeded)
            {
                stopwatch.Stop();
                return new RenderJobResult
                {
                    Succeeded = false,
                    Cancelled = false,
                    FramesRendered = framesRendered,
                    OutputPath = settings.OutputPath,
                    UsedHeadlessDummyFallback = false,
                    ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                    ActiveVideoCodec = FormatEngineBadge(resolvedDevice, cycles.Samples, videoCodec: null),
                    ErrorMessage = cyclesResult.ErrorMessage ?? "Blender Cycles render failed."
                };
            }

            // Stage 3: Assemble PNG sequence into MP4/WebM/MKV via FFmpeg (if video format)
            string? resolvedCodec = null;
            if (settings.IsVideo)
            {
                onProgress?.Invoke(new CyclesRenderProgressUpdate(
                    CyclesRenderStage.EncodingVideo,
                    Percent: 93.0,
                    CompletedFrames: framesRendered,
                    TotalFrames: totalFrames,
                    CurrentFrame: totalFrames,
                    CurrentSample: cycles.Samples,
                    TotalSamples: cycles.Samples,
                    StageMessage: "Stage 3/3: Encoding Cycles frames to video via FFmpeg...",
                    ResolvedDevice: resolvedDevice));

                HardwareEncoderCapabilities? hwCaps = null;
                var ffmpegPath = FfmpegCliVideoEncoder.DiscoverFfmpegPath(settings.FfmpegExecutablePath);
                if (!string.IsNullOrWhiteSpace(ffmpegPath) &&
                    settings.EncoderBackend != VideoEncoderBackend.CpuSoftware &&
                    !FfmpegHardwareEncoders.IsHardwareCodec(settings.VideoCodec))
                {
                    hwCaps = await FfmpegHardwareEncoders.ProbeCapabilitiesAsync(ffmpegPath, cancellationToken);
                }

                var audioInputPath = ResolveAudioInputPath(settings);
                var effectiveSettings = !string.IsNullOrWhiteSpace(audioInputPath)
                    ? settings with { AudioInputPath = audioInputPath }
                    : settings;

                var videoSettings = effectiveSettings.ToVideoExportSettings(hwCaps);
                var inputPattern = Path.Combine(framesDir, $"{framePrefix}%06d.png");
                var (_, codecUsed) = await FfmpegCliVideoEncoder.EncodeImageSequenceAsync(
                    inputPattern,
                    videoSettings,
                    settings.FfmpegExecutablePath,
                    startNumber: 1,
                    cancellationToken: cancellationToken);
                resolvedCodec = codecUsed;
            }

            stopwatch.Stop();
            onProgress?.Invoke(new CyclesRenderProgressUpdate(
                CyclesRenderStage.Completed,
                Percent: 100.0,
                CompletedFrames: framesRendered,
                TotalFrames: totalFrames,
                CurrentFrame: totalFrames,
                CurrentSample: cycles.Samples,
                TotalSamples: cycles.Samples,
                StageMessage: "Cycles render complete.",
                ResolvedDevice: resolvedDevice));

            return new RenderJobResult
            {
                Succeeded = true,
                Cancelled = false,
                FramesRendered = framesRendered,
                OutputPath = settings.OutputPath,
                UsedHeadlessDummyFallback = false,
                ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                ActiveVideoCodec = FormatEngineBadge(resolvedDevice, cycles.Samples, resolvedCodec)
            };
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            return new RenderJobResult
            {
                Succeeded = false,
                Cancelled = true,
                FramesRendered = framesRendered,
                OutputPath = settings.OutputPath,
                UsedHeadlessDummyFallback = false,
                ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                ActiveVideoCodec = FormatEngineBadge(resolvedDevice, cycles.Samples, videoCodec: null),
                ErrorMessage = "Cycles render cancelled by user."
            };
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            return new RenderJobResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesRendered = framesRendered,
                OutputPath = settings.OutputPath,
                UsedHeadlessDummyFallback = false,
                ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                ActiveVideoCodec = FormatEngineBadge(resolvedDevice, cycles.Samples, videoCodec: null),
                ErrorMessage = ex.Message
            };
        }
        finally
        {
            if (!cycles.KeepIntermediateFiles)
            {
                try
                {
                    if (Directory.Exists(stagingRoot))
                        Directory.Delete(stagingRoot, recursive: true);
                }
                catch (Exception)
                {
                    // Ignore temp directory cleanup errors.
                }
            }
        }
    }

    private string? ResolveAudioInputPath(RenderExportSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.AudioInputPath) && File.Exists(settings.AudioInputPath))
            return settings.AudioInputPath;

        if (settings.StartTimeSeconds > 0.05f)
            return null;

        var project = _getProject?.Invoke();
        if (project is null)
            return null;

        foreach (var track in project.AudioTracks.Where(t => !t.Muted))
        {
            foreach (var clip in track.Clips.Where(c => c.StartTime <= 0.05f))
            {
                if (string.IsNullOrWhiteSpace(clip.AssetPath))
                    continue;
                if (File.Exists(clip.AssetPath))
                    return clip.AssetPath;
                if (_assetResolver is not null &&
                    _assetResolver.TryResolveFilePath("builtin_starter", clip.AssetPath, out var resolved) &&
                    File.Exists(resolved))
                {
                    return resolved;
                }
            }
        }

        return null;
    }

    private static string ResolveStagingDirectory(string outputPath, bool keepIntermediate)
    {
        if (keepIntermediate && !string.IsNullOrWhiteSpace(outputPath))
        {
            var parent = Path.GetDirectoryName(Path.GetFullPath(outputPath)) ?? System.Environment.CurrentDirectory;
            var stem = Path.GetFileNameWithoutExtension(outputPath);
            if (string.IsNullOrWhiteSpace(stem))
                stem = "cycles_render";
            return Path.Combine(parent, $"{stem}_cycles_staging");
        }

        return Path.Combine(Path.GetTempPath(), $"mr_cycles_{Guid.NewGuid():N}");
    }

    private static string FormatEngineBadge(string? device, int samples, string? videoCodec)
    {
        var devLabel = string.IsNullOrWhiteSpace(device) ? "Cycles" : $"Cycles {device}";
        var core = $"{devLabel}, {samples} spp";
        return string.IsNullOrWhiteSpace(videoCodec) ? core : $"{core} + {videoCodec}";
    }
}
