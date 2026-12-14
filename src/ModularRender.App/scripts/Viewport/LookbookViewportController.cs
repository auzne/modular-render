using System;
using System.Collections.Generic;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Timeline;
using GodotEnvironment = Godot.Environment;

namespace ModularRender.App.Viewport;

/// <summary>
/// Applies evaluated <see cref="EvaluatedEnvironmentState"/> ("Lookbook" Studio Presets) and camera DOF
/// live at runtime inside the Godot 4 3D viewport, switching seamlessly between Lightweight/Stylized
/// (Toon cel + inverted-hull ink outlines, Clay Mannequin) and Real-Time PBR modes with zero allocations per frame.
/// </summary>
public sealed class LookbookViewportController
{
    private readonly Camera3D _camera;
    private readonly DirectionalLight3D _keyLight;
    private readonly DirectionalLight3D _fillLight;
    private readonly DirectionalLight3D _rimLight;
    private readonly GodotEnvironment _environment;
    private readonly ProceduralSkyMaterial _skyMaterial;
    private readonly StandardMaterial3D _floorMaterial;
    private readonly CameraAttributesPractical _cameraAttributes;
    private readonly bool _isHeadlessDisplay;

    private readonly Dictionary<string, ActorMaterialRig> _actorMaterials = new(StringComparer.Ordinal);

    public LookbookViewportController(
        Node sceneViewport,
        WorldEnvironment worldEnvironment,
        Camera3D camera,
        DirectionalLight3D keyLight,
        MeshInstance3D referenceFloor)
    {
        ArgumentNullException.ThrowIfNull(sceneViewport);
        ArgumentNullException.ThrowIfNull(worldEnvironment);
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        _keyLight = keyLight ?? throw new ArgumentNullException(nameof(keyLight));
        ArgumentNullException.ThrowIfNull(referenceFloor);

        _isHeadlessDisplay = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        _skyMaterial = new ProceduralSkyMaterial();
        var sky = new Sky { SkyMaterial = _skyMaterial };
        _environment = new GodotEnvironment
        {
            BackgroundMode = GodotEnvironment.BGMode.Sky,
            Sky = sky,
            AmbientLightSource = GodotEnvironment.AmbientSource.Sky,
            ReflectedLightSource = GodotEnvironment.ReflectionSource.Sky,
            AdjustmentEnabled = true
        };
        worldEnvironment.Environment = _environment;

        _fillLight = new DirectionalLight3D
        {
            Name = "LookbookFillLight",
            ShadowEnabled = false
        };
        sceneViewport.AddChild(_fillLight);

        _rimLight = new DirectionalLight3D
        {
            Name = "LookbookRimLight",
            ShadowEnabled = false
        };
        sceneViewport.AddChild(_rimLight);

        _floorMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.22f, 0.24f, 0.27f),
            Roughness = 0.72f
        };
        referenceFloor.MaterialOverride = _floorMaterial;

        _cameraAttributes = new CameraAttributesPractical();
        _camera.Attributes = _cameraAttributes;
    }

    public DirectionalLight3D KeyLight => _keyLight;
    public DirectionalLight3D FillLight => _fillLight;
    public DirectionalLight3D RimLight => _rimLight;

    public void Apply(
        EvaluatedEnvironmentState state,
        EvaluatedCameraState cameraState,
        IEnumerable<(CharacterTrack Track, IReadOnlyList<MeshInstance3D> Meshes, bool HasAuthoredTexturedMaterials)> actors)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(cameraState);
        ArgumentNullException.ThrowIfNull(actors);

        // 1. Sky & Environment
        _skyMaterial.SkyTopColor = ToColor(state.SkyTopColor);
        _skyMaterial.SkyHorizonColor = ToColor(state.SkyHorizonColor);
        _skyMaterial.GroundBottomColor = ToColor(state.GroundColor);
        _skyMaterial.GroundHorizonColor = ToColor(SceneColor.Lerp(state.GroundColor, state.SkyHorizonColor, 0.35f));

        _environment.AmbientLightEnergy = state.AmbientEnergy;
        _environment.TonemapMode = state.ActiveTier == RenderTier.Stylized
            ? GodotEnvironment.ToneMapper.Linear
            : GodotEnvironment.ToneMapper.Filmic;
        _environment.TonemapExposure = state.Exposure;
        _environment.AdjustmentSaturation = state.Saturation;
        _environment.AdjustmentContrast = state.Contrast;

        if (!_isHeadlessDisplay)
        {
            _environment.GlowEnabled = state.GlowIntensity > 0.01f;
            _environment.GlowIntensity = state.GlowIntensity;
            _environment.SsaoEnabled = state.AmbientOcclusionEnabled && state.ActiveTier == RenderTier.RealTimePbr;
        }

        // 2. Studio 3-Point Directional Lights
        OrientDirectionalLight(_keyLight, state.SunElevationDegrees, state.SunAzimuthDegrees);
        _keyLight.LightColor = ToColor(state.KeyLightColor);
        _keyLight.LightEnergy = state.KeyLightEnergy;
        _keyLight.ShadowEnabled = state.ShadowsEnabled && !_isHeadlessDisplay;

        OrientDirectionalLight(_fillLight, 26f, state.SunAzimuthDegrees + 128f);
        _fillLight.LightColor = ToColor(state.FillLightColor);
        _fillLight.LightEnergy = state.FillLightEnergy;

        OrientDirectionalLight(_rimLight, 22f, state.SunAzimuthDegrees + 195f);
        _rimLight.LightColor = ToColor(state.RimLightColor);
        _rimLight.LightEnergy = state.RimLightEnergy;

        // 3. Studio Floor Material
        _floorMaterial.AlbedoColor = ToColor(state.FloorColor);
        _floorMaterial.Roughness = state.FloorRoughness;
        _floorMaterial.Metallic = state.FloorMetallic;
        _floorMaterial.DiffuseMode = state.UseToonShading
            ? BaseMaterial3D.DiffuseModeEnum.Toon
            : BaseMaterial3D.DiffuseModeEnum.Burley;
        _floorMaterial.SpecularMode = state.UseToonShading
            ? BaseMaterial3D.SpecularModeEnum.Disabled
            : BaseMaterial3D.SpecularModeEnum.SchlickGgx;

        // 4. Camera Depth-of-Field (active on PBR tier when shot enables DOF)
        var enableDof = !_isHeadlessDisplay &&
                        cameraState.IsTrackEnabled &&
                        cameraState.HasActiveShot &&
                        cameraState.DepthOfFieldEnabled &&
                        state.ActiveTier == RenderTier.RealTimePbr;
        _cameraAttributes.DofBlurFarEnabled = enableDof;
        _cameraAttributes.DofBlurNearEnabled = false;
        if (enableDof)
        {
            _cameraAttributes.DofBlurFarDistance = MathF.Max(0.4f, cameraState.FocusDistance + 0.55f);
            _cameraAttributes.DofBlurFarTransition = MathF.Max(0.8f, cameraState.FocusDistance * 0.75f);
            _cameraAttributes.DofBlurAmount = 0.06f;
        }

        // 5. Character Meshes (Stylized Toon + Ink Outlines / Clay vs. Real-Time PBR)
        foreach (var (track, meshes, hasAuthoredTexturedMaterials) in actors)
        {
            var forceClayOverride = state.ActivePreset == LookbookPresetId.ClayMannequin;
            if (hasAuthoredTexturedMaterials && !forceClayOverride)
            {
                // Preserve textured / VRM MToon surface materials while syncing shading mode cleanly.
                for (var i = 0; i < meshes.Count; i++)
                {
                    if (meshes[i].MaterialOverride is not null)
                        meshes[i].MaterialOverride = null;

                    if (meshes[i].Mesh is Mesh mesh)
                    {
                        var surfaceCount = mesh.GetSurfaceCount();
                        for (var s = 0; s < surfaceCount; s++)
                        {
                            var activeMat = meshes[i].GetActiveMaterial(s);
                            if (activeMat is ShaderMaterial sm && SoftTissueFallbackController.IsSoftTissueShaderMaterial(sm))
                            {
                                SoftTissueFallbackController.SyncLookbookToSoftTissueMaterial(
                                    sm,
                                    state,
                                    track.TintColor,
                                    hasAuthoredTexturedMaterials);
                            }
                            else if (activeMat is StandardMaterial3D stdMat)
                            {
                                stdMat.DiffuseMode = state.UseToonShading
                                    ? BaseMaterial3D.DiffuseModeEnum.Toon
                                    : BaseMaterial3D.DiffuseModeEnum.Burley;
                                stdMat.SpecularMode = state.UseToonShading
                                    ? BaseMaterial3D.SpecularModeEnum.Toon
                                    : BaseMaterial3D.SpecularModeEnum.SchlickGgx;
                            }
                        }
                    }
                }

                continue;
            }

            var rigMats = GetOrCreateActorMaterials(track.TrackId);
            UpdateActorMaterial(rigMats, state, track.TintColor);

            for (var i = 0; i < meshes.Count; i++)
            {
                var meshInst = meshes[i];
                var hasSpecialSurfaceOverride = false;
                if (meshInst.Mesh is Mesh m)
                {
                    var sc = m.GetSurfaceCount();
                    for (var s = 0; s < sc; s++)
                    {
                        var surfMat = meshInst.GetSurfaceOverrideMaterial(s);
                        if (LoadedCharacterRig.IsHiddenSurfaceMaterial(surfMat) ||
                            CustomShaderStageController.IsCustomShaderMaterial(surfMat))
                        {
                            hasSpecialSurfaceOverride = true;
                        }
                        else if (surfMat is ShaderMaterial sm && SoftTissueFallbackController.IsSoftTissueShaderMaterial(sm))
                        {
                            hasSpecialSurfaceOverride = true;
                            SoftTissueFallbackController.SyncLookbookToSoftTissueMaterial(
                                sm,
                                state,
                                track.TintColor,
                                hasAuthoredTexturedMaterials);
                        }
                    }
                }

                if (hasSpecialSurfaceOverride)
                {
                    // Avoid whole-mesh MaterialOverride overriding hidden or soft-tissue shader surfaces.
                    if (meshInst.MaterialOverride is not null)
                        meshInst.MaterialOverride = null;
                }
                else if (meshInst.MaterialOverride != rigMats.BodyMaterial)
                {
                    meshInst.MaterialOverride = rigMats.BodyMaterial;
                }
            }
        }
    }

    private ActorMaterialRig GetOrCreateActorMaterials(string trackId)
    {
        if (_actorMaterials.TryGetValue(trackId, out var existing))
            return existing;

        var outline = new StandardMaterial3D
        {
            CullMode = BaseMaterial3D.CullModeEnum.Front,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Grow = true,
            GrowAmount = 0.014f,
            AlbedoColor = new Color(0.07f, 0.08f, 0.11f)
        };

        var body = new StandardMaterial3D();
        var created = new ActorMaterialRig(body, outline);
        _actorMaterials[trackId] = created;
        return created;
    }

    private static void UpdateActorMaterial(
        ActorMaterialRig mats,
        EvaluatedEnvironmentState state,
        SceneColor? actorTint)
    {
        var baseColor = state.CharacterBaseColor;
        if (actorTint is SceneColor tint)
        {
            // Clay Mannequin keeps cohesive sculpt clay tone with a subtle 20% actor identification tint;
            // Anime Cel & PBR modes apply a stronger 65% character costume tint.
            var tintWeight = state.ActivePreset == LookbookPresetId.ClayMannequin ? 0.20f : 0.65f;
            baseColor = SceneColor.Lerp(baseColor, tint, tintWeight);
        }

        var body = mats.BodyMaterial;
        body.AlbedoColor = ToColor(baseColor);
        body.Roughness = state.CharacterRoughness;
        body.Metallic = state.CharacterMetallic;

        if (state.UseToonShading)
        {
            body.DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Toon;
            var isClay = state.OutlineThickness <= 0.0005f;
            body.SpecularMode = isClay
                ? BaseMaterial3D.SpecularModeEnum.Disabled
                : BaseMaterial3D.SpecularModeEnum.Toon;
            body.RimEnabled = !isClay;
            body.Rim = 0.32f;
            body.RimTint = 0.35f;

            if (!isClay)
            {
                mats.OutlineMaterial.AlbedoColor = ToColor(state.OutlineColor);
                mats.OutlineMaterial.GrowAmount = state.OutlineThickness;
                body.NextPass = mats.OutlineMaterial;
            }
            else
            {
                body.NextPass = null;
            }
        }
        else
        {
            body.DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Burley;
            body.SpecularMode = BaseMaterial3D.SpecularModeEnum.SchlickGgx;
            body.RimEnabled = true;
            body.Rim = 0.18f;
            body.RimTint = 0.5f;
            body.NextPass = null;
        }
    }

    private static void OrientDirectionalLight(DirectionalLight3D light, float elevationDegrees, float azimuthDegrees)
    {
        var elevRad = Mathf.DegToRad(Mathf.Clamp(elevationDegrees, 3f, 88f));
        var azimRad = Mathf.DegToRad(azimuthDegrees);

        // Direction FROM origin TOWARD the sun, then LookAtFromPosition points -Z toward origin.
        var cosElev = Mathf.Cos(elevRad);
        var fromPos = new Vector3(
            Mathf.Sin(azimRad) * cosElev,
            Mathf.Sin(elevRad),
            Mathf.Cos(azimRad) * cosElev) * 6.0f;

        light.LookAtFromPosition(fromPos, Vector3.Zero, Vector3.Up);
    }

    private static Color ToColor(SceneColor c) => new(c.R, c.G, c.B, c.A);

    private sealed record ActorMaterialRig(
        StandardMaterial3D BodyMaterial,
        StandardMaterial3D OutlineMaterial);
}
