using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ModularRender.Core.Marketplace;

/// <summary>
/// Pure-C# client-side defense-in-depth validator mirroring <c>modular-render-community</c> CI rules.
/// Verifies SHA-256 digest, extension allowlist, file magic bytes, and ZIP archive safety
/// before installing any downloaded community asset.
/// </summary>
public static class MarketplaceArchiveValidator
{
    public const long MaxDownloadBytes = 25L * 1024 * 1024;          // 25 MB
    public const long MaxZipUncompressedBytes = 100L * 1024 * 1024;  // 100 MB
    public const double MaxZipCompressionRatio = 20.0;
    private const long MinRatioCheckCompressedBytes = 1024;

    private static readonly string[] CompoundExtensions = [".mrprefab.json", ".mrpose.json", ".mrtheme.json", ".rhubarb.json"];

    private static readonly Dictionary<MarketplaceCategory, HashSet<string>> AllowedExtensions = new()
    {
        [MarketplaceCategory.Pack] = new(StringComparer.OrdinalIgnoreCase) { ".mrpack", ".mranim" },
        [MarketplaceCategory.Model] = new(StringComparer.OrdinalIgnoreCase) { ".glb", ".gltf", ".vrm", ".fbx", ".pmx", ".pmd", ".dae" },
        [MarketplaceCategory.Prop] = new(StringComparer.OrdinalIgnoreCase) { ".glb", ".gltf", ".fbx", ".pmx", ".pmd", ".dae", ".mrprefab.json" },
        [MarketplaceCategory.Scene] = new(StringComparer.OrdinalIgnoreCase) { ".mrender", ".mrprefab.json" },
        [MarketplaceCategory.Prefab] = new(StringComparer.OrdinalIgnoreCase) { ".mrprefab.json" },
        [MarketplaceCategory.Animation] = new(StringComparer.OrdinalIgnoreCase) { ".bvh", ".vmd", ".vpd", ".mrpose.json", ".mranim" },
        [MarketplaceCategory.Shader] = new(StringComparer.OrdinalIgnoreCase) { ".gdshader" },
        [MarketplaceCategory.Lut] = new(StringComparer.OrdinalIgnoreCase) { ".cube" },
        [MarketplaceCategory.Theme] = new(StringComparer.OrdinalIgnoreCase) { ".mrtheme.json" },
        [MarketplaceCategory.Skybox] = new(StringComparer.OrdinalIgnoreCase) { ".hdr", ".exr" },
        [MarketplaceCategory.Audio] = new(StringComparer.OrdinalIgnoreCase) { ".wav", ".ogg", ".mp3", ".flac", ".rhubarb.json" }
    };

    private static readonly HashSet<string> AllowedInnerZipExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".glb", ".gltf", ".bin", ".vrm", ".fbx", ".pmx", ".pmd", ".dae",
        ".bvh", ".vmd", ".vpd", ".wav", ".ogg", ".mp3", ".flac",
        ".png", ".jpg", ".jpeg", ".webp", ".hdr", ".exr", ".cube", ".gdshader", ".abc",
        ".txt", ".md"
    };

    private static readonly HashSet<string> BlockedExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".so", ".dylib", ".sh", ".bash", ".zsh", ".bat", ".cmd",
        ".ps1", ".py", ".pyc", ".js", ".mjs", ".cjs", ".ts", ".cs", ".gd", ".gdextension",
        ".wasm", ".apk", ".app", ".msi", ".dmg", ".deb", ".rpm", ".jar", ".class",
        ".mrplugin", ".com", ".scr", ".vbs", ".hta", ".elf", ".run", ".appimage"
    };

    public static string GetEffectiveExtension(string fileName)
    {
        var lower = (fileName ?? string.Empty).Trim().ToLowerInvariant();
        foreach (var compound in CompoundExtensions)
        {
            if (lower.EndsWith(compound, StringComparison.Ordinal))
                return compound;
        }

        return Path.GetExtension(lower);
    }

    public static string ComputeFileSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static IReadOnlyList<string> ValidateDownloadedFile(
        string filePath,
        string originalFileName,
        MarketplaceCategory category,
        string expectedSha256)
    {
        var errors = new List<string>();

        if (!File.Exists(filePath))
        {
            errors.Add("Downloaded file does not exist.");
            return errors;
        }

        var ext = GetEffectiveExtension(originalFileName);
        var singleExt = Path.GetExtension(originalFileName).ToLowerInvariant();
        if (BlockedExecutableExtensions.Contains(ext) || BlockedExecutableExtensions.Contains(singleExt))
        {
            errors.Add($"Blocked executable/script extension '{singleExt}'.");
            return errors;
        }

        if (!AllowedExtensions.TryGetValue(category, out var allowed) || !allowed.Contains(ext))
        {
            errors.Add($"Extension '{ext}' is not allowed for category '{category}'.");
            return errors;
        }

        var info = new FileInfo(filePath);
        if (info.Length <= 0)
        {
            errors.Add("Downloaded file is empty.");
            return errors;
        }

        if (info.Length > MaxDownloadBytes)
        {
            errors.Add($"Downloaded file exceeds maximum size limit ({MaxDownloadBytes / (1024 * 1024)} MB).");
            return errors;
        }

        if (string.IsNullOrWhiteSpace(expectedSha256))
        {
            errors.Add("Catalog item is missing a SHA-256 digest.");
            return errors;
        }

        var actualSha = ComputeFileSha256(filePath);
        if (!string.Equals(actualSha, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"SHA-256 checksum mismatch (expected {expectedSha256[..Math.Min(12, expectedSha256.Length)]}..., got {actualSha[..12]}...).");
            return errors;
        }

        var header = new byte[64];
        int headerLen;
        using (var fs = File.OpenRead(filePath))
            headerLen = fs.Read(header, 0, header.Length);

        var headerSpan = header.AsSpan(0, headerLen);
        if (DetectExecutableMagic(headerSpan) is string execKind)
        {
            errors.Add($"Blocked executable binary header detected ({execKind}).");
            return errors;
        }

        ValidateExpectedHeader(ext, headerSpan, errors);

        if (errors.Count == 0 && (ext is ".mrpack" or ".mranim" or ".mrender"))
            ValidateZipArchive(filePath, ext, errors);

        return errors;
    }

    private static string? DetectExecutableMagic(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 4 && header[0] == 0x7F && header[1] == (byte)'E' && header[2] == (byte)'L' && header[3] == (byte)'F')
            return "ELF";
        if (header.Length >= 2 && header[0] == (byte)'M' && header[1] == (byte)'Z')
            return "PE/DOS";
        if (header.Length >= 4 &&
            ((header[0] == 0xFE && header[1] == 0xED && header[2] == 0xFA && (header[3] == 0xCE || header[3] == 0xCF)) ||
             ((header[0] == 0xCE || header[0] == 0xCF) && header[1] == 0xFA && header[2] == 0xED && header[3] == 0xFE) ||
             (header[0] == 0xCA && header[1] == 0xFE && header[2] == 0xBA && header[3] == 0xBE)))
            return "Mach-O/Class";
        if (header.Length >= 2 && header[0] == (byte)'#' && header[1] == (byte)'!')
            return "Shebang script";
        return null;
    }

    private static void ValidateExpectedHeader(string ext, ReadOnlySpan<byte> header, List<string> errors)
    {
        switch (ext)
        {
            case ".mrpack":
            case ".mranim":
            case ".mrender":
                if (header.Length < 4 || header[0] != (byte)'P' || header[1] != (byte)'K' || header[2] != 0x03 || header[3] != 0x04)
                    errors.Add($"Expected ZIP archive header for '{ext}'.");
                break;
            case ".glb":
            case ".vrm":
                if (header.Length < 4 || header[0] != (byte)'g' || header[1] != (byte)'l' || header[2] != (byte)'T' || header[3] != (byte)'F')
                    errors.Add($"Expected glTF binary header for '{ext}'.");
                break;
            case ".pmx":
                if (header.Length < 4 || header[0] != (byte)'P' || header[1] != (byte)'M' || header[2] != (byte)'X' || header[3] != (byte)' ')
                    errors.Add("Expected MMD PMX header.");
                break;
            case ".pmd":
                if (header.Length < 3 || header[0] != (byte)'P' || header[1] != (byte)'m' || header[2] != (byte)'d')
                    errors.Add("Expected MMD PMD header.");
                break;
            case ".vmd":
                if (!header.StartsWith("Vocaloid Motion Data"u8))
                    errors.Add("Expected MMD VMD header.");
                break;
            case ".wav":
                if (header.Length < 12 || !header[..4].SequenceEqual("RIFF"u8) || !header[8..12].SequenceEqual("WAVE"u8))
                    errors.Add("Expected WAV RIFF/WAVE header.");
                break;
            case ".ogg":
                if (!header.StartsWith("OggS"u8))
                    errors.Add("Expected OGG header.");
                break;
            case ".flac":
                if (!header.StartsWith("fLaC"u8))
                    errors.Add("Expected FLAC header.");
                break;
            case ".exr":
                if (header.Length < 4 || header[0] != 0x76 || header[1] != 0x2F || header[2] != 0x31 || header[3] != 0x01)
                    errors.Add("Expected OpenEXR header.");
                break;
            case ".hdr":
                if (!header.StartsWith("#?RADIANCE"u8) && !header.StartsWith("#?RGBE"u8))
                    errors.Add("Expected Radiance HDR header.");
                break;
        }
    }

    private static void ValidateZipArchive(string filePath, string ext, List<string> errors)
    {
        try
        {
            using var archive = ZipFile.OpenRead(filePath);
            if (archive.Entries.Count == 0)
            {
                errors.Add("ZIP archive is empty.");
                return;
            }

            long totalUncompressed = 0;
            var entryNames = new HashSet<string>(StringComparer.Ordinal);
            var headBuf = new byte[64];

            foreach (var entry in archive.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith('/'))
                    continue;

                if (name.StartsWith('/') || name.Split('/')[0].Contains(':'))
                {
                    errors.Add($"Archive entry '{name}' uses an absolute path.");
                    return;
                }

                var segments = name.Split('/');
                foreach (var seg in segments)
                {
                    if (seg is "" or "." or "..")
                    {
                        errors.Add($"Archive entry '{name}' contains unsafe path traversal.");
                        return;
                    }
                }

                // Detect Unix symlink mode in ExternalAttributes (0o120000 << 16).
                var unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
                if (unixMode == 0xA000)
                {
                    errors.Add($"Archive entry '{name}' is a symbolic link.");
                    return;
                }

                totalUncompressed += entry.Length;
                if (totalUncompressed > MaxZipUncompressedBytes)
                {
                    errors.Add($"Archive uncompressed size exceeds {MaxZipUncompressedBytes / (1024 * 1024)} MB limit.");
                    return;
                }

                if (entry.CompressedLength >= MinRatioCheckCompressedBytes)
                {
                    var ratio = (double)entry.Length / Math.Max(1L, entry.CompressedLength);
                    if (ratio > MaxZipCompressionRatio)
                    {
                        errors.Add($"Archive entry '{name}' exceeds maximum compression ratio.");
                        return;
                    }
                }
                else if (entry.Length > MaxDownloadBytes)
                {
                    errors.Add($"Archive entry '{name}' exceeds single-file size cap.");
                    return;
                }

                var innerExt = Path.GetExtension(segments[^1]).ToLowerInvariant();
                if (BlockedExecutableExtensions.Contains(innerExt))
                {
                    errors.Add($"Blocked executable file inside archive: '{name}'.");
                    return;
                }

                if (!AllowedInnerZipExtensions.Contains(innerExt))
                {
                    errors.Add($"Disallowed file extension '{innerExt}' inside archive: '{name}'.");
                    return;
                }

                using (var entryStream = entry.Open())
                {
                    var drainBuf = new byte[16384];
                    var headCaptured = 0;
                    long actualEntryBytes = 0;
                    int bytesRead;
                    while ((bytesRead = entryStream.Read(drainBuf, 0, drainBuf.Length)) > 0)
                    {
                        if (headCaptured < headBuf.Length)
                        {
                            var toCopy = Math.Min(headBuf.Length - headCaptured, bytesRead);
                            Buffer.BlockCopy(drainBuf, 0, headBuf, headCaptured, toCopy);
                            headCaptured += toCopy;
                        }

                        actualEntryBytes += bytesRead;
                        if (actualEntryBytes > MaxDownloadBytes)
                        {
                            errors.Add($"Archive entry '{name}' exceeds single-file size cap during decompression.");
                            return;
                        }

                        if (totalUncompressed - entry.Length + actualEntryBytes > MaxZipUncompressedBytes)
                        {
                            errors.Add($"Archive decompressed size exceeds {MaxZipUncompressedBytes / (1024 * 1024)} MB limit.");
                            return;
                        }
                    }

                    // Reconcile declared vs actual decompressed length to catch spoofed ZIP headers.
                    totalUncompressed += actualEntryBytes - entry.Length;

                    if (DetectExecutableMagic(headBuf.AsSpan(0, headCaptured)) is string execKind)
                    {
                        errors.Add($"Archive entry '{name}' contains a blocked binary header ({execKind}).");
                        return;
                    }
                }

                entryNames.Add(name);
            }

            if (ext is ".mrpack" or ".mranim")
            {
                var manifestEntry = archive.GetEntry("manifest.json");
                if (manifestEntry is null)
                {
                    errors.Add($"'{ext}' archive is missing 'manifest.json'.");
                    return;
                }

                const int maxManifestBytes = 1024 * 1024;
                using var manifestStream = manifestEntry.Open();
                using var ms = new MemoryStream();
                var mBuf = new byte[8192];
                int mRead;
                while ((mRead = manifestStream.Read(mBuf, 0, mBuf.Length)) > 0)
                {
                    if (ms.Length + mRead > maxManifestBytes)
                    {
                        errors.Add("'manifest.json' exceeds maximum allowed size (1 MB).");
                        return;
                    }
                    ms.Write(mBuf, 0, mRead);
                }

                using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(ms.ToArray()));
                if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                    !doc.RootElement.TryGetProperty("pack_id", out var packIdEl) ||
                    packIdEl.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(packIdEl.GetString()))
                {
                    errors.Add("'manifest.json' is missing a valid 'pack_id'.");
                }
            }
            else if (ext == ".mrender")
            {
                if (!entryNames.Contains("project.json") &&
                    !entryNames.Contains("scene.json") &&
                    !entryNames.Contains("manifest.json"))
                {
                    errors.Add("'.mrender' archive is missing project/scene manifest JSON.");
                }
            }
        }
        catch (InvalidDataException ex)
        {
            errors.Add($"Corrupt ZIP archive: {ex.Message}");
        }
        catch (JsonException ex)
        {
            errors.Add($"Invalid JSON inside archive: {ex.Message}");
        }
    }
}
