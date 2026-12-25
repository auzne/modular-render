using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModularRender.Core.Packaging;

/// <summary>
/// High-level asset category classified from file extension during recursive directory scanning.
/// </summary>
public enum ScannedAssetKind
{
    PackArchive,
    MmdPoseOrMotion,
    BvhMocap,
    DedicatedCharacter,
    Scene3DModel
}

/// <summary>
/// One compatible asset file discovered by <see cref="AssetDirectoryScanner"/>.
/// </summary>
public sealed record ScannedAssetFile(
    string FullPath,
    string RelativePath,
    string SuggestedDisplayName,
    string Extension,
    ScannedAssetKind Kind);

/// <summary>
/// Pure-C# recursive directory scanner discovering all compatible Modular Render assets
/// (<c>.mrpack</c>, <c>.mranim</c>, <c>.vpd</c>, <c>.vmd</c>, <c>.bvh</c>, <c>.vrm</c>, <c>.pmx</c>,
/// <c>.pmd</c>, <c>.glb</c>, <c>.gltf</c>, <c>.fbx</c>) across nested subdirectories.
/// </summary>
public static class AssetDirectoryScanner
{
    private static readonly HashSet<string> GenericFileStems = new(StringComparer.OrdinalIgnoreCase)
    {
        "model",
        "scene",
        "character",
        "char",
        "avatar",
        "mesh",
        "prop",
        "asset",
        "index",
        "main",
        "source",
        "export",
        "untitled"
    };

    private static readonly HashSet<string> SkippedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        ".svn",
        ".hg",
        ".godot",
        "__MACOSX",
        "node_modules"
    };

    public static bool TryClassifyExtension(string? extension, out ScannedAssetKind kind)
    {
        kind = default;
        if (string.IsNullOrWhiteSpace(extension))
            return false;

        switch (extension.ToLowerInvariant())
        {
            case ".mrpack":
            case ".mranim":
                kind = ScannedAssetKind.PackArchive;
                return true;

            case ".vpd":
            case ".vmd":
                kind = ScannedAssetKind.MmdPoseOrMotion;
                return true;

            case ".bvh":
                kind = ScannedAssetKind.BvhMocap;
                return true;

            case ".vrm":
            case ".pmx":
            case ".pmd":
                kind = ScannedAssetKind.DedicatedCharacter;
                return true;

            case ".glb":
            case ".gltf":
            case ".fbx":
            case ".dae":
                kind = ScannedAssetKind.Scene3DModel;
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Recursively scans <paramref name="rootDirectory"/> for all compatible asset files,
    /// optionally filtering to <paramref name="allowedKinds"/>.
    /// </summary>
    public static IReadOnlyList<ScannedAssetFile> ScanDirectory(
        string rootDirectory,
        IReadOnlySet<ScannedAssetKind>? allowedKinds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);

        var rootFull = Path.GetFullPath(rootDirectory);
        if (!Directory.Exists(rootFull))
            return [];

        var results = new List<ScannedAssetFile>();
        var visitedDirs = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var pendingDirs = new Stack<string>();
        pendingDirs.Push(rootFull);
        visitedDirs.Add(rootFull);

        while (pendingDirs.Count > 0)
        {
            var currentDir = pendingDirs.Pop();

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(currentDir);
            }
            catch (Exception)
            {
                continue;
            }

            foreach (var file in files)
            {
                var ext = Path.GetExtension(file);
                if (!TryClassifyExtension(ext, out var kind))
                    continue;

                if (allowedKinds is not null && !allowedKinds.Contains(kind))
                    continue;

                var fullPath = Path.GetFullPath(file);
                var relPath = Path.GetRelativePath(rootFull, fullPath).Replace('\\', '/');
                var displayName = DeriveDisplayName(fullPath, rootFull);

                results.Add(new ScannedAssetFile(
                    FullPath: fullPath,
                    RelativePath: relPath,
                    SuggestedDisplayName: displayName,
                    Extension: ext.ToLowerInvariant(),
                    Kind: kind));
            }

            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(currentDir);
            }
            catch (Exception)
            {
                continue;
            }

            foreach (var subDir in subDirs)
            {
                var dirName = Path.GetFileName(subDir);
                if (string.IsNullOrWhiteSpace(dirName))
                    continue;
                if (dirName.StartsWith('.') || SkippedDirectoryNames.Contains(dirName))
                    continue;

                try
                {
                    var attrs = File.GetAttributes(subDir);
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                        continue;

                    var fullSub = Path.GetFullPath(subDir);
                    if (!visitedDirs.Add(fullSub))
                        continue;

                    pendingDirs.Push(fullSub);
                }
                catch (Exception)
                {
                    // Skip unreadable or broken directory entries.
                }
            }
        }

        return results
            .OrderBy(r => r.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// Derives a readable display name for an imported asset. If the filename stem is generic
    /// (e.g. <c>model.glb</c> inside <c>assets/model_1/model.glb</c> or <c>source/scene.gltf</c>),
    /// uses the nearest meaningful parent folder name so bulk imports remain easy to distinguish.
    /// </summary>
    public static string DeriveDisplayName(string filePath, string? scanRootDirectory = null)
    {
        var stem = Path.GetFileNameWithoutExtension(filePath);
        if (!string.IsNullOrWhiteSpace(stem) && !GenericFileStems.Contains(stem))
            return stem.Trim();

        var fullRoot = !string.IsNullOrWhiteSpace(scanRootDirectory)
            ? Path.GetFullPath(scanRootDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : null;

        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        while (!string.IsNullOrWhiteSpace(dir))
        {
            var normalizedDir = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (fullRoot is not null && string.Equals(normalizedDir, fullRoot, StringComparison.OrdinalIgnoreCase))
                break;

            var folderName = Path.GetFileName(normalizedDir);
            if (!string.IsNullOrWhiteSpace(folderName) && !GenericFileStems.Contains(folderName))
                return folderName.Trim();

            var parent = Path.GetDirectoryName(normalizedDir);
            if (string.Equals(parent, dir, StringComparison.OrdinalIgnoreCase))
                break;
            dir = parent;
        }

        return string.IsNullOrWhiteSpace(stem) ? Path.GetFileName(filePath) : stem.Trim();
    }
}
