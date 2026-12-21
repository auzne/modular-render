using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.App.Viewport;
using ModularRender.Core.Export;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;
using NumMatrix4x4 = System.Numerics.Matrix4x4;
using NumQuaternion = System.Numerics.Quaternion;
using NumVector2 = System.Numerics.Vector2;
using NumVector3 = System.Numerics.Vector3;

namespace ModularRender.App.Export;

/// <summary>
/// Live progress update emitted during deterministic 3D scene sampling &amp; serialization.
/// </summary>
public readonly record struct Scene3DExportProgress(
    int CompletedFrames,
    int TotalFrames,
    string StageMessage);

/// <summary>
/// Summary returned after completing a deterministic 3D scene &amp; animation export.
/// </summary>
public sealed record Scene3DExportResult
{
    public required bool Succeeded { get; init; }
    public required bool Cancelled { get; init; }
    public required int FramesExported { get; init; }
    public required string OutputPath { get; init; }
    public required Scene3DExportFormat Format { get; init; }
    public required Scene3DExportBackend BackendUsed { get; init; }
    public string? SidecarPath { get; init; }
    public double ElapsedSeconds { get; init; }
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Deterministic 3D scene &amp; animation exporter stepping a <see cref="CompiledTimeline"/> across exact fixed
/// timestamps, capturing all characters (including multi-layer animation, root motion, prop steering, Contact IK,
/// multi-character sync, MMD D-bones, Ragdoll, Contact Physics, SpringBone, Soft-Tissue, and BlendShapes),
/// props, sceneries, camera, and lights into glTF 2.0 (<c>.glb</c>/<c>.gltf</c>), OpenUSD (<c>.usda</c>/<c>.usdz</c>),
/// Binary FBX 7.4 (<c>.fbx</c>), optional headless Blender CLI conversion, and optional Step 4.5 sidecars.
/// </summary>
public sealed class Scene3DExporter
{
    private readonly Node _hostNode;
    private readonly Camera3D _sourceCamera;
    private readonly OrbitCameraRig _orbitCamera;
    private readonly CharacterStageController _characterStage;
    private readonly LookbookViewportController _lookbookController;
    private readonly PropStageController? _propStage;
    private readonly SceneryStageController? _sceneryStage;
    private readonly Func<SceneProject>? _getProject;

    public Scene3DExporter(
        Node hostNode,
        Camera3D sourceCamera,
        OrbitCameraRig orbitCamera,
        CharacterStageController characterStage,
        LookbookViewportController lookbookController,
        PropStageController? propStage = null,
        SceneryStageController? sceneryStage = null,
        Func<SceneProject>? getProject = null)
    {
        _hostNode = hostNode ?? throw new ArgumentNullException(nameof(hostNode));
        _sourceCamera = sourceCamera ?? throw new ArgumentNullException(nameof(sourceCamera));
        _orbitCamera = orbitCamera ?? throw new ArgumentNullException(nameof(orbitCamera));
        _characterStage = characterStage ?? throw new ArgumentNullException(nameof(characterStage));
        _lookbookController = lookbookController ?? throw new ArgumentNullException(nameof(lookbookController));
        _propStage = propStage;
        _sceneryStage = sceneryStage;
        _getProject = getProject;
    }

    public async Task<Scene3DExportResult> ExportAsync(
        CompiledTimeline timeline,
        Scene3DExportSettings settings,
        Action<Scene3DExportProgress>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(settings);

        var validationErrors = settings.Validate();
        if (validationErrors.Count > 0)
        {
            return new Scene3DExportResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesExported = 0,
                OutputPath = settings.OutputPath,
                Format = settings.Format,
                BackendUsed = settings.Backend,
                ErrorMessage = string.Join("; ", validationErrors)
            };
        }

        var schedule = RenderExportPlanner.BuildFrameSchedule(timeline.TotalDuration, settings.ToFrameScheduleSettings());
        var isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
        var stopwatch = Stopwatch.StartNew();
        var framesSampled = 0;

        try
        {
            var project = _getProject?.Invoke();
            var sceneName = !string.IsNullOrWhiteSpace(project?.Name) ? project.Name : "ModularRenderScene";

            // 1. Sample the live deterministic scene frame-by-frame into our engine-agnostic IR.
            var (document, liveBindings) = await SampleSceneAsync(
                timeline,
                project,
                sceneName,
                schedule,
                settings,
                isHeadless,
                progress =>
                {
                    framesSampled = progress.CompletedFrames;
                    onProgress?.Invoke(progress);
                },
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            // 2. Write the requested 3D format.
            var outDir = Path.GetDirectoryName(settings.OutputPath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            onProgress?.Invoke(new Scene3DExportProgress(schedule.Count, schedule.Count, $"Writing {settings.Format.ToString().ToUpperInvariant()}..."));
            if (!isHeadless)
                await _hostNode.ToSignal(_hostNode.GetTree(), SceneTree.SignalName.ProcessFrame);

            if (settings.Backend == Scene3DExportBackend.BlenderCli)
            {
                var tempGlbPath = Path.Combine(Path.GetTempPath(), $"mr_blender_bridge_{Guid.NewGuid():N}.glb");
                try
                {
                    WriteGltfFile(document, liveBindings, settings with { OutputPath = tempGlbPath, Format = Scene3DExportFormat.Glb }, tempGlbPath);
                    onProgress?.Invoke(new Scene3DExportProgress(schedule.Count, schedule.Count, "Running Blender CLI conversion..."));
                    var cliResult = await BlenderCliExporter.ConvertFromGlbAsync(tempGlbPath, settings, cancellationToken);
                    if (!cliResult.Succeeded)
                    {
                        return new Scene3DExportResult
                        {
                            Succeeded = false,
                            Cancelled = false,
                            FramesExported = framesSampled,
                            OutputPath = settings.OutputPath,
                            Format = settings.Format,
                            BackendUsed = settings.Backend,
                            ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                            ErrorMessage = cliResult.ErrorMessage ?? "Blender CLI export failed."
                        };
                    }
                }
                finally
                {
                    try
                    {
                        if (File.Exists(tempGlbPath))
                            File.Delete(tempGlbPath);
                    }
                    catch (Exception)
                    {
                        // Ignore temp cleanup failure.
                    }
                }
            }
            else
            {
                switch (settings.Format)
                {
                    case Scene3DExportFormat.Glb:
                    case Scene3DExportFormat.Gltf:
                        WriteGltfFile(document, liveBindings, settings, settings.OutputPath);
                        break;

                    case Scene3DExportFormat.Usda:
                    case Scene3DExportFormat.Usdz:
                        await Task.Run(() => UsdSceneWriter.WriteToFile(document, settings), cancellationToken);
                        break;

                    case Scene3DExportFormat.Fbx:
                        await Task.Run(() => FbxBinarySceneWriter.WriteToFile(document, settings), cancellationToken);
                        break;

                    default:
                        throw new NotSupportedException($"Unsupported 3D export format '{settings.Format}'.");
                }
            }

            string? sidecarPath = null;
            if (settings.WriteSidecarManifest)
            {
                sidecarPath = SceneExportSidecarWriter.WriteSidecarFile(document, settings);
            }

            return new Scene3DExportResult
            {
                Succeeded = true,
                Cancelled = false,
                FramesExported = framesSampled,
                OutputPath = settings.OutputPath,
                Format = settings.Format,
                BackendUsed = settings.Backend,
                SidecarPath = sidecarPath,
                ElapsedSeconds = stopwatch.Elapsed.TotalSeconds
            };
        }
        catch (OperationCanceledException)
        {
            return new Scene3DExportResult
            {
                Succeeded = false,
                Cancelled = true,
                FramesExported = framesSampled,
                OutputPath = settings.OutputPath,
                Format = settings.Format,
                BackendUsed = settings.Backend,
                ElapsedSeconds = stopwatch.Elapsed.TotalSeconds
            };
        }
        catch (Exception ex)
        {
            return new Scene3DExportResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesExported = framesSampled,
                OutputPath = settings.OutputPath,
                Format = settings.Format,
                BackendUsed = settings.Backend,
                ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                ErrorMessage = ex.Message
            };
        }
    }

    // --- Step 1: Deterministic Scene Sampling ---

    private sealed class LiveExportBindings
    {
        public List<LiveActorBinding> Actors { get; } = [];
        public List<LiveObjectBinding> Objects { get; } = [];
    }

    private sealed record LiveActorBinding(
        CharacterTrack Track,
        LoadedCharacterRig Rig,
        IReadOnlyList<MeshInstance3D> Meshes);

    private sealed record LiveObjectBinding(
        string Id,
        string Name,
        ExportObjectKind Kind,
        Node3D RootNode,
        Node3D MeshRoot,
        SceneProp? SourceProp = null,
        ObjectDeformationController? DeformationController = null)
    {
        public List<MeshInstance3D> SampledMeshes { get; } = [];
        public List<float[][]> AuthoredBlendCurves { get; } = [];
        public IReadOnlyList<DeformationExportCluster> SynthesizedDeformClusters { get; set; } = [];
        public EvaluatedPropDeformation? ReferenceDeformation { get; set; }
        public float PeakIndentMeters { get; set; }
    }

    private async Task<(SceneExportDocument Document, LiveExportBindings Bindings)> SampleSceneAsync(
        CompiledTimeline timeline,
        SceneProject? project,
        string sceneName,
        IReadOnlyList<RenderFrameStep> schedule,
        Scene3DExportSettings settings,
        bool isHeadless,
        Action<Scene3DExportProgress>? onProgress,
        CancellationToken cancellationToken)
    {
        var frameCount = schedule.Count;
        var frameTimes = new float[frameCount];
        for (var i = 0; i < frameCount; i++)
            frameTimes[i] = schedule[i].TimeSeconds;

        var bindings = new LiveExportBindings();
        if (settings.IncludeCharacters)
        {
            foreach (var actor in _characterStage.EnumerateExportActors())
                bindings.Actors.Add(new LiveActorBinding(actor.Track, actor.Rig, actor.Meshes));
        }

        if (settings.IncludeProps && _propStage is not null)
        {
            foreach (var (prop, rootNode, meshRoot) in _propStage.EnumerateExportProps())
            {
                if (prop.Visible)
                {
                    _propStage.TryGetDeformationController(prop.PropId, out var deformCtrl);
                    bindings.Objects.Add(new LiveObjectBinding(
                        prop.PropId,
                        prop.DisplayName,
                        ExportObjectKind.Prop,
                        rootNode,
                        meshRoot,
                        prop,
                        deformCtrl));
                }
            }
        }

        if (settings.IncludeScenery && _sceneryStage is not null)
        {
            foreach (var (scenery, rootNode) in _sceneryStage.EnumerateExportSceneries())
            {
                if (scenery.Visible)
                    bindings.Objects.Add(new LiveObjectBinding(scenery.SceneryId, scenery.DisplayName, ExportObjectKind.Scenery, rootNode, rootNode));
            }
        }

        if (settings.IncludeReferenceFloor && _sceneryStage?.ReferenceFloor is MeshInstance3D floor && GodotObject.IsInstanceValid(floor))
        {
            bindings.Objects.Add(new LiveObjectBinding("reference_floor", "ReferenceFloor", ExportObjectKind.ReferenceFloor, floor, floor));
        }

        // Pre-allocate per-frame animation buffers.
        var actorRootFrames = bindings.Actors.Select(_ => new ExportTransformSample[frameCount]).ToList();
        var actorBoneFrames = bindings.Actors
            .Select(a => new ExportTransformSample[frameCount][])
            .ToList();

        // Track blendshape curves per (actorIndex, meshIndex, blendShapeIndex).
        var actorMeshBlendCurves = new List<List<float[][]>>(bindings.Actors.Count);
        foreach (var actor in bindings.Actors)
        {
            var meshList = new List<float[][]>(actor.Meshes.Count);
            foreach (var mi in actor.Meshes)
            {
                var bsCount = settings.IncludeBlendShapes && GodotObject.IsInstanceValid(mi) ? mi.GetBlendShapeCount() : 0;
                var curves = new float[bsCount][];
                for (var b = 0; b < bsCount; b++)
                    curves[b] = new float[frameCount];
                meshList.Add(curves);
            }
            actorMeshBlendCurves.Add(meshList);
        }

        var objectFrames = bindings.Objects.Select(_ => new ExportTransformSample[frameCount]).ToList();
        var objectDeformFrames = new List<EvaluatedPropDeformation[]?>(bindings.Objects.Count);
        for (var o = 0; o < bindings.Objects.Count; o++)
        {
            var binding = bindings.Objects[o];
            CollectVisibleMeshes(binding.MeshRoot, binding.SampledMeshes);
            foreach (var mi in binding.SampledMeshes)
            {
                var bsCount = settings.IncludeBlendShapes && GodotObject.IsInstanceValid(mi) ? mi.GetBlendShapeCount() : 0;
                var curves = new float[bsCount][];
                for (var b = 0; b < bsCount; b++)
                    curves[b] = new float[frameCount];
                binding.AuthoredBlendCurves.Add(curves);
            }

            objectDeformFrames.Add(binding.SourceProp?.Deformation?.Enabled == true && binding.DeformationController is not null
                ? new EvaluatedPropDeformation[frameCount]
                : null);
        }
        var cameraFrames = settings.IncludeCamera ? new ExportCameraFrameSample[frameCount] : [];
        var keyLightFrames = settings.IncludeLights ? new ExportLightFrameSample[frameCount] : [];
        var fillLightFrames = settings.IncludeLights ? new ExportLightFrameSample[frameCount] : [];
        var rimLightFrames = settings.IncludeLights ? new ExportLightFrameSample[frameCount] : [];
        var customLights = settings.IncludeLights && project is not null ? project.Lights : [];
        var customLightFrames = new ExportLightFrameSample[customLights.Count][];
        for (var l = 0; l < customLights.Count; l++)
            customLightFrames[l] = new ExportLightFrameSample[frameCount];

        var postFxFrames = new ExportPostFxFrameSample[frameCount];
        EvaluatedEnvironmentState? capturedEnv = null;

        // Evaluate frame 0..N-1 deterministically.
        for (var f = 0; f < frameCount; f++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var step = schedule[f];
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
            _propStage?.ApplyLookbookStyle(envState);
            _propStage?.ApplyLiquidState(sample.TimeSeconds, liveAnchors);
            _propStage?.ApplyDeformationState(sample, _characterStage.LatestDeformationContacts);
            capturedEnv ??= envState;
            postFxFrames[f] = new ExportPostFxFrameSample(
                step.TimeSeconds,
                envState.Exposure,
                envState.GlowIntensity,
                envState.BloomThreshold,
                envState.VignetteIntensity,
                envState.VignetteSoftness,
                envState.DofBlurAmount,
                envState.LutIntensity);

            // Sample characters (root transform, all bone local TRS poses, all blendshape weights)
            for (var a = 0; a < bindings.Actors.Count; a++)
            {
                var binding = bindings.Actors[a];
                actorRootFrames[a][f] = ToExportTransform(binding.Rig.RootNode.Transform);

                var skel = binding.Rig.Skeleton;
                var boneCount = skel.GetBoneCount();
                var poses = new ExportTransformSample[boneCount];
                for (var b = 0; b < boneCount; b++)
                {
                    var pos = skel.GetBonePosePosition(b);
                    var rot = skel.GetBonePoseRotation(b);
                    var scl = skel.GetBonePoseScale(b);
                    poses[b] = new ExportTransformSample(
                        new NumVector3(pos.X, pos.Y, pos.Z),
                        new NumQuaternion(rot.X, rot.Y, rot.Z, rot.W),
                        new NumVector3(scl.X, scl.Y, scl.Z));
                }
                actorBoneFrames[a][f] = poses;

                if (settings.IncludeBlendShapes)
                {
                    for (var m = 0; m < binding.Meshes.Count; m++)
                    {
                        var mi = binding.Meshes[m];
                        var curves = actorMeshBlendCurves[a][m];
                        for (var bs = 0; bs < curves.Length; bs++)
                            curves[bs][f] = mi.GetBlendShapeValue(bs);
                    }
                }
            }

            // Sample props, sceneries, floor (transforms + authored BlendShapes + deterministic deformation states)
            for (var o = 0; o < bindings.Objects.Count; o++)
            {
                var objBinding = bindings.Objects[o];
                objectFrames[o][f] = ToExportTransform(objBinding.RootNode.Transform);

                if (settings.IncludeBlendShapes)
                {
                    for (var m = 0; m < objBinding.SampledMeshes.Count; m++)
                    {
                        var mi = objBinding.SampledMeshes[m];
                        var curves = objBinding.AuthoredBlendCurves[m];
                        if (!GodotObject.IsInstanceValid(mi))
                            continue;
                        for (var bs = 0; bs < curves.Length; bs++)
                            curves[bs][f] = mi.GetBlendShapeValue(bs);
                    }
                }

                if (objectDeformFrames[o] is EvaluatedPropDeformation[] defArr && objBinding.DeformationController is not null)
                {
                    var eval = objBinding.DeformationController.LastEvaluation;
                    defArr[f] = eval;
                    if (eval.MaxActiveDepthMeters > objBinding.PeakIndentMeters)
                        objBinding.PeakIndentMeters = eval.MaxActiveDepthMeters;
                }
            }

            // Sample camera
            if (settings.IncludeCamera)
            {
                var camXform = ToExportTransform(_sourceCamera.GlobalTransform);
                var resolvedDofEnabled = envState.DofEnabledOverride ?? sample.Camera.DepthOfFieldEnabled;
                var resolvedFocusDist = envState.DofFocusDistanceOverride ?? sample.Camera.FocusDistance;
                cameraFrames[f] = new ExportCameraFrameSample(
                    camXform.Position,
                    camXform.Rotation,
                    _sourceCamera.Fov,
                    _sourceCamera.Near,
                    _sourceCamera.Far,
                    resolvedDofEnabled,
                    resolvedFocusDist);
            }

            // Sample 3-point lights + placeable custom lights (Point / Spot / Area)
            if (settings.IncludeLights)
            {
                keyLightFrames[f] = SampleLight(_lookbookController.KeyLight);
                fillLightFrames[f] = SampleLight(_lookbookController.FillLight);
                rimLightFrames[f] = SampleLight(_lookbookController.RimLight);

                for (var l = 0; l < customLights.Count; l++)
                {
                    var evalLight = sample.LightsById.TryGetValue(customLights[l].LightId, out var ev)
                        ? ev
                        : SceneLightEvaluator.EvaluateAtTime(customLights[l], step.TimeSeconds);
                    var lt = evalLight.WorldTransform;
                    var q = lt.GetRotationQuaternion();
                    customLightFrames[l][f] = new ExportLightFrameSample(
                        new NumVector3(lt.Position.X, lt.Position.Y, lt.Position.Z),
                        q,
                        evalLight.Color,
                        evalLight.Energy,
                        Enabled: evalLight.Enabled,
                        CastsShadows: evalLight.CastShadows,
                        SpotAngleDegrees: evalLight.Kind == SceneLightKind.Spot ? evalLight.SpotAngleDegrees : null);
                }
            }

            onProgress?.Invoke(new Scene3DExportProgress(f + 1, frameCount, $"Sampling frame {f + 1}/{frameCount}..."));

            // Yield periodically on interactive desktop to keep the progress UI smooth.
            if (!isHeadless && (f == 0 || (f + 1) % 8 == 0))
                await _hostNode.ToSignal(_hostNode.GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        // Re-evaluate frame 0 once so static mesh/material extraction sees initial state cleanly.
        if (frameCount > 1)
        {
            var initPass1 = timeline.Evaluate(schedule[0].TimeSeconds);
            _propStage?.ApplyEvaluatedTransforms(initPass1);
            _sceneryStage?.ApplyEvaluatedTransforms(initPass1);
            var initAnchors = _characterStage.ApplyCharacterStates(initPass1);
            var initSample = timeline.Evaluate(schedule[0].TimeSeconds, initAnchors);
            var initEnv = settings.LookbookOverride is LookbookPresetId initPresetOverride
                ? EvaluatedEnvironmentState.FromPreset(initPresetOverride)
                : initSample.Environment;
            _lookbookController.Apply(initEnv, initSample.Camera, _characterStage.EnumerateActorMeshes());
            _propStage?.ApplyLookbookStyle(initEnv);
            _propStage?.ApplyLiquidState(initSample.TimeSeconds, initAnchors);
            _propStage?.ApplyDeformationState(initSample, _characterStage.LatestDeformationContacts);
        }

        // Synthesize compact spatial deformation morph-target clusters for shader-deformed props.
        var deformableRefs = new List<ExportDeformablePropRef>();
        for (var o = 0; o < bindings.Objects.Count; o++)
        {
            var binding = bindings.Objects[o];
            if (binding.SourceProp?.Deformation is not { Enabled: true } defSettings ||
                binding.DeformationController is null ||
                objectDeformFrames[o] is not EvaluatedPropDeformation[] evalFrames)
            {
                continue;
            }

            var refEval = evalFrames.FirstOrDefault(e => e is { IsActive: true });
            binding.ReferenceDeformation = refEval;
            if (settings.IncludeBlendShapes && binding.DeformationController.IsShaderActive && binding.PeakIndentMeters > 1e-4f)
            {
                binding.SynthesizedDeformClusters = ObjectDeformationSolver.BuildExportClusters(evalFrames);
            }

            deformableRefs.Add(new ExportDeformablePropRef(
                binding.SourceProp.PropId,
                binding.SourceProp.DisplayName,
                binding.SourceProp.Kind,
                defSettings,
                binding.PeakIndentMeters,
                binding.SynthesizedDeformClusters.Count));
        }

        // Extract geometry, materials, and textures into IR (needed for USD, FBX, and Sidecar; lightweight for glTF too).
        var materialTable = new ExportMaterialTable();
        var needsGeometryExtraction = settings.Backend == Scene3DExportBackend.Native &&
                                      settings.Format is Scene3DExportFormat.Usda or Scene3DExportFormat.Usdz or Scene3DExportFormat.Fbx;

        var exportedCharacters = new List<ExportCharacterAsset>(bindings.Actors.Count);
        for (var a = 0; a < bindings.Actors.Count; a++)
        {
            var binding = bindings.Actors[a];
            var skel = binding.Rig.Skeleton;
            var boneCount = skel.GetBoneCount();
            var boneDefs = new List<ExportBoneDefinition>(boneCount);
            var bindMatrices = new NumMatrix4x4[boneCount];

            // Compute skeleton-space bind matrices in topological order.
            var computed = new bool[boneCount];
            NumMatrix4x4 ComputeBindMatrix(int idx)
            {
                if (computed[idx])
                    return bindMatrices[idx];

                var rest = skel.GetBoneRest(idx);
                var localMat = ToNumMatrix4x4(rest);
                var parent = skel.GetBoneParent(idx);
                if (parent >= 0 && parent < boneCount && parent != idx)
                    bindMatrices[idx] = localMat * ComputeBindMatrix(parent);
                else
                    bindMatrices[idx] = localMat;

                computed[idx] = true;
                return bindMatrices[idx];
            }

            for (var b = 0; b < boneCount; b++)
            {
                var rest = skel.GetBoneRest(b);
                var bindMat = ComputeBindMatrix(b);
                if (!NumMatrix4x4.Invert(bindMat, out var invBind))
                    invBind = NumMatrix4x4.Identity;

                boneDefs.Add(new ExportBoneDefinition
                {
                    Name = skel.GetBoneName(b),
                    ParentIndex = skel.GetBoneParent(b),
                    RestLocalTransform = ToExportTransform(rest),
                    BindSkeletonMatrix = bindMat,
                    InverseBindMatrix = invBind
                });
            }

            var skelLocalToChar = ComputeRelativeTransform(binding.Rig.RootNode, skel);
            var exportedMeshes = new List<ExportMeshAsset>();
            if (needsGeometryExtraction)
            {
                for (var m = 0; m < binding.Meshes.Count; m++)
                {
                    var mi = binding.Meshes[m];
                    if (!GodotObject.IsInstanceValid(mi) || !mi.Visible || mi.Mesh is null)
                        continue;

                    var meshLocalToChar = ComputeRelativeTransform(binding.Rig.RootNode, mi);
                    var extracted = ExtractMeshAsset(
                        mi,
                        meshLocalToChar,
                        materialTable,
                        actorMeshBlendCurves[a][m],
                        includeSkinning: true,
                        includeBlendShapes: settings.IncludeBlendShapes,
                        includeTextures: settings.EmbedTextures || settings.Format == Scene3DExportFormat.Usda);
                    if (extracted is not null)
                        exportedMeshes.Add(extracted);
                }
            }
            else
            {
                // Still record lightweight blendshape curves for glTF animation tracks & sidecar counts.
                for (var m = 0; m < binding.Meshes.Count; m++)
                {
                    var mi = binding.Meshes[m];
                    if (!GodotObject.IsInstanceValid(mi) || !mi.Visible || mi.Mesh is null)
                        continue;

                    var bsTargets = new List<ExportBlendShapeTarget>();
                    if (settings.IncludeBlendShapes && mi.Mesh is ArrayMesh arrayMeshMeta)
                    {
                        var curves = actorMeshBlendCurves[a][m];
                        var bsMetaCount = Math.Min(curves.Length, arrayMeshMeta.GetBlendShapeCount());
                        for (var b = 0; b < bsMetaCount; b++)
                        {
                            bsTargets.Add(new ExportBlendShapeTarget
                            {
                                Name = arrayMeshMeta.GetBlendShapeName(b).ToString(),
                                DeltaPositions = [],
                                FrameWeights = curves[b]
                            });
                        }
                    }

                    exportedMeshes.Add(new ExportMeshAsset
                    {
                        Name = mi.Name.ToString(),
                        LocalTransform = ToExportTransform(ComputeRelativeTransform(binding.Rig.RootNode, mi)),
                        Positions = [],
                        Normals = [],
                        Uvs = [],
                        SubMeshes = [],
                        BlendShapes = bsTargets
                    });
                }
            }

            exportedCharacters.Add(new ExportCharacterAsset
            {
                TrackId = binding.Track.TrackId,
                Name = binding.Track.DisplayName,
                RootTransforms = actorRootFrames[a],
                Skeleton = new ExportSkeletonAsset
                {
                    Name = skel.Name.ToString(),
                    LocalTransform = ToExportTransform(skelLocalToChar),
                    Bones = boneDefs,
                    FrameBonePoses = actorBoneFrames[a]
                },
                Meshes = exportedMeshes,
                HiddenMeshParts = binding.Track.HiddenMeshParts.ToArray()
            });
        }

        var exportedObjects = new List<ExportObjectAsset>(bindings.Objects.Count);
        for (var o = 0; o < bindings.Objects.Count; o++)
        {
            var binding = bindings.Objects[o];
            var objMeshes = new List<ExportMeshAsset>();
            if (needsGeometryExtraction)
            {
                for (var m = 0; m < binding.SampledMeshes.Count; m++)
                {
                    var mi = binding.SampledMeshes[m];
                    if (!GodotObject.IsInstanceValid(mi) || mi.Mesh is null)
                        continue;

                    var rel = ComputeRelativeTransform(binding.RootNode, mi);
                    var authoredCurves = m < binding.AuthoredBlendCurves.Count ? binding.AuthoredBlendCurves[m] : null;
                    var extracted = ExtractMeshAsset(
                        mi,
                        rel,
                        materialTable,
                        blendCurves: authoredCurves,
                        includeSkinning: false,
                        includeBlendShapes: settings.IncludeBlendShapes,
                        includeTextures: settings.EmbedTextures || settings.Format == Scene3DExportFormat.Usda);
                    if (extracted is null)
                        continue;

                    if (settings.IncludeBlendShapes &&
                        binding.SynthesizedDeformClusters.Count > 0 &&
                        binding.ReferenceDeformation is EvaluatedPropDeformation refDeform &&
                        binding.DeformationController is not null &&
                        binding.DeformationController.IsTargetDeformableMesh(mi))
                    {
                        var extraTargets = BuildSynthesizedExportBlendShapes(
                            extracted.Positions,
                            rel,
                            refDeform,
                            binding.SynthesizedDeformClusters);
                        if (extraTargets.Count > 0)
                        {
                            var mergedBs = new List<ExportBlendShapeTarget>(extracted.BlendShapes.Count + extraTargets.Count);
                            mergedBs.AddRange(extracted.BlendShapes);
                            mergedBs.AddRange(extraTargets);
                            extracted = extracted with { BlendShapes = mergedBs };
                        }
                    }

                    objMeshes.Add(extracted);
                }

                if (binding.SourceProp?.Kind == ModularRender.Core.Interactions.ScenePropKind.ParticleEmitter)
                {
                    var ps = binding.SourceProp.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes);
                    var sampleTime = MathF.Max(ps.StartTimeSeconds, (schedule[0].TimeSeconds + schedule[^1].TimeSeconds) * 0.5f);
                    var snapMi = ParticleVfxStageNode.BuildExportSnapshotMesh(ps, sampleTime, $"ParticleVfx_{binding.Id}");
                    try
                    {
                        var extractedSnap = ExtractMeshAsset(
                            snapMi,
                            Transform3D.Identity,
                            materialTable,
                            blendCurves: null,
                            includeSkinning: false,
                            includeBlendShapes: false,
                            includeTextures: false);
                        if (extractedSnap is not null)
                            objMeshes.Add(extractedSnap);
                    }
                    finally
                    {
                        snapMi.Free();
                    }
                }
            }

            exportedObjects.Add(new ExportObjectAsset
            {
                Id = binding.Id,
                Name = binding.Name,
                Kind = binding.Kind,
                FrameTransforms = objectFrames[o],
                Meshes = objMeshes
            });
        }

        var lights = new List<ExportLightTrack>();
        if (settings.IncludeLights)
        {
            lights.Add(new ExportLightTrack { Name = "KeyLight", Kind = ExportLightKind.Directional, CastsShadows = _lookbookController.KeyLight.ShadowEnabled, Frames = keyLightFrames });
            lights.Add(new ExportLightTrack { Name = "FillLight", Kind = ExportLightKind.Directional, CastsShadows = false, Frames = fillLightFrames });
            lights.Add(new ExportLightTrack { Name = "RimLight", Kind = ExportLightKind.Directional, CastsShadows = false, Frames = rimLightFrames });

            for (var l = 0; l < customLights.Count; l++)
            {
                var cl = customLights[l];
                var exportKind = cl.Kind switch
                {
                    SceneLightKind.Point => ExportLightKind.Point,
                    SceneLightKind.Spot => ExportLightKind.Spot,
                    SceneLightKind.Area => ExportLightKind.Area,
                    _ => ExportLightKind.Point
                };
                lights.Add(new ExportLightTrack
                {
                    Name = $"CustomLight_{cl.LightId}",
                    Kind = exportKind,
                    CastsShadows = cl.CastShadows,
                    Range = cl.Range,
                    SpotAngleDegrees = cl.SpotAngleDegrees,
                    AreaWidth = cl.AreaWidth,
                    AreaHeight = cl.AreaHeight,
                    ShadowRadius = cl.ShadowRadius,
                    Frames = customLightFrames[l]
                });
            }
        }

        var envMeta = capturedEnv is not null
            ? new ExportEnvironmentMetadata
            {
                ActivePreset = capturedEnv.ActivePreset,
                ActiveTier = capturedEnv.ActiveTier,
                SkyTopColor = capturedEnv.SkyTopColor,
                SkyHorizonColor = capturedEnv.SkyHorizonColor,
                GroundColor = capturedEnv.GroundColor,
                AmbientEnergy = capturedEnv.AmbientEnergy,
                Exposure = capturedEnv.Exposure,
                Contrast = capturedEnv.Contrast,
                Saturation = capturedEnv.Saturation,
                GlowIntensity = capturedEnv.GlowIntensity,
                ShadowsEnabled = capturedEnv.ShadowsEnabled,
                UseToonShading = capturedEnv.UseToonShading,
                CustomSkyboxPath = capturedEnv.CustomSkyboxPath,
                CustomSkyboxRotationDegrees = capturedEnv.CustomSkyboxRotationDegrees,
                CustomSkyboxEnergy = capturedEnv.CustomSkyboxEnergy,
                BloomThreshold = capturedEnv.BloomThreshold,
                VignetteIntensity = capturedEnv.VignetteIntensity,
                VignetteSoftness = capturedEnv.VignetteSoftness,
                LutPreset = capturedEnv.LutPreset,
                LutFilePath = capturedEnv.LutFilePath,
                LutIntensity = capturedEnv.LutIntensity
            }
            : new ExportEnvironmentMetadata();

        var audioRefs = project?.AudioTracks
            .SelectMany(track => track.Clips.Select(clip => new ExportAudioTrackRef(
                track.TrackId,
                $"{track.Name}: {clip.Label}",
                clip.AssetPath,
                clip.StartTime,
                track.Volume * clip.Volume,
                track.Muted)))
            .ToArray() ?? [];

        var shaderRefs = project?.CustomShaders
            .Select(s => new ExportCustomShaderRef(
                s.ShaderId,
                s.DisplayName,
                s.TargetKind,
                s.TargetId,
                s.TargetMeshPart,
                s.PassMode,
                s.Enabled,
                s.ShaderFilePath,
                s.UniformValues))
            .ToArray() ?? [];

        var liquidRefs = project?.Props
            .Where(p => p.Visible && (p.Kind == ModularRender.Core.Interactions.ScenePropKind.LiquidSurface || p.Kind == ModularRender.Core.Interactions.ScenePropKind.LiquidCache))
            .Select(p => new ExportLiquidPropRef(
                p.PropId,
                p.DisplayName,
                p.Kind,
                p.Transform,
                p.LiquidSurface,
                p.LiquidCache))
            .ToArray() ?? [];

        var particleRefs = project?.Props
            .Where(p => p.Visible && p.Kind == ModularRender.Core.Interactions.ScenePropKind.ParticleEmitter)
            .Select(p => new ExportParticlePropRef(
                p.PropId,
                p.DisplayName,
                p.Transform,
                p.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes)))
            .ToArray() ?? [];

        var document = new SceneExportDocument
        {
            SceneName = sceneName,
            FramesPerSecond = settings.FramesPerSecond,
            StartTimeSeconds = schedule[0].TimeSeconds,
            EndTimeSeconds = schedule[^1].TimeSeconds,
            FrameTimes = frameTimes,
            Textures = materialTable.Textures,
            Materials = materialTable.Materials,
            Characters = exportedCharacters,
            Objects = exportedObjects,
            Camera = settings.IncludeCamera ? new ExportCameraTrack { Name = "MainCamera", Frames = cameraFrames } : null,
            Lights = lights,
            Environment = envMeta,
            PostFxFrames = postFxFrames,
            AudioTracks = audioRefs,
            CustomShaders = shaderRefs,
            LiquidProps = liquidRefs,
            DeformableProps = deformableRefs,
            ParticleProps = particleRefs
        };

        return (document, bindings);
    }

    // --- Step 2: Native Godot GltfDocument Export (.glb / .gltf) ---

    private void WriteGltfFile(
        SceneExportDocument document,
        LiveExportBindings bindings,
        Scene3DExportSettings settings,
        string outputPath)
    {
        var exportRoot = new Node3D { Name = SanitizeNodeName(document.SceneName, "Scene") };
        try
        {
            var animPlayer = new AnimationPlayer { Name = "AnimationPlayer", RootNode = new NodePath("..") };
            var anim = new Animation
            {
                Length = MathF.Max(0.001f, document.EndTimeSeconds - document.StartTimeSeconds),
                Step = 1f / Math.Clamp(document.FramesPerSecond, 1, 240)
            };

            var usedTopNames = new HashSet<string>(StringComparer.Ordinal) { "AnimationPlayer" };

            // 1. Characters
            if (settings.IncludeCharacters)
            {
                for (var a = 0; a < bindings.Actors.Count && a < document.Characters.Count; a++)
                {
                    var binding = bindings.Actors[a];
                    var charData = document.Characters[a];
                    var charNodeName = MakeUniqueNodeName(charData.Name, $"Character_{a}", usedTopNames);

                    var charNode = new Node3D
                    {
                        Name = charNodeName,
                        Transform = charData.RootTransforms.Length > 0 ? FromExportTransform(charData.RootTransforms[0]) : Transform3D.Identity
                    };
                    exportRoot.AddChild(charNode);
                    AddTrsTracks(anim, charNodeName, charData.RootTransforms, document);

                    var origSkel = binding.Rig.Skeleton;
                    var exportSkel = new Skeleton3D
                    {
                        Name = "Skeleton",
                        Transform = FromExportTransform(charData.Skeleton.LocalTransform),
                        MotionScale = origSkel.MotionScale
                    };

                    var boneCount = origSkel.GetBoneCount();
                    for (var b = 0; b < boneCount; b++)
                        exportSkel.AddBone(origSkel.GetBoneName(b));
                    for (var b = 0; b < boneCount; b++)
                    {
                        var parent = origSkel.GetBoneParent(b);
                        if (parent >= 0 && parent < boneCount)
                            exportSkel.SetBoneParent(b, parent);
                        exportSkel.SetBoneRest(b, origSkel.GetBoneRest(b));
                    }

                    // Set frame 0 pose
                    if (charData.Skeleton.FrameBonePoses.Count > 0)
                    {
                        var f0 = charData.Skeleton.FrameBonePoses[0];
                        for (var b = 0; b < boneCount && b < f0.Length; b++)
                        {
                            exportSkel.SetBonePosePosition(b, new Vector3(f0[b].Position.X, f0[b].Position.Y, f0[b].Position.Z));
                            exportSkel.SetBonePoseRotation(b, new Quaternion(f0[b].Rotation.X, f0[b].Rotation.Y, f0[b].Rotation.Z, f0[b].Rotation.W));
                            exportSkel.SetBonePoseScale(b, new Vector3(f0[b].Scale.X, f0[b].Scale.Y, f0[b].Scale.Z));
                        }
                    }

                    charNode.AddChild(exportSkel);

                    // Add per-bone baked animation tracks (Skeleton:BoneName)
                    if (document.FrameCount > 0 && boneCount > 0)
                    {
                        var skelTrackBase = $"{charNodeName}/Skeleton";
                        var motionScale = MathF.Abs(exportSkel.MotionScale) > 1e-5f ? exportSkel.MotionScale : 1f;
                        for (var b = 0; b < boneCount; b++)
                        {
                            var boneName = origSkel.GetBoneName(b);
                            var bonePath = $"{skelTrackBase}:{boneName}";
                            var posTrack = anim.AddTrack(Animation.TrackType.Position3D);
                            anim.TrackSetPath(posTrack, bonePath);
                            var rotTrack = anim.AddTrack(Animation.TrackType.Rotation3D);
                            anim.TrackSetPath(rotTrack, bonePath);
                            var sclTrack = anim.AddTrack(Animation.TrackType.Scale3D);
                            anim.TrackSetPath(sclTrack, bonePath);

                            for (var f = 0; f < document.FrameCount; f++)
                            {
                                var t = document.FrameTimes[f] - document.StartTimeSeconds;
                                var pose = charData.Skeleton.FrameBonePoses[f][b];
                                anim.PositionTrackInsertKey(posTrack, t, new Vector3(pose.Position.X / motionScale, pose.Position.Y / motionScale, pose.Position.Z / motionScale));
                                anim.RotationTrackInsertKey(rotTrack, t, new Quaternion(pose.Rotation.X, pose.Rotation.Y, pose.Rotation.Z, pose.Rotation.W));
                                anim.ScaleTrackInsertKey(sclTrack, t, new Vector3(pose.Scale.X, pose.Scale.Y, pose.Scale.Z));
                            }
                        }
                    }

                    // Attach visible character meshes as children of exportSkel (canonical Godot glTF skinning layout)
                    var usedMeshNames = new HashSet<string>(StringComparer.Ordinal);
                    var visibleMeshIndex = 0;
                    for (var m = 0; m < binding.Meshes.Count; m++)
                    {
                        var origMi = binding.Meshes[m];
                        if (!GodotObject.IsInstanceValid(origMi) || !origMi.Visible || origMi.Mesh is null)
                            continue;

                        var meshNodeName = MakeUniqueNodeName(origMi.Name.ToString(), $"Mesh_{m}", usedMeshNames);
                        var exportMi = CloneMeshInstanceForGltf(origMi, meshNodeName, origSkel, isSkinned: origMi.Skin is not null);
                        if (exportMi is null)
                        {
                            visibleMeshIndex++;
                            continue;
                        }

                        exportSkel.AddChild(exportMi);

                        // Add blendshape tracks
                        if (settings.IncludeBlendShapes && visibleMeshIndex < charData.Meshes.Count)
                        {
                            var meshMeta = charData.Meshes[visibleMeshIndex];
                            foreach (var bs in meshMeta.BlendShapes)
                            {
                                if (bs.FrameWeights.Length == 0 || !HasNonZeroValues(bs.FrameWeights))
                                    continue;

                                var bsTrack = anim.AddTrack(Animation.TrackType.BlendShape);
                                anim.TrackSetPath(bsTrack, $"{charNodeName}/Skeleton/{meshNodeName}:{bs.Name}");
                                for (var f = 0; f < document.FrameCount && f < bs.FrameWeights.Length; f++)
                                {
                                    var t = document.FrameTimes[f] - document.StartTimeSeconds;
                                    anim.BlendShapeTrackInsertKey(bsTrack, t, bs.FrameWeights[f]);
                                }
                            }
                        }

                        visibleMeshIndex++;
                    }
                }
            }

            // 2. Props, Scenery & Reference Floor
            for (var o = 0; o < bindings.Objects.Count && o < document.Objects.Count; o++)
            {
                var binding = bindings.Objects[o];
                var objData = document.Objects[o];
                var objName = MakeUniqueNodeName(objData.Name, $"Object_{o}", usedTopNames);

                var objNode = new Node3D
                {
                    Name = objName,
                    Transform = objData.FrameTransforms.Length > 0 ? FromExportTransform(objData.FrameTransforms[0]) : Transform3D.Identity
                };
                exportRoot.AddChild(objNode);
                AddTrsTracks(anim, objName, objData.FrameTransforms, document);

                var childMeshes = binding.SampledMeshes;
                var usedObjMeshNames = new HashSet<string>(StringComparer.Ordinal);
                if (binding.SourceProp?.Kind == ModularRender.Core.Interactions.ScenePropKind.ParticleEmitter)
                {
                    var ps = binding.SourceProp.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes);
                    var sampleTime = MathF.Max(ps.StartTimeSeconds, (document.StartTimeSeconds + document.EndTimeSeconds) * 0.5f);
                    var snapName = MakeUniqueNodeName($"ParticleVfx_{binding.Id}", $"ParticleVfx_{o}", usedObjMeshNames);
                    objNode.AddChild(ParticleVfxStageNode.BuildExportSnapshotMesh(ps, sampleTime, snapName));
                }

                for (var m = 0; m < childMeshes.Count; m++)
                {
                    var origMi = childMeshes[m];
                    if (!GodotObject.IsInstanceValid(origMi) || origMi.Mesh is null)
                        continue;

                    var meshNodeName = MakeUniqueNodeName(origMi.Name.ToString(), $"Mesh_{m}", usedObjMeshNames);
                    var synthClusters = settings.IncludeBlendShapes &&
                                        binding.SynthesizedDeformClusters.Count > 0 &&
                                        binding.ReferenceDeformation is not null &&
                                        binding.DeformationController?.IsTargetDeformableMesh(origMi) == true
                        ? binding.SynthesizedDeformClusters
                        : null;

                    var exportMi = synthClusters is not null
                        ? CloneMeshInstanceForGltfWithDeformation(
                            origMi,
                            meshNodeName,
                            binding.RootNode,
                            binding.ReferenceDeformation!,
                            synthClusters)
                        : CloneMeshInstanceForGltf(origMi, meshNodeName, binding.RootNode, isSkinned: false);
                    if (exportMi is null)
                        continue;

                    objNode.AddChild(exportMi);

                    // Emit authored BlendShape curves on prop meshes (e.g. custom deformable furniture).
                    if (settings.IncludeBlendShapes && m < binding.AuthoredBlendCurves.Count && origMi.Mesh is ArrayMesh origPropArr)
                    {
                        var curves = binding.AuthoredBlendCurves[m];
                        var bsCount = Math.Min(curves.Length, origPropArr.GetBlendShapeCount());
                        for (var b = 0; b < bsCount; b++)
                        {
                            if (!HasNonZeroValues(curves[b]))
                                continue;
                            var bsName = origPropArr.GetBlendShapeName(b).ToString();
                            var bsTrack = anim.AddTrack(Animation.TrackType.BlendShape);
                            anim.TrackSetPath(bsTrack, $"{objName}/{meshNodeName}:{bsName}");
                            for (var f = 0; f < document.FrameCount && f < curves[b].Length; f++)
                                anim.BlendShapeTrackInsertKey(bsTrack, document.FrameTimes[f] - document.StartTimeSeconds, curves[b][f]);
                        }
                    }

                    // Emit synthesized deterministic deformation cluster curves for glTF & Blender Cycles parity.
                    if (synthClusters is not null)
                    {
                        for (var c = 0; c < synthClusters.Count; c++)
                        {
                            var cluster = synthClusters[c];
                            if (!HasNonZeroValues(cluster.FrameWeights))
                                continue;
                            var bsTrack = anim.AddTrack(Animation.TrackType.BlendShape);
                            anim.TrackSetPath(bsTrack, $"{objName}/{meshNodeName}:{cluster.Name}");
                            for (var f = 0; f < document.FrameCount && f < cluster.FrameWeights.Length; f++)
                                anim.BlendShapeTrackInsertKey(bsTrack, document.FrameTimes[f] - document.StartTimeSeconds, cluster.FrameWeights[f]);
                        }
                    }
                }
            }

            // 3. Camera
            if (settings.IncludeCamera && document.Camera is not null && document.Camera.Frames.Length > 0)
            {
                var camName = MakeUniqueNodeName(document.Camera.Name, "MainCamera", usedTopNames);
                var f0 = document.Camera.Frames[0];
                var camNode = new Camera3D
                {
                    Name = camName,
                    Transform = FromExportTransform(new ExportTransformSample(f0.Position, f0.Rotation, NumVector3.One)),
                    Fov = f0.VerticalFovDegrees,
                    Near = MathF.Max(0.01f, f0.NearClip),
                    Far = MathF.Max(1f, f0.FarClip)
                };
                exportRoot.AddChild(camNode);

                var camTransforms = document.Camera.Frames
                    .Select(cf => new ExportTransformSample(cf.Position, cf.Rotation, NumVector3.One))
                    .ToArray();
                AddTrsTracks(anim, camName, camTransforms, document, includeScale: false);
            }

            // 4. Directional & Placeable Custom Lights (Point / Spot / Area)
            if (settings.IncludeLights)
            {
                foreach (var light in document.Lights)
                {
                    if (light.Frames.Length == 0)
                        continue;

                    var lightName = MakeUniqueNodeName(light.Name, "SceneLight", usedTopNames);
                    var f0 = light.Frames[0];
                    var initEnergy = f0.Enabled ? MathF.Max(0f, f0.Energy) : 0f;
                    Light3D lightNode = light.Kind switch
                    {
                        ExportLightKind.Point => new OmniLight3D
                        {
                            Name = lightName,
                            OmniRange = MathF.Max(0.1f, light.Range),
                            LightSize = MathF.Max(0f, light.ShadowRadius)
                        },
                        ExportLightKind.Spot => new SpotLight3D
                        {
                            Name = lightName,
                            SpotRange = MathF.Max(0.1f, light.Range),
                            SpotAngle = Math.Clamp(f0.SpotAngleDegrees ?? light.SpotAngleDegrees, 2f, 89f),
                            LightSize = MathF.Max(0f, light.ShadowRadius)
                        },
                        ExportLightKind.Area => new SpotLight3D
                        {
                            Name = lightName,
                            SpotRange = MathF.Max(0.1f, light.Range),
                            SpotAngle = 76f,
                            LightSize = MathF.Max(light.ShadowRadius, MathF.Max(light.AreaWidth, light.AreaHeight) * 0.5f)
                        },
                        _ => new DirectionalLight3D { Name = lightName }
                    };

                    lightNode.Transform = FromExportTransform(new ExportTransformSample(f0.Position, f0.Rotation, NumVector3.One));
                    lightNode.LightColor = new Color(f0.Color.R, f0.Color.G, f0.Color.B);
                    lightNode.LightEnergy = initEnergy;
                    lightNode.ShadowEnabled = f0.CastsShadows ?? light.CastsShadows;
                    exportRoot.AddChild(lightNode);

                    var lightTransforms = light.Frames
                        .Select(lf => new ExportTransformSample(lf.Position, lf.Rotation, NumVector3.One))
                        .ToArray();
                    AddTrsTracks(anim, lightName, lightTransforms, document, includeScale: false);
                }
            }

            if (anim.GetTrackCount() > 0)
            {
                var animLib = new AnimationLibrary();
                animLib.AddAnimation("SceneAnimation", anim);
                animPlayer.AddAnimationLibrary(string.Empty, animLib);
                exportRoot.AddChild(animPlayer);
            }

            var gltfDoc = new GltfDocument
            {
                RootNodeMode = GltfDocument.RootNodeModeEnum.SingleRoot,
                ImageFormat = "PNG"
            };
            var gltfState = new GltfState
            {
                BakeFps = settings.FramesPerSecond,
                SceneName = document.SceneName,
                Copyright = "Exported by Modular Render"
            };

            var appendErr = gltfDoc.AppendFromScene(exportRoot, gltfState);
            if (appendErr != Error.Ok)
                throw new InvalidOperationException($"Godot GltfDocument.AppendFromScene failed (Error: {appendErr}).");

            var writeErr = gltfDoc.WriteToFilesystem(gltfState, outputPath);
            if (writeErr != Error.Ok)
                throw new IOException($"Godot GltfDocument.WriteToFilesystem failed for '{outputPath}' (Error: {writeErr}).");
        }
        finally
        {
            exportRoot.Free();
        }
    }

    private static MeshInstance3D? CloneMeshInstanceForGltf(
        MeshInstance3D origMi,
        string meshNodeName,
        Node3D relativeReferenceParent,
        bool isSkinned)
    {
        if (origMi.Mesh is null)
            return null;

        var surfaceCount = origMi.Mesh.GetSurfaceCount();
        var hiddenCount = 0;
        for (var s = 0; s < surfaceCount; s++)
        {
            if (IsSurfaceHidden(origMi, s))
                hiddenCount++;
        }

        if (surfaceCount > 0 && hiddenCount == surfaceCount)
            return null;

        Mesh exportMesh = origMi.Mesh;
        var keptSurfaceOriginalIndices = new List<int>(surfaceCount);
        if (hiddenCount > 0 && origMi.Mesh is ArrayMesh origArrayMesh)
        {
            // Rebuild an ArrayMesh omitting hidden surfaces so hidden costume parts are excluded cleanly.
            var filtered = new ArrayMesh
            {
                BlendShapeMode = origArrayMesh.BlendShapeMode
            };
            var bsCount = origArrayMesh.GetBlendShapeCount();
            for (var b = 0; b < bsCount; b++)
                filtered.AddBlendShape(origArrayMesh.GetBlendShapeName(b));

            for (var s = 0; s < surfaceCount; s++)
            {
                if (IsSurfaceHidden(origMi, s))
                    continue;
                var arrays = origArrayMesh.SurfaceGetArrays(s);
                var bsArrays = bsCount > 0 ? origArrayMesh.SurfaceGetBlendShapeArrays(s) : null;
                filtered.AddSurfaceFromArrays(origArrayMesh.SurfaceGetPrimitiveType(s), arrays, bsArrays);
                keptSurfaceOriginalIndices.Add(s);
            }

            if (filtered.GetSurfaceCount() == 0)
                return null;
            exportMesh = filtered;
        }
        else
        {
            for (var s = 0; s < surfaceCount; s++)
                keptSurfaceOriginalIndices.Add(s);
        }

        var relTransform = ComputeRelativeTransform(relativeReferenceParent, origMi);
        var exportMi = new MeshInstance3D
        {
            Name = meshNodeName,
            Mesh = exportMesh,
            Transform = isSkinned ? Transform3D.Identity : relTransform
        };

        if (isSkinned && origMi.Skin is not null)
        {
            exportMi.Skin = origMi.Skin;
            exportMi.Skeleton = new NodePath("..");
        }

        for (var newSurf = 0; newSurf < keptSurfaceOriginalIndices.Count; newSurf++)
        {
            var origSurf = keptSurfaceOriginalIndices[newSurf];
            var exportMat = ResolveExportStandardMaterial(origMi, origSurf);
            if (exportMat is not null)
                exportMi.SetSurfaceOverrideMaterial(newSurf, exportMat);
        }

        return exportMi;
    }

    private static MeshInstance3D? CloneMeshInstanceForGltfWithDeformation(
        MeshInstance3D origMi,
        string meshNodeName,
        Node3D propRootNode,
        EvaluatedPropDeformation referenceDeform,
        IReadOnlyList<DeformationExportCluster> clusters)
    {
        if (origMi.Mesh is null || clusters.Count == 0)
            return CloneMeshInstanceForGltf(origMi, meshNodeName, propRootNode, isSkinned: false);

        var surfaceCount = origMi.Mesh.GetSurfaceCount();
        if (surfaceCount == 0)
            return null;

        var relTransform = ComputeRelativeTransform(propRootNode, origMi);
        var det = relTransform.Basis.Determinant();
        if (!float.IsFinite(det) || MathF.Abs(det) < 1e-8f)
            return CloneMeshInstanceForGltf(origMi, meshNodeName, propRootNode, isSkinned: false);
        var propToMesh = relTransform.AffineInverse();

        var existingArrayMesh = origMi.Mesh as ArrayMesh;
        var existingBsCount = existingArrayMesh?.GetBlendShapeCount() ?? 0;

        var rebuilt = new ArrayMesh
        {
            BlendShapeMode = Mesh.BlendShapeMode.Relative
        };

        for (var b = 0; b < existingBsCount; b++)
            rebuilt.AddBlendShape(existingArrayMesh!.GetBlendShapeName(b));
        for (var c = 0; c < clusters.Count; c++)
            rebuilt.AddBlendShape(clusters[c].Name);

        var downProp = new NumVector3(
            referenceDeform.LocalDeformDirection.X,
            referenceDeform.LocalDeformDirection.Y,
            referenceDeform.LocalDeformDirection.Z);
        if (downProp.LengthSquared() < 1e-6f)
            downProp = -NumVector3.UnitY;
        else
            downProp = NumVector3.Normalize(downProp);
        var upProp = -downProp;

        var keptSurfaces = new List<int>(surfaceCount);
        for (var s = 0; s < surfaceCount; s++)
        {
            if (IsSurfaceHidden(origMi, s))
                continue;

            var arrays = origMi.Mesh.SurfaceGetArrays(s);
            if (arrays.Count <= (int)Mesh.ArrayType.Vertex)
                continue;

            var vArr = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            if (vArr is null || vArr.Length == 0)
                continue;

            var blendArrays = new Godot.Collections.Array<Godot.Collections.Array>();
            if (existingBsCount > 0 && existingArrayMesh is not null)
            {
                var origBs = existingArrayMesh.SurfaceGetBlendShapeArrays(s);
                for (var b = 0; b < existingBsCount && b < origBs.Count; b++)
                    blendArrays.Add(origBs[b]);
            }

            for (var c = 0; c < clusters.Count; c++)
            {
                var imp = clusters[c].CanonicalImpulse;
                var deltaVerts = new Vector3[vArr.Length];
                for (var v = 0; v < vArr.Length; v++)
                {
                    var pProp = relTransform * vArr[v];
                    var pPropNum = new NumVector3(pProp.X, pProp.Y, pProp.Z);
                    var h = NumVector3.Dot(pPropNum, upProp);
                    var heightMask = SmoothStep(referenceDeform.MinDeformHeight, referenceDeform.MaxDeformHeight, h);
                    if (heightMask <= 1e-4f)
                        continue;

                    var indent = ObjectDeformationSolver.EvaluateSingleImpulseIndent(pPropNum, downProp, imp, heightMask);
                    if (MathF.Abs(indent) <= 1e-6f)
                        continue;

                    var propDelta = downProp * indent;
                    var meshDelta = propToMesh.Basis * new Vector3(propDelta.X, propDelta.Y, propDelta.Z);
                    deltaVerts[v] = meshDelta;
                }

                var targetArr = new Godot.Collections.Array();
                targetArr.Resize((int)Mesh.ArrayType.Max);
                targetArr[(int)Mesh.ArrayType.Vertex] = deltaVerts;
                if (arrays.Count > (int)Mesh.ArrayType.Normal && arrays[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.PackedVector3Array)
                {
                    var zeroNormals = new Vector3[vArr.Length];
                    targetArr[(int)Mesh.ArrayType.Normal] = zeroNormals;
                }
                if (arrays.Count > (int)Mesh.ArrayType.Tangent && arrays[(int)Mesh.ArrayType.Tangent].VariantType == Variant.Type.PackedFloat32Array)
                {
                    var baseTangents = arrays[(int)Mesh.ArrayType.Tangent].AsFloat32Array();
                    if (baseTangents is { Length: > 0 })
                        targetArr[(int)Mesh.ArrayType.Tangent] = new float[baseTangents.Length];
                }
                blendArrays.Add(targetArr);
            }

            var primType = existingArrayMesh is not null
                ? existingArrayMesh.SurfaceGetPrimitiveType(s)
                : Mesh.PrimitiveType.Triangles;
            rebuilt.AddSurfaceFromArrays(primType, arrays, blendArrays);
            keptSurfaces.Add(s);
        }

        if (rebuilt.GetSurfaceCount() == 0)
            return null;

        var exportMi = new MeshInstance3D
        {
            Name = meshNodeName,
            Mesh = rebuilt,
            Transform = relTransform
        };

        for (var newSurf = 0; newSurf < keptSurfaces.Count; newSurf++)
        {
            var exportMat = ResolveExportStandardMaterial(origMi, keptSurfaces[newSurf]);
            if (exportMat is not null)
                exportMi.SetSurfaceOverrideMaterial(newSurf, exportMat);
        }

        return exportMi;
    }

    private static List<ExportBlendShapeTarget> BuildSynthesizedExportBlendShapes(
        NumVector3[] meshLocalPositions,
        Transform3D meshToPropTransform,
        EvaluatedPropDeformation referenceDeform,
        IReadOnlyList<DeformationExportCluster> clusters)
    {
        var results = new List<ExportBlendShapeTarget>();
        if (meshLocalPositions.Length == 0 || clusters.Count == 0)
            return results;

        var det = meshToPropTransform.Basis.Determinant();
        if (!float.IsFinite(det) || MathF.Abs(det) < 1e-8f)
            return results;
        var propToMesh = meshToPropTransform.AffineInverse();

        var downProp = new NumVector3(
            referenceDeform.LocalDeformDirection.X,
            referenceDeform.LocalDeformDirection.Y,
            referenceDeform.LocalDeformDirection.Z);
        if (downProp.LengthSquared() < 1e-6f)
            downProp = -NumVector3.UnitY;
        else
            downProp = NumVector3.Normalize(downProp);
        var upProp = -downProp;

        for (var c = 0; c < clusters.Count; c++)
        {
            var cluster = clusters[c];
            if (!HasNonZeroValues(cluster.FrameWeights))
                continue;

            var deltas = new NumVector3[meshLocalPositions.Length];
            var hasAnyDelta = false;
            for (var v = 0; v < meshLocalPositions.Length; v++)
            {
                var pLocal = meshLocalPositions[v];
                var pProp = meshToPropTransform * new Vector3(pLocal.X, pLocal.Y, pLocal.Z);
                var pPropNum = new NumVector3(pProp.X, pProp.Y, pProp.Z);
                var h = NumVector3.Dot(pPropNum, upProp);
                var heightMask = SmoothStep(referenceDeform.MinDeformHeight, referenceDeform.MaxDeformHeight, h);
                if (heightMask <= 1e-4f)
                    continue;

                var indent = ObjectDeformationSolver.EvaluateSingleImpulseIndent(pPropNum, downProp, cluster.CanonicalImpulse, heightMask);
                if (MathF.Abs(indent) <= 1e-6f)
                    continue;

                var propDelta = downProp * indent;
                var meshDelta = propToMesh.Basis * new Vector3(propDelta.X, propDelta.Y, propDelta.Z);
                deltas[v] = new NumVector3(meshDelta.X, meshDelta.Y, meshDelta.Z);
                hasAnyDelta = true;
            }

            if (hasAnyDelta)
            {
                results.Add(new ExportBlendShapeTarget
                {
                    Name = cluster.Name,
                    DeltaPositions = deltas,
                    FrameWeights = cluster.FrameWeights
                });
            }
        }

        return results;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        if (MathF.Abs(edge1 - edge0) < 1e-6f)
            return x >= edge1 ? 1f : 0f;
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    private static void AddTrsTracks(
        Animation anim,
        string nodePath,
        ExportTransformSample[] samples,
        SceneExportDocument doc,
        bool includeScale = true)
    {
        if (samples.Length <= 1)
            return;

        var first = samples[0];
        var posVaries = samples.Any(s => NumVector3.DistanceSquared(s.Position, first.Position) > 1e-8f);
        var rotVaries = samples.Any(s => MathF.Abs(NumQuaternion.Dot(s.Rotation, first.Rotation)) < 0.999999f);
        var sclVaries = includeScale && samples.Any(s => NumVector3.DistanceSquared(s.Scale, first.Scale) > 1e-8f);

        if (posVaries)
        {
            var tr = anim.AddTrack(Animation.TrackType.Position3D);
            anim.TrackSetPath(tr, nodePath);
            for (var f = 0; f < samples.Length && f < doc.FrameCount; f++)
            {
                var p = samples[f].Position;
                anim.PositionTrackInsertKey(tr, doc.FrameTimes[f] - doc.StartTimeSeconds, new Vector3(p.X, p.Y, p.Z));
            }
        }

        if (rotVaries)
        {
            var tr = anim.AddTrack(Animation.TrackType.Rotation3D);
            anim.TrackSetPath(tr, nodePath);
            for (var f = 0; f < samples.Length && f < doc.FrameCount; f++)
            {
                var q = samples[f].Rotation;
                anim.RotationTrackInsertKey(tr, doc.FrameTimes[f] - doc.StartTimeSeconds, new Quaternion(q.X, q.Y, q.Z, q.W));
            }
        }

        if (sclVaries)
        {
            var tr = anim.AddTrack(Animation.TrackType.Scale3D);
            anim.TrackSetPath(tr, nodePath);
            for (var f = 0; f < samples.Length && f < doc.FrameCount; f++)
            {
                var s = samples[f].Scale;
                anim.ScaleTrackInsertKey(tr, doc.FrameTimes[f] - doc.StartTimeSeconds, new Vector3(s.X, s.Y, s.Z));
            }
        }
    }

    // --- Mesh & Material Extraction for Native OpenUSD & Binary FBX ---

    private sealed class ExportMaterialTable
    {
        private readonly Dictionary<ulong, int> _textureIdToIndex = [];
        private readonly Dictionary<ulong, int> _materialIdToIndex = [];

        public List<ExportTextureAsset> Textures { get; } = [];
        public List<ExportMaterialAsset> Materials { get; } = [];

        public int GetOrAddMaterial(MeshInstance3D mi, int surfaceIdx, bool includeTextures)
        {
            var stdMat = ResolveExportStandardMaterial(mi, surfaceIdx);
            if (stdMat is null)
                return GetOrAddFallbackMaterial();

            var matInstanceId = stdMat.GetInstanceId();
            if (_materialIdToIndex.TryGetValue(matInstanceId, out var existing))
                return existing;

            var texIndex = -1;
            if (includeTextures && stdMat.AlbedoTexture is Texture2D tex2d)
                texIndex = GetOrAddTexture(tex2d);

            var alphaMode = stdMat.Transparency switch
            {
                BaseMaterial3D.TransparencyEnum.AlphaScissor => ExportAlphaMode.Mask,
                BaseMaterial3D.TransparencyEnum.Alpha or BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass => ExportAlphaMode.Blend,
                _ => ExportAlphaMode.Opaque
            };

            var matIdx = Materials.Count;
            var matName = !string.IsNullOrWhiteSpace(stdMat.ResourceName) ? stdMat.ResourceName : $"Material_{matIdx}";
            Materials.Add(new ExportMaterialAsset
            {
                Id = $"mat_{matIdx}",
                Name = matName,
                BaseColor = new SceneColor(stdMat.AlbedoColor.R, stdMat.AlbedoColor.G, stdMat.AlbedoColor.B),
                Opacity = stdMat.AlbedoColor.A,
                Metallic = stdMat.Metallic,
                Roughness = stdMat.Roughness,
                EmissiveColor = stdMat.EmissionEnabled
                    ? new SceneColor(stdMat.Emission.R, stdMat.Emission.G, stdMat.Emission.B)
                    : new SceneColor(0f, 0f, 0f),
                EmissiveStrength = stdMat.EmissionEnabled ? stdMat.EmissionEnergyMultiplier : 0f,
                DoubleSided = stdMat.CullMode == BaseMaterial3D.CullModeEnum.Disabled,
                AlphaMode = alphaMode,
                AlphaCutoff = stdMat.AlphaScissorThreshold,
                AlbedoTextureIndex = texIndex
            });

            _materialIdToIndex[matInstanceId] = matIdx;
            return matIdx;
        }

        private int GetOrAddTexture(Texture2D tex)
        {
            var texId = tex.GetInstanceId();
            if (_textureIdToIndex.TryGetValue(texId, out var existing))
                return existing;

            var pngBytes = EncodeTextureToPng(tex);
            if (pngBytes.Length == 0)
            {
                _textureIdToIndex[texId] = -1;
                return -1;
            }

            var idx = Textures.Count;
            var name = !string.IsNullOrWhiteSpace(tex.ResourceName)
                ? tex.ResourceName
                : (!string.IsNullOrWhiteSpace(tex.ResourcePath) ? Path.GetFileNameWithoutExtension(tex.ResourcePath) : $"Texture_{idx}");
            Textures.Add(new ExportTextureAsset($"tex_{idx}", name, pngBytes));
            _textureIdToIndex[texId] = idx;
            return idx;
        }

        private int _fallbackIndex = -1;
        private int GetOrAddFallbackMaterial()
        {
            if (_fallbackIndex >= 0)
                return _fallbackIndex;
            _fallbackIndex = Materials.Count;
            Materials.Add(new ExportMaterialAsset
            {
                Id = $"mat_{_fallbackIndex}",
                Name = "DefaultMaterial",
                BaseColor = new SceneColor(0.75f, 0.77f, 0.80f),
                Roughness = 0.65f
            });
            return _fallbackIndex;
        }
    }

    private static ExportMeshAsset? ExtractMeshAsset(
        MeshInstance3D mi,
        Transform3D localTransform,
        ExportMaterialTable materialTable,
        float[][]? blendCurves,
        bool includeSkinning,
        bool includeBlendShapes,
        bool includeTextures)
    {
        var mesh = mi.Mesh;
        if (mesh is null)
            return null;

        var surfaceCount = mesh.GetSurfaceCount();
        if (surfaceCount == 0)
            return null;

        var positions = new List<NumVector3>();
        var normals = new List<NumVector3>();
        var uvs = new List<NumVector2>();
        var subMeshes = new List<ExportSubMesh>();
        var boneIndices4 = new List<int>();
        var boneWeights4 = new List<float>();
        var hasSkinData = false;

        var arrayMeshForBs = mesh as ArrayMesh;
        var bsCount = includeBlendShapes && blendCurves is not null && arrayMeshForBs is not null
            ? Math.Min(arrayMeshForBs.GetBlendShapeCount(), blendCurves.Length)
            : 0;
        var isRelativeBs = arrayMeshForBs is not null && arrayMeshForBs.BlendShapeMode == Mesh.BlendShapeMode.Relative;
        var bsDeltaPositions = new List<NumVector3>[bsCount];
        for (var b = 0; b < bsCount; b++)
            bsDeltaPositions[b] = [];
        Span<(int Bone, float Weight)> weightScratch = stackalloc (int, float)[8];

        for (var s = 0; s < surfaceCount; s++)
        {
            if (IsSurfaceHidden(mi, s))
                continue;

            var arrays = mesh.SurfaceGetArrays(s);
            if (arrays.Count <= (int)Mesh.ArrayType.Vertex)
                continue;

            var vArr = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            if (vArr is null || vArr.Length == 0)
                continue;

            var vertexOffset = positions.Count;
            var vertCount = vArr.Length;
            var nArr = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var uvArr = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
            var idxArr = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();

            for (var i = 0; i < vertCount; i++)
            {
                var p = vArr[i];
                positions.Add(new NumVector3(p.X, p.Y, p.Z));

                if (nArr is not null && i < nArr.Length)
                {
                    var n = nArr[i];
                    normals.Add(new NumVector3(n.X, n.Y, n.Z));
                }
                else
                {
                    normals.Add(NumVector3.UnitY);
                }

                if (uvArr is not null && i < uvArr.Length)
                {
                    var uv = uvArr[i];
                    uvs.Add(new NumVector2(uv.X, uv.Y));
                }
                else
                {
                    uvs.Add(NumVector2.Zero);
                }
            }

            // Indices
            int[] triIndices;
            if (idxArr is not null && idxArr.Length >= 3)
            {
                var triLen = (idxArr.Length / 3) * 3;
                triIndices = new int[triLen];
                for (var i = 0; i < triLen; i++)
                    triIndices[i] = vertexOffset + idxArr[i];
            }
            else
            {
                var triLen = (vertCount / 3) * 3;
                triIndices = new int[triLen];
                for (var i = 0; i < triLen; i++)
                    triIndices[i] = vertexOffset + i;
            }

            var matIdx = materialTable.GetOrAddMaterial(mi, s, includeTextures);
            subMeshes.Add(new ExportSubMesh(matIdx, triIndices));

            // Skinning weights (4 or 8 influences per vertex -> normalized top 4)
            if (includeSkinning)
            {
                var bArr = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
                var wArr = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
                if (bArr is not null && wArr is not null && bArr.Length >= vertCount * 4 && wArr.Length >= vertCount * 4)
                {
                    hasSkinData = true;
                    var stride = bArr.Length / vertCount;
                    if (stride != 4 && stride != 8)
                        stride = 4;

                    for (var v = 0; v < vertCount; v++)
                    {
                        var baseOff = v * stride;
                        if (stride == 4)
                        {
                            var w0 = wArr[baseOff];
                            var w1 = wArr[baseOff + 1];
                            var w2 = wArr[baseOff + 2];
                            var w3 = wArr[baseOff + 3];
                            var sum = w0 + w1 + w2 + w3;
                            var inv = sum > 1e-6f ? 1f / sum : 0f;
                            boneIndices4.Add(bArr[baseOff]);
                            boneIndices4.Add(bArr[baseOff + 1]);
                            boneIndices4.Add(bArr[baseOff + 2]);
                            boneIndices4.Add(bArr[baseOff + 3]);
                            boneWeights4.Add(w0 * inv);
                            boneWeights4.Add(w1 * inv);
                            boneWeights4.Add(w2 * inv);
                            boneWeights4.Add(w3 * inv);
                        }
                        else
                        {
                            // Keep top 4 weights out of 8 and re-normalize.
                            for (var k = 0; k < 8; k++)
                                weightScratch[k] = (bArr[baseOff + k], wArr[baseOff + k]);
                            // Partial selection sort for top 4
                            for (var i = 0; i < 4; i++)
                            {
                                var best = i;
                                for (var j = i + 1; j < 8; j++)
                                {
                                    if (weightScratch[j].Weight > weightScratch[best].Weight)
                                        best = j;
                                }
                                if (best != i)
                                    (weightScratch[i], weightScratch[best]) = (weightScratch[best], weightScratch[i]);
                            }

                            var sum = weightScratch[0].Weight + weightScratch[1].Weight + weightScratch[2].Weight + weightScratch[3].Weight;
                            var inv = sum > 1e-6f ? 1f / sum : 0f;
                            for (var k = 0; k < 4; k++)
                            {
                                boneIndices4.Add(weightScratch[k].Bone);
                                boneWeights4.Add(weightScratch[k].Weight * inv);
                            }
                        }
                    }
                }
                else
                {
                    for (var v = 0; v < vertCount; v++)
                    {
                        boneIndices4.Add(0); boneIndices4.Add(0); boneIndices4.Add(0); boneIndices4.Add(0);
                        boneWeights4.Add(0f); boneWeights4.Add(0f); boneWeights4.Add(0f); boneWeights4.Add(0f);
                    }
                }
            }

            // BlendShape delta arrays per surface
            if (bsCount > 0)
            {
                var bsArrays = mesh.SurfaceGetBlendShapeArrays(s);
                for (var b = 0; b < bsCount; b++)
                {
                    Vector3[]? bsVerts = null;
                    if (b < bsArrays.Count)
                    {
                        var singleBsArr = bsArrays[b];
                        if (singleBsArr is not null && singleBsArr.Count > (int)Mesh.ArrayType.Vertex)
                            bsVerts = singleBsArr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                    }

                    for (var v = 0; v < vertCount; v++)
                    {
                        if (bsVerts is not null && v < bsVerts.Length)
                        {
                            var bv = bsVerts[v];
                            if (isRelativeBs)
                            {
                                bsDeltaPositions[b].Add(new NumVector3(bv.X, bv.Y, bv.Z));
                            }
                            else
                            {
                                var baseP = vArr[v];
                                bsDeltaPositions[b].Add(new NumVector3(bv.X - baseP.X, bv.Y - baseP.Y, bv.Z - baseP.Z));
                            }
                        }
                        else
                        {
                            bsDeltaPositions[b].Add(NumVector3.Zero);
                        }
                    }
                }
            }
        }

        if (positions.Count == 0 || subMeshes.Count == 0)
            return null;

        var blendShapes = new List<ExportBlendShapeTarget>();
        if (bsCount > 0 && blendCurves is not null && arrayMeshForBs is not null)
        {
            for (var b = 0; b < bsCount; b++)
            {
                var deltas = bsDeltaPositions[b];
                var hasDelta = deltas.Any(d => d.LengthSquared() > 1e-10f);
                if (!hasDelta)
                    continue;

                blendShapes.Add(new ExportBlendShapeTarget
                {
                    Name = arrayMeshForBs.GetBlendShapeName(b).ToString(),
                    DeltaPositions = deltas.ToArray(),
                    FrameWeights = blendCurves[b]
                });
            }
        }

        return new ExportMeshAsset
        {
            Name = mi.Name.ToString(),
            LocalTransform = ToExportTransform(localTransform),
            Positions = positions.ToArray(),
            Normals = normals.ToArray(),
            Uvs = uvs.ToArray(),
            SubMeshes = subMeshes,
            SkinBinding = hasSkinData ? new ExportSkinBinding(boneIndices4.ToArray(), boneWeights4.ToArray()) : null,
            BlendShapes = blendShapes
        };
    }

    private static bool IsSurfaceHidden(MeshInstance3D mi, int surfaceIdx)
    {
        if (LoadedCharacterRig.IsHiddenSurfaceMaterial(mi.MaterialOverride))
            return true;
        if (surfaceIdx >= 0 && surfaceIdx < mi.GetSurfaceOverrideMaterialCount() &&
            LoadedCharacterRig.IsHiddenSurfaceMaterial(mi.GetSurfaceOverrideMaterial(surfaceIdx)))
        {
            return true;
        }
        return false;
    }

    private static StandardMaterial3D? ResolveExportStandardMaterial(MeshInstance3D mi, int surfaceIdx)
    {
        Material? mat = mi.MaterialOverride;
        if (mat is null && surfaceIdx >= 0 && surfaceIdx < mi.GetSurfaceOverrideMaterialCount())
            mat = mi.GetSurfaceOverrideMaterial(surfaceIdx);
        if (mat is null && mi.Mesh is not null && surfaceIdx >= 0 && surfaceIdx < mi.Mesh.GetSurfaceCount())
            mat = mi.Mesh.SurfaceGetMaterial(surfaceIdx);

        if (mat is StandardMaterial3D std)
            return std;

        // If a ShaderMaterial (e.g., Lookbook Anime Cel or Custom Shader) is overriding a StandardMaterial3D,
        // fall back to the underlying surface StandardMaterial3D or synthesize one from common shader parameters.
        if (mi.Mesh is not null && surfaceIdx >= 0 && surfaceIdx < mi.Mesh.GetSurfaceCount() &&
            mi.Mesh.SurfaceGetMaterial(surfaceIdx) is StandardMaterial3D baseStd)
        {
            return baseStd;
        }

        if (mat is ShaderMaterial sm)
        {
            var synthesized = new StandardMaterial3D { Roughness = 0.65f };

            var colParam = sm.GetShaderParameter("u_albedo_color");
            if (colParam.VariantType != Variant.Type.Color)
                colParam = sm.GetShaderParameter("albedo_color");
            if (colParam.VariantType != Variant.Type.Color)
                colParam = sm.GetShaderParameter("base_color");
            if (colParam.VariantType == Variant.Type.Color)
                synthesized.AlbedoColor = colParam.AsColor();

            var texParam = sm.GetShaderParameter("u_albedo_texture");
            if (texParam.VariantType != Variant.Type.Object)
                texParam = sm.GetShaderParameter("albedo_texture");
            if (texParam.VariantType == Variant.Type.Object && texParam.AsGodotObject() is Texture2D tex)
                synthesized.AlbedoTexture = tex;

            var roughParam = sm.GetShaderParameter("u_roughness");
            if (roughParam.VariantType is Variant.Type.Float or Variant.Type.Int)
                synthesized.Roughness = Math.Clamp((float)roughParam.AsDouble(), 0f, 1f);

            var metalParam = sm.GetShaderParameter("u_metallic");
            if (metalParam.VariantType is Variant.Type.Float or Variant.Type.Int)
                synthesized.Metallic = Math.Clamp((float)metalParam.AsDouble(), 0f, 1f);

            var emOnParam = sm.GetShaderParameter("u_emission_enabled");
            if (emOnParam.VariantType == Variant.Type.Bool && emOnParam.AsBool())
            {
                synthesized.EmissionEnabled = true;
                var emCol = sm.GetShaderParameter("u_emission_color");
                if (emCol.VariantType == Variant.Type.Color)
                    synthesized.Emission = emCol.AsColor();
                var emEnergy = sm.GetShaderParameter("u_emission_energy");
                if (emEnergy.VariantType is Variant.Type.Float or Variant.Type.Int)
                    synthesized.EmissionEnergyMultiplier = MathF.Max(0f, (float)emEnergy.AsDouble());
            }

            if (sm.HasMeta("orig_cull_disabled") && sm.GetMeta("orig_cull_disabled").AsBool())
                synthesized.CullMode = BaseMaterial3D.CullModeEnum.Disabled;

            return synthesized;
        }

        return null;
    }

    private static byte[] EncodeTextureToPng(Texture2D tex)
    {
        try
        {
            var img = tex.GetImage();
            if (img is null || img.IsEmpty())
                return [];

            var working = img;
            var ownedCopy = false;
            if (working.IsCompressed())
            {
                working = (Image)working.Duplicate();
                ownedCopy = true;
                working.Decompress();
            }

            var png = working.SavePngToBuffer();
            if (ownedCopy)
                working.Dispose();
            return png ?? [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static ExportLightFrameSample SampleLight(DirectionalLight3D light)
    {
        var t = ToExportTransform(light.GlobalTransform);
        return new ExportLightFrameSample(
            t.Position,
            t.Rotation,
            new SceneColor(light.LightColor.R, light.LightColor.G, light.LightColor.B),
            light.LightEnergy);
    }

    private static void CollectVisibleMeshes(Node node, List<MeshInstance3D> output)
    {
        if (node is Node3D n3d && !n3d.Visible)
            return;
        if (node is MeshInstance3D mi && mi.Mesh is not null)
            output.Add(mi);

        foreach (var child in node.GetChildren())
            CollectVisibleMeshes(child, output);
    }

    private static Transform3D ComputeRelativeTransform(Node3D ancestor, Node3D descendant)
    {
        if (ReferenceEquals(ancestor, descendant))
            return Transform3D.Identity;

        var chain = new Stack<Transform3D>();
        Node? cursor = descendant;
        while (cursor is not null && !ReferenceEquals(cursor, ancestor))
        {
            if (cursor is Node3D n3d)
                chain.Push(n3d.Transform);
            cursor = cursor.GetParent();
        }

        var result = Transform3D.Identity;
        while (chain.Count > 0)
            result *= chain.Pop();
        return result;
    }

    private static ExportTransformSample ToExportTransform(Transform3D t)
    {
        var scale = t.Basis.Scale;
        var sx = float.IsFinite(scale.X) && MathF.Abs(scale.X) > 1e-6f ? scale.X : 1f;
        var sy = float.IsFinite(scale.Y) && MathF.Abs(scale.Y) > 1e-6f ? scale.Y : 1f;
        var sz = float.IsFinite(scale.Z) && MathF.Abs(scale.Z) > 1e-6f ? scale.Z : 1f;
        var q = t.Basis.Orthonormalized().GetRotationQuaternion();
        return new ExportTransformSample(
            new NumVector3(t.Origin.X, t.Origin.Y, t.Origin.Z),
            new NumQuaternion(q.X, q.Y, q.Z, q.W),
            new NumVector3(sx, sy, sz));
    }

    private static Transform3D FromExportTransform(ExportTransformSample s)
    {
        var q = new Quaternion(s.Rotation.X, s.Rotation.Y, s.Rotation.Z, s.Rotation.W);
        if (q.LengthSquared() < 1e-12f)
            q = Quaternion.Identity;
        else
            q = q.Normalized();
        var basis = new Basis(q).Scaled(new Vector3(s.Scale.X, s.Scale.Y, s.Scale.Z));
        return new Transform3D(basis, new Vector3(s.Position.X, s.Position.Y, s.Position.Z));
    }

    private static NumMatrix4x4 ToNumMatrix4x4(Transform3D t)
    {
        // Godot Basis.X/Y/Z are column vectors -> row-vector Matrix4x4 stores them in rows 1..3 and Origin in row 4.
        var bx = t.Basis.X;
        var by = t.Basis.Y;
        var bz = t.Basis.Z;
        var o = t.Origin;
        return new NumMatrix4x4(
            bx.X, bx.Y, bx.Z, 0f,
            by.X, by.Y, by.Z, 0f,
            bz.X, bz.Y, bz.Z, 0f,
            o.X,  o.Y,  o.Z,  1f);
    }

    private static bool HasNonZeroValues(float[] values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            if (MathF.Abs(values[i]) > 1e-5f)
                return true;
        }
        return false;
    }

    private static string SanitizeNodeName(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;
        var clean = raw.Replace('/', '_').Replace(':', '_').Replace('@', '_').Replace('"', '_').Trim();
        return clean.Length > 0 ? clean : fallback;
    }

    private static string MakeUniqueNodeName(string? raw, string fallback, HashSet<string> used)
    {
        var baseName = SanitizeNodeName(raw, fallback);
        if (used.Add(baseName))
            return baseName;
        var suffix = 2;
        while (!used.Add($"{baseName}_{suffix}"))
            suffix++;
        return $"{baseName}_{suffix}";
    }
}
