using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Plugins;

/// <summary>
/// SHA-256 digest of a single file inside a plugin directory.
/// </summary>
public sealed record PluginFileDigest(
    string RelativePath,
    long SizeBytes,
    string Sha256Hex);

/// <summary>
/// Deterministic SHA-256 bundle fingerprint covering all relevant files in a plugin directory.
/// Any addition, deletion, or modification changes <see cref="BundleSha256Hex"/>.
/// </summary>
public sealed record PluginFingerprint(
    string BundleSha256Hex,
    IReadOnlyList<PluginFileDigest> Files)
{
    public string ShortFingerprint =>
        BundleSha256Hex.Length >= 16 ? BundleSha256Hex[..16] : BundleSha256Hex;
}

/// <summary>
/// Opt-in trust and runtime state for a discovered plugin.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PluginTrustState
{
    /// <summary>Newly discovered or revoked plugin; disabled until explicitly reviewed and trusted.</summary>
    Untrusted = 0,

    /// <summary>Reviewed and trusted at its current SHA-256 fingerprint, currently disabled by the user.</summary>
    TrustedDisabled = 1,

    /// <summary>Reviewed, trusted at its current SHA-256 fingerprint, and enabled.</summary>
    TrustedEnabled = 2,

    /// <summary>Previously trusted, but files changed on disk (SHA-256 mismatch); auto-disabled until re-reviewed.</summary>
    FingerprintChanged = 3,

    /// <summary>Manifest JSON failed validation and cannot be loaded.</summary>
    InvalidManifest = 4,

    /// <summary>Trusted and enabled, but failed to load or initialize at runtime.</summary>
    LoadError = 5
}

/// <summary>
/// Persisted user trust decision for a single plugin ID.
/// </summary>
public sealed record PluginTrustRecord
{
    [JsonPropertyName("plugin_id")]
    public required string PluginId { get; init; }

    [JsonPropertyName("trusted_sha256")]
    public required string TrustedSha256 { get; init; }

    [JsonPropertyName("trusted_version")]
    public string TrustedVersion { get; init; } = string.Empty;

    [JsonPropertyName("trusted_capabilities")]
    public IReadOnlyList<string> TrustedCapabilities { get; init; } = [];

    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; }

    [JsonPropertyName("trusted_at_utc")]
    public DateTimeOffset TrustedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Snapshot of a plugin discovered in the user plugins directory together with validation and trust state.
/// </summary>
public sealed record DiscoveredPlugin(
    string PluginId,
    string DirectoryPath,
    string ManifestPath,
    PluginManifest? Manifest,
    PluginFingerprint Fingerprint,
    PluginTrustState TrustState,
    PluginTrustRecord? TrustRecord,
    IReadOnlyList<string> ValidationErrors,
    IReadOnlyList<string> Warnings,
    string? RuntimeError = null)
{
    public bool CanLoad =>
        Manifest is not null &&
        ValidationErrors.Count == 0 &&
        TrustState == PluginTrustState.TrustedEnabled;

    public bool HasHighRiskCapabilities =>
        Manifest is not null &&
        (Manifest.IsAssemblyPlugin ||
         Manifest.Capabilities.Any(c => PluginCapabilityIds.GetRisk(c) == PluginCapabilityRisk.High));
}

internal sealed record PluginTrustStoreDocument
{
    public const int CurrentSchemaVersion = 1;

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("records")]
    public List<PluginTrustRecord> Records { get; init; } = [];
}

/// <summary>
/// Persistent opt-in trust store (<c>plugin_trust.json</c>) enforcing SHA-256 fingerprint pinning.
/// Plugins are strictly disabled by default until explicitly trusted by the user, and any file
/// change on disk invalidates trust until re-reviewed.
/// </summary>
public sealed class PluginTrustStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> IgnoredFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".DS_Store",
        "Thumbs.db",
        "desktop.ini"
    };

    private readonly string _trustFilePath;
    private readonly Dictionary<string, PluginTrustRecord> _records = new(StringComparer.Ordinal);

    public PluginTrustStore(string trustFilePath)
    {
        if (string.IsNullOrWhiteSpace(trustFilePath))
            throw new ArgumentException("Trust file path is required.", nameof(trustFilePath));

        _trustFilePath = trustFilePath;
    }

    public string TrustFilePath => _trustFilePath;
    public IReadOnlyCollection<PluginTrustRecord> Records => _records.Values;

    public void Load()
    {
        _records.Clear();
        if (!File.Exists(_trustFilePath))
            return;

        try
        {
            var json = File.ReadAllText(_trustFilePath);
            var doc = JsonSerializer.Deserialize<PluginTrustStoreDocument>(json, JsonOptions);
            if (doc?.Records is null)
                return;

            foreach (var rec in doc.Records)
            {
                if (string.IsNullOrWhiteSpace(rec.PluginId) || string.IsNullOrWhiteSpace(rec.TrustedSha256))
                    continue;

                var id = rec.PluginId.Trim().ToLowerInvariant();
                _records[id] = rec with
                {
                    PluginId = id,
                    TrustedSha256 = rec.TrustedSha256.Trim().ToLowerInvariant()
                };
            }
        }
        catch (Exception)
        {
            // Corrupted trust store fails closed: all plugins become untrusted/disabled.
            _records.Clear();
        }
    }

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_trustFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var doc = new PluginTrustStoreDocument
            {
                SchemaVersion = PluginTrustStoreDocument.CurrentSchemaVersion,
                Records = _records.Values.OrderBy(r => r.PluginId, StringComparer.Ordinal).ToList()
            };
            ModularRender.Core.Packaging.AtomicFileWriter.WriteAllText(_trustFilePath, JsonSerializer.Serialize(doc, JsonOptions));
        }
        catch (Exception)
        {
            // Ignore read-only environments gracefully.
        }
    }

    public PluginTrustRecord? TryGetRecord(string pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            return null;

        return _records.TryGetValue(pluginId.Trim().ToLowerInvariant(), out var record)
            ? record
            : null;
    }

    public PluginTrustState EvaluateTrustState(
        string pluginId,
        PluginFingerprint currentFingerprint,
        bool hasValidManifest)
    {
        if (!hasValidManifest)
            return PluginTrustState.InvalidManifest;

        var record = TryGetRecord(pluginId);
        if (record is null)
            return PluginTrustState.Untrusted;

        if (!string.Equals(record.TrustedSha256, currentFingerprint.BundleSha256Hex, StringComparison.OrdinalIgnoreCase))
            return PluginTrustState.FingerprintChanged;

        return record.Enabled
            ? PluginTrustState.TrustedEnabled
            : PluginTrustState.TrustedDisabled;
    }

    /// <summary>
    /// Records explicit user review and trust for a plugin at its current SHA-256 fingerprint.
    /// </summary>
    public PluginTrustRecord TrustPlugin(
        PluginManifest manifest,
        PluginFingerprint fingerprint,
        bool enableImmediately)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(fingerprint);

        var id = manifest.Id.Trim().ToLowerInvariant();
        var record = new PluginTrustRecord
        {
            PluginId = id,
            TrustedSha256 = fingerprint.BundleSha256Hex.ToLowerInvariant(),
            TrustedVersion = manifest.Version,
            TrustedCapabilities = manifest.Capabilities.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            Enabled = enableImmediately,
            TrustedAtUtc = DateTimeOffset.UtcNow
        };

        _records[id] = record;
        Save();
        return record;
    }

    /// <summary>
    /// Enables or disables a plugin. Enabling is rejected if the plugin is untrusted or its SHA-256 changed.
    /// </summary>
    public bool TrySetEnabled(string pluginId, PluginFingerprint currentFingerprint, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            return false;

        var id = pluginId.Trim().ToLowerInvariant();
        if (!_records.TryGetValue(id, out var existing))
            return false;

        if (enabled &&
            !string.Equals(existing.TrustedSha256, currentFingerprint.BundleSha256Hex, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        _records[id] = existing with { Enabled = enabled };
        Save();
        return true;
    }

    /// <summary>
    /// Revokes trust for a plugin and disables it immediately.
    /// </summary>
    public bool RevokeTrust(string pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            return false;

        var removed = _records.Remove(pluginId.Trim().ToLowerInvariant());
        if (removed)
            Save();
        return removed;
    }

    /// <summary>
    /// Computes a deterministic SHA-256 fingerprint over all files under <paramref name="pluginDirectory"/>.
    /// </summary>
    public static PluginFingerprint ComputeDirectoryFingerprint(string pluginDirectory)
    {
        if (string.IsNullOrWhiteSpace(pluginDirectory) || !Directory.Exists(pluginDirectory))
            return new PluginFingerprint(string.Empty, []);

        var rootFull = Path.GetFullPath(pluginDirectory);
        var filePaths = Directory.GetFiles(rootFull, "*", SearchOption.AllDirectories)
            .Where(path => !ShouldIgnorePath(rootFull, path))
            .OrderBy(path => NormalizeRelativePath(rootFull, path), StringComparer.Ordinal)
            .ToArray();

        var fileDigests = new List<PluginFileDigest>(filePaths.Length);
        using var bundleHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        foreach (var filePath in filePaths)
        {
            var relPath = NormalizeRelativePath(rootFull, filePath);
            using var fileStream = File.OpenRead(filePath);
            var fileLen = fileStream.Length;
            var fileSha = Convert.ToHexString(SHA256.HashData(fileStream)).ToLowerInvariant();
            fileDigests.Add(new PluginFileDigest(relPath, fileLen, fileSha));

            var header = Encoding.UTF8.GetBytes($"{relPath}\0{fileLen}\0{fileSha}\n");
            bundleHash.AppendData(header);
        }

        var bundleHex = Convert.ToHexString(bundleHash.GetHashAndReset()).ToLowerInvariant();
        return new PluginFingerprint(bundleHex, fileDigests);
    }

    private static bool ShouldIgnorePath(string rootFull, string filePath)
    {
        var fileName = Path.GetFileName(filePath);
        if (IgnoredFileNames.Contains(fileName))
            return true;

        var rel = NormalizeRelativePath(rootFull, filePath);
        var parts = rel.Split('/');
        foreach (var part in parts)
        {
            if (part.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase) ||
                part.Equals(".git", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeRelativePath(string rootFull, string filePath) =>
        Path.GetRelativePath(rootFull, filePath).Replace('\\', '/');
}
