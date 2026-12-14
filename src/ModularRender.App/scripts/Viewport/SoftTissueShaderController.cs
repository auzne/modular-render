using System;
using System.Collections.Generic;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;
using NumVector3 = System.Numerics.Vector3;

namespace ModularRender.App.Viewport;

/// <summary>
/// Manages deterministic boneless soft-tissue fallback in Godot 4:
/// (1) driving auto-discovered soft-tissue blendshape morphs when present, and
/// (2) applying a smooth Gaussian-falloff vertex-displacement spatial <c>.gdshader</c>
/// (preserving original textures, PBR/Toon Lookbook shading, and hidden-surface overrides;
/// cleanly extensible by Step 4.3 Custom Shaders) when a mesh lacks jiggle bones.
/// </summary>
public sealed class SoftTissueFallbackController
{
    public const string SoftTissueShaderMetaKey = "modular_render_soft_tissue_shader";

    private enum SoftTissueAlphaMode
    {
        Opaque,
        AlphaScissor,
        AlphaBlend
    }

    private readonly record struct SoftTissueShaderVariantKey(
        BaseMaterial3D.CullModeEnum CullMode,
        bool Unshaded,
        SoftTissueAlphaMode AlphaMode);

    private static readonly Dictionary<SoftTissueShaderVariantKey, Shader> SharedShaders = [];

    /// <summary>
    /// Builds the Godot 4 spatial shader performing smooth Gaussian-falloff vertex displacement
    /// and volume-preserving radial squash/bulge across up to 5 anatomical zones while preserving
    /// authored PBR/emissive/double-sided/cutout/vertex-color surface properties.
    /// </summary>
    private static string BuildSoftTissueShaderCode(SoftTissueShaderVariantKey variant)
    {
        var renderModes = variant.Unshaded
            ? "unshaded"
            : "diffuse_burley, specular_schlick_ggx";

        renderModes += variant.CullMode switch
        {
            BaseMaterial3D.CullModeEnum.Disabled => ", cull_disabled",
            BaseMaterial3D.CullModeEnum.Front => ", cull_front",
            _ => string.Empty
        };

        var alphaSnippet = variant.AlphaMode switch
        {
            SoftTissueAlphaMode.AlphaScissor => "\n    ALPHA = albedo.a;\n    ALPHA_SCISSOR_THRESHOLD = u_alpha_scissor_threshold;",
            SoftTissueAlphaMode.AlphaBlend => "\n    ALPHA = albedo.a;",
            _ => string.Empty
        };

        var litFragmentSnippet = variant.Unshaded
            ? string.Empty
            : """

                float rough_tex = u_has_roughness_texture ? dot(texture(u_roughness_texture, base_uv), u_roughness_channel) : 1.0;
                ROUGHNESS = u_roughness * rough_tex;
                float metal_tex = u_has_metallic_texture ? dot(texture(u_metallic_texture, base_uv), u_metallic_channel) : 1.0;
                METALLIC = u_metallic * metal_tex;
                if (u_has_normal_texture) {
                    NORMAL_MAP = texture(u_normal_texture, base_uv).rgb;
                    NORMAL_MAP_DEPTH = u_normal_scale;
                }
                if (u_emission_enabled) {
                    vec2 em_uv = u_emission_on_uv2 ? second_uv : base_uv;
                    vec3 em_tex = u_has_emission_texture ? texture(u_emission_texture, em_uv).rgb : vec3(0.0);
                    vec3 em = u_emission_multiply
                        ? (u_emission_color.rgb * (u_has_emission_texture ? em_tex : vec3(1.0)))
                        : (u_emission_color.rgb + em_tex);
                    EMISSION = em * u_emission_energy;
                }
            """;

        var lightSnippet = variant.Unshaded
            ? string.Empty
            : """

            void light() {
                float ndotl = max(dot(NORMAL, LIGHT), 0.0);
                if (u_use_toon) {
                    float band = smoothstep(0.08, 0.12, ndotl) * 0.65 + smoothstep(0.55, 0.60, ndotl) * 0.35;
                    DIFFUSE_LIGHT += ALBEDO * LIGHT_COLOR * ATTENUATION * (0.25 + 0.75 * band) / PI;
                } else {
                    DIFFUSE_LIGHT += ALBEDO * LIGHT_COLOR * ATTENUATION * ndotl / PI;
                }
            }
            """;

        return $$"""
            shader_type spatial;
            render_mode {{renderModes}};

            uniform vec4 u_albedo_color : source_color = vec4(0.82, 0.84, 0.88, 1.0);
            uniform bool u_has_albedo_texture = false;
            uniform sampler2D u_albedo_texture : source_color, filter_linear_mipmap, repeat_enable;
            uniform bool u_vertex_color_as_albedo = false;
            uniform vec3 u_uv1_scale = vec3(1.0);
            uniform vec3 u_uv1_offset = vec3(0.0);
            uniform vec3 u_uv2_scale = vec3(1.0);
            uniform vec3 u_uv2_offset = vec3(0.0);

            uniform float u_roughness : hint_range(0.0, 1.0) = 0.55;
            uniform bool u_has_roughness_texture = false;
            uniform sampler2D u_roughness_texture : hint_roughness_g, filter_linear_mipmap, repeat_enable;
            uniform vec4 u_roughness_channel = vec4(0.0, 1.0, 0.0, 0.0);

            uniform float u_metallic : hint_range(0.0, 1.0) = 0.0;
            uniform bool u_has_metallic_texture = false;
            uniform sampler2D u_metallic_texture : hint_default_white, filter_linear_mipmap, repeat_enable;
            uniform vec4 u_metallic_channel = vec4(0.0, 0.0, 1.0, 0.0);

            uniform bool u_has_normal_texture = false;
            uniform sampler2D u_normal_texture : hint_normal, filter_linear_mipmap, repeat_enable;
            uniform float u_normal_scale = 1.0;

            uniform bool u_emission_enabled = false;
            uniform vec4 u_emission_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);
            uniform float u_emission_energy = 1.0;
            uniform bool u_has_emission_texture = false;
            uniform sampler2D u_emission_texture : source_color, filter_linear_mipmap, repeat_enable;
            uniform bool u_emission_on_uv2 = false;
            uniform bool u_emission_multiply = false;

            uniform float u_alpha_scissor_threshold = 0.5;
            uniform bool u_use_toon = false;

            uniform int u_zone_count = 0;
            uniform vec3 u_zone_centers[5];
            uniform float u_zone_radii[5];
            uniform vec3 u_zone_displacements[5];
            uniform vec3 u_zone_outward[5];
            uniform float u_zone_squash[5];

            void vertex() {
                vec3 total_offset = vec3(0.0);
                for (int i = 0; i < 5; i++) {
                    if (i >= u_zone_count) {
                        break;
                    }
                    float r = max(u_zone_radii[i], 0.01);
                    vec3 rel = VERTEX - u_zone_centers[i];
                    float dist_sq = dot(rel, rel);
                    float cutoff_sq = (r * 2.4) * (r * 2.4);
                    if (dist_sq < cutoff_sq) {
                        float w = exp(-dist_sq / (2.0 * r * r));
                        total_offset += u_zone_displacements[i] * w;

                        // Volume-preserving squash bulge perpendicular to outward axis under compression.
                        float sq = clamp(u_zone_squash[i], 0.0, 1.0);
                        if (sq > 0.001) {
                            vec3 out_dir = u_zone_outward[i];
                            float out_len = length(out_dir);
                            if (out_len > 0.001) {
                                out_dir /= out_len;
                                vec3 radial = rel - out_dir * dot(rel, out_dir);
                                total_offset += radial * (sq * 0.14 * w);
                                total_offset -= out_dir * (sq * 0.015 * w);
                            }
                        }
                    }
                }
                VERTEX += total_offset;
            }

            void fragment() {
                vec2 base_uv = UV * u_uv1_scale.xy + u_uv1_offset.xy;
                vec2 second_uv = UV2 * u_uv2_scale.xy + u_uv2_offset.xy;
                vec4 tex = u_has_albedo_texture ? texture(u_albedo_texture, base_uv) : vec4(1.0);
                vec4 albedo = u_albedo_color * tex;
                if (u_vertex_color_as_albedo) {
                    albedo *= COLOR;
                }
                ALBEDO = albedo.rgb;{{alphaSnippet}}{{litFragmentSnippet}}
            }
            {{lightSnippet}}
            """;
    }

    private static Shader GetOrCreateSharedShader(SoftTissueShaderVariantKey variant)
    {
        if (SharedShaders.TryGetValue(variant, out var existing) && GodotObject.IsInstanceValid(existing))
            return existing;

        var shader = new Shader
        {
            Code = BuildSoftTissueShaderCode(variant)
        };
        SharedShaders[variant] = shader;
        return shader;
    }

    private readonly LoadedCharacterRig _rig;
    private readonly IReadOnlyList<MeshInstance3D> _meshes;
    private readonly List<(MeshInstance3D Mesh, int BlendIdx, SoftTissueBlendShapeDefinition Def)> _blendBindings = [];
    private readonly List<SurfaceShaderSlot> _shaderSlots = [];
    private readonly NumVector3[] _dispScratch = new NumVector3[SoftTissueFallbackBakeCache.MaxShaderZones];
    private readonly float[] _compScratch = new float[SoftTissueFallbackBakeCache.MaxShaderZones];
    private readonly Vector3[] _centersUniform = new Vector3[SoftTissueFallbackBakeCache.MaxShaderZones];
    private readonly float[] _radiiUniform = new float[SoftTissueFallbackBakeCache.MaxShaderZones];
    private readonly Vector3[] _dispsUniform = new Vector3[SoftTissueFallbackBakeCache.MaxShaderZones];
    private readonly Vector3[] _outwardUniform = new Vector3[SoftTissueFallbackBakeCache.MaxShaderZones];
    private readonly float[] _squashUniform = new float[SoftTissueFallbackBakeCache.MaxShaderZones];

    private bool _shaderActive;

    public SoftTissueFallbackController(
        LoadedCharacterRig rig,
        IReadOnlyList<MeshInstance3D> meshes,
        SoftTissueRigProfile profile)
    {
        _rig = rig ?? throw new ArgumentNullException(nameof(rig));
        _meshes = meshes ?? [];

        // Bind any discovered soft-tissue blendshapes directly to their mesh instances.
        if (profile.BlendShapes.Count > 0)
        {
            var defByName = new Dictionary<string, SoftTissueBlendShapeDefinition>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < profile.BlendShapes.Count; i++)
                defByName.TryAdd(profile.BlendShapes[i].BlendShapeName, profile.BlendShapes[i]);

            for (var m = 0; m < _meshes.Count; m++)
            {
                var mi = _meshes[m];
                if (mi.Mesh is not ArrayMesh arrayMesh)
                    continue;

                var count = Math.Min(mi.GetBlendShapeCount(), arrayMesh.GetBlendShapeCount());
                for (var b = 0; b < count; b++)
                {
                    var name = arrayMesh.GetBlendShapeName(b).ToString();
                    if (defByName.TryGetValue(name, out var def))
                        _blendBindings.Add((mi, b, def));
                }
            }
        }
    }

    public bool HasBlendShapeTargets => _blendBindings.Count > 0;
    public bool IsShaderFallbackActive => _shaderActive;

    public static bool IsSoftTissueShaderMaterial(Material? mat) =>
        mat is ShaderMaterial sm && sm.HasMeta(SoftTissueShaderMetaKey);

    /// <summary>
    /// Applies deterministic boneless fallback at <paramref name="timeSeconds"/> (blendshapes if present,
    /// otherwise vertex-displacement shader uniforms). Restores original materials cleanly when disabled.
    /// </summary>
    public void ApplyAtTime(SoftTissueFallbackBakeCache? cache, float timeSeconds)
    {
        if (cache is null || cache.IsEmpty)
        {
            DeactivateShaderFallback();
            return;
        }

        var zoneCount = Math.Min(cache.Zones.Count, SoftTissueFallbackBakeCache.MaxShaderZones);
        if (zoneCount <= 0)
        {
            DeactivateShaderFallback();
            return;
        }

        if (!cache.Sample(timeSeconds, _dispScratch.AsSpan(0, zoneCount), _compScratch.AsSpan(0, zoneCount)))
        {
            DeactivateShaderFallback();
            return;
        }

        // 1. Apply blendshape fallback whenever matching morphs exist on the rig.
        if (_blendBindings.Count > 0)
        {
            ApplyBlendShapes(cache, zoneCount);
            DeactivateShaderFallback();
            return;
        }

        // 2. Otherwise drive vertex-displacement spatial shader uniforms in mesh-local space.
        EnsureShaderSlotsInitialized();
        if (_shaderSlots.Count == 0)
            return;

        _shaderActive = true;

        var skel = _rig.Skeleton;
        if (!GodotObject.IsInstanceValid(skel) || !skel.IsInsideTree())
            return;

        var skelGlobal = skel.GlobalTransform;
        if (!IsFiniteTransform(skelGlobal))
            return;

        var boneCount = skel.GetBoneCount();

        for (var slotIdx = 0; slotIdx < _shaderSlots.Count; slotIdx++)
        {
            var slot = _shaderSlots[slotIdx];
            if (!GodotObject.IsInstanceValid(slot.MeshInstance) || !slot.MeshInstance.IsInsideTree())
                continue;

            // Respect hidden-surface vertex-discard material for hidden mesh parts.
            var currentOverride = slot.MeshInstance.GetSurfaceOverrideMaterial(slot.SurfaceIndex);
            if (LoadedCharacterRig.IsHiddenSurfaceMaterial(currentOverride))
                continue;

            // Skip zero-scale / singular-transform meshes (e.g. collapsed reference planes in glTF exports)
            // instead of throwing InvalidOperationException from Transform3D.AffineInverse().
            if (!TryAffineInverse(slot.MeshInstance.GlobalTransform, out var meshGlobalInv))
            {
                if (currentOverride == slot.ShaderMaterial)
                    slot.MeshInstance.SetSurfaceOverrideMaterial(slot.SurfaceIndex, slot.OriginalSurfaceOverride);
                continue;
            }

            if (currentOverride != slot.ShaderMaterial)
                slot.MeshInstance.SetSurfaceOverrideMaterial(slot.SurfaceIndex, slot.ShaderMaterial);

            var skelToMesh = meshGlobalInv * skelGlobal;
            if (!IsFiniteTransform(skelToMesh))
                continue;

            var activeUniformZones = 0;
            for (var z = 0; z < zoneCount; z++)
            {
                var zoneDef = cache.Zones[z];
                if (zoneDef.AnchorBoneIndex < 0 || zoneDef.AnchorBoneIndex >= boneCount)
                    continue;

                var anchorPose = skel.GetBoneGlobalPose(zoneDef.AnchorBoneIndex);
                if (!IsFiniteTransform(anchorPose))
                    continue;

                var zoneToMesh = skelToMesh * anchorPose;

                var localCenter = new Vector3(zoneDef.AnchorLocalOffset.X, zoneDef.AnchorLocalOffset.Y, zoneDef.AnchorLocalOffset.Z);
                var dispAnchor = new Vector3(_dispScratch[z].X, _dispScratch[z].Y, _dispScratch[z].Z);
                var outAnchor = new Vector3(zoneDef.OutwardLocalDir.X, zoneDef.OutwardLocalDir.Y, zoneDef.OutwardLocalDir.Z);
                var outMesh = zoneToMesh.Basis * outAnchor;
                var outNormalized = outMesh.LengthSquared() > 1e-8f ? outMesh.Normalized() : Vector3.Forward;

                _centersUniform[activeUniformZones] = zoneToMesh * localCenter;
                _radiiUniform[activeUniformZones] = MathF.Max(0.02f, zoneDef.RadiusMeters);
                _dispsUniform[activeUniformZones] = zoneToMesh.Basis * dispAnchor;
                _outwardUniform[activeUniformZones] = outNormalized;
                _squashUniform[activeUniformZones] = _compScratch[z];
                activeUniformZones++;
            }

            slot.ShaderMaterial.SetShaderParameter("u_zone_count", activeUniformZones);
            slot.ShaderMaterial.SetShaderParameter("u_zone_centers", _centersUniform);
            slot.ShaderMaterial.SetShaderParameter("u_zone_radii", _radiiUniform);
            slot.ShaderMaterial.SetShaderParameter("u_zone_displacements", _dispsUniform);
            slot.ShaderMaterial.SetShaderParameter("u_zone_outward", _outwardUniform);
            slot.ShaderMaterial.SetShaderParameter("u_zone_squash", _squashUniform);
        }
    }

    /// <summary>
    /// Synchronizes Lookbook preset colors/roughness/toon flags into active soft-tissue shader materials
    /// so Stylized / Clay / Real-Time PBR presets look cohesive when boneless shader fallback is active.
    /// </summary>
    public static void SyncLookbookToSoftTissueMaterial(
        ShaderMaterial shaderMat,
        EvaluatedEnvironmentState envState,
        SceneColor? actorTint,
        bool hasAuthoredTexturedMaterials)
    {
        var forceClay = envState.ActivePreset == LookbookPresetId.ClayMannequin;
        shaderMat.SetShaderParameter("u_use_toon", envState.UseToonShading);

        if (hasAuthoredTexturedMaterials && !forceClay)
        {
            if (shaderMat.HasMeta("orig_albedo_color"))
                shaderMat.SetShaderParameter("u_albedo_color", shaderMat.GetMeta("orig_albedo_color").AsColor());
            if (shaderMat.HasMeta("orig_has_tex"))
                shaderMat.SetShaderParameter("u_has_albedo_texture", shaderMat.GetMeta("orig_has_tex").AsBool());
            if (shaderMat.HasMeta("orig_vertex_color"))
                shaderMat.SetShaderParameter("u_vertex_color_as_albedo", shaderMat.GetMeta("orig_vertex_color").AsBool());
            if (shaderMat.HasMeta("orig_roughness"))
                shaderMat.SetShaderParameter("u_roughness", (float)shaderMat.GetMeta("orig_roughness").AsDouble());
            if (shaderMat.HasMeta("orig_has_rough_tex"))
                shaderMat.SetShaderParameter("u_has_roughness_texture", shaderMat.GetMeta("orig_has_rough_tex").AsBool());
            if (shaderMat.HasMeta("orig_metallic"))
                shaderMat.SetShaderParameter("u_metallic", (float)shaderMat.GetMeta("orig_metallic").AsDouble());
            if (shaderMat.HasMeta("orig_has_metal_tex"))
                shaderMat.SetShaderParameter("u_has_metallic_texture", shaderMat.GetMeta("orig_has_metal_tex").AsBool());
            if (shaderMat.HasMeta("orig_has_normal_tex"))
                shaderMat.SetShaderParameter("u_has_normal_texture", shaderMat.GetMeta("orig_has_normal_tex").AsBool());
            if (shaderMat.HasMeta("orig_emission_enabled"))
                shaderMat.SetShaderParameter("u_emission_enabled", shaderMat.GetMeta("orig_emission_enabled").AsBool());
            if (shaderMat.HasMeta("orig_emission_color"))
                shaderMat.SetShaderParameter("u_emission_color", shaderMat.GetMeta("orig_emission_color").AsColor());
            if (shaderMat.HasMeta("orig_emission_energy"))
                shaderMat.SetShaderParameter("u_emission_energy", (float)shaderMat.GetMeta("orig_emission_energy").AsDouble());
            if (shaderMat.HasMeta("orig_has_emission_tex"))
                shaderMat.SetShaderParameter("u_has_emission_texture", shaderMat.GetMeta("orig_has_emission_tex").AsBool());
            if (shaderMat.HasMeta("orig_next_pass") && shaderMat.GetMeta("orig_next_pass").AsGodotObject() is Material origNext)
                shaderMat.NextPass = origNext;
            return;
        }

        var baseColor = envState.CharacterBaseColor;
        if (actorTint is SceneColor tint)
        {
            var tintWeight = forceClay ? 0.20f : 0.65f;
            baseColor = SceneColor.Lerp(baseColor, tint, tintWeight);
        }

        shaderMat.SetShaderParameter("u_albedo_color", new Color(baseColor.R, baseColor.G, baseColor.B, baseColor.A));
        shaderMat.SetShaderParameter("u_has_albedo_texture", false);
        shaderMat.SetShaderParameter("u_vertex_color_as_albedo", false);
        shaderMat.SetShaderParameter("u_roughness", envState.CharacterRoughness);
        shaderMat.SetShaderParameter("u_has_roughness_texture", false);
        shaderMat.SetShaderParameter("u_metallic", envState.CharacterMetallic);
        shaderMat.SetShaderParameter("u_has_metallic_texture", false);
        shaderMat.SetShaderParameter("u_has_normal_texture", false);
        shaderMat.SetShaderParameter("u_emission_enabled", false);
        shaderMat.SetShaderParameter("u_has_emission_texture", false);
        if (forceClay)
            shaderMat.NextPass = null;
    }

    public void DeactivateShaderFallback()
    {
        if (!_shaderActive)
            return;

        _shaderActive = false;
        for (var i = 0; i < _shaderSlots.Count; i++)
        {
            var slot = _shaderSlots[i];
            if (!GodotObject.IsInstanceValid(slot.MeshInstance))
                continue;

            var cur = slot.MeshInstance.GetSurfaceOverrideMaterial(slot.SurfaceIndex);
            if (cur == slot.ShaderMaterial)
                slot.MeshInstance.SetSurfaceOverrideMaterial(slot.SurfaceIndex, slot.OriginalSurfaceOverride);
        }
    }

    private void ApplyBlendShapes(SoftTissueFallbackBakeCache cache, int zoneCount)
    {
        for (var i = 0; i < _blendBindings.Count; i++)
        {
            var (mesh, blendIdx, def) = _blendBindings[i];
            if (!GodotObject.IsInstanceValid(mesh))
                continue;

            var accum = 0f;
            var matches = 0;
            for (var z = 0; z < zoneCount; z++)
            {
                var zoneDef = cache.Zones[z];
                if (zoneDef.Region != def.Region)
                    continue;
                if (def.Side != SoftTissueSide.Center && zoneDef.Side != SoftTissueSide.Center && def.Side != zoneDef.Side)
                    continue;

                var d = _dispScratch[z];
                var comp = _compScratch[z];
                var radius = MathF.Max(0.03f, zoneDef.RadiusMeters);
                var outProj = NumVector3.Dot(d, zoneDef.OutwardLocalDir) / radius;
                var upProj = d.Y / radius;

                var val = def.Axis switch
                {
                    SoftTissueBlendShapeAxis.BounceUp => MathF.Max(0f, upProj * 2.5f),
                    SoftTissueBlendShapeAxis.BounceDown => MathF.Max(0f, -upProj * 2.5f),
                    SoftTissueBlendShapeAxis.SwayOutward => MathF.Max(0f, outProj * 2.5f),
                    SoftTissueBlendShapeAxis.SwayInward => MathF.Max(0f, -outProj * 2.5f),
                    SoftTissueBlendShapeAxis.CompressInward => comp,
                    _ => MathF.Min(1f, (d.Length() / radius) * 2.2f)
                };

                accum += val;
                matches++;
            }

            if (matches > 0)
                mesh.SetBlendShapeValue(blendIdx, Math.Clamp(accum / matches, 0f, 1f));
        }
    }

    private void EnsureShaderSlotsInitialized()
    {
        if (_shaderSlots.Count > 0)
            return;

        for (var m = 0; m < _meshes.Count; m++)
        {
            var mi = _meshes[m];
            if (!GodotObject.IsInstanceValid(mi) || mi.Mesh is not Mesh mesh)
                continue;

            var surfaceCount = mesh.GetSurfaceCount();
            for (var s = 0; s < surfaceCount; s++)
            {
                var origOverride = mi.GetSurfaceOverrideMaterial(s);
                if (LoadedCharacterRig.IsHiddenSurfaceMaterial(origOverride))
                    origOverride = null;

                var activeMat = origOverride ?? mesh.SurfaceGetMaterial(s) ?? mi.GetActiveMaterial(s);

                // Never clobber an authored non-BaseMaterial3D ShaderMaterial with a generic PBR wrapper.
                if (activeMat is ShaderMaterial)
                    continue;

                var cullMode = BaseMaterial3D.CullModeEnum.Back;
                var unshaded = false;
                var alphaMode = SoftTissueAlphaMode.Opaque;
                var alphaScissorThreshold = 0.5f;

                var albedoColor = new Color(0.82f, 0.84f, 0.88f, 1f);
                Texture2D? albedoTex = null;
                var vertexColorAsAlbedo = false;
                var uv1Scale = Vector3.One;
                var uv1Offset = Vector3.Zero;
                var uv2Scale = Vector3.One;
                var uv2Offset = Vector3.Zero;

                var roughness = 0.55f;
                Texture2D? roughnessTex = null;
                var roughnessChannel = new Vector4(0f, 1f, 0f, 0f);
                var metallic = 0.0f;
                Texture2D? metallicTex = null;
                var metallicChannel = new Vector4(0f, 0f, 1f, 0f);

                var hasNormalTex = false;
                Texture2D? normalTex = null;
                var normalScale = 1.0f;

                var emissionEnabled = false;
                var emissionColor = new Color(0f, 0f, 0f, 1f);
                var emissionEnergy = 1.0f;
                Texture2D? emissionTex = null;
                var emissionOnUv2 = false;
                var emissionMultiply = false;

                if (activeMat is BaseMaterial3D baseMat)
                {
                    cullMode = baseMat.CullMode;
                    unshaded = baseMat.ShadingMode == BaseMaterial3D.ShadingModeEnum.Unshaded;
                    alphaMode = baseMat.Transparency switch
                    {
                        BaseMaterial3D.TransparencyEnum.AlphaScissor => SoftTissueAlphaMode.AlphaScissor,
                        BaseMaterial3D.TransparencyEnum.Alpha or
                        BaseMaterial3D.TransparencyEnum.AlphaHash or
                        BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass => SoftTissueAlphaMode.AlphaBlend,
                        _ => SoftTissueAlphaMode.Opaque
                    };
                    alphaScissorThreshold = baseMat.AlphaScissorThreshold;

                    albedoColor = baseMat.AlbedoColor;
                    albedoTex = baseMat.AlbedoTexture;
                    vertexColorAsAlbedo = baseMat.VertexColorUseAsAlbedo;
                    uv1Scale = baseMat.Uv1Scale;
                    uv1Offset = baseMat.Uv1Offset;
                    uv2Scale = baseMat.UV2Scale;
                    uv2Offset = baseMat.UV2Offset;

                    roughness = baseMat.Roughness;
                    roughnessTex = baseMat.RoughnessTexture;
                    roughnessChannel = TextureChannelToMask(baseMat.RoughnessTextureChannel);
                    metallic = baseMat.Metallic;
                    metallicTex = baseMat.MetallicTexture;
                    metallicChannel = TextureChannelToMask(baseMat.MetallicTextureChannel);

                    hasNormalTex = baseMat.NormalEnabled && baseMat.NormalTexture is not null;
                    normalTex = baseMat.NormalTexture;
                    normalScale = baseMat.NormalScale;

                    emissionEnabled = baseMat.EmissionEnabled;
                    emissionColor = baseMat.Emission;
                    emissionEnergy = baseMat.EmissionEnergyMultiplier;
                    emissionTex = baseMat.EmissionTexture;
                    emissionOnUv2 = baseMat.EmissionOnUV2;
                    emissionMultiply = baseMat.EmissionOperator == BaseMaterial3D.EmissionOperatorEnum.Multiply;
                }

                var variant = new SoftTissueShaderVariantKey(cullMode, unshaded, alphaMode);
                var shaderMat = new ShaderMaterial { Shader = GetOrCreateSharedShader(variant) };
                shaderMat.SetMeta(SoftTissueShaderMetaKey, true);

                shaderMat.SetShaderParameter("u_albedo_color", albedoColor);
                shaderMat.SetShaderParameter("u_has_albedo_texture", albedoTex is not null);
                if (albedoTex is not null)
                    shaderMat.SetShaderParameter("u_albedo_texture", albedoTex);
                shaderMat.SetShaderParameter("u_vertex_color_as_albedo", vertexColorAsAlbedo);
                shaderMat.SetShaderParameter("u_uv1_scale", uv1Scale);
                shaderMat.SetShaderParameter("u_uv1_offset", uv1Offset);
                shaderMat.SetShaderParameter("u_uv2_scale", uv2Scale);
                shaderMat.SetShaderParameter("u_uv2_offset", uv2Offset);

                shaderMat.SetShaderParameter("u_roughness", roughness);
                shaderMat.SetShaderParameter("u_has_roughness_texture", roughnessTex is not null);
                if (roughnessTex is not null)
                    shaderMat.SetShaderParameter("u_roughness_texture", roughnessTex);
                shaderMat.SetShaderParameter("u_roughness_channel", roughnessChannel);

                shaderMat.SetShaderParameter("u_metallic", metallic);
                shaderMat.SetShaderParameter("u_has_metallic_texture", metallicTex is not null);
                if (metallicTex is not null)
                    shaderMat.SetShaderParameter("u_metallic_texture", metallicTex);
                shaderMat.SetShaderParameter("u_metallic_channel", metallicChannel);

                shaderMat.SetShaderParameter("u_has_normal_texture", hasNormalTex);
                if (hasNormalTex && normalTex is not null)
                    shaderMat.SetShaderParameter("u_normal_texture", normalTex);
                shaderMat.SetShaderParameter("u_normal_scale", normalScale);

                shaderMat.SetShaderParameter("u_emission_enabled", emissionEnabled);
                shaderMat.SetShaderParameter("u_emission_color", emissionColor);
                shaderMat.SetShaderParameter("u_emission_energy", emissionEnergy);
                shaderMat.SetShaderParameter("u_has_emission_texture", emissionTex is not null);
                if (emissionTex is not null)
                    shaderMat.SetShaderParameter("u_emission_texture", emissionTex);
                shaderMat.SetShaderParameter("u_emission_on_uv2", emissionOnUv2);
                shaderMat.SetShaderParameter("u_emission_multiply", emissionMultiply);

                shaderMat.SetShaderParameter("u_alpha_scissor_threshold", alphaScissorThreshold);

                shaderMat.SetMeta("orig_albedo_color", albedoColor);
                shaderMat.SetMeta("orig_has_tex", albedoTex is not null);
                shaderMat.SetMeta("orig_vertex_color", vertexColorAsAlbedo);
                shaderMat.SetMeta("orig_roughness", (double)roughness);
                shaderMat.SetMeta("orig_has_rough_tex", roughnessTex is not null);
                shaderMat.SetMeta("orig_metallic", (double)metallic);
                shaderMat.SetMeta("orig_has_metal_tex", metallicTex is not null);
                shaderMat.SetMeta("orig_has_normal_tex", hasNormalTex);
                shaderMat.SetMeta("orig_emission_enabled", emissionEnabled);
                shaderMat.SetMeta("orig_emission_color", emissionColor);
                shaderMat.SetMeta("orig_emission_energy", (double)emissionEnergy);
                shaderMat.SetMeta("orig_has_emission_tex", emissionTex is not null);

                if (activeMat?.NextPass is Material nextPass)
                {
                    shaderMat.NextPass = nextPass;
                    shaderMat.SetMeta("orig_next_pass", nextPass);
                }

                _shaderSlots.Add(new SurfaceShaderSlot(mi, s, origOverride, shaderMat));
            }
        }
    }

    private static Vector4 TextureChannelToMask(BaseMaterial3D.TextureChannel channel) => channel switch
    {
        BaseMaterial3D.TextureChannel.Red => new Vector4(1f, 0f, 0f, 0f),
        BaseMaterial3D.TextureChannel.Green => new Vector4(0f, 1f, 0f, 0f),
        BaseMaterial3D.TextureChannel.Blue => new Vector4(0f, 0f, 1f, 0f),
        BaseMaterial3D.TextureChannel.Alpha => new Vector4(0f, 0f, 0f, 1f),
        _ => new Vector4(0.33333334f, 0.33333334f, 0.33333334f, 0f)
    };

    private static bool TryAffineInverse(Transform3D transform, out Transform3D inverse)
    {
        if (!IsFiniteTransform(transform))
        {
            inverse = Transform3D.Identity;
            return false;
        }

        var det = transform.Basis.Determinant();
        if (!float.IsFinite(det) || MathF.Abs(det) < 1e-8f)
        {
            inverse = Transform3D.Identity;
            return false;
        }

        var inv = transform.AffineInverse();
        if (!IsFiniteTransform(inv))
        {
            inverse = Transform3D.Identity;
            return false;
        }

        inverse = inv;
        return true;
    }

    private static bool IsFiniteTransform(Transform3D t) =>
        IsFiniteVec3(t.Origin) &&
        IsFiniteVec3(t.Basis.X) &&
        IsFiniteVec3(t.Basis.Y) &&
        IsFiniteVec3(t.Basis.Z);

    private static bool IsFiniteVec3(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private sealed record SurfaceShaderSlot(
        MeshInstance3D MeshInstance,
        int SurfaceIndex,
        Material? OriginalSurfaceOverride,
        ShaderMaterial ShaderMaterial);
}
