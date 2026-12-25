using System;
using System.Collections.Generic;
using System.IO;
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
public sealed class LookbookViewportController : IDisposable
{
    private readonly WorldEnvironment _worldEnvironment;
    private readonly Camera3D _camera;
    private readonly DirectionalLight3D _keyLight;
    private readonly DirectionalLight3D _fillLight;
    private readonly DirectionalLight3D _rimLight;
    private readonly GodotEnvironment _environment;
    private readonly Sky _sky;
    private readonly ProceduralSkyMaterial _skyMaterial;
    private readonly PanoramaSkyMaterial _panoramaSkyMaterial;
    private readonly StandardMaterial3D _floorMaterial;
    private readonly CameraAttributesPractical _cameraAttributes;
    private readonly bool _isHeadlessDisplay;

    private string? _cachedSkyboxPath;
    private DateTime _cachedSkyboxWriteUtc;
    private ImageTexture? _cachedSkyboxTexture;
    private string? _lastFailedSkyboxPath;

    private readonly Dictionary<string, ActorMaterialRig> _actorMaterials = new(StringComparer.Ordinal);

    public LookbookViewportController(
        Node sceneViewport,
        WorldEnvironment worldEnvironment,
        Camera3D camera,
        DirectionalLight3D keyLight,
        MeshInstance3D referenceFloor)
    {
        ArgumentNullException.ThrowIfNull(sceneViewport);
        _worldEnvironment = worldEnvironment ?? throw new ArgumentNullException(nameof(worldEnvironment));
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        _keyLight = keyLight ?? throw new ArgumentNullException(nameof(keyLight));
        ArgumentNullException.ThrowIfNull(referenceFloor);

        _isHeadlessDisplay = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        _skyMaterial = new ProceduralSkyMaterial();
        _panoramaSkyMaterial = new PanoramaSkyMaterial { Filter = true };
        _sky = new Sky { SkyMaterial = _skyMaterial };
        _environment = new GodotEnvironment
        {
            BackgroundMode = GodotEnvironment.BGMode.Sky,
            Sky = _sky,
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

    public event Action<string>? SkyboxLoadWarning;

    public void Apply(
        EvaluatedEnvironmentState state,
        EvaluatedCameraState cameraState,
        IEnumerable<(CharacterTrack Track, IReadOnlyList<MeshInstance3D> Meshes, bool HasAuthoredTexturedMaterials)> actors)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(cameraState);
        ArgumentNullException.ThrowIfNull(actors);

        // 1. Sky & Environment (Custom .hdr/.exr Panorama Skybox or Procedural Lookbook Sky)
        var customSkyboxTex = TryLoadCustomSkyboxTexture(state.CustomSkyboxPath);
        if (customSkyboxTex is not null)
        {
            _panoramaSkyMaterial.Panorama = customSkyboxTex;
            _panoramaSkyMaterial.EnergyMultiplier = MathF.Max(0f, state.CustomSkyboxEnergy);
            if (_sky.SkyMaterial != _panoramaSkyMaterial)
                _sky.SkyMaterial = _panoramaSkyMaterial;
            _environment.SkyRotation = new Vector3(0f, Mathf.DegToRad(state.CustomSkyboxRotationDegrees), 0f);
            _environment.BackgroundEnergyMultiplier = 1.0f;
            _environment.AmbientLightEnergy = state.AmbientEnergy * MathF.Max(0.05f, state.CustomSkyboxEnergy);
        }
        else
        {
            if (_sky.SkyMaterial != _skyMaterial)
                _sky.SkyMaterial = _skyMaterial;
            _environment.SkyRotation = Vector3.Zero;
            _environment.BackgroundEnergyMultiplier = 1.0f;
            _skyMaterial.SkyTopColor = ToColor(state.SkyTopColor);
            _skyMaterial.SkyHorizonColor = ToColor(state.SkyHorizonColor);
            _skyMaterial.GroundBottomColor = ToColor(state.GroundColor);
            _skyMaterial.GroundHorizonColor = ToColor(SceneColor.Lerp(state.GroundColor, state.SkyHorizonColor, 0.35f));
            _environment.AmbientLightEnergy = state.AmbientEnergy;
        }
        _environment.TonemapMode = state.ActiveTier == RenderTier.Stylized
            ? GodotEnvironment.ToneMapper.Linear
            : GodotEnvironment.ToneMapper.Filmic;
        _environment.TonemapExposure = state.Exposure;
        _environment.AdjustmentSaturation = state.Saturation;
        _environment.AdjustmentContrast = state.Contrast;

        if (!_isHeadlessDisplay)
        {
            _environment.GlowEnabled = state.GlowIntensity > 0.005f;
            _environment.GlowIntensity = state.GlowIntensity;
            _environment.GlowHdrThreshold = MathF.Max(0f, state.BloomThreshold);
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

        // 4. Camera Depth-of-Field (honors Post-FX DOF override curve or active PBR camera shot DOF)
        var shotDofActive = cameraState.IsTrackEnabled &&
                            cameraState.HasActiveShot &&
                            cameraState.DepthOfFieldEnabled &&
                            state.ActiveTier == RenderTier.RealTimePbr;
        var enableDof = !_isHeadlessDisplay &&
                        (state.DofEnabledOverride ?? shotDofActive);
        _cameraAttributes.DofBlurFarEnabled = enableDof;
        _cameraAttributes.DofBlurNearEnabled = false;
        if (enableDof)
        {
            var focusDist = state.DofFocusDistanceOverride ?? cameraState.FocusDistance;
            _cameraAttributes.DofBlurFarDistance = MathF.Max(0.35f, focusDist + 0.55f);
            _cameraAttributes.DofBlurFarTransition = MathF.Max(0.4f, MathF.Min(state.DofTransitionMeters, focusDist * 0.9f + 0.8f));
            _cameraAttributes.DofBlurAmount = Math.Clamp(state.DofBlurAmount, 0.001f, 0.5f);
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

    private ImageTexture? TryLoadCustomSkyboxTexture(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            _lastFailedSkyboxPath = null;
            return null;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(rawPath);
        }
        catch (Exception)
        {
            return null;
        }

        if (!File.Exists(fullPath))
        {
            if (!string.Equals(_lastFailedSkyboxPath, fullPath, StringComparison.OrdinalIgnoreCase))
            {
                _lastFailedSkyboxPath = fullPath;
                SkyboxLoadWarning?.Invoke($"Custom skybox file not found: '{fullPath}'.");
            }

            return null;
        }

        var writeUtc = File.GetLastWriteTimeUtc(fullPath);
        if (_cachedSkyboxTexture is not null &&
            string.Equals(_cachedSkyboxPath, fullPath, StringComparison.OrdinalIgnoreCase) &&
            _cachedSkyboxWriteUtc == writeUtc)
        {
            return _cachedSkyboxTexture;
        }

        try
        {
            using var img = Image.LoadFromFile(fullPath);
            if (img is null || img.IsEmpty())
            {
                if (!string.Equals(_lastFailedSkyboxPath, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    _lastFailedSkyboxPath = fullPath;
                    SkyboxLoadWarning?.Invoke($"Failed to decode custom skybox image '{Path.GetFileName(fullPath)}'.");
                }

                return null;
            }

            _cachedSkyboxTexture = ImageTexture.CreateFromImage(img);
            _cachedSkyboxPath = fullPath;
            _cachedSkyboxWriteUtc = writeUtc;
            _lastFailedSkyboxPath = null;
            return _cachedSkyboxTexture;
        }
        catch (Exception ex)
        {
            if (!string.Equals(_lastFailedSkyboxPath, fullPath, StringComparison.OrdinalIgnoreCase))
            {
                _lastFailedSkyboxPath = fullPath;
                SkyboxLoadWarning?.Invoke($"Error loading custom skybox '{Path.GetFileName(fullPath)}': {ex.Message}");
            }

            return null;
        }
    }

    private sealed record ActorMaterialRig(
        StandardMaterial3D BodyMaterial,
        StandardMaterial3D OutlineMaterial);

    public void Dispose()
    {
        if (GodotObject.IsInstanceValid(_worldEnvironment))
            _worldEnvironment.Environment = null;
        if (GodotObject.IsInstanceValid(_camera))
            _camera.Attributes = null;

        _environment.Sky = null;
        _sky.SkyMaterial = null;
        _panoramaSkyMaterial.Panorama = null;

        _cachedSkyboxTexture?.Dispose();
        _cachedSkyboxTexture = null;

        foreach (var rig in _actorMaterials.Values)
        {
            rig.BodyMaterial.Dispose();
            rig.OutlineMaterial.Dispose();
        }
        _actorMaterials.Clear();

        _cameraAttributes.Dispose();
        _floorMaterial.Dispose();
        _panoramaSkyMaterial.Dispose();
        _skyMaterial.Dispose();
        _sky.Dispose();
        _environment.Dispose();
    }
}
