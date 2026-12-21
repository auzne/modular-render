using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json.Serialization;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Export;

/// <summary>
/// Supported 3D scene &amp; animation export formats for external DCCs, game engines, and Step 4.5 offline rendering.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Scene3DExportFormat
{
    [JsonStringEnumMemberName("glb")]
    Glb = 0,

    [JsonStringEnumMemberName("gltf")]
    Gltf = 1,

    [JsonStringEnumMemberName("usda")]
    Usda = 2,

    [JsonStringEnumMemberName("usdz")]
    Usdz = 3,

    [JsonStringEnumMemberName("fbx")]
    Fbx = 4
}

/// <summary>
/// Target application preset tuning export defaults (e.g., unit scale hints for Unreal vs. meters for Blender/Unity).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Scene3DExportTargetPreset
{
    [JsonStringEnumMemberName("generic")]
    Generic = 0,

    [JsonStringEnumMemberName("blender")]
    Blender = 1,

    [JsonStringEnumMemberName("unreal")]
    UnrealEngine = 2,

    [JsonStringEnumMemberName("unity")]
    Unity = 3
}

/// <summary>
/// Exporter backend: zero-dependency native writers (default) or optional headless Blender CLI conversion.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Scene3DExportBackend
{
    [JsonStringEnumMemberName("native")]
    Native = 0,

    [JsonStringEnumMemberName("blender")]
    BlenderCli = 1
}

/// <summary>
/// Alpha blending mode exported across glTF, OpenUSD, and FBX materials.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExportAlphaMode
{
    Opaque = 0,
    Mask = 1,
    Blend = 2
}

/// <summary>
/// Configuration describing a deterministic 3D scene &amp; animation export job.
/// </summary>
public sealed record Scene3DExportSettings
{
    public required string OutputPath { get; init; }
    public Scene3DExportFormat Format { get; init; } = Scene3DExportFormat.Glb;
    public Scene3DExportTargetPreset TargetPreset { get; init; } = Scene3DExportTargetPreset.Blender;
    public Scene3DExportBackend Backend { get; init; } = Scene3DExportBackend.Native;
    public int FramesPerSecond { get; init; } = 30;
    public float StartTimeSeconds { get; init; }
    public float? EndTimeSeconds { get; init; }

    public bool IncludeCharacters { get; init; } = true;
    public bool IncludeProps { get; init; } = true;
    public bool IncludeScenery { get; init; } = true;
    public bool IncludeReferenceFloor { get; init; } = false;
    public bool IncludeCamera { get; init; } = true;
    public bool IncludeLights { get; init; } = true;
    public bool IncludeBlendShapes { get; init; } = true;
    public bool EmbedTextures { get; init; } = true;

    /// <summary>
    /// When true, writes a sibling <c>&lt;scene&gt;.mrscene.json</c> manifest preserving Lookbook/sky/tonemap,
    /// camera FOV/DOF curves, light energy/color curves, audio tracks, and custom shader assignments for Step 4.5.
    /// </summary>
    public bool WriteSidecarManifest { get; init; } = false;

    /// <summary>
    /// Optional Lookbook preset override applied during scene sampling (used by Step 4.5 Cycles renders).
    /// </summary>
    public LookbookPresetId? LookbookOverride { get; init; }

    /// <summary>
    /// Optional camera shot/preset/pose override applied during scene sampling (used by Step 6.7 Batch Render Queue).
    /// </summary>
    public CameraRenderOverride? CameraOverride { get; init; }

    /// <summary>
    /// Optional path to a Blender executable used when <see cref="Backend"/> is <see cref="Scene3DExportBackend.BlenderCli"/>.
    /// </summary>
    public string? BlenderExecutablePath { get; init; }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(OutputPath))
            errors.Add("OutputPath must not be empty.");
        if (!Enum.IsDefined(Format))
            errors.Add($"Unsupported Format '{Format}'.");
        if (!Enum.IsDefined(TargetPreset))
            errors.Add($"Unsupported TargetPreset '{TargetPreset}'.");
        if (!Enum.IsDefined(Backend))
            errors.Add($"Unsupported Backend '{Backend}'.");
        if (FramesPerSecond < 1 || FramesPerSecond > 240)
            errors.Add("FramesPerSecond must be in [1, 240].");
        if (!float.IsFinite(StartTimeSeconds) || StartTimeSeconds < 0f)
            errors.Add("StartTimeSeconds must be >= 0.");
        if (EndTimeSeconds is float end && (!float.IsFinite(end) || end < StartTimeSeconds))
            errors.Add("EndTimeSeconds must be >= StartTimeSeconds when specified.");
        if (!IncludeCharacters && !IncludeProps && !IncludeScenery && !IncludeReferenceFloor && !IncludeCamera && !IncludeLights)
            errors.Add("At least one scene element (Characters, Props, Scenery, Floor, Camera, or Lights) must be included.");
        return errors;
    }

    public static string GetFileExtension(Scene3DExportFormat format) => format switch
    {
        Scene3DExportFormat.Glb => ".glb",
        Scene3DExportFormat.Gltf => ".gltf",
        Scene3DExportFormat.Usda => ".usda",
        Scene3DExportFormat.Usdz => ".usdz",
        Scene3DExportFormat.Fbx => ".fbx",
        _ => ".glb"
    };

    public static Scene3DExportFormat InferFormatFromPath(string? path, Scene3DExportFormat fallback = Scene3DExportFormat.Glb)
    {
        if (string.IsNullOrWhiteSpace(path))
            return fallback;

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".glb" => Scene3DExportFormat.Glb,
            ".gltf" => Scene3DExportFormat.Gltf,
            ".usda" or ".usd" => Scene3DExportFormat.Usda,
            ".usdz" => Scene3DExportFormat.Usdz,
            ".fbx" => Scene3DExportFormat.Fbx,
            _ => fallback
        };
    }

    public static string ResolveSidecarPath(string outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
            return "scene.mrscene.json";

        var dir = Path.GetDirectoryName(outputPath);
        var stem = Path.GetFileNameWithoutExtension(outputPath);
        if (string.IsNullOrWhiteSpace(stem))
            stem = "scene";
        var fileName = $"{stem}.mrscene.json";
        return string.IsNullOrEmpty(dir) ? fileName : Path.Combine(dir, fileName);
    }

    public RenderExportSettings ToFrameScheduleSettings() => new()
    {
        OutputPath = OutputPath,
        OutputKind = RenderOutputKind.PngSequence,
        Width = 64,
        Height = 64,
        FramesPerSecond = FramesPerSecond,
        StartTimeSeconds = StartTimeSeconds,
        EndTimeSeconds = EndTimeSeconds
    };
}

/// <summary>
/// Single-frame TRS sample in right-handed Y-up meter coordinates (Godot / glTF / OpenUSD convention).
/// </summary>
public readonly record struct ExportTransformSample(
    Vector3 Position,
    Quaternion Rotation,
    Vector3 Scale)
{
    public static ExportTransformSample Identity => new(Vector3.Zero, Quaternion.Identity, Vector3.One);

    public Matrix4x4 ToRowMajorMatrix()
    {
        var q = Rotation.LengthSquared() > 1e-12f ? Quaternion.Normalize(Rotation) : Quaternion.Identity;
        return Matrix4x4.CreateScale(Scale) *
               Matrix4x4.CreateFromQuaternion(q) *
               Matrix4x4.CreateTranslation(Position);
    }
}

/// <summary>
/// Encoded PNG texture asset referenced by exported PBR materials.
/// </summary>
public sealed record ExportTextureAsset(
    string Id,
    string Name,
    byte[] PngBytes);

/// <summary>
/// Engine-agnostic PBR material snapshot extracted from Godot runtime materials.
/// </summary>
public sealed record ExportMaterialAsset
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public SceneColor BaseColor { get; init; } = new(0.8f, 0.8f, 0.8f);
    public float Opacity { get; init; } = 1f;
    public float Metallic { get; init; } = 0f;
    public float Roughness { get; init; } = 0.65f;
    public SceneColor EmissiveColor { get; init; } = new(0f, 0f, 0f);
    public float EmissiveStrength { get; init; } = 0f;
    public bool DoubleSided { get; init; } = false;
    public ExportAlphaMode AlphaMode { get; init; } = ExportAlphaMode.Opaque;
    public float AlphaCutoff { get; init; } = 0.5f;
    public int AlbedoTextureIndex { get; init; } = -1;
}

/// <summary>
/// Material triangle sub-mesh indexing into its parent <see cref="ExportMeshAsset"/> vertex arrays.
/// </summary>
public sealed record ExportSubMesh(
    int MaterialIndex,
    int[] TriangleIndices);

/// <summary>
/// Per-vertex 4-bone skinning weights referencing skeleton bone indices.
/// </summary>
public sealed record ExportSkinBinding(
    int[] BoneIndices4,
    float[] BoneWeights4);

/// <summary>
/// Morph target / blendshape geometry delta + per-frame baked weight curve.
/// </summary>
public sealed record ExportBlendShapeTarget
{
    public required string Name { get; init; }
    public required Vector3[] DeltaPositions { get; init; }
    public Vector3[]? DeltaNormals { get; init; }
    public required float[] FrameWeights { get; init; }
}

/// <summary>
/// Triangulated mesh geometry with UVs, normals, per-material submeshes, optional skinning, and optional blendshapes.
/// </summary>
public sealed record ExportMeshAsset
{
    public required string Name { get; init; }
    public ExportTransformSample LocalTransform { get; init; } = ExportTransformSample.Identity;
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    public required Vector2[] Uvs { get; init; }
    public required IReadOnlyList<ExportSubMesh> SubMeshes { get; init; }
    public ExportSkinBinding? SkinBinding { get; init; }
    public IReadOnlyList<ExportBlendShapeTarget> BlendShapes { get; init; } = [];
}

/// <summary>
/// Single joint in an exported character skeleton.
/// </summary>
public sealed record ExportBoneDefinition
{
    public required string Name { get; init; }
    public int ParentIndex { get; init; } = -1;
    public ExportTransformSample RestLocalTransform { get; init; } = ExportTransformSample.Identity;

    /// <summary>
    /// Row-major local-to-skeleton-root rest/bind matrix (<c>v_skel = v_bone * BindSkeletonMatrix</c>).
    /// </summary>
    public Matrix4x4 BindSkeletonMatrix { get; init; } = Matrix4x4.Identity;

    /// <summary>
    /// Row-major inverse bind matrix (<c>Inverse(BindSkeletonMatrix)</c>).
    /// </summary>
    public Matrix4x4 InverseBindMatrix { get; init; } = Matrix4x4.Identity;
}

/// <summary>
/// Exported character skeleton topology + per-frame baked local bone transforms.
/// </summary>
public sealed record ExportSkeletonAsset
{
    public required string Name { get; init; }
    public ExportTransformSample LocalTransform { get; init; } = ExportTransformSample.Identity;
    public required IReadOnlyList<ExportBoneDefinition> Bones { get; init; }

    /// <summary>
    /// Per-frame baked local bone transforms indexed as <c>FrameBonePoses[frameIndex][boneIndex]</c>.
    /// Captures layered animation, Contact IK, multi-character sync, MMD D-bones, Ragdoll, Contact Physics,
    /// SpringBone hair/cloth, and Soft-Tissue squash-and-stretch.
    /// </summary>
    public required IReadOnlyList<ExportTransformSample[]> FrameBonePoses { get; init; }
}

/// <summary>
/// Complete exported character actor (root motion, skeleton, skinned meshes, blendshapes).
/// </summary>
public sealed record ExportCharacterAsset
{
    public required string TrackId { get; init; }
    public required string Name { get; init; }
    public required ExportTransformSample[] RootTransforms { get; init; }
    public required ExportSkeletonAsset Skeleton { get; init; }
    public required IReadOnlyList<ExportMeshAsset> Meshes { get; init; }
    public IReadOnlyList<string> HiddenMeshParts { get; init; } = [];
}

/// <summary>
/// Kind of non-character world object included in a 3D scene export.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExportObjectKind
{
    Prop = 0,
    Scenery = 1,
    ReferenceFloor = 2
}

/// <summary>
/// Exported prop, scenery, or studio floor hierarchy with optional animated transforms (from <see cref="SceneTransformCue"/>s).
/// </summary>
public sealed record ExportObjectAsset
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public ExportObjectKind Kind { get; init; } = ExportObjectKind.Prop;
    public required ExportTransformSample[] FrameTransforms { get; init; }
    public required IReadOnlyList<ExportMeshAsset> Meshes { get; init; }
}

/// <summary>
/// Single-frame camera sample (world transform + optical lens &amp; DOF parameters).
/// </summary>
public readonly record struct ExportCameraFrameSample(
    Vector3 Position,
    Quaternion Rotation,
    float VerticalFovDegrees,
    float NearClip,
    float FarClip,
    bool DepthOfFieldEnabled,
    float FocusDistance);

/// <summary>
/// Exported animated scene camera track.
/// </summary>
public sealed record ExportCameraTrack
{
    public string Name { get; init; } = "MainCamera";
    public required ExportCameraFrameSample[] Frames { get; init; }
}

/// <summary>
/// Emitter kind for an exported 3D scene light track.
/// </summary>
public enum ExportLightKind
{
    Directional,
    Point,
    Spot,
    Area
}

/// <summary>
/// Single-frame light sample (position, rotation, color, energy, and optional dynamic toggles).
/// </summary>
public readonly record struct ExportLightFrameSample(
    Vector3 Position,
    Quaternion Rotation,
    SceneColor Color,
    float Energy,
    bool Enabled = true,
    bool? CastsShadows = null,
    float? SpotAngleDegrees = null);

/// <summary>
/// Exported light track (Lookbook Key/Fill/Rim directional lights plus placeable Point/Spot/Area lights).
/// </summary>
public sealed record ExportLightTrack
{
    public required string Name { get; init; }
    public ExportLightKind Kind { get; init; } = ExportLightKind.Directional;
    public bool CastsShadows { get; init; }
    public float Range { get; init; } = 12f;
    public float SpotAngleDegrees { get; init; } = 38f;
    public float AreaWidth { get; init; } = 1.5f;
    public float AreaHeight { get; init; } = 1.0f;
    public float ShadowRadius { get; init; } = 0.15f;
    public required ExportLightFrameSample[] Frames { get; init; }
}

/// <summary>
/// Lookbook &amp; environment metadata snapshot preserved for USD DomeLight and Step 4.5 sidecar manifests.
/// </summary>
public sealed record ExportEnvironmentMetadata
{
    public LookbookPresetId ActivePreset { get; init; } = LookbookPresetId.SoftStudioPbr;
    public RenderTier ActiveTier { get; init; } = RenderTier.RealTimePbr;
    public SceneColor SkyTopColor { get; init; } = new(0.18f, 0.24f, 0.36f);
    public SceneColor SkyHorizonColor { get; init; } = new(0.45f, 0.50f, 0.58f);
    public SceneColor GroundColor { get; init; } = new(0.12f, 0.13f, 0.15f);
    public float AmbientEnergy { get; init; } = 0.65f;
    public float Exposure { get; init; } = 1.0f;
    public float Contrast { get; init; } = 1.0f;
    public float Saturation { get; init; } = 1.0f;
    public float GlowIntensity { get; init; } = 0.15f;
    public bool ShadowsEnabled { get; init; } = true;
    public bool UseToonShading { get; init; } = false;
    public string? CustomSkyboxPath { get; init; }
    public float CustomSkyboxRotationDegrees { get; init; }
    public float CustomSkyboxEnergy { get; init; } = 1.0f;
    public float BloomThreshold { get; init; } = 0.95f;
    public float VignetteIntensity { get; init; }
    public float VignetteSoftness { get; init; } = 0.48f;
    public BuiltInLutPresetId LutPreset { get; init; } = BuiltInLutPresetId.None;
    public string? LutFilePath { get; init; }
    public float LutIntensity { get; init; } = 1.0f;
}

/// <summary>
/// Per-frame evaluated Post-FX curve sample recorded in Step 4.5 / Step 6.9 sidecar manifests.
/// </summary>
public sealed record ExportPostFxFrameSample(
    float TimeSeconds,
    float Exposure,
    float BloomIntensity,
    float BloomThreshold,
    float VignetteIntensity,
    float VignetteSoftness,
    float DofBlurAmount,
    float LutIntensity);

/// <summary>
/// Audio track reference recorded in Step 4.5 sidecar manifests.
/// </summary>
public sealed record ExportAudioTrackRef(
    string TrackId,
    string Name,
    string FilePath,
    float StartOffsetSeconds,
    float VolumeDb,
    bool Muted);

/// <summary>
/// Custom shader reference recorded in Step 4.5 sidecar manifests.
/// </summary>
public sealed record ExportCustomShaderRef(
    string ShaderId,
    string DisplayName,
    CustomShaderTargetKind TargetKind,
    string? TargetId,
    string? TargetMeshPart,
    CustomShaderPassMode PassMode,
    bool Enabled,
    string? ShaderFilePath,
    IReadOnlyDictionary<string, ShaderUniformValue> UniformValues);

/// <summary>
/// Liquid prop reference recorded in Step 4.5/4.6 sidecar manifests so headless Blender Cycles
/// can upgrade <see cref="ScenePropKind.LiquidSurface"/> props to true Cycles transmission/water shaders
/// and natively import Alembic (<c>.abc</c>) <see cref="ScenePropKind.LiquidCache"/> simulations.
/// </summary>
public sealed record ExportLiquidPropRef(
    string PropId,
    string Name,
    ScenePropKind Kind,
    SceneTransform Transform,
    LiquidSurfaceSettings? LiquidSurface,
    LiquidCacheSettings? LiquidCache);

/// <summary>
/// Deformable prop metadata recorded in Step 4.5 / Step 5.2 sidecar manifests documenting
/// deterministic weight-driven deformation settings and baked morph-target clusters.
/// </summary>
public sealed record ExportDeformablePropRef(
    string PropId,
    string Name,
    ScenePropKind Kind,
    ObjectDeformationSettings Deformation,
    float PeakIndentMeters,
    int BakedMorphClusterCount);

/// <summary>
/// Deterministic particle / VFX emitter prop metadata recorded in Step 4.5 / Step 6.11 sidecars
/// so headless Blender Cycles can render frame-accurate animated particles matching Godot playback.
/// </summary>
public sealed record ExportParticlePropRef(
    string PropId,
    string Name,
    SceneTransform Transform,
    ParticleEmitterSettings Settings);

/// <summary>
/// Complete engine-agnostic 3D scene &amp; baked animation snapshot shared across OpenUSD, Binary FBX, and Step 4.5 sidecars.
/// </summary>
public sealed record SceneExportDocument
{
    public required string SceneName { get; init; }
    public int FramesPerSecond { get; init; } = 30;
    public float StartTimeSeconds { get; init; }
    public float EndTimeSeconds { get; init; }
    public required float[] FrameTimes { get; init; }
    public IReadOnlyList<ExportTextureAsset> Textures { get; init; } = [];
    public IReadOnlyList<ExportMaterialAsset> Materials { get; init; } = [];
    public IReadOnlyList<ExportCharacterAsset> Characters { get; init; } = [];
    public IReadOnlyList<ExportObjectAsset> Objects { get; init; } = [];
    public ExportCameraTrack? Camera { get; init; }
    public IReadOnlyList<ExportLightTrack> Lights { get; init; } = [];
    public ExportEnvironmentMetadata Environment { get; init; } = new();
    public IReadOnlyList<ExportPostFxFrameSample> PostFxFrames { get; init; } = [];
    public IReadOnlyList<ExportAudioTrackRef> AudioTracks { get; init; } = [];
    public IReadOnlyList<ExportCustomShaderRef> CustomShaders { get; init; } = [];
    public IReadOnlyList<ExportLiquidPropRef> LiquidProps { get; init; } = [];
    public IReadOnlyList<ExportDeformablePropRef> DeformableProps { get; init; } = [];
    public IReadOnlyList<ExportParticlePropRef> ParticleProps { get; init; } = [];

    public int FrameCount => FrameTimes.Length;
}
