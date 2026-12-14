using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Interactions;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Manages 3D studio props (<see cref="SceneProp"/>) and optional editor-only spatial
/// <see cref="PropAnchor"/> gizmo markers (floor ring + facing arrow + seat height indicator)
/// inside the 3D <see cref="SubViewport"/>.
/// </summary>
public sealed class PropStageController
{
    private readonly Node3D _propsRoot;
    private readonly Dictionary<string, RuntimeProp> _props = new(StringComparer.Ordinal);
    private readonly StandardMaterial3D _anchorGizmoMaterial;
    private bool _showAnchorGizmos = true;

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
            if (rp.RootNode.GetParent() is Node parent)
                parent.RemoveChild(rp.RootNode);
            rp.RootNode.QueueFree();
            _props.Remove(id);
        }

        foreach (var prop in project.Props)
        {
            if (!_props.TryGetValue(prop.PropId, out var runtime) ||
                runtime.Prop.Kind != prop.Kind ||
                !string.Equals(runtime.Prop.CustomAssetPath, prop.CustomAssetPath, StringComparison.Ordinal))
            {
                if (runtime is not null)
                {
                    if (runtime.RootNode.GetParent() is Node parent)
                        parent.RemoveChild(runtime.RootNode);
                    runtime.RootNode.QueueFree();
                }

                runtime = SpawnRuntimeProp(prop);
                _propsRoot.AddChild(runtime.RootNode);
                _props[prop.PropId] = runtime;
            }

            runtime.Prop = prop;
            ApplyPropTransformAndVisuals(runtime, prop);
        }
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

    public bool TryGetWorldBounds(string propId, out Aabb worldBounds)
    {
        worldBounds = default;
        if (!_props.TryGetValue(propId, out var rp) || !rp.Prop.Visible)
            return false;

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
        CollectMeshesRecursive(rp.MeshRoot, collected);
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

    private static void CollectMeshesRecursive(Node node, List<MeshInstance3D> output)
    {
        if (node is MeshInstance3D mi)
            output.Add(mi);

        foreach (var child in node.GetChildren())
            CollectMeshesRecursive(child, output);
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

        foreach (var rp in _props.Values)
        {
            rp.Material.Roughness = env.UseToonShading ? 0.92f : 0.58f;
            rp.Material.Metallic = env.UseToonShading ? 0.0f : 0.08f;
            rp.Material.DiffuseMode = env.UseToonShading
                ? BaseMaterial3D.DiffuseModeEnum.Toon
                : BaseMaterial3D.DiffuseModeEnum.Burley;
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
        BuildPropGeometry(meshRoot, mat, prop);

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
        BuildPropGeometry(meshRoot, mat, prop, msg => LoadWarning?.Invoke(msg));

        var gizmoRoot = new Node3D { Name = "AnchorGizmos" };
        root.AddChild(gizmoRoot);
        RebuildAnchorGizmos(gizmoRoot, prop);

        return new RuntimeProp(root, meshRoot, gizmoRoot, mat, prop);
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

        // Rebuild chair/stool geometry if seat height changed.
        if (prop.Kind is ScenePropKind.Chair or ScenePropKind.Stool)
        {
            var seatY = prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? (prop.Kind == ScenePropKind.Chair ? 0.46f : 0.66f);
            if (MathF.Abs(runtime.BuiltSeatHeight - seatY) > 0.005f)
            {
                foreach (var child in runtime.MeshRoot.GetChildren())
                {
                    runtime.MeshRoot.RemoveChild(child);
                    child.QueueFree();
                }

                if (prop.Kind == ScenePropKind.Chair)
                    BuildChairGeometry(runtime.MeshRoot, runtime.Material, seatY);
                else
                    BuildStoolGeometry(runtime.MeshRoot, runtime.Material, seatY);

                runtime.BuiltSeatHeight = seatY;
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
        foreach (var anchor in prop.Anchors)
        {
            var anchorNode = new Node3D
            {
                Position = new Vector3(anchor.LocalPosition.X, anchor.LocalPosition.Y + 0.015f, anchor.LocalPosition.Z),
                Rotation = new Vector3(0f, Mathf.DegToRad(anchor.LocalYawDegrees), 0f)
            };

            // Floor contact disc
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

            // Facing arrow pointing along +Z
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

        // Seat slab
        AddBox(parent, mat, new Vector3(seatW, seatThick, seatD), new Vector3(0f, sh - (seatThick * 0.5f), 0f));

        // 4 legs
        var lx = (seatW * 0.5f) - (legSize * 0.6f);
        var lz = (seatD * 0.5f) - (legSize * 0.6f);
        AddBox(parent, mat, new Vector3(legSize, legH, legSize), new Vector3(-lx, legH * 0.5f, -lz));
        AddBox(parent, mat, new Vector3(legSize, legH, legSize), new Vector3(+lx, legH * 0.5f, -lz));
        AddBox(parent, mat, new Vector3(legSize, legH, legSize), new Vector3(-lx, legH * 0.5f, +lz));
        AddBox(parent, mat, new Vector3(legSize, legH, legSize), new Vector3(+lx, legH * 0.5f, +lz));

        // Backrest on -Z side so sitting character faces +Z
        const float backH = 0.46f;
        AddBox(parent, mat, new Vector3(seatW, backH, 0.05f), new Vector3(0f, sh + (backH * 0.5f), -(seatD * 0.5f) + 0.025f));
    }

    private static void BuildStoolGeometry(Node3D parent, Material mat, float seatHeight)
    {
        var sh = Math.Clamp(seatHeight, 0.28f, 1.15f);
        var top = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.20f, BottomRadius = 0.20f, Height = 0.055f, RadialSegments = 20 },
            Position = new Vector3(0f, sh - 0.0275f, 0f),
            MaterialOverride = mat
        };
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
        // Doorframe + closed panel
        AddBox(parent, mat, new Vector3(0.09f, 2.15f, 0.14f), new Vector3(-0.50f, 1.075f, 0f));
        AddBox(parent, mat, new Vector3(0.09f, 2.15f, 0.14f), new Vector3(+0.50f, 1.075f, 0f));
        AddBox(parent, mat, new Vector3(1.09f, 0.09f, 0.14f), new Vector3(0f, 2.15f, 0f));
        AddBox(parent, mat, new Vector3(0.90f, 2.08f, 0.05f), new Vector3(0f, 1.04f, 0f));
    }

    private static void AddBox(Node3D parent, Material mat, Vector3 size, Vector3 pos)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            Position = pos,
            MaterialOverride = mat
        };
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
    }
}
