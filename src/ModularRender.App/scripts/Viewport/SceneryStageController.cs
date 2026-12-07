using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packs;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Manages imported 3D scenery / environment models (<c>.glb</c>/<c>.gltf</c>, e.g., exported from Blender)
/// inside the 3D <see cref="SubViewport"/>, synchronizing transforms, visibility, and studio reference floor toggling.
/// </summary>
public sealed class SceneryStageController
{
    private readonly Node3D _sceneryRoot;
    private readonly IPackAssetResolver _assetResolver;
    private readonly MeshInstance3D? _referenceFloor;
    private readonly Dictionary<string, RuntimeScenery> _sceneries = new(StringComparer.Ordinal);

    public SceneryStageController(
        Node sceneParent,
        IPackAssetResolver assetResolver,
        MeshInstance3D? referenceFloor = null)
    {
        ArgumentNullException.ThrowIfNull(sceneParent);
        _assetResolver = assetResolver ?? throw new ArgumentNullException(nameof(assetResolver));
        _referenceFloor = referenceFloor;

        _sceneryRoot = new Node3D { Name = "SceneSceneryContainer" };
        sceneParent.AddChild(_sceneryRoot);
    }

    public event Action<string>? LoadWarning;

    public void SyncSceneries(SceneProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var desiredIds = new HashSet<string>(project.Sceneries.Select(s => s.SceneryId), StringComparer.Ordinal);
        var removedIds = _sceneries.Keys.Where(id => !desiredIds.Contains(id)).ToArray();

        foreach (var id in removedIds)
        {
            var rs = _sceneries[id];
            if (rs.RootNode.GetParent() is Node parent)
                parent.RemoveChild(rs.RootNode);
            rs.RootNode.QueueFree();
            _sceneries.Remove(id);
        }

        var hideFloor = false;
        foreach (var scenery in project.Sceneries)
        {
            var resolvedPath = ResolveAssetPath(scenery);
            if (!_sceneries.TryGetValue(scenery.SceneryId, out var runtime) ||
                !string.Equals(runtime.ResolvedPath, resolvedPath, StringComparison.Ordinal))
            {
                if (runtime is not null)
                {
                    if (runtime.RootNode.GetParent() is Node parent)
                        parent.RemoveChild(runtime.RootNode);
                    runtime.RootNode.QueueFree();
                }

                runtime = SpawnRuntimeScenery(scenery, resolvedPath);
                _sceneryRoot.AddChild(runtime.RootNode);
                _sceneries[scenery.SceneryId] = runtime;
            }

            runtime.Scenery = scenery;
            ApplySceneryTransform(runtime, scenery);

            if (scenery.Visible && scenery.HideReferenceFloor)
                hideFloor = true;
        }

        if (_referenceFloor is not null)
            _referenceFloor.Visible = !hideFloor;
    }

    public float GetHighlightRadius(string sceneryId)
    {
        return _sceneries.TryGetValue(sceneryId, out var rs) ? rs.FootprintRadius : 1.5f;
    }

    private string? ResolveAssetPath(SceneScenery scenery)
    {
        if (!string.IsNullOrWhiteSpace(scenery.PackId) &&
            _assetResolver.TryResolveFilePath(scenery.PackId, scenery.AssetPath, out var fromPack) &&
            File.Exists(fromPack))
        {
            return fromPack;
        }

        if (File.Exists(scenery.AssetPath))
            return Path.GetFullPath(scenery.AssetPath);

        return null;
    }

    private RuntimeScenery SpawnRuntimeScenery(SceneScenery scenery, string? resolvedPath)
    {
        var wrapper = new Node3D { Name = $"Scenery_{scenery.SceneryId}" };
        var radius = 1.5f;

        if (!string.IsNullOrWhiteSpace(resolvedPath) && File.Exists(resolvedPath))
        {
            try
            {
                var doc = new GltfDocument();
                var state = new GltfState();
                var err = doc.AppendFromFile(resolvedPath, state);
                if (err == Error.Ok)
                {
                    var generated = doc.GenerateScene(state);
                    if (generated is not null)
                    {
                        wrapper.AddChild(generated);
                        radius = EstimateFootprintRadius(generated);
                    }
                    else
                    {
                        LoadWarning?.Invoke($"Scenery '{scenery.DisplayName}' generated an empty glTF scene.");
                        AddFallbackMarker(wrapper);
                    }
                }
                else
                {
                    LoadWarning?.Invoke($"Failed to load scenery '{scenery.DisplayName}' ({err}): {resolvedPath}");
                    AddFallbackMarker(wrapper);
                }
            }
            catch (Exception ex)
            {
                LoadWarning?.Invoke($"Failed to load scenery '{scenery.DisplayName}': {ex.Message}");
                AddFallbackMarker(wrapper);
            }
        }
        else
        {
            LoadWarning?.Invoke($"Scenery file not found for '{scenery.DisplayName}': {scenery.AssetPath}");
            AddFallbackMarker(wrapper);
        }

        return new RuntimeScenery(wrapper, resolvedPath, radius, scenery);
    }

    private static void ApplySceneryTransform(RuntimeScenery runtime, SceneScenery scenery)
    {
        runtime.RootNode.Visible = scenery.Visible;
        var t = scenery.Transform;
        var scale = float.IsFinite(t.Scale) && t.Scale > 0f ? t.Scale : 1f;
        var basis = Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(t.YawDegrees), 0f)).Scaled(Vector3.One * scale);
        runtime.RootNode.Transform = new Transform3D(basis, new Vector3(t.Position.X, t.Position.Y, t.Position.Z));
    }

    private static float EstimateFootprintRadius(Node root)
    {
        var maxDistSq = 0f;
        AccumulateMeshExtents(root, Transform3D.Identity, ref maxDistSq);
        var radius = MathF.Sqrt(maxDistSq);
        return Math.Clamp(radius > 0.25f ? radius : 1.5f, 0.5f, 12.0f);
    }

    private static void AccumulateMeshExtents(Node node, Transform3D parentTransform, ref float maxDistSq)
    {
        var current = node is Node3D n3d ? parentTransform * n3d.Transform : parentTransform;
        if (node is MeshInstance3D mi && mi.Mesh is not null)
        {
            var aabb = mi.Mesh.GetAabb();
            for (var c = 0; c < 8; c++)
            {
                var corner = current * aabb.GetEndpoint(c);
                var dSq = (corner.X * corner.X) + (corner.Z * corner.Z);
                if (dSq > maxDistSq)
                    maxDistSq = dSq;
            }
        }

        foreach (var child in node.GetChildren())
            AccumulateMeshExtents(child, current, ref maxDistSq);
    }

    private static void AddFallbackMarker(Node3D wrapper)
    {
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.88f, 0.35f, 0.35f, 0.65f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha
        };
        wrapper.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(1.2f, 0.2f, 1.2f) },
            Position = new Vector3(0f, 0.1f, 0f),
            MaterialOverride = mat
        });
    }

    private sealed class RuntimeScenery
    {
        public RuntimeScenery(Node3D rootNode, string? resolvedPath, float footprintRadius, SceneScenery scenery)
        {
            RootNode = rootNode;
            ResolvedPath = resolvedPath;
            FootprintRadius = footprintRadius;
            Scenery = scenery;
        }

        public Node3D RootNode { get; }
        public string? ResolvedPath { get; }
        public float FootprintRadius { get; }
        public SceneScenery Scenery { get; set; }
    }
}
