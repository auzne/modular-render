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
        IReadOnlyDictionary<string, SceneProp>? propsById,
        bool scaleRootMotionWithCharacterScale = true,
        IReadOnlyList<SceneTransformCue>? transformCues = null,
        float sceneTimeSeconds = 0f,
        float layerStartOffsetSeconds = 0f,
        bool loopLayer = false)
    {
        ArgumentNullException.ThrowIfNull(rootLayerTrack);

        var scale = float.IsFinite(initialTransform.Scale) && initialTransform.Scale > 0f
            ? initialTransform.Scale
            : 1f;
        var hasCues = transformCues is { Count: > 0 };

        // Fast path when no props exist or no segments target a prop anchor.
        if (propsById is null || propsById.Count == 0 || !HasAnyPropTarget(rootLayerTrack))
        {
            if (hasCues)
            {
                var cued = EvaluateFreeRootMotionWithCues(
                    rootLayerTrack,
                    sceneTimeSeconds,
                    layerStartOffsetSeconds,
                    loopLayer,
                    initialTransform,
                    enableRootMotion,
                    scaleRootMotionWithCharacterScale,
                    transformCues!);
                return new SteeredRootResult(cued, []);
            }

            var motionScaleFast = scaleRootMotionWithCharacterScale ? scale : 1f;
            var displacementFast = enableRootMotion
                ? (CompiledCharacterTrack.IntegrateRootDisplacementVector(rootLayerTrack, rootLayerTrack.TotalDuration, initialTransform.YawDegrees) * completedLoops) +
                  CompiledCharacterTrack.IntegrateRootDisplacementVector(rootLayerTrack, localTime, initialTransform.YawDegrees)
                : SceneVec3.Zero;
            var pos = initialTransform.Position + (displacementFast * motionScaleFast);
            var slopePitchFast = enableRootMotion
                ? CompiledCharacterTrack.EvaluateActiveTravelBodyPitchDelta(rootLayerTrack, localTime)
                : 0f;
            return new SteeredRootResult(
                new SceneTransform(pos, initialTransform.YawDegrees, scale, initialTransform.PitchDegrees + slopePitchFast, initialTransform.RollDegrees),
                []);
        }

        var segments = rootLayerTrack.Segments;
        var plans = BuildInteractionPlans(segments, propsById);
        if (plans.Count == 0)
        {
            if (hasCues)
            {
                var cued = EvaluateFreeRootMotionWithCues(
                    rootLayerTrack,
                    sceneTimeSeconds,
                    layerStartOffsetSeconds,
                    loopLayer,
                    initialTransform,
                    enableRootMotion,
                    scaleRootMotionWithCharacterScale,
                    transformCues!);
                return new SteeredRootResult(cued, []);
            }

            var motionScaleNoPlan = scaleRootMotionWithCharacterScale ? scale : 1f;
            var displacementNoPlan = enableRootMotion
                ? (CompiledCharacterTrack.IntegrateRootDisplacementVector(rootLayerTrack, rootLayerTrack.TotalDuration, initialTransform.YawDegrees) * completedLoops) +
                  CompiledCharacterTrack.IntegrateRootDisplacementVector(rootLayerTrack, localTime, initialTransform.YawDegrees)
                : SceneVec3.Zero;
            var pos = initialTransform.Position + (displacementNoPlan * motionScaleNoPlan);
            var slopePitchNoPlan = enableRootMotion
                ? CompiledCharacterTrack.EvaluateActiveTravelBodyPitchDelta(rootLayerTrack, localTime)
                : 0f;
            return new SteeredRootResult(
                new SceneTransform(pos, initialTransform.YawDegrees, scale, initialTransform.PitchDegrees + slopePitchNoPlan, initialTransform.RollDegrees),
                []);
        }

        var motionScale = scaleRootMotionWithCharacterScale ? scale : 1f;
        var curPitch = initialTransform.PitchDegrees;
        var curRoll = initialTransform.RollDegrees;
        IReadOnlyList<SceneTransformCue>? orderedCues = null;
        // When prop steering plans are active, still respect any active scale/tilt cues immediately.
        if (hasCues)
        {
            orderedCues = TransformCueEvaluator.OrderCues(transformCues);
            var staticAtTime = TransformCueEvaluator.EvaluateStaticTransform(initialTransform, orderedCues, sceneTimeSeconds);
            scale = staticAtTime.Scale;
            curPitch = staticAtTime.PitchDegrees;
            curRoll = staticAtTime.RollDegrees;
            motionScale = scaleRootMotionWithCharacterScale ? scale : 1f;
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
                    var freeDisp = CompiledCharacterTrack.IntegrateRootDisplacementVectorRange(segments, cursorTime, stepEnd, curYaw);
                    curPos += freeDisp * motionScale;
                }

                var preWindowStartScene = layerStartOffsetSeconds + cursorTime;
                var preWindowEndScene = MathF.Min(sceneTimeSeconds, layerStartOffsetSeconds + plan.SteerStartTime);
                if (orderedCues is not null &&
                    TryApplyTransformCuesInWindow(
                        orderedCues,
                        preWindowStartScene,
                        preWindowEndScene,
                        rootLayerTrack,
                        layerStartOffsetSeconds,
                        loopLayer,
                        enableRootMotion,
                        scaleRootMotionWithCharacterScale,
                        new SceneTransform(curPos, curYaw, scale, curPitch, curRoll),
                        out var cuedPre,
                        out _))
                {
                    curPos = cuedPre.Position;
                    curYaw = cuedPre.YawDegrees;
                    curPitch = cuedPre.PitchDegrees;
                    curRoll = cuedPre.RollDegrees;
                    scale = cuedPre.Scale;
                    motionScale = scaleRootMotionWithCharacterScale ? scale : 1f;
                }

                if (localTime <= plan.SteerStartTime)
                    return new SteeredRootResult(new SceneTransform(curPos, curYaw, scale, curPitch, curRoll), []);

                cursorTime = plan.SteerStartTime;
            }

            // 2. Steered approach window [plan.SteerStartTime .. plan.ArrivalTime] -> smoothly guide XZ & yaw to approach point!
            var startPos = curPos;
            var startYaw = curYaw;
            var anchorPos = new SceneVec3(plan.Anchor.WorldPosition.X, startPos.Y, plan.Anchor.WorldPosition.Z);
            var targetYaw = plan.Target.AlignYaw ? plan.Anchor.WorldYawDegrees : startYaw;
            var anchorFwd = new SceneTransform(anchorPos, targetYaw, 1f).GetForwardVector();
            var clearance = plan.Anchor.ExitClearanceMeters;
            var hasArrivalBridge = plan.BridgeEndTime > plan.ArrivalTime + 1e-4f;
            var hasDepartureBridge = plan.DepartureEndTime > plan.AnchorEndTime + 1e-4f;
            var approachPos = (hasArrivalBridge && clearance > 1e-4f)
                ? anchorPos + (anchorFwd * clearance)
                : anchorPos;
            var exitStandPos = (hasDepartureBridge && clearance > 1e-4f)
                ? anchorPos + (anchorFwd * clearance)
                : anchorPos;

            if (plan.ArrivalTime > plan.SteerStartTime && localTime < plan.ArrivalTime)
            {
                var totalSpan = plan.ArrivalTime - plan.SteerStartTime;
                var totalDisp = IntegrateSegmentRange(segments, plan.SteerStartTime, plan.ArrivalTime);
                var progress = totalDisp > 1e-4f
                    ? Math.Clamp(IntegrateSegmentRange(segments, plan.SteerStartTime, localTime) / totalDisp, 0f, 1f)
                    : Math.Clamp((localTime - plan.SteerStartTime) / totalSpan, 0f, 1f);

                var dxDirect = approachPos.X - startPos.X;
                var dzDirect = approachPos.Z - startPos.Z;
                var directDist = MathF.Sqrt((dxDirect * dxDirect) + (dzDirect * dzDirect));
                var scaledTotalDisp = totalDisp * motionScale;

                // When the character walks/runs away and loops back to the same (or very nearby) prop anchor
                // (e.g., stood up from Chair 1, walked+ran 4m, and sits back in Chair 1), follow a smooth
                // deterministic teardrop loop in front of the character rather than running in place!
                var excessDisp = scaledTotalDisp - directDist;
                if (enableRootMotion && excessDisp > 0.65f && directDist < scaledTotalDisp * 0.45f)
                {
                    var startFwd = new SceneTransform(startPos, startYaw, 1f).GetForwardVector();
                    // Right-handed Y-up: right vector perpendicular to forward (fwd.x, 0, fwd.z) is (-fwd.z, 0, fwd.x).
                    var startRight = new SceneVec3(-startFwd.Z, 0f, startFwd.X);

                    // Teardrop curve: (fwdExtent * sin(pi * p), sideExtent * sin(2 * pi * p)) has perimeter ~3.4 * fwdExtent.
                    var fwdExtent = Math.Clamp(excessDisp / 3.4f, 0.45f, 6.0f);
                    var sideExtent = fwdExtent * 0.45f;

                    var sinPi = MathF.Sin(MathF.PI * progress);
                    var cosPi = MathF.Cos(MathF.PI * progress);
                    var sin2Pi = MathF.Sin(2f * MathF.PI * progress);
                    var cos2Pi = MathF.Cos(2f * MathF.PI * progress);

                    var smoothP = TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, progress);
                    var basePos = SceneVec3.Lerp(startPos, approachPos, smoothP);
                    var loopPos = basePos + (startFwd * (fwdExtent * sinPi)) + (startRight * (sideExtent * sin2Pi));

                    // Analytical path tangent dPos/dp for smooth natural heading along the loop.
                    var dSmoothDp = 6f * progress * (1f - progress);
                    var tanX = (dxDirect * dSmoothDp) +
                               (startFwd.X * (fwdExtent * MathF.PI * cosPi)) +
                               (startRight.X * (sideExtent * 2f * MathF.PI * cos2Pi));
                    var tanZ = (dzDirect * dSmoothDp) +
                               (startFwd.Z * (fwdExtent * MathF.PI * cosPi)) +
                               (startRight.Z * (sideExtent * 2f * MathF.PI * cos2Pi));
                    var hasTangent = ((tanX * tanX) + (tanZ * tanZ)) > 1e-4f;
                    var tangentYaw = hasTangent ? MathF.Atan2(tanX, tanZ) * (180f / MathF.PI) : startYaw;

                    float loopYaw;
                    if (progress < 0.15f)
                    {
                        var turnIn = TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, progress / 0.15f);
                        loopYaw = TimelineMath.LerpAngleDegrees(startYaw, tangentYaw, turnIn);
                    }
                    else if (progress > 0.82f)
                    {
                        var alignT = TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, (progress - 0.82f) / 0.18f);
                        loopYaw = TimelineMath.LerpAngleDegrees(tangentYaw, targetYaw, alignT);
                    }
                    else
                    {
                        loopYaw = tangentYaw;
                    }

                    var loopTransform = new SceneTransform(loopPos, loopYaw, scale, curPitch, curRoll);
                    if (orderedCues is not null &&
                        TryApplyTransformCuesInWindow(
                            orderedCues,
                            layerStartOffsetSeconds + plan.SteerStartTime,
                            sceneTimeSeconds,
                            rootLayerTrack,
                            layerStartOffsetSeconds,
                            loopLayer,
                            enableRootMotion,
                            scaleRootMotionWithCharacterScale,
                            loopTransform,
                            out var cuedLoop,
                            out _))
                    {
                        loopTransform = cuedLoop;
                    }

                    return new SteeredRootResult(loopTransform, []);
                }

                var smoothLinear = TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, progress);
                var steeredPos = SceneVec3.Lerp(startPos, approachPos, smoothLinear);

                // Travel heading along XZ vector to approach point, then smoothly rotate to anchor facing yaw during last 30%.
                var hasTravelDir = ((dxDirect * dxDirect) + (dzDirect * dzDirect)) > 1e-4f;
                var travelYaw = hasTravelDir ? MathF.Atan2(dxDirect, dzDirect) * (180f / MathF.PI) : startYaw;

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

                var steeredTransform = new SceneTransform(steeredPos, steeredYaw, scale, curPitch, curRoll);
                if (orderedCues is not null &&
                    TryApplyTransformCuesInWindow(
                        orderedCues,
                        layerStartOffsetSeconds + plan.SteerStartTime,
                        sceneTimeSeconds,
                        rootLayerTrack,
                        layerStartOffsetSeconds,
                        loopLayer,
                        enableRootMotion,
                        scaleRootMotionWithCharacterScale,
                        steeredTransform,
                        out var cuedSteered,
                        out _))
                {
                    steeredTransform = cuedSteered;
                }

                return new SteeredRootResult(steeredTransform, []);
            }

            // Reached arrival point (or snapped directly if no approach locomotion preceded the anchored node).
            curYaw = targetYaw;
            cursorTime = MathF.Max(cursorTime, plan.ArrivalTime);

            var arrivalSceneTime = layerStartOffsetSeconds + plan.ArrivalTime;

            // 3. Arrival stance bridge (e.g., stand_to_sit): smoothly settle from approachPos onto anchorPos and ramp Contact IK 0->1.
            if (hasArrivalBridge && localTime < plan.BridgeEndTime)
            {
                var tBridge = Math.Clamp((localTime - plan.ArrivalTime) / (plan.BridgeEndTime - plan.ArrivalTime), 0f, 1f);
                var smoothT = TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, tBridge);
                var settlePos = SceneVec3.Lerp(approachPos, anchorPos, smoothT);
                var bridgeTransform = new SceneTransform(settlePos, curYaw, scale, curPitch, curRoll);
                var ikTargets = BuildAnchorContactIkTargets(plan, settlePos, curYaw, smoothT);
                if (orderedCues is not null &&
                    TryApplyStaticCuesInWindow(orderedCues, arrivalSceneTime, sceneTimeSeconds, bridgeTransform, out var cuedBridge, out var posOverridden))
                {
                    bridgeTransform = cuedBridge;
                    if (posOverridden)
                        ikTargets = [];
                }

                return new SteeredRootResult(
                    bridgeTransform,
                    ikTargets,
                    ActivePropId: plan.Anchor.PropId,
                    ActiveAnchorId: plan.Anchor.AnchorId);
            }

            curPos = anchorPos;

            // 4. Anchored dwell (e.g., sit_idle + contiguous same-stance sit_talk) [plan.BridgeEndTime .. plan.AnchorEndTime]
            if (localTime <= plan.AnchorEndTime)
            {
                var dwellTransform = new SceneTransform(curPos, curYaw, scale, curPitch, curRoll);
                var ikTargets = BuildAnchorContactIkTargets(plan, curPos, curYaw, 1.0f);
                if (orderedCues is not null &&
                    TryApplyStaticCuesInWindow(orderedCues, arrivalSceneTime, sceneTimeSeconds, dwellTransform, out var cuedDwell, out var posOverridden))
                {
                    dwellTransform = cuedDwell;
                    if (posOverridden)
                        ikTargets = [];
                }

                return new SteeredRootResult(
                    dwellTransform,
                    ikTargets,
                    ActivePropId: plan.Anchor.PropId,
                    ActiveAnchorId: plan.Anchor.AnchorId);
            }

            // 5. Departure stance bridge (e.g., sit_to_stand): smoothly step forward off the seat to exitStandPos and ramp Contact IK 1->0.
            if (hasDepartureBridge && localTime <= plan.DepartureEndTime)
            {
                var tExit = Math.Clamp((localTime - plan.AnchorEndTime) / (plan.DepartureEndTime - plan.AnchorEndTime), 0f, 1f);
                var smoothExit = TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, tExit);
                var stepOutPos = SceneVec3.Lerp(anchorPos, exitStandPos, smoothExit);
                var exitTransform = new SceneTransform(stepOutPos, curYaw, scale, curPitch, curRoll);
                var ikTargets = BuildAnchorContactIkTargets(plan, stepOutPos, curYaw, 1.0f - smoothExit);
                if (orderedCues is not null &&
                    TryApplyStaticCuesInWindow(orderedCues, arrivalSceneTime, sceneTimeSeconds, exitTransform, out var cuedExit, out var posOverridden))
                {
                    exitTransform = cuedExit;
                    if (posOverridden)
                        ikTargets = [];
                }

                return new SteeredRootResult(
                    exitTransform,
                    ikTargets,
                    ActivePropId: plan.Anchor.PropId,
                    ActiveAnchorId: plan.Anchor.AnchorId);
            }

            curPos = exitStandPos;
            cursorTime = MathF.Max(plan.AnchorEndTime, plan.DepartureEndTime);
            if (orderedCues is not null &&
                TryApplyStaticCuesInWindow(
                    orderedCues,
                    arrivalSceneTime,
                    MathF.Min(sceneTimeSeconds, layerStartOffsetSeconds + cursorTime),
                    new SceneTransform(curPos, curYaw, scale, curPitch, curRoll),
                    out var cuedAfterPlan,
                    out _))
            {
                curPos = cuedAfterPlan.Position;
                curYaw = cuedAfterPlan.YawDegrees;
                curPitch = cuedAfterPlan.PitchDegrees;
                curRoll = cuedAfterPlan.RollDegrees;
                scale = cuedAfterPlan.Scale;
                motionScale = scaleRootMotionWithCharacterScale ? scale : 1f;
            }
        }

        // 4. Trailing free root motion after the final prop interaction.
        if (enableRootMotion && localTime > cursorTime)
        {
            var tailDisp = CompiledCharacterTrack.IntegrateRootDisplacementVectorRange(segments, cursorTime, localTime, curYaw);
            curPos += tailDisp * motionScale;
        }

        if (orderedCues is not null)
        {
            var trailingStartScene = layerStartOffsetSeconds + cursorTime;
            var prevT = trailingStartScene;
            var hasPostPlanCue = false;
            for (var i = 0; i < orderedCues.Count; i++)
            {
                var cue = orderedCues[i];
                if (cue.StartTime > sceneTimeSeconds + 1e-5f)
                    break;
                if (cue.StartTime < trailingStartScene - 1e-5f)
                    continue;

                if (!hasPostPlanCue)
                {
                    // Rewind trailing free motion back to cursorTime so we integrate cleanly across cue splits.
                    if (enableRootMotion && localTime > cursorTime)
                    {
                        var tailDisp = CompiledCharacterTrack.IntegrateRootDisplacementVectorRange(segments, cursorTime, localTime, curYaw);
                        curPos -= tailDisp * motionScale;
                    }
                    hasPostPlanCue = true;
                }

                if (enableRootMotion && cue.StartTime > prevT)
                {
                    var deltaVec = EvaluateDisplacementVectorSpan(
                        rootLayerTrack,
                        prevT,
                        cue.StartTime,
                        layerStartOffsetSeconds,
                        loopLayer,
                        curYaw);
                    curPos += deltaVec * (scaleRootMotionWithCharacterScale ? scale : 1f);
                }

                if (cue.Position is SceneVec3 p) curPos = p;
                if (cue.PitchDegrees is float px && float.IsFinite(px)) curPitch = px;
                if (cue.YawDegrees is float y && float.IsFinite(y)) curYaw = y;
                if (cue.RollDegrees is float rz && float.IsFinite(rz)) curRoll = rz;
                if (cue.Scale is float s && float.IsFinite(s) && s > 0f) scale = s;
                prevT = cue.StartTime;
            }

            if (hasPostPlanCue && enableRootMotion && sceneTimeSeconds > prevT)
            {
                var deltaVec = EvaluateDisplacementVectorSpan(
                    rootLayerTrack,
                    prevT,
                    sceneTimeSeconds,
                    layerStartOffsetSeconds,
                    loopLayer,
                    curYaw);
                curPos += deltaVec * (scaleRootMotionWithCharacterScale ? scale : 1f);
            }
        }

        var trailingSlopePitch = enableRootMotion
            ? CompiledCharacterTrack.EvaluateActiveTravelBodyPitchDelta(rootLayerTrack, localTime)
            : 0f;
        return new SteeredRootResult(new SceneTransform(curPos, curYaw, scale, curPitch + trailingSlopePitch, curRoll), []);
    }

    private static SceneTransform EvaluateFreeRootMotionWithCues(
        CompiledTrack rootLayerTrack,
        float sceneTimeSeconds,
        float layerStartOffsetSeconds,
        bool loopLayer,
        SceneTransform initialTransform,
        bool enableRootMotion,
        bool scaleRootMotionWithCharacterScale,
        IReadOnlyList<SceneTransformCue> transformCues)
    {
        var curPos = initialTransform.Position;
        var curPitch = initialTransform.PitchDegrees;
        var curYaw = initialTransform.YawDegrees;
        var curRoll = initialTransform.RollDegrees;
        var curScale = float.IsFinite(initialTransform.Scale) && initialTransform.Scale > 0f
            ? initialTransform.Scale
            : 1f;

        var ordered = TransformCueEvaluator.OrderCues(transformCues);
        var prevSceneT = 0f;

        for (var i = 0; i < ordered.Count; i++)
        {
            var cue = ordered[i];
            if (cue.StartTime > sceneTimeSeconds + 1e-5f)
                break;

            var cueTime = MathF.Max(prevSceneT, cue.StartTime);
            if (enableRootMotion && cueTime > prevSceneT)
            {
                var deltaVec = EvaluateDisplacementVectorSpan(
                    rootLayerTrack,
                    prevSceneT,
                    cueTime,
                    layerStartOffsetSeconds,
                    loopLayer,
                    curYaw);
                curPos += deltaVec * (scaleRootMotionWithCharacterScale ? curScale : 1f);
            }

            if (cue.Position is SceneVec3 p)
                curPos = p;
            if (cue.PitchDegrees is float px && float.IsFinite(px))
                curPitch = px;
            if (cue.YawDegrees is float y && float.IsFinite(y))
                curYaw = y;
            if (cue.RollDegrees is float rz && float.IsFinite(rz))
                curRoll = rz;
            if (cue.Scale is float s && float.IsFinite(s) && s > 0f)
                curScale = s;

            prevSceneT = cueTime;
        }

        if (enableRootMotion && sceneTimeSeconds > prevSceneT)
        {
            var deltaVec = EvaluateDisplacementVectorSpan(
                rootLayerTrack,
                prevSceneT,
                sceneTimeSeconds,
                layerStartOffsetSeconds,
                loopLayer,
                curYaw);
            curPos += deltaVec * (scaleRootMotionWithCharacterScale ? curScale : 1f);
        }

        var localAtEnd = ComputeClampedLocalTime(rootLayerTrack, sceneTimeSeconds, layerStartOffsetSeconds, loopLayer);
        var slopePitch = enableRootMotion
            ? CompiledCharacterTrack.EvaluateActiveTravelBodyPitchDelta(rootLayerTrack, localAtEnd)
            : 0f;

        return new SceneTransform(curPos, curYaw, curScale, curPitch + slopePitch, curRoll);
    }

    private static bool TryApplyStaticCuesInWindow(
        IReadOnlyList<SceneTransformCue> orderedCues,
        float windowStartScene,
        float windowEndScene,
        SceneTransform baseTransform,
        out SceneTransform result,
        out bool positionOverridden)
    {
        var pos = baseTransform.Position;
        var pitch = baseTransform.PitchDegrees;
        var yaw = baseTransform.YawDegrees;
        var roll = baseTransform.RollDegrees;
        var scale = baseTransform.Scale;
        var anyApplied = false;
        positionOverridden = false;

        for (var i = 0; i < orderedCues.Count; i++)
        {
            var cue = orderedCues[i];
            if (cue.StartTime > windowEndScene + 1e-5f)
                break;
            if (cue.StartTime < windowStartScene - 1e-5f)
                continue;

            anyApplied = true;
            if (cue.Position is SceneVec3 p)
            {
                pos = p;
                positionOverridden = true;
            }
            if (cue.PitchDegrees is float px && float.IsFinite(px))
                pitch = px;
            if (cue.YawDegrees is float y && float.IsFinite(y))
                yaw = y;
            if (cue.RollDegrees is float rz && float.IsFinite(rz))
                roll = rz;
            if (cue.Scale is float s && float.IsFinite(s) && s > 0f)
                scale = s;
        }

        result = anyApplied
            ? new SceneTransform(pos, yaw, scale, pitch, roll)
            : baseTransform;
        return anyApplied;
    }

    private static bool TryApplyTransformCuesInWindow(
        IReadOnlyList<SceneTransformCue> orderedCues,
        float windowStartScene,
        float windowEndScene,
        CompiledTrack rootLayerTrack,
        float layerStartOffsetSeconds,
        bool loopLayer,
        bool enableRootMotion,
        bool scaleRootMotionWithCharacterScale,
        SceneTransform baseTransform,
        out SceneTransform result,
        out bool positionOverridden)
    {
        var pos = baseTransform.Position;
        var pitch = baseTransform.PitchDegrees;
        var yaw = baseTransform.YawDegrees;
        var roll = baseTransform.RollDegrees;
        var scale = baseTransform.Scale;
        var anyApplied = false;
        positionOverridden = false;
        var prevT = windowStartScene;

        for (var i = 0; i < orderedCues.Count; i++)
        {
            var cue = orderedCues[i];
            if (cue.StartTime > windowEndScene + 1e-5f)
                break;
            if (cue.StartTime < windowStartScene - 1e-5f)
                continue;

            if (anyApplied && enableRootMotion && cue.StartTime > prevT)
            {
                var deltaVec = EvaluateDisplacementVectorSpan(
                    rootLayerTrack,
                    prevT,
                    cue.StartTime,
                    layerStartOffsetSeconds,
                    loopLayer,
                    yaw);
                pos += deltaVec * (scaleRootMotionWithCharacterScale ? scale : 1f);
            }

            anyApplied = true;
            if (cue.Position is SceneVec3 p)
            {
                pos = p;
                positionOverridden = true;
            }
            if (cue.PitchDegrees is float px && float.IsFinite(px))
                pitch = px;
            if (cue.YawDegrees is float y && float.IsFinite(y))
                yaw = y;
            if (cue.RollDegrees is float rz && float.IsFinite(rz))
                roll = rz;
            if (cue.Scale is float s && float.IsFinite(s) && s > 0f)
                scale = s;

            prevT = cue.StartTime;
        }

        if (anyApplied && enableRootMotion && windowEndScene > prevT)
        {
            var deltaVec = EvaluateDisplacementVectorSpan(
                rootLayerTrack,
                prevT,
                windowEndScene,
                layerStartOffsetSeconds,
                loopLayer,
                yaw);
            pos += deltaVec * (scaleRootMotionWithCharacterScale ? scale : 1f);
        }

        result = anyApplied
            ? new SceneTransform(pos, yaw, scale, pitch, roll)
            : baseTransform;
        return anyApplied;
    }

    private static float ComputeClampedLocalTime(
        CompiledTrack track,
        float sceneTimeSeconds,
        float layerStartOffsetSeconds,
        bool loopLayer)
    {
        var elapsed = sceneTimeSeconds - layerStartOffsetSeconds;
        if (elapsed <= 0f || track.TotalDuration <= 0f)
            return 0f;

        if (loopLayer && elapsed > track.TotalDuration)
            return elapsed % track.TotalDuration;

        return Math.Clamp(elapsed, 0f, track.TotalDuration);
    }

    private static SceneVec3 EvaluateDisplacementVectorSpan(
        CompiledTrack track,
        float fromSceneTimeSeconds,
        float toSceneTimeSeconds,
        float layerStartOffsetSeconds,
        bool loopLayer,
        float yawDegrees)
    {
        if (track.TotalDuration <= 0f || toSceneTimeSeconds <= fromSceneTimeSeconds)
            return SceneVec3.Zero;

        var startElapsed = MathF.Max(0f, fromSceneTimeSeconds - layerStartOffsetSeconds);
        var endElapsed = MathF.Max(0f, toSceneTimeSeconds - layerStartOffsetSeconds);
        if (endElapsed <= startElapsed)
            return SceneVec3.Zero;

        var totalDur = track.TotalDuration;
        if (!loopLayer)
        {
            var fromLocal = Math.Clamp(startElapsed, 0f, totalDur);
            var toLocal = Math.Clamp(endElapsed, 0f, totalDur);
            return CompiledCharacterTrack.IntegrateRootDisplacementVectorRange(track.Segments, fromLocal, toLocal, yawDegrees);
        }

        var startLoop = (int)MathF.Floor(startElapsed / totalDur);
        var startRem = startElapsed - (startLoop * totalDur);
        var endLoop = (int)MathF.Floor(endElapsed / totalDur);
        var endRem = endElapsed - (endLoop * totalDur);

        if (startLoop == endLoop)
            return CompiledCharacterTrack.IntegrateRootDisplacementVectorRange(track.Segments, startRem, endRem, yawDegrees);

        var tailOfStart = CompiledCharacterTrack.IntegrateRootDisplacementVectorRange(track.Segments, startRem, totalDur, yawDegrees);
        var fullLoops = Math.Max(0, endLoop - startLoop - 1);
        var middle = fullLoops > 0
            ? CompiledCharacterTrack.IntegrateRootDisplacementVector(track, totalDur, yawDegrees) * fullLoops
            : SceneVec3.Zero;
        var headOfEnd = CompiledCharacterTrack.IntegrateRootDisplacementVectorRange(track.Segments, 0f, endRem, yawDegrees);
        return tailOfStart + middle + headOfEnd;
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

    private static bool IsStanceTransitionBridge(CompiledSegment segment)
    {
        if (segment.MotionMode != MotionMode.InPlace)
            return false;

        if (segment.IsBridgeSegment)
            return true;

        return ModularAnimation.AreStancesConflicting(segment.EntryStance, segment.ExitStance);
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

            // Extend anchored dwell across immediately following unanchored InPlace clips that remain
            // in the same concrete stance (e.g., sit_idle [anchored] -> sit_talk [unanchored sitting]).
            var anchoredStance = segments[lastAnchoredIdx].ExitStance;
            if (ModularAnimation.IsConcreteStance(anchoredStance))
            {
                while (lastAnchoredIdx + 1 < segments.Count)
                {
                    var nextSeg = segments[lastAnchoredIdx + 1];
                    if (nextSeg.PropAnchorTarget is not null || nextSeg.MotionMode != MotionMode.InPlace)
                        break;

                    if (IsStanceTransitionBridge(nextSeg))
                        break;

                    var staysInStance =
                        (!ModularAnimation.IsConcreteStance(nextSeg.EntryStance) ||
                         string.Equals(nextSeg.EntryStance!.Trim(), anchoredStance!.Trim(), StringComparison.OrdinalIgnoreCase)) &&
                        (!ModularAnimation.IsConcreteStance(nextSeg.ExitStance) ||
                         string.Equals(nextSeg.ExitStance!.Trim(), anchoredStance!.Trim(), StringComparison.OrdinalIgnoreCase));

                    if (!staysInStance)
                        break;

                    lastAnchoredIdx++;
                }
            }

            // Check for an immediately following InPlace departure stance bridge (e.g., sit_to_stand, whether
            // auto-inserted or expanded/manually placed) so the character steps cleanly off the prop.
            var departureEndIdx = lastAnchoredIdx;
            if (ModularAnimation.IsConcreteStance(anchoredStance))
            {
                while (departureEndIdx + 1 < segments.Count)
                {
                    var depSeg = segments[departureEndIdx + 1];
                    if (depSeg.PropAnchorTarget is not null || !IsStanceTransitionBridge(depSeg))
                        break;

                    if (ModularAnimation.IsConcreteStance(depSeg.EntryStance) &&
                        !string.Equals(depSeg.EntryStance!.Trim(), anchoredStance!.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    departureEndIdx++;
                    // Stop after leaving the anchored stance.
                    if (ModularAnimation.AreStancesConflicting(anchoredStance, depSeg.ExitStance))
                        break;
                }
            }

            // Check if immediately preceding segment(s) are stance-transition bridges (e.g., stand_to_sit),
            // whether auto-inserted OR manually placed / expanded from a smart bridge!
            var minAllowedTime = plans.Count > 0 ? MathF.Max(plans[^1].AnchorEndTime, plans[^1].DepartureEndTime) : 0f;
            var arrivalIdx = firstAnchoredIdx;
            var bridgeEndTime = segments[firstAnchoredIdx].StartTime;
            while (arrivalIdx > 0 &&
                   segments[arrivalIdx - 1].StartTime >= minAllowedTime - 1e-4f &&
                   IsStanceTransitionBridge(segments[arrivalIdx - 1]))
            {
                arrivalIdx--;
            }

            var arrivalTime = segments[arrivalIdx].StartTime;
            var anchorEndTime = segments[lastAnchoredIdx].EndTime;
            var departureEndTime = segments[departureEndIdx].EndTime;

            // Walk backward over contiguous RootMotion locomotion segments immediately before arrivalIdx to find SteerStartTime.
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
                AnchorEndTime: anchorEndTime,
                DepartureEndTime: departureEndTime));

            i = departureEndIdx + 1;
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
        float AnchorEndTime,
        float DepartureEndTime);
}
