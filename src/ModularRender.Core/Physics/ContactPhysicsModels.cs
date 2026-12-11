using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Physics;

/// <summary>
/// Controls how a character responds to multi-character capsule/limb collisions and strikes
/// during deterministic coupled contact physics simulation.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContactPhysicsReactionMode
{
    /// <summary>
    /// Three-tier response: soft bump/collision avoidance at low speeds, localized active-ragdoll
    /// recoil with smooth recovery for medium hits, and automatic full XPBD ragdoll knockdown
    /// above <see cref="CharacterContactPhysicsSettings.KnockdownImpulseThreshold"/>.
    /// </summary>
    [JsonStringEnumMemberName("three_tier")]
    ThreeTier,

    /// <summary>
    /// Soft bump avoidance and localized active-ragdoll recoil with smooth recovery; never collapses
    /// into a full knockdown ragdoll from contacts.
    /// </summary>
    [JsonStringEnumMemberName("active_recoil_only")]
    ActiveRecoilOnly,

    /// <summary>
    /// Immediately collapses into full XPBD ragdoll on any contact exceeding
    /// <see cref="CharacterContactPhysicsSettings.RecoilSpeedThreshold"/>.
    /// </summary>
    [JsonStringEnumMemberName("full_ragdoll_on_impact")]
    FullRagdollOnImpact,

    /// <summary>
    /// Drives strikes, shoves, and collisions into other characters while remaining strictly on
    /// its own underlying animation (immovable striker).
    /// </summary>
    [JsonStringEnumMemberName("kinematic_only")]
    KinematicOnly
}

/// <summary>
/// Anatomical region of a character struck during a character-to-character contact event.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContactBodyRegion
{
    [JsonStringEnumMemberName("full_body")]
    FullBody,

    [JsonStringEnumMemberName("head")]
    Head,

    [JsonStringEnumMemberName("torso")]
    Torso,

    [JsonStringEnumMemberName("hips")]
    Hips,

    [JsonStringEnumMemberName("left_arm")]
    LeftArm,

    [JsonStringEnumMemberName("right_arm")]
    RightArm,

    [JsonStringEnumMemberName("left_leg")]
    LeftLeg,

    [JsonStringEnumMemberName("right_leg")]
    RightLeg
}

/// <summary>
/// Tier of physical reaction triggered by a character-to-character contact impact.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContactReactionKind
{
    [JsonStringEnumMemberName("bump")]
    Bump,

    [JsonStringEnumMemberName("active_recoil")]
    ActiveRecoil,

    [JsonStringEnumMemberName("knockdown")]
    Knockdown
}

/// <summary>
/// Per-character deterministic character-to-character contact physics configuration persisted on
/// <see cref="CharacterTrack"/> (enabling punches, kicks, shoves, tackles, shoulder bumps, and
/// coupled collision avoidance during baked simulation).
/// </summary>
public sealed record CharacterContactPhysicsSettings
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; }

    [JsonPropertyName("reaction_mode")]
    public ContactPhysicsReactionMode ReactionMode { get; init; } = ContactPhysicsReactionMode.ThreeTier;

    [JsonPropertyName("mass_kg")]
    public float MassKg { get; init; } = 70.0f;

    /// <summary>
    /// Scales impulse velocity transferred by this character's limbs/body into struck targets.
    /// </summary>
    [JsonPropertyName("impact_multiplier")]
    public float ImpactMultiplier { get; init; } = 1.25f;

    /// <summary>
    /// Minimum relative closing speed (m/s) required to trigger a localized active-ragdoll recoil.
    /// Lower-speed overlaps produce soft bump separation and collision avoidance.
    /// </summary>
    [JsonPropertyName("recoil_speed_threshold")]
    public float RecoilSpeedThreshold { get; init; } = 1.35f;

    /// <summary>
    /// Minimum effective velocity transfer (m/s) required to knock this character into full XPBD ragdoll
    /// when <see cref="ReactionMode"/> is <see cref="ContactPhysicsReactionMode.ThreeTier"/>.
    /// </summary>
    [JsonPropertyName("knockdown_impulse_threshold")]
    public float KnockdownImpulseThreshold { get; init; } = 3.20f;

    /// <summary>
    /// Active-ragdoll muscle stiffness during localized recoil (<c>0.05..1.0</c>).
    /// Higher values snap back faster; lower values produce looser stagger/flinch reactions.
    /// </summary>
    [JsonPropertyName("recoil_muscle_stiffness")]
    public float RecoilMuscleStiffness { get; init; } = 0.60f;

    /// <summary>
    /// Duration (seconds) over which a bump, localized recoil, or bounded knockdown smoothly
    /// recovers back to the underlying skeletal animation.
    /// </summary>
    [JsonPropertyName("recovery_seconds")]
    public float RecoverySeconds { get; init; } = 0.70f;

    /// <summary>
    /// When <see langword="true"/>, a contact-triggered knockdown stays simulated until the end
    /// of the timeline; when <see langword="false"/>, it recovers smoothly after
    /// <see cref="KnockdownDurationSeconds"/>.
    /// </summary>
    [JsonPropertyName("hold_knockdown_until_end")]
    public bool HoldKnockdownUntilEnd { get; init; } = true;

    [JsonPropertyName("knockdown_duration_seconds")]
    public float KnockdownDurationSeconds { get; init; } = 2.50f;

    /// <summary>
    /// When <see langword="true"/>, suppresses contact collisions between paired characters while
    /// a <see cref="MultiCharacterSyncGroup"/> is actively binding them together (e.g. Hand-Hold Walk).
    /// </summary>
    [JsonPropertyName("ignore_synced_partners")]
    public bool IgnoreSyncedPartners { get; init; } = true;

    [JsonPropertyName("simulation_fps")]
    public int SimulationFps { get; init; } = 60;

    [JsonPropertyName("sub_steps")]
    public int SubSteps { get; init; } = 4;

    [JsonPropertyName("collide_with_floor")]
    public bool CollideWithFloor { get; init; } = true;

    [JsonPropertyName("floor_height")]
    public float FloorHeight { get; init; }

    [JsonPropertyName("collide_with_props")]
    public bool CollideWithProps { get; init; } = true;

    [JsonPropertyName("collide_with_scenery")]
    public bool CollideWithScenery { get; init; } = true;

    [JsonPropertyName("self_collision")]
    public bool SelfCollision { get; init; } = true;

    public IReadOnlyList<string> Validate(string characterTrackId)
    {
        var errors = new List<string>();
        if (!float.IsFinite(MassKg) || MassKg < 15f || MassKg > 300f)
            errors.Add($"CharacterTrack '{characterTrackId}' contact_physics.mass_kg must be in [15, 300].");
        if (!float.IsFinite(ImpactMultiplier) || ImpactMultiplier < 0.1f || ImpactMultiplier > 5f)
            errors.Add($"CharacterTrack '{characterTrackId}' contact_physics.impact_multiplier must be in [0.1, 5].");
        if (!float.IsFinite(RecoilSpeedThreshold) || RecoilSpeedThreshold < 0.1f || RecoilSpeedThreshold > 15f)
            errors.Add($"CharacterTrack '{characterTrackId}' contact_physics.recoil_speed_threshold must be in [0.1, 15].");
        if (!float.IsFinite(KnockdownImpulseThreshold) || KnockdownImpulseThreshold < 0.3f || KnockdownImpulseThreshold > 25f)
            errors.Add($"CharacterTrack '{characterTrackId}' contact_physics.knockdown_impulse_threshold must be in [0.3, 25].");
        if (!float.IsFinite(RecoilMuscleStiffness) || RecoilMuscleStiffness < 0.05f || RecoilMuscleStiffness > 1f)
            errors.Add($"CharacterTrack '{characterTrackId}' contact_physics.recoil_muscle_stiffness must be in [0.05, 1].");
        if (!float.IsFinite(RecoverySeconds) || RecoverySeconds < 0.1f || RecoverySeconds > 5f)
            errors.Add($"CharacterTrack '{characterTrackId}' contact_physics.recovery_seconds must be in [0.1, 5].");
        if (!float.IsFinite(KnockdownDurationSeconds) || KnockdownDurationSeconds < 0.25f || KnockdownDurationSeconds > 20f)
            errors.Add($"CharacterTrack '{characterTrackId}' contact_physics.knockdown_duration_seconds must be in [0.25, 20].");
        if (SimulationFps < 24 || SimulationFps > 120)
            errors.Add($"CharacterTrack '{characterTrackId}' contact_physics.simulation_fps must be in [24, 120].");
        if (SubSteps < 1 || SubSteps > 12)
            errors.Add($"CharacterTrack '{characterTrackId}' contact_physics.sub_steps must be in [1, 12].");
        if (!float.IsFinite(FloorHeight))
            errors.Add($"CharacterTrack '{characterTrackId}' contact_physics.floor_height must be finite.");
        return errors;
    }

    public string ComputeFingerprint()
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "en={0};rm={1};m={2:F2};im={3:F3};rs={4:F3};kd={5:F3};ms={6:F3};rec={7:F3};hkd={8};kdd={9:F3};isp={10};fps={11};sub={12};cf={13};fh={14:F3};cp={15};cs={16};sc={17}",
            Enabled ? 1 : 0,
            (int)ReactionMode,
            MassKg,
            ImpactMultiplier,
            RecoilSpeedThreshold,
            KnockdownImpulseThreshold,
            RecoilMuscleStiffness,
            RecoverySeconds,
            HoldKnockdownUntilEnd ? 1 : 0,
            KnockdownDurationSeconds,
            IgnoreSyncedPartners ? 1 : 0,
            SimulationFps,
            SubSteps,
            CollideWithFloor ? 1 : 0,
            FloorHeight,
            CollideWithProps ? 1 : 0,
            CollideWithScenery ? 1 : 0,
            SelfCollision ? 1 : 0);
    }
}

/// <summary>
/// Recorded character-to-character collision/strike impact emitted by <see cref="MultiCharacterContactSolver"/>
/// for Timeline markers, Diagnostics, and Inspector summaries.
/// </summary>
public sealed record ContactImpactEvent(
    float TimeSeconds,
    string StrikerTrackId,
    string ReceiverTrackId,
    ContactBodyRegion ReceiverRegion,
    ContactReactionKind ReactionKind,
    float ClosingSpeedMetersPerSecond,
    float TransferredDeltaV,
    SceneVec3 WorldContactPoint,
    SceneVec3 ImpactDirection);

/// <summary>
/// Full-timeline baked pose track for a single character produced by <see cref="MultiCharacterContactSolver"/>,
/// pairing a <see cref="BakedBonePoseCache"/> with per-frame blend weights (<c>0</c> = pure animated pose,
/// <c>0..1</c> = active recoil/bump/recovery blend, <c>1</c> = full ragdoll / active contact).
/// </summary>
public sealed class CoupledCharacterBakedTrack
{
    private readonly float[] _frameWeights;

    public CoupledCharacterBakedTrack(BakedBonePoseCache cache, float[] frameWeights)
    {
        Cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _frameWeights = frameWeights ?? throw new ArgumentNullException(nameof(frameWeights));
        if (frameWeights.Length != cache.FrameCount)
            throw new ArgumentException($"Expected {cache.FrameCount} frame weights, got {frameWeights.Length}.", nameof(frameWeights));
    }

    public BakedBonePoseCache Cache { get; }

    public float SampleBlendWeight(float timeSeconds)
    {
        var count = _frameWeights.Length;
        if (count == 0)
            return 0f;

        var clampedTime = MathF.Max(0f, float.IsFinite(timeSeconds) ? timeSeconds - Cache.StartTimeSeconds : 0f);
        var exactFrame = clampedTime * Cache.SampleFps;
        var frameA = Math.Clamp((int)MathF.Floor(exactFrame), 0, count - 1);
        var frameB = Math.Clamp(frameA + 1, 0, count - 1);
        var alpha = frameA == frameB ? 0f : Math.Clamp(exactFrame - frameA, 0f, 1f);
        return _frameWeights[frameA] + ((_frameWeights[frameB] - _frameWeights[frameA]) * alpha);
    }
}

/// <summary>
/// Complete deterministic output of a coupled multi-character contact &amp; ragdoll simulation pass.
/// </summary>
public sealed class CoupledCharacterBakeResult
{
    public static CoupledCharacterBakeResult Empty { get; } = new(
        string.Empty,
        new Dictionary<string, CoupledCharacterBakedTrack>(StringComparer.Ordinal),
        []);

    public CoupledCharacterBakeResult(
        string cacheKey,
        IReadOnlyDictionary<string, CoupledCharacterBakedTrack> tracksByCharacterId,
        IReadOnlyList<ContactImpactEvent> impactEvents)
    {
        CacheKey = cacheKey ?? string.Empty;
        TracksByCharacterId = tracksByCharacterId ?? new Dictionary<string, CoupledCharacterBakedTrack>(StringComparer.Ordinal);
        ImpactEvents = impactEvents ?? [];
    }

    public string CacheKey { get; }
    public IReadOnlyDictionary<string, CoupledCharacterBakedTrack> TracksByCharacterId { get; }
    public IReadOnlyList<ContactImpactEvent> ImpactEvents { get; }
}
