using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Export;

/// <summary>
/// Portable JSON sidecar (<c>*.mrscene.json</c>) emitted alongside Step 4.4 3D scene exports to carry
/// Lookbook sky/tonemapping, camera FOV/DOF frame curves, light color/energy curves, audio tracks, and
/// custom shader assignments directly into Step 4.5 (Headless Blender Cycles) and external studio pipelines.
/// </summary>
public sealed record SceneExportSidecarManifest
{
    public const string CurrentSchemaVersion = "1.0";

    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("scene_name")]
    public required string SceneName { get; init; }

    [JsonPropertyName("scene_file")]
    public required string SceneFileName { get; init; }

    [JsonPropertyName("format")]
    public Scene3DExportFormat Format { get; init; }

    [JsonPropertyName("target_preset")]
    public Scene3DExportTargetPreset TargetPreset { get; init; }

    [JsonPropertyName("fps")]
    public int FramesPerSecond { get; init; }

    [JsonPropertyName("frame_count")]
    public int FrameCount { get; init; }

    [JsonPropertyName("start_time_seconds")]
    public float StartTimeSeconds { get; init; }

    [JsonPropertyName("end_time_seconds")]
    public float EndTimeSeconds { get; init; }

    [JsonPropertyName("environment")]
    public required ExportEnvironmentMetadata Environment { get; init; }

    [JsonPropertyName("characters")]
    public IReadOnlyList<SidecarCharacterEntry> Characters { get; init; } = [];

    [JsonPropertyName("objects")]
    public IReadOnlyList<SidecarObjectEntry> Objects { get; init; } = [];

    [JsonPropertyName("camera_frames")]
    public IReadOnlyList<SidecarCameraFrame> CameraFrames { get; init; } = [];

    [JsonPropertyName("lights")]
    public IReadOnlyList<SidecarLightEntry> Lights { get; init; } = [];

    [JsonPropertyName("audio_tracks")]
    public IReadOnlyList<ExportAudioTrackRef> AudioTracks { get; init; } = [];

    [JsonPropertyName("custom_shaders")]
    public IReadOnlyList<ExportCustomShaderRef> CustomShaders { get; init; } = [];

    [JsonPropertyName("liquid_props")]
    public IReadOnlyList<ExportLiquidPropRef> LiquidProps { get; init; } = [];

    [JsonPropertyName("deformable_props")]
    public IReadOnlyList<ExportDeformablePropRef> DeformableProps { get; init; } = [];

    [JsonPropertyName("particle_props")]
    public IReadOnlyList<ExportParticlePropRef> ParticleProps { get; init; } = [];

    [JsonPropertyName("post_fx_frames")]
    public IReadOnlyList<SidecarPostFxFrame> PostFxFrames { get; init; } = [];
}

public sealed record SidecarPostFxFrame(
    [property: JsonPropertyName("frame")] int FrameIndex,
    [property: JsonPropertyName("time")] float TimeSeconds,
    [property: JsonPropertyName("exposure")] float Exposure,
    [property: JsonPropertyName("bloom_intensity")] float BloomIntensity,
    [property: JsonPropertyName("bloom_threshold")] float BloomThreshold,
    [property: JsonPropertyName("vignette_intensity")] float VignetteIntensity,
    [property: JsonPropertyName("vignette_softness")] float VignetteSoftness,
    [property: JsonPropertyName("dof_blur_amount")] float DofBlurAmount,
    [property: JsonPropertyName("lut_intensity")] float LutIntensity);

public sealed record SidecarCharacterEntry(
    [property: JsonPropertyName("track_id")] string TrackId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("bone_count")] int BoneCount,
    [property: JsonPropertyName("mesh_count")] int MeshCount,
    [property: JsonPropertyName("blendshape_count")] int BlendShapeCount,
    [property: JsonPropertyName("hidden_mesh_parts")] IReadOnlyList<string> HiddenMeshParts);

public sealed record SidecarObjectEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("kind")] ExportObjectKind Kind,
    [property: JsonPropertyName("mesh_count")] int MeshCount);

public sealed record SidecarCameraFrame(
    [property: JsonPropertyName("frame")] int FrameIndex,
    [property: JsonPropertyName("time")] float TimeSeconds,
    [property: JsonPropertyName("fov_degrees")] float VerticalFovDegrees,
    [property: JsonPropertyName("near_clip")] float NearClip,
    [property: JsonPropertyName("far_clip")] float FarClip,
    [property: JsonPropertyName("dof_enabled")] bool DepthOfFieldEnabled,
    [property: JsonPropertyName("focus_distance")] float FocusDistance);

public sealed record SidecarLightEntry(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("casts_shadows")] bool CastsShadows,
    [property: JsonPropertyName("frames")] IReadOnlyList<SidecarLightFrame> Frames,
    [property: JsonPropertyName("kind")] ExportLightKind Kind = ExportLightKind.Directional,
    [property: JsonPropertyName("range")] float Range = 12f,
    [property: JsonPropertyName("spot_angle_degrees")] float SpotAngleDegrees = 38f,
    [property: JsonPropertyName("area_width")] float AreaWidth = 1.5f,
    [property: JsonPropertyName("area_height")] float AreaHeight = 1.0f,
    [property: JsonPropertyName("shadow_radius")] float ShadowRadius = 0.15f);

public sealed record SidecarLightFrame(
    [property: JsonPropertyName("frame")] int FrameIndex,
    [property: JsonPropertyName("time")] float TimeSeconds,
    [property: JsonPropertyName("color")] SceneColor Color,
    [property: JsonPropertyName("energy")] float Energy,
    [property: JsonPropertyName("enabled")] bool Enabled = true,
    [property: JsonPropertyName("casts_shadows")] bool? CastsShadows = null,
    [property: JsonPropertyName("spot_angle_degrees")] float? SpotAngleDegrees = null);

/// <summary>
/// Builds and serializes <see cref="SceneExportSidecarManifest"/> files.
/// </summary>
public static class SceneExportSidecarWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static SceneExportSidecarManifest BuildManifest(
        SceneExportDocument document,
        Scene3DExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);

        var cameraFrames = new List<SidecarCameraFrame>();
        if (document.Camera is not null)
        {
            var count = Math.Min(document.Camera.Frames.Length, document.FrameTimes.Length);
            for (var i = 0; i < count; i++)
            {
                var c = document.Camera.Frames[i];
                cameraFrames.Add(new SidecarCameraFrame(
                    i,
                    document.FrameTimes[i],
                    c.VerticalFovDegrees,
                    c.NearClip,
                    c.FarClip,
                    c.DepthOfFieldEnabled,
                    c.FocusDistance));
            }
        }

        var lightEntries = new List<SidecarLightEntry>(document.Lights.Count);
        foreach (var light in document.Lights)
        {
            var frames = new List<SidecarLightFrame>(light.Frames.Length);
            var count = Math.Min(light.Frames.Length, document.FrameTimes.Length);
            for (var i = 0; i < count; i++)
            {
                var lf = light.Frames[i];
                frames.Add(new SidecarLightFrame(
                    i,
                    document.FrameTimes[i],
                    lf.Color,
                    lf.Energy,
                    lf.Enabled,
                    lf.CastsShadows,
                    lf.SpotAngleDegrees));
            }

            lightEntries.Add(new SidecarLightEntry(
                light.Name,
                light.CastsShadows,
                frames,
                light.Kind,
                light.Range,
                light.SpotAngleDegrees,
                light.AreaWidth,
                light.AreaHeight,
                light.ShadowRadius));
        }

        return new SceneExportSidecarManifest
        {
            SceneName = document.SceneName,
            SceneFileName = Path.GetFileName(settings.OutputPath),
            Format = settings.Format,
            TargetPreset = settings.TargetPreset,
            FramesPerSecond = document.FramesPerSecond,
            FrameCount = document.FrameCount,
            StartTimeSeconds = document.StartTimeSeconds,
            EndTimeSeconds = document.EndTimeSeconds,
            Environment = document.Environment,
            Characters = document.Characters
                .Select(c => new SidecarCharacterEntry(
                    c.TrackId,
                    c.Name,
                    c.Skeleton.Bones.Count,
                    c.Meshes.Count,
                    c.Meshes.Sum(m => m.BlendShapes.Count),
                    c.HiddenMeshParts))
                .ToArray(),
            Objects = document.Objects
                .Select(o => new SidecarObjectEntry(o.Id, o.Name, o.Kind, o.Meshes.Count))
                .ToArray(),
            CameraFrames = cameraFrames,
            Lights = lightEntries,
            AudioTracks = document.AudioTracks,
            CustomShaders = document.CustomShaders,
            LiquidProps = document.LiquidProps,
            DeformableProps = document.DeformableProps,
            ParticleProps = document.ParticleProps,
            PostFxFrames = document.PostFxFrames
                .Select((pf, idx) => new SidecarPostFxFrame(
                    idx,
                    pf.TimeSeconds,
                    pf.Exposure,
                    pf.BloomIntensity,
                    pf.BloomThreshold,
                    pf.VignetteIntensity,
                    pf.VignetteSoftness,
                    pf.DofBlurAmount,
                    pf.LutIntensity))
                .ToArray()
        };
    }

    public static string Serialize(SceneExportSidecarManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.Serialize(manifest, JsonOptions);
    }

    public static SceneExportSidecarManifest? Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        return JsonSerializer.Deserialize<SceneExportSidecarManifest>(json, JsonOptions);
    }

    public static string WriteSidecarFile(SceneExportDocument document, Scene3DExportSettings settings)
    {
        var sidecarPath = Scene3DExportSettings.ResolveSidecarPath(settings.OutputPath);
        var dir = Path.GetDirectoryName(sidecarPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var manifest = BuildManifest(document, settings);
        File.WriteAllText(sidecarPath, Serialize(manifest));
        return sidecarPath;
    }
}
