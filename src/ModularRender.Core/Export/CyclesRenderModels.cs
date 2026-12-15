using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Export;

/// <summary>
/// Rendering backend selected for video or image-sequence export.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RenderEngineKind
{
    /// <summary>
    /// Built-in deterministic Godot 4 renderer (Lightweight/Stylized and Real-Time PBR).
    /// </summary>
    [JsonStringEnumMemberName("godot")]
    GodotRealTime = 0,

    /// <summary>
    /// Offline photorealistic path-tracing bridge via headless Blender Cycles (Step 4.5).
    /// </summary>
    [JsonStringEnumMemberName("cycles")]
    BlenderCycles = 1
}

/// <summary>
/// Compute device preference passed to headless Blender Cycles.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CyclesDevicePreference
{
    [JsonStringEnumMemberName("auto")]
    AutoGpu = 0,

    [JsonStringEnumMemberName("cpu")]
    Cpu = 1,

    [JsonStringEnumMemberName("cuda")]
    Cuda = 2,

    [JsonStringEnumMemberName("optix")]
    OptiX = 3,

    [JsonStringEnumMemberName("hip")]
    Hip = 4,

    [JsonStringEnumMemberName("oneapi")]
    OneApi = 5,

    [JsonStringEnumMemberName("metal")]
    Metal = 6
}

/// <summary>
/// Cycles path-tracing denoiser mode.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CyclesDenoiserMode
{
    [JsonStringEnumMemberName("oidn")]
    OpenImageDenoise = 0,

    [JsonStringEnumMemberName("optix")]
    OptiX = 1,

    [JsonStringEnumMemberName("none")]
    None = 2
}

/// <summary>
/// Blender color management view transform applied to rendered Cycles frames.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CyclesColorManagementMode
{
    [JsonStringEnumMemberName("agx")]
    AgX = 0,

    [JsonStringEnumMemberName("filmic")]
    Filmic = 1,

    [JsonStringEnumMemberName("standard")]
    Standard = 2
}

/// <summary>
/// Quick quality presets configuring sample count, adaptive noise threshold, and light bounces.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CyclesQualityPreset
{
    [JsonStringEnumMemberName("draft")]
    DraftPreview = 0,

    [JsonStringEnumMemberName("balanced")]
    Balanced = 1,

    [JsonStringEnumMemberName("cinematic")]
    Cinematic = 2,

    [JsonStringEnumMemberName("custom")]
    Custom = 3
}

/// <summary>
/// Stage of the Step 4.5 offline Blender Cycles pipeline.
/// </summary>
public enum CyclesRenderStage
{
    ExportingScene = 0,
    RenderingFrames = 1,
    EncodingVideo = 2,
    Completed = 3
}

/// <summary>
/// Configuration parameters controlling headless Blender Cycles offline photorealistic rendering.
/// </summary>
public sealed record CyclesRenderSettings
{
    public CyclesQualityPreset QualityPreset { get; init; } = CyclesQualityPreset.Balanced;
    public int Samples { get; init; } = 96;
    public bool UseAdaptiveSampling { get; init; } = true;
    public float AdaptiveThreshold { get; init; } = 0.015f;
    public CyclesDevicePreference Device { get; init; } = CyclesDevicePreference.AutoGpu;
    public CyclesDenoiserMode Denoiser { get; init; } = CyclesDenoiserMode.OpenImageDenoise;
    public CyclesColorManagementMode ColorManagement { get; init; } = CyclesColorManagementMode.AgX;
    public int MaxBounces { get; init; } = 8;
    public int DiffuseBounces { get; init; } = 4;
    public int GlossyBounces { get; init; } = 4;
    public int TransmissionBounces { get; init; } = 6;
    public int TransparentMaxBounces { get; init; } = 8;
    public bool UseDepthOfField { get; init; } = true;
    public float DofFStop { get; init; } = 2.8f;
    public bool UseMotionBlur { get; init; } = false;
    public float MotionBlurShutter { get; init; } = 0.5f;
    public bool UseTransparentBackground { get; init; } = false;
    public bool IncludeReferenceFloor { get; init; } = true;
    public bool KeepIntermediateFiles { get; init; } = false;

    /// <summary>
    /// Optional path to save a packed <c>.blend</c> copy of the auto-configured Cycles scene before rendering.
    /// </summary>
    public string? SaveBlendFilePath { get; init; }

    /// <summary>
    /// Optional explicit Blender executable path (falls back to App Settings, <c>MODULAR_RENDER_BLENDER</c>, and <c>PATH</c>).
    /// </summary>
    public string? BlenderExecutablePath { get; init; }

    public static CyclesRenderSettings FromPreset(CyclesQualityPreset preset) => preset switch
    {
        CyclesQualityPreset.DraftPreview => new CyclesRenderSettings
        {
            QualityPreset = CyclesQualityPreset.DraftPreview,
            Samples = 32,
            UseAdaptiveSampling = true,
            AdaptiveThreshold = 0.05f,
            MaxBounces = 4,
            DiffuseBounces = 2,
            GlossyBounces = 2,
            TransmissionBounces = 4,
            TransparentMaxBounces = 6
        },
        CyclesQualityPreset.Cinematic => new CyclesRenderSettings
        {
            QualityPreset = CyclesQualityPreset.Cinematic,
            Samples = 256,
            UseAdaptiveSampling = true,
            AdaptiveThreshold = 0.008f,
            MaxBounces = 12,
            DiffuseBounces = 6,
            GlossyBounces = 6,
            TransmissionBounces = 8,
            TransparentMaxBounces = 12
        },
        _ => new CyclesRenderSettings
        {
            QualityPreset = CyclesQualityPreset.Balanced,
            Samples = 96,
            UseAdaptiveSampling = true,
            AdaptiveThreshold = 0.015f,
            MaxBounces = 8,
            DiffuseBounces = 4,
            GlossyBounces = 4,
            TransmissionBounces = 6,
            TransparentMaxBounces = 8
        }
    };

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(QualityPreset))
            errors.Add($"Unsupported QualityPreset '{QualityPreset}'.");
        if (Samples < 1 || Samples > 16384)
            errors.Add("Cycles Samples must be in [1, 16384].");
        if (!float.IsFinite(AdaptiveThreshold) || AdaptiveThreshold < 0.0001f || AdaptiveThreshold > 1.0f)
            errors.Add("Cycles AdaptiveThreshold must be in [0.0001, 1.0].");
        if (!Enum.IsDefined(Device))
            errors.Add($"Unsupported Cycles Device '{Device}'.");
        if (!Enum.IsDefined(Denoiser))
            errors.Add($"Unsupported Cycles Denoiser '{Denoiser}'.");
        if (!Enum.IsDefined(ColorManagement))
            errors.Add($"Unsupported Cycles ColorManagement '{ColorManagement}'.");
        if (MaxBounces < 0 || MaxBounces > 64)
            errors.Add("Cycles MaxBounces must be in [0, 64].");
        if (DiffuseBounces < 0 || DiffuseBounces > 64)
            errors.Add("Cycles DiffuseBounces must be in [0, 64].");
        if (GlossyBounces < 0 || GlossyBounces > 64)
            errors.Add("Cycles GlossyBounces must be in [0, 64].");
        if (TransmissionBounces < 0 || TransmissionBounces > 64)
            errors.Add("Cycles TransmissionBounces must be in [0, 64].");
        if (TransparentMaxBounces < 0 || TransparentMaxBounces > 64)
            errors.Add("Cycles TransparentMaxBounces must be in [0, 64].");
        if (!float.IsFinite(DofFStop) || DofFStop < 0.1f || DofFStop > 128f)
            errors.Add("Cycles DofFStop must be in [0.1, 128].");
        if (!float.IsFinite(MotionBlurShutter) || MotionBlurShutter <= 0f || MotionBlurShutter > 2.0f)
            errors.Add("Cycles MotionBlurShutter must be in (0, 2.0].");
        return errors;
    }
}

/// <summary>
/// Parsed progress signal emitted by headless Blender Cycles stdout.
/// </summary>
public readonly record struct CyclesProgressEvent(
    int CompletedFrames,
    int TotalFrames,
    int CurrentFrame,
    int CurrentSample,
    int TotalSamples,
    string? ResolvedDevice = null,
    string? StageMessage = null);

/// <summary>
/// Detected Blender Cycles GPU compute backend and its enumerated device names.
/// </summary>
public sealed record CyclesGpuBackendInfo(
    CyclesDevicePreference Backend,
    string BackendCode,
    IReadOnlyList<string> DeviceNames);

/// <summary>
/// Cached hardware &amp; version capabilities probed from a local Blender executable.
/// </summary>
public sealed record CyclesHardwareCapabilities
{
    public required string BlenderPath { get; init; }
    public string? BlenderVersion { get; init; }
    public IReadOnlyList<CyclesGpuBackendInfo> AvailableGpuBackends { get; init; } = [];

    public bool HasAnyGpu => AvailableGpuBackends.Count > 0;

    public bool SupportsOptiXDenoiser => SupportsBackend(CyclesDevicePreference.OptiX);

    public bool SupportsBackend(CyclesDevicePreference pref)
    {
        if (pref is CyclesDevicePreference.AutoGpu or CyclesDevicePreference.Cpu)
            return true;

        for (var i = 0; i < AvailableGpuBackends.Count; i++)
        {
            if (AvailableGpuBackends[i].Backend == pref && AvailableGpuBackends[i].DeviceNames.Count > 0)
                return true;
        }

        return false;
    }

    public string FormatSummary()
    {
        if (AvailableGpuBackends.Count == 0)
            return "CPU only";

        var parts = new List<string>(AvailableGpuBackends.Count);
        for (var i = 0; i < AvailableGpuBackends.Count; i++)
        {
            var b = AvailableGpuBackends[i];
            var devName = b.DeviceNames.Count > 0 ? b.DeviceNames[0] : b.BackendCode;
            parts.Add($"{b.BackendCode} ({devName})");
        }

        return string.Join(", ", parts);
    }
}

/// <summary>
/// Result of executing the headless Blender Cycles frame-rendering stage.
/// </summary>
public sealed record BlenderCyclesRunResult
{
    public required bool Succeeded { get; init; }
    public required bool Cancelled { get; init; }
    public required int FramesRendered { get; init; }
    public string? BlenderPath { get; init; }
    public string? ResolvedDevice { get; init; }
    public string? SavedBlendPath { get; init; }
    public string? ErrorMessage { get; init; }
    public string? StandardOutput { get; init; }
}
