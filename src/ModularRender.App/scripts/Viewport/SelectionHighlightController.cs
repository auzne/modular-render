using System;
using System.Collections.Generic;
using Godot;
using ModularRender.App.UI;
using ModularRender.Core.Interactions;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Renders editor-only 3D selection highlights (ground ring, corner ticks, subtle silhouette halo,
/// and overhead marker) around one or more currently selected characters, props, sceneries, or lights
/// when selected from the Timeline, Inspector, or Viewport. Automatically hidden during video/image export.
/// </summary>
public sealed class SelectionHighlightController
{
    private sealed class HighlightRig
    {
        public Node3D Root { get; }
        public MeshInstance3D RingMesh { get; }
        public MeshInstance3D HaloMesh { get; }
        public MeshInstance3D BeaconMesh { get; }
        public Node3D TicksRoot { get; }
        public StandardMaterial3D PrimaryMat { get; }
        public StandardMaterial3D HaloMat { get; }

        public HighlightRig(Node parent, int index)
        {
            Root = new Node3D
            {
                Name = $"SelectionHighlightRig_{index}",
                Visible = false
            };
            parent.AddChild(Root);

            PrimaryMat = new StandardMaterial3D
            {
                AlbedoColor = CharacterAccent,
                EmissionEnabled = true,
                Emission = CharacterAccent,
                EmissionEnergyMultiplier = 1.35f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                NoDepthTest = false
            };

            HaloMat = new StandardMaterial3D
            {
                AlbedoColor = CharacterHalo,
                EmissionEnabled = true,
                Emission = CharacterAccent,
                EmissionEnergyMultiplier = 0.55f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };

            RingMesh = new MeshInstance3D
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
                MaterialOverride = PrimaryMat
            };
            Root.AddChild(RingMesh);

            HaloMesh = new MeshInstance3D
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
                MaterialOverride = HaloMat
            };
            Root.AddChild(HaloMesh);

            TicksRoot = new Node3D { Name = "SelectionTicks" };
            for (var i = 0; i < 4; i++)
            {
                var angle = (i * Mathf.Pi * 0.5f) + (Mathf.Pi * 0.25f);
                var tick = new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.025f, 0.22f) },
                    Position = new Vector3(Mathf.Sin(angle) * 1.12f, 0.022f, Mathf.Cos(angle) * 1.12f),
                    Rotation = new Vector3(0f, angle, 0f),
                    MaterialOverride = PrimaryMat
                };
                TicksRoot.AddChild(tick);
            }
            Root.AddChild(TicksRoot);

            BeaconMesh = new MeshInstance3D
            {
                Name = "SelectionBeacon",
                Mesh = new BoxMesh { Size = new Vector3(0.11f, 0.11f, 0.11f) },
                Rotation = new Vector3(Mathf.DegToRad(45f), 0f, Mathf.DegToRad(45f)),
                MaterialOverride = PrimaryMat
            };
            Root.AddChild(BeaconMesh);
        }

        public void Apply(
            Vector3 position,
            float yawDegrees,
            float radius,
            float height,
            Color accent,
            Color halo)
        {
            var r = MathF.Max(0.25f, radius);
            var h = MathF.Max(0.35f, height);

            PrimaryMat.AlbedoColor = accent;
            PrimaryMat.Emission = accent;
            HaloMat.AlbedoColor = halo;
            HaloMat.Emission = accent;

            var basis = Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(yawDegrees), 0f));
            Root.Transform = new Transform3D(basis, position);

            RingMesh.Scale = new Vector3(r, 1f, r);
            TicksRoot.Scale = new Vector3(r, 1f, r);

            var haloHeight = h * 0.24f;
            HaloMesh.Scale = new Vector3(r, haloHeight, r);
            HaloMesh.Position = new Vector3(0f, haloHeight * 0.5f + 0.02f, 0f);

            BeaconMesh.Position = new Vector3(0f, h + 0.24f, 0f);
            Root.Visible = true;
        }
    }

    private readonly Node3D _root;
    private readonly List<HighlightRig> _rigs = [];

    private static readonly Color CharacterAccent = new(0.22f, 0.88f, 1.00f, 0.94f);
    private static readonly Color CharacterHalo = new(0.18f, 0.78f, 0.98f, 0.14f);
    private static readonly Color PropAccent = new(1.00f, 0.74f, 0.20f, 0.94f);
    private static readonly Color PropHalo = new(1.00f, 0.68f, 0.16f, 0.14f);
    private static readonly Color SceneryAccent = new(0.26f, 0.92f, 0.62f, 0.92f);
    private static readonly Color SceneryHalo = new(0.22f, 0.85f, 0.56f, 0.12f);

    private readonly Func<string, Aabb?>? _getPropWorldBounds;
    private readonly Func<string, Aabb?>? _getSceneryWorldBounds;
    private SequencerSelection _selection;
    private IReadOnlyList<SceneObjectRef> _multiSelection = [];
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
        _rigs.Add(new HighlightRig(_root, 0));
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (!_enabled)
                HideAllRigs();
            else
                Update(_lastSample, _lastProject);
        }
    }

    public void SetSelection(SequencerSelection selection)
    {
        _selection = selection;
        _multiSelection = [];
        Update(_lastSample, _lastProject);
    }

    public void SetMultiSelection(SequencerSelection primarySelection, IReadOnlyList<SceneObjectRef> selectedObjects)
    {
        _selection = primarySelection;
        _multiSelection = selectedObjects ?? [];
        Update(_lastSample, _lastProject);
    }

    public void Update(TimelineEvaluationSample? sample, SceneProject? project)
    {
        _lastSample = sample;
        _lastProject = project;

        if (!_enabled || project is null)
        {
            HideAllRigs();
            return;
        }

        if (_multiSelection.Count >= 2)
        {
            var rigIndex = 0;
            foreach (var obj in _multiSelection)
            {
                var sel = obj.Kind switch
                {
                    SceneObjectKind.Character => new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: obj.ObjectId),
                    SceneObjectKind.Prop => new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: obj.ObjectId),
                    SceneObjectKind.Scenery => new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: obj.ObjectId),
                    SceneObjectKind.Light => new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: obj.ObjectId),
                    _ => default
                };

                var rig = GetOrCreateRig(rigIndex);
                if (TryApplySelectionToRig(rig, sel, sample, project))
                    rigIndex++;
            }

            for (var i = rigIndex; i < _rigs.Count; i++)
                _rigs[i].Root.Visible = false;

            _root.Visible = rigIndex > 0;
            return;
        }

        var primaryRig = GetOrCreateRig(0);
        var visible = TryApplySelectionToRig(primaryRig, _selection, sample, project);
        if (!visible)
            primaryRig.Root.Visible = false;

        for (var i = 1; i < _rigs.Count; i++)
            _rigs[i].Root.Visible = false;

        _root.Visible = visible;
    }

    private HighlightRig GetOrCreateRig(int index)
    {
        while (_rigs.Count <= index)
            _rigs.Add(new HighlightRig(_root, _rigs.Count));
        return _rigs[index];
    }

    private void HideAllRigs()
    {
        _root.Visible = false;
        foreach (var rig in _rigs)
            rig.Root.Visible = false;
    }

    private bool TryApplySelectionToRig(
        HighlightRig rig,
        SequencerSelection selection,
        TimelineEvaluationSample? sample,
        SceneProject project)
    {
        var effectiveSel = selection;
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
                    return false;
                }

                if (!visible)
                    return false;

                var scale = float.IsFinite(wt.Scale) && wt.Scale > 0f ? wt.Scale : 1f;
                rig.Apply(
                    position: new Vector3(wt.Position.X, wt.Position.Y, wt.Position.Z),
                    yawDegrees: wt.YawDegrees,
                    radius: 0.52f * scale,
                    height: 1.72f * scale,
                    accent: CharacterAccent,
                    halo: CharacterHalo);
                return true;
            }

            case SequencerSelectionKind.SceneProp when effectiveSel.ItemId is string propId:
            {
                if (project.TryGetProp(propId) is not SceneProp prop || !prop.Visible)
                    return false;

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

                rig.Apply(
                    position: pos,
                    yawDegrees: evalPropTransform.YawDegrees,
                    radius: radius,
                    height: height,
                    accent: PropAccent,
                    halo: PropHalo);
                return true;
            }

            case SequencerSelectionKind.SceneScenery when effectiveSel.ItemId is string sceneryId:
            {
                if (project.TryGetScenery(sceneryId) is not SceneScenery scenery || !scenery.Visible)
                    return false;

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
                        radius = 2.4f;
                        height = 1.8f;
                    }
                }

                rig.Apply(
                    position: pos,
                    yawDegrees: scenery.Transform.YawDegrees,
                    radius: radius,
                    height: height,
                    accent: SceneryAccent,
                    halo: SceneryHalo);
                return true;
            }

            case SequencerSelectionKind.SceneLight:
            case SequencerSelectionKind.SceneLightCue:
            {
                var lightId = effectiveSel.Kind == SequencerSelectionKind.SceneLightCue
                    ? effectiveSel.TrackId
                    : effectiveSel.ItemId;
                if (string.IsNullOrWhiteSpace(lightId) || project.TryGetLight(lightId) is not SceneLight light)
                    return false;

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
                rig.Apply(
                    position: pos,
                    yawDegrees: evalLight.WorldTransform.YawDegrees,
                    radius: 0.42f,
                    height: 0.55f,
                    accent: accent,
                    halo: halo);
                return true;
            }

            default:
                return false;
        }
    }
}
