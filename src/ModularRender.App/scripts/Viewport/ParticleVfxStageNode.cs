using System;
using System.Collections.Generic;
using Godot;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Godot 4 <see cref="MultiMeshInstance3D"/> runtime controller for deterministic
/// <see cref="ParticleEmitterSettings"/> VFX props (Step 6.11).
/// Evaluates analytically via <see cref="ParticleVfxEvaluator"/> with zero per-frame allocations
/// and renders identically during interactive scrubbing, real-time playback, and offline export.
/// </summary>
public sealed class ParticleVfxStageNode
{
    private static readonly Shader?[] ShaderCache = new Shader?[4];

    private readonly MultiMeshInstance3D _multiMeshInstance;
    private readonly MultiMesh _multiMesh;
    private readonly List<EvaluatedParticle> _evalBuffer = [];
    private ShaderMaterial _material;
    private ParticleRenderShape _builtRenderShape;
    private bool _builtAdditive;

    public ParticleVfxStageNode(Node3D parent, ParticleEmitterSettings initialSettings)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(initialSettings);

        _builtRenderShape = initialSettings.RenderShape;
        _builtAdditive = initialSettings.AdditiveBlend;
        _material = CreateMaterial(_builtRenderShape, _builtAdditive, initialSettings.EmissionStrength);

        _multiMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            UseCustomData = true,
            Mesh = BuildUnitParticleMesh(_builtRenderShape, _material)
        };

        _multiMeshInstance = new MultiMeshInstance3D
        {
            Name = "ParticleVfxMultiMesh",
            Multimesh = _multiMesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };

        parent.AddChild(_multiMeshInstance);
    }

    public int LastActiveParticleCount { get; private set; }

    public void EvaluateAtTime(ParticleEmitterSettings settings, float timeSeconds, bool propVisible)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!GodotObject.IsInstanceValid(_multiMeshInstance))
            return;

        _multiMeshInstance.Visible = propVisible;
        if (!propVisible)
        {
            LastActiveParticleCount = 0;
            return;
        }

        if (_builtRenderShape != settings.RenderShape || _builtAdditive != settings.AdditiveBlend)
        {
            _builtRenderShape = settings.RenderShape;
            _builtAdditive = settings.AdditiveBlend;
            _material = CreateMaterial(_builtRenderShape, _builtAdditive, settings.EmissionStrength);
            _multiMesh.Mesh = BuildUnitParticleMesh(_builtRenderShape, _material);
        }

        _material.SetShaderParameter("shape_mode", (int)settings.RenderShape);
        _material.SetShaderParameter("emission_strength", Math.Clamp(settings.EmissionStrength, 0f, 20f));

        var activeCount = ParticleVfxEvaluator.Evaluate(settings, timeSeconds, _evalBuffer);
        LastActiveParticleCount = activeCount;

        var targetCapacity = Math.Clamp(settings.ParticleCount, ParticleEmitterSettings.MinParticleCount, ParticleEmitterSettings.MaxParticleCount);
        if (_multiMesh.InstanceCount != targetCapacity)
            _multiMesh.InstanceCount = targetCapacity;

        var visibleCount = Math.Min(activeCount, targetCapacity);
        _multiMesh.VisibleInstanceCount = visibleCount;

        var isStreak = settings.RenderShape == ParticleRenderShape.VelocityStreak;
        for (var i = 0; i < visibleCount; i++)
        {
            var p = _evalBuffer[i];
            var pos = new Vector3(p.LocalPosition.X, p.LocalPosition.Y, p.LocalPosition.Z);
            Basis basis;

            if (isStreak)
            {
                var vel = new Vector3(p.LocalVelocity.X, p.LocalVelocity.Y, p.LocalVelocity.Z);
                var up = vel.LengthSquared() > 1e-6f ? vel.Normalized() : Vector3.Up;
                var refAxis = MathF.Abs(up.Dot(Vector3.Forward)) < 0.92f ? Vector3.Forward : Vector3.Right;
                var right = refAxis.Cross(up).Normalized();
                var forward = up.Cross(right).Normalized();
                var width = MathF.Max(0.002f, p.Size);
                var length = MathF.Max(width, p.Size * p.StretchFactor);
                basis = new Basis(right * width, up * length, forward * width);
            }
            else
            {
                var s = MathF.Max(0.002f, p.Size);
                basis = Basis.FromScale(new Vector3(s, s, s));
            }

            _multiMesh.SetInstanceTransform(i, new Transform3D(basis, pos));
            _multiMesh.SetInstanceColor(i, new Color(p.Color.R, p.Color.G, p.Color.B, p.Color.A));
            _multiMesh.SetInstanceCustomData(i, new Color(p.RollRadians, p.NormalizedAge, 0f, 0f));
        }
    }

    /// <summary>
    /// Builds an editor-only wireframe bounding box &amp; origin diamond illustrating the emitter volume
    /// (automatically hidden during offline renders when <see cref="PropStageController.ShowAnchorGizmos"/> is disabled).
    /// </summary>
    public static void BuildEmitterVolumeGizmo(Node3D gizmoRoot, ParticleEmitterSettings settings, SceneColor accentColor)
    {
        var (min, max) = ParticleVfxEvaluator.ComputeEmitterLocalBounds(settings);
        var minV = new Vector3(min.X, min.Y, min.Z);
        var maxV = new Vector3(max.X, max.Y, max.Z);

        var c000 = new Vector3(minV.X, minV.Y, minV.Z);
        var c100 = new Vector3(maxV.X, minV.Y, minV.Z);
        var c101 = new Vector3(maxV.X, minV.Y, maxV.Z);
        var c001 = new Vector3(minV.X, minV.Y, maxV.Z);
        var c010 = new Vector3(minV.X, maxV.Y, minV.Z);
        var c110 = new Vector3(maxV.X, maxV.Y, minV.Z);
        var c111 = new Vector3(maxV.X, maxV.Y, maxV.Z);
        var c011 = new Vector3(minV.X, maxV.Y, maxV.Z);

        var mesh = new ImmediateMesh();
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);

        void AddEdge(Vector3 a, Vector3 b)
        {
            mesh.SurfaceAddVertex(a);
            mesh.SurfaceAddVertex(b);
        }

        // Bottom rectangle
        AddEdge(c000, c100);
        AddEdge(c100, c101);
        AddEdge(c101, c001);
        AddEdge(c001, c000);
        // Top rectangle
        AddEdge(c010, c110);
        AddEdge(c110, c111);
        AddEdge(c111, c011);
        AddEdge(c011, c010);
        // Vertical pillars
        AddEdge(c000, c010);
        AddEdge(c100, c110);
        AddEdge(c101, c111);
        AddEdge(c001, c011);

        // Small center origin cross for effortless picking/orientation
        var cx = (minV.X + maxV.X) * 0.5f;
        var cy = minV.Y + 0.08f;
        var cz = (minV.Z + maxV.Z) * 0.5f;
        const float r = 0.14f;
        AddEdge(new Vector3(cx - r, cy, cz), new Vector3(cx + r, cy, cz));
        AddEdge(new Vector3(cx, cy - r, cz), new Vector3(cx, cy + r, cz));
        AddEdge(new Vector3(cx, cy, cz - r), new Vector3(cx, cy, cz + r));

        mesh.SurfaceEnd();

        var gizmoMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(accentColor.R, accentColor.G, accentColor.B, 0.58f),
            EmissionEnabled = true,
            Emission = new Color(accentColor.R, accentColor.G, accentColor.B),
            EmissionEnergyMultiplier = 0.65f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };

        var lineInstance = new MeshInstance3D
        {
            Name = "ParticleVolumeGizmo",
            Mesh = mesh,
            MaterialOverride = gizmoMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        gizmoRoot.AddChild(lineInstance);
    }

    /// <summary>
    /// Bakes a real <see cref="MeshInstance3D"/> snapshot of all active particles at <paramref name="timeSeconds"/>
    /// for 3D scene exports (<c>.glb</c>, <c>.usda</c>, <c>.usdz</c>, <c>.fbx</c>) so external tools receive
    /// visible vertex-colored particle geometry.
    /// </summary>
    public static MeshInstance3D BuildExportSnapshotMesh(
        ParticleEmitterSettings settings,
        float timeSeconds,
        string nodeName = "ParticleVfxSnapshot")
    {
        var buffer = new List<EvaluatedParticle>(Math.Clamp(settings.ParticleCount, 1, 2000));
        ParticleVfxEvaluator.Evaluate(settings, timeSeconds, buffer);

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        var isStreak = settings.RenderShape == ParticleRenderShape.VelocityStreak;
        for (var i = 0; i < buffer.Count; i++)
        {
            var p = buffer[i];
            var center = new Vector3(p.LocalPosition.X, p.LocalPosition.Y, p.LocalPosition.Z);
            var col = new Color(p.Color.R, p.Color.G, p.Color.B, p.Color.A);

            Vector3 right;
            Vector3 up;
            Vector3 forward;
            float halfW;
            float halfH;

            if (isStreak)
            {
                var vel = new Vector3(p.LocalVelocity.X, p.LocalVelocity.Y, p.LocalVelocity.Z);
                up = vel.LengthSquared() > 1e-6f ? vel.Normalized() : Vector3.Up;
                var refAxis = MathF.Abs(up.Dot(Vector3.Forward)) < 0.92f ? Vector3.Forward : Vector3.Right;
                right = refAxis.Cross(up).Normalized();
                forward = up.Cross(right).Normalized();
                halfW = MathF.Max(0.002f, p.Size * 0.5f);
                halfH = MathF.Max(halfW, p.Size * p.StretchFactor * 0.5f);
            }
            else
            {
                right = Vector3.Right;
                up = Vector3.Up;
                forward = Vector3.Forward;
                halfW = MathF.Max(0.002f, p.Size * 0.5f);
                halfH = halfW;
            }

            // Emit 2 crossed quads per particle so it is visible from all viewing directions in external 3D apps.
            AppendQuad(st, center, right * halfW, up * halfH, forward, col);
            AppendQuad(st, center, forward * halfW, up * halfH, right, col);
        }

        // Ensure valid non-empty mesh even if timestamp is outside active emission window.
        if (buffer.Count == 0)
        {
            var col = new Color(settings.StartColor.R, settings.StartColor.G, settings.StartColor.B, 0f);
            AppendQuad(st, Vector3.Zero, new Vector3(0.0005f, 0f, 0f), new Vector3(0f, 0.0005f, 0f), Vector3.Forward, col);
        }

        var mesh = st.Commit();
        var mat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoColor = Colors.White,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            Roughness = 0.4f,
            EmissionEnabled = settings.EmissionStrength > 0.05f,
            Emission = new Color(settings.StartColor.R, settings.StartColor.G, settings.StartColor.B),
            EmissionEnergyMultiplier = Math.Clamp(settings.EmissionStrength, 0f, 10f)
        };
        mesh.SurfaceSetMaterial(0, mat);

        return new MeshInstance3D
        {
            Name = nodeName,
            Mesh = mesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
    }

    private static void AppendQuad(
        SurfaceTool st,
        Vector3 center,
        Vector3 halfRight,
        Vector3 halfUp,
        Vector3 normal,
        Color color)
    {
        var bl = center - halfRight - halfUp;
        var br = center + halfRight - halfUp;
        var tr = center + halfRight + halfUp;
        var tl = center - halfRight + halfUp;

        st.SetColor(color);
        st.SetNormal(normal);
        st.SetUV(new Vector2(0f, 1f));
        st.AddVertex(bl);

        st.SetColor(color);
        st.SetNormal(normal);
        st.SetUV(new Vector2(1f, 1f));
        st.AddVertex(br);

        st.SetColor(color);
        st.SetNormal(normal);
        st.SetUV(new Vector2(1f, 0f));
        st.AddVertex(tr);

        st.SetColor(color);
        st.SetNormal(normal);
        st.SetUV(new Vector2(0f, 1f));
        st.AddVertex(bl);

        st.SetColor(color);
        st.SetNormal(normal);
        st.SetUV(new Vector2(1f, 0f));
        st.AddVertex(tr);

        st.SetColor(color);
        st.SetNormal(normal);
        st.SetUV(new Vector2(0f, 0f));
        st.AddVertex(tl);
    }

    private static Shader GetOrCreateShader(bool billboard, bool additive)
    {
        var idx = (billboard ? 2 : 0) | (additive ? 1 : 0);
        if (ShaderCache[idx] is Shader cached && GodotObject.IsInstanceValid(cached))
            return cached;

        var shader = new Shader
        {
            Code = ParticleVfxShaderGenerator.BuildParticleShaderCode(billboard, additive)
        };
        ShaderCache[idx] = shader;
        return shader;
    }

    private static ShaderMaterial CreateMaterial(ParticleRenderShape shape, bool additive, float emissionStrength)
    {
        var billboard = shape != ParticleRenderShape.VelocityStreak;
        var sm = new ShaderMaterial
        {
            Shader = GetOrCreateShader(billboard, additive)
        };
        sm.SetShaderParameter("shape_mode", (int)shape);
        sm.SetShaderParameter("emission_strength", Math.Clamp(emissionStrength, 0f, 20f));
        return sm;
    }

    private static Mesh BuildUnitParticleMesh(ParticleRenderShape shape, ShaderMaterial material)
    {
        if (shape != ParticleRenderShape.VelocityStreak)
        {
            return new QuadMesh
            {
                Size = Vector2.One,
                Material = material
            };
        }

        // Two orthogonal 1x1 crossed quads along local Y so velocity streaks are visible from any angle.
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        AppendQuad(st, Vector3.Zero, new Vector3(0.5f, 0f, 0f), new Vector3(0f, 0.5f, 0f), Vector3.Forward, Colors.White);
        AppendQuad(st, Vector3.Zero, new Vector3(0f, 0f, 0.5f), new Vector3(0f, 0.5f, 0f), Vector3.Right, Colors.White);
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }
}
