using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Manages 3D studio props (<see cref="SceneProp"/>), deterministic shader-driven
/// <see cref="ScenePropKind.LiquidSurface"/> water/lava surfaces, imported baked
/// <see cref="ScenePropKind.LiquidCache"/> simulations (<c>.glb</c> frame sequences, animated <c>.glb</c>,
/// or Alembic <c>.abc</c> proxies), and optional editor-only spatial <see cref="PropAnchor"/> gizmo markers
/// inside the 3D <see cref="SubViewport"/>.
/// </summary>
public sealed class PropStageController : IDisposable
{
    private const int MaxCachedLiquidFrames = 36;

    private static Shader? _sharedLiquidSurfaceShader;

    private readonly Node3D _propsRoot;
    private readonly Dictionary<string, RuntimeProp> _props = new(StringComparer.Ordinal);
    private readonly StandardMaterial3D _anchorGizmoMaterial;
    private bool _showAnchorGizmos = true;
    private float _lastLiquidTimeSeconds;
    private IReadOnlyDictionary<string, CharacterBoneAnchors>? _lastActorAnchors;
    private TimelineEvaluationSample? _lastDeformSample;
    private IReadOnlyList<DeformationContactPoint>? _lastDeformContacts;

    public PropStageController(Node sceneParent)
    {
        ArgumentNullException.ThrowIfNull(sceneParent);

        _propsRoot = new Node3D { Name = "ScenePropsContainer" };
        sceneParent.AddChild(_propsRoot);

        _anchorGizmoMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.28f, 0.86f, 0.96f, 0.78f),
            EmissionEnabled = true,
            Emission = new Color(0.22f, 0.72f, 0.92f),
            EmissionEnergyMultiplier = 0.85f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };
    }

    public event Action<string>? LoadWarning;

    public bool ShowAnchorGizmos
    {
        get => _showAnchorGizmos;
        set
        {
            _showAnchorGizmos = value;
            foreach (var rp in _props.Values)
                rp.GizmoRoot.Visible = value && rp.Prop.Visible;
        }
    }

    public void Dispose()
    {
        foreach (var rp in _props.Values)
        {
            rp.SphLiquidStageNode?.Dispose();
            rp.SphLiquidStageNode = null;
        }
        _props.Clear();
    }

    /// <summary>
    /// Synchronizes runtime 3D prop nodes with <paramref name="project"/>'s prop list.
    /// </summary>
    public void SyncProps(SceneProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var desiredIds = new HashSet<string>(project.Props.Select(p => p.PropId), StringComparer.Ordinal);
        var removedIds = _props.Keys.Where(id => !desiredIds.Contains(id)).ToArray();

        foreach (var id in removedIds)
        {
            var rp = _props[id];
            DisposeRuntimeProp(rp);
            _props.Remove(id);
        }

        foreach (var prop in project.Props)
        {
            var needsRespawn = !_props.TryGetValue(prop.PropId, out var runtime) ||
                               runtime.Prop.Kind != prop.Kind ||
                               !string.Equals(runtime.Prop.CustomAssetPath, prop.CustomAssetPath, StringComparison.Ordinal) ||
                               (prop.Kind == ScenePropKind.LiquidCache &&
                                (!string.Equals(runtime.Prop.LiquidCache?.SourcePath, prop.LiquidCache?.SourcePath, StringComparison.Ordinal) ||
                                 !string.Equals(runtime.Prop.LiquidCache?.PreviewGlbSequencePath, prop.LiquidCache?.PreviewGlbSequencePath, StringComparison.Ordinal)));

            if (needsRespawn)
            {
                if (runtime is not null)
                    DisposeRuntimeProp(runtime);

                runtime = SpawnRuntimeProp(prop);
                _propsRoot.AddChild(runtime.RootNode);
                _props[prop.PropId] = runtime;
            }

            runtime!.Prop = prop;
            ApplyPropTransformAndVisuals(runtime, prop);
        }

        ApplyLiquidState(_lastLiquidTimeSeconds, _lastActorAnchors);
        ApplyDeformationState(_lastDeformSample, _lastDeformContacts);
    }

    /// <summary>
    /// Applies evaluated per-timestamp transforms (from <see cref="SceneTransformCue"/>s) to all runtime props.
    /// </summary>
    public void ApplyEvaluatedTransforms(TimelineEvaluationSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        foreach (var (propId, rp) in _props)
        {
            var t = sample.PropTransformsById.TryGetValue(propId, out var evalT) ? evalT : rp.Prop.Transform;
            var scale = float.IsFinite(t.Scale) && t.Scale > 0f ? t.Scale : 1f;
            var basis = Basis.FromEuler(
                    new Vector3(Mathf.DegToRad(t.PitchDegrees), Mathf.DegToRad(t.YawDegrees), Mathf.DegToRad(t.RollDegrees)),
                    EulerOrder.Yxz)
                .Scaled(Vector3.One * scale);
            rp.RootNode.Transform = new Transform3D(basis, new Vector3(t.Position.X, t.Position.Y, t.Position.Z));
        }
    }

    /// <summary>
    /// Deterministically updates all <see cref="ScenePropKind.LiquidSurface"/> shaders (time + live
    /// character-proximity ripples) and <see cref="ScenePropKind.LiquidCache"/> baked frames at
    /// explicit timeline timestamp <paramref name="timeSeconds"/>.
    /// </summary>
    public void ApplyLiquidState(
        float timeSeconds,
        IReadOnlyDictionary<string, CharacterBoneAnchors>? actorAnchors = null)
    {
        _lastLiquidTimeSeconds = float.IsFinite(timeSeconds) ? timeSeconds : 0f;
        _lastActorAnchors = actorAnchors;

        var ripplePoints = new Godot.Collections.Array<Vector4>();
        List<Vector3>? actorPositions = null;
        if (actorAnchors is not null && actorAnchors.Count > 0)
        {
            actorPositions = new List<Vector3>(actorAnchors.Count);
            foreach (var anchor in actorAnchors.Values)
            {
                var p = anchor.WorldRootPosition;
                actorPositions.Add(new Vector3(p.X, p.Y, p.Z));
                if (ripplePoints.Count < LiquidShaderGenerator.MaxRippleSources)
                    ripplePoints.Add(new Vector4(p.X, p.Y, p.Z, 1.0f));
            }
        }

        var activeRippleCount = ripplePoints.Count;
        while (ripplePoints.Count < LiquidShaderGenerator.MaxRippleSources)
            ripplePoints.Add(Vector4.Zero);

        foreach (var rp in _props.Values)
        {
            if (rp.Prop.Kind == ScenePropKind.LiquidSurface && rp.LiquidShaderMaterial is not null)
            {
                rp.LiquidShaderMaterial.SetShaderParameter("u_time", _lastLiquidTimeSeconds);
                rp.LiquidShaderMaterial.SetShaderParameter("ripple_count", activeRippleCount);
                rp.LiquidShaderMaterial.SetShaderParameter("ripple_points", ripplePoints);
            }
            else if (rp.Prop.Kind == ScenePropKind.LiquidCache)
            {
                EvaluateLiquidCacheAtTime(rp, _lastLiquidTimeSeconds);
            }
            else if (rp.Prop.Kind == ScenePropKind.ParticleEmitter && rp.ParticleStageNode is not null)
            {
                var ps = rp.Prop.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes);
                rp.ParticleStageNode.EvaluateAtTime(ps, _lastLiquidTimeSeconds, rp.Prop.Visible);
            }
            else if (rp.Prop.Kind == ScenePropKind.SphLiquidVolume && rp.SphLiquidStageNode is not null)
            {
                rp.SphLiquidStageNode.EvaluateAtTime(_lastLiquidTimeSeconds, actorPositions, rp.Prop.Visible);
            }
        }
    }

    /// <summary>
    /// Deterministically evaluates all <see cref="ScenePropKind.ParticleEmitter"/> VFX props at
    /// explicit timeline timestamp <paramref name="timeSeconds"/>.
    /// </summary>
    public void ApplyParticleState(float timeSeconds)
    {
        var safeTime = float.IsFinite(timeSeconds) ? timeSeconds : 0f;
        _lastLiquidTimeSeconds = safeTime;
        foreach (var rp in _props.Values)
        {
            if (rp.Prop.Kind == ScenePropKind.ParticleEmitter && rp.ParticleStageNode is not null)
            {
                var ps = rp.Prop.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes);
                rp.ParticleStageNode.EvaluateAtTime(ps, safeTime, rp.Prop.Visible);
            }
        }
    }

    public bool TryGetParticleActiveCount(string propId, out int activeCount)
    {
        activeCount = 0;
        if (!_props.TryGetValue(propId, out var rp) ||
            rp.Prop.Kind != ScenePropKind.ParticleEmitter ||
            rp.ParticleStageNode is null)
        {
            return false;
        }

        activeCount = rp.ParticleStageNode.LastActiveParticleCount;
        return true;
    }

    /// <summary>
    /// Deterministically updates all deformable studio props (Step 5.2: couches, beds, cushions, chairs,
    /// and custom furniture) via contact-zone BlendShapes and/or vertex-displacement <c>.gdshader</c>
    /// surfaces driven by posed character contact probes and character weight metadata.
    /// </summary>
    public void ApplyDeformationState(
        TimelineEvaluationSample? sample,
        IReadOnlyList<DeformationContactPoint>? contacts)
    {
        _lastDeformSample = sample;
        _lastDeformContacts = contacts;

        foreach (var (propId, rp) in _props)
        {
            if (rp.DeformationController is null ||
                rp.Prop.Kind is ScenePropKind.LiquidSurface or ScenePropKind.LiquidCache or ScenePropKind.ParticleEmitter or ScenePropKind.SphLiquidVolume)
            {
                continue;
            }

            var evalTransform = sample is not null && sample.PropTransformsById.TryGetValue(propId, out var pt)
                ? pt
                : rp.Prop.Transform;
            rp.DeformationController.ApplyDeformation(rp.Prop, evalTransform, contacts);
        }
    }

    public bool TryGetDeformationStatus(string propId, out PropDeformationRuntimeStatus status)
    {
        status = default;
        if (!_props.TryGetValue(propId, out var rp) || rp.DeformationController is null)
            return false;

        status = rp.DeformationController.GetStatus(rp.Prop);
        return true;
    }

    public bool TryGetDeformationController(string propId, out ObjectDeformationController? controller)
    {
        controller = null;
        if (!_props.TryGetValue(propId, out var rp) || rp.DeformationController is null)
            return false;

        controller = rp.DeformationController;
        return true;
    }

    public bool TryGetLiquidCacheStatus(
        string propId,
        out LiquidCacheSequenceInfo sourceInfo,
        out LiquidCacheSequenceInfo? previewInfo)
    {
        sourceInfo = new LiquidCacheSequenceInfo(LiquidCacheFormat.Unknown, string.Empty, [], "No liquid cache assigned");
        previewInfo = null;
        if (!_props.TryGetValue(propId, out var rp) || rp.Prop.Kind != ScenePropKind.LiquidCache)
            return false;

        sourceInfo = rp.LiquidSourceInfo ?? LiquidCacheScanner.InspectSource(rp.Prop.LiquidCache?.SourcePath);
        previewInfo = rp.LiquidPreviewInfo;
        return true;
    }

    public bool TryGetWorldBounds(string propId, out Aabb worldBounds)
    {
        worldBounds = default;
        if (!_props.TryGetValue(propId, out var rp) || !rp.Prop.Visible)
            return false;

        if (rp.Prop.Kind == ScenePropKind.ParticleEmitter)
        {
            var ps = rp.Prop.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes);
            var (min, max) = ParticleVfxEvaluator.ComputeEmitterLocalBounds(ps);
            var localAabb = new Aabb(
                new Vector3(min.X, min.Y, min.Z),
                new Vector3(max.X - min.X, max.Y - min.Y, max.Z - min.Z));
            worldBounds = rp.RootNode.GlobalTransform * localAabb;
            return true;
        }

        return ViewportMeshPickHelper.TryComputeWorldBounds(rp.MeshRoot, out worldBounds);
    }

    public bool TryGetPropMeshes(string propId, out IReadOnlyList<MeshInstance3D> meshes)
    {
        if (!_props.TryGetValue(propId, out var rp) || !GodotObject.IsInstanceValid(rp.MeshRoot))
        {
            meshes = [];
            return false;
        }

        var collected = new List<MeshInstance3D>();
        CollectVisibleMeshesRecursive(rp.MeshRoot, collected);
        meshes = collected;
        return collected.Count > 0;
    }

    public IEnumerable<(SceneProp Prop, Node3D RootNode, Node3D MeshRoot)> EnumerateExportProps()
    {
        foreach (var rp in _props.Values)
        {
            if (GodotObject.IsInstanceValid(rp.RootNode) && GodotObject.IsInstanceValid(rp.MeshRoot))
                yield return (rp.Prop, rp.RootNode, rp.MeshRoot);
        }
    }

    private static void CollectVisibleMeshesRecursive(Node node, List<MeshInstance3D> output)
    {
        if (node is Node3D n3 && !n3.Visible)
            return;

        if (node is MeshInstance3D mi)
            output.Add(mi);

        foreach (var child in node.GetChildren())
            CollectVisibleMeshesRecursive(child, output);
    }

    public bool TryPickProp(Vector3 rayOrigin, Vector3 rayDir, out string propId, out float hitDistance)
    {
        propId = string.Empty;
        hitDistance = float.MaxValue;
        var found = false;

        foreach (var rp in _props.Values)
        {
            if (!rp.Prop.Visible)
                continue;

            if (ViewportMeshPickHelper.TryRayPickHierarchy(rp.MeshRoot, rayOrigin, rayDir, out var dist) &&
                dist < hitDistance)
            {
                hitDistance = dist;
                propId = rp.Prop.PropId;
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// Updates prop material roughness/toon style subtly when Lookbook presets change.
    /// </summary>
    public void ApplyLookbookStyle(EvaluatedEnvironmentState env)
    {
        ArgumentNullException.ThrowIfNull(env);
        var isClay = env.ActivePreset == LookbookPresetId.ClayMannequin;

        foreach (var rp in _props.Values)
        {
            if (rp.Prop.Kind == ScenePropKind.LiquidSurface && rp.LiquidShaderMaterial is not null)
            {
                rp.LiquidShaderMaterial.SetShaderParameter("clay_override", isClay);
                continue;
            }

            if (rp.Prop.Kind == ScenePropKind.LiquidCache)
                continue;

            rp.Material.Roughness = env.UseToonShading ? 0.92f : 0.58f;
            rp.Material.Metallic = env.UseToonShading ? 0.0f : 0.08f;
            rp.Material.DiffuseMode = env.UseToonShading
                ? BaseMaterial3D.DiffuseModeEnum.Toon
                : BaseMaterial3D.DiffuseModeEnum.Burley;

            rp.DeformationController?.SyncLookbookStyle(env, rp.Prop.Color);
        }
    }

    /// <summary>
    /// Builds a standalone 3D preview <see cref="Node3D"/> matching the live stage procedural prop geometry
    /// and anchor gizmos (used by <see cref="ModularRender.App.UI.AssetBrowserPanel"/>).
    /// </summary>
    public static Node3D BuildPropPreviewNode(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);

        var root = new Node3D { Name = $"PreviewProp_{prop.PropId}" };
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(prop.Color.R, prop.Color.G, prop.Color.B, prop.Color.A),
            Roughness = 0.58f,
            Metallic = 0.08f
        };

        var meshRoot = new Node3D { Name = "PropMeshRoot" };
        root.AddChild(meshRoot);
        if (prop.Kind == ScenePropKind.LiquidSurface)
        {
            var ls = prop.LiquidSurface ?? LiquidSurfaceSettings.FromPreset(LiquidSurfacePreset.ClearPool);
            var previewMat = CreateLiquidSurfaceShaderMaterial(ls);
            previewMat.SetShaderParameter("u_time", 1.25f);
            BuildLiquidSurfaceGeometry(meshRoot, previewMat, ls with { WidthMeters = 1.6f, DepthMeters = 1.6f, MeshSubdivisions = 40 });
        }
        else if (prop.Kind == ScenePropKind.ParticleEmitter)
        {
            var ps = prop.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes);
            var previewSettings = ps with
            {
                EmitterSize = new SceneVec3(1.6f, 1.4f, 1.6f),
                ParticleCount = Math.Min(ps.ParticleCount, 180),
                Prewarm = true
            };
            var stageNode = new ParticleVfxStageNode(meshRoot, previewSettings);
            stageNode.EvaluateAtTime(previewSettings, 1.6f, propVisible: true);
        }
        else if (prop.Kind == ScenePropKind.SphLiquidVolume)
        {
            var sph = prop.SphLiquid ?? SphLiquidSettings.FromPreset(SphLiquidPreset.DamBreakSplash);
            var previewSph = sph with
            {
                ParticleCount = Math.Min(sph.ParticleCount, 160),
                DomainWidth = 1.6f,
                DomainHeight = 1.3f,
                DomainDepth = 1.4f,
                ParticleRenderRadius = 0.085f
            };
            using var previewNode = new SphLiquidStageNode(meshRoot, previewSph);
            previewNode.EvaluateAtTime(0.65f, actorWorldPositions: null, propVisible: true);
        }
        else
        {
            BuildPropGeometry(meshRoot, mat, prop);
        }

        var gizmoMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.24f, 0.92f, 0.76f, 0.92f),
            EmissionEnabled = true,
            Emission = new Color(0.16f, 0.74f, 0.62f),
            EmissionEnergyMultiplier = 0.75f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };
        var gizmoRoot = new Node3D { Name = "AnchorGizmos" };
        root.AddChild(gizmoRoot);
        PopulateAnchorGizmos(gizmoRoot, prop, gizmoMat);

        return root;
    }

    /// <summary>
    /// Builds a standalone 3D preview <see cref="Node3D"/> for an imported <c>.glb</c>/<c>.gltf</c>
    /// prop or scenery file, normalized for the Asset Browser preview turntable.
    /// </summary>
    public static Node3D BuildCustomMeshPreviewNode(string assetPath, out Aabb localBounds)
    {
        var root = new Node3D { Name = "PreviewCustomAsset" };
        var loaded = TryLoadGltfMesh(assetPath, onWarning: null);
        if (loaded is not null)
        {
            root.AddChild(loaded);
        }
        else
        {
            var mat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.84f, 0.36f, 0.36f, 0.78f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            };
            AddBox(root, mat, new Vector3(0.55f, 0.55f, 0.55f), new Vector3(0f, 0.275f, 0f));
        }

        if (!ViewportMeshPickHelper.TryComputeLocalBounds(root, out localBounds))
            localBounds = new Aabb(new Vector3(-0.3f, 0f, -0.3f), new Vector3(0.6f, 0.6f, 0.6f));

        return root;
    }

    private void DisposeRuntimeProp(RuntimeProp rp)
    {
        foreach (var frameNode in rp.CachedLiquidFrames.Values)
        {
            if (GodotObject.IsInstanceValid(frameNode))
                frameNode.QueueFree();
        }
        rp.CachedLiquidFrames.Clear();
        rp.LiquidFrameLruOrder.Clear();
        rp.SphLiquidStageNode?.Dispose();
        rp.SphLiquidStageNode = null;

        if (GodotObject.IsInstanceValid(rp.RootNode))
        {
            if (rp.RootNode.GetParent() is Node parent)
                parent.RemoveChild(rp.RootNode);
            rp.RootNode.QueueFree();
        }
    }

    private RuntimeProp SpawnRuntimeProp(SceneProp prop)
    {
        var root = new Node3D { Name = $"Prop_{prop.PropId}" };
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(prop.Color.R, prop.Color.G, prop.Color.B, prop.Color.A),
            Roughness = 0.58f,
            Metallic = 0.08f
        };

        var meshRoot = new Node3D { Name = "PropMeshRoot" };
        root.AddChild(meshRoot);

        ShaderMaterial? liquidShaderMat = null;
        LiquidCacheSequenceInfo? liquidSourceInfo = null;
        LiquidCacheSequenceInfo? liquidPreviewInfo = null;
        AnimationPlayer? liquidAnimPlayer = null;
        string? liquidAnimName = null;
        float liquidAnimDuration = 0f;
        ParticleVfxStageNode? particleStageNode = null;
        SphLiquidStageNode? sphLiquidStageNode = null;

        if (prop.Kind == ScenePropKind.LiquidSurface)
        {
            var ls = prop.LiquidSurface ?? LiquidSurfaceSettings.FromPreset(LiquidSurfacePreset.ClearPool);
            liquidShaderMat = CreateLiquidSurfaceShaderMaterial(ls);
            BuildLiquidSurfaceGeometry(meshRoot, liquidShaderMat, ls);
        }
        else if (prop.Kind == ScenePropKind.LiquidCache)
        {
            var lc = prop.LiquidCache ?? new LiquidCacheSettings();
            liquidSourceInfo = LiquidCacheScanner.InspectSource(lc.SourcePath);
            if (!string.IsNullOrWhiteSpace(lc.PreviewGlbSequencePath))
                liquidPreviewInfo = LiquidCacheScanner.InspectSource(lc.PreviewGlbSequencePath);

            var activeInfo = liquidPreviewInfo is { Exists: true } ? liquidPreviewInfo : liquidSourceInfo;
            if (activeInfo.Format == LiquidCacheFormat.GlbAnimated && activeInfo.Exists)
            {
                var loaded = TryLoadGltfMesh(activeInfo.PrimaryPath, msg => LoadWarning?.Invoke(msg));
                if (loaded is not null)
                {
                    meshRoot.AddChild(loaded);
                    liquidAnimPlayer = FindFirstAnimationPlayer(loaded);
                    if (liquidAnimPlayer is not null)
                    {
                        var animList = liquidAnimPlayer.GetAnimationList();
                        if (animList.Length > 0)
                        {
                            liquidAnimName = animList[0];
                            liquidAnimDuration = (float)(liquidAnimPlayer.GetAnimation(liquidAnimName)?.Length ?? 0.0);
                            liquidAnimPlayer.AssignedAnimation = liquidAnimName;
                            liquidAnimPlayer.Stop();
                        }
                    }
                }
                else
                {
                    BuildAlembicDomainProxy(meshRoot, mat);
                }
            }
            else if (activeInfo.Format == LiquidCacheFormat.AlembicAbc || !activeInfo.Exists)
            {
                BuildAlembicDomainProxy(meshRoot, mat);
            }
            // Note: GlbFrameSequence frames are loaded lazily & LRU-cached in EvaluateLiquidCacheAtTime().
        }
        else if (prop.Kind == ScenePropKind.ParticleEmitter)
        {
            var ps = prop.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes);
            particleStageNode = new ParticleVfxStageNode(meshRoot, ps);
        }
        else if (prop.Kind == ScenePropKind.SphLiquidVolume)
        {
            var sph = prop.SphLiquid ?? SphLiquidSettings.FromPreset(SphLiquidPreset.DamBreakSplash);
            sphLiquidStageNode = new SphLiquidStageNode(meshRoot, sph);
        }
        else
        {
            BuildPropGeometry(meshRoot, mat, prop, msg => LoadWarning?.Invoke(msg));
        }

        var gizmoRoot = new Node3D { Name = "AnchorGizmos" };
        root.AddChild(gizmoRoot);
        RebuildAnchorGizmos(gizmoRoot, prop);

        var rp = new RuntimeProp(root, meshRoot, gizmoRoot, mat, prop)
        {
            LiquidShaderMaterial = liquidShaderMat,
            LiquidSourceInfo = liquidSourceInfo,
            LiquidPreviewInfo = liquidPreviewInfo,
            LiquidAnimationPlayer = liquidAnimPlayer,
            LiquidAnimationName = liquidAnimName,
            LiquidAnimationDuration = liquidAnimDuration,
            ParticleStageNode = particleStageNode,
            SphLiquidStageNode = sphLiquidStageNode,
            DeformationController = prop.Kind is ScenePropKind.LiquidSurface or ScenePropKind.LiquidCache or ScenePropKind.ParticleEmitter or ScenePropKind.SphLiquidVolume
                ? null
                : new ObjectDeformationController(root, meshRoot)
        };

        if (prop.Kind == ScenePropKind.LiquidSurface)
        {
            var ls = prop.LiquidSurface ?? LiquidSurfaceSettings.FromPreset(LiquidSurfacePreset.ClearPool);
            rp.BuiltLiquidWidth = ls.WidthMeters;
            rp.BuiltLiquidDepth = ls.DepthMeters;
            rp.BuiltLiquidSubdivisions = ls.MeshSubdivisions;
        }

        return rp;
    }

    private static Shader GetOrCreateLiquidSurfaceShader()
    {
        if (_sharedLiquidSurfaceShader is not null && GodotObject.IsInstanceValid(_sharedLiquidSurfaceShader))
            return _sharedLiquidSurfaceShader;

        _sharedLiquidSurfaceShader = new Shader
        {
            Code = LiquidShaderGenerator.BuildLiquidSurfaceShaderCode()
        };
        return _sharedLiquidSurfaceShader;
    }

    private static ShaderMaterial CreateLiquidSurfaceShaderMaterial(LiquidSurfaceSettings ls)
    {
        var sm = new ShaderMaterial
        {
            Shader = GetOrCreateLiquidSurfaceShader()
        };
        ApplyLiquidSurfaceUniforms(sm, ls);
        return sm;
    }

    private static void ApplyLiquidSurfaceUniforms(ShaderMaterial sm, LiquidSurfaceSettings ls)
    {
        sm.SetShaderParameter("wave_amplitude", ls.WaveAmplitude);
        sm.SetShaderParameter("wave_frequency", ls.WaveFrequency);
        sm.SetShaderParameter("wave_speed", ls.WaveSpeed);
        sm.SetShaderParameter("wave_steepness", ls.WaveSteepness);
        sm.SetShaderParameter("shallow_color", new Color(ls.ShallowColor.R, ls.ShallowColor.G, ls.ShallowColor.B, ls.ShallowColor.A));
        sm.SetShaderParameter("deep_color", new Color(ls.DeepColor.R, ls.DeepColor.G, ls.DeepColor.B, ls.DeepColor.A));
        sm.SetShaderParameter("foam_color", new Color(ls.FoamColor.R, ls.FoamColor.G, ls.FoamColor.B, ls.FoamColor.A));
        sm.SetShaderParameter("opacity", ls.Opacity);
        sm.SetShaderParameter("roughness_value", ls.Roughness);
        sm.SetShaderParameter("foam_threshold", ls.FoamThreshold);
        sm.SetShaderParameter("foam_intensity", ls.FoamIntensity);
        sm.SetShaderParameter("emission_strength", ls.EmissionStrength);
        sm.SetShaderParameter("stylized_cel", ls.StylizedCel);
        sm.SetShaderParameter("ripples_enabled", ls.InteractiveRipplesEnabled);
        sm.SetShaderParameter("ripple_strength", ls.RippleStrength);
        sm.SetShaderParameter("ripple_radius", ls.RippleRadius);
    }

    private static void BuildLiquidSurfaceGeometry(Node3D parent, ShaderMaterial mat, LiquidSurfaceSettings ls)
    {
        var subdiv = Math.Clamp(ls.MeshSubdivisions, 8, 256);
        var plane = new PlaneMesh
        {
            Size = new Vector2(MathF.Max(0.2f, ls.WidthMeters), MathF.Max(0.2f, ls.DepthMeters)),
            SubdivideWidth = subdiv,
            SubdivideDepth = subdiv,
            Material = mat
        };

        var mi = new MeshInstance3D
        {
            Name = "LiquidSurfaceMesh",
            Mesh = plane
        };
        parent.AddChild(mi);
    }

    private static void BuildAlembicDomainProxy(Node3D parent, StandardMaterial3D fallbackMat)
    {
        var proxyMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.20f, 0.72f, 0.94f, 0.24f),
            EmissionEnabled = true,
            Emission = new Color(0.18f, 0.68f, 0.92f),
            EmissionEnergyMultiplier = 0.45f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            Roughness = 0.15f
        };
        AddBox(parent, proxyMat, new Vector3(1.4f, 0.9f, 1.4f), new Vector3(0f, 0.45f, 0f));
        _ = fallbackMat;
    }

    private void EvaluateLiquidCacheAtTime(RuntimeProp rp, float timeSeconds)
    {
        var lc = rp.Prop.LiquidCache ?? new LiquidCacheSettings();
        var activeInfo = rp.LiquidPreviewInfo is { Exists: true } ? rp.LiquidPreviewInfo : rp.LiquidSourceInfo;
        if (activeInfo is null)
            return;

        if (activeInfo.Format == LiquidCacheFormat.GlbFrameSequence && activeInfo.FrameFiles.Count > 0)
        {
            var eval = LiquidCacheScanner.EvaluateCacheFrame(lc, activeInfo.FrameFiles.Count, timeSeconds);
            rp.MeshRoot.Visible = rp.Prop.Visible && eval.IsVisible;
            if (!eval.IsVisible)
                return;

            var targetIdx = Math.Clamp(eval.FrameIndex, 0, activeInfo.FrameFiles.Count - 1);
            if (rp.ActiveLiquidFrameIndex == targetIdx &&
                rp.CachedLiquidFrames.TryGetValue(targetIdx, out var curNode) &&
                GodotObject.IsInstanceValid(curNode))
            {
                curNode.Visible = true;
                return;
            }

            foreach (var (idx, node) in rp.CachedLiquidFrames)
            {
                if (GodotObject.IsInstanceValid(node))
                    node.Visible = idx == targetIdx;
            }

            if (!rp.CachedLiquidFrames.TryGetValue(targetIdx, out var targetNode) ||
                !GodotObject.IsInstanceValid(targetNode))
            {
                var framePath = activeInfo.FrameFiles[targetIdx];
                var loaded = TryLoadGltfMesh(framePath, msg => LoadWarning?.Invoke(msg));
                if (loaded is Node3D loaded3D)
                {
                    targetNode = loaded3D;
                }
                else
                {
                    targetNode = new Node3D { Name = $"MissingFrame_{targetIdx}" };
                }

                targetNode.Name = $"LiquidFrame_{targetIdx:D6}";
                rp.MeshRoot.AddChild(targetNode);
                ApplyLiquidCacheMaterialToSubtree(targetNode, lc);
                rp.CachedLiquidFrames[targetIdx] = targetNode;
                rp.LiquidFrameLruOrder.AddLast(targetIdx);

                // Evict oldest inactive cached frames beyond LRU capacity.
                while (rp.CachedLiquidFrames.Count > MaxCachedLiquidFrames && rp.LiquidFrameLruOrder.First is not null)
                {
                    var oldestIdx = rp.LiquidFrameLruOrder.First.Value;
                    rp.LiquidFrameLruOrder.RemoveFirst();
                    if (oldestIdx == targetIdx)
                    {
                        rp.LiquidFrameLruOrder.AddLast(oldestIdx);
                        break;
                    }

                    if (rp.CachedLiquidFrames.TryGetValue(oldestIdx, out var oldNode))
                    {
                        rp.CachedLiquidFrames.Remove(oldestIdx);
                        if (GodotObject.IsInstanceValid(oldNode))
                        {
                            if (oldNode.GetParent() is Node p)
                                p.RemoveChild(oldNode);
                            oldNode.QueueFree();
                        }
                    }
                }
            }
            else
            {
                targetNode.Visible = true;
                rp.LiquidFrameLruOrder.Remove(targetIdx);
                rp.LiquidFrameLruOrder.AddLast(targetIdx);
            }

            rp.ActiveLiquidFrameIndex = targetIdx;
        }
        else if (activeInfo.Format == LiquidCacheFormat.GlbAnimated &&
                 rp.LiquidAnimationPlayer is not null &&
                 GodotObject.IsInstanceValid(rp.LiquidAnimationPlayer) &&
                 !string.IsNullOrWhiteSpace(rp.LiquidAnimationName))
        {
            var dur = MathF.Max(0.01f, rp.LiquidAnimationDuration);
            var fps = MathF.Max(1f, lc.SourceFps);
            var pseudoFrameCount = Math.Max(1, (int)MathF.Ceiling(dur * fps));
            var eval = LiquidCacheScanner.EvaluateCacheFrame(lc, pseudoFrameCount, timeSeconds);
            rp.MeshRoot.Visible = rp.Prop.Visible && eval.IsVisible;
            if (!eval.IsVisible)
                return;

            var seekTime = Math.Clamp(eval.LocalTimeSeconds, 0f, dur);
            rp.LiquidAnimationPlayer.AssignedAnimation = rp.LiquidAnimationName;
            rp.LiquidAnimationPlayer.Seek(seekTime, update: true);
        }
        else
        {
            rp.MeshRoot.Visible = rp.Prop.Visible;
        }
    }

    private static StandardMaterial3D? BuildLiquidCacheOverrideMaterial(LiquidCacheSettings lc)
    {
        if (lc.MaterialPreset == LiquidCacheMaterialPreset.KeepSourceMaterial)
            return null;

        var tint = lc.MaterialPreset switch
        {
            LiquidCacheMaterialPreset.OceanWater => new Color(0.08f, 0.38f, 0.62f, Math.Clamp(lc.Opacity, 0.05f, 1f)),
            LiquidCacheMaterialPreset.StylizedWater => new Color(0.28f, 0.82f, 0.98f, Math.Clamp(lc.Opacity, 0.05f, 1f)),
            LiquidCacheMaterialPreset.MoltenLava => new Color(1.0f, 0.36f, 0.06f, 1.0f),
            _ => new Color(lc.TintColor.R, lc.TintColor.G, lc.TintColor.B, Math.Clamp(lc.Opacity, 0.05f, 1f))
        };

        var isLava = lc.MaterialPreset == LiquidCacheMaterialPreset.MoltenLava;
        var mat = new StandardMaterial3D
        {
            AlbedoColor = tint,
            Roughness = isLava ? 0.55f : Math.Clamp(lc.Roughness, 0.01f, 1f),
            Metallic = 0.04f,
            Transparency = isLava || lc.Opacity >= 0.99f
                ? BaseMaterial3D.TransparencyEnum.Disabled
                : BaseMaterial3D.TransparencyEnum.Alpha,
            DiffuseMode = lc.MaterialPreset == LiquidCacheMaterialPreset.StylizedWater
                ? BaseMaterial3D.DiffuseModeEnum.Toon
                : BaseMaterial3D.DiffuseModeEnum.Burley,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };

        if (isLava)
        {
            mat.EmissionEnabled = true;
            mat.Emission = new Color(1.0f, 0.45f, 0.08f);
            mat.EmissionEnergyMultiplier = 1.9f;
        }

        return mat;
    }

    private static void ApplyLiquidCacheMaterialToSubtree(Node root, LiquidCacheSettings lc)
    {
        var overrideMat = BuildLiquidCacheOverrideMaterial(lc);
        var meshes = new List<MeshInstance3D>();
        CollectAllMeshesRecursive(root, meshes);
        foreach (var mi in meshes)
            mi.MaterialOverride = overrideMat;
    }

    private static void CollectAllMeshesRecursive(Node node, List<MeshInstance3D> output)
    {
        if (node is MeshInstance3D mi)
            output.Add(mi);
        foreach (var child in node.GetChildren())
            CollectAllMeshesRecursive(child, output);
    }

    private static AnimationPlayer? FindFirstAnimationPlayer(Node root)
    {
        if (root is AnimationPlayer ap)
            return ap;
        foreach (var child in root.GetChildren())
        {
            if (FindFirstAnimationPlayer(child) is AnimationPlayer found)
                return found;
        }

        return null;
    }

    private static void BuildPropGeometry(Node3D meshRoot, StandardMaterial3D mat, SceneProp prop, Action<string>? onWarning = null)
    {
        switch (prop.Kind)
        {
            case ScenePropKind.Chair:
                BuildChairGeometry(meshRoot, mat, seatHeight: prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0.46f);
                break;
            case ScenePropKind.Stool:
                BuildStoolGeometry(meshRoot, mat, seatHeight: prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0.66f);
                break;
            case ScenePropKind.Table:
                BuildTableGeometry(meshRoot, mat);
                break;
            case ScenePropKind.Door:
                BuildDoorGeometry(meshRoot, mat);
                break;
            case ScenePropKind.Couch:
                BuildCouchGeometry(meshRoot, mat, seatHeight: prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0.44f);
                break;
            case ScenePropKind.Bed:
                BuildBedGeometry(meshRoot, mat, seatHeight: prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0.50f);
                break;
            case ScenePropKind.Cushion:
                BuildCushionGeometry(meshRoot, mat, seatHeight: prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0.24f);
                break;
            case ScenePropKind.CustomMesh when !string.IsNullOrWhiteSpace(prop.CustomAssetPath):
                var loaded = TryLoadGltfMesh(prop.CustomAssetPath, onWarning);
                if (loaded is not null)
                    meshRoot.AddChild(loaded);
                else
                    AddBox(meshRoot, mat, new Vector3(0.55f, 0.55f, 0.55f), new Vector3(0f, 0.275f, 0f));
                break;
            default:
                AddBox(meshRoot, mat, new Vector3(0.55f, 0.55f, 0.55f), new Vector3(0f, 0.275f, 0f));
                break;
        }
    }

    private static Node? TryLoadGltfMesh(string assetPath, Action<string>? onWarning)
    {
        if (RuntimeSceneDocumentLoader.TryLoadScene(assetPath, out var generated, out var error))
            return generated;

        if (!string.IsNullOrWhiteSpace(error))
            onWarning?.Invoke(error);

        return null;
    }

    private void ApplyPropTransformAndVisuals(RuntimeProp runtime, SceneProp prop)
    {
        runtime.RootNode.Visible = prop.Visible;
        runtime.GizmoRoot.Visible = _showAnchorGizmos && prop.Visible;

        var t = prop.Transform;
        var scale = float.IsFinite(t.Scale) && t.Scale > 0f ? t.Scale : 1f;
        var basis = Basis.FromEuler(
                new Vector3(Mathf.DegToRad(t.PitchDegrees), Mathf.DegToRad(t.YawDegrees), Mathf.DegToRad(t.RollDegrees)),
                EulerOrder.Yxz)
            .Scaled(Vector3.One * scale);
        runtime.RootNode.Transform = new Transform3D(basis, new Vector3(t.Position.X, t.Position.Y, t.Position.Z));
        runtime.Material.AlbedoColor = new Color(prop.Color.R, prop.Color.G, prop.Color.B, prop.Color.A);

        if (prop.Kind == ScenePropKind.LiquidSurface)
        {
            var ls = prop.LiquidSurface ?? LiquidSurfaceSettings.FromPreset(LiquidSurfacePreset.ClearPool);
            runtime.LiquidShaderMaterial ??= CreateLiquidSurfaceShaderMaterial(ls);
            ApplyLiquidSurfaceUniforms(runtime.LiquidShaderMaterial, ls);

            if (MathF.Abs(runtime.BuiltLiquidWidth - ls.WidthMeters) > 0.005f ||
                MathF.Abs(runtime.BuiltLiquidDepth - ls.DepthMeters) > 0.005f ||
                runtime.BuiltLiquidSubdivisions != ls.MeshSubdivisions)
            {
                foreach (var child in runtime.MeshRoot.GetChildren())
                {
                    runtime.MeshRoot.RemoveChild(child);
                    child.QueueFree();
                }

                BuildLiquidSurfaceGeometry(runtime.MeshRoot, runtime.LiquidShaderMaterial, ls);
                runtime.BuiltLiquidWidth = ls.WidthMeters;
                runtime.BuiltLiquidDepth = ls.DepthMeters;
                runtime.BuiltLiquidSubdivisions = ls.MeshSubdivisions;
            }
        }
        else if (prop.Kind == ScenePropKind.SphLiquidVolume && runtime.SphLiquidStageNode is not null)
        {
            var sph = prop.SphLiquid ?? SphLiquidSettings.FromPreset(SphLiquidPreset.DamBreakSplash);
            runtime.SphLiquidStageNode.UpdateSettings(sph);
        }
        else if (prop.Kind == ScenePropKind.LiquidCache)
        {
            var lc = prop.LiquidCache ?? new LiquidCacheSettings();
            var activeInfo = runtime.LiquidPreviewInfo is { Exists: true } ? runtime.LiquidPreviewInfo : runtime.LiquidSourceInfo;
            if (activeInfo is { Format: LiquidCacheFormat.GlbFrameSequence or LiquidCacheFormat.GlbAnimated, Exists: true })
                ApplyLiquidCacheMaterialToSubtree(runtime.MeshRoot, lc);
        }
        else if (prop.Kind is ScenePropKind.Chair or ScenePropKind.Stool or ScenePropKind.Couch or ScenePropKind.Bed or ScenePropKind.Cushion)
        {
            // Rebuild procedural furniture geometry if seat/mattress height changed.
            var defaultSeat = prop.Kind switch
            {
                ScenePropKind.Stool => 0.66f,
                ScenePropKind.Couch => 0.44f,
                ScenePropKind.Bed => 0.50f,
                ScenePropKind.Cushion => 0.24f,
                _ => 0.46f
            };
            var seatY = prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? defaultSeat;
            if (MathF.Abs(runtime.BuiltSeatHeight - seatY) > 0.005f)
            {
                foreach (var child in runtime.MeshRoot.GetChildren())
                {
                    runtime.MeshRoot.RemoveChild(child);
                    child.QueueFree();
                }

                switch (prop.Kind)
                {
                    case ScenePropKind.Chair:
                        BuildChairGeometry(runtime.MeshRoot, runtime.Material, seatY);
                        break;
                    case ScenePropKind.Stool:
                        BuildStoolGeometry(runtime.MeshRoot, runtime.Material, seatY);
                        break;
                    case ScenePropKind.Couch:
                        BuildCouchGeometry(runtime.MeshRoot, runtime.Material, seatY);
                        break;
                    case ScenePropKind.Bed:
                        BuildBedGeometry(runtime.MeshRoot, runtime.Material, seatY);
                        break;
                    case ScenePropKind.Cushion:
                        BuildCushionGeometry(runtime.MeshRoot, runtime.Material, seatY);
                        break;
                }

                runtime.BuiltSeatHeight = seatY;
                runtime.DeformationController?.RebuildMeshBindings();
            }
        }

        RebuildAnchorGizmos(runtime.GizmoRoot, prop);
    }

    private void RebuildAnchorGizmos(Node3D gizmoRoot, SceneProp prop)
    {
        foreach (var child in gizmoRoot.GetChildren())
        {
            gizmoRoot.RemoveChild(child);
            child.QueueFree();
        }

        PopulateAnchorGizmos(gizmoRoot, prop, _anchorGizmoMaterial);
    }

    private static void PopulateAnchorGizmos(Node3D gizmoRoot, SceneProp prop, StandardMaterial3D gizmoMaterial)
    {
        if (prop.Kind == ScenePropKind.ParticleEmitter)
        {
            var ps = prop.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes);
            ParticleVfxStageNode.BuildEmitterVolumeGizmo(gizmoRoot, ps, ps.StartColor);
            return;
        }

        foreach (var anchor in prop.Anchors)
        {
            var anchorNode = new Node3D
            {
                Position = new Vector3(anchor.LocalPosition.X, anchor.LocalPosition.Y + 0.015f, anchor.LocalPosition.Z),
                Rotation = new Vector3(0f, Mathf.DegToRad(anchor.LocalYawDegrees), 0f)
            };

            var disc = new MeshInstance3D
            {
                Mesh = new CylinderMesh
                {
                    TopRadius = 0.20f,
                    BottomRadius = 0.20f,
                    Height = 0.008f,
                    RadialSegments = 20
                },
                MaterialOverride = gizmoMaterial
            };
            anchorNode.AddChild(disc);

            var arrowShaft = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.035f, 0.012f, 0.26f) },
                Position = new Vector3(0f, 0.008f, 0.14f),
                MaterialOverride = gizmoMaterial
            };
            anchorNode.AddChild(arrowShaft);

            var arrowTip = new MeshInstance3D
            {
                Mesh = new PrismMesh { Size = new Vector3(0.11f, 0.10f, 0.014f) },
                Position = new Vector3(0f, 0.008f, 0.29f),
                Rotation = new Vector3(Mathf.Pi * 0.5f, 0f, 0f),
                MaterialOverride = gizmoMaterial
            };
            anchorNode.AddChild(arrowTip);

            gizmoRoot.AddChild(anchorNode);
        }
    }

    private static void BuildChairGeometry(Node3D parent, Material mat, float seatHeight)
    {
        var sh = Math.Clamp(seatHeight, 0.22f, 1.0f);
        const float seatW = 0.46f;
        const float seatD = 0.46f;
        const float seatThick = 0.055f;
        const float legSize = 0.042f;
        var legH = MathF.Max(0.12f, sh - seatThick);

        AddBox(parent, mat, new Vector3(seatW, seatThick, seatD), new Vector3(0f, sh - (seatThick * 0.5f), 0f),
            subdivX: 12, subdivY: 2, subdivZ: 12, deformableTag: "primary", nodeName: "ChairSeat");

        var lx = (seatW * 0.5f) - (legSize * 0.6f);
        var lz = (seatD * 0.5f) - (legSize * 0.6f);
        AddBox(parent, mat, new Vector3(legSize, legH, legSize), new Vector3(-lx, legH * 0.5f, -lz));
        AddBox(parent, mat, new Vector3(legSize, legH, legSize), new Vector3(+lx, legH * 0.5f, -lz));
        AddBox(parent, mat, new Vector3(legSize, legH, legSize), new Vector3(-lx, legH * 0.5f, +lz));
        AddBox(parent, mat, new Vector3(legSize, legH, legSize), new Vector3(+lx, legH * 0.5f, +lz));

        const float backH = 0.46f;
        AddBox(parent, mat, new Vector3(seatW, backH, 0.05f), new Vector3(0f, sh + (backH * 0.5f), -(seatD * 0.5f) + 0.025f));
    }

    private static void BuildStoolGeometry(Node3D parent, Material mat, float seatHeight)
    {
        var sh = Math.Clamp(seatHeight, 0.28f, 1.15f);
        var top = new MeshInstance3D
        {
            Name = "StoolSeat",
            Mesh = new CylinderMesh { TopRadius = 0.20f, BottomRadius = 0.20f, Height = 0.055f, RadialSegments = 24, Rings = 4 },
            Position = new Vector3(0f, sh - 0.0275f, 0f),
            MaterialOverride = mat
        };
        top.SetMeta(ObjectDeformationController.DeformablePartMetaKey, "primary");
        parent.AddChild(top);

        var postH = MathF.Max(0.16f, sh - 0.055f);
        var post = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.032f, BottomRadius = 0.042f, Height = postH, RadialSegments = 14 },
            Position = new Vector3(0f, postH * 0.5f, 0f),
            MaterialOverride = mat
        };
        parent.AddChild(post);

        var baseFoot = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.21f, BottomRadius = 0.23f, Height = 0.03f, RadialSegments = 20 },
            Position = new Vector3(0f, 0.015f, 0f),
            MaterialOverride = mat
        };
        parent.AddChild(baseFoot);
    }

    private static void BuildTableGeometry(Node3D parent, Material mat)
    {
        const float h = 0.76f;
        AddBox(parent, mat, new Vector3(1.15f, 0.055f, 0.72f), new Vector3(0f, h - 0.0275f, 0f));
        var legH = h - 0.055f;
        AddBox(parent, mat, new Vector3(0.05f, legH, 0.05f), new Vector3(-0.50f, legH * 0.5f, -0.30f));
        AddBox(parent, mat, new Vector3(0.05f, legH, 0.05f), new Vector3(+0.50f, legH * 0.5f, -0.30f));
        AddBox(parent, mat, new Vector3(0.05f, legH, 0.05f), new Vector3(-0.50f, legH * 0.5f, +0.30f));
        AddBox(parent, mat, new Vector3(0.05f, legH, 0.05f), new Vector3(+0.50f, legH * 0.5f, +0.30f));
    }

    private static void BuildDoorGeometry(Node3D parent, Material mat)
    {
        AddBox(parent, mat, new Vector3(0.09f, 2.15f, 0.14f), new Vector3(-0.50f, 1.075f, 0f));
        AddBox(parent, mat, new Vector3(0.09f, 2.15f, 0.14f), new Vector3(+0.50f, 1.075f, 0f));
        AddBox(parent, mat, new Vector3(1.09f, 0.09f, 0.14f), new Vector3(0f, 2.15f, 0f));
        AddBox(parent, mat, new Vector3(0.90f, 2.08f, 0.05f), new Vector3(0f, 1.04f, 0f));
    }

    private static void BuildCouchGeometry(Node3D parent, StandardMaterial3D mat, float seatHeight)
    {
        var sh = Math.Clamp(seatHeight, 0.24f, 0.90f);
        var frameMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.24f, 0.17f, 0.12f, 1.0f),
            Roughness = 0.64f,
            Metallic = 0.05f
        };

        var cushionThick = Math.Clamp(sh * 0.42f, 0.12f, 0.24f);
        var baseThick = 0.12f;
        var legH = MathF.Max(0.06f, sh - cushionThick - baseThick);
        var baseY = legH + (baseThick * 0.5f);

        // Rigid wooden legs + under-frame
        AddBox(parent, frameMat, new Vector3(0.06f, legH, 0.06f), new Vector3(-0.84f, legH * 0.5f, -0.34f), nodeName: "CouchLegFL");
        AddBox(parent, frameMat, new Vector3(0.06f, legH, 0.06f), new Vector3(+0.84f, legH * 0.5f, -0.34f), nodeName: "CouchLegFR");
        AddBox(parent, frameMat, new Vector3(0.06f, legH, 0.06f), new Vector3(-0.84f, legH * 0.5f, +0.34f), nodeName: "CouchLegBL");
        AddBox(parent, frameMat, new Vector3(0.06f, legH, 0.06f), new Vector3(+0.84f, legH * 0.5f, +0.34f), nodeName: "CouchLegBR");
        AddBox(parent, frameMat, new Vector3(1.84f, baseThick, 0.84f), new Vector3(0f, baseY, 0f), nodeName: "CouchBase");

        // Upholstered backrest & armrests (rigid structural shell)
        var backH = 0.48f;
        AddBox(parent, mat, new Vector3(1.86f, backH, 0.16f), new Vector3(0f, sh + (backH * 0.5f) - 0.04f, -0.35f), nodeName: "CouchBackrest");
        AddBox(parent, mat, new Vector3(0.16f, 0.28f, 0.86f), new Vector3(-0.85f, sh + 0.08f, 0f), nodeName: "CouchArmLeft");
        AddBox(parent, mat, new Vector3(0.16f, 0.28f, 0.86f), new Vector3(+0.85f, sh + 0.08f, 0f), nodeName: "CouchArmRight");

        // Subdivided deformable seat cushion (tagged as primary deformable surface)
        AddBox(
            parent,
            mat,
            new Vector3(1.54f, cushionThick, 0.72f),
            new Vector3(0f, sh - (cushionThick * 0.5f), 0.05f),
            subdivX: 28,
            subdivY: 4,
            subdivZ: 16,
            deformableTag: "primary",
            nodeName: "CouchSeatCushion");
    }

    private static void BuildBedGeometry(Node3D parent, StandardMaterial3D mat, float seatHeight)
    {
        var sh = Math.Clamp(seatHeight, 0.24f, 1.0f);
        var frameMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.32f, 0.22f, 0.15f, 1.0f),
            Roughness = 0.62f,
            Metallic = 0.05f
        };
        var pillowMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.92f, 0.92f, 0.94f, 1.0f),
            Roughness = 0.82f,
            Metallic = 0.0f
        };

        var mattressThick = Math.Clamp(sh * 0.48f, 0.16f, 0.30f);
        var frameThick = 0.12f;
        var legH = MathF.Max(0.06f, sh - mattressThick - frameThick);
        var frameY = legH + (frameThick * 0.5f);

        // Rigid wooden bed frame + legs + headboard
        AddBox(parent, frameMat, new Vector3(0.07f, legH, 0.07f), new Vector3(-0.78f, legH * 0.5f, -0.98f), nodeName: "BedLegFL");
        AddBox(parent, frameMat, new Vector3(0.07f, legH, 0.07f), new Vector3(+0.78f, legH * 0.5f, -0.98f), nodeName: "BedLegFR");
        AddBox(parent, frameMat, new Vector3(0.07f, legH, 0.07f), new Vector3(-0.78f, legH * 0.5f, +0.98f), nodeName: "BedLegBL");
        AddBox(parent, frameMat, new Vector3(0.07f, legH, 0.07f), new Vector3(+0.78f, legH * 0.5f, +0.98f), nodeName: "BedLegBR");
        AddBox(parent, frameMat, new Vector3(1.66f, frameThick, 2.08f), new Vector3(0f, frameY, 0f), nodeName: "BedFrame");
        AddBox(parent, frameMat, new Vector3(1.70f, 0.62f, 0.09f), new Vector3(0f, sh + 0.24f, -1.01f), nodeName: "BedHeadboard");

        // Subdivided deformable mattress
        AddBox(
            parent,
            mat,
            new Vector3(1.56f, mattressThick, 1.98f),
            new Vector3(0f, sh - (mattressThick * 0.5f), 0.02f),
            subdivX: 28,
            subdivY: 4,
            subdivZ: 36,
            deformableTag: "primary",
            nodeName: "BedMattress");

        // Subdivided deformable pillows
        AddBox(
            parent,
            pillowMat,
            new Vector3(0.60f, 0.11f, 0.36f),
            new Vector3(-0.38f, sh + 0.055f, -0.74f),
            subdivX: 12,
            subdivY: 3,
            subdivZ: 8,
            deformableTag: "secondary",
            nodeName: "BedPillowLeft");
        AddBox(
            parent,
            pillowMat,
            new Vector3(0.60f, 0.11f, 0.36f),
            new Vector3(+0.38f, sh + 0.055f, -0.74f),
            subdivX: 12,
            subdivY: 3,
            subdivZ: 8,
            deformableTag: "secondary",
            nodeName: "BedPillowRight");
    }

    private static void BuildCushionGeometry(Node3D parent, StandardMaterial3D mat, float seatHeight)
    {
        var sh = Math.Clamp(seatHeight, 0.10f, 0.65f);
        AddBox(
            parent,
            mat,
            new Vector3(0.76f, sh, 0.76f),
            new Vector3(0f, sh * 0.5f, 0f),
            subdivX: 24,
            subdivY: 6,
            subdivZ: 24,
            deformableTag: "primary",
            nodeName: "FloorCushionMesh");
    }

    private static void AddBox(
        Node3D parent,
        Material mat,
        Vector3 size,
        Vector3 pos,
        int subdivX = 0,
        int subdivY = 0,
        int subdivZ = 0,
        string? deformableTag = null,
        string? nodeName = null)
    {
        var box = new BoxMesh
        {
            Size = size,
            SubdivideWidth = Math.Max(0, subdivX),
            SubdivideHeight = Math.Max(0, subdivY),
            SubdivideDepth = Math.Max(0, subdivZ)
        };
        var mi = new MeshInstance3D
        {
            Mesh = box,
            Position = pos,
            MaterialOverride = mat
        };
        if (!string.IsNullOrWhiteSpace(nodeName))
            mi.Name = nodeName;
        if (!string.IsNullOrWhiteSpace(deformableTag))
            mi.SetMeta(ObjectDeformationController.DeformablePartMetaKey, deformableTag);
        parent.AddChild(mi);
    }

    private sealed class RuntimeProp
    {
        public RuntimeProp(Node3D rootNode, Node3D meshRoot, Node3D gizmoRoot, StandardMaterial3D material, SceneProp prop)
        {
            RootNode = rootNode;
            MeshRoot = meshRoot;
            GizmoRoot = gizmoRoot;
            Material = material;
            Prop = prop;
            BuiltSeatHeight = prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0.46f;
        }

        public Node3D RootNode { get; }
        public Node3D MeshRoot { get; }
        public Node3D GizmoRoot { get; }
        public StandardMaterial3D Material { get; }
        public SceneProp Prop { get; set; }
        public float BuiltSeatHeight { get; set; }

        // LiquidSurface runtime state
        public ShaderMaterial? LiquidShaderMaterial { get; set; }
        public float BuiltLiquidWidth { get; set; }
        public float BuiltLiquidDepth { get; set; }
        public int BuiltLiquidSubdivisions { get; set; }

        // LiquidCache runtime state
        public LiquidCacheSequenceInfo? LiquidSourceInfo { get; set; }
        public LiquidCacheSequenceInfo? LiquidPreviewInfo { get; set; }
        public Dictionary<int, Node3D> CachedLiquidFrames { get; } = [];
        public LinkedList<int> LiquidFrameLruOrder { get; } = new();
        public int ActiveLiquidFrameIndex { get; set; } = -1;
        public AnimationPlayer? LiquidAnimationPlayer { get; set; }
        public string? LiquidAnimationName { get; set; }
        public float LiquidAnimationDuration { get; set; }

        // Deterministic Object Deformation runtime state (Step 5.2)
        public ObjectDeformationController? DeformationController { get; set; }

        // Deterministic Particle / VFX runtime state (Step 6.11)
        public ParticleVfxStageNode? ParticleStageNode { get; set; }

        // Deterministic 3D SPH Liquid Volume runtime state (Native C++ GDExtension / managed fallback)
        public SphLiquidStageNode? SphLiquidStageNode { get; set; }
    }
}
