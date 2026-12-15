using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Live deterministic object deformation status for a runtime prop (used by the Prop Inspector).
/// </summary>
public readonly record struct PropDeformationRuntimeStatus(
    bool Enabled,
    bool UsingBlendShapes,
    bool UsingVertexShader,
    int ActiveContactCount,
    float MaxIndentMeters,
    int AvailableBlendShapeCount,
    int MatchedBlendShapeCount,
    IReadOnlyList<string> MatchedBlendShapeNames);

/// <summary>
/// Per-prop runtime controller realizing Step 5.2 Deterministic Object Deformation via:
/// (1) contact-zone BlendShape morph targets when present on the mesh, and/or
/// (2) a Lookbook-synced Gaussian crater + rim-bulge vertex-displacement spatial <c>.gdshader</c>
/// preserving original textures, PBR/Toon/Clay styling, and clean material restoration.
/// </summary>
public sealed class ObjectDeformationController
{
    public const string DeformablePartMetaKey = "modular_render_deformable_part";
    public const string DeformationShaderMetaKey = "modular_render_object_deform_shader";

    private readonly record struct ShaderVariantKey(
        bool CullDisabled,
        bool AlphaScissor,
        bool AlphaBlend);

    private static readonly Dictionary<ShaderVariantKey, Shader> SharedShaders = [];

    private readonly Node3D _propRoot;
    private readonly Node3D _meshRoot;
    private readonly List<MeshInstance3D> _targetMeshes = [];
    private readonly List<string> _availableBlendShapeNames = [];
    private readonly List<(MeshInstance3D Mesh, int BlendIndex, string Name)> _blendBindings = [];
    private readonly List<DeformSurfaceSlot> _shaderSlots = [];
    private readonly Vector4[] _posDepthUniform = new Vector4[ObjectDeformationShaderGenerator.MaxContactPoints];
    private readonly Vector4[] _radBulgeUniform = new Vector4[ObjectDeformationShaderGenerator.MaxContactPoints];

    private SceneVec3 _localBoundsMin = new(-0.5f, 0f, -0.5f);
    private SceneVec3 _localBoundsMax = new(0.5f, 0.5f, 0.5f);
    private bool _shaderSlotsInitialized;
    private bool _shaderActive;
    private bool _blendShapesActive;
    private bool _lastUseToon;
    private bool _lastClayOverride;

    public ObjectDeformationController(Node3D propRoot, Node3D meshRoot)
    {
        _propRoot = propRoot ?? throw new ArgumentNullException(nameof(propRoot));
        _meshRoot = meshRoot ?? throw new ArgumentNullException(nameof(meshRoot));
        RebuildMeshBindings();
    }

    public EvaluatedPropDeformation LastEvaluation { get; private set; } = EvaluatedPropDeformation.Inactive;
    public IReadOnlyList<MeshInstance3D> TargetMeshes => _targetMeshes;
    public IReadOnlyList<string> AvailableBlendShapeNames => _availableBlendShapeNames;
    public bool IsShaderActive => _shaderActive;
    public bool IsBlendShapeActive => _blendShapesActive;

    public static bool IsDeformationShaderMaterial(Material? mat) =>
        mat is ShaderMaterial sm && sm.HasMeta(DeformationShaderMetaKey);

    public bool IsTargetDeformableMesh(MeshInstance3D mesh) => _targetMeshes.Contains(mesh);

    /// <summary>
    /// Re-scans <see cref="_meshRoot"/> after procedural geometry rebuilds (e.g., seat height changes).
    /// </summary>
    public void RebuildMeshBindings()
    {
        DeactivateShader();
        _shaderSlots.Clear();
        _shaderSlotsInitialized = false;
        _targetMeshes.Clear();
        _availableBlendShapeNames.Clear();
        _blendBindings.Clear();

        var allMeshes = new List<MeshInstance3D>();
        CollectMeshesRecursive(_meshRoot, allMeshes);

        var tagged = allMeshes.Where(m => m.HasMeta(DeformablePartMetaKey)).ToList();
        var chosen = tagged.Count > 0 ? tagged : allMeshes;
        _targetMeshes.AddRange(chosen);

        var seenBsNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasBounds = false;
        var minV = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var maxV = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

        for (var i = 0; i < _targetMeshes.Count; i++)
        {
            var mi = _targetMeshes[i];
            if (!GodotObject.IsInstanceValid(mi) || mi.Mesh is null)
                continue;

            var rel = ComputeRelativeTransform(_propRoot, mi);
            var aabb = mi.Mesh.GetAabb();
            if (aabb.Size.LengthSquared() > 1e-8f)
            {
                for (var c = 0; c < 8; c++)
                {
                    var corner = new Vector3(
                        (c & 1) != 0 ? aabb.End.X : aabb.Position.X,
                        (c & 2) != 0 ? aabb.End.Y : aabb.Position.Y,
                        (c & 4) != 0 ? aabb.End.Z : aabb.Position.Z);
                    var p = rel * corner;
                    minV = new Vector3(MathF.Min(minV.X, p.X), MathF.Min(minV.Y, p.Y), MathF.Min(minV.Z, p.Z));
                    maxV = new Vector3(MathF.Max(maxV.X, p.X), MathF.Max(maxV.Y, p.Y), MathF.Max(maxV.Z, p.Z));
                    hasBounds = true;
                }
            }

            if (mi.Mesh is ArrayMesh arrayMesh)
            {
                var bsCount = Math.Min(mi.GetBlendShapeCount(), arrayMesh.GetBlendShapeCount());
                for (var b = 0; b < bsCount; b++)
                {
                    var name = arrayMesh.GetBlendShapeName(b).ToString();
                    if (string.IsNullOrWhiteSpace(name))
                        continue;
                    _blendBindings.Add((mi, b, name));
                    if (seenBsNames.Add(name))
                        _availableBlendShapeNames.Add(name);
                }
            }
        }

        if (hasBounds)
        {
            _localBoundsMin = new SceneVec3(minV.X, minV.Y, minV.Z);
            _localBoundsMax = new SceneVec3(maxV.X, maxV.Y, maxV.Z);
        }
        else
        {
            _localBoundsMin = new SceneVec3(-0.5f, 0f, -0.5f);
            _localBoundsMax = new SceneVec3(0.5f, 0.5f, 0.5f);
        }
    }

    public void ApplyDeformation(
        SceneProp prop,
        SceneTransform evaluatedPropTransform,
        IReadOnlyList<DeformationContactPoint>? contacts)
    {
        ArgumentNullException.ThrowIfNull(prop);

        var settings = prop.Deformation;
        if (settings is null || !settings.Enabled || _targetMeshes.Count == 0)
        {
            LastEvaluation = EvaluatedPropDeformation.Inactive;
            ResetBlendShapes();
            DeactivateShader();
            return;
        }

        var eval = ObjectDeformationSolver.Evaluate(
            prop,
            evaluatedPropTransform,
            _localBoundsMin,
            _localBoundsMax,
            contacts,
            _availableBlendShapeNames);
        LastEvaluation = eval;

        var hasMatchedBlendShapes = eval.BlendShapeWeights.Count > 0 && _blendBindings.Count > 0;
        var useBlendShapes = settings.Mode switch
        {
            ObjectDeformationMode.BlendShapesOnly => hasMatchedBlendShapes,
            ObjectDeformationMode.Both => hasMatchedBlendShapes,
            ObjectDeformationMode.Auto => hasMatchedBlendShapes,
            _ => false
        };

        var useShader = settings.Mode switch
        {
            ObjectDeformationMode.VertexDisplacementShader => true,
            ObjectDeformationMode.Both => true,
            ObjectDeformationMode.Auto => !hasMatchedBlendShapes,
            _ => false
        };

        if (useBlendShapes)
        {
            _blendShapesActive = true;
            for (var i = 0; i < _blendBindings.Count; i++)
            {
                var (mi, bIdx, bsName) = _blendBindings[i];
                if (!GodotObject.IsInstanceValid(mi))
                    continue;
                if (eval.BlendShapeWeights.TryGetValue(bsName, out var weight))
                    mi.SetBlendShapeValue(bIdx, Math.Clamp(weight, 0f, 1.5f));
            }
        }
        else
        {
            ResetBlendShapes();
        }

        if (useShader)
        {
            ApplyVertexDisplacementShader(eval, prop.Color);
        }
        else
        {
            DeactivateShader();
        }
    }

    public void SyncLookbookStyle(EvaluatedEnvironmentState env, SceneColor propColor)
    {
        ArgumentNullException.ThrowIfNull(env);
        _lastUseToon = env.UseToonShading;
        _lastClayOverride = env.ActivePreset == LookbookPresetId.ClayMannequin;

        for (var i = 0; i < _shaderSlots.Count; i++)
        {
            var slot = _shaderSlots[i];
            slot.ShaderMaterial.SetShaderParameter("u_use_toon", _lastUseToon);
            slot.ShaderMaterial.SetShaderParameter("u_clay_override", _lastClayOverride);
            if (slot.FollowsPropBaseColor)
                slot.ShaderMaterial.SetShaderParameter("u_albedo_color", new Color(propColor.R, propColor.G, propColor.B, propColor.A));
        }
    }

    public PropDeformationRuntimeStatus GetStatus(SceneProp prop)
    {
        var enabled = prop.Deformation?.Enabled == true;
        var matched = LastEvaluation.BlendShapeWeights.Keys.ToArray();
        return new PropDeformationRuntimeStatus(
            Enabled: enabled,
            UsingBlendShapes: enabled && _blendShapesActive,
            UsingVertexShader: enabled && _shaderActive,
            ActiveContactCount: enabled ? LastEvaluation.Impulses.Count : 0,
            MaxIndentMeters: enabled ? LastEvaluation.MaxActiveDepthMeters : 0f,
            AvailableBlendShapeCount: _availableBlendShapeNames.Count,
            MatchedBlendShapeCount: matched.Length,
            MatchedBlendShapeNames: matched);
    }

    public void DeactivateShader()
    {
        if (!_shaderActive)
            return;

        _shaderActive = false;
        for (var i = 0; i < _shaderSlots.Count; i++)
        {
            var slot = _shaderSlots[i];
            if (!GodotObject.IsInstanceValid(slot.MeshInstance))
                continue;

            if (slot.UsedMaterialOverride)
            {
                if (slot.MeshInstance.MaterialOverride == slot.ShaderMaterial)
                    slot.MeshInstance.MaterialOverride = slot.OriginalMaterial;
            }
            else
            {
                var cur = slot.MeshInstance.GetSurfaceOverrideMaterial(slot.SurfaceIndex);
                if (cur == slot.ShaderMaterial)
                    slot.MeshInstance.SetSurfaceOverrideMaterial(slot.SurfaceIndex, slot.OriginalMaterial);
            }
        }
    }

    private void ResetBlendShapes()
    {
        if (!_blendShapesActive)
            return;

        _blendShapesActive = false;
        for (var i = 0; i < _blendBindings.Count; i++)
        {
            var (mi, bIdx, _) = _blendBindings[i];
            if (GodotObject.IsInstanceValid(mi))
                mi.SetBlendShapeValue(bIdx, 0f);
        }
    }

    private void ApplyVertexDisplacementShader(EvaluatedPropDeformation eval, SceneColor propColor)
    {
        EnsureShaderSlotsInitialized();
        if (_shaderSlots.Count == 0)
            return;

        _shaderActive = true;
        var downProp = new Vector3(eval.LocalDeformDirection.X, eval.LocalDeformDirection.Y, eval.LocalDeformDirection.Z);
        if (downProp.LengthSquared() < 1e-6f)
            downProp = Vector3.Down;
        else
            downProp = downProp.Normalized();
        var upProp = -downProp;

        var contactCount = Math.Min(eval.Impulses.Count, ObjectDeformationShaderGenerator.MaxContactPoints);

        for (var s = 0; s < _shaderSlots.Count; s++)
        {
            var slot = _shaderSlots[s];
            if (!GodotObject.IsInstanceValid(slot.MeshInstance))
                continue;

            // Respect Step 4.3 Custom Shaders if one is actively overriding this surface.
            if (slot.UsedMaterialOverride)
            {
                if (!CustomShaderStageController.IsCustomShaderMaterial(slot.MeshInstance.MaterialOverride) &&
                    slot.MeshInstance.MaterialOverride != slot.ShaderMaterial)
                {
                    slot.MeshInstance.MaterialOverride = slot.ShaderMaterial;
                }
            }
            else
            {
                var curOverride = slot.MeshInstance.GetSurfaceOverrideMaterial(slot.SurfaceIndex);
                if (!CustomShaderStageController.IsCustomShaderMaterial(curOverride) &&
                    curOverride != slot.ShaderMaterial)
                {
                    slot.MeshInstance.SetSurfaceOverrideMaterial(slot.SurfaceIndex, slot.ShaderMaterial);
                }
            }

            if (slot.FollowsPropBaseColor)
                slot.ShaderMaterial.SetShaderParameter("u_albedo_color", new Color(propColor.R, propColor.G, propColor.B, propColor.A));

            // Transform prop-local contact impulses into this child MeshInstance3D's local vertex space.
            var meshInProp = ComputeRelativeTransform(_propRoot, slot.MeshInstance);
            if (!TryAffineInverse(meshInProp, out var propToMesh))
                continue;

            var downMeshRaw = propToMesh.Basis * downProp;
            var downMeshLen = downMeshRaw.Length();
            if (downMeshLen < 1e-5f)
                continue;
            var downMesh = downMeshRaw / downMeshLen;
            var upMesh = -downMesh;

            // Convert prop-local height band into mesh-local projection along upMesh.
            var minPointMesh = propToMesh * (upProp * eval.MinDeformHeight);
            var maxPointMesh = propToMesh * (upProp * eval.MaxDeformHeight);
            var minHeightMesh = minPointMesh.Dot(upMesh);
            var maxHeightMesh = maxPointMesh.Dot(upMesh);
            if (maxHeightMesh < minHeightMesh + 0.01f)
                maxHeightMesh = minHeightMesh + 0.01f;

            // Average linear scale factor from prop space to mesh local space for radius/depth conversion.
            var propToMeshScale = (propToMesh.Basis.Column0.Length() + propToMesh.Basis.Column1.Length() + propToMesh.Basis.Column2.Length()) / 3f;
            if (!float.IsFinite(propToMeshScale) || propToMeshScale < 1e-4f)
                propToMeshScale = 1f;

            for (var i = 0; i < ObjectDeformationShaderGenerator.MaxContactPoints; i++)
            {
                if (i < contactCount)
                {
                    var imp = eval.Impulses[i];
                    var pProp = new Vector3(imp.LocalPosition.X, imp.LocalPosition.Y, imp.LocalPosition.Z);
                    var pMesh = propToMesh * pProp;
                    _posDepthUniform[i] = new Vector4(pMesh.X, pMesh.Y, pMesh.Z, imp.DepthMeters * propToMeshScale);
                    _radBulgeUniform[i] = new Vector4(MathF.Max(0.02f, imp.RadiusMeters * propToMeshScale), imp.EdgeBulge, 0f, 0f);
                }
                else
                {
                    _posDepthUniform[i] = Vector4.Zero;
                    _radBulgeUniform[i] = Vector4.Zero;
                }
            }

            slot.ShaderMaterial.SetShaderParameter("u_contact_count", contactCount);
            slot.ShaderMaterial.SetShaderParameter("u_deform_dir", downMesh);
            slot.ShaderMaterial.SetShaderParameter("u_min_deform_height", minHeightMesh);
            slot.ShaderMaterial.SetShaderParameter("u_max_deform_height", maxHeightMesh);
            slot.ShaderMaterial.SetShaderParameter("u_contact_pos_depth", _posDepthUniform);
            slot.ShaderMaterial.SetShaderParameter("u_contact_rad_bulge", _radBulgeUniform);
        }
    }

    private void EnsureShaderSlotsInitialized()
    {
        if (_shaderSlotsInitialized)
            return;
        _shaderSlotsInitialized = true;

        for (var m = 0; m < _targetMeshes.Count; m++)
        {
            var mi = _targetMeshes[m];
            if (!GodotObject.IsInstanceValid(mi) || mi.Mesh is null)
                continue;

            var followsBaseColor = mi.HasMeta(DeformablePartMetaKey) &&
                                   mi.GetMeta(DeformablePartMetaKey).AsString() == "primary";

            // If the mesh uses a single MaterialOverride (standard for procedural props), wrap it cleanly.
            if (mi.MaterialOverride is Material matOverride && !IsDeformationShaderMaterial(matOverride))
            {
                var shaderMat = CreateDeformationShaderMaterial(matOverride);
                _shaderSlots.Add(new DeformSurfaceSlot(mi, -1, UsedMaterialOverride: true, matOverride, shaderMat, followsBaseColor));
                continue;
            }

            var surfaceCount = mi.Mesh.GetSurfaceCount();
            for (var s = 0; s < surfaceCount; s++)
            {
                var surfOverride = mi.GetSurfaceOverrideMaterial(s);
                if (IsDeformationShaderMaterial(surfOverride))
                    continue;

                var activeMat = surfOverride ?? mi.Mesh.SurfaceGetMaterial(s);
                var shaderMat = CreateDeformationShaderMaterial(activeMat);
                _shaderSlots.Add(new DeformSurfaceSlot(mi, s, UsedMaterialOverride: false, surfOverride, shaderMat, followsBaseColor));
            }
        }
    }

    private ShaderMaterial CreateDeformationShaderMaterial(Material? sourceMat)
    {
        var std = sourceMat as StandardMaterial3D;
        var cullDisabled = std?.CullMode == BaseMaterial3D.CullModeEnum.Disabled;
        var alphaScissor = std?.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor;
        var alphaBlend = std?.Transparency is BaseMaterial3D.TransparencyEnum.Alpha or BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;

        var variant = new ShaderVariantKey(cullDisabled, alphaScissor, alphaBlend);
        var sm = new ShaderMaterial
        {
            Shader = GetOrCreateSharedShader(variant)
        };
        sm.SetMeta(DeformationShaderMetaKey, true);

        var albedo = std?.AlbedoColor ?? new Color(0.55f, 0.50f, 0.46f, 1.0f);
        var roughness = std?.Roughness ?? 0.78f;
        var metallic = std?.Metallic ?? 0.02f;

        sm.SetShaderParameter("u_albedo_color", albedo);
        sm.SetShaderParameter("u_roughness", roughness);
        sm.SetShaderParameter("u_metallic", metallic);
        sm.SetShaderParameter("u_use_toon", _lastUseToon);
        sm.SetShaderParameter("u_clay_override", _lastClayOverride);

        if (std is not null)
        {
            sm.SetMeta("orig_albedo_color", std.AlbedoColor);
            sm.SetMeta("orig_roughness", (double)std.Roughness);
            sm.SetMeta("orig_metallic", (double)std.Metallic);
            sm.SetMeta("orig_cull_disabled", cullDisabled);
            sm.SetMeta("orig_alpha_mode", (int)std.Transparency);
            sm.SetMeta("orig_alpha_scissor", (double)std.AlphaScissorThreshold);

            if (std.AlbedoTexture is Texture2D albedoTex)
            {
                sm.SetShaderParameter("u_has_albedo_texture", true);
                sm.SetShaderParameter("u_albedo_texture", albedoTex);
                sm.SetMeta("orig_albedo_texture", albedoTex);
            }

            sm.SetShaderParameter("u_vertex_color_as_albedo", std.VertexColorUseAsAlbedo);
            sm.SetShaderParameter("u_uv1_scale", std.Uv1Scale);
            sm.SetShaderParameter("u_uv1_offset", std.Uv1Offset);

            if (std.RoughnessTexture is Texture2D roughTex)
            {
                sm.SetShaderParameter("u_has_roughness_texture", true);
                sm.SetShaderParameter("u_roughness_texture", roughTex);
                sm.SetShaderParameter("u_roughness_channel", ChannelMask(std.RoughnessTextureChannel));
            }

            if (std.MetallicTexture is Texture2D metalTex)
            {
                sm.SetShaderParameter("u_has_metallic_texture", true);
                sm.SetShaderParameter("u_metallic_texture", metalTex);
                sm.SetShaderParameter("u_metallic_channel", ChannelMask(std.MetallicTextureChannel));
            }

            if (std.NormalEnabled && std.NormalTexture is Texture2D normTex)
            {
                sm.SetShaderParameter("u_has_normal_texture", true);
                sm.SetShaderParameter("u_normal_texture", normTex);
                sm.SetShaderParameter("u_normal_scale", std.NormalScale);
            }

            if (std.EmissionEnabled)
            {
                sm.SetShaderParameter("u_emission_enabled", true);
                sm.SetShaderParameter("u_emission_color", std.Emission);
                sm.SetShaderParameter("u_emission_energy", std.EmissionEnergyMultiplier);
                sm.SetMeta("orig_emission_enabled", true);
                sm.SetMeta("orig_emission_color", std.Emission);
                sm.SetMeta("orig_emission_energy", (double)std.EmissionEnergyMultiplier);
            }

            sm.SetShaderParameter("u_alpha_scissor_threshold", std.AlphaScissorThreshold);
            if (std.NextPass is Material nextPass)
                sm.NextPass = nextPass;
        }

        return sm;
    }

    private static Shader GetOrCreateSharedShader(ShaderVariantKey key)
    {
        if (SharedShaders.TryGetValue(key, out var existing) && GodotObject.IsInstanceValid(existing))
            return existing;

        var shader = new Shader
        {
            Code = ObjectDeformationShaderGenerator.BuildDeformationShaderCode(
                cullDisabled: key.CullDisabled,
                alphaScissor: key.AlphaScissor,
                alphaBlend: key.AlphaBlend)
        };
        SharedShaders[key] = shader;
        return shader;
    }

    private static Vector4 ChannelMask(BaseMaterial3D.TextureChannel ch) => ch switch
    {
        BaseMaterial3D.TextureChannel.Red => new Vector4(1, 0, 0, 0),
        BaseMaterial3D.TextureChannel.Green => new Vector4(0, 1, 0, 0),
        BaseMaterial3D.TextureChannel.Blue => new Vector4(0, 0, 1, 0),
        BaseMaterial3D.TextureChannel.Alpha => new Vector4(0, 0, 0, 1),
        _ => new Vector4(0.333f, 0.333f, 0.333f, 0)
    };

    private static void CollectMeshesRecursive(Node node, List<MeshInstance3D> output)
    {
        if (node is MeshInstance3D mi)
            output.Add(mi);
        foreach (var child in node.GetChildren())
            CollectMeshesRecursive(child, output);
    }

    private static Transform3D ComputeRelativeTransform(Node3D ancestor, Node3D descendant)
    {
        var chain = new Stack<Node3D>();
        Node? cursor = descendant;
        while (cursor is Node3D n3d && cursor != ancestor)
        {
            chain.Push(n3d);
            cursor = cursor.GetParent();
        }

        var accum = Transform3D.Identity;
        while (chain.Count > 0)
            accum *= chain.Pop().Transform;
        return accum;
    }

    private static bool TryAffineInverse(Transform3D xform, out Transform3D inverse)
    {
        var det = xform.Basis.Determinant();
        if (!float.IsFinite(det) || MathF.Abs(det) < 1e-8f)
        {
            inverse = Transform3D.Identity;
            return false;
        }

        inverse = xform.AffineInverse();
        return true;
    }

    private sealed record DeformSurfaceSlot(
        MeshInstance3D MeshInstance,
        int SurfaceIndex,
        bool UsedMaterialOverride,
        Material? OriginalMaterial,
        ShaderMaterial ShaderMaterial,
        bool FollowsPropBaseColor);
}
