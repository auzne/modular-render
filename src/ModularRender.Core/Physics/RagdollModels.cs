using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json.Serialization;
using ModularRender.Core.Interactions;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Physics;

/// <summary>
/// Body region receiving an optional knockback impulse at the start of a <see cref="CharacterRagdollSpan"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RagdollImpulseTarget
{
    [JsonStringEnumMemberName("full_body")]
    FullBody,

    [JsonStringEnumMemberName("torso")]
    Torso,

    [JsonStringEnumMemberName("head")]
    Head,

    [JsonStringEnumMemberName("hips")]
    Hips
}

/// <summary>
/// Timed ragdoll physics span on a <see cref="CharacterTrack"/> that deterministically transitions
/// the character from skeletal animation into simulated articulated ragdoll physics with inherited
/// bone velocities, optional impulse knockback, floor/prop/scenery collisions, and optional recovery blend-out.
/// </summary>
public sealed record CharacterRagdollSpan
{
    [JsonPropertyName("span_id")]
    public required string SpanId { get; init; }

    [JsonPropertyName("label")]
    public string Label { get; init; } = "Ragdoll";

    [JsonPropertyName("start_time")]
    public float StartTime { get; init; }

    [JsonPropertyName("duration_seconds")]
    public float DurationSeconds { get; init; } = 3.0f;

    /// <summary>
    /// When <see langword="true"/>, the ragdoll stays simulated until the end of the timeline
    /// (ignoring <see cref="DurationSeconds"/> and <see cref="BlendOutSeconds"/>).
    /// </summary>
    [JsonPropertyName("hold_until_end")]
    public bool HoldUntilEnd { get; init; }

    /// <summary>
    /// Smooth recovery blend duration back to the underlying skeletal animation at the end of a bounded span.
    /// </summary>
    [JsonPropertyName("blend_out_seconds")]
    public float BlendOutSeconds { get; init; } = 0.35f;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;

    [JsonPropertyName("gravity_scale")]
    public float GravityScale { get; init; } = 1.0f;

    [JsonPropertyName("damping")]
    public float Damping { get; init; } = 0.25f;

    /// <summary>
    /// Active-ragdoll muscle stiffness (<c>0</c> = fully limp ragdoll; <c>0.1..1.0</c> = semi-active ragdoll
    /// softly resisting collapse toward the underlying animated pose).
    /// </summary>
    [JsonPropertyName("muscle_stiffness")]
    public float MuscleStiffness { get; init; } = 0.0f;

    [JsonPropertyName("friction")]
    public float Friction { get; init; } = 0.72f;

    [JsonPropertyName("bounciness")]
    public float Bounciness { get; init; } = 0.12f;

    [JsonPropertyName("inherit_velocity_scale")]
    public float InheritVelocityScale { get; init; } = 1.0f;

    /// <summary>
    /// Optional instantaneous velocity impulse (m/s, world space) applied at <see cref="StartTime"/>
    /// to <see cref="ImpulseTarget"/> (e.g., knockback shove, explosion launch, or trip).
    /// </summary>
    [JsonPropertyName("impulse_velocity")]
    public SceneVec3 ImpulseVelocity { get; init; } = SceneVec3.Zero;

    [JsonPropertyName("impulse_target")]
    public RagdollImpulseTarget ImpulseTarget { get; init; } = RagdollImpulseTarget.Torso;

    [JsonPropertyName("simulation_fps")]
    public int SimulationFps { get; init; } = 60;

    [JsonPropertyName("sub_steps")]
    public int SubSteps { get; init; } = 4;

    [JsonPropertyName("collide_with_floor")]
    public bool CollideWithFloor { get; init; } = true;

    [JsonPropertyName("floor_height")]
    public float FloorHeight { get; init; } = 0.0f;

    [JsonPropertyName("collide_with_props")]
    public bool CollideWithProps { get; init; } = true;

    [JsonPropertyName("collide_with_scenery")]
    public bool CollideWithScenery { get; init; } = true;

    [JsonPropertyName("self_collision")]
    public bool SelfCollision { get; init; } = true;

    [JsonIgnore]
    public float EndTime => StartTime + DurationSeconds;

    [JsonIgnore]
    public string EffectiveLabel => string.IsNullOrWhiteSpace(Label) ? "Ragdoll" : Label;

    public float GetEffectiveEndTime(float totalTimelineDuration)
    {
        if (HoldUntilEnd)
            return MathF.Max(StartTime + 0.1f, MathF.Max(totalTimelineDuration, EndTime));

        return EndTime;
    }

    public IReadOnlyList<string> Validate(string characterTrackId)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(SpanId))
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span_id must not be empty.");
        if (!float.IsFinite(StartTime) || StartTime < 0f)
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' start_time must be >= 0.");
        if (!float.IsFinite(DurationSeconds) || DurationSeconds <= 0f)
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' duration_seconds must be > 0.");
        if (!float.IsFinite(BlendOutSeconds) || BlendOutSeconds < 0f || BlendOutSeconds > 10f)
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' blend_out_seconds must be in [0, 10].");
        if (!float.IsFinite(GravityScale) || GravityScale < 0f || GravityScale > 4f)
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' gravity_scale must be in [0, 4].");
        if (!float.IsFinite(Damping) || Damping < 0f || Damping > 5f)
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' damping must be in [0, 5].");
        if (!float.IsFinite(MuscleStiffness) || MuscleStiffness < 0f || MuscleStiffness > 1f)
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' muscle_stiffness must be in [0, 1].");
        if (!float.IsFinite(Friction) || Friction < 0f || Friction > 1f)
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' friction must be in [0, 1].");
        if (!float.IsFinite(Bounciness) || Bounciness < 0f || Bounciness > 0.95f)
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' bounciness must be in [0, 0.95].");
        if (!float.IsFinite(InheritVelocityScale) || InheritVelocityScale < 0f || InheritVelocityScale > 3f)
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' inherit_velocity_scale must be in [0, 3].");
        if (SimulationFps < 24 || SimulationFps > 120)
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' simulation_fps must be in [24, 120].");
        if (SubSteps < 1 || SubSteps > 12)
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' sub_steps must be in [1, 12].");
        if (!float.IsFinite(FloorHeight))
            errors.Add($"CharacterTrack '{characterTrackId}' ragdoll span '{SpanId}' floor_height must be finite.");
        return errors;
    }

    public string ComputeFingerprint(float totalTimelineDuration)
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "id={0};en={1};st={2:F3};dur={3:F3};hold={4};end={5:F3};bo={6:F3};gr={7:F3};dp={8:F3};ms={9:F3};fr={10:F3};bn={11:F3};iv={12:F3};imp={13:F3},{14:F3},{15:F3}:{16};fps={17};sub={18};cf={19};fh={20:F3};cp={21};cs={22};sc={23}",
            SpanId,
            Enabled ? 1 : 0,
            StartTime,
            DurationSeconds,
            HoldUntilEnd ? 1 : 0,
            GetEffectiveEndTime(totalTimelineDuration),
            BlendOutSeconds,
            GravityScale,
            Damping,
            MuscleStiffness,
            Friction,
            Bounciness,
            InheritVelocityScale,
            ImpulseVelocity.X,
            ImpulseVelocity.Y,
            ImpulseVelocity.Z,
            (int)ImpulseTarget,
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
/// Evaluated ragdoll state for a <see cref="CharacterTrack"/> at a specific timeline timestamp.
/// </summary>
public readonly record struct EvaluatedRagdollSpanState(
    CharacterRagdollSpan? ActiveSpan,
    float BlendWeight)
{
    public bool IsActive => ActiveSpan is not null && BlendWeight > 1e-4f;
}

/// <summary>
/// Deterministic pure-C# evaluator for <see cref="CharacterTrack.RagdollSpans"/>.
/// </summary>
public static class RagdollSpanEvaluator
{
    public static EvaluatedRagdollSpanState EvaluateAtTime(
        CharacterTrack track,
        float timeSeconds,
        float totalTimelineDuration)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (track.RagdollSpans is null || track.RagdollSpans.Count == 0)
            return default;

        CharacterRagdollSpan? chosen = null;
        var chosenWeight = 0f;

        // Evaluate in chronological order; if two spans overlap, the later-starting active span takes priority.
        var ordered = track.RagdollSpans.Count == 1
            ? track.RagdollSpans
            : track.RagdollSpans.OrderBy(s => s.StartTime).ThenBy(s => s.SpanId, StringComparer.Ordinal).ToArray();

        for (var i = 0; i < ordered.Count; i++)
        {
            var span = ordered[i];
            if (!span.Enabled)
                continue;

            var endTime = span.GetEffectiveEndTime(totalTimelineDuration);
            if (timeSeconds < span.StartTime - 1e-5f || timeSeconds > endTime + 1e-5f)
                continue;

            var weight = EvaluateSpanBlendWeight(span, timeSeconds, endTime);
            if (weight > 1e-4f)
            {
                chosen = span;
                chosenWeight = weight;
            }
        }

        return chosen is not null
            ? new EvaluatedRagdollSpanState(chosen, chosenWeight)
            : default;
    }

    public static float EvaluateSpanBlendWeight(CharacterRagdollSpan span, float timeSeconds, float effectiveEndTime)
    {
        if (!span.Enabled || timeSeconds < span.StartTime - 1e-5f || timeSeconds > effectiveEndTime + 1e-5f)
            return 0f;

        if (span.HoldUntilEnd || span.BlendOutSeconds <= 1e-4f)
            return 1f;

        var totalSpan = MathF.Max(1e-4f, effectiveEndTime - span.StartTime);
        var effBlendOut = MathF.Min(span.BlendOutSeconds, totalSpan * 0.85f);
        var remaining = effectiveEndTime - timeSeconds;
        if (remaining >= effBlendOut)
            return 1f;

        var alpha = Math.Clamp(remaining / effBlendOut, 0f, 1f);
        return TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, alpha);
    }

    public static bool HasAnyEnabledSpan(CharacterTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (track.RagdollSpans is null || track.RagdollSpans.Count == 0)
            return false;

        for (var i = 0; i < track.RagdollSpans.Count; i++)
        {
            if (track.RagdollSpans[i].Enabled)
                return true;
        }

        return false;
    }

    public static string ComputeSpansFingerprint(CharacterTrack track, float totalTimelineDuration)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (track.RagdollSpans is null || track.RagdollSpans.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var span in track.RagdollSpans.OrderBy(s => s.StartTime).ThenBy(s => s.SpanId, StringComparer.Ordinal))
        {
            sb.Append(span.ComputeFingerprint(totalTimelineDuration)).Append('|');
        }

        return sb.ToString();
    }
}

/// <summary>
/// Oriented 3D box collider in world space used for deterministic prop &amp; environment ragdoll collisions.
/// </summary>
public readonly record struct RagdollOrientedBoxCollider
{
    public RagdollOrientedBoxCollider(Vector3 center, Vector3 halfExtents, Quaternion rotation)
    {
        Center = center;
        HalfExtents = new Vector3(
            MathF.Max(1e-4f, halfExtents.X),
            MathF.Max(1e-4f, halfExtents.Y),
            MathF.Max(1e-4f, halfExtents.Z));
        Rotation = Quaternion.Normalize(rotation);
        InverseRotation = Quaternion.Conjugate(Rotation);

        // Conservative world AABB for fast broadphase culling
        var rx = Vector3.Transform(new Vector3(HalfExtents.X, 0f, 0f), Rotation);
        var ry = Vector3.Transform(new Vector3(0f, HalfExtents.Y, 0f), Rotation);
        var rz = Vector3.Transform(new Vector3(0f, 0f, HalfExtents.Z), Rotation);
        var worldExt = new Vector3(
            MathF.Abs(rx.X) + MathF.Abs(ry.X) + MathF.Abs(rz.X),
            MathF.Abs(rx.Y) + MathF.Abs(ry.Y) + MathF.Abs(rz.Y),
            MathF.Abs(rx.Z) + MathF.Abs(ry.Z) + MathF.Abs(rz.Z));
        BoundsMin = Center - worldExt;
        BoundsMax = Center + worldExt;
    }

    public Vector3 Center { get; }
    public Vector3 HalfExtents { get; }
    public Quaternion Rotation { get; }
    public Quaternion InverseRotation { get; }
    public Vector3 BoundsMin { get; }
    public Vector3 BoundsMax { get; }
}

/// <summary>
/// World-space static triangle collider extracted from imported scenery meshes for deterministic ragdoll collisions.
/// </summary>
public readonly record struct RagdollTriangleCollider
{
    public RagdollTriangleCollider(Vector3 a, Vector3 b, Vector3 c)
    {
        A = a;
        B = b;
        C = c;
        var cross = Vector3.Cross(b - a, c - a);
        var lenSq = cross.LengthSquared();
        Normal = lenSq > 1e-12f ? cross / MathF.Sqrt(lenSq) : Vector3.UnitY;
        BoundsMin = Vector3.Min(a, Vector3.Min(b, c));
        BoundsMax = Vector3.Max(a, Vector3.Max(b, c));
    }

    public Vector3 A { get; }
    public Vector3 B { get; }
    public Vector3 C { get; }
    public Vector3 Normal { get; }
    public Vector3 BoundsMin { get; }
    public Vector3 BoundsMax { get; }
}

/// <summary>
/// Complete engine-agnostic collision world passed into <see cref="RagdollSolver"/>
/// (floor plane, procedural <see cref="SceneProp"/> boxes, and imported scenery triangles).
/// </summary>
public sealed class RagdollWorldColliderSet
{
    public static RagdollWorldColliderSet Empty { get; } = new([], []);

    public RagdollWorldColliderSet(
        IReadOnlyList<RagdollOrientedBoxCollider> propBoxes,
        IReadOnlyList<RagdollTriangleCollider> sceneryTriangles,
        string? fingerprint = null)
    {
        PropBoxes = propBoxes ?? [];
        SceneryTriangles = sceneryTriangles ?? [];
        Fingerprint = fingerprint ?? string.Empty;
    }

    public IReadOnlyList<RagdollOrientedBoxCollider> PropBoxes { get; }
    public IReadOnlyList<RagdollTriangleCollider> SceneryTriangles { get; }
    public string Fingerprint { get; }
}

/// <summary>
/// Pure-C# extractor converting <see cref="SceneProp"/> instances into world-space
/// <see cref="RagdollOrientedBoxCollider"/> primitives matching <c>PropStageController</c> geometry.
/// </summary>
public static class ScenePropColliderExtractor
{
    public static IReadOnlyList<RagdollOrientedBoxCollider> ExtractPropColliders(IReadOnlyList<SceneProp>? props)
    {
        if (props is null || props.Count == 0)
            return [];

        var result = new List<RagdollOrientedBoxCollider>(props.Count * 5);
        for (var i = 0; i < props.Count; i++)
        {
            var prop = props[i];
            if (!prop.Visible)
                continue;

            ExtractSingleProp(prop, result);
        }

        return result;
    }

    public static string ComputePropsFingerprint(IReadOnlyList<SceneProp>? props)
    {
        if (props is null || props.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        for (var i = 0; i < props.Count; i++)
        {
            var p = props[i];
            var seatH = p.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0f;
            sb.Append(p.PropId).Append(':')
              .Append((int)p.Kind).Append(':')
              .Append(p.Visible ? '1' : '0').Append(':')
              .Append(p.Transform.Position.X.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
              .Append(p.Transform.Position.Y.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
              .Append(p.Transform.Position.Z.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
              .Append(p.Transform.PitchDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
              .Append(p.Transform.YawDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
              .Append(p.Transform.RollDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
              .Append(p.Transform.Scale.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
              .Append(seatH.ToString("F3", CultureInfo.InvariantCulture)).Append(';');
        }

        return sb.ToString();
    }

    private static void ExtractSingleProp(SceneProp prop, List<RagdollOrientedBoxCollider> output)
    {
        var t = prop.Transform;
        var scale = float.IsFinite(t.Scale) && t.Scale > 0f ? t.Scale : 1f;
        var rot = t.GetRotationQuaternion();
        var origin = new Vector3(t.Position.X, t.Position.Y, t.Position.Z);

        void AddLocalBox(Vector3 size, Vector3 localCenter)
        {
            var scaledCenter = localCenter * scale;
            var worldCenter = origin + Vector3.Transform(scaledCenter, rot);
            var halfExtents = size * (0.5f * scale);
            output.Add(new RagdollOrientedBoxCollider(worldCenter, halfExtents, rot));
        }

        switch (prop.Kind)
        {
            case ScenePropKind.Chair:
            {
                var sh = Math.Clamp(prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0.46f, 0.22f, 1.0f);
                const float seatW = 0.46f;
                const float seatD = 0.46f;
                const float seatThick = 0.055f;
                const float legSize = 0.042f;
                var legH = MathF.Max(0.12f, sh - seatThick);

                // Seat slab + solid under-seat leg volume so ragdoll limbs don't tunnel between thin legs
                AddLocalBox(new Vector3(seatW, seatThick, seatD), new Vector3(0f, sh - (seatThick * 0.5f), 0f));
                var lx = (seatW * 0.5f) - (legSize * 0.6f);
                var lz = (seatD * 0.5f) - (legSize * 0.6f);
                AddLocalBox(new Vector3(legSize, legH, legSize), new Vector3(-lx, legH * 0.5f, -lz));
                AddLocalBox(new Vector3(legSize, legH, legSize), new Vector3(+lx, legH * 0.5f, -lz));
                AddLocalBox(new Vector3(legSize, legH, legSize), new Vector3(-lx, legH * 0.5f, +lz));
                AddLocalBox(new Vector3(legSize, legH, legSize), new Vector3(+lx, legH * 0.5f, +lz));

                const float backH = 0.46f;
                AddLocalBox(new Vector3(seatW, backH, 0.05f), new Vector3(0f, sh + (backH * 0.5f), -(seatD * 0.5f) + 0.025f));
                break;
            }
            case ScenePropKind.Stool:
            {
                var sh = Math.Clamp(prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0.66f, 0.28f, 1.15f);
                AddLocalBox(new Vector3(0.40f, 0.055f, 0.40f), new Vector3(0f, sh - 0.0275f, 0f));
                var postH = MathF.Max(0.16f, sh - 0.055f);
                AddLocalBox(new Vector3(0.084f, postH, 0.084f), new Vector3(0f, postH * 0.5f, 0f));
                AddLocalBox(new Vector3(0.44f, 0.03f, 0.44f), new Vector3(0f, 0.015f, 0f));
                break;
            }
            case ScenePropKind.Table:
            {
                const float h = 0.76f;
                AddLocalBox(new Vector3(1.15f, 0.055f, 0.72f), new Vector3(0f, h - 0.0275f, 0f));
                var legH = h - 0.055f;
                AddLocalBox(new Vector3(0.05f, legH, 0.05f), new Vector3(-0.50f, legH * 0.5f, -0.30f));
                AddLocalBox(new Vector3(0.05f, legH, 0.05f), new Vector3(+0.50f, legH * 0.5f, -0.30f));
                AddLocalBox(new Vector3(0.05f, legH, 0.05f), new Vector3(-0.50f, legH * 0.5f, +0.30f));
                AddLocalBox(new Vector3(0.05f, legH, 0.05f), new Vector3(+0.50f, legH * 0.5f, +0.30f));
                break;
            }
            case ScenePropKind.Door:
            {
                AddLocalBox(new Vector3(0.09f, 2.15f, 0.14f), new Vector3(-0.50f, 1.075f, 0f));
                AddLocalBox(new Vector3(0.09f, 2.15f, 0.14f), new Vector3(+0.50f, 1.075f, 0f));
                AddLocalBox(new Vector3(1.09f, 0.09f, 0.14f), new Vector3(0f, 2.15f, 0f));
                AddLocalBox(new Vector3(0.90f, 2.08f, 0.05f), new Vector3(0f, 1.04f, 0f));
                break;
            }
            case ScenePropKind.Couch:
            {
                var sh = Math.Clamp(prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0.44f, 0.24f, 0.90f);
                // Base + seat cushion + backrest + armrests
                AddLocalBox(new Vector3(1.86f, sh, 0.86f), new Vector3(0f, sh * 0.5f, 0f));
                AddLocalBox(new Vector3(1.86f, 0.48f, 0.18f), new Vector3(0f, sh + 0.24f, -0.34f));
                AddLocalBox(new Vector3(0.16f, 0.26f, 0.86f), new Vector3(-0.85f, sh + 0.13f, 0f));
                AddLocalBox(new Vector3(0.16f, 0.26f, 0.86f), new Vector3(+0.85f, sh + 0.13f, 0f));
                break;
            }
            case ScenePropKind.Bed:
            {
                var sh = Math.Clamp(prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0.50f, 0.24f, 1.0f);
                // Frame + mattress + headboard
                AddLocalBox(new Vector3(1.66f, sh, 2.08f), new Vector3(0f, sh * 0.5f, 0f));
                AddLocalBox(new Vector3(1.70f, 0.58f, 0.10f), new Vector3(0f, sh + 0.29f, -1.00f));
                break;
            }
            case ScenePropKind.Cushion:
            {
                var sh = Math.Clamp(prop.Anchors.FirstOrDefault()?.SeatHeightMeters ?? 0.24f, 0.10f, 0.65f);
                AddLocalBox(new Vector3(0.76f, sh, 0.76f), new Vector3(0f, sh * 0.5f, 0f));
                break;
            }
            case ScenePropKind.LiquidSurface:
            case ScenePropKind.LiquidCache:
            case ScenePropKind.ParticleEmitter:
                // Liquids and particle VFX volumes are non-solid; characters and ragdolls pass through them cleanly.
                break;
            default:
            {
                AddLocalBox(new Vector3(0.55f, 0.55f, 0.55f), new Vector3(0f, 0.275f, 0f));
                break;
            }
        }
    }
}
