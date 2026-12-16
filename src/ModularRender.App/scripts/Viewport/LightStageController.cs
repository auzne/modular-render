using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Manages placeable 3D studio lights (<see cref="SceneLight"/>: Point, Spot, and Area) and
/// editor-only 3D light gizmos inside the Godot 4 <see cref="SubViewport"/>.
/// Supports deterministic per-timestamp evaluation of color, energy, shadows, range, spot angle,
/// and <see cref="SceneTransformCue"/> world transforms, plus viewport picking and selection bounds.
/// </summary>
public sealed class LightStageController
{
    private readonly Node3D _lightsRoot;
    private readonly Dictionary<string, RuntimeLight> _lights = new(StringComparer.Ordinal);
    private readonly bool _isHeadlessDisplay;
    private bool _showLightGizmos = true;

    public LightStageController(Node sceneParent)
    {
        ArgumentNullException.ThrowIfNull(sceneParent);
        _isHeadlessDisplay = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
        _lightsRoot = new Node3D { Name = "SceneLightsContainer" };
        sceneParent.AddChild(_lightsRoot);
    }

    public bool ShowLightGizmos
    {
        get => _showLightGizmos;
        set
        {
            _showLightGizmos = value;
            foreach (var rl in _lights.Values)
                rl.GizmoRoot.Visible = value;
        }
    }

    public void SyncLights(SceneProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var desiredIds = new HashSet<string>(project.Lights.Select(l => l.LightId), StringComparer.Ordinal);
        var removedIds = _lights.Keys.Where(id => !desiredIds.Contains(id)).ToArray();

        foreach (var id in removedIds)
        {
            var rl = _lights[id];
            rl.RootNode.QueueFree();
            _lights.Remove(id);
        }

        foreach (var light in project.Lights)
        {
            var needsRespawn = !_lights.TryGetValue(light.LightId, out var runtime) ||
                               runtime.Light.Kind != light.Kind;

            if (needsRespawn)
            {
                if (runtime is not null)
                    runtime.RootNode.QueueFree();

                runtime = SpawnRuntimeLight(light);
                _lightsRoot.AddChild(runtime.RootNode);
                _lights[light.LightId] = runtime;
            }

            runtime!.Light = light;
            ApplyEvaluatedState(runtime, SceneLightEvaluator.EvaluateAtTime(light, 0f));
        }
    }

    public void ApplyEvaluatedLights(TimelineEvaluationSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);

        foreach (var (lightId, rl) in _lights)
        {
            var state = sample.LightsById.TryGetValue(lightId, out var evaluated)
                ? evaluated
                : SceneLightEvaluator.EvaluateAtTime(rl.Light, sample.TimeSeconds);
            ApplyEvaluatedState(rl, state);
        }
    }

    public bool TryPickLight(Camera3D camera, Vector2 mousePos, out string lightId)
    {
        lightId = string.Empty;
        if (!_showLightGizmos || _lights.Count == 0)
            return false;

        var bestDist = 22f;
        var found = false;

        foreach (var (id, rl) in _lights)
        {
            var worldPos = rl.RootNode.GlobalPosition;
            if (camera.IsPositionBehind(worldPos))
                continue;

            var screenPos = camera.UnprojectPosition(worldPos);
            var dist = screenPos.DistanceTo(mousePos);
            if (dist < bestDist)
            {
                bestDist = dist;
                lightId = id;
                found = true;
            }
        }

        return found;
    }

    public bool TryGetWorldBounds(string lightId, out Aabb bounds)
    {
        bounds = default;
        if (!_lights.TryGetValue(lightId, out var rl))
            return false;

        var pos = rl.RootNode.GlobalPosition;
        var halfExtent = rl.Light.Kind == SceneLightKind.Area
            ? new Vector3(
                MathF.Max(0.35f, rl.Light.AreaWidth * 0.5f),
                MathF.Max(0.35f, rl.Light.AreaHeight * 0.5f),
                0.35f)
            : new Vector3(0.30f, 0.30f, 0.30f);

        bounds = new Aabb(pos - halfExtent, halfExtent * 2f);
        return true;
    }

    public bool TryGetLightWorldTransform(string lightId, out Transform3D transform)
    {
        transform = Transform3D.Identity;
        if (!_lights.TryGetValue(lightId, out var rl))
            return false;

        transform = rl.RootNode.GlobalTransform;
        return true;
    }

    private RuntimeLight SpawnRuntimeLight(SceneLight light)
    {
        var root = new Node3D { Name = $"CustomLight_{light.LightId}" };
        Light3D lightNode = light.Kind switch
        {
            SceneLightKind.Point => new OmniLight3D { Name = "OmniEmitter" },
            _ => new SpotLight3D { Name = light.Kind == SceneLightKind.Area ? "AreaEmitter" : "SpotEmitter" }
        };
        root.AddChild(lightNode);

        var gizmoRoot = new Node3D { Name = "LightGizmo", Visible = _showLightGizmos };
        root.AddChild(gizmoRoot);

        var gizmoMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(light.Color.R, light.Color.G, light.Color.B, 0.92f),
            EmissionEnabled = true,
            Emission = new Color(light.Color.R, light.Color.G, light.Color.B),
            EmissionEnergyMultiplier = 1.2f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };

        var bulb = new MeshInstance3D
        {
            Name = "BulbSphere",
            Mesh = new SphereMesh { Radius = 0.11f, Height = 0.22f, RadialSegments = 12, Rings = 6 },
            MaterialOverride = gizmoMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        gizmoRoot.AddChild(bulb);

        var wireMesh = new ImmediateMesh();
        var wireMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha
        };
        var wireInst = new MeshInstance3D
        {
            Name = "LightGizmoWire",
            Mesh = wireMesh,
            MaterialOverride = wireMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        gizmoRoot.AddChild(wireInst);

        return new RuntimeLight(light, root, lightNode, gizmoRoot, gizmoMat, wireMesh);
    }

    private void ApplyEvaluatedState(RuntimeLight rl, EvaluatedSceneLightState state)
    {
        var t = state.WorldTransform;
        var basis = Basis.FromEuler(
            new Vector3(Mathf.DegToRad(t.PitchDegrees), Mathf.DegToRad(t.YawDegrees), Mathf.DegToRad(t.RollDegrees)),
            EulerOrder.Yxz);
        rl.RootNode.Transform = new Transform3D(basis, new Vector3(t.Position.X, t.Position.Y, t.Position.Z));

        var godotColor = new Color(state.Color.R, state.Color.G, state.Color.B, 1f);
        rl.LightNode.Visible = state.Enabled;
        rl.LightNode.LightColor = godotColor;
        rl.LightNode.LightEnergy = MathF.Max(0f, state.Energy);
        rl.LightNode.ShadowEnabled = state.CastShadows && !_isHeadlessDisplay;

        switch (rl.LightNode)
        {
            case OmniLight3D omni:
                omni.OmniRange = state.Range;
                omni.OmniAttenuation = state.Attenuation;
                omni.LightSize = state.ShadowRadius;
                break;

            case SpotLight3D spot:
                spot.SpotRange = state.Range;
                spot.SpotAttenuation = state.Attenuation;
                if (state.Kind == SceneLightKind.Area)
                {
                    spot.SpotAngle = 76f;
                    spot.SpotAngleAttenuation = 0.75f;
                    spot.LightSize = MathF.Max(state.ShadowRadius, MathF.Max(state.AreaWidth, state.AreaHeight) * 0.5f);
                }
                else
                {
                    spot.SpotAngle = state.SpotAngleDegrees;
                    spot.SpotAngleAttenuation = state.SpotAttenuation;
                    spot.LightSize = state.ShadowRadius;
                }
                break;
        }

        // Update gizmo tint and wireframe (skip if hidden)
        rl.GizmoRoot.Visible = _showLightGizmos;
        var alpha = state.Enabled ? 0.92f : 0.30f;
        rl.GizmoMaterial.AlbedoColor = new Color(godotColor.R, godotColor.G, godotColor.B, alpha);
        rl.GizmoMaterial.Emission = godotColor;
        rl.GizmoMaterial.EmissionEnergyMultiplier = state.Enabled ? 1.2f : 0.25f;

        if (_showLightGizmos)
            RebuildGizmoWireframe(rl.GizmoWireMesh, state, new Color(godotColor.R, godotColor.G, godotColor.B, state.Enabled ? 0.85f : 0.28f));
    }

    private static void RebuildGizmoWireframe(ImmediateMesh mesh, EvaluatedSceneLightState state, Color color)
    {
        mesh.ClearSurfaces();
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);

        void AddLine(Vector3 a, Vector3 b)
        {
            mesh.SurfaceSetColor(color);
            mesh.SurfaceAddVertex(a);
            mesh.SurfaceSetColor(color);
            mesh.SurfaceAddVertex(b);
        }

        switch (state.Kind)
        {
            case SceneLightKind.Point:
            {
                const float r = 0.24f;
                AddLine(new Vector3(-r, 0f, 0f), new Vector3(r, 0f, 0f));
                AddLine(new Vector3(0f, -r, 0f), new Vector3(0f, r, 0f));
                AddLine(new Vector3(0f, 0f, -r), new Vector3(0f, 0f, r));
                break;
            }

            case SceneLightKind.Spot:
            {
                const float coneLen = 0.85f;
                var halfRad = Mathf.DegToRad(Math.Clamp(state.SpotAngleDegrees, 5f, 82f));
                var radius = MathF.Min(1.25f, coneLen * MathF.Tan(halfRad));
                const int segs = 16;
                for (var i = 0; i < segs; i++)
                {
                    var a0 = (i / (float)segs) * MathF.Tau;
                    var a1 = ((i + 1) / (float)segs) * MathF.Tau;
                    var p0 = new Vector3(MathF.Cos(a0) * radius, MathF.Sin(a0) * radius, -coneLen);
                    var p1 = new Vector3(MathF.Cos(a1) * radius, MathF.Sin(a1) * radius, -coneLen);
                    AddLine(p0, p1);
                    if (i % 4 == 0)
                        AddLine(Vector3.Zero, p0);
                }

                AddLine(Vector3.Zero, new Vector3(0f, 0f, -coneLen * 1.15f));
                break;
            }

            case SceneLightKind.Area:
            {
                var hw = Math.Clamp(state.AreaWidth * 0.5f, 0.05f, 6f);
                var hh = Math.Clamp(state.AreaHeight * 0.5f, 0.05f, 6f);
                var c0 = new Vector3(-hw, -hh, 0f);
                var c1 = new Vector3(hw, -hh, 0f);
                var c2 = new Vector3(hw, hh, 0f);
                var c3 = new Vector3(-hw, hh, 0f);
                AddLine(c0, c1);
                AddLine(c1, c2);
                AddLine(c2, c3);
                AddLine(c3, c0);
                AddLine(c0, c2);
                AddLine(c1, c3);
                // Aim normal arrow along -Z
                AddLine(Vector3.Zero, new Vector3(0f, 0f, -0.75f));
                AddLine(new Vector3(0f, 0f, -0.75f), new Vector3(0.08f, 0f, -0.60f));
                AddLine(new Vector3(0f, 0f, -0.75f), new Vector3(-0.08f, 0f, -0.60f));
                break;
            }
        }

        mesh.SurfaceEnd();
    }

    private sealed class RuntimeLight
    {
        public RuntimeLight(
            SceneLight light,
            Node3D rootNode,
            Light3D lightNode,
            Node3D gizmoRoot,
            StandardMaterial3D gizmoMaterial,
            ImmediateMesh gizmoWireMesh)
        {
            Light = light;
            RootNode = rootNode;
            LightNode = lightNode;
            GizmoRoot = gizmoRoot;
            GizmoMaterial = gizmoMaterial;
            GizmoWireMesh = gizmoWireMesh;
        }

        public SceneLight Light { get; set; }
        public Node3D RootNode { get; }
        public Light3D LightNode { get; }
        public Node3D GizmoRoot { get; }
        public StandardMaterial3D GizmoMaterial { get; }
        public ImmediateMesh GizmoWireMesh { get; }
    }
}
