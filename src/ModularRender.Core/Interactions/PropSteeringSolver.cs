using System;
using System.Collections.Generic;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Interactions;

/// <summary>
/// Evaluated deterministic world transform and Contact IK targets produced by <see cref="PropSteeringSolver"/>.
/// </summary>
public sealed record SteeredRootResult(
    SceneTransform WorldTransform,
    IReadOnlyList<ContactIkTarget> ContactIkTargets,
    string? ActivePropId = null,
    string? ActiveAnchorId = null);

/// <summary>
/// Pure-C# deterministic path &amp; yaw steering solver for "Walk to Chair &amp; Sit" prop interactions.
/// Automatically steers preceding contiguous <see cref="MotionMode.RootMotion"/> locomotion segments
/// toward a linked <see cref="PropAnchor"/>, aligns facing yaw before the stance transition, and emits
/// deterministic seat/floor <see cref="ContactIkTarget"/>s while interacting with the prop.
/// </summary>
public static class PropSteeringSolver
{
    public static SteeredRootResult EvaluateCharacterRoot(
        CompiledTrack rootLayerTrack,
        float localTime,
        int completedLoops,
        SceneTransform initialTransform,
        bool enableRootMotion,
        IReadOnlyDictionary<string, SceneProp>? propsById)
    {
        ArgumentNullException.ThrowIfNull(rootLayerTrack);

        var scale = float.IsFinite(initialTransform.Scale) && initialTransform.Scale > 0f
            ? initialTransform.Scale
            : 1f;

        // Fast path when no props exist or no segments target a prop anchor.
        if (propsById is null || propsById.Count == 0 || !HasAnyPropTarget(rootLayerTrack))
        {
            var forwardMeters = enableRootMotion
                ? (completedLoops * CompiledCharacterTrack.IntegrateRootDisplacement(rootLayerTrack, rootLayerTrack.TotalDuration)) +
                  CompiledCharacterTrack.IntegrateRootDisplacement(rootLayerTrack, localTime)
                : 0f;
            var pos = initialTransform.Position + (initialTransform.GetForwardVector() * (forwardMeters * scale));
            return new SteeredRootResult(
                new SceneTransform(pos, initialTransform.YawDegrees, scale),
                []);
        }

        var segments = rootLayerTrack.Segments;
        var plans = BuildInteractionPlans(segments, propsById);
        if (plans.Count == 0)
        {
            var forwardMeters = enableRootMotion
                ? (completedLoops * CompiledCharacterTrack.IntegrateRootDisplacement(rootLayerTrack, rootLayerTrack.TotalDuration)) +
                  CompiledCharacterTrack.IntegrateRootDisplacement(rootLayerTrack, localTime)
                : 0f;
            var pos = initialTransform.Position + (initialTransform.GetForwardVector() * (forwardMeters * scale));
            return new SteeredRootResult(
                new SceneTransform(pos, initialTransform.YawDegrees, scale),
                []);
        }

        // Walk chronologically through segments & plans up to localTime, maintaining exact deterministic (pos, yaw).
        var curPos = initialTransform.Position;
        var curYaw = initialTransform.YawDegrees;
        var cursorTime = 0f;

        for (var p = 0; p < plans.Count; p++)
        {
            var plan = plans[p];

            // 1. Free unsteered root motion from cursorTime up to plan.SteerStartTime.
            if (plan.SteerStartTime > cursorTime)
            {
                var stepEnd = MathF.Min(localTime, plan.SteerStartTime);
                if (enableRootMotion && stepEnd > cursorTime)
                {
                    var freeMeters = IntegrateSegmentRange(segments, cursorTime, stepEnd);
                    var fwd = new SceneTransform(curPos, curYaw, scale).GetForwardVector();
                    curPos += fwd * (freeMeters * scale);
                }

                if (localTime <= plan.SteerStartTime)
                    return new SteeredRootResult(new SceneTransform(curPos, curYaw, scale), []);

                cursorTime = plan.SteerStartTime;
            }

            // 2. Steered approach window [plan.SteerStartTime .. plan.ArrivalTime] -> smoothly guide XZ & yaw to anchor!
            var startPos = curPos;
            var startYaw = curYaw;
            var anchorPos = new SceneVec3(plan.Anchor.WorldPosition.X, startPos.Y, plan.Anchor.WorldPosition.Z);
            var targetYaw = plan.Target.AlignYaw ? plan.Anchor.WorldYawDegrees : startYaw;

            if (plan.ArrivalTime > plan.SteerStartTime && localTime < plan.ArrivalTime)
            {
                var totalSpan = plan.ArrivalTime - plan.SteerStartTime;
                var totalDisp = IntegrateSegmentRange(segments, plan.SteerStartTime, plan.ArrivalTime);
                var progress = totalDisp > 1e-4f
                    ? Math.Clamp(IntegrateSegmentRange(segments, plan.SteerStartTime, localTime) / totalDisp, 0f, 1f)
                    : Math.Clamp((localTime - plan.SteerStartTime) / totalSpan, 0f, 1f);

                var smoothP = TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, progress);
                var steeredPos = SceneVec3.Lerp(startPos, anchorPos, smoothP);

                // Travel heading along XZ vector to anchor, then smoothly rotate to anchor facing yaw during last 30%.
                var dx = anchorPos.X - startPos.X;
                var dz = anchorPos.Z - startPos.Z;
                var hasTravelDir = ((dx * dx) + (dz * dz)) > 1e-4f;
                var travelYaw = hasTravelDir ? MathF.Atan2(dx, dz) * (180f / MathF.PI) : startYaw;

                float steeredYaw;
                if (progress < 0.70f)
                {
                    var turnIn = Math.Clamp(progress / 0.25f, 0f, 1f);
                    steeredYaw = TimelineMath.LerpAngleDegrees(startYaw, travelYaw, TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, turnIn));
                }
                else
                {
                    var alignT = Math.Clamp((progress - 0.70f) / 0.30f, 0f, 1f);
                    steeredYaw = TimelineMath.LerpAngleDegrees(travelYaw, targetYaw, TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, alignT));
                }

                return new SteeredRootResult(new SceneTransform(steeredPos, steeredYaw, scale), []);
            }

            // Reached arrival point (or snapped directly if no approach locomotion preceded the anchored node).
            curPos = anchorPos;
            curYaw = targetYaw;
            cursorTime = MathF.Max(cursorTime, plan.ArrivalTime);

            // 3. Bridge transition into anchor (e.g., stand_to_sit) + anchored dwell [plan.ArrivalTime .. plan.AnchorEndTime]
            if (localTime <= plan.AnchorEndTime)
            {
                // If there was a bridge before the anchored main segment, ramp Contact IK smoothly across the bridge!
                var ikWeight = 1.0f;
                if (plan.BridgeEndTime > plan.ArrivalTime && localTime < plan.BridgeEndTime)
                {
                    var tBridge = Math.Clamp((localTime - plan.ArrivalTime) / (plan.BridgeEndTime - plan.ArrivalTime), 0f, 1f);
                    ikWeight = TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, tBridge);
                }

                var ikTargets = BuildAnchorContactIkTargets(plan, curPos, curYaw, ikWeight);
                return new SteeredRootResult(
                    new SceneTransform(curPos, curYaw, scale),
                    ikTargets,
                    ActivePropId: plan.Anchor.PropId,
                    ActiveAnchorId: plan.Anchor.AnchorId);
            }

            cursorTime = plan.AnchorEndTime;
        }

        // 4. Trailing free root motion after the final prop interaction.
        if (enableRootMotion && localTime > cursorTime)
        {
            var tailMeters = IntegrateSegmentRange(segments, cursorTime, localTime);
            var fwd = new SceneTransform(curPos, curYaw, scale).GetForwardVector();
            curPos += fwd * (tailMeters * scale);
        }

        return new SteeredRootResult(new SceneTransform(curPos, curYaw, scale), []);
    }

    private static IReadOnlyList<ContactIkTarget> BuildAnchorContactIkTargets(
        AnchorInteractionPlan plan,
        SceneVec3 rootPos,
        float yawDegrees,
        float ikWeight)
    {
        if (!plan.Target.EnableContactIk || ikWeight <= 1e-4f)
            return [];

        if (plan.Anchor.SeatHeightMeters is not float seatHeight)
            return [];

        var fwd = new SceneTransform(rootPos, yawDegrees, 1f).GetForwardVector();
        return
        [
            new ContactIkTarget(
                Limb: ContactIkLimb.HipsHeight,
                WorldTarget: new Vector3(rootPos.X, seatHeight, rootPos.Z),
                PoleDirectionWorld: fwd.ToNumerics(),
                Weight: ikWeight)
        ];
    }

    private static bool HasAnyPropTarget(CompiledTrack track)
    {
        var segments = track.Segments;
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i].PropAnchorTarget is not null)
                return true;
        }

        return false;
    }

    private static List<AnchorInteractionPlan> BuildInteractionPlans(
        IReadOnlyList<CompiledSegment> segments,
        IReadOnlyDictionary<string, SceneProp> propsById)
    {
        var plans = new List<AnchorInteractionPlan>();
        var i = 0;

        while (i < segments.Count)
        {
            var seg = segments[i];
            if (seg.PropAnchorTarget is not PropAnchorTarget target ||
                !TryResolveAnchor(target, propsById, out var worldAnchor))
            {
                i++;
                continue;
            }

            // Group all contiguous segments belonging to the same prop anchor target (Enter + Main + Exit).
            var firstAnchoredIdx = i;
            var lastAnchoredIdx = i;
            while (lastAnchoredIdx + 1 < segments.Count &&
                   segments[lastAnchoredIdx + 1].PropAnchorTarget is PropAnchorTarget nextTarget &&
                   string.Equals(nextTarget.PropId, target.PropId, StringComparison.Ordinal) &&
                   string.Equals(nextTarget.AnchorId, target.AnchorId, StringComparison.Ordinal))
            {
                lastAnchoredIdx++;
            }

            // Check if immediately preceding segment(s) are auto-inserted stance bridges (e.g., stand_to_sit).
            var arrivalIdx = firstAnchoredIdx;
            var bridgeEndTime = segments[firstAnchoredIdx].StartTime;
            while (arrivalIdx > 0 && segments[arrivalIdx - 1].IsBridgeSegment && segments[arrivalIdx - 1].MotionMode == MotionMode.InPlace)
            {
                arrivalIdx--;
            }

            var arrivalTime = segments[arrivalIdx].StartTime;
            var anchorEndTime = segments[lastAnchoredIdx].EndTime;

            // Walk backward over contiguous RootMotion locomotion segments immediately before arrivalIdx to find SteerStartTime.
            var minAllowedTime = plans.Count > 0 ? plans[^1].AnchorEndTime : 0f;
            var steerStartTime = arrivalTime;
            var scan = arrivalIdx - 1;
            while (scan >= 0 && segments[scan].EndTime > minAllowedTime)
            {
                var prev = segments[scan];
                if (prev.MotionMode == MotionMode.RootMotion &&
                    prev.AffectedBodyParts.HasFlag(BodyPartMask.HipsRoot) &&
                    (prev.RootVelocityMetersPerSecond ?? 0f) > 0f)
                {
                    steerStartTime = MathF.Max(minAllowedTime, prev.StartTime);
                    scan--;
                }
                else
                {
                    break;
                }
            }

            plans.Add(new AnchorInteractionPlan(
                Target: target,
                Anchor: worldAnchor,
                SteerStartTime: steerStartTime,
                ArrivalTime: arrivalTime,
                BridgeEndTime: bridgeEndTime,
                AnchorEndTime: anchorEndTime));

            i = lastAnchoredIdx + 1;
        }

        return plans;
    }

    private static bool TryResolveAnchor(
        PropAnchorTarget target,
        IReadOnlyDictionary<string, SceneProp> propsById,
        out WorldPropAnchor worldAnchor)
    {
        if (propsById.TryGetValue(target.PropId, out var prop) &&
            prop.TryGetAnchor(target.AnchorId) is PropAnchor anchor)
        {
            worldAnchor = anchor.TransformToWorld(prop.PropId, prop.Transform);
            return true;
        }

        worldAnchor = default;
        return false;
    }

    private static float IntegrateSegmentRange(IReadOnlyList<CompiledSegment> segments, float fromTime, float toTime)
    {
        if (toTime <= fromTime)
            return 0f;

        var meters = 0f;
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (seg.StartTime >= toTime)
                break;
            if (seg.EndTime <= fromTime)
                continue;
            if (seg.MotionMode != MotionMode.RootMotion || !seg.AffectedBodyParts.HasFlag(BodyPartMask.HipsRoot))
                continue;

            var vel = seg.RootVelocityMetersPerSecond ?? 0f;
            if (vel <= 0f)
                continue;

            var ovStart = MathF.Max(fromTime, seg.StartTime);
            var ovEnd = MathF.Min(toTime, seg.EndTime);
            if (ovEnd <= ovStart)
                continue;

            var roleFactor = seg.Role == ClipRole.Main ? 1.0f : 0.5f;
            meters += vel * roleFactor * seg.Speed * (ovEnd - ovStart);
        }

        return meters;
    }

    private readonly record struct AnchorInteractionPlan(
        PropAnchorTarget Target,
        WorldPropAnchor Anchor,
        float SteerStartTime,
        float ArrivalTime,
        float BridgeEndTime,
        float AnchorEndTime);
}
