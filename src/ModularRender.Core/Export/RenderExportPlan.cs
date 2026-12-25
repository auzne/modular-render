using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Export;

/// <summary>
/// Supported deterministic export target formats.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RenderOutputKind
{
    [JsonStringEnumMemberName("png")]
    PngSequence,

    [JsonStringEnumMemberName("exr")]
    ExrSequence,

    [JsonStringEnumMemberName("mp4")]
    Mp4Video,

    [JsonStringEnumMemberName("webm")]
    WebMVideo,

    [JsonStringEnumMemberName("mkv")]
    MkvVideo
}

/// <summary>
/// Deterministic frame sampling step produced by <see cref="RenderExportPlanner"/>.
/// </summary>
public readonly record struct RenderFrameStep(
    int FrameIndex,
    int FrameNumberOneBased,
    float TimeSeconds);

/// <summary>
/// Optional camera angle override for single or batch renders: locks rendering to a specific
/// <see cref="CameraShot"/> ID, a synthesized <see cref="DirectorShotPreset"/> angle, or a
/// fixed world camera pose (captured from the 3D Viewport).
/// </summary>
public sealed record CameraRenderOverride
{
    [JsonPropertyName("shot_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShotId { get; init; }

    [JsonPropertyName("director_preset")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DirectorShotPreset? DirectorPreset { get; init; }

    [JsonPropertyName("target_character_track_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TargetCharacterTrackId { get; init; }

    [JsonPropertyName("fixed_position")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SceneVec3? FixedPosition { get; init; }

    [JsonPropertyName("fixed_target")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SceneVec3? FixedTarget { get; init; }

    [JsonPropertyName("fixed_fov_degrees")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? FixedFovDegrees { get; init; }

    [JsonIgnore]
    public bool HasOverride =>
        !string.IsNullOrWhiteSpace(ShotId) ||
        DirectorPreset.HasValue ||
        (FixedPosition.HasValue && FixedTarget.HasValue);

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (FixedFovDegrees is float fov && (!float.IsFinite(fov) || fov < 5f || fov > 150f))
            errors.Add("CameraOverride FixedFovDegrees must be in [5, 150].");
        return errors;
    }
}

/// <summary>
/// Configuration describing a deterministic image-sequence or video render job.
/// </summary>
public sealed record RenderExportSettings
{
    public required string OutputPath { get; init; }
    public RenderOutputKind OutputKind { get; init; } = RenderOutputKind.Mp4Video;
    public int Width { get; init; } = 1280;
    public int Height { get; init; } = 720;
    public int FramesPerSecond { get; init; } = 30;
    public float StartTimeSeconds { get; init; }
    public float? EndTimeSeconds { get; init; }

    /// <summary>
    /// Optional 1-based inclusive start frame for chunked / multi-machine rendering (e.g. <c>--frame-range 1:150</c>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StartFrameOneBased { get; init; }

    /// <summary>
    /// Optional 1-based inclusive end frame for chunked / multi-machine rendering (e.g. <c>--frame-range 1:150</c>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EndFrameOneBased { get; init; }
    public LookbookPresetId? LookbookOverride { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CameraRenderOverride? CameraOverride { get; init; }
    public string? VideoCodec { get; init; }
    public int Crf { get; init; } = 18;
    public string? AudioInputPath { get; init; }
    public string? AudioCodec { get; init; }
    public string? FfmpegExecutablePath { get; init; }
    public VideoEncoderBackend EncoderBackend { get; init; } = VideoEncoderBackend.Auto;
    public bool UseAsyncPipeline { get; init; } = true;
    public int AsyncQueueCapacity { get; init; } = 6;
    public bool PreferNativeLibavEncoder { get; init; } = true;
    public RenderEngineKind RenderEngine { get; init; } = RenderEngineKind.GodotRealTime;
    public CyclesRenderSettings? CyclesSettings { get; init; }

    public bool IsVideo => OutputKind is RenderOutputKind.Mp4Video or RenderOutputKind.WebMVideo or RenderOutputKind.MkvVideo;
    public bool IsImageSequence => OutputKind is RenderOutputKind.PngSequence or RenderOutputKind.ExrSequence;

    public string ResolveContainerFormat() => OutputKind switch
    {
        RenderOutputKind.WebMVideo => "webm",
        RenderOutputKind.MkvVideo => "mkv",
        _ => "mp4"
    };

    public string ResolveVideoCodec(HardwareEncoderCapabilities? capabilities = null)
    {
        return FfmpegHardwareEncoders.ResolveCodec(OutputKind, VideoCodec, EncoderBackend, capabilities);
    }

    public string ResolveAudioCodec()
    {
        if (!string.IsNullOrWhiteSpace(AudioCodec))
            return AudioCodec.Trim();

        return OutputKind == RenderOutputKind.WebMVideo ? "libopus" : "aac";
    }

    public VideoExportSettings ToVideoExportSettings(HardwareEncoderCapabilities? capabilities = null) => new(
        OutputPath: OutputPath,
        Width: Width,
        Height: Height,
        FramesPerSecond: FramesPerSecond,
        ContainerFormat: ResolveContainerFormat(),
        VideoCodec: ResolveVideoCodec(capabilities),
        Crf: Crf,
        PixelFormat: VideoPixelFormat.Rgba8,
        AudioInputPath: AudioInputPath,
        AudioCodec: ResolveAudioCodec());

    /// <summary>
    /// Computes the deterministic zero-padded output file path for a 1-based image sequence frame.
    /// </summary>
    public string ResolveSequenceFramePath(int frameNumberOneBased)
    {
        var ext = OutputKind == RenderOutputKind.ExrSequence ? ".exr" : ".png";
        var trimmed = OutputPath.Trim();

        // If OutputPath ends with .png/.exr, treat it as a filename template/prefix in its parent dir.
        if (trimmed.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(".exr", StringComparison.OrdinalIgnoreCase))
        {
            var dir = Path.GetDirectoryName(trimmed);
            var stem = Path.GetFileNameWithoutExtension(trimmed);
            if (string.IsNullOrWhiteSpace(stem))
                stem = "frame";
            var fileName = string.Create(CultureInfo.InvariantCulture, $"{stem}_{frameNumberOneBased:D6}{ext}");
            return string.IsNullOrEmpty(dir) ? fileName : Path.Combine(dir, fileName);
        }

        // Otherwise treat OutputPath as target directory.
        var defaultName = string.Create(CultureInfo.InvariantCulture, $"frame_{frameNumberOneBased:D6}{ext}");
        return Path.Combine(trimmed, defaultName);
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(OutputPath))
            errors.Add("OutputPath must not be empty.");
        if (Width < 16 || Width > 7680)
            errors.Add("Width must be in [16, 7680].");
        if (Height < 16 || Height > 4320)
            errors.Add("Height must be in [16, 4320].");
        if (IsVideo && (Width % 2 != 0 || Height % 2 != 0))
            errors.Add("Video Width and Height must be even numbers for yuv420p compatibility.");
        if (FramesPerSecond < 1 || FramesPerSecond > 240)
            errors.Add("FramesPerSecond must be in [1, 240].");
        if (!float.IsFinite(StartTimeSeconds) || StartTimeSeconds < 0f)
            errors.Add("StartTimeSeconds must be >= 0.");
        if (EndTimeSeconds is float end && (!float.IsFinite(end) || end < StartTimeSeconds))
            errors.Add("EndTimeSeconds must be >= StartTimeSeconds when specified.");
        if (StartFrameOneBased is int sf && sf < 1)
            errors.Add("StartFrameOneBased must be >= 1 when specified.");
        if (EndFrameOneBased is int ef && ef < 1)
            errors.Add("EndFrameOneBased must be >= 1 when specified.");
        if (StartFrameOneBased is int sf2 && EndFrameOneBased is int ef2 && ef2 < sf2)
            errors.Add("EndFrameOneBased must be >= StartFrameOneBased.");
        if (Crf < 0 || Crf > 51)
            errors.Add("Crf must be in [0, 51].");
        if (!Enum.IsDefined(RenderEngine))
            errors.Add($"Unsupported RenderEngine '{RenderEngine}'.");
        if (RenderEngine == RenderEngineKind.BlenderCycles && CyclesSettings is not null)
            errors.AddRange(CyclesSettings.Validate());
        if (CameraOverride is not null)
            errors.AddRange(CameraOverride.Validate());
        return errors;
    }

    public static RenderOutputKind InferOutputKindFromPath(string path, RenderOutputKind fallback = RenderOutputKind.Mp4Video)
    {
        if (string.IsNullOrWhiteSpace(path))
            return fallback;

        var ext = Path.GetExtension(path);
        return ext.ToLowerInvariant() switch
        {
            ".mp4" => RenderOutputKind.Mp4Video,
            ".webm" => RenderOutputKind.WebMVideo,
            ".mkv" => RenderOutputKind.MkvVideo,
            ".exr" => RenderOutputKind.ExrSequence,
            ".png" => RenderOutputKind.PngSequence,
            _ => fallback
        };
    }
}

/// <summary>
/// Builds deterministic fixed-timestamp frame schedules from a timeline duration and <see cref="RenderExportSettings"/>.
/// </summary>
public static class RenderExportPlanner
{
    public static IReadOnlyList<RenderFrameStep> BuildFrameSchedule(
        float timelineTotalDurationSeconds,
        RenderExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var safeDuration = float.IsFinite(timelineTotalDurationSeconds) && timelineTotalDurationSeconds > 0f
            ? timelineTotalDurationSeconds
            : 0f;

        var start = safeDuration > 0f ? Math.Clamp(settings.StartTimeSeconds, 0f, safeDuration) : 0f;
        var end = settings.EndTimeSeconds is float explicitEnd
            ? Math.Clamp(explicitEnd, start, MathF.Max(start, safeDuration))
            : safeDuration;

        var span = MathF.Max(0f, end - start);
        var fps = Math.Clamp(settings.FramesPerSecond, 1, 240);
        var frameCount = span <= 1e-5f
            ? 1
            : Math.Max(1, (int)MathF.Ceiling((span * fps) - 1e-4f));

        var steps = new List<RenderFrameStep>(frameCount);
        var stepSeconds = 1f / fps;
        var minFrame = settings.StartFrameOneBased ?? 1;
        var maxFrame = settings.EndFrameOneBased ?? frameCount;
        for (var i = 0; i < frameCount; i++)
        {
            var frameOneBased = i + 1;
            if (frameOneBased < minFrame || frameOneBased > maxFrame)
                continue;

            var t = MathF.Min(end, start + (i * stepSeconds));
            steps.Add(new RenderFrameStep(i, frameOneBased, t));
        }

        return steps;
    }
}
