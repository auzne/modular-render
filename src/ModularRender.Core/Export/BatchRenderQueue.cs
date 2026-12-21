using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Export;

/// <summary>
/// Runtime execution status of a queued <see cref="BatchRenderJob"/>.
/// </summary>
public enum BatchRenderJobStatus
{
    Pending,
    Running,
    Succeeded,
    Failed,
    Cancelled,
    Skipped
}

/// <summary>
/// Whether a <see cref="BatchRenderJob"/> targets the currently open workspace scene
/// or loads an external <c>.mrender</c> project archive from disk.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BatchRenderJobSourceKind
{
    [JsonStringEnumMemberName("current_project")]
    CurrentProject,

    [JsonStringEnumMemberName("project_file")]
    ProjectFile
}

/// <summary>
/// Single render task inside a <see cref="BatchRenderQueueDocument"/> supporting camera overrides,
/// custom time ranges, Lookbook studio variants, external <c>.mrender</c> projects, and both
/// Godot Real-Time and headless Blender Cycles engines.
/// </summary>
public sealed record BatchRenderJob
{
    [JsonPropertyName("job_id")]
    public required string JobId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;

    [JsonPropertyName("source_kind")]
    public BatchRenderJobSourceKind SourceKind { get; init; } = BatchRenderJobSourceKind.CurrentProject;

    [JsonPropertyName("project_archive_path")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProjectArchivePath { get; init; }

    [JsonPropertyName("settings")]
    public required RenderExportSettings Settings { get; init; }

    [JsonIgnore]
    public BatchRenderJobStatus Status { get; init; } = BatchRenderJobStatus.Pending;

    [JsonIgnore]
    public double ProgressPercent { get; init; }

    [JsonIgnore]
    public int FramesRendered { get; init; }

    [JsonIgnore]
    public double ElapsedSeconds { get; init; }

    [JsonIgnore]
    public string? StatusDetail { get; init; }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(JobId))
            errors.Add("BatchRenderJob job_id must not be empty.");
        if (string.IsNullOrWhiteSpace(Name))
            errors.Add($"BatchRenderJob '{JobId}' name must not be empty.");
        if (SourceKind == BatchRenderJobSourceKind.ProjectFile && string.IsNullOrWhiteSpace(ProjectArchivePath))
            errors.Add($"BatchRenderJob '{Name}' requires project_archive_path when source_kind is project_file.");
        if (Settings is null)
            errors.Add($"BatchRenderJob '{Name}' settings must not be null.");
        else
            errors.AddRange(Settings.Validate());

        return errors;
    }
}

/// <summary>
/// Portable JSON document (<c>.mrbatch.json</c>) storing a multi-shot / batch render queue
/// for unattended sequential rendering in the UI or via headless CLI <c>--render-batch</c>.
/// </summary>
public sealed record BatchRenderQueueDocument
{
    public const int CurrentSchemaVersion = 1;
    public const string FileExtension = ".mrbatch.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("queue_name")]
    public string QueueName { get; init; } = "Render Queue";

    [JsonPropertyName("stop_on_error")]
    public bool StopOnError { get; init; }

    [JsonPropertyName("jobs")]
    public IReadOnlyList<BatchRenderJob> Jobs { get; init; } = [];

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (SchemaVersion < 1)
            errors.Add("schema_version must be >= 1.");

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var seenOutputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Jobs.Count; i++)
        {
            var job = Jobs[i];
            if (!string.IsNullOrWhiteSpace(job.JobId) && !seenIds.Add(job.JobId))
                errors.Add($"Duplicate job_id '{job.JobId}'.");

            errors.AddRange(job.Validate());

            if (job.Enabled && !string.IsNullOrWhiteSpace(job.Settings?.OutputPath))
            {
                var normalizedOut = NormalizePathKey(job.Settings.OutputPath);
                if (seenOutputs.TryGetValue(normalizedOut, out var otherJob))
                    errors.Add($"Output path collision between '{otherJob}' and '{job.Name}': '{job.Settings.OutputPath}'.");
                else
                    seenOutputs[normalizedOut] = job.Name;
            }
        }

        return errors;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static BatchRenderQueueDocument FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var doc = JsonSerializer.Deserialize<BatchRenderQueueDocument>(json, JsonOptions)
            ?? throw new InvalidDataException("Batch render queue JSON deserialized to null.");
        return doc with { Jobs = doc.Jobs ?? [] };
    }

    public void SaveToFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(filePath, ToJson());
    }

    public static BatchRenderQueueDocument LoadFromFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return FromJson(File.ReadAllText(filePath));
    }

    private static string NormalizePathKey(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch (Exception)
        {
            return path.Trim();
        }
    }
}

/// <summary>
/// Pure-C# helper generating multi-shot, Lookbook-variant, multi-camera-angle, and multi-project
/// batch render jobs with collision-free output filenames.
/// </summary>
public static class BatchRenderQueuePlanner
{
    public static IReadOnlyList<BatchRenderJob> BuildShotJobs(
        SceneProject project,
        RenderExportSettings templateSettings,
        string outputDirectory,
        string filePrefix,
        IEnumerable<string>? existingOutputPaths = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(templateSettings);

        var shots = project.CameraTrack.Shots
            .OrderBy(s => s.StartTime)
            .ThenBy(s => s.ShotId, StringComparer.Ordinal)
            .ToArray();
        if (shots.Length == 0)
            return [];

        var usedPaths = CreateUsedPathSet(existingOutputPaths);
        var cleanPrefix = SanitizeFileToken(filePrefix, "scene");
        var ext = GetOutputExtension(templateSettings.OutputKind);
        var jobs = new List<BatchRenderJob>(shots.Length);

        for (var i = 0; i < shots.Length; i++)
        {
            var shot = shots[i];
            var shotSlug = SanitizeFileToken(shot.EffectiveLabel, $"shot{i + 1:D2}");
            var fileName = $"{cleanPrefix}_shot{i + 1:D2}_{shotSlug}{ext}";
            var outPath = ResolveUniqueOutputPath(CombineDirAndName(outputDirectory, fileName), usedPaths);

            jobs.Add(new BatchRenderJob
            {
                JobId = $"job_{Guid.NewGuid():N}"[..16],
                Name = $"Shot {i + 1}: {shot.EffectiveLabel}",
                Enabled = true,
                SourceKind = BatchRenderJobSourceKind.CurrentProject,
                Settings = templateSettings with
                {
                    OutputPath = outPath,
                    StartTimeSeconds = MathF.Max(0f, shot.StartTime),
                    EndTimeSeconds = MathF.Max(shot.StartTime + 0.05f, shot.EndTime),
                    CameraOverride = new CameraRenderOverride { ShotId = shot.ShotId }
                }
            });
        }

        return jobs;
    }

    public static IReadOnlyList<BatchRenderJob> BuildLookbookVariantJobs(
        RenderExportSettings templateSettings,
        string outputDirectory,
        string filePrefix,
        IReadOnlyList<LookbookPresetId>? presets = null,
        IEnumerable<string>? existingOutputPaths = null)
    {
        ArgumentNullException.ThrowIfNull(templateSettings);

        var targetPresets = presets is { Count: > 0 }
            ? presets
            : Enum.GetValues<LookbookPresetId>();

        var usedPaths = CreateUsedPathSet(existingOutputPaths);
        var cleanPrefix = SanitizeFileToken(filePrefix, "scene");
        var ext = GetOutputExtension(templateSettings.OutputKind);
        var jobs = new List<BatchRenderJob>(targetPresets.Count);

        foreach (var preset in targetPresets)
        {
            var presetSlug = SanitizeFileToken(preset.ToString(), "lookbook");
            var fileName = $"{cleanPrefix}_{presetSlug}{ext}";
            var outPath = ResolveUniqueOutputPath(CombineDirAndName(outputDirectory, fileName), usedPaths);
            var displayLabel = LookbookPresetCatalog.Get(preset).DisplayName;

            jobs.Add(new BatchRenderJob
            {
                JobId = $"job_{Guid.NewGuid():N}"[..16],
                Name = $"Lookbook: {displayLabel}",
                Enabled = true,
                SourceKind = BatchRenderJobSourceKind.CurrentProject,
                Settings = templateSettings with
                {
                    OutputPath = outPath,
                    LookbookOverride = preset
                }
            });
        }

        return jobs;
    }

    public static IReadOnlyList<BatchRenderJob> BuildCameraAngleVariantJobs(
        RenderExportSettings templateSettings,
        string outputDirectory,
        string filePrefix,
        IReadOnlyList<DirectorShotPreset>? presets = null,
        string? targetCharacterTrackId = null,
        IEnumerable<string>? existingOutputPaths = null)
    {
        ArgumentNullException.ThrowIfNull(templateSettings);

        var targetPresets = presets is { Count: > 0 }
            ? presets
            :
            [
                DirectorShotPreset.EstablishingWide,
                DirectorShotPreset.MediumTracking,
                DirectorShotPreset.OverTheShoulder,
                DirectorShotPreset.CloseUpPortrait,
                DirectorShotPreset.HeroOrbit
            ];

        var usedPaths = CreateUsedPathSet(existingOutputPaths);
        var cleanPrefix = SanitizeFileToken(filePrefix, "scene");
        var ext = GetOutputExtension(templateSettings.OutputKind);
        var jobs = new List<BatchRenderJob>(targetPresets.Count);

        foreach (var preset in targetPresets)
        {
            var presetSlug = SanitizeFileToken(preset.ToString(), "angle");
            var fileName = $"{cleanPrefix}_{presetSlug}{ext}";
            var outPath = ResolveUniqueOutputPath(CombineDirAndName(outputDirectory, fileName), usedPaths);
            var displayLabel = CameraShot.GetPresetDisplayName(preset);

            jobs.Add(new BatchRenderJob
            {
                JobId = $"job_{Guid.NewGuid():N}"[..16],
                Name = $"Angle: {displayLabel}",
                Enabled = true,
                SourceKind = BatchRenderJobSourceKind.CurrentProject,
                Settings = templateSettings with
                {
                    OutputPath = outPath,
                    CameraOverride = new CameraRenderOverride
                    {
                        DirectorPreset = preset,
                        TargetCharacterTrackId = string.IsNullOrWhiteSpace(targetCharacterTrackId) ? null : targetCharacterTrackId
                    }
                }
            });
        }

        return jobs;
    }

    public static IReadOnlyList<BatchRenderJob> BuildProjectFileJobs(
        IReadOnlyList<string> projectArchivePaths,
        RenderExportSettings templateSettings,
        string outputDirectory,
        IEnumerable<string>? existingOutputPaths = null)
    {
        ArgumentNullException.ThrowIfNull(projectArchivePaths);
        ArgumentNullException.ThrowIfNull(templateSettings);

        var usedPaths = CreateUsedPathSet(existingOutputPaths);
        var ext = GetOutputExtension(templateSettings.OutputKind);
        var jobs = new List<BatchRenderJob>(projectArchivePaths.Count);

        foreach (var rawPath in projectArchivePaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                continue;

            var fullProjPath = Path.GetFullPath(rawPath.Trim());
            var stem = Path.GetFileNameWithoutExtension(fullProjPath);
            var slug = SanitizeFileToken(stem, "project");
            var outPath = ResolveUniqueOutputPath(CombineDirAndName(outputDirectory, $"{slug}{ext}"), usedPaths);

            jobs.Add(new BatchRenderJob
            {
                JobId = $"job_{Guid.NewGuid():N}"[..16],
                Name = string.IsNullOrWhiteSpace(stem) ? Path.GetFileName(fullProjPath) : stem,
                Enabled = true,
                SourceKind = BatchRenderJobSourceKind.ProjectFile,
                ProjectArchivePath = fullProjPath,
                Settings = templateSettings with
                {
                    OutputPath = outPath,
                    StartTimeSeconds = 0f,
                    EndTimeSeconds = null,
                    CameraOverride = null
                }
            });
        }

        return jobs;
    }

    public static string ResolveUniqueOutputPath(string desiredPath, HashSet<string> usedPaths)
    {
        ArgumentNullException.ThrowIfNull(usedPaths);
        var trimmed = desiredPath.Trim();
        if (usedPaths.Add(trimmed))
            return trimmed;

        var dir = Path.GetDirectoryName(trimmed) ?? string.Empty;
        var ext = Path.GetExtension(trimmed);
        var stem = Path.GetFileNameWithoutExtension(trimmed);
        if (string.IsNullOrWhiteSpace(stem))
            stem = "render";

        for (var suffix = 2; suffix < 10_000; suffix++)
        {
            var candidate = string.IsNullOrEmpty(dir)
                ? $"{stem}_{suffix}{ext}"
                : Path.Combine(dir, $"{stem}_{suffix}{ext}");
            if (usedPaths.Add(candidate))
                return candidate;
        }

        return trimmed;
    }

    public static string GetOutputExtension(RenderOutputKind kind) => kind switch
    {
        RenderOutputKind.WebMVideo => ".webm",
        RenderOutputKind.MkvVideo => ".mkv",
        RenderOutputKind.PngSequence => ".png",
        RenderOutputKind.ExrSequence => ".exr",
        _ => ".mp4"
    };

    public static string SanitizeFileToken(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        var chars = new List<char>(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (char.IsLetterOrDigit(ch))
                chars.Add(char.ToLowerInvariant(ch));
            else if (ch is '-' or '_' or ' ')
            {
                if (chars.Count > 0 && chars[^1] != '_')
                    chars.Add('_');
            }
        }

        var clean = new string(chars.ToArray()).Trim('_');
        if (clean.Length > 40)
            clean = clean[..40].TrimEnd('_');
        return string.IsNullOrWhiteSpace(clean) ? fallback : clean;
    }

    private static HashSet<string> CreateUsedPathSet(IEnumerable<string>? existing)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (existing is not null)
        {
            foreach (var p in existing)
            {
                if (!string.IsNullOrWhiteSpace(p))
                    set.Add(p.Trim());
            }
        }

        return set;
    }

    private static string CombineDirAndName(string? dir, string fileName)
        => string.IsNullOrWhiteSpace(dir) ? fileName : Path.Combine(dir.Trim(), fileName);
}
