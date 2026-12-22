using System;
using System.Collections.Generic;
using Godot;
using ModularRender.Core.Physics;

namespace ModularRender.App.Viewport;

/// <summary>
/// Runtime 3D stage node rendering a deterministic 3D SPH liquid volume (<see cref="SphLiquidSolverClient"/>)
/// via a single pooled GPU <see cref="MultiMeshInstance3D"/> with per-particle velocity foam coloring
/// and dynamic character sphere collider splashing.
/// </summary>
public sealed class SphLiquidStageNode : IDisposable
{
    private readonly Node3D _parent;
    private readonly MultiMeshInstance3D _multiMeshInstance;
    private readonly MultiMesh _multiMesh;
    private readonly StandardMaterial3D _material;
    private readonly MeshInstance3D _domainOutline;

    private SphLiquidSettings _settings;
    private SphLiquidSolverClient _solver;
    private float[] _particleBuffer;
    private SphColliderSphere[] _colliderScratch = new SphColliderSphere[16];
    private bool _disposed;

    public SphLiquidStageNode(Node3D parent, SphLiquidSettings initialSettings)
    {
        _parent = parent ?? throw new ArgumentNullException(nameof(parent));
        _settings = initialSettings ?? SphLiquidSettings.FromPreset(SphLiquidPreset.DamBreakSplash);
        _solver = new SphLiquidSolverClient(_settings);
        _particleBuffer = new float[_solver.ParticleCount * 4];

        _material = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = _settings.Roughness,
            Metallic = 0.04f,
            Transparency = _settings.Opacity < 0.99f
                ? BaseMaterial3D.TransparencyEnum.Alpha
                : BaseMaterial3D.TransparencyEnum.Disabled
        };

        var dropletMesh = new SphereMesh
        {
            Radius = 1.0f,
            Height = 2.0f,
            RadialSegments = 10,
            Rings = 6,
            Material = _material
        };

        _multiMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = dropletMesh,
            InstanceCount = _solver.ParticleCount
        };

        _multiMeshInstance = new MultiMeshInstance3D
        {
            Name = "SphLiquidParticles",
            Multimesh = _multiMesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On
        };
        _parent.AddChild(_multiMeshInstance);

        _domainOutline = new MeshInstance3D
        {
            Name = "SphDomainGuide",
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        _parent.AddChild(_domainOutline);

        RebuildDomainOutline();
        ApplyMaterialSettings();
    }

    public bool IsUsingNativeBackend => _solver.IsUsingNativeBackend;
    public string BackendLabel => _solver.BackendLabel;
    public int ParticleCount => _solver.ParticleCount;

    public void UpdateSettings(SphLiquidSettings nextSettings)
    {
        if (_disposed || nextSettings is null)
            return;

        var needsSolverRebuild =
            _settings.ParticleCount != nextSettings.ParticleCount ||
            _settings.EmitterMode != nextSettings.EmitterMode ||
            _settings.Seed != nextSettings.Seed ||
            MathF.Abs(_settings.DomainWidth - nextSettings.DomainWidth) > 1e-4f ||
            MathF.Abs(_settings.DomainHeight - nextSettings.DomainHeight) > 1e-4f ||
            MathF.Abs(_settings.DomainDepth - nextSettings.DomainDepth) > 1e-4f ||
            MathF.Abs(_settings.SmoothingRadius - nextSettings.SmoothingRadius) > 1e-4f ||
            MathF.Abs(_settings.RestDensity - nextSettings.RestDensity) > 1e-3f ||
            MathF.Abs(_settings.Stiffness - nextSettings.Stiffness) > 1e-4f ||
            MathF.Abs(_settings.Viscosity - nextSettings.Viscosity) > 1e-4f ||
            MathF.Abs(_settings.Gravity - nextSettings.Gravity) > 1e-4f ||
            MathF.Abs(_settings.Damping - nextSettings.Damping) > 1e-4f ||
            MathF.Abs(_settings.FixedDt - nextSettings.FixedDt) > 1e-5f;

        var domainChanged =
            MathF.Abs(_settings.DomainWidth - nextSettings.DomainWidth) > 1e-4f ||
            MathF.Abs(_settings.DomainHeight - nextSettings.DomainHeight) > 1e-4f ||
            MathF.Abs(_settings.DomainDepth - nextSettings.DomainDepth) > 1e-4f;

        _settings = nextSettings;
        if (needsSolverRebuild)
        {
            _solver.Dispose();
            _solver = new SphLiquidSolverClient(_settings);
            _particleBuffer = new float[_solver.ParticleCount * 4];
            _multiMesh.InstanceCount = _solver.ParticleCount;
        }

        if (domainChanged)
            RebuildDomainOutline();

        ApplyMaterialSettings();
    }

    public void EvaluateAtTime(
        float timeSeconds,
        IReadOnlyList<Vector3>? actorWorldPositions,
        bool propVisible)
    {
        if (_disposed)
            return;

        _multiMeshInstance.Visible = propVisible;
        _domainOutline.Visible = propVisible;
        if (!propVisible)
            return;

        var colliderCount = 0;
        if (_settings.InteractiveActorColliders && actorWorldPositions is { Count: > 0 })
        {
            var invWorld = _parent.IsInsideTree() ? _parent.GlobalTransform.AffineInverse() : Transform3D.Identity;
            var maxCols = Math.Min(actorWorldPositions.Count, 16);
            if (_colliderScratch.Length < maxCols)
                _colliderScratch = new SphColliderSphere[maxCols];

            for (var i = 0; i < maxCols; i++)
            {
                var local = invWorld * actorWorldPositions[i];
                _colliderScratch[colliderCount++] = new SphColliderSphere(
                    local.X,
                    local.Y + 0.35f,
                    local.Z,
                    Radius: 0.36f);
            }
        }

        var count = _solver.EvaluateAtTime(
            timeSeconds,
            colliderCount > 0 ? _colliderScratch.AsSpan(0, colliderCount) : ReadOnlySpan<SphColliderSphere>.Empty,
            _particleBuffer);

        var r = Math.Clamp(_settings.ParticleRenderRadius, 0.01f, 0.5f);
        var scaleBasis = Basis.FromScale(new Vector3(r, r, r));
        var baseCol = new Color(_settings.FluidColor.R, _settings.FluidColor.G, _settings.FluidColor.B, _settings.Opacity);
        var foamCol = new Color(_settings.FoamColor.R, _settings.FoamColor.G, _settings.FoamColor.B, MathF.Min(1f, _settings.Opacity + 0.1f));

        for (var i = 0; i < count; i++)
        {
            var b = i * 4;
            var pos = new Vector3(_particleBuffer[b], _particleBuffer[b + 1], _particleBuffer[b + 2]);
            var speed = _particleBuffer[b + 3];
            var foamT = Math.Clamp((speed - 1.1f) * 0.28f, 0f, 1f);
            _multiMesh.SetInstanceTransform(i, new Transform3D(scaleBasis, pos));
            _multiMesh.SetInstanceColor(i, baseCol.Lerp(foamCol, foamT));
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _solver.Dispose();
    }

    private void ApplyMaterialSettings()
    {
        _material.Roughness = Math.Clamp(_settings.Roughness, 0f, 1f);
        _material.Transparency = _settings.Opacity < 0.99f
            ? BaseMaterial3D.TransparencyEnum.Alpha
            : BaseMaterial3D.TransparencyEnum.Disabled;

        if (_settings.EmissionStrength > 0.001f)
        {
            _material.EmissionEnabled = true;
            _material.Emission = new Color(_settings.FluidColor.R, _settings.FluidColor.G, _settings.FluidColor.B);
            _material.EmissionEnergyMultiplier = _settings.EmissionStrength;
        }
        else
        {
            _material.EmissionEnabled = false;
        }
    }

    private void RebuildDomainOutline()
    {
        var hw = _settings.DomainWidth * 0.5f;
        var h = _settings.DomainHeight;
        var hd = _settings.DomainDepth * 0.5f;

        var imm = new ImmediateMesh();
        var lineMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.32f, 0.78f, 0.96f, 0.35f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };

        imm.SurfaceBegin(Mesh.PrimitiveType.Lines, lineMat);
        // Bottom basin rectangle
        AddLine(imm, new Vector3(-hw, 0.005f, -hd), new Vector3(hw, 0.005f, -hd));
        AddLine(imm, new Vector3(hw, 0.005f, -hd), new Vector3(hw, 0.005f, hd));
        AddLine(imm, new Vector3(hw, 0.005f, hd), new Vector3(-hw, 0.005f, hd));
        AddLine(imm, new Vector3(-hw, 0.005f, hd), new Vector3(-hw, 0.005f, -hd));
        // Vertical corner posts
        AddLine(imm, new Vector3(-hw, 0.005f, -hd), new Vector3(-hw, h, -hd));
        AddLine(imm, new Vector3(hw, 0.005f, -hd), new Vector3(hw, h, -hd));
        AddLine(imm, new Vector3(hw, 0.005f, hd), new Vector3(hw, h, hd));
        AddLine(imm, new Vector3(-hw, 0.005f, hd), new Vector3(-hw, h, hd));
        // Top rim
        AddLine(imm, new Vector3(-hw, h, -hd), new Vector3(hw, h, -hd));
        AddLine(imm, new Vector3(hw, h, -hd), new Vector3(hw, h, hd));
        AddLine(imm, new Vector3(hw, h, hd), new Vector3(-hw, h, hd));
        AddLine(imm, new Vector3(-hw, h, hd), new Vector3(-hw, h, -hd));
        imm.SurfaceEnd();

        _domainOutline.Mesh = imm;
    }

    private static void AddLine(ImmediateMesh mesh, Vector3 a, Vector3 b)
    {
        mesh.SurfaceAddVertex(a);
        mesh.SurfaceAddVertex(b);
    }
}
