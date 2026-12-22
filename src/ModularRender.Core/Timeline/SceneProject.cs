using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Plugins;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Shaders;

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

    [JsonPropertyName("props")]
    public IReadOnlyList<SceneProp> Props { get; init; } = [];

    [JsonPropertyName("sceneries")]
    public IReadOnlyList<SceneScenery> Sceneries { get; init; } = [];

    [JsonPropertyName("sync_groups")]
    public IReadOnlyList<MultiCharacterSyncGroup> SyncGroups { get; init; } = [];

    [JsonPropertyName("custom_shaders")]
    public IReadOnlyList<CustomShaderAttachment> CustomShaders { get; init; } = [];

    [JsonPropertyName("timeline_markers")]
    public IReadOnlyList<TimelineMarker> TimelineMarkers { get; init; } = [];

    [JsonPropertyName("lights")]
    public IReadOnlyList<SceneLight> Lights { get; init; } = [];

    [JsonPropertyName("plugin_properties")]
    public IReadOnlyList<PluginPropertyValueEntry>? PluginProperties { get; init; }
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
    private readonly List<SceneProp> _props = [];
    private readonly List<SceneScenery> _sceneries = [];
    private readonly List<MultiCharacterSyncGroup> _syncGroups = [];
    private readonly List<CustomShaderAttachment> _customShaders = [];
    private readonly List<TimelineMarker> _timelineMarkers = [];
    private readonly List<SceneLight> _lights = [];
    private readonly List<PluginPropertyValueEntry> _pluginProperties = [];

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
    public IReadOnlyList<SceneProp> Props => _props;
    public IReadOnlyList<SceneScenery> Sceneries => _sceneries;
    public IReadOnlyList<MultiCharacterSyncGroup> SyncGroups => _syncGroups;
    public IReadOnlyList<CustomShaderAttachment> CustomShaders => _customShaders;
    public IReadOnlyList<TimelineMarker> TimelineMarkers => _timelineMarkers;
    public IReadOnlyList<SceneLight> Lights => _lights;
    public IReadOnlyList<PluginPropertyValueEntry> PluginProperties => _pluginProperties;

    // --- Plugin Custom Inspector Properties ---

    public string? GetPluginProperty(
        string pluginId,
        PluginInspectorTargetKind targetKind,
        string targetId,
        string propertyId)
    {
        if (string.IsNullOrWhiteSpace(pluginId) ||
            string.IsNullOrWhiteSpace(targetId) ||
            string.IsNullOrWhiteSpace(propertyId))
        {
            return null;
        }

        for (var i = 0; i < _pluginProperties.Count; i++)
        {
            var entry = _pluginProperties[i];
            if (string.Equals(entry.PluginId, pluginId, StringComparison.Ordinal) &&
                entry.TargetKind == targetKind &&
                string.Equals(entry.TargetId, targetId, StringComparison.Ordinal) &&
                string.Equals(entry.PropertyId, propertyId, StringComparison.Ordinal))
            {
                return entry.Value;
            }
        }

        return null;
    }

    public (bool Existed, string? PreviousValue) SetPluginProperty(
        string pluginId,
        PluginInspectorTargetKind targetKind,
        string targetId,
        string propertyId,
        string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyId);

        var normalizedValue = value ?? string.Empty;
        for (var i = 0; i < _pluginProperties.Count; i++)
        {
            var entry = _pluginProperties[i];
            if (string.Equals(entry.PluginId, pluginId, StringComparison.Ordinal) &&
                entry.TargetKind == targetKind &&
                string.Equals(entry.TargetId, targetId, StringComparison.Ordinal) &&
                string.Equals(entry.PropertyId, propertyId, StringComparison.Ordinal))
            {
                var prev = entry.Value;
                _pluginProperties[i] = entry with { Value = normalizedValue };
                return (true, prev);
            }
        }

        _pluginProperties.Add(new PluginPropertyValueEntry
        {
            PluginId = pluginId,
            TargetKind = targetKind,
            TargetId = targetId,
            PropertyId = propertyId,
            Value = normalizedValue
        });
        return (false, null);
    }

    public (bool Existed, string? PreviousValue) RemovePluginProperty(
        string pluginId,
        PluginInspectorTargetKind targetKind,
        string targetId,
        string propertyId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyId);

        for (var i = 0; i < _pluginProperties.Count; i++)
        {
            var entry = _pluginProperties[i];
            if (string.Equals(entry.PluginId, pluginId, StringComparison.Ordinal) &&
                entry.TargetKind == targetKind &&
                string.Equals(entry.TargetId, targetId, StringComparison.Ordinal) &&
                string.Equals(entry.PropertyId, propertyId, StringComparison.Ordinal))
            {
                var prev = entry.Value;
                _pluginProperties.RemoveAt(i);
                return (true, prev);
            }
        }

        return (false, null);
    }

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

    public void RegisterGraph(SceneFlowGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (_characterGraphs.TryGetValue(graph.GraphId, out var existing) && !ReferenceEquals(existing, graph))
            throw new InvalidOperationException($"SceneFlowGraph '{graph.GraphId}' is already registered with a different instance.");

        _characterGraphs[graph.GraphId] = graph;
    }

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

        foreach (var layer in track.EffectiveTimelines)
        {
            if (!_characterGraphs.ContainsKey(layer.GraphId))
                _characterGraphs[layer.GraphId] = new SceneFlowGraph(layer.GraphId);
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
        var (removedTrack, removedGraphs, originalIndex) = RemoveCharacterTrackWithGraphs(trackId);
        removedGraphs.TryGetValue(removedTrack.GraphId, out var primaryGraph);
        return (removedTrack, primaryGraph, originalIndex);
    }

    public (CharacterTrack RemovedTrack, IReadOnlyDictionary<string, SceneFlowGraph> RemovedOrphanGraphs, int OriginalIndex) RemoveCharacterTrackWithGraphs(string trackId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);

        var index = _characterTracks.FindIndex(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var removedTrack = _characterTracks[index];
        _characterTracks.RemoveAt(index);

        var candidateGraphIds = new HashSet<string>(StringComparer.Ordinal) { removedTrack.GraphId };
        foreach (var layer in removedTrack.EffectiveTimelines)
            candidateGraphIds.Add(layer.GraphId);

        var removedOrphans = new Dictionary<string, SceneFlowGraph>(StringComparer.Ordinal);
        foreach (var graphId in candidateGraphIds)
        {
            if (!IsGraphReferencedByAnyTrack(graphId) && _characterGraphs.Remove(graphId, out var g))
                removedOrphans[graphId] = g;
        }

        return (removedTrack, removedOrphans, index);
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

        foreach (var layer in updated.EffectiveTimelines)
        {
            if (!_characterGraphs.ContainsKey(layer.GraphId))
                throw new KeyNotFoundException($"Referenced SceneFlowGraph '{layer.GraphId}' for timeline '{layer.LayerId}' does not exist in project '{ProjectId}'.");
        }

        var previous = _characterTracks[index];
        var normalized = updated;
        if (updated.Timelines is { Count: 1 } singleList &&
            ReferenceEquals(previous.Timelines, updated.Timelines))
        {
            // Keep single-layer timeline synchronized when caller edits CharacterTrack scalar StartOffset/LoopTrack directly.
            var first = singleList[0];
            if (MathF.Abs(first.StartOffsetSeconds - updated.StartOffsetSeconds) > 1e-6f ||
                first.LoopLayer != updated.LoopTrack ||
                !string.Equals(first.GraphId, updated.GraphId, StringComparison.Ordinal))
            {
                normalized = updated with
                {
                    Timelines =
                    [
                        first with
                        {
                            GraphId = updated.GraphId,
                            StartOffsetSeconds = updated.StartOffsetSeconds,
                            LoopLayer = updated.LoopTrack
                        }
                    ]
                };
            }
        }

        _characterTracks[index] = normalized;
        return previous;
    }

    /// <summary>
    /// Appends (by default, below lowest priority) or inserts an animation timeline layer onto <paramref name="trackId"/>.
    /// </summary>
    public void AddCharacterTimelineLayer(
        string trackId,
        CharacterTimelineLayer layer,
        SceneFlowGraph? graph = null,
        int? insertIndex = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentException.ThrowIfNullOrWhiteSpace(layer.LayerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(layer.GraphId);

        var trackIdx = _characterTracks.FindIndex(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
        if (trackIdx < 0)
            throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var track = _characterTracks[trackIdx];
        var layers = track.EffectiveTimelines.ToList();
        if (layers.Any(l => string.Equals(l.LayerId, layer.LayerId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"Timeline layer '{layer.LayerId}' already exists on character '{trackId}'.");

        if (graph is not null)
        {
            if (!string.Equals(graph.GraphId, layer.GraphId, StringComparison.Ordinal))
                throw new InvalidOperationException($"Provided SceneFlowGraph '{graph.GraphId}' does not match layer.GraphId '{layer.GraphId}'.");

            if (_characterGraphs.TryGetValue(graph.GraphId, out var existing) && !ReferenceEquals(existing, graph))
                throw new InvalidOperationException($"SceneFlowGraph '{graph.GraphId}' is already registered with a different instance.");

            _characterGraphs[graph.GraphId] = graph;
        }
        else if (!_characterGraphs.ContainsKey(layer.GraphId))
        {
            _characterGraphs[layer.GraphId] = new SceneFlowGraph(layer.GraphId);
        }

        if (insertIndex is int idx)
            layers.Insert(Math.Clamp(idx, 0, layers.Count), layer);
        else
            layers.Add(layer);

        _characterTracks[trackIdx] = SyncCharacterTrackWithLayers(track, layers);
    }

    public (CharacterTimelineLayer RemovedLayer, SceneFlowGraph? RemovedOrphanGraph, int OriginalIndex) RemoveCharacterTimelineLayer(
        string trackId,
        string layerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);

        var trackIdx = _characterTracks.FindIndex(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
        if (trackIdx < 0)
            throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var track = _characterTracks[trackIdx];
        var layers = track.EffectiveTimelines.ToList();
        if (layers.Count <= 1)
            throw new InvalidOperationException($"Cannot remove the last remaining timeline layer on character '{trackId}'.");

        var layerIdx = layers.FindIndex(l => string.Equals(l.LayerId, layerId, StringComparison.Ordinal));
        if (layerIdx < 0)
            throw new KeyNotFoundException($"Timeline layer '{layerId}' does not exist on character '{trackId}'.");

        var removedLayer = layers[layerIdx];
        layers.RemoveAt(layerIdx);
        _characterTracks[trackIdx] = SyncCharacterTrackWithLayers(track, layers);

        SceneFlowGraph? orphanGraph = null;
        if (!IsGraphReferencedByAnyTrack(removedLayer.GraphId) && _characterGraphs.Remove(removedLayer.GraphId, out var g))
            orphanGraph = g;

        return (removedLayer, orphanGraph, layerIdx);
    }

    public CharacterTimelineLayer UpdateCharacterTimelineLayer(string trackId, CharacterTimelineLayer updatedLayer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentNullException.ThrowIfNull(updatedLayer);
        ArgumentException.ThrowIfNullOrWhiteSpace(updatedLayer.LayerId);

        var trackIdx = _characterTracks.FindIndex(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
        if (trackIdx < 0)
            throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        if (!_characterGraphs.ContainsKey(updatedLayer.GraphId))
            throw new KeyNotFoundException($"Referenced SceneFlowGraph '{updatedLayer.GraphId}' does not exist in project '{ProjectId}'.");

        var track = _characterTracks[trackIdx];
        var layers = track.EffectiveTimelines.ToList();
        var layerIdx = layers.FindIndex(l => string.Equals(l.LayerId, updatedLayer.LayerId, StringComparison.Ordinal));
        if (layerIdx < 0)
            throw new KeyNotFoundException($"Timeline layer '{updatedLayer.LayerId}' does not exist on character '{trackId}'.");

        var previous = layers[layerIdx];
        layers[layerIdx] = updatedLayer;
        _characterTracks[trackIdx] = SyncCharacterTrackWithLayers(track, layers);
        return previous;
    }

    public (int FromIndex, int ToIndex) ReorderCharacterTimelineLayer(string trackId, int fromIndex, int toIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);

        var trackIdx = _characterTracks.FindIndex(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
        if (trackIdx < 0)
            throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var track = _characterTracks[trackIdx];
        var layers = track.EffectiveTimelines.ToList();
        if (fromIndex < 0 || fromIndex >= layers.Count)
            throw new ArgumentOutOfRangeException(nameof(fromIndex));

        var clampedTarget = Math.Clamp(toIndex, 0, layers.Count - 1);
        if (fromIndex == clampedTarget)
            return (fromIndex, clampedTarget);

        var item = layers[fromIndex];
        layers.RemoveAt(fromIndex);
        layers.Insert(clampedTarget, item);
        _characterTracks[trackIdx] = SyncCharacterTrackWithLayers(track, layers);
        return (fromIndex, clampedTarget);
    }

    public CharacterTrack? TryGetCharacterTrack(string trackId)
    {
        return _characterTracks.FirstOrDefault(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
    }

    public CharacterTimelineLayer? TryGetTimelineLayer(string trackId, string layerId)
    {
        var track = TryGetCharacterTrack(trackId);
        return track?.EffectiveTimelines.FirstOrDefault(l => string.Equals(l.LayerId, layerId, StringComparison.Ordinal));
    }

    public SceneFlowGraph GetGraphForTrack(string trackId)
    {
        return GetGraphForLayer(trackId, layerId: null);
    }

    public SceneFlowGraph GetGraphForLayer(string trackId, string? layerId = null)
    {
        var track = TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var targetLayer = string.IsNullOrWhiteSpace(layerId)
            ? track.EffectiveTimelines[0]
            : track.EffectiveTimelines.FirstOrDefault(l => string.Equals(l.LayerId, layerId, StringComparison.Ordinal))
              ?? throw new KeyNotFoundException($"Timeline layer '{layerId}' does not exist on CharacterTrack '{trackId}'.");

        if (!_characterGraphs.TryGetValue(targetLayer.GraphId, out var graph))
            throw new KeyNotFoundException($"SceneFlowGraph '{targetLayer.GraphId}' for track '{trackId}' layer '{targetLayer.LayerId}' does not exist.");

        return graph;
    }

    private bool IsGraphReferencedByAnyTrack(string graphId)
    {
        for (var i = 0; i < _characterTracks.Count; i++)
        {
            var t = _characterTracks[i];
            if (string.Equals(t.GraphId, graphId, StringComparison.Ordinal))
                return true;

            var layers = t.EffectiveTimelines;
            for (var j = 0; j < layers.Count; j++)
            {
                if (string.Equals(layers[j].GraphId, graphId, StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }

    private static CharacterTrack SyncCharacterTrackWithLayers(CharacterTrack track, List<CharacterTimelineLayer> layers)
    {
        var primary = layers[0];
        return track with
        {
            GraphId = primary.GraphId,
            StartOffsetSeconds = primary.StartOffsetSeconds,
            LoopTrack = primary.LoopLayer,
            Timelines = layers.ToArray()
        };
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

    public EnvironmentTrack SetEnvironmentTrack(EnvironmentTrack updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        var previous = EnvironmentTrack;
        EnvironmentTrack = updated with
        {
            Cues = updated.Cues
                .OrderBy(c => c.StartTime)
                .ThenBy(c => c.CueId, StringComparer.Ordinal)
                .ToArray()
        };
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

    // --- Environment Post-FX Keyframes (Step 6.9) ---

    public PostFxKeyframe? TryGetPostFxKeyframe(string keyframeId)
    {
        var kfs = EnvironmentTrack.PostFx?.Keyframes;
        return kfs?.FirstOrDefault(k => string.Equals(k.KeyframeId, keyframeId, StringComparison.Ordinal));
    }

    public void AddPostFxKeyframe(PostFxKeyframe keyframe)
    {
        ArgumentNullException.ThrowIfNull(keyframe);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyframe.KeyframeId);

        var postFx = EnvironmentTrack.PostFx ?? new EnvironmentPostFxSettings();
        if (postFx.Keyframes.Any(k => string.Equals(k.KeyframeId, keyframe.KeyframeId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"PostFxKeyframe '{keyframe.KeyframeId}' already exists.");

        var normalized = keyframe with { TimeSeconds = MathF.Round(MathF.Max(0f, keyframe.TimeSeconds), 3) };
        var updated = PostFxCurveEvaluator.OrderKeyframes(postFx.Keyframes.Append(normalized).ToArray());
        EnvironmentTrack = EnvironmentTrack with { PostFx = postFx with { Keyframes = updated } };
    }

    public PostFxKeyframe UpdatePostFxKeyframe(PostFxKeyframe updatedKeyframe)
    {
        ArgumentNullException.ThrowIfNull(updatedKeyframe);
        ArgumentException.ThrowIfNullOrWhiteSpace(updatedKeyframe.KeyframeId);

        var postFx = EnvironmentTrack.PostFx ?? new EnvironmentPostFxSettings();
        var previous = postFx.Keyframes.FirstOrDefault(k => string.Equals(k.KeyframeId, updatedKeyframe.KeyframeId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"PostFxKeyframe '{updatedKeyframe.KeyframeId}' does not exist.");

        var normalized = updatedKeyframe with { TimeSeconds = MathF.Round(MathF.Max(0f, updatedKeyframe.TimeSeconds), 3) };
        var updated = PostFxCurveEvaluator.OrderKeyframes(
            postFx.Keyframes.Select(k => string.Equals(k.KeyframeId, updatedKeyframe.KeyframeId, StringComparison.Ordinal) ? normalized : k).ToArray());
        EnvironmentTrack = EnvironmentTrack with { PostFx = postFx with { Keyframes = updated } };
        return previous;
    }

    public PostFxKeyframe RemovePostFxKeyframe(string keyframeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyframeId);

        var postFx = EnvironmentTrack.PostFx ?? new EnvironmentPostFxSettings();
        var existing = postFx.Keyframes.FirstOrDefault(k => string.Equals(k.KeyframeId, keyframeId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"PostFxKeyframe '{keyframeId}' does not exist.");

        var updated = postFx.Keyframes
            .Where(k => !string.Equals(k.KeyframeId, keyframeId, StringComparison.Ordinal))
            .ToArray();
        EnvironmentTrack = EnvironmentTrack with { PostFx = postFx with { Keyframes = updated } };
        return existing;
    }

    // --- Character State Cues (Timed Mesh Visibility & Physics Toggles) ---

    public CharacterStateCue? TryGetCharacterStateCue(string trackId, string cueId)
    {
        var track = TryGetCharacterTrack(trackId);
        return track?.StateCues.FirstOrDefault(c => string.Equals(c.CueId, cueId, StringComparison.Ordinal));
    }

    public void AddCharacterStateCue(string trackId, CharacterStateCue cue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentNullException.ThrowIfNull(cue);
        ArgumentException.ThrowIfNullOrWhiteSpace(cue.CueId);

        var track = TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        if (track.StateCues.Any(c => string.Equals(c.CueId, cue.CueId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"CharacterStateCue '{cue.CueId}' already exists on track '{trackId}'.");

        var updatedCues = track.StateCues
            .Append(cue)
            .OrderBy(c => c.StartTime)
            .ThenBy(c => c.CueId, StringComparer.Ordinal)
            .ToArray();

        UpdateCharacterTrack(track with { StateCues = updatedCues });
    }

    public CharacterStateCue RemoveCharacterStateCue(string trackId, string cueId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentException.ThrowIfNullOrWhiteSpace(cueId);

        var track = TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var existing = track.StateCues.FirstOrDefault(c => string.Equals(c.CueId, cueId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"CharacterStateCue '{cueId}' does not exist on track '{trackId}'.");

        var updatedCues = track.StateCues
            .Where(c => !string.Equals(c.CueId, cueId, StringComparison.Ordinal))
            .ToArray();

        UpdateCharacterTrack(track with { StateCues = updatedCues });
        return existing;
    }

    public CharacterStateCue UpdateCharacterStateCue(string trackId, CharacterStateCue updated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.CueId);

        var track = TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var previous = track.StateCues.FirstOrDefault(c => string.Equals(c.CueId, updated.CueId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"CharacterStateCue '{updated.CueId}' does not exist on track '{trackId}'.");

        var updatedCues = track.StateCues
            .Select(c => string.Equals(c.CueId, updated.CueId, StringComparison.Ordinal) ? updated : c)
            .OrderBy(c => c.StartTime)
            .ThenBy(c => c.CueId, StringComparer.Ordinal)
            .ToArray();

        UpdateCharacterTrack(track with { StateCues = updatedCues });
        return previous;
    }

    // --- Character Ragdoll Spans (Step 3.5 Deterministic Ragdoll) ---

    public CharacterRagdollSpan? TryGetCharacterRagdollSpan(string trackId, string spanId)
    {
        var track = TryGetCharacterTrack(trackId);
        return track?.RagdollSpans.FirstOrDefault(s => string.Equals(s.SpanId, spanId, StringComparison.Ordinal));
    }

    public void AddCharacterRagdollSpan(string trackId, CharacterRagdollSpan span)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentNullException.ThrowIfNull(span);
        ArgumentException.ThrowIfNullOrWhiteSpace(span.SpanId);

        var track = TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        if (track.RagdollSpans.Any(s => string.Equals(s.SpanId, span.SpanId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"CharacterRagdollSpan '{span.SpanId}' already exists on track '{trackId}'.");

        var updatedSpans = track.RagdollSpans
            .Append(span)
            .OrderBy(s => s.StartTime)
            .ThenBy(s => s.SpanId, StringComparer.Ordinal)
            .ToArray();

        UpdateCharacterTrack(track with { RagdollSpans = updatedSpans });
    }

    public CharacterRagdollSpan RemoveCharacterRagdollSpan(string trackId, string spanId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentException.ThrowIfNullOrWhiteSpace(spanId);

        var track = TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var existing = track.RagdollSpans.FirstOrDefault(s => string.Equals(s.SpanId, spanId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"CharacterRagdollSpan '{spanId}' does not exist on track '{trackId}'.");

        var updatedSpans = track.RagdollSpans
            .Where(s => !string.Equals(s.SpanId, spanId, StringComparison.Ordinal))
            .ToArray();

        UpdateCharacterTrack(track with { RagdollSpans = updatedSpans });
        return existing;
    }

    public CharacterRagdollSpan UpdateCharacterRagdollSpan(string trackId, CharacterRagdollSpan updated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.SpanId);

        var track = TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var previous = track.RagdollSpans.FirstOrDefault(s => string.Equals(s.SpanId, updated.SpanId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"CharacterRagdollSpan '{updated.SpanId}' does not exist on track '{trackId}'.");

        var updatedSpans = track.RagdollSpans
            .Select(s => string.Equals(s.SpanId, updated.SpanId, StringComparison.Ordinal) ? updated : s)
            .OrderBy(s => s.StartTime)
            .ThenBy(s => s.SpanId, StringComparer.Ordinal)
            .ToArray();

        UpdateCharacterTrack(track with { RagdollSpans = updatedSpans });
        return previous;
    }

    // --- Character Facial Expression, Eye Look-At & Blink Cues (Step 6.3) ---

    public CharacterExpressionCue? TryGetCharacterExpressionCue(string trackId, string cueId)
    {
        var track = TryGetCharacterTrack(trackId);
        return track?.ExpressionCues.FirstOrDefault(c => string.Equals(c.CueId, cueId, StringComparison.Ordinal));
    }

    public void AddCharacterExpressionCue(string trackId, CharacterExpressionCue cue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentNullException.ThrowIfNull(cue);
        ArgumentException.ThrowIfNullOrWhiteSpace(cue.CueId);

        var track = TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        if (track.ExpressionCues.Any(c => string.Equals(c.CueId, cue.CueId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"CharacterExpressionCue '{cue.CueId}' already exists on track '{trackId}'.");

        var updatedCues = track.ExpressionCues
            .Append(cue)
            .OrderBy(c => c.StartTime)
            .ThenBy(c => c.CueId, StringComparer.Ordinal)
            .ToArray();

        UpdateCharacterTrack(track with { ExpressionCues = updatedCues });
    }

    public CharacterExpressionCue RemoveCharacterExpressionCue(string trackId, string cueId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentException.ThrowIfNullOrWhiteSpace(cueId);

        var track = TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var existing = track.ExpressionCues.FirstOrDefault(c => string.Equals(c.CueId, cueId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"CharacterExpressionCue '{cueId}' does not exist on track '{trackId}'.");

        var updatedCues = track.ExpressionCues
            .Where(c => !string.Equals(c.CueId, cueId, StringComparison.Ordinal))
            .ToArray();

        UpdateCharacterTrack(track with { ExpressionCues = updatedCues });
        return existing;
    }

    public CharacterExpressionCue UpdateCharacterExpressionCue(string trackId, CharacterExpressionCue updated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.CueId);

        var track = TryGetCharacterTrack(trackId)
            ?? throw new KeyNotFoundException($"CharacterTrack '{trackId}' does not exist in project '{ProjectId}'.");

        var previous = track.ExpressionCues.FirstOrDefault(c => string.Equals(c.CueId, updated.CueId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"CharacterExpressionCue '{updated.CueId}' does not exist on track '{trackId}'.");

        var updatedCues = track.ExpressionCues
            .Select(c => string.Equals(c.CueId, updated.CueId, StringComparison.Ordinal) ? updated : c)
            .OrderBy(c => c.StartTime)
            .ThenBy(c => c.CueId, StringComparer.Ordinal)
            .ToArray();

        UpdateCharacterTrack(track with { ExpressionCues = updatedCues });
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

    // --- Interactive Props & Anchors ---

    public void AddProp(SceneProp prop, int? insertIndex = null)
    {
        ArgumentNullException.ThrowIfNull(prop);
        ArgumentException.ThrowIfNullOrWhiteSpace(prop.PropId);

        if (_props.Any(p => string.Equals(p.PropId, prop.PropId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"SceneProp '{prop.PropId}' already exists.");

        if (insertIndex is int idx)
            _props.Insert(Math.Clamp(idx, 0, _props.Count), prop);
        else
            _props.Add(prop);
    }

    public (SceneProp RemovedProp, int OriginalIndex) RemoveProp(string propId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propId);

        var index = _props.FindIndex(p => string.Equals(p.PropId, propId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"SceneProp '{propId}' does not exist.");

        var removed = _props[index];
        _props.RemoveAt(index);
        return (removed, index);
    }

    public SceneProp UpdateProp(SceneProp updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.PropId);

        var index = _props.FindIndex(p => string.Equals(p.PropId, updated.PropId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"SceneProp '{updated.PropId}' does not exist.");

        var previous = _props[index];
        _props[index] = updated;
        return previous;
    }

    public SceneProp? TryGetProp(string propId)
    {
        return _props.FirstOrDefault(p => string.Equals(p.PropId, propId, StringComparison.Ordinal));
    }

    // --- Multi-Character Synchronized Animation Groups ---

    public void AddSyncGroup(MultiCharacterSyncGroup syncGroup)
    {
        ArgumentNullException.ThrowIfNull(syncGroup);
        ArgumentException.ThrowIfNullOrWhiteSpace(syncGroup.SyncId);

        if (_syncGroups.Any(s => string.Equals(s.SyncId, syncGroup.SyncId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"MultiCharacterSyncGroup '{syncGroup.SyncId}' already exists.");

        _syncGroups.Add(syncGroup);
        _syncGroups.Sort((a, b) =>
        {
            var cmp = a.StartTime.CompareTo(b.StartTime);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.SyncId, b.SyncId);
        });
    }

    public MultiCharacterSyncGroup RemoveSyncGroup(string syncId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(syncId);

        var index = _syncGroups.FindIndex(s => string.Equals(s.SyncId, syncId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"MultiCharacterSyncGroup '{syncId}' does not exist.");

        var removed = _syncGroups[index];
        _syncGroups.RemoveAt(index);
        return removed;
    }

    public MultiCharacterSyncGroup UpdateSyncGroup(MultiCharacterSyncGroup updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.SyncId);

        var index = _syncGroups.FindIndex(s => string.Equals(s.SyncId, updated.SyncId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"MultiCharacterSyncGroup '{updated.SyncId}' does not exist.");

        var previous = _syncGroups[index];
        _syncGroups[index] = updated;
        _syncGroups.Sort((a, b) =>
        {
            var cmp = a.StartTime.CompareTo(b.StartTime);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.SyncId, b.SyncId);
        });
        return previous;
    }

    public MultiCharacterSyncGroup? TryGetSyncGroup(string syncId)
    {
        return _syncGroups.FirstOrDefault(s => string.Equals(s.SyncId, syncId, StringComparison.Ordinal));
    }

    // --- Imported Sceneries / Environments ---

    public void AddScenery(SceneScenery scenery, int? insertIndex = null)
    {
        ArgumentNullException.ThrowIfNull(scenery);
        ArgumentException.ThrowIfNullOrWhiteSpace(scenery.SceneryId);

        if (_sceneries.Any(s => string.Equals(s.SceneryId, scenery.SceneryId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"SceneScenery '{scenery.SceneryId}' already exists.");

        if (insertIndex is int idx)
            _sceneries.Insert(Math.Clamp(idx, 0, _sceneries.Count), scenery);
        else
            _sceneries.Add(scenery);
    }

    public (SceneScenery RemovedScenery, int OriginalIndex) RemoveScenery(string sceneryId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sceneryId);

        var index = _sceneries.FindIndex(s => string.Equals(s.SceneryId, sceneryId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"SceneScenery '{sceneryId}' does not exist.");

        var removed = _sceneries[index];
        _sceneries.RemoveAt(index);
        return (removed, index);
    }

    public SceneScenery UpdateScenery(SceneScenery updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.SceneryId);

        var index = _sceneries.FindIndex(s => string.Equals(s.SceneryId, updated.SceneryId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"SceneScenery '{updated.SceneryId}' does not exist.");

        var previous = _sceneries[index];
        _sceneries[index] = updated;
        return previous;
    }

    public SceneScenery? TryGetScenery(string sceneryId)
    {
        return _sceneries.FirstOrDefault(s => string.Equals(s.SceneryId, sceneryId, StringComparison.Ordinal));
    }

    // --- Custom Shaders (.gdshader) ---

    public void AddCustomShader(CustomShaderAttachment shader, int? insertIndex = null)
    {
        ArgumentNullException.ThrowIfNull(shader);
        ArgumentException.ThrowIfNullOrWhiteSpace(shader.ShaderId);

        if (_customShaders.Any(s => string.Equals(s.ShaderId, shader.ShaderId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"CustomShaderAttachment '{shader.ShaderId}' already exists in project '{ProjectId}'.");

        if (insertIndex is int idx)
            _customShaders.Insert(Math.Clamp(idx, 0, _customShaders.Count), shader);
        else
            _customShaders.Add(shader);
    }

    public (CustomShaderAttachment RemovedShader, int OriginalIndex) RemoveCustomShader(string shaderId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shaderId);

        var index = _customShaders.FindIndex(s => string.Equals(s.ShaderId, shaderId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"CustomShaderAttachment '{shaderId}' does not exist.");

        var removed = _customShaders[index];
        _customShaders.RemoveAt(index);
        return (removed, index);
    }

    public CustomShaderAttachment UpdateCustomShader(CustomShaderAttachment updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.ShaderId);

        var index = _customShaders.FindIndex(s => string.Equals(s.ShaderId, updated.ShaderId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"CustomShaderAttachment '{updated.ShaderId}' does not exist.");

        var previous = _customShaders[index];
        _customShaders[index] = updated;
        return previous;
    }

    public CustomShaderAttachment? TryGetCustomShader(string shaderId)
    {
        return _customShaders.FirstOrDefault(s => string.Equals(s.ShaderId, shaderId, StringComparison.Ordinal));
    }

    public IReadOnlyList<CustomShaderAttachment> GetCustomShadersForTarget(CustomShaderTargetKind targetKind, string? targetId)
    {
        var list = new List<CustomShaderAttachment>();
        for (var i = 0; i < _customShaders.Count; i++)
        {
            var s = _customShaders[i];
            if (s.TargetKind != targetKind)
                continue;
            if (targetKind == CustomShaderTargetKind.Environment ||
                string.Equals(s.TargetId, targetId ?? string.Empty, StringComparison.Ordinal))
            {
                list.Add(s);
            }
        }

        return list;
    }

    // --- Timeline Markers / Bookmarks ---

    public TimelineMarker? TryGetTimelineMarker(string markerId) =>
        _timelineMarkers.FirstOrDefault(m => string.Equals(m.MarkerId, markerId, StringComparison.Ordinal));

    public void AddTimelineMarker(TimelineMarker marker)
    {
        ArgumentNullException.ThrowIfNull(marker);
        ArgumentException.ThrowIfNullOrWhiteSpace(marker.MarkerId);

        if (_timelineMarkers.Any(m => string.Equals(m.MarkerId, marker.MarkerId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"TimelineMarker '{marker.MarkerId}' already exists in project '{ProjectId}'.");

        var normalized = marker with { TimeSeconds = MathF.Round(MathF.Max(0f, marker.TimeSeconds), 3) };
        _timelineMarkers.Add(normalized);
        SortTimelineMarkers();
    }

    public TimelineMarker UpdateTimelineMarker(TimelineMarker updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.MarkerId);

        var index = _timelineMarkers.FindIndex(m => string.Equals(m.MarkerId, updated.MarkerId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"TimelineMarker '{updated.MarkerId}' does not exist in project '{ProjectId}'.");

        var previous = _timelineMarkers[index];
        _timelineMarkers[index] = updated with { TimeSeconds = MathF.Round(MathF.Max(0f, updated.TimeSeconds), 3) };
        SortTimelineMarkers();
        return previous;
    }

    public TimelineMarker RemoveTimelineMarker(string markerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markerId);

        var index = _timelineMarkers.FindIndex(m => string.Equals(m.MarkerId, markerId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"TimelineMarker '{markerId}' does not exist in project '{ProjectId}'.");

        var removed = _timelineMarkers[index];
        _timelineMarkers.RemoveAt(index);
        return removed;
    }

    private void SortTimelineMarkers()
    {
        _timelineMarkers.Sort((a, b) =>
        {
            var cmp = a.TimeSeconds.CompareTo(b.TimeSeconds);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.MarkerId, b.MarkerId);
        });
    }

    // --- Placeable Custom Lights (Point, Spot, Area) ---

    public SceneLight? TryGetLight(string lightId) =>
        _lights.FirstOrDefault(l => string.Equals(l.LightId, lightId, StringComparison.Ordinal));

    public void AddLight(SceneLight light, int? insertIndex = null)
    {
        ArgumentNullException.ThrowIfNull(light);
        ArgumentException.ThrowIfNullOrWhiteSpace(light.LightId);

        if (_lights.Any(l => string.Equals(l.LightId, light.LightId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"SceneLight '{light.LightId}' already exists in project '{ProjectId}'.");

        if (insertIndex is int idx)
            _lights.Insert(Math.Clamp(idx, 0, _lights.Count), light);
        else
            _lights.Add(light);
    }

    public (SceneLight RemovedLight, int OriginalIndex) RemoveLight(string lightId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lightId);
        var index = _lights.FindIndex(l => string.Equals(l.LightId, lightId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"SceneLight '{lightId}' does not exist in project '{ProjectId}'.");

        var removed = _lights[index];
        _lights.RemoveAt(index);
        return (removed, index);
    }

    public SceneLight UpdateLight(SceneLight updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.LightId);

        var index = _lights.FindIndex(l => string.Equals(l.LightId, updated.LightId, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"SceneLight '{updated.LightId}' does not exist in project '{ProjectId}'.");

        var previous = _lights[index];
        _lights[index] = updated;
        return previous;
    }

    public SceneLightCue? TryGetLightCue(string lightId, string cueId)
    {
        var light = TryGetLight(lightId);
        return light?.Cues.FirstOrDefault(c => string.Equals(c.CueId, cueId, StringComparison.Ordinal));
    }

    public void AddLightCue(string lightId, SceneLightCue cue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lightId);
        ArgumentNullException.ThrowIfNull(cue);
        ArgumentException.ThrowIfNullOrWhiteSpace(cue.CueId);

        var light = TryGetLight(lightId)
            ?? throw new KeyNotFoundException($"SceneLight '{lightId}' does not exist in project '{ProjectId}'.");
        if (light.Cues.Any(c => string.Equals(c.CueId, cue.CueId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"SceneLightCue '{cue.CueId}' already exists on light '{lightId}'.");

        var next = SceneLightEvaluator.OrderCues(light.Cues.Append(cue).ToArray());
        UpdateLight(light with { Cues = next });
    }

    public SceneLightCue UpdateLightCue(string lightId, SceneLightCue updated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lightId);
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.CueId);

        var light = TryGetLight(lightId)
            ?? throw new KeyNotFoundException($"SceneLight '{lightId}' does not exist in project '{ProjectId}'.");
        var previous = light.Cues.FirstOrDefault(c => string.Equals(c.CueId, updated.CueId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"SceneLightCue '{updated.CueId}' does not exist on light '{lightId}'.");

        var next = SceneLightEvaluator.OrderCues(
            light.Cues.Select(c => string.Equals(c.CueId, updated.CueId, StringComparison.Ordinal) ? updated : c).ToArray());
        UpdateLight(light with { Cues = next });
        return previous;
    }

    public SceneLightCue RemoveLightCue(string lightId, string cueId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lightId);
        ArgumentException.ThrowIfNullOrWhiteSpace(cueId);

        var light = TryGetLight(lightId)
            ?? throw new KeyNotFoundException($"SceneLight '{lightId}' does not exist in project '{ProjectId}'.");
        var existing = light.Cues.FirstOrDefault(c => string.Equals(c.CueId, cueId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"SceneLightCue '{cueId}' does not exist on light '{lightId}'.");

        var next = light.Cues.Where(c => !string.Equals(c.CueId, cueId, StringComparison.Ordinal)).ToArray();
        UpdateLight(light with { Cues = next });
        return existing;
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

            foreach (var layer in track.EffectiveTimelines)
            {
                if (!_characterGraphs.ContainsKey(layer.GraphId))
                    errors.Add($"CharacterTrack '{track.TrackId}' timeline '{layer.LayerId}' references missing graph '{layer.GraphId}'.");
            }
        }

        foreach (var shot in CameraTrack.Shots)
            errors.AddRange(shot.Validate());

        errors.AddRange(EnvironmentTrack.Validate());
        foreach (var cue in EnvironmentTrack.Cues)
            errors.AddRange(cue.Validate());

        foreach (var audioTrack in _audioTracks)
            errors.AddRange(audioTrack.Validate());

        foreach (var prop in _props)
            errors.AddRange(prop.Validate());

        foreach (var scenery in _sceneries)
            errors.AddRange(scenery.Validate());

        foreach (var sync in _syncGroups)
            errors.AddRange(sync.Validate());

        foreach (var shader in _customShaders)
            errors.AddRange(shader.Validate());

        var seenMarkerIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var marker in _timelineMarkers)
        {
            if (!string.IsNullOrWhiteSpace(marker.MarkerId) && !seenMarkerIds.Add(marker.MarkerId))
                errors.Add($"Project '{ProjectId}' contains duplicate timeline marker_id '{marker.MarkerId}'.");
            errors.AddRange(marker.Validate());
        }

        var seenLightIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var light in _lights)
        {
            if (!string.IsNullOrWhiteSpace(light.LightId) && !seenLightIds.Add(light.LightId))
                errors.Add($"Project '{ProjectId}' contains duplicate light_id '{light.LightId}'.");
            errors.AddRange(light.Validate());
        }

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
        AudioTracks = _audioTracks.ToArray(),
        Props = _props.ToArray(),
        Sceneries = _sceneries.ToArray(),
        SyncGroups = _syncGroups.ToArray(),
        CustomShaders = _customShaders.ToArray(),
        TimelineMarkers = _timelineMarkers.ToArray(),
        Lights = _lights.ToArray(),
        PluginProperties = _pluginProperties.Count > 0 ? _pluginProperties.ToArray() : null
    };

    public static SceneProject FromSnapshot(SceneProjectSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var project = new SceneProject(snapshot.ProjectId, snapshot.Name, snapshot.FrameRate);
        if (snapshot.DurationOverrideSeconds is not null)
            project.SetProjectSettings(snapshot.Name, snapshot.FrameRate, snapshot.DurationOverrideSeconds);

        var graphsById = new Dictionary<string, SceneFlowGraph>(StringComparer.Ordinal);
        foreach (var graphSnap in snapshot.CharacterGraphs)
        {
            var g = SceneFlowGraph.FromSnapshot(graphSnap);
            graphsById[graphSnap.GraphId] = g;
            project._characterGraphs[graphSnap.GraphId] = g;
        }

        foreach (var track in snapshot.CharacterTracks)
        {
            graphsById.TryGetValue(track.GraphId, out var graph);
            project.AddCharacterTrack(track, graph);
        }

        project.CameraTrack = new CameraTrack
        {
            TrackId = snapshot.CameraTrack.TrackId,
            Enabled = snapshot.CameraTrack.Enabled,
            Shots = snapshot.CameraTrack.Shots
                .OrderBy(s => s.StartTime)
                .ThenBy(s => s.ShotId, StringComparer.Ordinal)
                .ToArray()
        };

        project.EnvironmentTrack = snapshot.EnvironmentTrack with
        {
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

        foreach (var prop in snapshot.Props)
            project.AddProp(prop);

        foreach (var scenery in snapshot.Sceneries)
            project.AddScenery(scenery);

        foreach (var sync in snapshot.SyncGroups)
            project.AddSyncGroup(sync);

        if (snapshot.CustomShaders is { Count: > 0 })
        {
            foreach (var shader in snapshot.CustomShaders)
                project.AddCustomShader(shader);
        }

        if (snapshot.TimelineMarkers is { Count: > 0 })
        {
            foreach (var marker in snapshot.TimelineMarkers)
                project.AddTimelineMarker(marker);
        }

        if (snapshot.Lights is { Count: > 0 })
        {
            foreach (var light in snapshot.Lights)
                project.AddLight(light);
        }

        if (snapshot.PluginProperties is { Count: > 0 })
        {
            foreach (var prop in snapshot.PluginProperties)
            {
                if (!string.IsNullOrWhiteSpace(prop.PluginId) &&
                    !string.IsNullOrWhiteSpace(prop.TargetId) &&
                    !string.IsNullOrWhiteSpace(prop.PropertyId))
                {
                    project.SetPluginProperty(
                        prop.PluginId,
                        prop.TargetKind,
                        prop.TargetId,
                        prop.PropertyId,
                        prop.Value ?? string.Empty);
                }
            }
        }

        return project;
    }

    public IReadOnlyList<SceneTransformCue> GetTransformCues(SceneTransformCueTargetKind targetKind, string targetId)
    {
        return targetKind switch
        {
            SceneTransformCueTargetKind.Character => TryGetCharacterTrack(targetId)?.TransformCues ?? [],
            SceneTransformCueTargetKind.Prop => TryGetProp(targetId)?.TransformCues ?? [],
            SceneTransformCueTargetKind.Scenery => TryGetScenery(targetId)?.TransformCues ?? [],
            SceneTransformCueTargetKind.Light => TryGetLight(targetId)?.TransformCues ?? [],
            _ => []
        };
    }

    public SceneTransformCue? TryGetTransformCue(SceneTransformCueTargetKind targetKind, string targetId, string cueId)
    {
        var cues = GetTransformCues(targetKind, targetId);
        for (var i = 0; i < cues.Count; i++)
        {
            if (string.Equals(cues[i].CueId, cueId, StringComparison.Ordinal))
                return cues[i];
        }

        return null;
    }

    public IReadOnlyList<SceneTransformCue> SetTransformCues(
        SceneTransformCueTargetKind targetKind,
        string targetId,
        IReadOnlyList<SceneTransformCue> newCues)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        var ordered = TransformCueEvaluator.OrderCues(newCues);

        switch (targetKind)
        {
            case SceneTransformCueTargetKind.Character:
            {
                var track = TryGetCharacterTrack(targetId)
                    ?? throw new KeyNotFoundException($"CharacterTrack '{targetId}' does not exist in project '{ProjectId}'.");
                var prev = track.TransformCues ?? [];
                UpdateCharacterTrack(track with { TransformCues = ordered });
                return prev;
            }

            case SceneTransformCueTargetKind.Prop:
            {
                var prop = TryGetProp(targetId)
                    ?? throw new KeyNotFoundException($"SceneProp '{targetId}' does not exist in project '{ProjectId}'.");
                var prev = prop.TransformCues ?? [];
                UpdateProp(prop with { TransformCues = ordered });
                return prev;
            }

            case SceneTransformCueTargetKind.Scenery:
            {
                var scenery = TryGetScenery(targetId)
                    ?? throw new KeyNotFoundException($"SceneScenery '{targetId}' does not exist in project '{ProjectId}'.");
                var prev = scenery.TransformCues ?? [];
                UpdateScenery(scenery with { TransformCues = ordered });
                return prev;
            }

            case SceneTransformCueTargetKind.Light:
            {
                var light = TryGetLight(targetId)
                    ?? throw new KeyNotFoundException($"SceneLight '{targetId}' does not exist in project '{ProjectId}'.");
                var prev = light.TransformCues ?? [];
                UpdateLight(light with { TransformCues = ordered });
                return prev;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(targetKind));
        }
    }

    // --- 3D Viewport Motion Path Splines (Characters, Props & Camera Dolly) ---

    public IReadOnlyList<MotionPathSpline> GetPathSplines(PathSplineOwnerKind ownerKind, string ownerId)
    {
        return ownerKind switch
        {
            PathSplineOwnerKind.Character => TryGetCharacterTrack(ownerId)?.PathSplines ?? [],
            PathSplineOwnerKind.Prop => TryGetProp(ownerId)?.PathSplines ?? [],
            PathSplineOwnerKind.CameraShot => CameraTrack.Shots
                .FirstOrDefault(s => string.Equals(s.ShotId, ownerId, StringComparison.Ordinal))?.DollyPath is MotionPathSpline dp
                ? [dp]
                : [],
            _ => []
        };
    }

    public MotionPathSpline? TryGetPathSpline(PathSplineOwnerKind ownerKind, string ownerId, string? pathId = null)
    {
        var list = GetPathSplines(ownerKind, ownerId);
        if (list.Count == 0)
            return null;
        if (string.IsNullOrWhiteSpace(pathId))
            return list[0];

        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].PathId, pathId, StringComparison.Ordinal))
                return list[i];
        }

        return null;
    }

    public void AddPathSpline(PathSplineOwnerKind ownerKind, string ownerId, MotionPathSpline spline)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(spline);
        ArgumentException.ThrowIfNullOrWhiteSpace(spline.PathId);

        if (ownerKind == PathSplineOwnerKind.CameraShot)
        {
            var shot = CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, ownerId, StringComparison.Ordinal))
                ?? throw new KeyNotFoundException($"CameraShot '{ownerId}' does not exist in project '{ProjectId}'.");
            UpdateCameraShot(shot with { DollyPath = spline });
            return;
        }

        var existing = GetPathSplines(ownerKind, ownerId);
        if (existing.Any(p => string.Equals(p.PathId, spline.PathId, StringComparison.Ordinal)))
            throw new InvalidOperationException($"MotionPathSpline '{spline.PathId}' already exists on {ownerKind} '{ownerId}'.");

        var next = PathSplineEvaluator.OrderSplines(existing.Append(spline).ToArray());
        SetPathSplines(ownerKind, ownerId, next);
    }

    public MotionPathSpline UpdatePathSpline(PathSplineOwnerKind ownerKind, string ownerId, MotionPathSpline updated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentException.ThrowIfNullOrWhiteSpace(updated.PathId);

        if (ownerKind == PathSplineOwnerKind.CameraShot)
        {
            var shot = CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, ownerId, StringComparison.Ordinal))
                ?? throw new KeyNotFoundException($"CameraShot '{ownerId}' does not exist in project '{ProjectId}'.");
            var prevDolly = shot.DollyPath ?? updated;
            UpdateCameraShot(shot with { DollyPath = updated });
            return prevDolly;
        }

        var existing = GetPathSplines(ownerKind, ownerId);
        var previous = existing.FirstOrDefault(p => string.Equals(p.PathId, updated.PathId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"MotionPathSpline '{updated.PathId}' does not exist on {ownerKind} '{ownerId}'.");

        var next = PathSplineEvaluator.OrderSplines(
            existing.Select(p => string.Equals(p.PathId, updated.PathId, StringComparison.Ordinal) ? updated : p).ToArray());
        SetPathSplines(ownerKind, ownerId, next);
        return previous;
    }

    public MotionPathSpline RemovePathSpline(PathSplineOwnerKind ownerKind, string ownerId, string pathId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(pathId);

        if (ownerKind == PathSplineOwnerKind.CameraShot)
        {
            var shot = CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, ownerId, StringComparison.Ordinal))
                ?? throw new KeyNotFoundException($"CameraShot '{ownerId}' does not exist in project '{ProjectId}'.");
            var existingDolly = shot.DollyPath
                ?? throw new KeyNotFoundException($"CameraShot '{ownerId}' does not have a DollyPath.");
            UpdateCameraShot(shot with { DollyPath = null });
            return existingDolly;
        }

        var existing = GetPathSplines(ownerKind, ownerId);
        var removed = existing.FirstOrDefault(p => string.Equals(p.PathId, pathId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"MotionPathSpline '{pathId}' does not exist on {ownerKind} '{ownerId}'.");

        var next = existing.Where(p => !string.Equals(p.PathId, pathId, StringComparison.Ordinal)).ToArray();
        SetPathSplines(ownerKind, ownerId, next);
        return removed;
    }

    public IReadOnlyList<MotionPathSpline> SetPathSplines(
        PathSplineOwnerKind ownerKind,
        string ownerId,
        IReadOnlyList<MotionPathSpline> newSplines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        var ordered = PathSplineEvaluator.OrderSplines(newSplines);

        switch (ownerKind)
        {
            case PathSplineOwnerKind.Character:
            {
                var track = TryGetCharacterTrack(ownerId)
                    ?? throw new KeyNotFoundException($"CharacterTrack '{ownerId}' does not exist in project '{ProjectId}'.");
                var prev = track.PathSplines ?? [];
                UpdateCharacterTrack(track with { PathSplines = ordered });
                return prev;
            }

            case PathSplineOwnerKind.Prop:
            {
                var prop = TryGetProp(ownerId)
                    ?? throw new KeyNotFoundException($"SceneProp '{ownerId}' does not exist in project '{ProjectId}'.");
                var prev = prop.PathSplines ?? [];
                UpdateProp(prop with { PathSplines = ordered });
                return prev;
            }

            case PathSplineOwnerKind.CameraShot:
            {
                var shot = CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, ownerId, StringComparison.Ordinal))
                    ?? throw new KeyNotFoundException($"CameraShot '{ownerId}' does not exist in project '{ProjectId}'.");
                var prev = shot.DollyPath is MotionPathSpline dp ? new[] { dp } : [];
                UpdateCameraShot(shot with { DollyPath = ordered.Count > 0 ? ordered[0] : null });
                return prev;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(ownerKind));
        }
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
