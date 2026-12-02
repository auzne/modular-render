using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.SceneGraph;

namespace ModularRender.Core.Compiler;

/// <summary>
/// Resolved playback timing for a node's <c>main</c> clip segment.
/// </summary>
public readonly record struct MainPlaybackTiming(
    float StartNormalizedPhase,
    float ExitNormalizedPhase,
    float DurationSeconds);

/// <summary>
/// Pure helper implementing modular animation neutral-point phase selection,
/// loop-to-neutral-point advancement, and crossfade blend precedence.
/// </summary>
public static class TransitionResolver
{
    private const float PhaseEpsilon = 1e-4f;

    /// <summary>
    /// Selects the normalized starting phase in [0.0, 1.0] for <paramref name="targetAnimation"/>'s <c>main</c> clip
    /// when entering directly (without an <c>enter</c> clip).
    /// </summary>
    public static float SelectDirectEntryPhase(
        ModularAnimation targetAnimation,
        NodeParameters targetParameters,
        float? sourceExitPhase,
        bool isIntraGroupSwitch)
    {
        ArgumentNullException.ThrowIfNull(targetAnimation);
        ArgumentNullException.ThrowIfNull(targetParameters);

        if (targetParameters.NeutralPointOverride is float overridePoint)
            return NormalizePhaseForLoop(overridePoint, targetAnimation.Loop);

        var candidates = targetAnimation.NeutralPoints;
        if (candidates is null || candidates.Count == 0)
            return 0f;

        if (isIntraGroupSwitch && sourceExitPhase is float exitPhase)
        {
            var normalizedExit = NormalizePhaseForLoop(exitPhase, loop: true);
            var bestPoint = NormalizePhaseForLoop(candidates[0], targetAnimation.Loop);
            var bestDistance = CircularDistance(bestPoint, normalizedExit);

            for (var i = 1; i < candidates.Count; i++)
            {
                var candidate = NormalizePhaseForLoop(candidates[i], targetAnimation.Loop);
                var distance = CircularDistance(candidate, normalizedExit);
                if (distance < bestDistance - PhaseEpsilon ||
                    (MathF.Abs(distance - bestDistance) <= PhaseEpsilon && candidate < bestPoint))
                {
                    bestDistance = distance;
                    bestPoint = candidate;
                }
            }

            return bestPoint;
        }

        var minPoint = NormalizePhaseForLoop(candidates[0], targetAnimation.Loop);
        for (var i = 1; i < candidates.Count; i++)
        {
            var candidate = NormalizePhaseForLoop(candidates[i], targetAnimation.Loop);
            if (candidate < minPoint)
                minPoint = candidate;
        }

        return minPoint;
    }

    /// <summary>
    /// Computes how long <paramref name="animation"/>'s <c>main</c> clip plays and at which normalized phase it exits.
    /// When <paramref name="alignExitToNeutralPoint"/> is <see langword="true"/> and the animation loops,
    /// playback advances to the next valid neutral point (or <see cref="NodeParameters.NeutralPointOverride"/>)
    /// at or after the requested duration/loop count.
    /// </summary>
    public static MainPlaybackTiming ComputeMainPlayback(
        ModularAnimation animation,
        NodeParameters parameters,
        float mainRawDurationSeconds,
        float startNormalizedPhase,
        bool alignExitToNeutralPoint)
    {
        ArgumentNullException.ThrowIfNull(animation);
        ArgumentNullException.ThrowIfNull(parameters);

        var speed = parameters.Speed;
        var cycleDuration = mainRawDurationSeconds / speed;
        var clampedStart = NormalizePhaseForLoop(startNormalizedPhase, animation.Loop);

        if (!animation.Loop)
        {
            var remainingCycles = MathF.Max(0f, 1f - clampedStart);
            var naturalDuration = remainingCycles * cycleDuration;

            if (alignExitToNeutralPoint && parameters.NeutralPointOverride is float cutPhase &&
                cutPhase > clampedStart + PhaseEpsilon)
            {
                var cutDuration = (cutPhase - clampedStart) * cycleDuration;
                return new MainPlaybackTiming(clampedStart, cutPhase, cutDuration);
            }

            if (parameters.DurationSeconds is float requestedDuration && requestedDuration < naturalDuration)
            {
                var exitPhase = Math.Clamp(clampedStart + (requestedDuration / cycleDuration), 0f, 1f);
                return new MainPlaybackTiming(clampedStart, exitPhase, requestedDuration);
            }

            return new MainPlaybackTiming(clampedStart, 1f, naturalDuration);
        }

        var targetDuration = parameters.DurationSeconds
            ?? ((parameters.LoopCount ?? 1) * cycleDuration);

        var unwrappedTarget = clampedStart + (targetDuration / cycleDuration);

        if (!alignExitToNeutralPoint)
        {
            var rawEndPhase = unwrappedTarget % 1f;
            if (rawEndPhase < 0f)
                rawEndPhase += 1f;
            return new MainPlaybackTiming(clampedStart, rawEndPhase, targetDuration);
        }

        var candidates = GetSortedLoopNeutralPoints(animation, parameters);
        var baseCycle = (int)MathF.Floor(unwrappedTarget);

        float? chosenUnwrapped = null;
        for (var cycleOffset = 0; cycleOffset <= 2 && chosenUnwrapped is null; cycleOffset++)
        {
            var k = baseCycle + cycleOffset;
            foreach (var p in candidates)
            {
                var candidateUnwrapped = k + p;
                if (candidateUnwrapped + PhaseEpsilon < unwrappedTarget)
                    continue;

                if (candidateUnwrapped <= clampedStart + PhaseEpsilon)
                    continue;

                chosenUnwrapped = candidateUnwrapped;
                break;
            }
        }

        var finalUnwrapped = chosenUnwrapped ?? unwrappedTarget;
        var actualDuration = MathF.Max(0f, (finalUnwrapped - clampedStart) * cycleDuration);
        var exitNormalized = finalUnwrapped % 1f;
        if (exitNormalized < 0f || MathF.Abs(exitNormalized - 1f) <= PhaseEpsilon)
            exitNormalized = 0f;

        return new MainPlaybackTiming(clampedStart, exitNormalized, actualDuration);
    }

    /// <summary>
    /// Resolves effective crossfade blend duration using precedence:
    /// link override &gt; target node override &gt; target animation default.
    /// </summary>
    public static float ResolveBlendSeconds(
        SceneFlowLink? link,
        NodeParameters targetParameters,
        ModularAnimation targetAnimation)
    {
        ArgumentNullException.ThrowIfNull(targetParameters);
        ArgumentNullException.ThrowIfNull(targetAnimation);

        var blend = link?.BlendSecondsOverride
            ?? targetParameters.BlendSecondsOverride
            ?? targetAnimation.DefaultBlendSeconds;

        return MathF.Max(0f, blend);
    }

    private static float[] GetSortedLoopNeutralPoints(ModularAnimation animation, NodeParameters parameters)
    {
        if (parameters.NeutralPointOverride is float overridePoint)
            return [NormalizePhaseForLoop(overridePoint, loop: true)];

        if (animation.NeutralPoints is null || animation.NeutralPoints.Count == 0)
            return [0f];

        return animation.NeutralPoints
            .Select(p => NormalizePhaseForLoop(p, loop: true))
            .Distinct()
            .OrderBy(p => p)
            .ToArray();
    }

    private static float NormalizePhaseForLoop(float phase, bool loop)
    {
        var clamped = Math.Clamp(phase, 0f, 1f);
        if (loop && MathF.Abs(clamped - 1f) <= PhaseEpsilon)
            return 0f;
        return clamped;
    }

    private static float CircularDistance(float a, float b)
    {
        var diff = MathF.Abs(a - b);
        return MathF.Min(diff, 1f - diff);
    }
}
