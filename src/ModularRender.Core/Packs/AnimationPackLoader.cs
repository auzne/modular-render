using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Animations;

namespace ModularRender.Core.Packs;

/// <summary>
/// Result of loading an <see cref="AnimationPackManifest"/> from JSON, a directory, or a ZIP bundle (<c>.mranim</c>/<c>.mrpack</c>).
/// </summary>
public sealed record PackLoadResult
{
    public AnimationPackManifest? Manifest { get; init; }
    public IReadOnlyList<ModularAnimation> NormalizedAnimations { get; init; } = [];
    public string? SourcePath { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public bool IsSuccess => Manifest is not null && Errors.Count == 0;
}

/// <summary>
/// Loads and packages unified <c>.mranim</c> / <c>.mrpack</c> ZIP bundles and loose pack directories.
/// </summary>
public static class AnimationPackLoader
{
    public const string ManifestFileName = "manifest.json";
    public const string SingleAnimationExtension = ".mranim";
    public const string PackExtension = ".mrpack";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static PackLoadResult LoadManifestFromJson(string json, string? sourcePath = null)
    {
        ArgumentNullException.ThrowIfNull(json);

        AnimationPackManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<AnimationPackManifest>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            return new PackLoadResult
            {
                SourcePath = sourcePath,
                Errors = [$"Failed to parse {ManifestFileName}: {ex.Message}"]
            };
        }

        if (manifest is null)
        {
            return new PackLoadResult
            {
                SourcePath = sourcePath,
                Errors = [$"{ManifestFileName} deserialized to null."]
            };
        }

        var errors = manifest.Validate();
        return new PackLoadResult
        {
            Manifest = manifest,
            NormalizedAnimations = errors.Count == 0 ? manifest.GetNormalizedAnimations() : [],
            SourcePath = sourcePath,
            Errors = errors
        };
    }

    public static PackLoadResult LoadFromDirectory(string directoryPath, bool verifyReferencedFiles = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        if (!Directory.Exists(directoryPath))
        {
            return new PackLoadResult
            {
                SourcePath = directoryPath,
                Errors = [$"Pack directory does not exist: '{directoryPath}'."]
            };
        }

        var manifestPath = Path.Combine(directoryPath, ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            return new PackLoadResult
            {
                SourcePath = directoryPath,
                Errors = [$"Missing '{ManifestFileName}' in pack directory '{directoryPath}'."]
            };
        }

        var json = File.ReadAllText(manifestPath);
        var baseResult = LoadManifestFromJson(json, directoryPath);
        if (!baseResult.IsSuccess || !verifyReferencedFiles || baseResult.Manifest is null)
            return baseResult;

        var errors = new List<string>(baseResult.Errors);
        var warnings = new List<string>(baseResult.Warnings);
        var fullRoot = Path.GetFullPath(directoryPath);

        ValidateRelativeAssetPaths(
            baseResult.Manifest,
            baseResult.NormalizedAnimations,
            relativePath =>
            {
                var combined = Path.GetFullPath(Path.Combine(fullRoot, relativePath));
                var relativeCheck = Path.GetRelativePath(fullRoot, combined);
                if (relativeCheck.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relativeCheck))
                    return (Exists: false, EscapesRoot: true);
                return (Exists: File.Exists(combined), EscapesRoot: false);
            },
            errors,
            warnings);

        return baseResult with
        {
            Errors = errors,
            Warnings = warnings,
            NormalizedAnimations = errors.Count == 0 ? baseResult.NormalizedAnimations : []
        };
    }

    public static PackLoadResult LoadFromArchive(string archivePath, bool verifyReferencedFiles = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);

        if (!File.Exists(archivePath))
        {
            return new PackLoadResult
            {
                SourcePath = archivePath,
                Errors = [$"Pack archive does not exist: '{archivePath}'."]
            };
        }

        try
        {
            using var stream = File.OpenRead(archivePath);
            return LoadFromArchive(stream, archivePath, verifyReferencedFiles);
        }
        catch (InvalidDataException ex)
        {
            return new PackLoadResult
            {
                SourcePath = archivePath,
                Errors = [$"Invalid ZIP pack archive '{archivePath}': {ex.Message}"]
            };
        }
    }

    public static PackLoadResult LoadFromArchive(Stream archiveStream, string? sourceLabel = null, bool verifyReferencedFiles = true)
    {
        ArgumentNullException.ThrowIfNull(archiveStream);

        ZipArchive archive;
        try
        {
            archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException ex)
        {
            return new PackLoadResult
            {
                SourcePath = sourceLabel,
                Errors = [$"Invalid ZIP pack archive: {ex.Message}"]
            };
        }

        using (archive)
        {
            var entryMap = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                var normalizedKey = NormalizeRelativePath(entry.FullName);
                if (!string.IsNullOrEmpty(normalizedKey))
                    entryMap[normalizedKey] = entry;
            }

            if (!entryMap.TryGetValue(ManifestFileName, out var manifestEntry))
            {
                return new PackLoadResult
                {
                    SourcePath = sourceLabel,
                    Errors = [$"Archive is missing '{ManifestFileName}' at the bundle root."]
                };
            }

            string json;
            using (var reader = new StreamReader(manifestEntry.Open()))
            {
                json = reader.ReadToEnd();
            }

            var baseResult = LoadManifestFromJson(json, sourceLabel);
            if (!baseResult.IsSuccess || !verifyReferencedFiles || baseResult.Manifest is null)
                return baseResult;

            var errors = new List<string>(baseResult.Errors);
            var warnings = new List<string>(baseResult.Warnings);

            ValidateRelativeAssetPaths(
                baseResult.Manifest,
                baseResult.NormalizedAnimations,
                relativePath =>
                {
                    if (HasPathTraversal(relativePath))
                        return (Exists: false, EscapesRoot: true);
                    var normalized = NormalizeRelativePath(relativePath);
                    return (Exists: entryMap.ContainsKey(normalized), EscapesRoot: false);
                },
                errors,
                warnings);

            return baseResult with
            {
                Errors = errors,
                Warnings = warnings,
                NormalizedAnimations = errors.Count == 0 ? baseResult.NormalizedAnimations : []
            };
        }
    }

    /// <summary>
    /// Writes a validated <see cref="AnimationPackManifest"/> and optional asset payloads into a unified
    /// <c>.mranim</c>/<c>.mrpack</c> ZIP archive.
    /// </summary>
    public static void SaveToArchive(
        AnimationPackManifest manifest,
        string outputArchivePath,
        IReadOnlyDictionary<string, byte[]>? assetEntries = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputArchivePath);

        var parentDir = Path.GetDirectoryName(outputArchivePath);
        if (!string.IsNullOrEmpty(parentDir))
            Directory.CreateDirectory(parentDir);

        using var fileStream = File.Create(outputArchivePath);
        SaveToArchive(manifest, fileStream, assetEntries);
    }

    public static void SaveToArchive(
        AnimationPackManifest manifest,
        Stream outputStream,
        IReadOnlyDictionary<string, byte[]>? assetEntries = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(outputStream);

        var validationErrors = manifest.Validate();
        if (validationErrors.Count > 0)
            throw new InvalidOperationException($"Cannot package invalid manifest: {string.Join("; ", validationErrors)}");

        using var archive = new ZipArchive(outputStream, ZipArchiveMode.Create, leaveOpen: true);

        var manifestEntry = archive.CreateEntry(ManifestFileName, CompressionLevel.Optimal);
        using (var writer = new StreamWriter(manifestEntry.Open()))
        {
            var json = JsonSerializer.Serialize(manifest, JsonOptions);
            writer.Write(json);
        }

        if (assetEntries is null)
            return;

        foreach (var (relativePath, payload) in assetEntries)
        {
            if (HasPathTraversal(relativePath))
                throw new ArgumentException($"Asset entry path '{relativePath}' contains invalid path traversal.", nameof(assetEntries));

            var normalized = NormalizeRelativePath(relativePath);
            if (string.IsNullOrEmpty(normalized) || string.Equals(normalized, ManifestFileName, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Invalid asset entry path '{relativePath}'.", nameof(assetEntries));

            var entry = archive.CreateEntry(normalized, CompressionLevel.Optimal);
            using var entryStream = entry.Open();
            entryStream.Write(payload, 0, payload.Length);
        }
    }

    /// <summary>
    /// Collects all asset files referenced by <paramref name="manifest"/> (clips, thumbnail, plus any
    /// <paramref name="extraRelativeFiles"/> such as character rigs) via <paramref name="resolver"/>
    /// and writes a portable <c>.mrpack</c> or <c>.mranim</c> ZIP archive.
    /// </summary>
    public static IReadOnlyList<string> ExportPackFromResolver(
        AnimationPackManifest manifest,
        IPackAssetResolver resolver,
        Stream outputStream,
        IReadOnlyList<string>? extraRelativeFiles = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(outputStream);

        var payloads = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var missingFiles = new List<string>();
        var packId = manifest.PackId;

        void CollectFile(string? relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || HasPathTraversal(relativePath) || Path.IsPathRooted(relativePath))
                return;

            var normalized = NormalizeRelativePath(relativePath);
            if (string.IsNullOrEmpty(normalized) || payloads.ContainsKey(normalized))
                return;

            if (resolver.TryReadBytes(packId, normalized, out var data))
                payloads[normalized] = data;
            else
                missingFiles.Add(normalized);
        }

        foreach (var anim in manifest.GetNormalizedAnimations())
        {
            CollectFile(anim.Main?.File);
            CollectFile(anim.Enter?.File);
            CollectFile(anim.Exit?.File);

            if (anim.Participants is { Count: > 0 })
            {
                foreach (var participant in anim.Participants)
                    CollectFile(participant.Clip?.File);
            }

            foreach (var ov in anim.ClipOverrides)
                CollectFile(ov.Clip.File);
        }

        foreach (var character in manifest.Characters)
            CollectFile(character.File);

        CollectFile(manifest.Thumbnail);

        if (extraRelativeFiles is not null)
        {
            foreach (var extra in extraRelativeFiles)
                CollectFile(extra);
        }

        SaveToArchive(manifest, outputStream, payloads);
        return missingFiles;
    }

    /// <summary>
    /// Exports a single <see cref="ModularAnimation"/> as a portable single-animation <c>.mranim</c> bundle
    /// using the unified pack manifest layout.
    /// </summary>
    public static IReadOnlyList<string> ExportSingleAnimation(
        ModularAnimation animation,
        IPackAssetResolver resolver,
        string outputArchivePath,
        string? exportPackId = null,
        string? author = null,
        string? license = null)
    {
        ArgumentNullException.ThrowIfNull(animation);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputArchivePath);

        var sourcePackId = animation.PackId;
        var targetPackId = string.IsNullOrWhiteSpace(exportPackId)
            ? (string.IsNullOrWhiteSpace(sourcePackId) ? $"mranim_{animation.AnimationId}" : $"{sourcePackId}_{animation.AnimationId}")
            : exportPackId;

        // Flatten local inheritance when exporting a standalone single-animation .mranim so the bundle
        // remains self-contained and valid without the original pack.
        var exportedAnimation = animation with
        {
            PackId = targetPackId,
            InheritsFrom = null
        };

        var manifest = new AnimationPackManifest
        {
            PackId = targetPackId,
            Name = animation.EffectiveDisplayName,
            Version = "1.0.0",
            Author = author,
            License = license,
            Description = $"Single-animation portable bundle exported from '{animation.Id}'.",
            Animations = [exportedAnimation]
        };

        var payloads = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var missingFiles = new List<string>();

        void CollectFromSource(AnimationClipRef? clip)
        {
            if (clip is null || string.IsNullOrWhiteSpace(clip.File) || HasPathTraversal(clip.File) || Path.IsPathRooted(clip.File))
                return;

            var normalized = NormalizeRelativePath(clip.File);
            if (string.IsNullOrEmpty(normalized) || payloads.ContainsKey(normalized))
                return;

            var clipPackId = string.IsNullOrWhiteSpace(clip.SourcePackId) ? sourcePackId : clip.SourcePackId;
            if (resolver.TryReadBytes(clipPackId, normalized, out var data))
                payloads[normalized] = data;
            else
                missingFiles.Add(normalized);
        }

        CollectFromSource(animation.Main);
        CollectFromSource(animation.Enter);
        CollectFromSource(animation.Exit);

        if (animation.Participants is { Count: > 0 })
        {
            foreach (var participant in animation.Participants)
                CollectFromSource(participant.Clip);
        }

        foreach (var ov in animation.ClipOverrides)
            CollectFromSource(ov.Clip);

        SaveToArchive(manifest, outputArchivePath, payloads);
        return missingFiles;
    }

    private static void ValidateRelativeAssetPaths(
        AnimationPackManifest manifest,
        IReadOnlyList<ModularAnimation> animations,
        Func<string, (bool Exists, bool EscapesRoot)> fileChecker,
        List<string> errors,
        List<string> warnings)
    {
        var checkedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void CheckClip(AnimationClipRef? clipRef, string ownerLabel)
        {
            if (clipRef is null || string.IsNullOrWhiteSpace(clipRef.File))
                return;

            if (HasPathTraversal(clipRef.File) || Path.IsPathRooted(clipRef.File))
            {
                errors.Add($"{ownerLabel} references unsafe clip path '{clipRef.File}'.");
                return;
            }

            var normalized = NormalizeRelativePath(clipRef.File);
            if (!checkedPaths.Add(normalized))
                return;

            var (exists, escapesRoot) = fileChecker(normalized);
            if (escapesRoot)
                errors.Add($"{ownerLabel} references path outside pack root: '{clipRef.File}'.");
            else if (!exists)
                warnings.Add($"{ownerLabel} references missing clip file '{clipRef.File}'.");
        }

        foreach (var animation in animations)
        {
            CheckClip(animation.Main, $"{animation.Id} (main)");
            CheckClip(animation.Enter, $"{animation.Id} (enter)");
            CheckClip(animation.Exit, $"{animation.Id} (exit)");

            if (animation.Participants is { Count: > 0 })
            {
                foreach (var participant in animation.Participants)
                    CheckClip(participant.Clip, $"{animation.Id} (participant:{participant.Role})");
            }

            for (var i = 0; i < animation.ClipOverrides.Count; i++)
                CheckClip(animation.ClipOverrides[i].Clip, $"{animation.Id} (clip_override[{i}])");
        }

        foreach (var character in manifest.Characters)
        {
            if (string.IsNullOrWhiteSpace(character.File))
                continue;

            if (HasPathTraversal(character.File) || Path.IsPathRooted(character.File))
            {
                errors.Add($"Character '{character.CharacterId}' references unsafe path '{character.File}'.");
                continue;
            }

            var normalized = NormalizeRelativePath(character.File);
            if (!checkedPaths.Add(normalized))
                continue;

            var (exists, escapesRoot) = fileChecker(normalized);
            if (escapesRoot)
                errors.Add($"Character '{character.CharacterId}' escapes pack root: '{character.File}'.");
            else if (!exists)
                warnings.Add($"Character '{character.CharacterId}' references missing model file '{character.File}'.");
        }

        if (!string.IsNullOrWhiteSpace(manifest.Thumbnail))
        {
            if (HasPathTraversal(manifest.Thumbnail) || Path.IsPathRooted(manifest.Thumbnail))
            {
                errors.Add($"Manifest thumbnail references unsafe path '{manifest.Thumbnail}'.");
            }
            else
            {
                var (exists, escapesRoot) = fileChecker(NormalizeRelativePath(manifest.Thumbnail));
                if (escapesRoot)
                    errors.Add($"Manifest thumbnail escapes pack root: '{manifest.Thumbnail}'.");
                else if (!exists)
                    warnings.Add($"Manifest thumbnail file not found: '{manifest.Thumbnail}'.");
            }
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
}
