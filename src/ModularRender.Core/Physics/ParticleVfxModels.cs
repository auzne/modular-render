using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json.Serialization;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Physics;

/// <summary>
/// Built-in studio presets for deterministic timeline-driven particle / VFX props (Step 6.11).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ParticleVfxPreset
{
    [JsonStringEnumMemberName("rain")]
    Rain = 0,

    [JsonStringEnumMemberName("snow")]
    Snow = 1,

    [JsonStringEnumMemberName("dust_motes")]
    DustMotes = 2,

    [JsonStringEnumMemberName("sparks")]
    Sparks = 3,

    [JsonStringEnumMemberName("fog_smoke_cards")]
    FogSmokeCards = 4,

    [JsonStringEnumMemberName("custom")]
    Custom = 5
}

/// <summary>
/// Spatial spawn volume shape for a deterministic particle emitter.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ParticleEmitterShape
{
    [JsonStringEnumMemberName("box_volume")]
    BoxVolume = 0,

    [JsonStringEnumMemberName("sphere_volume")]
    SphereVolume = 1,

    [JsonStringEnumMemberName("cone_burst")]
    ConeBurst = 2
}

/// <summary>
/// Visual quad / streak profile rendered for each particle instance.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ParticleRenderShape
{
    [JsonStringEnumMemberName("soft_circle")]
    SoftCircle = 0,

    [JsonStringEnumMemberName("velocity_streak")]
    VelocityStreak = 1,

    [JsonStringEnumMemberName("smoke_puff")]
    SmokePuff = 2
}

/// <summary>
/// Deterministic parameters for a timeline-time-driven <c>ParticleEmitter</c> VFX prop.
/// Every particle's position, velocity, size, rotation, and color is computed analytically from
/// explicit timeline timestamp <c>t</c> and <see cref="Seed"/>, ensuring exact scrubbing and export parity.
/// </summary>
public sealed record ParticleEmitterSettings
{
    public const int MinParticleCount = 1;
    public const int MaxParticleCount = 2000;

    [JsonPropertyName("preset")]
    public ParticleVfxPreset Preset { get; init; } = ParticleVfxPreset.DustMotes;

    [JsonPropertyName("emitter_shape")]
    public ParticleEmitterShape EmitterShape { get; init; } = ParticleEmitterShape.BoxVolume;

    [JsonPropertyName("render_shape")]
    public ParticleRenderShape RenderShape { get; init; } = ParticleRenderShape.SoftCircle;

    [JsonPropertyName("seed")]
    public int Seed { get; init; } = 1337;

    [JsonPropertyName("particle_count")]
    public int ParticleCount { get; init; } = 180;

    [JsonPropertyName("start_time_seconds")]
    public float StartTimeSeconds { get; init; } = 0.0f;

    [JsonPropertyName("end_time_seconds")]
    public float? EndTimeSeconds { get; init; } = null;

    [JsonPropertyName("loop")]
    public bool Loop { get; init; } = true;

    [JsonPropertyName("prewarm")]
    public bool Prewarm { get; init; } = true;

    [JsonPropertyName("emitter_size")]
    public SceneVec3 EmitterSize { get; init; } = new(4.0f, 2.6f, 4.0f);

    [JsonPropertyName("lifetime_seconds")]
    public float LifetimeSeconds { get; init; } = 4.5f;

    [JsonPropertyName("lifetime_randomness")]
    public float LifetimeRandomness { get; init; } = 0.35f;

    [JsonPropertyName("base_velocity")]
    public SceneVec3 BaseVelocity { get; init; } = new(0.0f, 0.08f, 0.0f);

    [JsonPropertyName("velocity_spread")]
    public float VelocitySpread { get; init; } = 0.16f;

    [JsonPropertyName("gravity")]
    public float Gravity { get; init; } = 0.0f;

    [JsonPropertyName("wind")]
    public SceneVec3 Wind { get; init; } = new(0.04f, 0.0f, 0.02f);

    [JsonPropertyName("turbulence_strength")]
    public float TurbulenceStrength { get; init; } = 0.22f;

    [JsonPropertyName("turbulence_frequency")]
    public float TurbulenceFrequency { get; init; } = 0.85f;

    [JsonPropertyName("particle_size")]
    public float ParticleSize { get; init; } = 0.055f;

    [JsonPropertyName("size_randomness")]
    public float SizeRandomness { get; init; } = 0.45f;

    [JsonPropertyName("start_scale")]
    public float StartScale { get; init; } = 0.7f;

    [JsonPropertyName("end_scale")]
    public float EndScale { get; init; } = 1.1f;

    [JsonPropertyName("stretch_factor")]
    public float StretchFactor { get; init; } = 1.0f;

    [JsonPropertyName("spin_speed_degrees")]
    public float SpinSpeedDegrees { get; init; } = 18.0f;

    [JsonPropertyName("start_color")]
    public SceneColor StartColor { get; init; } = new(1.0f, 0.94f, 0.78f, 0.85f);

    [JsonPropertyName("end_color")]
    public SceneColor EndColor { get; init; } = new(0.95f, 0.82f, 0.60f, 0.25f);

    [JsonPropertyName("opacity")]
    public float Opacity { get; init; } = 0.75f;

    [JsonPropertyName("emission_strength")]
    public float EmissionStrength { get; init; } = 1.15f;

    [JsonPropertyName("additive_blend")]
    public bool AdditiveBlend { get; init; } = true;

    [JsonPropertyName("fade_in_fraction")]
    public float FadeInFraction { get; init; } = 0.20f;

    [JsonPropertyName("fade_out_fraction")]
    public float FadeOutFraction { get; init; } = 0.25f;

    [JsonPropertyName("floor_collision")]
    public bool FloorCollision { get; init; } = false;

    [JsonPropertyName("floor_bounce")]
    public bool FloorBounce { get; init; } = false;

    [JsonPropertyName("floor_y")]
    public float FloorY { get; init; } = 0.0f;

    [JsonPropertyName("bounce_restitution")]
    public float BounceRestitution { get; init; } = 0.40f;

    public static ParticleEmitterSettings FromPreset(ParticleVfxPreset preset) => preset switch
    {
        ParticleVfxPreset.Rain => new ParticleEmitterSettings
        {
            Preset = ParticleVfxPreset.Rain,
            EmitterShape = ParticleEmitterShape.BoxVolume,
            RenderShape = ParticleRenderShape.VelocityStreak,
            Seed = 4021,
            ParticleCount = 650,
            StartTimeSeconds = 0.0f,
            EndTimeSeconds = null,
            Loop = true,
            Prewarm = true,
            EmitterSize = new SceneVec3(6.5f, 4.8f, 6.5f),
            LifetimeSeconds = 0.75f,
            LifetimeRandomness = 0.20f,
            BaseVelocity = new SceneVec3(0.45f, -9.8f, 0.15f),
            VelocitySpread = 0.35f,
            Gravity = -2.2f,
            Wind = new SceneVec3(0.55f, 0.0f, 0.12f),
            TurbulenceStrength = 0.02f,
            TurbulenceFrequency = 1.0f,
            ParticleSize = 0.018f,
            SizeRandomness = 0.25f,
            StartScale = 1.0f,
            EndScale = 1.0f,
            StretchFactor = 11.0f,
            SpinSpeedDegrees = 0.0f,
            StartColor = new SceneColor(0.76f, 0.88f, 1.0f, 0.72f),
            EndColor = new SceneColor(0.68f, 0.82f, 0.98f, 0.45f),
            Opacity = 0.68f,
            EmissionStrength = 0.35f,
            AdditiveBlend = false,
            FadeInFraction = 0.08f,
            FadeOutFraction = 0.12f,
            FloorCollision = true,
            FloorBounce = false,
            FloorY = 0.0f,
            BounceRestitution = 0.0f
        },
        ParticleVfxPreset.Snow => new ParticleEmitterSettings
        {
            Preset = ParticleVfxPreset.Snow,
            EmitterShape = ParticleEmitterShape.BoxVolume,
            RenderShape = ParticleRenderShape.SoftCircle,
            Seed = 5109,
            ParticleCount = 420,
            StartTimeSeconds = 0.0f,
            EndTimeSeconds = null,
            Loop = true,
            Prewarm = true,
            EmitterSize = new SceneVec3(6.5f, 4.6f, 6.5f),
            LifetimeSeconds = 5.6f,
            LifetimeRandomness = 0.30f,
            BaseVelocity = new SceneVec3(0.08f, -0.85f, 0.04f),
            VelocitySpread = 0.18f,
            Gravity = -0.05f,
            Wind = new SceneVec3(0.18f, 0.0f, 0.08f),
            TurbulenceStrength = 0.38f,
            TurbulenceFrequency = 1.25f,
            ParticleSize = 0.042f,
            SizeRandomness = 0.50f,
            StartScale = 0.85f,
            EndScale = 1.0f,
            StretchFactor = 1.0f,
            SpinSpeedDegrees = 24.0f,
            StartColor = new SceneColor(0.95f, 0.98f, 1.0f, 0.95f),
            EndColor = new SceneColor(0.86f, 0.93f, 1.0f, 0.78f),
            Opacity = 0.88f,
            EmissionStrength = 0.45f,
            AdditiveBlend = false,
            FadeInFraction = 0.12f,
            FadeOutFraction = 0.18f,
            FloorCollision = true,
            FloorBounce = false,
            FloorY = 0.0f,
            BounceRestitution = 0.0f
        },
        ParticleVfxPreset.Sparks => new ParticleEmitterSettings
        {
            Preset = ParticleVfxPreset.Sparks,
            EmitterShape = ParticleEmitterShape.ConeBurst,
            RenderShape = ParticleRenderShape.VelocityStreak,
            Seed = 7741,
            ParticleCount = 240,
            StartTimeSeconds = 0.0f,
            EndTimeSeconds = null,
            Loop = true,
            Prewarm = true,
            EmitterSize = new SceneVec3(0.45f, 0.25f, 0.45f),
            LifetimeSeconds = 1.35f,
            LifetimeRandomness = 0.45f,
            BaseVelocity = new SceneVec3(0.0f, 3.6f, 0.0f),
            VelocitySpread = 2.4f,
            Gravity = -7.8f,
            Wind = new SceneVec3(0.25f, 0.0f, 0.0f),
            TurbulenceStrength = 0.14f,
            TurbulenceFrequency = 3.2f,
            ParticleSize = 0.022f,
            SizeRandomness = 0.45f,
            StartScale = 1.15f,
            EndScale = 0.35f,
            StretchFactor = 5.5f,
            SpinSpeedDegrees = 0.0f,
            StartColor = new SceneColor(1.0f, 0.96f, 0.72f, 1.0f),
            EndColor = new SceneColor(1.0f, 0.34f, 0.06f, 0.85f),
            Opacity = 0.96f,
            EmissionStrength = 3.4f,
            AdditiveBlend = true,
            FadeInFraction = 0.05f,
            FadeOutFraction = 0.35f,
            FloorCollision = true,
            FloorBounce = true,
            FloorY = 0.0f,
            BounceRestitution = 0.42f
        },
        ParticleVfxPreset.FogSmokeCards => new ParticleEmitterSettings
        {
            Preset = ParticleVfxPreset.FogSmokeCards,
            EmitterShape = ParticleEmitterShape.BoxVolume,
            RenderShape = ParticleRenderShape.SmokePuff,
            Seed = 9083,
            ParticleCount = 56,
            StartTimeSeconds = 0.0f,
            EndTimeSeconds = null,
            Loop = true,
            Prewarm = true,
            EmitterSize = new SceneVec3(5.2f, 0.9f, 5.2f),
            LifetimeSeconds = 7.5f,
            LifetimeRandomness = 0.30f,
            BaseVelocity = new SceneVec3(0.16f, 0.22f, 0.06f),
            VelocitySpread = 0.12f,
            Gravity = 0.02f,
            Wind = new SceneVec3(0.14f, 0.0f, 0.05f),
            TurbulenceStrength = 0.24f,
            TurbulenceFrequency = 0.45f,
            ParticleSize = 1.35f,
            SizeRandomness = 0.35f,
            StartScale = 0.65f,
            EndScale = 1.65f,
            StretchFactor = 1.0f,
            SpinSpeedDegrees = 10.0f,
            StartColor = new SceneColor(0.84f, 0.88f, 0.94f, 0.42f),
            EndColor = new SceneColor(0.74f, 0.80f, 0.88f, 0.16f),
            Opacity = 0.38f,
            EmissionStrength = 0.08f,
            AdditiveBlend = false,
            FadeInFraction = 0.28f,
            FadeOutFraction = 0.38f,
            FloorCollision = false,
            FloorBounce = false,
            FloorY = 0.0f,
            BounceRestitution = 0.0f
        },
        _ => new ParticleEmitterSettings
        {
            Preset = ParticleVfxPreset.DustMotes
        }
    };

    public IReadOnlyList<string> Validate(string? propId = null)
    {
        var prefix = string.IsNullOrWhiteSpace(propId) ? "ParticleEmitter" : $"SceneProp '{propId}' particle_emitter";
        var errors = new List<string>();
        if (ParticleCount < MinParticleCount || ParticleCount > MaxParticleCount)
            errors.Add($"{prefix}.particle_count must be in [{MinParticleCount}, {MaxParticleCount}].");
        if (!float.IsFinite(StartTimeSeconds) || StartTimeSeconds < 0f)
            errors.Add($"{prefix}.start_time_seconds must be >= 0.");
        if (EndTimeSeconds is float end && (!float.IsFinite(end) || end < StartTimeSeconds))
            errors.Add($"{prefix}.end_time_seconds must be >= start_time_seconds.");
        if (!float.IsFinite(LifetimeSeconds) || LifetimeSeconds <= 0.02f || LifetimeSeconds > 120f)
            errors.Add($"{prefix}.lifetime_seconds must be in (0.02, 120].");
        if (!float.IsFinite(ParticleSize) || ParticleSize <= 0.001f || ParticleSize > 20f)
            errors.Add($"{prefix}.particle_size must be in (0.001, 20].");
        if (!float.IsFinite(Opacity) || Opacity < 0f || Opacity > 1f)
            errors.Add($"{prefix}.opacity must be in [0, 1].");
        if (!float.IsFinite(EmissionStrength) || EmissionStrength < 0f || EmissionStrength > 20f)
            errors.Add($"{prefix}.emission_strength must be in [0, 20].");
        if (!float.IsFinite(StretchFactor) || StretchFactor < 0.2f || StretchFactor > 30f)
            errors.Add($"{prefix}.stretch_factor must be in [0.2, 30].");
        return errors;
    }
}

/// <summary>
/// Evaluated single particle state in emitter-local space at an explicit timeline timestamp.
/// </summary>
public readonly record struct EvaluatedParticle(
    int ParticleIndex,
    Vector3 LocalPosition,
    Vector3 LocalVelocity,
    float Size,
    float StretchFactor,
    float RollRadians,
    SceneColor Color,
    float NormalizedAge);

/// <summary>
/// Pure-C# closed-form deterministic particle evaluator.
/// Computes particle positions, velocities, floor collisions/bounces, size curves, and fade colors
/// purely as a function of <c>(settings, timeSeconds)</c> — guaranteeing identical forward/backward
/// scrubbing, interactive playback, Godot rendering, 3D export, and Blender Cycles parity.
/// </summary>
public static class ParticleVfxEvaluator
{
    public static int Evaluate(
        ParticleEmitterSettings settings,
        float timeSeconds,
        List<EvaluatedParticle> output)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(output);

        output.Clear();
        if (!float.IsFinite(timeSeconds))
            timeSeconds = 0f;

        var count = Math.Clamp(settings.ParticleCount, ParticleEmitterSettings.MinParticleCount, ParticleEmitterSettings.MaxParticleCount);
        var startTime = MathF.Max(0f, float.IsFinite(settings.StartTimeSeconds) ? settings.StartTimeSeconds : 0f);
        var endTime = settings.EndTimeSeconds is float e && float.IsFinite(e) ? MathF.Max(startTime, e) : (float?)null;
        var elapsed = timeSeconds - startTime;

        // Before emitter starts, nothing is visible.
        if (elapsed < 0f)
            return 0;

        var baseLifetime = Math.Clamp(float.IsFinite(settings.LifetimeSeconds) ? settings.LifetimeSeconds : 2f, 0.05f, 120f);
        var lifeRand = Math.Clamp(float.IsFinite(settings.LifetimeRandomness) ? settings.LifetimeRandomness : 0f, 0f, 0.85f);
        var sizeBase = Math.Clamp(float.IsFinite(settings.ParticleSize) ? settings.ParticleSize : 0.05f, 0.002f, 20f);
        var sizeRand = Math.Clamp(float.IsFinite(settings.SizeRandomness) ? settings.SizeRandomness : 0f, 0f, 0.9f);
        var startScale = Math.Clamp(float.IsFinite(settings.StartScale) ? settings.StartScale : 1f, 0.05f, 5f);
        var endScale = Math.Clamp(float.IsFinite(settings.EndScale) ? settings.EndScale : 1f, 0.05f, 5f);
        var stretch = Math.Clamp(float.IsFinite(settings.StretchFactor) ? settings.StretchFactor : 1f, 0.2f, 30f);
        var opacity = Math.Clamp(float.IsFinite(settings.Opacity) ? settings.Opacity : 1f, 0f, 1f);
        var fadeInFrac = Math.Clamp(float.IsFinite(settings.FadeInFraction) ? settings.FadeInFraction : 0.1f, 0f, 0.5f);
        var fadeOutFrac = Math.Clamp(float.IsFinite(settings.FadeOutFraction) ? settings.FadeOutFraction : 0.2f, 0f, 0.5f);

        var ex = Math.Clamp(float.IsFinite(settings.EmitterSize.X) ? settings.EmitterSize.X : 2f, 0.02f, 80f);
        var ey = Math.Clamp(float.IsFinite(settings.EmitterSize.Y) ? settings.EmitterSize.Y : 2f, 0.02f, 80f);
        var ez = Math.Clamp(float.IsFinite(settings.EmitterSize.Z) ? settings.EmitterSize.Z : 2f, 0.02f, 80f);

        var baseVel = new Vector3(
            Sanitize(settings.BaseVelocity.X),
            Sanitize(settings.BaseVelocity.Y),
            Sanitize(settings.BaseVelocity.Z));
        var spread = MathF.Max(0f, Sanitize(settings.VelocitySpread));
        var accel = new Vector3(
            Sanitize(settings.Wind.X),
            Sanitize(settings.Gravity) + Sanitize(settings.Wind.Y),
            Sanitize(settings.Wind.Z));

        var turbStr = MathF.Max(0f, Sanitize(settings.TurbulenceStrength));
        var turbFreq = Math.Clamp(Sanitize(settings.TurbulenceFrequency, 1f), 0.05f, 20f);
        var spinRadPerSec = Sanitize(settings.SpinSpeedDegrees) * (MathF.PI / 180f);
        var floorY = Sanitize(settings.FloorY);
        var restitution = Math.Clamp(Sanitize(settings.BounceRestitution, 0.4f), 0f, 0.95f);

        var seedU = unchecked((uint)settings.Seed);
        if (output.Capacity < count)
            output.Capacity = count;

        for (var i = 0; i < count; i++)
        {
            var idxU = unchecked((uint)i);

            // Stagger each particle's spawn phase uniformly + small deterministic jitter across [0, 1).
            var jitterPhase = Hash01(seedU, idxU, 0u);
            var phase = ((i + jitterPhase) / count) % 1.0f;

            // Compute lifetime and active cycle.
            var lifeFactor = 1.0f + ((Hash01(seedU, idxU, 1u) * 2f - 1f) * lifeRand);
            var lifetime = MathF.Max(0.05f, baseLifetime * lifeFactor);

            float age;
            uint cycle;

            if (settings.Loop)
            {
                var shifted = settings.Prewarm
                    ? elapsed + (phase * lifetime)
                    : elapsed - (phase * lifetime);
                if (shifted < 0f)
                    continue;

                var cycleIndex = (int)MathF.Floor(shifted / lifetime);
                age = shifted - (cycleIndex * lifetime);
                cycle = unchecked((uint)(cycleIndex + 1024));

                // If EndTimeSeconds is set, suppress cycles whose spawn time occurred after EndTimeSeconds.
                if (endTime.HasValue)
                {
                    var spawnTime = timeSeconds - age;
                    if (spawnTime > endTime.Value + 1e-4f)
                        continue;
                }
            }
            else
            {
                // One-shot emission spread across [startTime, startTime + min(lifetime, emissionSpan)]
                var spawnOffset = settings.Prewarm ? 0f : phase * MathF.Min(lifetime * 0.5f, 1.5f);
                var spawnTime = startTime + spawnOffset;
                if (endTime.HasValue && spawnTime > endTime.Value + 1e-4f)
                    continue;

                age = timeSeconds - spawnTime;
                if (age < 0f || age > lifetime)
                    continue;

                cycle = 0u;
            }

            var normAge = Math.Clamp(age / lifetime, 0f, 1f);

            // Per-cycle seeded spawn attributes so looped particles appear freshly randomized each cycle.
            var r0 = Hash01(seedU, idxU, cycle * 17u + 3u);
            var r1 = Hash01(seedU, idxU, cycle * 17u + 4u);
            var r2 = Hash01(seedU, idxU, cycle * 17u + 5u);
            var r3 = Hash01(seedU, idxU, cycle * 17u + 6u);
            var r4 = Hash01(seedU, idxU, cycle * 17u + 7u);
            var r5 = Hash01(seedU, idxU, cycle * 17u + 8u);
            var r6 = Hash01(seedU, idxU, cycle * 17u + 9u);
            var r7 = Hash01(seedU, idxU, cycle * 17u + 10u);

            var spawnPos = SampleSpawnPosition(settings.EmitterShape, ex, ey, ez, r0, r1, r2);
            var randDir = SampleUnitSphere(r3, r4);
            var v0 = settings.EmitterShape == ParticleEmitterShape.ConeBurst
                ? SampleConeVelocity(baseVel, spread, r3, r4, r5)
                : baseVel + (randDir * (spread * (0.35f + (0.65f * r5))));

            // Closed-form ballistic integration: p = p0 + v0*t + 0.5*a*t^2
            var pos = spawnPos + (v0 * age) + (0.5f * accel * (age * age));
            var vel = v0 + (accel * age);

            // Smooth deterministic sinusoidal 3D turbulence (zero drift).
            if (turbStr > 1e-5f)
            {
                var phX = r6 * MathF.Tau;
                var phY = r7 * MathF.Tau;
                var phZ = (r6 + r7) * MathF.PI;
                var w = turbFreq * MathF.Tau;
                var wt = w * age;

                // Damp turbulence near t=0 so particles launch smoothly from spawn point.
                var ramp = MathF.Min(1f, age / 0.25f);
                var dx = MathF.Sin(wt + phX) * turbStr * ramp;
                var dy = MathF.Cos(wt * 0.83f + phY) * (turbStr * 0.45f) * ramp;
                var dz = MathF.Cos(wt * 0.91f + phZ) * turbStr * ramp;
                pos += new Vector3(dx, dy, dz);
                vel += new Vector3(
                    MathF.Cos(wt + phX) * turbStr * w * 0.15f,
                    -MathF.Sin(wt * 0.83f + phY) * turbStr * w * 0.08f,
                    -MathF.Sin(wt * 0.91f + phZ) * turbStr * w * 0.15f);
            }

            // Analytical floor collision / bounce (e.g., rain kill at Y=0, sparks bounce on studio floor).
            if (settings.FloorCollision && pos.Y < floorY)
            {
                if (!settings.FloorBounce || restitution <= 0.01f)
                {
                    // Rain / snow disappears cleanly on floor contact.
                    continue;
                }

                // Solve first impact time tHit where spawnPos.Y + v0.Y*t + 0.5*accel.Y*t^2 = floorY
                if (TrySolveFirstFloorImpact(spawnPos.Y, v0.Y, accel.Y, floorY, age, out var tHit))
                {
                    var rem = age - tHit;
                    var vImpactY = v0.Y + (accel.Y * tHit);
                    var vAfterY = MathF.Abs(vImpactY) * restitution;
                    var hitX = spawnPos.X + (v0.X * tHit) + (0.5f * accel.X * tHit * tHit);
                    var hitZ = spawnPos.Z + (v0.Z * tHit) + (0.5f * accel.Z * tHit * tHit);
                    var vAfterX = (v0.X + (accel.X * tHit)) * 0.72f;
                    var vAfterZ = (v0.Z + (accel.Z * tHit)) * 0.72f;

                    var yBounce = floorY + (vAfterY * rem) + (0.5f * accel.Y * rem * rem);
                    var vyBounce = vAfterY + (accel.Y * rem);
                    if (yBounce < floorY)
                    {
                        yBounce = floorY + 0.004f;
                        vyBounce = 0f;
                    }

                    pos = new Vector3(
                        hitX + (vAfterX * rem) + (0.5f * accel.X * rem * rem),
                        yBounce,
                        hitZ + (vAfterZ * rem) + (0.5f * accel.Z * rem * rem));
                    vel = new Vector3(
                        vAfterX + (accel.X * rem),
                        vyBounce,
                        vAfterZ + (accel.Z * rem));
                }
                else
                {
                    pos = new Vector3(pos.X, floorY + 0.004f, pos.Z);
                    vel = new Vector3(vel.X * 0.6f, MathF.Abs(vel.Y) * restitution, vel.Z * 0.6f);
                }
            }

            // Smooth alpha fade envelope
            var fadeIn = fadeInFrac > 1e-4f ? SmoothStep(0f, fadeInFrac, normAge) : 1f;
            var fadeOut = fadeOutFrac > 1e-4f ? 1f - SmoothStep(1f - fadeOutFrac, 1f, normAge) : 1f;
            var lifeAlpha = fadeIn * fadeOut;
            if (lifeAlpha <= 0.003f)
                continue;

            var color = LerpColor(settings.StartColor, settings.EndColor, normAge);
            var finalAlpha = Math.Clamp(color.A * lifeAlpha * opacity, 0f, 1f);
            if (finalAlpha <= 0.003f)
                continue;

            var sizeFactor = 1.0f + ((r6 * 2f - 1f) * sizeRand);
            var scaleCurve = startScale + ((endScale - startScale) * normAge);
            var finalSize = MathF.Max(0.002f, sizeBase * sizeFactor * scaleCurve);

            var spinDir = r7 >= 0.5f ? 1f : -1f;
            var roll = (r6 * MathF.Tau) + (spinRadPerSec * spinDir * age);

            output.Add(new EvaluatedParticle(
                ParticleIndex: i,
                LocalPosition: pos,
                LocalVelocity: vel,
                Size: finalSize,
                StretchFactor: stretch,
                RollRadians: roll,
                Color: new SceneColor(color.R, color.G, color.B, finalAlpha),
                NormalizedAge: normAge));
        }

        return output.Count;
    }

    /// <summary>
    /// Computes the conservative local bounding box of the emitter volume for viewport picking and selection highlights.
    /// </summary>
    public static (SceneVec3 Min, SceneVec3 Max) ComputeEmitterLocalBounds(ParticleEmitterSettings settings)
    {
        var sx = Math.Clamp(Sanitize(settings.EmitterSize.X, 2f), 0.2f, 80f);
        var sy = Math.Clamp(Sanitize(settings.EmitterSize.Y, 2f), 0.2f, 80f);
        var sz = Math.Clamp(Sanitize(settings.EmitterSize.Z, 2f), 0.2f, 80f);

        return (
            new SceneVec3(-sx * 0.5f, 0f, -sz * 0.5f),
            new SceneVec3(sx * 0.5f, sy, sz * 0.5f));
    }

    private static Vector3 SampleSpawnPosition(
        ParticleEmitterShape shape,
        float ex,
        float ey,
        float ez,
        float r0,
        float r1,
        float r2)
    {
        switch (shape)
        {
            case ParticleEmitterShape.SphereVolume:
            {
                var dir = SampleUnitSphere(r0, r1);
                var radiusScale = MathF.Cbrt(Math.Clamp(r2, 0f, 1f));
                return new Vector3(
                    dir.X * (ex * 0.5f) * radiusScale,
                    (ey * 0.5f) + (dir.Y * (ey * 0.5f) * radiusScale),
                    dir.Z * (ez * 0.5f) * radiusScale);
            }
            case ParticleEmitterShape.ConeBurst:
            {
                var angle = r0 * MathF.Tau;
                var rad = MathF.Sqrt(Math.Clamp(r1, 0f, 1f));
                return new Vector3(
                    MathF.Cos(angle) * (ex * 0.5f) * rad,
                    r2 * (ey * 0.4f),
                    MathF.Sin(angle) * (ez * 0.5f) * rad);
            }
            default:
                return new Vector3(
                    (r0 - 0.5f) * ex,
                    r1 * ey,
                    (r2 - 0.5f) * ez);
        }
    }

    private static Vector3 SampleConeVelocity(Vector3 baseVel, float spread, float r0, float r1, float r2)
    {
        var angle = r0 * MathF.Tau;
        var radial = MathF.Sqrt(Math.Clamp(r1, 0f, 1f)) * spread;
        var speedBoost = 0.65f + (0.70f * r2);
        return new Vector3(
            baseVel.X + (MathF.Cos(angle) * radial),
            baseVel.Y * speedBoost,
            baseVel.Z + (MathF.Sin(angle) * radial));
    }

    private static Vector3 SampleUnitSphere(float u, float v)
    {
        var z = (u * 2f) - 1f;
        var theta = v * MathF.Tau;
        var r = MathF.Sqrt(MathF.Max(0f, 1f - (z * z)));
        return new Vector3(r * MathF.Cos(theta), z, r * MathF.Sin(theta));
    }

    private static bool TrySolveFirstFloorImpact(
        float y0,
        float vy0,
        float ay,
        float floorY,
        float maxT,
        out float tHit)
    {
        tHit = 0f;
        if (y0 <= floorY)
            return false;

        var c = y0 - floorY;
        if (MathF.Abs(ay) < 1e-4f)
        {
            if (vy0 >= -1e-4f)
                return false;
            var t = -c / vy0;
            if (t >= 0f && t <= maxT)
            {
                tHit = t;
                return true;
            }

            return false;
        }

        // 0.5*ay*t^2 + vy0*t + c = 0
        var a = 0.5f * ay;
        var disc = (vy0 * vy0) - (4f * a * c);
        if (disc < 0f)
            return false;

        var sqrtD = MathF.Sqrt(disc);
        var t1 = (-vy0 - sqrtD) / (2f * a);
        var t2 = (-vy0 + sqrtD) / (2f * a);

        var best = float.PositiveInfinity;
        if (t1 >= 0f && t1 <= maxT)
            best = MathF.Min(best, t1);
        if (t2 >= 0f && t2 <= maxT)
            best = MathF.Min(best, t2);

        if (float.IsFinite(best))
        {
            tHit = best;
            return true;
        }

        return false;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        if (edge1 <= edge0)
            return x >= edge1 ? 1f : 0f;
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    private static SceneColor LerpColor(SceneColor a, SceneColor b, float t) => new(
        a.R + ((b.R - a.R) * t),
        a.G + ((b.G - a.G) * t),
        a.B + ((b.B - a.B) * t),
        a.A + ((b.A - a.A) * t));

    private static float Sanitize(float value, float fallback = 0f) =>
        float.IsFinite(value) ? value : fallback;

    /// <summary>
    /// Deterministic SplitMix32 hash mapped to <c>[0, 1)</c>.
    /// </summary>
    public static float Hash01(uint seed, uint index, uint channel)
    {
        var h = seed ^ (index * 0x9E3779B9u) ^ (channel * 0x85EBCA6Bu);
        h ^= h >> 16;
        h *= 0x7FEB352Du;
        h ^= h >> 15;
        h *= 0x846CA68Bu;
        h ^= h >> 16;
        return (h & 0x00FFFFFFu) / 16777216.0f;
    }
}
