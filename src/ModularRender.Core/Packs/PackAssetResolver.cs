using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace ModularRender.Core.Packs;

/// <summary>
/// Resolves relative clip and asset paths scoped by <c>pack_id</c> across loose pack directories
/// and portable <c>.mranim</c>/<c>.mrpack</c> ZIP bundles.
/// </summary>
public interface IPackAssetResolver
{
    bool TryResolveFilePath(string? packId, string relativePath, out string resolvedFilePath);
    bool TryReadBytes(string? packId, string relativePath, out byte[] data);
}

/// <summary>
/// Pack-scoped asset resolver supporting multiple loaded pack directories and ZIP archives simultaneously,
/// with automatic path-traversal protection and lazy extraction cache for archive-backed files.
/// </summary>
public sealed class MultiPackAssetResolver : IPackAssetResolver
{
    private readonly Dictionary<string, PackAssetSource> _sources = new(StringComparer.Ordinal);
    private readonly string _archiveCacheRoot;

    public MultiPackAssetResolver(string? archiveCacheRoot = null)
    {
        _archiveCacheRoot = string.IsNullOrWhiteSpace(archiveCacheRoot)
            ? Path.Combine(Path.GetTempPath(), "modular-render-pack-cache")
            : Path.GetFullPath(archiveCacheRoot);
    }

    public void RegisterDirectoryPack(string packId, string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packId);
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        _sources[packId] = new PackAssetSource(Path.GetFullPath(directoryPath), IsArchive: false);
    }

    public void RegisterArchivePack(string packId, string archivePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packId);
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        _sources[packId] = new PackAssetSource(Path.GetFullPath(archivePath), IsArchive: true);
    }

    public bool UnregisterPack(string packId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packId);
        return _sources.Remove(packId);
    }

    public bool HasPack(string packId)
    {
        return !string.IsNullOrWhiteSpace(packId) && _sources.ContainsKey(packId);
    }

    public bool TryGetPackSourcePath(string packId, out string sourcePath, out bool isArchive)
    {
        if (!string.IsNullOrWhiteSpace(packId) && _sources.TryGetValue(packId, out var source))
        {
            sourcePath = source.SourcePath;
            isArchive = source.IsArchive;
            return true;
        }

        sourcePath = string.Empty;
        isArchive = false;
        return false;
    }

    public string ArchiveCacheRoot => _archiveCacheRoot;

    public bool TryResolveFilePath(string? packId, string relativePath, out string resolvedFilePath)
    {
        resolvedFilePath = string.Empty;
        if (string.IsNullOrWhiteSpace(relativePath) || HasPathTraversal(relativePath) || Path.IsPathRooted(relativePath))
            return false;

        if (!TrySelectSource(packId, out var resolvedPackId, out var source))
            return false;

        var normalized = NormalizeRelativePath(relativePath);
        if (!source.IsArchive)
        {
            var combined = Path.GetFullPath(Path.Combine(source.SourcePath, normalized));
            var relCheck = Path.GetRelativePath(source.SourcePath, combined);
            if (relCheck.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relCheck))
                return false;

            if (!File.Exists(combined))
                return false;

            resolvedFilePath = combined;
            return true;
        }

        if (!File.Exists(source.SourcePath))
            return false;

        var cachedPath = Path.GetFullPath(Path.Combine(_archiveCacheRoot, resolvedPackId, normalized));
        var cacheCheck = Path.GetRelativePath(_archiveCacheRoot, cachedPath);
        if (cacheCheck.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(cacheCheck))
            return false;

        var archiveStamp = File.GetLastWriteTimeUtc(source.SourcePath);
        if (File.Exists(cachedPath) && File.GetLastWriteTimeUtc(cachedPath) >= archiveStamp)
        {
            resolvedFilePath = cachedPath;
            return true;
        }

        if (!TryReadArchiveEntry(source.SourcePath, normalized, out var payload))
            return false;

        var parentDir = Path.GetDirectoryName(cachedPath);
        if (!string.IsNullOrEmpty(parentDir))
            Directory.CreateDirectory(parentDir);

        File.WriteAllBytes(cachedPath, payload);
        File.SetLastWriteTimeUtc(cachedPath, archiveStamp);
        resolvedFilePath = cachedPath;
        return true;
    }

    public bool TryReadBytes(string? packId, string relativePath, out byte[] data)
    {
        data = [];
        if (string.IsNullOrWhiteSpace(relativePath) || HasPathTraversal(relativePath) || Path.IsPathRooted(relativePath))
            return false;

        if (!TrySelectSource(packId, out _, out var source))
            return false;

        var normalized = NormalizeRelativePath(relativePath);
        if (!source.IsArchive)
        {
            var combined = Path.GetFullPath(Path.Combine(source.SourcePath, normalized));
            var relCheck = Path.GetRelativePath(source.SourcePath, combined);
            if (relCheck.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relCheck) || !File.Exists(combined))
                return false;

            data = File.ReadAllBytes(combined);
            return true;
        }

        return File.Exists(source.SourcePath) && TryReadArchiveEntry(source.SourcePath, normalized, out data);
    }

    private bool TrySelectSource(string? packId, out string resolvedPackId, out PackAssetSource source)
    {
        if (!string.IsNullOrWhiteSpace(packId) && _sources.TryGetValue(packId, out source))
        {
            resolvedPackId = packId;
            return true;
        }

        if (string.IsNullOrWhiteSpace(packId) && _sources.Count == 1)
        {
            var only = _sources.First();
            resolvedPackId = only.Key;
            source = only.Value;
            return true;
        }

        resolvedPackId = string.Empty;
        source = default;
        return false;
    }

    private static bool TryReadArchiveEntry(string archivePath, string normalizedRelativePath, out byte[] data)
    {
        data = [];
        try
        {
            using var stream = File.OpenRead(archivePath);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var entry = archive.Entries.FirstOrDefault(e =>
                string.Equals(NormalizeRelativePath(e.FullName), normalizedRelativePath, StringComparison.OrdinalIgnoreCase));

            if (entry is null)
                return false;

            using var entryStream = entry.Open();
            using var ms = new MemoryStream();
            entryStream.CopyTo(ms);
            data = ms.ToArray();
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static string NormalizeRelativePath(string path)
    {
        var normalized = path.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
            normalized = normalized[2..];
        return normalized.TrimStart('/');
    }

    private static bool HasPathTraversal(string path)
    {
        var segments = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Any(segment => segment == "..");
    }

    private readonly record struct PackAssetSource(string SourcePath, bool IsArchive);
}
