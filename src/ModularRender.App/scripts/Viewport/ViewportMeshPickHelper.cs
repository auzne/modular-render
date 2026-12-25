using System;
using Godot;

namespace ModularRender.App.Viewport;

/// <summary>
/// Shared world-space AABB and double-sided ray-mesh picking utilities for runtime 3D props,
/// sceneries, and preview nodes inside the viewport.
/// </summary>
public static class ViewportMeshPickHelper
{
    private const int MaxExactPickTrianglesPerMesh = 60_000;

    /// <summary>
    /// Detects glTF materials exported with an omitted/opaque <c>alphaMode</c> whose albedo texture
    /// actually contains transparent cutout pixels (common on Sketchfab/Blender foliage cards),
    /// switching them to <see cref="BaseMaterial3D.TransparencyEnum.AlphaScissor"/> so transparent
    /// regions do not render as solid black borders.
    /// </summary>
    public static void FixImplicitAlphaCutoutMaterials(Node root)
    {
        if (!GodotObject.IsInstanceValid(root))
            return;

        FixImplicitAlphaCutoutRecursive(root);
    }

    private static void FixImplicitAlphaCutoutRecursive(Node node)
    {
        if (node is MeshInstance3D mi && mi.Mesh is Mesh mesh)
        {
            var surfaceCount = mesh.GetSurfaceCount();
            for (var s = 0; s < surfaceCount; s++)
            {
                if (mi.GetActiveMaterial(s) is StandardMaterial3D stdMat &&
                    stdMat.Transparency == BaseMaterial3D.TransparencyEnum.Disabled &&
                    stdMat.AlbedoTexture is Texture2D tex &&
                    HasSignificantTransparentPixels(tex))
                {
                    stdMat.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
                    stdMat.AlphaScissorThreshold = 0.5f;
                }
            }
        }

        foreach (var child in node.GetChildren())
            FixImplicitAlphaCutoutRecursive(child);
    }

    private static bool HasSignificantTransparentPixels(Texture2D texture)
    {
        using var image = texture.GetImage();
        if (image is null || image.IsEmpty())
            return false;

        var alphaMode = image.DetectAlpha();
        if (alphaMode == Image.AlphaMode.None)
            return false;
        if (alphaMode == Image.AlphaMode.Bit)
            return true;

        // For smooth/blended RGBA textures, sample a fast grid to confirm real transparent cutout pixels exist.
        var w = image.GetWidth();
        var h = image.GetHeight();
        if (w <= 0 || h <= 0)
            return false;

        var stepX = Math.Max(1, w / 32);
        var stepY = Math.Max(1, h / 32);
        for (var y = 0; y < h; y += stepY)
        {
            for (var x = 0; x < w; x += stepX)
            {
                if (image.GetPixel(x, y).A < 0.25f)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Computes the combined world-space <see cref="Aabb"/> of all visible <see cref="MeshInstance3D"/>
    /// descendants under <paramref name="root"/>.
    /// </summary>
    public static bool TryComputeWorldBounds(Node root, out Aabb bounds)
    {
        bounds = default;
        if (!GodotObject.IsInstanceValid(root))
            return false;

        var hasAny = false;
        AccumulateWorldBounds(root, ref bounds, ref hasAny);
        return hasAny;
    }

    /// <summary>
    /// Computes the combined local-space <see cref="Aabb"/> of all <see cref="MeshInstance3D"/>
    /// descendants relative to <paramref name="root"/> (safe before entering the scene tree).
    /// </summary>
    public static bool TryComputeLocalBounds(Node root, out Aabb bounds)
    {
        bounds = default;
        if (!GodotObject.IsInstanceValid(root))
            return false;

        var hasAny = false;
        AccumulateLocalBounds(root, Transform3D.Identity, isRoot: true, ref bounds, ref hasAny);
        return hasAny;
    }

    /// <summary>
    /// Performs ray intersection against all visible <see cref="MeshInstance3D"/> descendants under
    /// <paramref name="root"/>, testing world AABBs first and refining with exact double-sided
    /// Möller–Trumbore triangle intersection.
    /// </summary>
    public static bool TryRayPickHierarchy(
        Node root,
        Vector3 rayOrigin,
        Vector3 rayDir,
        out float hitDistance)
    {
        hitDistance = float.MaxValue;
        if (!GodotObject.IsInstanceValid(root))
            return false;

        var hit = false;
        RayPickRecursive(root, rayOrigin, rayDir, ref hitDistance, ref hit);
        return hit;
    }

    public static bool RayIntersectsAabb(
        Vector3 origin,
        Vector3 dir,
        Vector3 min,
        Vector3 max,
        out float tNear,
        out float tFar)
    {
        tNear = float.NegativeInfinity;
        tFar = float.PositiveInfinity;

        for (var axis = 0; axis < 3; axis++)
        {
            var o = origin[axis];
            var d = dir[axis];
            var bMin = min[axis];
            var bMax = max[axis];

            if (MathF.Abs(d) < 1e-6f)
            {
                if (o < bMin || o > bMax)
                    return false;
            }
            else
            {
                var invD = 1f / d;
                var t1 = (bMin - o) * invD;
                var t2 = (bMax - o) * invD;
                if (t1 > t2) (t1, t2) = (t2, t1);
                if (t1 > tNear) tNear = t1;
                if (t2 < tFar) tFar = t2;
                if (tNear > tFar || tFar < 0f)
                    return false;
            }
        }

        return tFar >= 0f;
    }

    private static void AccumulateWorldBounds(Node node, ref Aabb bounds, ref bool hasAny)
    {
        if (node is Node3D n3d && !n3d.Visible)
            return;

        if (node is MeshInstance3D mi && mi.Mesh is not null && mi.IsInsideTree())
        {
            var worldAabb = TransformAabb(mi.GlobalTransform, mi.Mesh.GetAabb());
            bounds = hasAny ? bounds.Merge(worldAabb) : worldAabb;
            hasAny = true;
        }

        foreach (var child in node.GetChildren())
            AccumulateWorldBounds(child, ref bounds, ref hasAny);
    }

    private static void AccumulateLocalBounds(
        Node node,
        Transform3D parentTransform,
        bool isRoot,
        ref Aabb bounds,
        ref bool hasAny)
    {
        var current = !isRoot && node is Node3D n3d ? parentTransform * n3d.Transform : parentTransform;
        if (node is MeshInstance3D mi && mi.Mesh is not null)
        {
            var localAabb = TransformAabb(current, mi.Mesh.GetAabb());
            bounds = hasAny ? bounds.Merge(localAabb) : localAabb;
            hasAny = true;
        }

        foreach (var child in node.GetChildren())
            AccumulateLocalBounds(child, current, isRoot: false, ref bounds, ref hasAny);
    }

    private static void RayPickRecursive(
        Node node,
        Vector3 rayOrigin,
        Vector3 rayDir,
        ref float bestDistance,
        ref bool hitAny)
    {
        if (node is Node3D n3d && !n3d.Visible)
            return;

        if (node is MeshInstance3D mi && mi.Mesh is not null && mi.IsInsideTree())
        {
            var worldTransform = mi.GlobalTransform;
            var worldAabb = TransformAabb(worldTransform, mi.Mesh.GetAabb());
            if (RayIntersectsAabb(rayOrigin, rayDir, worldAabb.Position, worldAabb.End, out var aabbNear, out var aabbFar))
            {
                var earliestPossible = aabbNear > 0f ? aabbNear : 0f;
                if (earliestPossible < bestDistance)
                {
                    var faces = mi.Mesh.GetFaces();
                    var triCount = faces is null ? 0 : faces.Length / 3;
                    if (triCount > 0 && triCount <= MaxExactPickTrianglesPerMesh)
                    {
                        for (var i = 0; i + 2 < faces!.Length; i += 3)
                        {
                            var a = worldTransform * faces[i];
                            var b = worldTransform * faces[i + 1];
                            var c = worldTransform * faces[i + 2];
                            if (RayIntersectsTriangle(rayOrigin, rayDir, a, b, c, out var tHit) &&
                                tHit > 0.001f && tHit < bestDistance)
                            {
                                bestDistance = tHit;
                                hitAny = true;
                            }
                        }
                    }
                    else
                    {
                        // Fallback for extremely dense meshes (> 60k triangles): only accept positive front-face AABB entry.
                        if (aabbNear > 0.001f && aabbNear < bestDistance)
                        {
                            bestDistance = aabbNear;
                            hitAny = true;
                        }
                        else if (aabbNear <= 0f && aabbFar > 0.001f && aabbFar < bestDistance && triCount == 0)
                        {
                            bestDistance = aabbFar;
                            hitAny = true;
                        }
                    }
                }
            }
        }

        foreach (var child in node.GetChildren())
            RayPickRecursive(child, rayOrigin, rayDir, ref bestDistance, ref hitAny);
    }

    private static Aabb TransformAabb(Transform3D transform, Aabb localAabb)
    {
        var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

        for (var i = 0; i < 8; i++)
        {
            var corner = transform * localAabb.GetEndpoint(i);
            min = new Vector3(MathF.Min(min.X, corner.X), MathF.Min(min.Y, corner.Y), MathF.Min(min.Z, corner.Z));
            max = new Vector3(MathF.Max(max.X, corner.X), MathF.Max(max.Y, corner.Y), MathF.Max(max.Z, corner.Z));
        }

        return new Aabb(min, max - min);
    }

    private static bool RayIntersectsTriangle(
        Vector3 origin,
        Vector3 dir,
        Vector3 v0,
        Vector3 v1,
        Vector3 v2,
        out float t)
    {
        t = 0f;
        const float eps = 1e-6f;
        var edge1 = v1 - v0;
        var edge2 = v2 - v0;
        var h = dir.Cross(edge2);
        var a = edge1.Dot(h);
        if (MathF.Abs(a) < eps)
            return false;

        var f = 1f / a;
        var s = origin - v0;
        var u = f * s.Dot(h);
        if (u < 0f || u > 1f)
            return false;

        var q = s.Cross(edge1);
        var v = f * dir.Dot(q);
        if (v < 0f || u + v > 1f)
            return false;

        var candidate = f * edge2.Dot(q);
        if (candidate <= eps)
            return false;

        t = candidate;
        return true;
    }
}
