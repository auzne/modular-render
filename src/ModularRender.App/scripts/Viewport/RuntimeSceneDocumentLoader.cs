using System;
using System.IO;
using Godot;
using ModularRender.App.Rigging;

namespace ModularRender.App.Viewport;

/// <summary>
/// Unified runtime 3D scene loader backed by Godot 4's native <see cref="GltfDocument"/> (glTF 2.0 / VRM),
/// <see cref="FbxDocument"/> (<c>ufbx</c>, Autodesk FBX), and pure-C# <see cref="ColladaCharacterRigAdapter"/>
/// (COLLADA 1.4.1 <c>.dae</c>), with automatic Sketchfab sibling <c>textures/</c> base-path resolution and
/// implicit alpha-cutout material post-processing.
/// </summary>
public static class RuntimeSceneDocumentLoader
{
    public static bool IsFbxPath(string? filePath) =>
        !string.IsNullOrWhiteSpace(filePath) &&
        string.Equals(Path.GetExtension(filePath), ".fbx", StringComparison.OrdinalIgnoreCase);

    public static bool IsColladaPath(string? filePath) =>
        !string.IsNullOrWhiteSpace(filePath) &&
        string.Equals(Path.GetExtension(filePath), ".dae", StringComparison.OrdinalIgnoreCase);

    public static bool IsSupported3DScenePath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var ext = Path.GetExtension(filePath);
        return string.Equals(ext, ".glb", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".gltf", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".vrm", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".fbx", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".dae", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Loads a <c>.glb</c>, <c>.gltf</c>, <c>.vrm</c>, <c>.fbx</c>, or <c>.dae</c> file into a Godot scene tree,
    /// throwing <see cref="FileNotFoundException"/>, <see cref="NotSupportedException"/>, or
    /// <see cref="InvalidDataException"/> on failure.
    /// </summary>
    public static Node LoadScene(string filePath)
    {
        if (!IsSupported3DScenePath(filePath))
            throw new NotSupportedException($"Unsupported 3D scene format for '{filePath}'.");

        if (!File.Exists(filePath))
            throw new FileNotFoundException($"3D asset not found: '{filePath}'.", filePath);

        if (IsColladaPath(filePath))
            return ColladaCharacterRigAdapter.BuildStaticScene(filePath);

        if (IsFbxPath(filePath))
            return LoadFbxScene(filePath);

        var gltfDoc = new GltfDocument();
        var gltfState = new GltfState();
        var err = gltfDoc.AppendFromFile(filePath, gltfState);
        if (err != Error.Ok)
            throw new InvalidDataException($"Godot GltfDocument failed to load '{filePath}' (Error: {err}).");

        var scene = gltfDoc.GenerateScene(gltfState);
        if (scene is null)
            throw new InvalidDataException($"Godot GltfDocument generated a null scene for '{filePath}'.");

        ViewportMeshPickHelper.FixImplicitAlphaCutoutMaterials(scene);
        return scene;
    }

    public static bool TryLoadScene(string filePath, out Node? scene, out string? error)
    {
        scene = null;
        error = null;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = $"3D file not found: {filePath}";
            return false;
        }

        try
        {
            scene = LoadScene(filePath);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static Node LoadFbxScene(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var basePath = ResolveFbxBasePath(fullPath);

        var fbxDoc = new FbxDocument();
        var fbxState = new FbxState();
        var err = fbxDoc.AppendFromFile(fullPath, fbxState, flags: 0, basePath: basePath);
        if (err != Error.Ok)
            throw new InvalidDataException($"Godot FbxDocument failed to load '{filePath}' (Error: {err}).");

        var scene = fbxDoc.GenerateScene(fbxState);
        if (scene is null)
            throw new InvalidDataException($"Godot FbxDocument generated a null scene for '{filePath}'.");

        ViewportMeshPickHelper.FixImplicitAlphaCutoutMaterials(scene);
        return scene;
    }

    private static string ResolveFbxBasePath(string fullPath)
    {
        var dir = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(dir))
            return string.Empty;

        // Sketchfab FBX downloads typically place the model under "source/" and textures under "../textures/".
        var parentDir = Path.GetDirectoryName(dir);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            var siblingTextures = Path.Combine(parentDir, "textures");
            if (Directory.Exists(siblingTextures))
                return siblingTextures;

            var siblingTexturesCap = Path.Combine(parentDir, "Textures");
            if (Directory.Exists(siblingTexturesCap))
                return siblingTexturesCap;
        }

        var localTextures = Path.Combine(dir, "textures");
        if (Directory.Exists(localTextures))
            return localTextures;

        var localTexturesCap = Path.Combine(dir, "Textures");
        if (Directory.Exists(localTexturesCap))
            return localTexturesCap;

        return dir;
    }
}
