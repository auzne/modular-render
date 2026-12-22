using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using ModularRender.App.Viewport;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Export;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Export;

/// <summary>
/// Live progress payload emitted per frame during deterministic rendering.
/// </summary>
public readonly record struct RenderProgressUpdate(
    int CompletedFrames,
    int TotalFrames,
    float TimestampSeconds,
    int EncodedFrames = 0,
    float FramesPerSecond = 0f,
    string? ActiveEncoder = null);

/// <summary>
/// Summary returned after completing a deterministic image-sequence or video render.
/// </summary>
public sealed record RenderJobResult
{
    public required bool Succeeded { get; init; }
    public required bool Cancelled { get; init; }
    public required int FramesRendered { get; init; }
    public required string OutputPath { get; init; }
    public required bool UsedHeadlessDummyFallback { get; init; }
    public double ElapsedSeconds { get; init; }
    public string? ActiveVideoCodec { get; init; }
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Deterministic frame-by-frame Godot 4 renderer stepping a <see cref="CompiledTimeline"/> at exact
/// fixed timestamps <c>t = start + i / fps</c>, capturing offscreen <see cref="SubViewport"/> frames
/// into native <c>PNG</c>/<c>EXR</c> sequences or piping raw RGBA8 frames directly into
/// <see cref="FfmpegCliVideoEncoder"/> (<c>MP4</c>, <c>WebM</c>, <c>MKV</c>).
/// </summary>
public sealed class DeterministicSceneRenderer
{
    private readonly Node _hostNode;
    private readonly SubViewport _sourceSceneViewport;
    private readonly Camera3D _sourceCamera;
    private readonly OrbitCameraRig _orbitCamera;
    private readonly CharacterStageController _characterStage;
    private readonly LookbookViewportController _lookbookController;
    private readonly TransitionGhostController? _transitionGhosts;
    private readonly PropStageController? _propStage;
    private readonly SceneryStageController? _sceneryStage;
    private readonly SelectionHighlightController? _selectionHighlight;
    private readonly PathSplineViewportController? _pathSplineViewport;
    private readonly LightStageController? _lightStage;
    private readonly PostFxViewportController? _postFxController;
    private readonly CustomShaderStageController? _customShaderStage;
    private readonly Func<SceneProject>? _getProject;

    public DeterministicSceneRenderer(
        Node hostNode,
        SubViewport sourceSceneViewport,
        Camera3D sourceCamera,
        OrbitCameraRig orbitCamera,
        CharacterStageController characterStage,
        LookbookViewportController lookbookController,
        TransitionGhostController? transitionGhosts = null,
        PropStageController? propStage = null,
        SelectionHighlightController? selectionHighlight = null,
        SceneryStageController? sceneryStage = null,
        CustomShaderStageController? customShaderStage = null,
        Func<SceneProject>? getProject = null,
        PathSplineViewportController? pathSplineViewport = null,
        LightStageController? lightStage = null,
        PostFxViewportController? postFxController = null)
    {
        _hostNode = hostNode ?? throw new ArgumentNullException(nameof(hostNode));
        _sourceSceneViewport = sourceSceneViewport ?? throw new ArgumentNullException(nameof(sourceSceneViewport));
        _sourceCamera = sourceCamera ?? throw new ArgumentNullException(nameof(sourceCamera));
        _orbitCamera = orbitCamera ?? throw new ArgumentNullException(nameof(orbitCamera));
        _characterStage = characterStage ?? throw new ArgumentNullException(nameof(characterStage));
        _lookbookController = lookbookController ?? throw new ArgumentNullException(nameof(lookbookController));
        _transitionGhosts = transitionGhosts;
        _propStage = propStage;
        _sceneryStage = sceneryStage;
        _selectionHighlight = selectionHighlight;
        _pathSplineViewport = pathSplineViewport;
        _lightStage = lightStage;
        _postFxController = postFxController;
        _customShaderStage = customShaderStage;
        _getProject = getProject;
    }

    /// <summary>
    /// When true (default), temporarily disables VSync and removes <see cref="Engine.MaxFps"/>
    /// during interactive deterministic exports so the GPU can render faster than display refresh,
    /// restoring the previous display settings when rendering completes or is cancelled.
    /// </summary>
    public bool UncapFpsDuringExport { get; set; } = true;

    public async Task<RenderJobResult> RenderAsync(
        CompiledTimeline timeline,
        RenderExportSettings settings,
        Action<RenderProgressUpdate>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(settings);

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

        var schedule = RenderExportPlanner.BuildFrameSchedule(timeline.TotalDuration, settings);
        var isHeadlessDisplay = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
        var isExr = settings.OutputKind == RenderOutputKind.ExrSequence;
        var priorGhostsEnabled = _transitionGhosts?.Enabled ?? false;
        var priorPropGizmos = _propStage?.ShowAnchorGizmos ?? false;
        var priorSelectionHighlight = _selectionHighlight?.Enabled ?? false;
        var priorPathSplines = _pathSplineViewport?.Enabled ?? false;
        var priorLightGizmos = _lightStage?.ShowLightGizmos ?? false;
        var liftedRenderCap = false;
        var priorMaxFps = 0;
        var priorVsyncMode = DisplayServer.VSyncMode.Enabled;

        SubViewport? captureViewport = null;
        Camera3D? captureCamera = null;
        IVideoEncoder? videoEncoder = null;
        AsyncFrameExportQueue<byte[]>? videoQueue = null;
        AsyncFrameExportQueue<(Image Image, string FramePath, bool IsExr)>? imageQueue = null;
        var usedDummyFallback = false;
        var framesRendered = 0;
        string? resolvedCodec = null;
        var stopwatch = Stopwatch.StartNew();

        try
        {
            if (!isHeadlessDisplay && UncapFpsDuringExport)
            {
                priorMaxFps = Engine.MaxFps;
                priorVsyncMode = DisplayServer.WindowGetVsyncMode();
                Engine.MaxFps = 0;
                DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
                liftedRenderCap = true;
            }

            if (_transitionGhosts is not null)
            {
                _transitionGhosts.Enabled = false;
                _transitionGhosts.Update(null, null, 0f, null);
            }

            if (_propStage is not null)
                _propStage.ShowAnchorGizmos = false;

            if (_selectionHighlight is not null)
                _selectionHighlight.Enabled = false;

            if (_pathSplineViewport is not null)
                _pathSplineViewport.Enabled = false;

            if (_lightStage is not null)
                _lightStage.ShowLightGizmos = false;

            if (settings.IsVideo)
            {
                HardwareEncoderCapabilities? hwCaps = null;
                var ffmpegPath = FfmpegCliVideoEncoder.DiscoverFfmpegPath(settings.FfmpegExecutablePath);
                if (!string.IsNullOrWhiteSpace(ffmpegPath) &&
                    settings.EncoderBackend != VideoEncoderBackend.CpuSoftware &&
                    !FfmpegHardwareEncoders.IsHardwareCodec(settings.VideoCodec))
                {
                    hwCaps = await FfmpegHardwareEncoders.ProbeCapabilitiesAsync(ffmpegPath, cancellationToken);
                }

                var videoSettings = settings.ToVideoExportSettings(hwCaps);
                if (settings.PreferNativeLibavEncoder && LibavNativeVideoEncoder.IsAvailableFor(videoSettings))
                {
                    var nativeEncoder = new LibavNativeVideoEncoder();
                    try
                    {
                        await nativeEncoder.BeginAsync(videoSettings, cancellationToken);
                        videoEncoder = nativeEncoder;
                        resolvedCodec = $"{nativeEncoder.ResolvedVideoCodec ?? videoSettings.VideoCodec} (native libav)";
                    }
                    catch (Exception)
                    {
                        await nativeEncoder.DisposeAsync();
                        videoEncoder = null;
                    }
                }

                if (videoEncoder is null)
                {
                    var cliEncoder = new FfmpegCliVideoEncoder(settings.FfmpegExecutablePath);
                    await cliEncoder.BeginAsync(videoSettings, cancellationToken);
                    videoEncoder = cliEncoder;
                    resolvedCodec = cliEncoder.ResolvedVideoCodec ?? videoSettings.VideoCodec;
                }

                if (settings.UseAsyncPipeline)
                {
                    var activeEncoder = videoEncoder;
                    videoQueue = new AsyncFrameExportQueue<byte[]>(
                        capacity: settings.AsyncQueueCapacity,
                        workerCount: 1, // Strict frame order required for FFmpeg rawvideo stdin pipe.
                        consumer: (rawBytes, ct) => activeEncoder.WriteRgbaFrameAsync(rawBytes, ct),
                        cancellationToken: cancellationToken);
                }
            }
            else if (settings.IsImageSequence)
            {
                var firstFramePath = settings.ResolveSequenceFramePath(1);
                var dir = Path.GetDirectoryName(firstFramePath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                if (settings.UseAsyncPipeline)
                {
                    var imageWorkers = Math.Clamp(System.Environment.ProcessorCount / 2, 2, 6);
                    imageQueue = new AsyncFrameExportQueue<(Image Image, string FramePath, bool IsExr)>(
                        capacity: settings.AsyncQueueCapacity,
                        workerCount: imageWorkers,
                        consumer: (item, _) =>
                        {
                            try
                            {
                                SaveSequenceImage(item.Image, item.FramePath, item.IsExr);
                            }
                            finally
                            {
                                item.Image.Dispose();
                            }

                            return ValueTask.CompletedTask;
                        },
                        onDiscard: item => item.Image.Dispose(),
                        cancellationToken: cancellationToken);
                }
            }

            // Resolve the live World3D via FindWorld3D() because SceneViewport uses own_world_3d = true
            // (for which Viewport.World3D is null; using World3D directly caused captureViewport to render
            // the empty root window world with Godot's solid grey default clear color).
            var sourceWorld = _sourceSceneViewport.FindWorld3D() ?? _sourceSceneViewport.World3D;

            // Offscreen SubViewport sharing the exact same World3D (characters, lights, sky, floor)
            // so export resolution is independent of editor window layout.
            captureViewport = new SubViewport
            {
                Name = "DeterministicExportViewport",
                OwnWorld3D = false,
                World3D = sourceWorld,
                Size = new Vector2I(settings.Width, settings.Height),
                UseHdr2D = isExr,
                Msaa3D = _sourceSceneViewport.Msaa3D,
                ScreenSpaceAA = _sourceSceneViewport.ScreenSpaceAA,
                Scaling3DMode = _sourceSceneViewport.Scaling3DMode,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
                RenderTargetClearMode = SubViewport.ClearMode.Always,
                HandleInputLocally = false
            };

            captureCamera = new Camera3D
            {
                Name = "DeterministicExportCamera",
                Current = true,
                Attributes = _sourceCamera.Attributes,
                Environment = _sourceCamera.Environment,
                CullMask = _sourceCamera.CullMask
            };
            captureViewport.AddChild(captureCamera);
            _hostNode.AddChild(captureViewport);
            captureCamera.MakeCurrent();

            if (!isHeadlessDisplay)
                await _hostNode.ToSignal(_hostNode.GetTree(), SceneTree.SignalName.ProcessFrame);

            for (var i = 0; i < schedule.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var step = schedule[i];

                // Two-pass deterministic scene evaluation (poses skeletons -> extracts Head/Chest anchors -> frames camera).
                var pass1 = timeline.Evaluate(step.TimeSeconds);
                _propStage?.ApplyEvaluatedTransforms(pass1);
                _sceneryStage?.ApplyEvaluatedTransforms(pass1);
                var liveAnchors = _characterStage.ApplyCharacterStates(pass1);
                var sample = timeline.Evaluate(step.TimeSeconds, liveAnchors, cameraOverride: settings.CameraOverride);

                var envState = settings.LookbookOverride is LookbookPresetId presetOverride
                    ? EvaluatedEnvironmentState.FromPreset(presetOverride)
                    : sample.Environment;

                if (sample.Camera.IsTrackEnabled && sample.Camera.HasActiveShot)
                    _orbitCamera.ApplyEvaluatedCamera(sample.Camera);

                _lookbookController.Apply(envState, sample.Camera, _characterStage.EnumerateActorMeshes());
                _lightStage?.ApplyEvaluatedLights(sample);
                _propStage?.ApplyLookbookStyle(envState);
                _propStage?.ApplyLiquidState(sample.TimeSeconds, liveAnchors);
                _propStage?.ApplyDeformationState(sample, _characterStage.LatestDeformationContacts);
                if (_postFxController is not null)
                {
                    _postFxController.Apply(envState);
                    _postFxController.SyncToExternalViewport(captureViewport);
                }
                if (_customShaderStage is not null)
                {
                    _customShaderStage.Apply(
                        _getProject?.Invoke(),
                        sample.TimeSeconds,
                        _characterStage,
                        _propStage,
                        _sceneryStage);
                    _customShaderStage.SyncPostProcessToExternalViewport(captureViewport);
                }

                captureCamera.GlobalTransform = _sourceCamera.GlobalTransform;
                captureCamera.Fov = _sourceCamera.Fov;
                captureCamera.Near = _sourceCamera.Near;
                captureCamera.Far = _sourceCamera.Far;

                Image? capturedImage = null;
                if (!isHeadlessDisplay)
                {
                    // Wait one scene ProcessFrame so Skeleton3D skinning buffers and Node3D transforms flush,
                    // then wait FramePostDraw so RenderingServer completes the offscreen SubViewport pass.
                    await _hostNode.ToSignal(_hostNode.GetTree(), SceneTree.SignalName.ProcessFrame);
                    await _hostNode.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    capturedImage = captureViewport.GetTexture()?.GetImage();
                }

                if (capturedImage is null || capturedImage.IsEmpty() ||
                    capturedImage.GetWidth() != settings.Width ||
                    capturedImage.GetHeight() != settings.Height)
                {
                    if (!usedDummyFallback)
                    {
                        usedDummyFallback = true;
                        GD.Print("Headless/dummy renderer active without GPU framebuffer; synthesizing deterministic Lookbook frames for export verification.");
                    }

                    capturedImage = SynthesizeDeterministicFallbackFrame(
                        settings.Width,
                        settings.Height,
                        isExr,
                        envState,
                        i,
                        schedule.Count);
                }

                if (settings.IsImageSequence)
                {
                    var framePath = settings.ResolveSequenceFramePath(step.FrameNumberOneBased);
                    if (imageQueue is not null)
                    {
                        // Ownership of capturedImage transfers to the async image worker queue.
                        await imageQueue.EnqueueAsync((capturedImage, framePath, isExr), cancellationToken);
                        capturedImage = null;
                    }
                    else
                    {
                        SaveSequenceImage(capturedImage, framePath, isExr);
                        capturedImage.Dispose();
                        capturedImage = null;
                    }
                }
                else if (videoEncoder is not null)
                {
                    if (capturedImage.GetFormat() != Image.Format.Rgba8)
                        capturedImage.Convert(Image.Format.Rgba8);

                    var rawBytes = capturedImage.GetData();
                    capturedImage.Dispose();
                    capturedImage = null;

                    if (videoQueue is not null)
                        await videoQueue.EnqueueAsync(rawBytes, cancellationToken);
                    else
                        await videoEncoder.WriteRgbaFrameAsync(rawBytes, cancellationToken);
                }
                else
                {
                    capturedImage.Dispose();
                    capturedImage = null;
                }

                framesRendered++;
                var encodedCount = videoQueue?.CompletedCount ?? imageQueue?.CompletedCount ?? framesRendered;
                var elapsedSec = Math.Max(0.001, stopwatch.Elapsed.TotalSeconds);
                var liveFps = (float)(framesRendered / elapsedSec);
                onProgress?.Invoke(new RenderProgressUpdate(
                    framesRendered,
                    schedule.Count,
                    step.TimeSeconds,
                    encodedCount,
                    liveFps,
                    resolvedCodec));
            }

            if (imageQueue is not null)
                await imageQueue.WaitForCompletionAsync();

            if (videoQueue is not null)
                await videoQueue.WaitForCompletionAsync();

            if (videoEncoder is not null)
                await videoEncoder.FinishAsync(cancellationToken);

            stopwatch.Stop();
            return new RenderJobResult
            {
                Succeeded = true,
                Cancelled = false,
                FramesRendered = framesRendered,
                OutputPath = settings.OutputPath,
                UsedHeadlessDummyFallback = usedDummyFallback,
                ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                ActiveVideoCodec = resolvedCodec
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
                UsedHeadlessDummyFallback = usedDummyFallback,
                ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                ActiveVideoCodec = resolvedCodec,
                ErrorMessage = "Render cancelled by user."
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
                UsedHeadlessDummyFallback = usedDummyFallback,
                ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                ActiveVideoCodec = resolvedCodec,
                ErrorMessage = ex.Message
            };
        }
        finally
        {
            // Always stop & drain async workers before tearing down FFmpeg so no worker writes to a disposed encoder.
            if (imageQueue is not null)
                await imageQueue.DisposeAsync();

            if (videoQueue is not null)
                await videoQueue.DisposeAsync();

            if (videoEncoder is not null)
                await videoEncoder.DisposeAsync();

            if (captureViewport is not null)
            {
                if (captureViewport.GetParent() is Node parent)
                    parent.RemoveChild(captureViewport);
                captureViewport.QueueFree();
            }

            if (_transitionGhosts is not null)
                _transitionGhosts.Enabled = priorGhostsEnabled;
            if (_propStage is not null)
                _propStage.ShowAnchorGizmos = priorPropGizmos;
            if (_selectionHighlight is not null)
                _selectionHighlight.Enabled = priorSelectionHighlight;
            if (_pathSplineViewport is not null)
                _pathSplineViewport.Enabled = priorPathSplines;
            if (_lightStage is not null)
                _lightStage.ShowLightGizmos = priorLightGizmos;

            if (liftedRenderCap)
            {
                Engine.MaxFps = priorMaxFps;
                DisplayServer.WindowSetVsyncMode(priorVsyncMode);
            }
        }
    }

    private static void SaveSequenceImage(Image image, string framePath, bool isExr)
    {
        Error saveErr;
        if (isExr)
        {
            if (image.GetFormat() is not (Image.Format.Rgbah or Image.Format.Rgbaf or Image.Format.Rh or Image.Format.Rf))
                image.Convert(Image.Format.Rgbah);
            saveErr = image.SaveExr(framePath);
        }
        else
        {
            if (image.GetFormat() != Image.Format.Rgba8)
                image.Convert(Image.Format.Rgba8);
            saveErr = image.SavePng(framePath);
        }

        if (saveErr != Error.Ok)
            throw new IOException($"Godot failed to save frame '{framePath}' (Error: {saveErr}).");
    }

    private static Image SynthesizeDeterministicFallbackFrame(
        int width,
        int height,
        bool isHdrExr,
        EvaluatedEnvironmentState env,
        int frameIndex,
        int totalFrames)
    {
        var image = Image.CreateEmpty(width, height, useMipmaps: false, isHdrExr ? Image.Format.Rgbah : Image.Format.Rgba8);
        var top = new Color(env.SkyTopColor.R, env.SkyTopColor.G, env.SkyTopColor.B, 1f);
        var horizon = new Color(env.SkyHorizonColor.R, env.SkyHorizonColor.G, env.SkyHorizonColor.B, 1f);
        var accent = new Color(env.KeyLightColor.R, env.KeyLightColor.G, env.KeyLightColor.B, 1f);
        var progressX = totalFrames > 1
            ? (int)MathF.Round((frameIndex / (float)(totalFrames - 1)) * (width - 1))
            : width - 1;

        var bandHeight = Math.Max(1, height / 12);
        for (var y = 0; y < height; y++)
        {
            var t = y / (float)Math.Max(1, height - 1);
            var rowCol = top.Lerp(horizon, t);
            var isBarRow = y >= height - bandHeight;
            for (var x = 0; x < width; x++)
                image.SetPixel(x, y, isBarRow && x <= progressX ? accent : rowCol);
        }

        return image;
    }
}
