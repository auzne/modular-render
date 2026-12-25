using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using ModularRender.Core.Native;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Physics;

/// <summary>
/// Emission / initial fluid geometry mode for deterministic 3D SPH liquid simulations.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SphLiquidEmitterMode
{
    [JsonStringEnumMemberName("dam_break")]
    DamBreak = 0,

    [JsonStringEnumMemberName("basin_pool")]
    BasinPool = 1,

    [JsonStringEnumMemberName("fountain")]
    Fountain = 2
}

/// <summary>
/// Built-in presets for deterministic 3D SPH liquid volumes (backed by the native C++ GDExtension
/// solver with an identical pure-C# fallback).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SphLiquidPreset
{
    [JsonStringEnumMemberName("dam_break_splash")]
    DamBreakSplash = 0,

    [JsonStringEnumMemberName("interactive_pool")]
    InteractivePool = 1,

    [JsonStringEnumMemberName("fountain_stream")]
    FountainStream = 2,

    [JsonStringEnumMemberName("molten_magma")]
    MoltenMagma = 3,

    [JsonStringEnumMemberName("custom")]
    Custom = 4
}

/// <summary>
/// Deterministic parameters for a 3D SPH liquid volume prop (<see cref="ModularRender.Core.Interactions.ScenePropKind.SphLiquidVolume"/>).
/// </summary>
public sealed record SphLiquidSettings
{
    [JsonPropertyName("preset")]
    public SphLiquidPreset Preset { get; init; } = SphLiquidPreset.DamBreakSplash;

    [JsonPropertyName("emitter_mode")]
    public SphLiquidEmitterMode EmitterMode { get; init; } = SphLiquidEmitterMode.DamBreak;

    [JsonPropertyName("particle_count")]
    public int ParticleCount { get; init; } = 480;

    [JsonPropertyName("domain_width")]
    public float DomainWidth { get; init; } = 2.6f;

    [JsonPropertyName("domain_height")]
    public float DomainHeight { get; init; } = 2.0f;

    [JsonPropertyName("domain_depth")]
    public float DomainDepth { get; init; } = 2.2f;

    [JsonPropertyName("smoothing_radius")]
    public float SmoothingRadius { get; init; } = 0.22f;

    [JsonPropertyName("rest_density")]
    public float RestDensity { get; init; } = 1000f;

    [JsonPropertyName("stiffness")]
    public float Stiffness { get; init; } = 18f;

    [JsonPropertyName("viscosity")]
    public float Viscosity { get; init; } = 1.8f;

    [JsonPropertyName("gravity")]
    public float Gravity { get; init; } = -9.81f;

    [JsonPropertyName("damping")]
    public float Damping { get; init; } = 0.35f;

    [JsonPropertyName("fixed_dt")]
    public float FixedDt { get; init; } = 1f / 60f;

    [JsonPropertyName("particle_render_radius")]
    public float ParticleRenderRadius { get; init; } = 0.085f;

    [JsonPropertyName("seed")]
    public uint Seed { get; init; } = 1337u;

    [JsonPropertyName("fluid_color")]
    public SceneColor FluidColor { get; init; } = new(0.18f, 0.66f, 0.92f, 0.86f);

    [JsonPropertyName("foam_color")]
    public SceneColor FoamColor { get; init; } = new(0.92f, 0.98f, 1.0f, 0.95f);

    [JsonPropertyName("opacity")]
    public float Opacity { get; init; } = 0.86f;

    [JsonPropertyName("roughness")]
    public float Roughness { get; init; } = 0.08f;

    [JsonPropertyName("emission_strength")]
    public float EmissionStrength { get; init; } = 0f;

    [JsonPropertyName("interactive_actor_colliders")]
    public bool InteractiveActorColliders { get; init; } = true;

    public static SphLiquidSettings FromPreset(SphLiquidPreset preset) => preset switch
    {
        SphLiquidPreset.InteractivePool => new SphLiquidSettings
        {
            Preset = SphLiquidPreset.InteractivePool,
            EmitterMode = SphLiquidEmitterMode.BasinPool,
            ParticleCount = 560,
            DomainWidth = 3.2f,
            DomainHeight = 1.8f,
            DomainDepth = 3.2f,
            SmoothingRadius = 0.24f,
            Stiffness = 20f,
            Viscosity = 2.0f,
            ParticleRenderRadius = 0.095f,
            FluidColor = new SceneColor(0.14f, 0.58f, 0.84f, 0.88f),
            FoamColor = new SceneColor(0.90f, 0.97f, 1.0f, 0.95f)
        },
        SphLiquidPreset.FountainStream => new SphLiquidSettings
        {
            Preset = SphLiquidPreset.FountainStream,
            EmitterMode = SphLiquidEmitterMode.Fountain,
            ParticleCount = 520,
            DomainWidth = 2.8f,
            DomainHeight = 2.6f,
            DomainDepth = 2.8f,
            SmoothingRadius = 0.21f,
            Stiffness = 16f,
            Viscosity = 1.4f,
            ParticleRenderRadius = 0.075f,
            FluidColor = new SceneColor(0.26f, 0.78f, 0.96f, 0.84f),
            FoamColor = new SceneColor(0.96f, 0.99f, 1.0f, 0.98f)
        },
        SphLiquidPreset.MoltenMagma => new SphLiquidSettings
        {
            Preset = SphLiquidPreset.MoltenMagma,
            EmitterMode = SphLiquidEmitterMode.DamBreak,
            ParticleCount = 420,
            DomainWidth = 2.6f,
            DomainHeight = 1.8f,
            DomainDepth = 2.2f,
            SmoothingRadius = 0.24f,
            Stiffness = 14f,
            Viscosity = 7.5f,
            Gravity = -6.8f,
            Damping = 0.52f,
            ParticleRenderRadius = 0.095f,
            FluidColor = new SceneColor(0.98f, 0.34f, 0.05f, 1.0f),
            FoamColor = new SceneColor(1.0f, 0.86f, 0.22f, 1.0f),
            Opacity = 1.0f,
            Roughness = 0.48f,
            EmissionStrength = 1.9f
        },
        _ => new SphLiquidSettings
        {
            Preset = SphLiquidPreset.DamBreakSplash,
            EmitterMode = SphLiquidEmitterMode.DamBreak
        }
    };

    public MrSphConfigNative ToNativeConfig() => new()
    {
        ParticleCount = Math.Clamp(ParticleCount, 16, 4096),
        EmitterMode = (int)EmitterMode,
        Seed = Seed == 0u ? 1337u : Seed,
        DomainWidth = float.IsFinite(DomainWidth) ? Math.Clamp(DomainWidth, 0.4f, 40f) : 2.6f,
        DomainHeight = float.IsFinite(DomainHeight) ? Math.Clamp(DomainHeight, 0.4f, 40f) : 2.0f,
        DomainDepth = float.IsFinite(DomainDepth) ? Math.Clamp(DomainDepth, 0.4f, 40f) : 2.2f,
        SmoothingRadius = float.IsFinite(SmoothingRadius) ? Math.Clamp(SmoothingRadius, 0.06f, 1f) : 0.22f,
        RestDensity = float.IsFinite(RestDensity) ? Math.Clamp(RestDensity, 100f, 5000f) : 1000f,
        Stiffness = float.IsFinite(Stiffness) ? Math.Clamp(Stiffness, 0.5f, 200f) : 18f,
        Viscosity = float.IsFinite(Viscosity) ? Math.Clamp(Viscosity, 0f, 20f) : 1.8f,
        Gravity = float.IsFinite(Gravity) ? Math.Clamp(Gravity, -30f, 30f) : -9.81f,
        Damping = float.IsFinite(Damping) ? Math.Clamp(Damping, 0f, 1f) : 0.35f,
        FixedDt = float.IsFinite(FixedDt) ? Math.Clamp(FixedDt, 1f / 240f, 1f / 20f) : (1f / 60f)
    };

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(Preset))
            errors.Add($"Unsupported SphLiquid Preset '{Preset}'.");
        if (!Enum.IsDefined(EmitterMode))
            errors.Add($"Unsupported SphLiquid EmitterMode '{EmitterMode}'.");
        if (ParticleCount < 16 || ParticleCount > 4096)
            errors.Add("SphLiquid ParticleCount must be in [16, 4096].");
        if (!float.IsFinite(DomainWidth) || DomainWidth < 0.4f || DomainWidth > 40f)
            errors.Add("SphLiquid DomainWidth must be in [0.4, 40].");
        if (!float.IsFinite(DomainHeight) || DomainHeight < 0.4f || DomainHeight > 40f)
            errors.Add("SphLiquid DomainHeight must be in [0.4, 40].");
        if (!float.IsFinite(DomainDepth) || DomainDepth < 0.4f || DomainDepth > 40f)
            errors.Add("SphLiquid DomainDepth must be in [0.4, 40].");
        if (!float.IsFinite(SmoothingRadius) || SmoothingRadius < 0.06f || SmoothingRadius > 1f)
            errors.Add("SphLiquid SmoothingRadius must be in [0.06, 1.0].");
        if (!float.IsFinite(Viscosity) || Viscosity < 0f || Viscosity > 20f)
            errors.Add("SphLiquid Viscosity must be in [0, 20].");
        if (!float.IsFinite(Stiffness) || Stiffness < 0.5f || Stiffness > 200f)
            errors.Add("SphLiquid Stiffness must be in [0.5, 200].");
        if (!float.IsFinite(Gravity) || Gravity < -30f || Gravity > 30f)
            errors.Add("SphLiquid Gravity must be in [-30, 30].");
        if (!float.IsFinite(ParticleRenderRadius) || ParticleRenderRadius < 0.01f || ParticleRenderRadius > 0.5f)
            errors.Add("SphLiquid ParticleRenderRadius must be in [0.01, 0.5].");
        if (!float.IsFinite(Opacity) || Opacity < 0.05f || Opacity > 1f)
            errors.Add("SphLiquid Opacity must be in [0.05, 1.0].");
        if (!float.IsFinite(Roughness) || Roughness < 0f || Roughness > 1f)
            errors.Add("SphLiquid Roughness must be in [0, 1].");
        if (!float.IsFinite(EmissionStrength) || EmissionStrength < 0f || EmissionStrength > 20f)
            errors.Add("SphLiquid EmissionStrength must be in [0, 20].");
        return errors;
    }
}

public readonly record struct SphColliderSphere(
    float X,
    float Y,
    float Z,
    float Radius,
    float Vx = 0f,
    float Vy = 0f,
    float Vz = 0f);

/// <summary>
/// Deterministic 3D SPH liquid simulation client backed by the native C++ GDExtension
/// (<c>modular_render_native</c>) when loaded, with a bit-deterministic pure-C# fallback.
/// </summary>
public sealed class SphLiquidSolverClient : IDisposable
{
    private IntPtr _nativeHandle;
    private ManagedSphFallback? _managedFallback;
    private MrSphColliderNative[] _colliderScratch = new MrSphColliderNative[16];
    private bool _disposed;

    public SphLiquidSolverClient(SphLiquidSettings settings, bool forceManagedFallback = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Settings = settings;
        var nativeCfg = settings.ToNativeConfig();
        ParticleCount = nativeCfg.ParticleCount;

        if (!forceManagedFallback && NativeModuleRuntime.Capabilities.HasSphLiquidSolver)
        {
            _nativeHandle = NativeModuleRuntime.SphCreate(nativeCfg);
        }

        if (_nativeHandle == IntPtr.Zero)
        {
            _managedFallback = new ManagedSphFallback(nativeCfg);
        }
    }

    public SphLiquidSettings Settings { get; }
    public int ParticleCount { get; }
    public bool IsUsingNativeBackend => _nativeHandle != IntPtr.Zero;
    public string BackendLabel => IsUsingNativeBackend ? "Native C++ GDExtension" : "Managed C# Fallback";

    public float CurrentTimeSeconds => IsUsingNativeBackend
        ? NativeModuleRuntime.SphGetTime(_nativeHandle)
        : (_managedFallback?.CurrentTime ?? 0f);

    public int StepCount => IsUsingNativeBackend
        ? NativeModuleRuntime.SphGetStepCount(_nativeHandle)
        : (_managedFallback?.StepCount ?? 0);

    public void Reset()
    {
        ThrowIfDisposed();
        if (IsUsingNativeBackend)
            NativeModuleRuntime.SphReset(_nativeHandle);
        else
            _managedFallback!.Reset();
    }

    public int EvaluateAtTime(
        float targetTimeSeconds,
        ReadOnlySpan<SphColliderSphere> colliders,
        float[] outXyzSpeedBuffer)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(outXyzSpeedBuffer);
        var maxParticles = Math.Min(ParticleCount, outXyzSpeedBuffer.Length / 4);
        if (maxParticles <= 0)
            return 0;

        var colliderCount = Math.Min(colliders.Length, 32);
        if (colliderCount > _colliderScratch.Length)
            _colliderScratch = new MrSphColliderNative[colliderCount];

        for (var i = 0; i < colliderCount; i++)
        {
            var c = colliders[i];
            _colliderScratch[i] = new MrSphColliderNative
            {
                X = c.X,
                Y = c.Y,
                Z = c.Z,
                Radius = c.Radius,
                Vx = c.Vx,
                Vy = c.Vy,
                Vz = c.Vz
            };
        }

        if (IsUsingNativeBackend)
        {
            NativeModuleRuntime.SphEvaluateAtTime(
                _nativeHandle,
                targetTimeSeconds,
                colliderCount > 0 ? _colliderScratch : null,
                colliderCount);
            return NativeModuleRuntime.SphCopyParticles(_nativeHandle, outXyzSpeedBuffer, maxParticles);
        }

        _managedFallback!.EvaluateAtTime(targetTimeSeconds, _colliderScratch, colliderCount);
        return _managedFallback.CopyParticles(outXyzSpeedBuffer, maxParticles);
    }

    ~SphLiquidSolverClient()
    {
        ReleaseNativeHandle();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ReleaseNativeHandle();
        _managedFallback = null;
        GC.SuppressFinalize(this);
    }

    private void ReleaseNativeHandle()
    {
        var handle = System.Threading.Interlocked.Exchange(ref _nativeHandle, IntPtr.Zero);
        if (handle != IntPtr.Zero)
            NativeModuleRuntime.SphDestroy(handle);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(SphLiquidSolverClient));
    }

    /// <summary>
    /// Deterministic pure-C# WCSPH fallback mirroring <c>mr_sph_solver.cpp</c> when the native C++
    /// shared library has not been compiled for the current platform.
    /// </summary>
    private sealed class ManagedSphFallback
    {
        private const float MaxSpeed = 14f;
        private const int MaxStepsPerEvaluate = 1800;

        private readonly MrSphConfigNative _cfg;
        private readonly float _h;
        private readonly float _h2;
        private readonly float _mass;
        private readonly float _poly6;
        private readonly float _spikyGrad;
        private readonly float _viscLap;
        private readonly int _nx;
        private readonly int _ny;
        private readonly int _nz;
        private readonly float _invCell;
        private readonly float _halfW;
        private readonly float _halfD;

        private readonly float[] _px;
        private readonly float[] _py;
        private readonly float[] _pz;
        private readonly float[] _vx;
        private readonly float[] _vy;
        private readonly float[] _vz;
        private readonly float[] _fx;
        private readonly float[] _fy;
        private readonly float[] _fz;
        private readonly float[] _density;
        private readonly float[] _pressure;
        private readonly int[] _cellHead;
        private readonly int[] _next;

        private uint _rng;

        public float CurrentTime { get; private set; }
        public int StepCount { get; private set; }

        public ManagedSphFallback(MrSphConfigNative cfg)
        {
            _cfg = cfg;
            _h = cfg.SmoothingRadius;
            _h2 = _h * _h;
            var h6 = _h2 * _h2 * _h2;
            var h9 = h6 * _h2 * _h;
            _poly6 = 315f / (64f * MathF.PI * h9);
            _spikyGrad = -45f / (MathF.PI * h6);
            _viscLap = 45f / (MathF.PI * h6);

            var spacing = _h * 0.56f;
            _mass = cfg.RestDensity * spacing * spacing * spacing;
            _halfW = cfg.DomainWidth * 0.5f;
            _halfD = cfg.DomainDepth * 0.5f;
            _invCell = 1f / _h;

            _nx = Math.Max(1, (int)MathF.Ceiling(cfg.DomainWidth * _invCell) + 1);
            _ny = Math.Max(1, (int)MathF.Ceiling(cfg.DomainHeight * _invCell) + 1);
            _nz = Math.Max(1, (int)MathF.Ceiling(cfg.DomainDepth * _invCell) + 1);

            var n = cfg.ParticleCount;
            _px = new float[n];
            _py = new float[n];
            _pz = new float[n];
            _vx = new float[n];
            _vy = new float[n];
            _vz = new float[n];
            _fx = new float[n];
            _fy = new float[n];
            _fz = new float[n];
            _density = new float[n];
            _pressure = new float[n];
            _next = new int[n];
            _cellHead = new int[_nx * _ny * _nz];

            Reset();
        }

        private float RandUnit()
        {
            var x = _rng;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _rng = x;
            return (x & 0x00FFFFFFu) / (float)0x01000000u;
        }

        public void Reset()
        {
            CurrentTime = 0f;
            StepCount = 0;
            _rng = _cfg.Seed == 0u ? 1337u : _cfg.Seed;

            var n = _cfg.ParticleCount;
            var spacing = _h * 0.56f;
            var wallPad = MathF.Min(_h * 0.35f, 0.12f);

            if (_cfg.EmitterMode == (int)SphLiquidEmitterMode.BasinPool)
            {
                var usableW = MathF.Max(spacing, _cfg.DomainWidth - wallPad * 2f);
                var usableD = MathF.Max(spacing, _cfg.DomainDepth - wallPad * 2f);
                var maxNx = Math.Max(1, (int)MathF.Floor(usableW / spacing));
                var maxNz = Math.Max(1, (int)MathF.Floor(usableD / spacing));
                var layerCap = Math.Max(1, maxNx * maxNz);
                var usedInLayer = Math.Min(n, layerCap);
                var usedRows = Math.Max(1, (usedInLayer + maxNx - 1) / maxNx);
                var startX = -0.5f * (Math.Min(maxNx, usedInLayer) - 1) * spacing;
                var startZ = -0.5f * (usedRows - 1) * spacing;

                for (var i = 0; i < n; i++)
                {
                    var layer = i / layerCap;
                    var rem = i % layerCap;
                    var ix = rem % maxNx;
                    var iz = rem / maxNx;
                    var jx = (RandUnit() - 0.5f) * spacing * 0.18f;
                    var jz = (RandUnit() - 0.5f) * spacing * 0.18f;

                    _px[i] = Math.Clamp(startX + ix * spacing + jx, -_halfW + wallPad, _halfW - wallPad);
                    _py[i] = Math.Clamp(wallPad + layer * spacing * 0.92f, wallPad, _cfg.DomainHeight - wallPad);
                    _pz[i] = Math.Clamp(startZ + iz * spacing + jz, -_halfD + wallPad, _halfD - wallPad);
                    _vx[i] = _vy[i] = _vz[i] = 0f;
                }
            }
            else if (_cfg.EmitterMode == (int)SphLiquidEmitterMode.Fountain)
            {
                var side = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(n)));
                for (var i = 0; i < n; i++)
                {
                    var u = ((i % side) + 0.5f) / side - 0.5f;
                    var v = ((i / side) + 0.5f) / side - 0.5f;
                    var jx = (RandUnit() - 0.5f) * 0.03f;
                    var jz = (RandUnit() - 0.5f) * 0.03f;
                    _px[i] = Math.Clamp(u * (_cfg.DomainWidth * 0.72f) + jx, -_halfW + wallPad, _halfW - wallPad);
                    _py[i] = wallPad + RandUnit() * 0.10f;
                    _pz[i] = Math.Clamp(v * (_cfg.DomainDepth * 0.72f) + jz, -_halfD + wallPad, _halfD - wallPad);
                    _vx[i] = _vy[i] = _vz[i] = 0f;
                }
            }
            else
            {
                var blockW = MathF.Max(spacing, _cfg.DomainWidth * 0.42f);
                var blockD = MathF.Max(spacing, _cfg.DomainDepth * 0.78f);
                var nx = Math.Max(1, (int)MathF.Floor(blockW / spacing));
                var nz = Math.Max(1, (int)MathF.Floor(blockD / spacing));
                var startX = -_halfW + wallPad + 0.02f;
                var startZ = -0.5f * (nz - 1) * spacing;

                for (var i = 0; i < n; i++)
                {
                    var layer = i / (nx * nz);
                    var rem = i % (nx * nz);
                    var ix = rem % nx;
                    var iz = rem / nx;
                    var jx = (RandUnit() - 0.5f) * spacing * 0.16f;
                    var jy = (RandUnit() - 0.5f) * spacing * 0.12f;
                    var jz = (RandUnit() - 0.5f) * spacing * 0.16f;

                    _px[i] = Math.Clamp(startX + ix * spacing + jx, -_halfW + wallPad, _halfW - wallPad);
                    _py[i] = Math.Clamp(wallPad + 0.04f + layer * spacing * 0.94f + jy, wallPad, _cfg.DomainHeight - wallPad);
                    _pz[i] = Math.Clamp(startZ + iz * spacing + jz, -_halfD + wallPad, _halfD - wallPad);
                    _vx[i] = _vy[i] = _vz[i] = 0f;
                }
            }

            Array.Fill(_density, _cfg.RestDensity);
            Array.Fill(_pressure, 0f);
        }

        public void EvaluateAtTime(float targetTimeSeconds, MrSphColliderNative[] colliders, int colliderCount)
        {
            var safeTime = float.IsFinite(targetTimeSeconds) && targetTimeSeconds > 0f ? targetTimeSeconds : 0f;
            var targetStep = Math.Clamp((int)MathF.Round(safeTime / _cfg.FixedDt), 0, MaxStepsPerEvaluate);
            if (targetStep < StepCount)
                Reset();

            while (StepCount < targetStep)
                Step(colliders, colliderCount);
        }

        public int CopyParticles(float[] outBuffer, int maxParticles)
        {
            var count = Math.Min(_cfg.ParticleCount, maxParticles);
            for (var i = 0; i < count; i++)
            {
                var b = i * 4;
                outBuffer[b] = _px[i];
                outBuffer[b + 1] = _py[i];
                outBuffer[b + 2] = _pz[i];
                outBuffer[b + 3] = MathF.Sqrt(_vx[i] * _vx[i] + _vy[i] * _vy[i] + _vz[i] * _vz[i]);
            }

            return count;
        }

        private int CellIdx(int cx, int cy, int cz) => (cy * _nz + cz) * _nx + cx;

        private void Step(MrSphColliderNative[] colliders, int colliderCount)
        {
            var n = _cfg.ParticleCount;
            if (_cfg.EmitterMode == (int)SphLiquidEmitterMode.Fountain)
            {
                var batch = Math.Clamp(n / 90, 2, 16);
                var nozzleY = MathF.Min(_cfg.DomainHeight * 0.22f, 0.35f);
                var jetSpeed = MathF.Sqrt(2f * MathF.Abs(_cfg.Gravity) * MathF.Max(0.5f, _cfg.DomainHeight * 0.65f));
                for (var k = 0; k < batch; k++)
                {
                    var idx = (StepCount * batch + k) % n;
                    var angle = RandUnit() * 2f * MathF.PI;
                    var spread = 0.04f + RandUnit() * 0.08f;
                    var radialV = 0.55f + RandUnit() * 0.55f;
                    _px[idx] = MathF.Cos(angle) * spread;
                    _py[idx] = nozzleY;
                    _pz[idx] = MathF.Sin(angle) * spread;
                    _vx[idx] = MathF.Cos(angle) * radialV;
                    _vy[idx] = jetSpeed * (0.90f + RandUnit() * 0.18f);
                    _vz[idx] = MathF.Sin(angle) * radialV;
                }
            }

            Array.Fill(_cellHead, -1);
            for (var i = n - 1; i >= 0; i--)
            {
                var cx = Math.Clamp((int)MathF.Floor((_px[i] + _halfW) * _invCell), 0, _nx - 1);
                var cy = Math.Clamp((int)MathF.Floor(_py[i] * _invCell), 0, _ny - 1);
                var cz = Math.Clamp((int)MathF.Floor((_pz[i] + _halfD) * _invCell), 0, _nz - 1);
                var ci = CellIdx(cx, cy, cz);
                _next[i] = _cellHead[ci];
                _cellHead[ci] = i;
            }

            var selfDensity = _mass * _poly6 * (_h2 * _h2 * _h2);
            for (var i = 0; i < n; i++)
            {
                var px = _px[i];
                var py = _py[i];
                var pz = _pz[i];
                var cx = Math.Clamp((int)MathF.Floor((px + _halfW) * _invCell), 0, _nx - 1);
                var cy = Math.Clamp((int)MathF.Floor(py * _invCell), 0, _ny - 1);
                var cz = Math.Clamp((int)MathF.Floor((pz + _halfD) * _invCell), 0, _nz - 1);
                var rho = selfDensity;

                for (var ny = Math.Max(0, cy - 1); ny <= Math.Min(_ny - 1, cy + 1); ny++)
                for (var nz = Math.Max(0, cz - 1); nz <= Math.Min(_nz - 1, cz + 1); nz++)
                for (var nx = Math.Max(0, cx - 1); nx <= Math.Min(_nx - 1, cx + 1); nx++)
                {
                    for (var j = _cellHead[CellIdx(nx, ny, nz)]; j != -1; j = _next[j])
                    {
                        if (j == i) continue;
                        var dx = px - _px[j];
                        var dy = py - _py[j];
                        var dz = pz - _pz[j];
                        var r2 = dx * dx + dy * dy + dz * dz;
                        if (r2 < _h2)
                        {
                            var diff = _h2 - r2;
                            rho += _mass * _poly6 * (diff * diff * diff);
                        }
                    }
                }

                _density[i] = MathF.Max(rho, _cfg.RestDensity * 0.25f);
                _pressure[i] = MathF.Max(0f, _cfg.Stiffness * (_density[i] - _cfg.RestDensity));
            }

            for (var i = 0; i < n; i++)
            {
                var px = _px[i];
                var py = _py[i];
                var pz = _pz[i];
                var vx = _vx[i];
                var vy = _vy[i];
                var vz = _vz[i];
                var pi = _pressure[i];
                var fx = 0f;
                var fy = _cfg.Gravity * _density[i];
                var fz = 0f;

                var cx = Math.Clamp((int)MathF.Floor((px + _halfW) * _invCell), 0, _nx - 1);
                var cy = Math.Clamp((int)MathF.Floor(py * _invCell), 0, _ny - 1);
                var cz = Math.Clamp((int)MathF.Floor((pz + _halfD) * _invCell), 0, _nz - 1);

                for (var ny = Math.Max(0, cy - 1); ny <= Math.Min(_ny - 1, cy + 1); ny++)
                for (var nz = Math.Max(0, cz - 1); nz <= Math.Min(_nz - 1, cz + 1); nz++)
                for (var nx = Math.Max(0, cx - 1); nx <= Math.Min(_nx - 1, cx + 1); nx++)
                {
                    for (var j = _cellHead[CellIdx(nx, ny, nz)]; j != -1; j = _next[j])
                    {
                        if (j == i) continue;
                        var dx = px - _px[j];
                        var dy = py - _py[j];
                        var dz = pz - _pz[j];
                        var r2 = dx * dx + dy * dy + dz * dz;
                        if (r2 < _h2 && r2 > 1e-10f)
                        {
                            var r = MathF.Sqrt(r2);
                            var invR = 1f / r;
                            var hr = _h - r;
                            var rhoJ = _density[j];
                            var pMag = -_mass * (pi + _pressure[j]) / (2f * rhoJ) * _spikyGrad * (hr * hr);
                            fx += pMag * dx * invR;
                            fy += pMag * dy * invR;
                            fz += pMag * dz * invR;

                            var vMag = _cfg.Viscosity * _mass / rhoJ * _viscLap * hr;
                            fx += vMag * (_vx[j] - vx);
                            fy += vMag * (_vy[j] - vy);
                            fz += vMag * (_vz[j] - vz);
                        }
                    }
                }

                _fx[i] = fx;
                _fy[i] = fy;
                _fz[i] = fz;
            }

            var dt = _cfg.FixedDt;
            var wallPad = MathF.Min(_h * 0.25f, 0.08f);
            var bounce = 1f - _cfg.Damping;
            var drag = Math.Clamp(1f - 0.12f * dt, 0.85f, 1f);
            var minX = -_halfW + wallPad;
            var maxX = _halfW - wallPad;
            var minY = wallPad;
            var maxY = _cfg.DomainHeight - wallPad;
            var minZ = -_halfD + wallPad;
            var maxZ = _halfD - wallPad;

            for (var i = 0; i < n; i++)
            {
                var invRho = 1f / MathF.Max(_density[i], 1f);
                var vx = (_vx[i] + _fx[i] * invRho * dt) * drag;
                var vy = (_vy[i] + _fy[i] * invRho * dt) * drag;
                var vz = (_vz[i] + _fz[i] * invRho * dt) * drag;

                var speed2 = vx * vx + vy * vy + vz * vz;
                if (speed2 > MaxSpeed * MaxSpeed)
                {
                    var s = MaxSpeed / MathF.Sqrt(speed2);
                    vx *= s;
                    vy *= s;
                    vz *= s;
                }

                var px = _px[i] + vx * dt;
                var py = _py[i] + vy * dt;
                var pz = _pz[i] + vz * dt;

                for (var c = 0; c < colliderCount; c++)
                {
                    var col = colliders[c];
                    if (col.Radius <= 0.01f) continue;
                    var dx = px - col.X;
                    var dy = py - col.Y;
                    var dz = pz - col.Z;
                    var dist2 = dx * dx + dy * dy + dz * dz;
                    var minR = col.Radius + wallPad * 0.5f;
                    if (dist2 < minR * minR)
                    {
                        var dist = MathF.Sqrt(MathF.Max(dist2, 1e-8f));
                        var nx = dx / dist;
                        var ny = dy / dist;
                        var nz = dz / dist;
                        px = col.X + nx * minR;
                        py = col.Y + ny * minR;
                        pz = col.Z + nz * minR;
                        var vn = (vx - col.Vx) * nx + (vy - col.Vy) * ny + (vz - col.Vz) * nz;
                        if (vn < 0f)
                        {
                            var imp = -(1f + bounce * 0.5f) * vn;
                            vx += nx * imp + col.Vx * 0.35f;
                            vy += ny * imp + col.Vy * 0.35f;
                            vz += nz * imp + col.Vz * 0.35f;
                        }
                    }
                }

                if (px < minX) { px = minX; if (vx < 0f) vx = -vx * bounce; }
                else if (px > maxX) { px = maxX; if (vx > 0f) vx = -vx * bounce; }

                if (py < minY)
                {
                    py = minY;
                    if (vy < 0f) vy = -vy * bounce;
                    vx *= 0.94f;
                    vz *= 0.94f;
                }
                else if (py > maxY) { py = maxY; if (vy > 0f) vy = -vy * bounce; }

                if (pz < minZ) { pz = minZ; if (vz < 0f) vz = -vz * bounce; }
                else if (pz > maxZ) { pz = maxZ; if (vz > 0f) vz = -vz * bounce; }

                _px[i] = px;
                _py[i] = py;
                _pz[i] = pz;
                _vx[i] = vx;
                _vy[i] = vy;
                _vz[i] = vz;
            }

            StepCount++;
            CurrentTime = StepCount * dt;
        }
    }
}
