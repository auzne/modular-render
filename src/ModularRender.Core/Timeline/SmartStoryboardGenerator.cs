using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Audio;

namespace ModularRender.Core.Timeline;

public sealed record SmartStoryboardOptions
{
    /// <summary>Minimum shot duration in seconds to avoid rapid jarring cuts.</summary>
    public float MinShotDurationSeconds { get; init; } = 1.5f;

    /// <summary>Maximum shot duration in seconds before introducing a fresh camera angle.</summary>
    public float MaxShotDurationSeconds { get; init; } = 4.5f;

    /// <summary>Align cut boundaries to nearby timeline beat markers within this snap window.</summary>
    public float BeatSnapToleranceSeconds { get; init; } = 0.35f;

    /// <summary>Always open with an Establishing Wide shot.</summary>
    public bool StartWithEstablishingShot { get; init; } = true;
}

/// <summary>
/// Deterministic "Smart Storyboard" auto-director that analyzes a <see cref="SceneProject"/> and its
/// <see cref="CompiledTimeline"/> (character tracks, animation transitions, dialogue/lip-sync audio clips,
/// and timeline beat markers) to generate a complete starter multi-shot <see cref="CameraShot"/> sequence.
/// </summary>
public static class SmartStoryboardGenerator
{
    public static IReadOnlyList<CameraShot> GenerateShots(
        SceneProject project,
        CompiledTimeline compiled,
        SmartStoryboardOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compiled);
        options ??= new SmartStoryboardOptions();

        var totalDuration = compiled.TotalDuration;
        if (!float.IsFinite(totalDuration) || totalDuration <= 0.05f)
            return [];

        var minDur = Math.Clamp(options.MinShotDurationSeconds, 0.4f, 10f);
        var maxDur = Math.Clamp(options.MaxShotDurationSeconds, minDur + 0.25f, 30f);
        var snapTol = Math.Clamp(options.BeatSnapToleranceSeconds, 0f, 1.0f);

        var beatTimes = project.TimelineMarkers
            .Select(m => m.TimeSeconds)
            .Where(t => float.IsFinite(t) && t > 0f && t < totalDuration)
            .OrderBy(t => t)
            .ToArray();

        // Collect candidate cut times from dialogue clip starts, graph segment boundaries, and beat markers.
        var candidateCuts = new SortedSet<float> { 0f };

        foreach (var audioTrack in project.AudioTracks)
        {
            if (audioTrack.Muted || audioTrack.Role != AudioBusRole.Dialogue)
                continue;

            foreach (var clip in audioTrack.Clips)
            {
                if (clip.StartTime > 0.1f && clip.StartTime < totalDuration - 0.1f)
                    candidateCuts.Add(SnapToBeat(clip.StartTime, beatTimes, snapTol));
            }
        }

        foreach (var charTrack in compiled.CharacterTracks)
        {
            if (charTrack.Layers.Count == 0)
                continue;

            var primary = charTrack.Layers[0];
            foreach (var seg in primary.CompiledGraphTrack.Segments)
            {
                var worldStart = charTrack.Track.StartOffsetSeconds + primary.Layer.StartOffsetSeconds + seg.StartTime;
                if (worldStart > 0.1f && worldStart < totalDuration - 0.1f)
                    candidateCuts.Add(SnapToBeat(worldStart, beatTimes, snapTol));
            }
        }

        // Filter cuts to respect [minDur, maxDur] pacing.
        var finalCuts = new List<float> { 0f };
        foreach (var cut in candidateCuts)
        {
            if (cut <= 0f || cut >= totalDuration - (minDur * 0.5f))
                continue;
            if (cut - finalCuts[^1] >= minDur)
                finalCuts.Add(cut);
        }

        // Subdivide any span longer than maxDur (preferring nearby beat markers).
        var subdivided = new List<float> { 0f };
        for (var i = 0; i < finalCuts.Count; i++)
        {
            var spanStart = finalCuts[i];
            var spanEnd = i + 1 < finalCuts.Count ? finalCuts[i + 1] : totalDuration;
            if (i > 0)
                subdivided.Add(spanStart);

            var cursor = spanStart;
            while (spanEnd - cursor > maxDur + 0.05f)
            {
                var ideal = cursor + maxDur;
                var snapped = SnapToBeat(ideal, beatTimes, snapTol);
                if (snapped <= cursor + minDur || snapped >= spanEnd - (minDur * 0.5f))
                    snapped = MathF.Min(ideal, spanEnd - (minDur * 0.5f));
                if (snapped <= cursor + 0.25f || snapped >= spanEnd - 0.25f)
                    break;
                subdivided.Add(snapped);
                cursor = snapped;
            }
        }

        var shots = new List<CameraShot>(subdivided.Count);
        var charTracks = project.CharacterTracks;
        var primaryCharId = charTracks.Count > 0 ? charTracks[0].TrackId : null;

        for (var i = 0; i < subdivided.Count; i++)
        {
            var start = subdivided[i];
            var end = i + 1 < subdivided.Count ? subdivided[i + 1] : totalDuration;
            var dur = MathF.Max(0.25f, end - start);
            var midTime = start + (dur * 0.5f);

            var speakerId = FindActiveDialogueCharacterAt(project, midTime);
            var targetCharId = speakerId
                ?? (charTracks.Count > 0 ? charTracks[i % charTracks.Count].TrackId : primaryCharId);

            DirectorShotPreset preset;
            if (i == 0 && options.StartWithEstablishingShot)
            {
                preset = DirectorShotPreset.EstablishingWide;
            }
            else if (speakerId is not null)
            {
                preset = charTracks.Count >= 2 && (i % 2 == 1)
                    ? DirectorShotPreset.OverTheShoulder
                    : DirectorShotPreset.CloseUpPortrait;
            }
            else
            {
                preset = (i % 4) switch
                {
                    1 => DirectorShotPreset.MediumTracking,
                    2 => DirectorShotPreset.CloseUpPortrait,
                    3 => DirectorShotPreset.HeroOrbit,
                    _ => DirectorShotPreset.EstablishingWide
                };
            }

            shots.Add(new CameraShot
            {
                ShotId = $"auto_shot_{i + 1:00}",
                Label = $"Auto Shot {i + 1} ({preset})",
                StartTime = start,
                DurationSeconds = dur,
                Preset = preset,
                TargetCharacterTrackId = targetCharId
            });
        }

        return shots;
    }

    private static float SnapToBeat(float time, float[] beatTimes, float tolerance)
    {
        if (beatTimes.Length == 0 || tolerance <= 0f)
            return time;

        var best = time;
        var bestDist = tolerance;
        for (var i = 0; i < beatTimes.Length; i++)
        {
            var d = MathF.Abs(beatTimes[i] - time);
            if (d <= bestDist)
            {
                bestDist = d;
                best = beatTimes[i];
            }
        }

        return best;
    }

    private static string? FindActiveDialogueCharacterAt(SceneProject project, float timeSeconds)
    {
        foreach (var track in project.AudioTracks)
        {
            if (track.Muted || track.Role != AudioBusRole.Dialogue)
                continue;

            foreach (var clip in track.Clips)
            {
                var clipEnd = clip.StartTime + MathF.Max(0.1f, clip.DurationSeconds);
                if (timeSeconds >= clip.StartTime && timeSeconds <= clipEnd &&
                    !string.IsNullOrWhiteSpace(clip.TargetCharacterTrackId))
                {
                    return clip.TargetCharacterTrackId;
                }
            }
        }

        return null;
    }
}
