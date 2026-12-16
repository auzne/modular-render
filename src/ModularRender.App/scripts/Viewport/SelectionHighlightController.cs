using System;
using Godot;
using ModularRender.App.UI;
using ModularRender.Core.Interactions;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Renders an editor-only 3D selection highlight (ground ring, corner ticks, subtle silhouette halo,
/// and overhead marker) around the currently selected character or prop when selected from the
/// Timeline, Inspector, or Viewport. Automatically hidden during video/image export.
/// </summary>
public sealed class SelectionHighlightController
{
    private readonly Node3D _root;
    private readonly MeshInstance3D _ringMesh;
    private readonly MeshInstance3D _haloMesh;
    private readonly MeshInstance3D _beaconMesh;
    private readonly Node3D _ticksRoot;
    private readonly StandardMaterial3D _primaryMat;
    private readonly StandardMaterial3D _haloMat;

    private static readonly Color CharacterAccent = new(0.22f, 0.88f, 1.00f, 0.94f);
    private static readonly Color CharacterHalo = new(0.18f, 0.78f, 0.98f, 0.14f);
    private static readonly Color PropAccent = new(1.00f, 0.74f, 0.20f, 0.94f);
    private static readonly Color PropHalo = new(1.00f, 0.68f, 0.16f, 0.14f);
    private static readonly Color SceneryAccent = new(0.26f, 0.92f, 0.62f, 0.92f);
    private static readonly Color SceneryHalo = new(0.22f, 0.85f, 0.56f, 0.12f);

    private readonly Func<string, Aabb?>? _getPropWorldBounds;
    private readonly Func<string, Aabb?>? _getSceneryWorldBounds;
    private SequencerSelection _selection;
    private bool _enabled = true;
    private TimelineEvaluationSample? _lastSample;
    private SceneProject? _lastProject;

    public SelectionHighlightController(
        Node sceneParent,
        Func<string, Aabb?>? getPropWorldBounds = null,
        Func<string, Aabb?>? getSceneryWorldBounds = null)
    {
        ArgumentNullException.ThrowIfNull(sceneParent);
        _getPropWorldBounds = getPropWorldBounds;
        _getSceneryWorldBounds = getSceneryWorldBounds;

        _root = new Node3D
        {
            Name = "SelectionHighlightContainer",
            Visible = false
        };
        sceneParent.AddChild(_root);

        _primaryMat = new StandardMaterial3D
        {
            AlbedoColor = CharacterAccent,
            EmissionEnabled = true,
            Emission = CharacterAccent,
            EmissionEnergyMultiplier = 1.35f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            NoDepthTest = false
        };

        _haloMat = new StandardMaterial3D
        {
            AlbedoColor = CharacterHalo,
            EmissionEnabled = true,
            Emission = CharacterAccent,
            EmissionEnergyMultiplier = 0.55f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };

        _ringMesh = new MeshInstance3D
        {
            Name = "SelectionRing",
            Mesh = new TorusMesh
            {
                InnerRadius = 0.92f,
                OuterRadius = 1.0f,
                Rings = 36,
                RingSegments = 12
            },
            Position = new Vector3(0f, 0.018f, 0f),
            MaterialOverride = _primaryMat
        };
        _root.AddChild(_ringMesh);

        _haloMesh = new MeshInstance3D
        {
            Name = "SelectionHalo",
            Mesh = new CylinderMesh
            {
                TopRadius = 0.96f,
                BottomRadius = 0.96f,
                Height = 1.0f,
                RadialSegments = 32,
                CapTop = false,
                CapBottom = false
            },
            MaterialOverride = _haloMat
        };
        _root.AddChild(_haloMesh);

        _ticksRoot = new Node3D { Name = "SelectionTicks" };
        for (var i = 0; i < 4; i++)
        {
            var angle = (i * Mathf.Pi * 0.5f) + (Mathf.Pi * 0.25f);
            var tick = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.025f, 0.22f) },
                Position = new Vector3(Mathf.Sin(angle) * 1.12f, 0.022f, Mathf.Cos(angle) * 1.12f),
                Rotation = new Vector3(0f, angle, 0f),
                MaterialOverride = _primaryMat
            };
            _ticksRoot.AddChild(tick);
        }
        _root.AddChild(_ticksRoot);

        _beaconMesh = new MeshInstance3D
        {
            Name = "SelectionBeacon",
            Mesh = new BoxMesh { Size = new Vector3(0.11f, 0.11f, 0.11f) },
            Rotation = new Vector3(Mathf.DegToRad(45f), 0f, Mathf.DegToRad(45f)),
            MaterialOverride = _primaryMat
        };
        _root.AddChild(_beaconMesh);
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (!_enabled)
                _root.Visible = false;
            else
                Update(_lastSample, _lastProject);
        }
    }

    public void SetSelection(SequencerSelection selection)
    {
        _selection = selection;
        Update(_lastSample, _lastProject);
    }

    public void Update(TimelineEvaluationSample? sample, SceneProject? project)
    {
        _lastSample = sample;
        _lastProject = project;

        if (!_enabled || project is null)
        {
            _root.Visible = false;
            return;
        }

        var effectiveSel = _selection;
        if (effectiveSel.Kind == SequencerSelectionKind.TransformCue && effectiveSel.TrackId is string cueOwnerId)
        {
            effectiveSel = effectiveSel.TargetKind switch
            {
                SceneTransformCueTargetKind.Character => new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cueOwnerId),
                SceneTransformCueTargetKind.Prop => new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: cueOwnerId),
                SceneTransformCueTargetKind.Scenery => new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: cueOwnerId),
                SceneTransformCueTargetKind.Light => new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: cueOwnerId),
                _ => default
            };
        }

        switch (effectiveSel.Kind)
        {
            case SequencerSelectionKind.CharacterTrack or SequencerSelectionKind.CharacterLayer
                when effectiveSel.TrackId is string charTrackId:
            {
                SceneTransform wt;
                var visible = true;
                if (sample is not null && sample.CharactersByTrackId.TryGetValue(charTrackId, out var evalState))
                {
                    wt = evalState.WorldTransform;
                    visible = evalState.IsVisible;
                }
                else if (project.TryGetCharacterTrack(charTrackId) is CharacterTrack ct)
                {
                    wt = ct.InitialTransform;
                    visible = ct.Visible;
                }
                else
                {
                    _root.Visible = false;
                    return;
                }

                if (!visible)
                {
                    _root.Visible = false;
                    return;
                }

                var scale = float.IsFinite(wt.Scale) && wt.Scale > 0f ? wt.Scale : 1f;
                ApplyHighlight(
                    position: new Vector3(wt.Position.X, wt.Position.Y, wt.Position.Z),
                    yawDegrees: wt.YawDegrees,
                    radius: 0.52f * scale,
                    height: 1.72f * scale,
                    accent: CharacterAccent,
                    halo: CharacterHalo);
                return;
            }

            case SequencerSelectionKind.SceneProp when effectiveSel.ItemId is string propId:
            {
                if (project.TryGetProp(propId) is not SceneProp prop || !prop.Visible)
                {
                    _root.Visible = false;
                    return;
                }

                var evalPropTransform = sample is not null && sample.PropTransformsById.TryGetValue(propId, out var pt)
                    ? pt
                    : prop.Transform;
                var pos = new Vector3(evalPropTransform.Position.X, evalPropTransform.Position.Y, evalPropTransform.Position.Z);
                var scale = float.IsFinite(evalPropTransform.Scale) && evalPropTransform.Scale > 0f ? evalPropTransform.Scale : 1f;
                float radius;
                float height;
                if (prop.Kind == ScenePropKind.CustomMesh &&
                    _getPropWorldBounds?.Invoke(propId) is Aabb propBounds &&
                    propBounds.Size.LengthSquared() > 1e-5f)
                {
                    var cx = propBounds.Position.X + (propBounds.Size.X * 0.5f);
                    var cz = propBounds.Position.Z + (propBounds.Size.Z * 0.5f);
                    var rawRadius = MathF.Sqrt((propBounds.Size.X * propBounds.Size.X) + (propBounds.Size.Z * propBounds.Size.Z)) * 0.52f;
                    if (rawRadius <= 25f)
                    {
                        pos = new Vector3(cx, propBounds.Position.Y, cz);
                        radius = Math.Clamp(rawRadius, 0.35f, 8.0f);
                        height = Math.Clamp(propBounds.Size.Y, 0.35f, 8.0f);
                    }
                    else
                    {
                        radius = 2.0f;
                        height = 1.6f;
                    }
                }
                else
                {
                    var (baseRadius, baseHeight) = prop.Kind switch
                    {
                        ScenePropKind.Chair => (0.48f, 0.96f),
                        ScenePropKind.Stool => (0.40f, 0.78f),
                        ScenePropKind.Table => (0.82f, 0.85f),
                        ScenePropKind.Door => (0.72f, 2.20f),
                        ScenePropKind.Couch => (1.12f, 0.95f),
                        ScenePropKind.Bed => (1.35f, 1.05f),
                        ScenePropKind.Cushion => (0.58f, 0.36f),
                        _ => (0.60f, 0.85f)
                    };
                    radius = baseRadius * scale;
                    height = baseHeight * scale;
                }

                ApplyHighlight(
                    position: pos,
                    yawDegrees: evalPropTransform.YawDegrees,
                    radius: radius,
                    height: height,
                    accent: PropAccent,
                    halo: PropHalo);
                return;
            }

            case SequencerSelectionKind.SceneScenery when effectiveSel.ItemId is string sceneryId:
            {
                if (project.TryGetScenery(sceneryId) is not SceneScenery scenery || !scenery.Visible)
                {
                    _root.Visible = false;
                    return;
                }

                var pos = new Vector3(scenery.Transform.Position.X, scenery.Transform.Position.Y, scenery.Transform.Position.Z);
                var scale = float.IsFinite(scenery.Transform.Scale) && scenery.Transform.Scale > 0f ? scenery.Transform.Scale : 1f;
                var radius = Math.Clamp(1.35f * scale, 0.65f, 6.0f);
                var height = 1.6f;
                if (_getSceneryWorldBounds?.Invoke(sceneryId) is Aabb sceneryBounds &&
                    sceneryBounds.Size.LengthSquared() > 1e-5f)
                {
                    var rawRadius = MathF.Sqrt((sceneryBounds.Size.X * sceneryBounds.Size.X) + (sceneryBounds.Size.Z * sceneryBounds.Size.Z)) * 0.52f;
                    if (rawRadius <= 25f)
                    {
                        pos = new Vector3(
                            sceneryBounds.Position.X + (sceneryBounds.Size.X * 0.5f),
                            sceneryBounds.Position.Y,
                            sceneryBounds.Position.Z + (sceneryBounds.Size.Z * 0.5f));
                        radius = Math.Clamp(rawRadius, 0.45f, 10.0f);
                        height = Math.Clamp(sceneryBounds.Size.Y, 0.45f, 8.0f);
                    }
                    else
                    {
                        // Enormous sky/weather domes stay anchored visibly around the scenery transform pivot.
                        radius = 2.4f;
                        height = 1.8f;
                    }
                }

                ApplyHighlight(
                    position: pos,
                    yawDegrees: scenery.Transform.YawDegrees,
                    radius: radius,
                    height: height,
                    accent: SceneryAccent,
                    halo: SceneryHalo);
                return;
            }

            case SequencerSelectionKind.SceneLight:
            case SequencerSelectionKind.SceneLightCue:
            {
                var lightId = effectiveSel.Kind == SequencerSelectionKind.SceneLightCue
                    ? effectiveSel.TrackId
                    : effectiveSel.ItemId;
                if (string.IsNullOrWhiteSpace(lightId) || project.TryGetLight(lightId) is not SceneLight light)
                {
                    _root.Visible = false;
                    return;
                }

                var evalLight = sample is not null && sample.LightsById.TryGetValue(lightId, out var ev)
                    ? ev
                    : SceneLightEvaluator.EvaluateAtTime(light, sample?.TimeSeconds ?? 0f);
                var pos = new Vector3(evalLight.WorldTransform.Position.X, MathF.Max(0f, evalLight.WorldTransform.Position.Y - 0.25f), evalLight.WorldTransform.Position.Z);
                var accent = new Color(
                    MathF.Max(0.45f, evalLight.Color.R),
                    MathF.Max(0.45f, evalLight.Color.G),
                    MathF.Max(0.45f, evalLight.Color.B),
                    0.95f);
                var halo = new Color(accent.R, accent.G, accent.B, 0.16f);
                ApplyHighlight(
                    position: pos,
                    yawDegrees: evalLight.WorldTransform.YawDegrees,
                    radius: 0.42f,
                    height: 0.55f,
                    accent: accent,
                    halo: halo);
                return;
            }

            default:
                _root.Visible = false;
                return;
        }
    }

    private void ApplyHighlight(
        Vector3 position,
        float yawDegrees,
        float radius,
        float height,
        Color accent,
        Color halo)
    {
        var r = MathF.Max(0.25f, radius);
        var h = MathF.Max(0.35f, height);

        _primaryMat.AlbedoColor = accent;
        _primaryMat.Emission = accent;
        _haloMat.AlbedoColor = halo;
        _haloMat.Emission = accent;

        var basis = Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(yawDegrees), 0f));
        _root.Transform = new Transform3D(basis, position);

        _ringMesh.Scale = new Vector3(r, 1f, r);
        _ticksRoot.Scale = new Vector3(r, 1f, r);

        var haloHeight = h * 0.24f;
        _haloMesh.Scale = new Vector3(r, haloHeight, r);
        _haloMesh.Position = new Vector3(0f, haloHeight * 0.5f + 0.02f, 0f);

        _beaconMesh.Position = new Vector3(0f, h + 0.24f, 0f);
        _root.Visible = true;
    }
}
