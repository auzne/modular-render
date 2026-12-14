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

    /// <summary>
    /// Built-in Godot 4 spatial shader performing smooth Gaussian-falloff vertex displacement
    /// and volume-preserving radial squash/bulge across up to 5 anatomical zones.
    /// Designed with standard named uniforms so Step 4.3 Custom Shaders can inspect or extend it.
    /// </summary>
    public const string BuiltInSoftTissueShaderCode = """
        shader_type spatial;
        render_mode diffuse_burley, specular_schlick_ggx;

        uniform vec4 u_albedo_color : source_color = vec4(0.82, 0.84, 0.88, 1.0);
        uniform bool u_has_albedo_texture = false;
        uniform sampler2D u_albedo_texture : source_color, filter_linear_mipmap, repeat_enable;
        uniform float u_roughness : hint_range(0.0, 1.0) = 0.55;
        uniform float u_metallic : hint_range(0.0, 1.0) = 0.0;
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
            vec4 tex = u_has_albedo_texture ? texture(u_albedo_texture, UV) : vec4(1.0);
            ALBEDO = u_albedo_color.rgb * tex.rgb;
            ROUGHNESS = u_roughness;
            METALLIC = u_metallic;
        }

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

    private static Shader? _sharedShader;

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
        var skelGlobal = skel.GlobalTransform;
        var boneCount = skel.GetBoneCount();

        for (var slotIdx = 0; slotIdx < _shaderSlots.Count; slotIdx++)
        {
            var slot = _shaderSlots[slotIdx];
            if (!GodotObject.IsInstanceValid(slot.MeshInstance))
                continue;

            // Respect hidden-surface vertex-discard material for hidden mesh parts.
            var currentOverride = slot.MeshInstance.GetSurfaceOverrideMaterial(slot.SurfaceIndex);
            if (LoadedCharacterRig.IsHiddenSurfaceMaterial(currentOverride))
                continue;

            if (currentOverride != slot.ShaderMaterial)
                slot.MeshInstance.SetSurfaceOverrideMaterial(slot.SurfaceIndex, slot.ShaderMaterial);

            var meshGlobalInv = slot.MeshInstance.GlobalTransform.AffineInverse();
            var skelToMesh = meshGlobalInv * skelGlobal;

            var activeUniformZones = 0;
            for (var z = 0; z < zoneCount; z++)
            {
                var zoneDef = cache.Zones[z];
                if (zoneDef.AnchorBoneIndex < 0 || zoneDef.AnchorBoneIndex >= boneCount)
                    continue;

                var anchorPose = skel.GetBoneGlobalPose(zoneDef.AnchorBoneIndex);
                var zoneToMesh = skelToMesh * anchorPose;

                var localCenter = new Vector3(zoneDef.AnchorLocalOffset.X, zoneDef.AnchorLocalOffset.Y, zoneDef.AnchorLocalOffset.Z);
                var dispAnchor = new Vector3(_dispScratch[z].X, _dispScratch[z].Y, _dispScratch[z].Z);
                var outAnchor = new Vector3(zoneDef.OutwardLocalDir.X, zoneDef.OutwardLocalDir.Y, zoneDef.OutwardLocalDir.Z);

                _centersUniform[activeUniformZones] = zoneToMesh * localCenter;
                _radiiUniform[activeUniformZones] = MathF.Max(0.02f, zoneDef.RadiusMeters);
                _dispsUniform[activeUniformZones] = zoneToMesh.Basis * dispAnchor;
                _outwardUniform[activeUniformZones] = (zoneToMesh.Basis * outAnchor).Normalized();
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
            if (shaderMat.HasMeta("orig_roughness"))
                shaderMat.SetShaderParameter("u_roughness", (float)shaderMat.GetMeta("orig_roughness").AsDouble());
            if (shaderMat.HasMeta("orig_metallic"))
                shaderMat.SetShaderParameter("u_metallic", (float)shaderMat.GetMeta("orig_metallic").AsDouble());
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
        shaderMat.SetShaderParameter("u_roughness", envState.CharacterRoughness);
        shaderMat.SetShaderParameter("u_metallic", envState.CharacterMetallic);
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

        if (_sharedShader is null || !GodotObject.IsInstanceValid(_sharedShader))
        {
            _sharedShader = new Shader
            {
                Code = BuiltInSoftTissueShaderCode
            };
        }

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
                var shaderMat = new ShaderMaterial { Shader = _sharedShader };
                shaderMat.SetMeta(SoftTissueShaderMetaKey, true);

                var albedoColor = new Color(0.82f, 0.84f, 0.88f, 1f);
                Texture2D? albedoTex = null;
                var roughness = 0.55f;
                var metallic = 0.0f;

                if (activeMat is StandardMaterial3D std)
                {
                    albedoColor = std.AlbedoColor;
                    albedoTex = std.AlbedoTexture;
                    roughness = std.Roughness;
                    metallic = std.Metallic;
                }

                shaderMat.SetShaderParameter("u_albedo_color", albedoColor);
                shaderMat.SetShaderParameter("u_has_albedo_texture", albedoTex is not null);
                if (albedoTex is not null)
                    shaderMat.SetShaderParameter("u_albedo_texture", albedoTex);
                shaderMat.SetShaderParameter("u_roughness", roughness);
                shaderMat.SetShaderParameter("u_metallic", metallic);

                shaderMat.SetMeta("orig_albedo_color", albedoColor);
                shaderMat.SetMeta("orig_has_tex", albedoTex is not null);
                shaderMat.SetMeta("orig_roughness", (double)roughness);
                shaderMat.SetMeta("orig_metallic", (double)metallic);

                _shaderSlots.Add(new SurfaceShaderSlot(mi, s, origOverride, shaderMat));
            }
        }
    }

    private sealed record SurfaceShaderSlot(
        MeshInstance3D MeshInstance,
        int SurfaceIndex,
        Material? OriginalSurfaceOverride,
        ShaderMaterial ShaderMaterial);
}
