using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.SceneGraph;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Serializable snapshot representation of a <see cref="SceneProject"/> (`project.json` inside `.mrender` or standalone).
/// </summary>
public sealed record SceneProjectSnapshot
{
    public const int CurrentSchemaVersion = 1;

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("project_id")]
    public required string ProjectId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("frame_rate")]
    public int FrameRate { get; init; } = 30;

    [JsonPropertyName("duration_override_seconds")]
    public float? DurationOverrideSeconds { get; init; }

    [JsonPropertyName("character_tracks")]
    public IReadOnlyList<CharacterTrack> CharacterTracks { get; init; } = [];

    [JsonPropertyName("character_graphs")]
    public IReadOnlyList<SceneFlowGraphSnapshot> CharacterGraphs { get; init; } = [];

    [JsonPropertyName("camera_track")]
    public CameraTrack CameraTrack { get; init; } = new();

    [JsonPropertyName("environment_track")]
    public EnvironmentTrack EnvironmentTrack { get; init; } = new();

    [JsonPropertyName("audio_tracks")]
    public IReadOnlyList<AudioTrack> AudioTracks { get; init; } = [];
}

/// <summary>
/// Engine-agnostic project and multi-track timeline container coordinating per-character
/// <see cref="SceneFlowGraph"/>s, camera shots, Lookbook lighting/environment presets, and audio tracks.
/// All mutations are designed to be driven via reversible <see cref="Commands.IEditCommand"/>s.
/// </summary>
public sealed class SceneProject
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    private readonly List<CharacterTrack> _characterTracks = [];
    private readonly Dictionary<string, SceneFlowGraph> _characterGraphs = new(StringComparer.Ordinal);
    private readonly List<AudioTrack> _audioTracks = [];

    public SceneProject(string projectId, string name = "Untitled Scene", int frameRate = 30)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (frameRate < 1 || frameRate > 240)
            throw new ArgumentOutOfRangeException(nameof(frameRate), "frameRate must be in [1, 240].");

        ProjectId = projectId;
        Name = name;
        FrameRate = frameRate;
    }

    public string ProjectId { get; }
    public string Name { get; private set; }
    public int FrameRate { get; private set; }
    public float? DurationOverrideSeconds { get; private set; }

    public IReadOnlyList<CharacterTrack> CharacterTracks => _characterTracks;
    public IReadOnlyDictionary<string, SceneFlowGraph> CharacterGraphs => _characterGraphs;
    public CameraTrack CameraTrack { get; private set; } = new();
    public EnvironmentTrack EnvironmentTrack { get; private set; } = new();
    public IReadOnlyList<AudioTrack> AudioTracks => _audioTracks;

    public (string PreviousName, int PreviousFrameRate, float? PreviousDurationOverride) SetProjectSettings(
        string name,
        int frameRate,
        float? durationOverrideSeconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (frameRate < 1 || frameRate > 240)
            throw new ArgumentOutOfRangeException(nameof(frameRate), "frameRate must be in [1, 240].");
        if (durationOverrideSeconds is float dur && (!float.IsFinite(dur) || dur <= 0f))
            throw new ArgumentOutOfRangeException(nameof(durationOverrideSeconds), "durationOverrideSeconds must be > 0 when set.");

        var previous = (Name, FrameRate, DurationOverrideSeconds);
        Name = name;
        FrameRate = frameRate;
        DurationOverrideSeconds = durationOverrideSeconds;
        return previous;
    }

    // --- Character Tracks & Graphs ---

    public void AddCharacterTrack(CharacterTrack track, SceneFlowGraph? graph = null, int? insertIndex = null)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentException.ThrowIfNullOrWhiteSpace(track.TrackId);
        ArgumentException.ThrowIfNullOrWhiteSpace(track.GraphId);

        if (_characterTracks.Any(t => string.Equals(t.TrackId, track.TrackId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"CharacterTrack '{track.TrackId}' already exists in project '{ProjectId}'.");

        if (graph is not null)
        {
            if (!string.Equals(graph.GraphId, track.GraphId, StringComparison.Ordinal))
                throw new InvalidOperationException($"Provided SceneFlowGraph '{graph.GraphId}' does not match track.GraphId '{track.GraphId}'.");

            if (_characterGraphs.TryGetValue(graph.GraphId, out var existingGraph) && !ReferenceEquals(existingGraph, graph))
                throw new InvalidOperationException($"SceneFlowGraph '{graph.GraphId}' is already registered with a different instance.");

            _characterGraphs[graph.GraphId] = graph;
        }
        else if (!_characterGraphs.ContainsKey(track.GraphId))
        {
            _characterGraphs[track.GraphId] = new SceneFlowGraph(track.GraphId);
        }

        if (insertIndex is int idx)
        {
            var clampedIdx = Math.Clamp(idx, 0, _characterTracks.Count);
            _characterTracks.Insert(clampedIdx, track);
        }
        else
        {
            _characterTracks.Add(track);
        }
    }

    public (CharacterTrack RemovedTrack, SceneFlowGraph? RemovedOrphanGraph, int OriginalIndex) RemoveCharacterTrack(string trackId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);

        var index = _characterTracks.FindIndex(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var removedTrack = _characterTracks[index];
        _characterTracks.RemoveAt(index);

        SceneFlowGraph? orphanGraph = null;
        var stillReferenced = _characterTracks.Any(t => string.Equals(t.GraphId, removedTrack.GraphId, StringComparison.Ordinal));
        if (!stillReferenced && _characterGraphs.Remove(removedTrack.GraphId, out var g))
            orphanGraph = g;

        return (removedTrack, orphanGraph, index);
    }

    public CharacterTrack UpdateCharacterTrack(CharacterTrack updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.TrackId);

        var index = _characterTracks.FindIndex(t => string.Equals(t.TrackId, updated.TrackId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"CharacterTrack '{updated.TrackId}' does not exist in project '{ProjectId}'.");

        if (!_characterGraphs.ContainsKey(updated.GraphId))
            throw new KeyNotFoundException($"Referenced SceneFlowGraph '{updated.GraphId}' does not exist in project '{ProjectId}'.");

        var previous = _characterTracks[index];
        _characterTracks[index] = updated;
        return previous;
    }

    public CharacterTrack? TryGetCharacterTrack(string trackId)
    {
        return _characterTracks.FirstOrDefault(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
    }

    public SceneFlowGraph GetGraphForTrack(string trackId)
    {
        var track = TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        if (!_characterGraphs.TryGetValue(track.GraphId, out var graph))
            throw new KeyNotFoundException($"SceneFlowGraph '{track.GraphId}' for track '{trackId}' does not exist.");

        return graph;
    }

    // --- Camera Track ---

    public bool SetCameraTrackEnabled(bool enabled)
    {
        var previous = CameraTrack.Enabled;
        CameraTrack = CameraTrack with { Enabled = enabled };
        return previous;
    }

    public void AddCameraShot(CameraShot shot)
    {
        ArgumentNullException.ThrowIfNull(shot);
        ArgumentException.ThrowIfNullOrWhiteSpace(shot.ShotId);

        if (CameraTrack.Shots.Any(s => string.Equals(s.ShotId, shot.ShotId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"CameraShot '{shot.ShotId}' already exists.");

        var updatedShots = CameraTrack.Shots
            .Append(shot)
            .OrderBy(s => s.StartTime)
            .ThenBy(s => s.ShotId, StringComparer.Ordinal)
            .ToArray();

        CameraTrack = CameraTrack with { Shots = updatedShots };
    }

    public CameraShot RemoveCameraShot(string shotId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shotId);

        var existing = CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"CameraShot '{shotId}' does not exist.");

        var updatedShots = CameraTrack.Shots
            .Where(s => !string.Equals(s.ShotId, shotId, StringComparison.Ordinal))
            .ToArray();

        CameraTrack = CameraTrack with { Shots = updatedShots };
        return existing;
    }

    public CameraShot UpdateCameraShot(CameraShot updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.ShotId);

        var previous = CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, updated.ShotId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"CameraShot '{updated.ShotId}' does not exist.");

        var updatedShots = CameraTrack.Shots
            .Select(s => string.Equals(s.ShotId, updated.ShotId, StringComparison.Ordinal) ? updated : s)
            .OrderBy(s => s.StartTime)
            .ThenBy(s => s.ShotId, StringComparer.Ordinal)
            .ToArray();

        CameraTrack = CameraTrack with { Shots = updatedShots };
        return previous;
    }

    // --- Environment / Lookbook Track ---

    public LookbookPresetId SetDefaultLookbookPreset(LookbookPresetId preset)
    {
        var previous = EnvironmentTrack.DefaultPreset;
        EnvironmentTrack = EnvironmentTrack with { DefaultPreset = preset };
        return previous;
    }

    public void AddEnvironmentCue(EnvironmentCue cue)
    {
        ArgumentNullException.ThrowIfNull(cue);
        ArgumentException.ThrowIfNullOrWhiteSpace(cue.CueId);

        if (EnvironmentTrack.Cues.Any(c => string.Equals(c.CueId, cue.CueId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"EnvironmentCue '{cue.CueId}' already exists.");

        var updatedCues = EnvironmentTrack.Cues
            .Append(cue)
            .OrderBy(c => c.StartTime)
            .ThenBy(c => c.CueId, StringComparer.Ordinal)
            .ToArray();

        EnvironmentTrack = EnvironmentTrack with { Cues = updatedCues };
    }

    public EnvironmentCue RemoveEnvironmentCue(string cueId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cueId);

        var existing = EnvironmentTrack.Cues.FirstOrDefault(c => string.Equals(c.CueId, cueId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"EnvironmentCue '{cueId}' does not exist.");

        var updatedCues = EnvironmentTrack.Cues
            .Where(c => !string.Equals(c.CueId, cueId, StringComparison.Ordinal))
            .ToArray();

        EnvironmentTrack = EnvironmentTrack with { Cues = updatedCues };
        return existing;
    }

    public EnvironmentCue UpdateEnvironmentCue(EnvironmentCue updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.CueId);

        var previous = EnvironmentTrack.Cues.FirstOrDefault(c => string.Equals(c.CueId, updated.CueId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"EnvironmentCue '{updated.CueId}' does not exist.");

        var updatedCues = EnvironmentTrack.Cues
            .Select(c => string.Equals(c.CueId, updated.CueId, StringComparison.Ordinal) ? updated : c)
            .OrderBy(c => c.StartTime)
            .ThenBy(c => c.CueId, StringComparer.Ordinal)
            .ToArray();

        EnvironmentTrack = EnvironmentTrack with { Cues = updatedCues };
        return previous;
    }

    // --- Audio Tracks & Clips ---

    public void AddAudioTrack(AudioTrack track, int? insertIndex = null)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentException.ThrowIfNullOrWhiteSpace(track.TrackId);

        if (_audioTracks.Any(t => string.Equals(t.TrackId, track.TrackId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"AudioTrack '{track.TrackId}' already exists.");

        if (insertIndex is int idx)
            _audioTracks.Insert(Math.Clamp(idx, 0, _audioTracks.Count), track);
        else
            _audioTracks.Add(track);
    }

    public (AudioTrack RemovedTrack, int OriginalIndex) RemoveAudioTrack(string trackId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);

        var index = _audioTracks.FindIndex(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"AudioTrack '{trackId}' does not exist.");

        var removed = _audioTracks[index];
        _audioTracks.RemoveAt(index);
        return (removed, index);
    }

    public AudioTrack UpdateAudioTrack(AudioTrack updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.TrackId);

        var index = _audioTracks.FindIndex(t => string.Equals(t.TrackId, updated.TrackId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"AudioTrack '{updated.TrackId}' does not exist.");

        var previous = _audioTracks[index];
        _audioTracks[index] = updated;
        return previous;
    }

    public void AddAudioClip(string audioTrackId, AudioTrackClip clip)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audioTrackId);
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentException.ThrowIfNullOrWhiteSpace(clip.ClipId);

        var index = _audioTracks.FindIndex(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"AudioTrack '{audioTrackId}' does not exist.");

        var track = _audioTracks[index];
        if (track.Clips.Any(c => string.Equals(c.ClipId, clip.ClipId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"AudioTrackClip '{clip.ClipId}' already exists on track '{audioTrackId}'.");

        var updatedClips = track.Clips
            .Append(clip)
            .OrderBy(c => c.StartTime)
            .ThenBy(c => c.ClipId, StringComparer.Ordinal)
            .ToArray();

        _audioTracks[index] = track with { Clips = updatedClips };
    }

    public AudioTrackClip RemoveAudioClip(string audioTrackId, string clipId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audioTrackId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clipId);

        var index = _audioTracks.FindIndex(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"AudioTrack '{audioTrackId}' does not exist.");

        var track = _audioTracks[index];
        var existing = track.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"AudioTrackClip '{clipId}' does not exist on track '{audioTrackId}'.");

        _audioTracks[index] = track with
        {
            Clips = track.Clips.Where(c => !string.Equals(c.ClipId, clipId, StringComparison.Ordinal)).ToArray()
        };
        return existing;
    }

    public AudioTrackClip UpdateAudioClip(string audioTrackId, AudioTrackClip updated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audioTrackId);
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.ClipId);

        var index = _audioTracks.FindIndex(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"AudioTrack '{audioTrackId}' does not exist.");

        var track = _audioTracks[index];
        var previous = track.Clips.FirstOrDefault(c => string.Equals(c.ClipId, updated.ClipId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"AudioTrackClip '{updated.ClipId}' does not exist on track '{audioTrackId}'.");

        var updatedClips = track.Clips
            .Select(c => string.Equals(c.ClipId, updated.ClipId, StringComparison.Ordinal) ? updated : c)
            .OrderBy(c => c.StartTime)
            .ThenBy(c => c.ClipId, StringComparer.Ordinal)
            .ToArray();

        _audioTracks[index] = track with { Clips = updatedClips };
        return previous;
    }

    // --- Validation & Serialization ---

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (FrameRate < 1 || FrameRate > 240)
            errors.Add("frame_rate must be in [1, 240].");
        if (DurationOverrideSeconds is float dur && (!float.IsFinite(dur) || dur <= 0f))
            errors.Add("duration_override_seconds must be > 0 when specified.");

        foreach (var track in _characterTracks)
        {
            errors.AddRange(track.Validate());
            if (!_characterGraphs.ContainsKey(track.GraphId))
                errors.Add($"CharacterTrack '{track.TrackId}' references missing graph '{track.GraphId}'.");
        }

        foreach (var shot in CameraTrack.Shots)
            errors.AddRange(shot.Validate());

        foreach (var cue in EnvironmentTrack.Cues)
            errors.AddRange(cue.Validate());

        foreach (var audioTrack in _audioTracks)
            errors.AddRange(audioTrack.Validate());

        return errors;
    }

    public SceneProjectSnapshot ToSnapshot() => new()
    {
        ProjectId = ProjectId,
        Name = Name,
        FrameRate = FrameRate,
        DurationOverrideSeconds = DurationOverrideSeconds,
        CharacterTracks = _characterTracks.ToArray(),
        CharacterGraphs = _characterGraphs.Values
            .OrderBy(g => g.GraphId, StringComparer.Ordinal)
            .Select(g => g.ToSnapshot())
            .ToArray(),
        CameraTrack = CameraTrack,
        EnvironmentTrack = EnvironmentTrack,
        AudioTracks = _audioTracks.ToArray()
    };

    public static SceneProject FromSnapshot(SceneProjectSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var project = new SceneProject(snapshot.ProjectId, snapshot.Name, snapshot.FrameRate);
        if (snapshot.DurationOverrideSeconds is not null)
            project.SetProjectSettings(snapshot.Name, snapshot.FrameRate, snapshot.DurationOverrideSeconds);

        var graphsById = new Dictionary<string, SceneFlowGraph>(StringComparer.Ordinal);
        foreach (var graphSnap in snapshot.CharacterGraphs)
            graphsById[graphSnap.GraphId] = SceneFlowGraph.FromSnapshot(graphSnap);

        foreach (var track in snapshot.CharacterTracks)
        {
            graphsById.TryGetValue(track.GraphId, out var graph);
            project.AddCharacterTrack(track, graph);
        }

        // Preserve any unattached graphs present in snapshot.
        foreach (var (graphId, graph) in graphsById)
            project._characterGraphs.TryAdd(graphId, graph);

        project.CameraTrack = new CameraTrack
        {
            TrackId = snapshot.CameraTrack.TrackId,
            Enabled = snapshot.CameraTrack.Enabled,
            Shots = snapshot.CameraTrack.Shots
                .OrderBy(s => s.StartTime)
                .ThenBy(s => s.ShotId, StringComparer.Ordinal)
                .ToArray()
        };

        project.EnvironmentTrack = new EnvironmentTrack
        {
            TrackId = snapshot.EnvironmentTrack.TrackId,
            DefaultPreset = snapshot.EnvironmentTrack.DefaultPreset,
            Cues = snapshot.EnvironmentTrack.Cues
                .OrderBy(c => c.StartTime)
                .ThenBy(c => c.CueId, StringComparer.Ordinal)
                .ToArray()
        };

        foreach (var audioTrack in snapshot.AudioTracks)
        {
            project.AddAudioTrack(audioTrack with
            {
                Clips = audioTrack.Clips
                    .OrderBy(c => c.StartTime)
                    .ThenBy(c => c.ClipId, StringComparer.Ordinal)
                    .ToArray()
            });
        }

        return project;
    }

    public string ToJson() => JsonSerializer.Serialize(ToSnapshot(), JsonOptions);

    public static SceneProject FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        var snapshot = JsonSerializer.Deserialize<SceneProjectSnapshot>(json, JsonOptions)
            ?? throw new InvalidDataException("SceneProject JSON deserialized to null.");

        return FromSnapshot(snapshot);
    }
}
