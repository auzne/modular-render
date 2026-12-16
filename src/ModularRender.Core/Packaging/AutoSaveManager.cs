using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Packs;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Metadata header stored inside every background auto-save recovery snapshot.
/// </summary>
public sealed record AutoSaveSnapshotMetadata
{
    public const int CurrentSchemaVersion = 1;

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("snapshot_id")]
    public required string SnapshotId { get; init; }

    [JsonPropertyName("session_id")]
    public required string SessionId { get; init; }

    [JsonPropertyName("process_id")]
    public int ProcessId { get; init; }

    [JsonPropertyName("project_id")]
    public required string ProjectId { get; init; }

    [JsonPropertyName("project_name")]
    public required string ProjectName { get; init; }

    [JsonPropertyName("source_project_path")]
    public string? SourceProjectPath { get; init; }

    [JsonPropertyName("saved_utc")]
    public DateTimeOffset SavedUtc { get; init; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("character_count")]
    public int CharacterCount { get; init; }

    [JsonPropertyName("duration_seconds")]
    public float DurationSeconds { get; init; }

    [JsonPropertyName("app_version")]
    public string AppVersion { get; init; } = "1.0.0";
}

/// <summary>
/// Full on-disk representation of an auto-save backup snapshot (<c>*.mrbackup.json</c>).
/// </summary>
public sealed record AutoSaveSnapshotDocument
{
    [JsonPropertyName("metadata")]
    public required AutoSaveSnapshotMetadata Metadata { get; init; }

    [JsonPropertyName("project_json")]
    public required string ProjectJson { get; init; }
}

/// <summary>
/// Discovered recovery snapshot entry backed by an on-disk backup file.
/// </summary>
public sealed record AutoSaveRecoveryEntry
{
    public required string FilePath { get; init; }
    public required AutoSaveSnapshotMetadata Metadata { get; init; }
}

/// <summary>
/// Groups one or more rolling auto-save snapshots produced by a single crashed editing session,
/// ordered newest-first so the UI can present one clean recovery item per unexpected exit while
/// still letting the user pick an earlier rolling backup if desired.
/// </summary>
public sealed record AutoSaveRecoverySession
{
    public required string SessionId { get; init; }
    public required IReadOnlyList<AutoSaveRecoveryEntry> Snapshots { get; init; }

    public AutoSaveRecoveryEntry Latest => Snapshots[0];
}

/// <summary>
/// Result returned when recovering a <see cref="SceneProject"/> from an auto-save snapshot.
/// </summary>
public sealed record AutoSaveRecoveryResult
{
    public SceneProject? Project { get; init; }
    public AutoSaveSnapshotMetadata? Metadata { get; init; }
    public IReadOnlyList<string> LoadedEmbeddedPackIds { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<string> Errors { get; init; } = [];

    public bool IsSuccess => Project is not null && Errors.Count == 0;
}

/// <summary>
/// Pure-C# manager for periodic background auto-save snapshots and unexpected-exit crash recovery.
/// Writes atomic JSON backup files under the platform config directory (<c>autosave/</c>), prunes
/// rolling backups per session, detects stale snapshots left behind by crashed processes, and
/// cleans up active session backups on normal save or clean shutdown.
/// </summary>
public sealed class AutoSaveManager
{
    public const string SnapshotFileExtension = ".mrbackup.json";
    public const string TempFileExtension = ".mrbackup.tmp";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly string _directoryPath;
    private readonly string _sessionId;
    private readonly int _processId;
    private readonly string _appVersion;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<int, DateTimeOffset, bool> _isProcessAlive;
    private readonly object _ioLock = new();
    private int _sequenceCounter;

    public AutoSaveManager(
        string directoryPath,
        string appVersion = "1.0.0",
        string? sessionId = null,
        int? processId = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<int, DateTimeOffset, bool>? isProcessAlive = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        _directoryPath = Path.GetFullPath(directoryPath);
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "1.0.0" : appVersion.Trim();
        _sessionId = SanitizeToken(string.IsNullOrWhiteSpace(sessionId) ? Guid.NewGuid().ToString("N")[..12] : sessionId);
        _processId = processId ?? Environment.ProcessId;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _isProcessAlive = isProcessAlive ?? DefaultIsProcessAlive;
    }

    public string DirectoryPath => _directoryPath;
    public string SessionId => _sessionId;
    public int ProcessId => _processId;

    /// <summary>
    /// Atomically writes a new auto-save backup snapshot for the current editing session and prunes
    /// any older rolling snapshots for this session exceeding <paramref name="maxBackupsPerSession"/>.
    /// Safe to invoke from a background worker thread.
    /// </summary>
    public AutoSaveRecoveryEntry WriteSnapshot(
        string projectId,
        string projectName,
        string projectJson,
        string? sourceProjectPath,
        int characterCount,
        float durationSeconds,
        int maxBackupsPerSession = 5)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectJson);

        var safeName = string.IsNullOrWhiteSpace(projectName) ? "Untitled Scene" : projectName.Trim();
        var maxKeep = Math.Clamp(maxBackupsPerSession, 1, 20);
        var normalizedSource = string.IsNullOrWhiteSpace(sourceProjectPath) ? null : Path.GetFullPath(sourceProjectPath);

        lock (_ioLock)
        {
            Directory.CreateDirectory(_directoryPath);

            var seq = ++_sequenceCounter;
            var now = _utcNow();
            var snapshotId = $"{_sessionId}_{now.UtcTicks:D19}_{seq:D4}";
            var fileName = $"autosave_{snapshotId}{SnapshotFileExtension}";
            var targetPath = Path.Combine(_directoryPath, fileName);
            var tempPath = Path.Combine(_directoryPath, $"autosave_{snapshotId}{TempFileExtension}");

            var metadata = new AutoSaveSnapshotMetadata
            {
                SnapshotId = snapshotId,
                SessionId = _sessionId,
                ProcessId = _processId,
                ProjectId = projectId.Trim(),
                ProjectName = safeName,
                SourceProjectPath = normalizedSource,
                SavedUtc = now,
                CharacterCount = Math.Max(0, characterCount),
                DurationSeconds = float.IsFinite(durationSeconds) ? Math.Max(0f, durationSeconds) : 0f,
                AppVersion = _appVersion
            };

            var document = new AutoSaveSnapshotDocument
            {
                Metadata = metadata,
                ProjectJson = projectJson
            };

            var serialized = JsonSerializer.Serialize(document, JsonOptions);
            File.WriteAllText(tempPath, serialized);
            File.Move(tempPath, targetPath, overwrite: true);

            PruneSessionSnapshotsLocked(_sessionId, maxKeep);

            return new AutoSaveRecoveryEntry
            {
                FilePath = targetPath,
                Metadata = metadata
            };
        }
    }

    /// <summary>
    /// Scans the auto-save directory for recoverable snapshots left behind by previous crashed
    /// sessions (excluding the current session and any other currently running Modular Render process).
    /// Also removes stale temporary files left by interrupted writes.
    /// </summary>
    public IReadOnlyList<AutoSaveRecoverySession> DiscoverRecoverableSessions()
    {
        lock (_ioLock)
        {
            if (!Directory.Exists(_directoryPath))
                return [];

            CleanupStaleTempFilesLocked();

            var entries = new List<AutoSaveRecoveryEntry>();
            foreach (var filePath in Directory.EnumerateFiles(_directoryPath, $"*{SnapshotFileExtension}", SearchOption.TopDirectoryOnly))
            {
                var doc = TryReadSnapshotDocument(filePath);
                if (doc is null || string.IsNullOrWhiteSpace(doc.ProjectJson))
                    continue;

                var meta = doc.Metadata;
                if (string.Equals(meta.SessionId, _sessionId, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (meta.ProcessId > 0 && meta.ProcessId != _processId && _isProcessAlive(meta.ProcessId, meta.SavedUtc))
                    continue;

                entries.Add(new AutoSaveRecoveryEntry
                {
                    FilePath = filePath,
                    Metadata = meta
                });
            }

            if (entries.Count == 0)
                return [];

            return entries
                .GroupBy(e => e.Metadata.SessionId, StringComparer.OrdinalIgnoreCase)
                .Select(group => new AutoSaveRecoverySession
                {
                    SessionId = group.Key,
                    Snapshots = group
                        .OrderByDescending(e => e.Metadata.SavedUtc)
                        .ThenByDescending(e => e.FilePath, StringComparer.Ordinal)
                        .ToArray()
                })
                .OrderByDescending(s => s.Latest.Metadata.SavedUtc)
                .ToArray();
        }
    }

    /// <summary>
    /// Loads a <see cref="SceneProject"/> from an auto-save snapshot file. When the snapshot originated
    /// from an existing <c>.mrender</c> archive that is still present on disk, embedded packs and
    /// extracted custom assets are hydrated first so recovered timelines resolve all assets seamlessly.
    /// </summary>
    public static AutoSaveRecoveryResult LoadSnapshotForRecovery(
        string snapshotFilePath,
        AnimationLibrary library,
        MultiPackAssetResolver assetResolver,
        string? extractionCacheRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotFilePath);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(assetResolver);

        if (!File.Exists(snapshotFilePath))
        {
            return new AutoSaveRecoveryResult
            {
                Errors = [$"Recovery snapshot file does not exist: '{snapshotFilePath}'."]
            };
        }

        var doc = TryReadSnapshotDocument(snapshotFilePath);
        if (doc is null || string.IsNullOrWhiteSpace(doc.ProjectJson))
        {
            return new AutoSaveRecoveryResult
            {
                Errors = [$"Recovery snapshot '{Path.GetFileName(snapshotFilePath)}' is unreadable or corrupted."]
            };
        }

        var warnings = new List<string>();
        var loadedEmbeddedPacks = new List<string>();
        IReadOnlyDictionary<string, string>? extractedAssets = null;

        // If the crashed project came from a saved .mrender archive, hydrate any embedded packs & assets first.
        var sourceArchive = doc.Metadata.SourceProjectPath;
        if (!string.IsNullOrWhiteSpace(sourceArchive) && File.Exists(sourceArchive))
        {
            var sourceLoad = ProjectPackager.LoadFromArchive(sourceArchive, library, assetResolver, extractionCacheRoot);
            if (sourceLoad.IsSuccess)
            {
                loadedEmbeddedPacks.AddRange(sourceLoad.LoadedEmbeddedPackIds);
                extractedAssets = sourceLoad.ExtractedAssetPaths;
                warnings.AddRange(sourceLoad.Warnings);
            }
            else if (sourceLoad.Errors.Count > 0)
            {
                warnings.Add($"Could not hydrate embedded resources from '{Path.GetFileName(sourceArchive)}': {sourceLoad.Errors[0]}");
            }
        }

        SceneProject recoveredProject;
        try
        {
            recoveredProject = SceneProject.FromJson(doc.ProjectJson);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidDataException)
        {
            return new AutoSaveRecoveryResult
            {
                Metadata = doc.Metadata,
                Errors = [$"Failed to deserialize recovered scene: {ex.Message}"]
            };
        }

        if (extractedAssets is { Count: > 0 })
            ProjectPackager.RemapMissingExternalPaths(recoveredProject, extractedAssets);

        return new AutoSaveRecoveryResult
        {
            Project = recoveredProject,
            Metadata = doc.Metadata,
            LoadedEmbeddedPackIds = loadedEmbeddedPacks,
            Warnings = warnings
        };
    }

    /// <summary>
    /// Deletes all snapshots belonging to a specific session ID (e.g., when discarding a crash backup
    /// or after the current session saves/closes cleanly).
    /// </summary>
    public int DeleteSessionSnapshots(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return 0;

        lock (_ioLock)
        {
            return DeleteSessionSnapshotsLocked(sessionId);
        }
    }

    /// <summary>
    /// Deletes a single snapshot file safely.
    /// </summary>
    public bool DeleteSnapshotFile(string snapshotFilePath)
    {
        if (string.IsNullOrWhiteSpace(snapshotFilePath))
            return false;

        lock (_ioLock)
        {
            return TryDeleteFile(snapshotFilePath);
        }
    }

    /// <summary>
    /// Deletes all snapshots created by the current active session (called after a manual save or
    /// when switching to another project).
    /// </summary>
    public int ClearCurrentSessionSnapshots() => DeleteSessionSnapshots(_sessionId);

    /// <summary>
    /// Marks a clean application shutdown by removing all snapshots belonging to the current session
    /// (and optionally an adopted recovered session that the user saved or chose to discard).
    /// </summary>
    public void MarkCleanShutdown(string? adoptedRecoverySessionId = null)
    {
        lock (_ioLock)
        {
            DeleteSessionSnapshotsLocked(_sessionId);
            if (!string.IsNullOrWhiteSpace(adoptedRecoverySessionId))
                DeleteSessionSnapshotsLocked(adoptedRecoverySessionId);
            CleanupStaleTempFilesLocked();
        }
    }

    /// <summary>
    /// Deletes every recoverable crashed session currently discovered.
    /// </summary>
    public int DiscardAllRecoverableSessions()
    {
        lock (_ioLock)
        {
            var sessions = DiscoverRecoverableSessions();
            var deleted = 0;
            foreach (var session in sessions)
                deleted += DeleteSessionSnapshotsLocked(session.SessionId);
            return deleted;
        }
    }

    private void PruneSessionSnapshotsLocked(string sessionId, int maxKeep)
    {
        if (!Directory.Exists(_directoryPath))
            return;

        var sessionFiles = new List<(string Path, DateTimeOffset SavedUtc)>();
        foreach (var filePath in Directory.EnumerateFiles(_directoryPath, $"*{SnapshotFileExtension}", SearchOption.TopDirectoryOnly))
        {
            var doc = TryReadSnapshotDocument(filePath);
            if (doc is null)
                continue;

            if (string.Equals(doc.Metadata.SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
                sessionFiles.Add((filePath, doc.Metadata.SavedUtc));
        }

        if (sessionFiles.Count <= maxKeep)
            return;

        var toDelete = sessionFiles
            .OrderByDescending(x => x.SavedUtc)
            .ThenByDescending(x => x.Path, StringComparer.Ordinal)
            .Skip(maxKeep);

        foreach (var (path, _) in toDelete)
            TryDeleteFile(path);
    }

    private int DeleteSessionSnapshotsLocked(string sessionId)
    {
        if (!Directory.Exists(_directoryPath))
            return 0;

        var deleted = 0;
        foreach (var filePath in Directory.EnumerateFiles(_directoryPath, $"*{SnapshotFileExtension}", SearchOption.TopDirectoryOnly))
        {
            var doc = TryReadSnapshotDocument(filePath);
            if (doc is not null && string.Equals(doc.Metadata.SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
            {
                if (TryDeleteFile(filePath))
                    deleted++;
            }
        }

        return deleted;
    }

    private void CleanupStaleTempFilesLocked()
    {
        if (!Directory.Exists(_directoryPath))
            return;

        var cutoff = _utcNow().AddMinutes(-5);
        foreach (var tmpPath in Directory.EnumerateFiles(_directoryPath, $"*{TempFileExtension}", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var lastWriteUtc = new DateTimeOffset(File.GetLastWriteTimeUtc(tmpPath), TimeSpan.Zero);
                if (lastWriteUtc < cutoff)
                    TryDeleteFile(tmpPath);
            }
            catch (Exception)
            {
                // Ignore inaccessible temp files.
            }
        }
    }

    private static AutoSaveSnapshotDocument? TryReadSnapshotDocument(string filePath)
    {
        try
        {
            var json = File.ReadAllText(filePath);
            if (string.IsNullOrWhiteSpace(json))
                return null;

            var doc = JsonSerializer.Deserialize<AutoSaveSnapshotDocument>(json, JsonOptions);
            if (doc?.Metadata is null || string.IsNullOrWhiteSpace(doc.Metadata.SessionId))
                return null;

            return doc;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
        }
        catch (Exception)
        {
            // Ignore locked or already-removed files.
        }

        return false;
    }

    private static bool DefaultIsProcessAlive(int pid, DateTimeOffset snapshotSavedUtc)
    {
        if (pid <= 0)
            return false;

        try
        {
            using var proc = Process.GetProcessById(pid);
            if (proc.HasExited)
                return false;

            // Guard against OS PID reuse after a reboot or long uptime: a live process that actually
            // wrote this snapshot must have started on or before the snapshot's timestamp (with small clock slack).
            try
            {
                var startUtc = new DateTimeOffset(proc.StartTime.ToUniversalTime(), TimeSpan.Zero);
                if (startUtc > snapshotSavedUtc.AddSeconds(30))
                    return false;
            }
            catch (Exception)
            {
                // StartTime may be restricted on some platforms; treat as alive if process lookup succeeded.
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string SanitizeToken(string raw)
    {
        var trimmed = raw.Trim();
        Span<char> buf = stackalloc char[Math.Min(trimmed.Length, 32)];
        var idx = 0;
        foreach (var ch in trimmed)
        {
            if (idx >= buf.Length)
                break;
            buf[idx++] = char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_';
        }

        var token = new string(buf[..idx]).Trim('_');
        return string.IsNullOrEmpty(token) ? "session" : token.ToLowerInvariant();
    }

    /// <summary>
    /// Formats a snapshot timestamp in local time for display in recovery lists.
    /// </summary>
    public static string FormatSnapshotTimestamp(DateTimeOffset savedUtc) =>
        savedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
