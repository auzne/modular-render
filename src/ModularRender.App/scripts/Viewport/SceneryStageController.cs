using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;
using NumVector3 = System.Numerics.Vector3;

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
    private IReadOnlyList<RagdollTriangleCollider>? _cachedCollisionTriangles;
    private string _cachedCollisionFingerprint = string.Empty;
    private const int MaxCollisionTriangles = 60_000;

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

    public MeshInstance3D? ReferenceFloor => _referenceFloor;

    public IEnumerable<(SceneScenery Scenery, Node3D RootNode)> EnumerateExportSceneries()
    {
        foreach (var rs in _sceneries.Values)
        {
            if (GodotObject.IsInstanceValid(rs.RootNode))
                yield return (rs.Scenery, rs.RootNode);
        }
    }

    public bool TryGetSceneryMeshes(string sceneryId, out IReadOnlyList<MeshInstance3D> meshes)
    {
        if (!_sceneries.TryGetValue(sceneryId, out var rs) || !GodotObject.IsInstanceValid(rs.RootNode))
        {
            meshes = [];
            return false;
        }

        var collected = new List<MeshInstance3D>();
        CollectMeshesRecursive(rs.RootNode, collected);
        meshes = collected;
        return collected.Count > 0;
    }

    private static void CollectMeshesRecursive(Node node, List<MeshInstance3D> output)
    {
        if (node is MeshInstance3D mi)
            output.Add(mi);

        foreach (var child in node.GetChildren())
            CollectMeshesRecursive(child, output);
    }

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

        var newFingerprint = ComputeSceneriesFingerprint(project.Sceneries);
        if (!string.Equals(newFingerprint, _cachedCollisionFingerprint, StringComparison.Ordinal))
        {
            _cachedCollisionFingerprint = newFingerprint;
            _cachedCollisionTriangles = null;
        }
    }

    /// <summary>
    /// Applies evaluated per-timestamp transforms (from <see cref="SceneTransformCue"/>s) to all runtime sceneries.
    /// </summary>
    public void ApplyEvaluatedTransforms(TimelineEvaluationSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        foreach (var (sceneryId, rs) in _sceneries)
        {
            var t = sample.SceneryTransformsById.TryGetValue(sceneryId, out var evalT) ? evalT : rs.Scenery.Transform;
            var scale = float.IsFinite(t.Scale) && t.Scale > 0f ? t.Scale : 1f;
            var basis = Basis.FromEuler(
                    new Vector3(Mathf.DegToRad(t.PitchDegrees), Mathf.DegToRad(t.YawDegrees), Mathf.DegToRad(t.RollDegrees)),
                    EulerOrder.Yxz)
                .Scaled(Vector3.One * scale);
            rs.RootNode.Transform = new Transform3D(basis, new Vector3(t.Position.X, t.Position.Y, t.Position.Z));
        }
    }

    /// <summary>
    /// Extracts cached world-space static triangles from all visible imported sceneries
    /// for deterministic Step 3.5 ragdoll collision baking.
    /// </summary>
    public (IReadOnlyList<RagdollTriangleCollider> Triangles, string Fingerprint) GetCollisionTriangles()
    {
        if (_cachedCollisionTriangles is not null)
            return (_cachedCollisionTriangles, _cachedCollisionFingerprint);

        if (_sceneries.Count == 0)
        {
            _cachedCollisionTriangles = [];
            return (_cachedCollisionTriangles, _cachedCollisionFingerprint);
        }

        var rawFaces = new List<(Vector3 A, Vector3 B, Vector3 C)>();
        foreach (var rs in _sceneries.Values)
        {
            if (!rs.Scenery.Visible || !GodotObject.IsInstanceValid(rs.RootNode))
                continue;

            CollectSceneryTriangles(rs.RootNode, Transform3D.Identity, rawFaces);
        }

        if (rawFaces.Count == 0)
        {
            _cachedCollisionTriangles = [];
            return (_cachedCollisionTriangles, _cachedCollisionFingerprint);
        }

        // Deterministic uniform subsampling only if a massive Blender scene exceeds 60k triangles.
        var stride = rawFaces.Count > MaxCollisionTriangles
            ? Math.Max(1, rawFaces.Count / MaxCollisionTriangles)
            : 1;

        var result = new List<RagdollTriangleCollider>((rawFaces.Count / stride) + 1);
        for (var i = 0; i < rawFaces.Count; i += stride)
        {
            var (a, b, c) = rawFaces[i];
            var na = new NumVector3(a.X, a.Y, a.Z);
            var nb = new NumVector3(b.X, b.Y, b.Z);
            var nc = new NumVector3(c.X, c.Y, c.Z);
            if (NumVector3.Cross(nb - na, nc - na).LengthSquared() > 1e-10f)
                result.Add(new RagdollTriangleCollider(na, nb, nc));
        }

        _cachedCollisionTriangles = result;
        return (_cachedCollisionTriangles, _cachedCollisionFingerprint);
    }

    private static void CollectSceneryTriangles(
        Node node,
        Transform3D parentWorld,
        List<(Vector3 A, Vector3 B, Vector3 C)> output)
    {
        var current = node is Node3D n3d ? parentWorld * n3d.Transform : parentWorld;
        if (node is MeshInstance3D mi && mi.Visible && mi.Mesh is not null)
        {
            var faces = mi.Mesh.GetFaces();
            if (faces is { Length: >= 3 })
            {
                for (var i = 0; i + 2 < faces.Length; i += 3)
                {
                    var wa = current * faces[i];
                    var wb = current * faces[i + 1];
                    var wc = current * faces[i + 2];
                    output.Add((wa, wb, wc));
                }
            }
        }

        foreach (var child in node.GetChildren())
            CollectSceneryTriangles(child, current, output);
    }

    private static string ComputeSceneriesFingerprint(IReadOnlyList<SceneScenery> sceneries)
    {
        if (sceneries.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        for (var i = 0; i < sceneries.Count; i++)
        {
            var s = sceneries[i];
            sb.Append(s.SceneryId).Append(':')
              .Append(s.AssetPath).Append(':')
              .Append(s.Visible ? '1' : '0').Append(':')
              .Append(s.Transform.Position.X.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
              .Append(s.Transform.Position.Y.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
              .Append(s.Transform.Position.Z.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
              .Append(s.Transform.PitchDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
              .Append(s.Transform.YawDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
              .Append(s.Transform.RollDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
              .Append(s.Transform.Scale.ToString("F3", CultureInfo.InvariantCulture)).Append(';');
        }

        return sb.ToString();
    }

    public float GetHighlightRadius(string sceneryId)
    {
        return _sceneries.TryGetValue(sceneryId, out var rs) ? rs.FootprintRadius : 1.5f;
    }

    public bool TryGetWorldBounds(string sceneryId, out Aabb worldBounds)
    {
        worldBounds = default;
        if (!_sceneries.TryGetValue(sceneryId, out var rs) || !rs.Scenery.Visible)
            return false;

        return ViewportMeshPickHelper.TryComputeWorldBounds(rs.RootNode, out worldBounds);
    }

    public bool TryPickScenery(Vector3 rayOrigin, Vector3 rayDir, out string sceneryId, out float hitDistance)
    {
        sceneryId = string.Empty;
        hitDistance = float.MaxValue;
        var found = false;

        foreach (var rs in _sceneries.Values)
        {
            if (!rs.Scenery.Visible)
                continue;

            if (ViewportMeshPickHelper.TryRayPickHierarchy(rs.RootNode, rayOrigin, rayDir, out var dist) &&
                dist < hitDistance)
            {
                hitDistance = dist;
                sceneryId = rs.Scenery.SceneryId;
                found = true;
            }
        }

        return found;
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
            if (RuntimeSceneDocumentLoader.TryLoadScene(resolvedPath, out var generated, out var error) &&
                generated is not null)
            {
                wrapper.AddChild(generated);
                radius = EstimateFootprintRadius(generated);
            }
            else
            {
                LoadWarning?.Invoke($"Failed to load scenery '{scenery.DisplayName}': {error}");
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
        var basis = Basis.FromEuler(
                new Vector3(Mathf.DegToRad(t.PitchDegrees), Mathf.DegToRad(t.YawDegrees), Mathf.DegToRad(t.RollDegrees)),
                EulerOrder.Yxz)
            .Scaled(Vector3.One * scale);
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
