using System;
using System.Collections.Generic;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Plugins;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Shaders;

namespace ModularRender.Core.Timeline;

public sealed class UpdateProjectSettingsCommand : IEditCommand
{
    private readonly SceneProject _project;
    private string _newName;
    private int _newFrameRate;
    private float? _newDurationOverride;
    private (string Name, int FrameRate, float? DurationOverride)? _previous;

    public UpdateProjectSettingsCommand(
        SceneProject project,
        string newName,
        int newFrameRate,
        float? newDurationOverride)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        _newName = newName;
        _newFrameRate = newFrameRate;
        _newDurationOverride = newDurationOverride;
    }

    public string Description => $"Update project settings '{_newName}'";

    public void Execute()
    {
        var prev = _project.SetProjectSettings(_newName, _newFrameRate, _newDurationOverride);
        _previous ??= prev;
    }

    public void Undo()
    {
        if (_previous is var (prevName, prevFps, prevDuration))
            _project.SetProjectSettings(prevName, prevFps, prevDuration);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateProjectSettingsCommand other && ReferenceEquals(_project, other._project))
        {
            _newName = other._newName;
            _newFrameRate = other._newFrameRate;
            _newDurationOverride = other._newDurationOverride;
            return true;
        }

        return false;
    }
}

public sealed class AddCharacterTrackCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly CharacterTrack _track;
    private readonly SceneFlowGraph _graph;
    private readonly int? _insertIndex;

    public AddCharacterTrackCommand(
        SceneProject project,
        CharacterTrack track,
        SceneFlowGraph? graph = null,
        int? insertIndex = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _track = track ?? throw new ArgumentNullException(nameof(track));
        _graph = graph ?? new SceneFlowGraph(track.GraphId);
        _insertIndex = insertIndex;
    }

    public string Description => $"Add character track '{_track.DisplayName}'";

    public void Execute() => _project.AddCharacterTrack(_track, _graph, _insertIndex);

    public void Undo() => _project.RemoveCharacterTrack(_track.TrackId);
}

public sealed class RemoveCharacterTrackCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private CharacterTrack? _removedTrack;
    private IReadOnlyDictionary<string, SceneFlowGraph>? _removedGraphs;
    private int _originalIndex;

    public RemoveCharacterTrackCommand(SceneProject project, string trackId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        _trackId = trackId;
    }

    public string Description => $"Remove character track '{_removedTrack?.DisplayName ?? _trackId}'";

    public void Execute()
    {
        (_removedTrack, _removedGraphs, _originalIndex) = _project.RemoveCharacterTrackWithGraphs(_trackId);
    }

    public void Undo()
    {
        if (_removedTrack is null)
            return;

        SceneFlowGraph? primaryGraph = null;
        if (_removedGraphs is not null)
        {
            foreach (var (gid, g) in _removedGraphs)
            {
                if (string.Equals(gid, _removedTrack.GraphId, StringComparison.Ordinal))
                    primaryGraph = g;
                else
                    _project.RegisterGraph(g);
            }
        }

        _project.AddCharacterTrack(_removedTrack, primaryGraph, _originalIndex);
    }
}

public sealed class UpdateCharacterTrackCommand : IEditCommand
{
    private readonly SceneProject _project;
    private CharacterTrack _updatedTrack;
    private CharacterTrack? _previousTrack;

    public UpdateCharacterTrackCommand(SceneProject project, CharacterTrack updatedTrack)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updatedTrack = updatedTrack ?? throw new ArgumentNullException(nameof(updatedTrack));
    }

    public string Description => $"Update character track '{_updatedTrack.DisplayName}'";

    public void Execute()
    {
        var prev = _project.UpdateCharacterTrack(_updatedTrack);
        _previousTrack ??= prev;
    }

    public void Undo()
    {
        if (_previousTrack is not null)
            _project.UpdateCharacterTrack(_previousTrack);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateCharacterTrackCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_updatedTrack.TrackId, other._updatedTrack.TrackId, StringComparison.Ordinal))
        {
            _updatedTrack = other._updatedTrack;
            return true;
        }

        return false;
    }
}

public sealed class AddCharacterTimelineLayerCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private readonly CharacterTimelineLayer _layer;
    private readonly SceneFlowGraph _graph;
    private readonly int? _insertIndex;

    public AddCharacterTimelineLayerCommand(
        SceneProject project,
        string trackId,
        CharacterTimelineLayer layer,
        SceneFlowGraph? graph = null,
        int? insertIndex = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        _trackId = trackId;
        _layer = layer ?? throw new ArgumentNullException(nameof(layer));
        _graph = graph ?? new SceneFlowGraph(layer.GraphId);
        _insertIndex = insertIndex;
    }

    public string Description => $"Add timeline layer '{_layer.Name}'";

    public void Execute() => _project.AddCharacterTimelineLayer(_trackId, _layer, _graph, _insertIndex);

    public void Undo() => _project.RemoveCharacterTimelineLayer(_trackId, _layer.LayerId);
}

public sealed class RemoveCharacterTimelineLayerCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private readonly string _layerId;
    private CharacterTimelineLayer? _removedLayer;
    private SceneFlowGraph? _removedGraph;
    private int _originalIndex;

    public RemoveCharacterTimelineLayerCommand(SceneProject project, string trackId, string layerId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        _trackId = trackId;
        _layerId = layerId;
    }

    public string Description => $"Remove timeline layer '{_removedLayer?.Name ?? _layerId}'";

    public void Execute()
    {
        (_removedLayer, _removedGraph, _originalIndex) = _project.RemoveCharacterTimelineLayer(_trackId, _layerId);
    }

    public void Undo()
    {
        if (_removedLayer is not null)
            _project.AddCharacterTimelineLayer(_trackId, _removedLayer, _removedGraph, _originalIndex);
    }
}

public sealed class UpdateCharacterTimelineLayerCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private CharacterTimelineLayer _updatedLayer;
    private CharacterTimelineLayer? _previousLayer;

    public UpdateCharacterTimelineLayerCommand(SceneProject project, string trackId, CharacterTimelineLayer updatedLayer)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        _trackId = trackId;
        _updatedLayer = updatedLayer ?? throw new ArgumentNullException(nameof(updatedLayer));
    }

    public string Description => $"Update timeline layer '{_updatedLayer.Name}'";

    public void Execute()
    {
        var prev = _project.UpdateCharacterTimelineLayer(_trackId, _updatedLayer);
        _previousLayer ??= prev;
    }

    public void Undo()
    {
        if (_previousLayer is not null)
            _project.UpdateCharacterTimelineLayer(_trackId, _previousLayer);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateCharacterTimelineLayerCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_trackId, other._trackId, StringComparison.Ordinal) &&
            string.Equals(_updatedLayer.LayerId, other._updatedLayer.LayerId, StringComparison.Ordinal))
        {
            _updatedLayer = other._updatedLayer;
            return true;
        }

        return false;
    }
}

public sealed class ReorderCharacterTimelineLayerCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private readonly int _fromIndex;
    private readonly int _toIndex;
    private int _actualFrom;
    private int _actualTo;

    public ReorderCharacterTimelineLayerCommand(SceneProject project, string trackId, int fromIndex, int toIndex)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        _trackId = trackId;
        _fromIndex = fromIndex;
        _toIndex = toIndex;
    }

    public string Description => $"Reorder timeline layer ({_fromIndex} -> {_toIndex})";

    public void Execute()
    {
        (_actualFrom, _actualTo) = _project.ReorderCharacterTimelineLayer(_trackId, _fromIndex, _toIndex);
    }

    public void Undo()
    {
        if (_actualFrom != _actualTo)
            _project.ReorderCharacterTimelineLayer(_trackId, _actualTo, _actualFrom);
    }
}

public sealed class SetCameraTrackEnabledCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly bool _enabled;
    private bool _previousEnabled;

    public SetCameraTrackEnabledCommand(SceneProject project, bool enabled)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _enabled = enabled;
    }

    public string Description => _enabled ? "Enable Camera Track" : "Switch to Free Orbit Camera";

    public void Execute() => _previousEnabled = _project.SetCameraTrackEnabled(_enabled);

    public void Undo() => _project.SetCameraTrackEnabled(_previousEnabled);
}

public sealed class AddCameraShotCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly CameraShot _shot;

    public AddCameraShotCommand(SceneProject project, CameraShot shot)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _shot = shot ?? throw new ArgumentNullException(nameof(shot));
    }

    public string Description => $"Add camera shot '{_shot.EffectiveLabel}'";

    public void Execute() => _project.AddCameraShot(_shot);

    public void Undo() => _project.RemoveCameraShot(_shot.ShotId);
}

public sealed class RemoveCameraShotCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _shotId;
    private CameraShot? _removedShot;

    public RemoveCameraShotCommand(SceneProject project, string shotId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(shotId);
        _shotId = shotId;
    }

    public string Description => $"Remove camera shot '{_removedShot?.EffectiveLabel ?? _shotId}'";

    public void Execute() => _removedShot = _project.RemoveCameraShot(_shotId);

    public void Undo()
    {
        if (_removedShot is not null)
            _project.AddCameraShot(_removedShot);
    }
}

public sealed class UpdateCameraShotCommand : IEditCommand
{
    private readonly SceneProject _project;
    private CameraShot _updatedShot;
    private CameraShot? _previousShot;

    public UpdateCameraShotCommand(SceneProject project, CameraShot updatedShot)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updatedShot = updatedShot ?? throw new ArgumentNullException(nameof(updatedShot));
    }

    public string Description => $"Update camera shot '{_updatedShot.EffectiveLabel}'";

    public void Execute()
    {
        var prev = _project.UpdateCameraShot(_updatedShot);
        _previousShot ??= prev;
    }

    public void Undo()
    {
        if (_previousShot is not null)
            _project.UpdateCameraShot(_previousShot);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateCameraShotCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_updatedShot.ShotId, other._updatedShot.ShotId, StringComparison.Ordinal))
        {
            _updatedShot = other._updatedShot;
            return true;
        }

        return false;
    }
}

public sealed class SetDefaultLookbookPresetCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly LookbookPresetId _newPreset;
    private LookbookPresetId? _previousPreset;

    public SetDefaultLookbookPresetCommand(SceneProject project, LookbookPresetId newPreset)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _newPreset = newPreset;
    }

    public string Description => $"Set Lookbook preset '{LookbookPresetCatalog.Get(_newPreset).DisplayName}'";

    public void Execute()
    {
        var prev = _project.SetDefaultLookbookPreset(_newPreset);
        _previousPreset ??= prev;
    }

    public void Undo()
    {
        if (_previousPreset is LookbookPresetId prev)
            _project.SetDefaultLookbookPreset(prev);
    }
}

public sealed class AddEnvironmentCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly EnvironmentCue _cue;

    public AddEnvironmentCueCommand(SceneProject project, EnvironmentCue cue)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _cue = cue ?? throw new ArgumentNullException(nameof(cue));
    }

    public string Description => $"Add Lookbook cue '{_cue.EffectiveLabel}'";

    public void Execute() => _project.AddEnvironmentCue(_cue);

    public void Undo() => _project.RemoveEnvironmentCue(_cue.CueId);
}

public sealed class RemoveEnvironmentCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _cueId;
    private EnvironmentCue? _removedCue;

    public RemoveEnvironmentCueCommand(SceneProject project, string cueId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(cueId);
        _cueId = cueId;
    }

    public string Description => $"Remove Lookbook cue '{_removedCue?.EffectiveLabel ?? _cueId}'";

    public void Execute() => _removedCue = _project.RemoveEnvironmentCue(_cueId);

    public void Undo()
    {
        if (_removedCue is not null)
            _project.AddEnvironmentCue(_removedCue);
    }
}

public sealed class UpdateEnvironmentCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private EnvironmentCue _updatedCue;
    private EnvironmentCue? _previousCue;

    public UpdateEnvironmentCueCommand(SceneProject project, EnvironmentCue updatedCue)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updatedCue = updatedCue ?? throw new ArgumentNullException(nameof(updatedCue));
    }

    public string Description => $"Update Lookbook cue '{_updatedCue.EffectiveLabel}'";

    public void Execute()
    {
        var prev = _project.UpdateEnvironmentCue(_updatedCue);
        _previousCue ??= prev;
    }

    public void Undo()
    {
        if (_previousCue is not null)
            _project.UpdateEnvironmentCue(_previousCue);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateEnvironmentCueCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_updatedCue.CueId, other._updatedCue.CueId, StringComparison.Ordinal))
        {
            _updatedCue = other._updatedCue;
            return true;
        }

        return false;
    }
}

public sealed class AddCharacterStateCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private readonly CharacterStateCue _cue;

    public AddCharacterStateCueCommand(SceneProject project, string trackId, CharacterStateCue cue)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        _trackId = trackId;
        _cue = cue ?? throw new ArgumentNullException(nameof(cue));
    }

    public string Description => $"Add character cue '{_cue.EffectiveLabel}'";

    public void Execute() => _project.AddCharacterStateCue(_trackId, _cue);

    public void Undo() => _project.RemoveCharacterStateCue(_trackId, _cue.CueId);
}

public sealed class RemoveCharacterStateCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private readonly string _cueId;
    private CharacterStateCue? _removedCue;

    public RemoveCharacterStateCueCommand(SceneProject project, string trackId, string cueId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentException.ThrowIfNullOrWhiteSpace(cueId);
        _trackId = trackId;
        _cueId = cueId;
    }

    public string Description => $"Remove character cue '{_removedCue?.EffectiveLabel ?? _cueId}'";

    public void Execute() => _removedCue = _project.RemoveCharacterStateCue(_trackId, _cueId);

    public void Undo()
    {
        if (_removedCue is not null)
            _project.AddCharacterStateCue(_trackId, _removedCue);
    }
}

public sealed class UpdateCharacterStateCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private CharacterStateCue _updatedCue;
    private CharacterStateCue? _previousCue;

    public UpdateCharacterStateCueCommand(SceneProject project, string trackId, CharacterStateCue updatedCue)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        _trackId = trackId;
        _updatedCue = updatedCue ?? throw new ArgumentNullException(nameof(updatedCue));
    }

    public string Description => $"Update character cue '{_updatedCue.EffectiveLabel}'";

    public void Execute()
    {
        var prev = _project.UpdateCharacterStateCue(_trackId, _updatedCue);
        _previousCue ??= prev;
    }

    public void Undo()
    {
        if (_previousCue is not null)
            _project.UpdateCharacterStateCue(_trackId, _previousCue);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateCharacterStateCueCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_trackId, other._trackId, StringComparison.Ordinal) &&
            string.Equals(_updatedCue.CueId, other._updatedCue.CueId, StringComparison.Ordinal))
        {
            _updatedCue = other._updatedCue;
            return true;
        }

        return false;
    }
}

public sealed class AddCharacterRagdollSpanCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private readonly CharacterRagdollSpan _span;

    public AddCharacterRagdollSpanCommand(SceneProject project, string trackId, CharacterRagdollSpan span)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        _trackId = trackId;
        _span = span ?? throw new ArgumentNullException(nameof(span));
    }

    public string Description => $"Add ragdoll span '{_span.EffectiveLabel}'";

    public void Execute() => _project.AddCharacterRagdollSpan(_trackId, _span);

    public void Undo() => _project.RemoveCharacterRagdollSpan(_trackId, _span.SpanId);
}

public sealed class RemoveCharacterRagdollSpanCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private readonly string _spanId;
    private CharacterRagdollSpan? _removedSpan;

    public RemoveCharacterRagdollSpanCommand(SceneProject project, string trackId, string spanId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentException.ThrowIfNullOrWhiteSpace(spanId);
        _trackId = trackId;
        _spanId = spanId;
    }

    public string Description => $"Remove ragdoll span '{_removedSpan?.EffectiveLabel ?? _spanId}'";

    public void Execute() => _removedSpan = _project.RemoveCharacterRagdollSpan(_trackId, _spanId);

    public void Undo()
    {
        if (_removedSpan is not null)
            _project.AddCharacterRagdollSpan(_trackId, _removedSpan);
    }
}

public sealed class UpdateCharacterRagdollSpanCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private CharacterRagdollSpan _updatedSpan;
    private CharacterRagdollSpan? _previousSpan;

    public UpdateCharacterRagdollSpanCommand(SceneProject project, string trackId, CharacterRagdollSpan updatedSpan)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        _trackId = trackId;
        _updatedSpan = updatedSpan ?? throw new ArgumentNullException(nameof(updatedSpan));
    }

    public string Description => $"Update ragdoll span '{_updatedSpan.EffectiveLabel}'";

    public void Execute()
    {
        var prev = _project.UpdateCharacterRagdollSpan(_trackId, _updatedSpan);
        _previousSpan ??= prev;
    }

    public void Undo()
    {
        if (_previousSpan is not null)
            _project.UpdateCharacterRagdollSpan(_trackId, _previousSpan);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateCharacterRagdollSpanCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_trackId, other._trackId, StringComparison.Ordinal) &&
            string.Equals(_updatedSpan.SpanId, other._updatedSpan.SpanId, StringComparison.Ordinal))
        {
            _updatedSpan = other._updatedSpan;
            return true;
        }

        return false;
    }
}

public sealed class AddAudioTrackCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly AudioTrack _track;
    private readonly int? _insertIndex;

    public AddAudioTrackCommand(SceneProject project, AudioTrack track, int? insertIndex = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _track = track ?? throw new ArgumentNullException(nameof(track));
        _insertIndex = insertIndex;
    }

    public string Description => $"Add audio track '{_track.Name}'";

    public void Execute() => _project.AddAudioTrack(_track, _insertIndex);

    public void Undo() => _project.RemoveAudioTrack(_track.TrackId);
}

public sealed class RemoveAudioTrackCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private AudioTrack? _removedTrack;
    private int _originalIndex;

    public RemoveAudioTrackCommand(SceneProject project, string trackId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        _trackId = trackId;
    }

    public string Description => $"Remove audio track '{_removedTrack?.Name ?? _trackId}'";

    public void Execute() => (_removedTrack, _originalIndex) = _project.RemoveAudioTrack(_trackId);

    public void Undo()
    {
        if (_removedTrack is not null)
            _project.AddAudioTrack(_removedTrack, _originalIndex);
    }
}

public sealed class UpdateAudioTrackCommand : IEditCommand
{
    private readonly SceneProject _project;
    private AudioTrack _updatedTrack;
    private AudioTrack? _previousTrack;

    public UpdateAudioTrackCommand(SceneProject project, AudioTrack updatedTrack)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updatedTrack = updatedTrack ?? throw new ArgumentNullException(nameof(updatedTrack));
    }

    public string Description => $"Update audio track '{_updatedTrack.Name}'";

    public void Execute()
    {
        var prev = _project.UpdateAudioTrack(_updatedTrack);
        _previousTrack ??= prev;
    }

    public void Undo()
    {
        if (_previousTrack is not null)
            _project.UpdateAudioTrack(_previousTrack);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateAudioTrackCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_updatedTrack.TrackId, other._updatedTrack.TrackId, StringComparison.Ordinal))
        {
            _updatedTrack = other._updatedTrack;
            return true;
        }

        return false;
    }
}

public sealed class AddAudioClipCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _audioTrackId;
    private readonly AudioTrackClip _clip;

    public AddAudioClipCommand(SceneProject project, string audioTrackId, AudioTrackClip clip)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(audioTrackId);
        _audioTrackId = audioTrackId;
        _clip = clip ?? throw new ArgumentNullException(nameof(clip));
    }

    public string Description => $"Add audio clip '{_clip.Label}'";

    public void Execute() => _project.AddAudioClip(_audioTrackId, _clip);

    public void Undo() => _project.RemoveAudioClip(_audioTrackId, _clip.ClipId);
}

public sealed class RemoveAudioClipCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _audioTrackId;
    private readonly string _clipId;
    private AudioTrackClip? _removedClip;

    public RemoveAudioClipCommand(SceneProject project, string audioTrackId, string clipId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(audioTrackId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clipId);
        _audioTrackId = audioTrackId;
        _clipId = clipId;
    }

    public string Description => $"Remove audio clip '{_removedClip?.Label ?? _clipId}'";

    public void Execute() => _removedClip = _project.RemoveAudioClip(_audioTrackId, _clipId);

    public void Undo()
    {
        if (_removedClip is not null)
            _project.AddAudioClip(_audioTrackId, _removedClip);
    }
}

public sealed class UpdateAudioClipCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _audioTrackId;
    private AudioTrackClip _updatedClip;
    private AudioTrackClip? _previousClip;

    public UpdateAudioClipCommand(SceneProject project, string audioTrackId, AudioTrackClip updatedClip)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(audioTrackId);
        _audioTrackId = audioTrackId;
        _updatedClip = updatedClip ?? throw new ArgumentNullException(nameof(updatedClip));
    }

    public string Description => $"Update audio clip '{_updatedClip.Label}'";

    public void Execute()
    {
        var prev = _project.UpdateAudioClip(_audioTrackId, _updatedClip);
        _previousClip ??= prev;
    }

    public void Undo()
    {
        if (_previousClip is not null)
            _project.UpdateAudioClip(_audioTrackId, _previousClip);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateAudioClipCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_audioTrackId, other._audioTrackId, StringComparison.Ordinal) &&
            string.Equals(_updatedClip.ClipId, other._updatedClip.ClipId, StringComparison.Ordinal))
        {
            _updatedClip = other._updatedClip;
            return true;
        }

        return false;
    }
}

public sealed class AddScenePropCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly SceneProp _prop;
    private readonly int? _insertIndex;

    public AddScenePropCommand(SceneProject project, SceneProp prop, int? insertIndex = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _prop = prop ?? throw new ArgumentNullException(nameof(prop));
        _insertIndex = insertIndex;
    }

    public string Description => $"Add prop '{_prop.DisplayName}'";

    public void Execute() => _project.AddProp(_prop, _insertIndex);

    public void Undo() => _project.RemoveProp(_prop.PropId);
}

public sealed class RemoveScenePropCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _propId;
    private SceneProp? _removedProp;
    private int _originalIndex;

    public RemoveScenePropCommand(SceneProject project, string propId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(propId);
        _propId = propId;
    }

    public string Description => $"Remove prop '{_removedProp?.DisplayName ?? _propId}'";

    public void Execute() => (_removedProp, _originalIndex) = _project.RemoveProp(_propId);

    public void Undo()
    {
        if (_removedProp is not null)
            _project.AddProp(_removedProp, _originalIndex);
    }
}

public sealed class UpdateScenePropCommand : IEditCommand
{
    private readonly SceneProject _project;
    private SceneProp _updatedProp;
    private SceneProp? _previousProp;

    public UpdateScenePropCommand(SceneProject project, SceneProp updatedProp)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updatedProp = updatedProp ?? throw new ArgumentNullException(nameof(updatedProp));
    }

    public string Description => $"Update prop '{_updatedProp.DisplayName}'";

    public void Execute()
    {
        var prev = _project.UpdateProp(_updatedProp);
        _previousProp ??= prev;
    }

    public void Undo()
    {
        if (_previousProp is not null)
            _project.UpdateProp(_previousProp);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateScenePropCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_updatedProp.PropId, other._updatedProp.PropId, StringComparison.Ordinal))
        {
            _updatedProp = other._updatedProp;
            return true;
        }

        return false;
    }
}

public sealed class AddSyncGroupCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly MultiCharacterSyncGroup _syncGroup;

    public AddSyncGroupCommand(SceneProject project, MultiCharacterSyncGroup syncGroup)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _syncGroup = syncGroup ?? throw new ArgumentNullException(nameof(syncGroup));
    }

    public string Description => $"Add sync lock '{_syncGroup.Label}'";

    public void Execute() => _project.AddSyncGroup(_syncGroup);

    public void Undo() => _project.RemoveSyncGroup(_syncGroup.SyncId);
}

public sealed class RemoveSyncGroupCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _syncId;
    private MultiCharacterSyncGroup? _removed;

    public RemoveSyncGroupCommand(SceneProject project, string syncId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(syncId);
        _syncId = syncId;
    }

    public string Description => $"Remove sync lock '{_removed?.Label ?? _syncId}'";

    public void Execute() => _removed = _project.RemoveSyncGroup(_syncId);

    public void Undo()
    {
        if (_removed is not null)
            _project.AddSyncGroup(_removed);
    }
}

public sealed class UpdateSyncGroupCommand : IEditCommand
{
    private readonly SceneProject _project;
    private MultiCharacterSyncGroup _updated;
    private MultiCharacterSyncGroup? _previous;

    public UpdateSyncGroupCommand(SceneProject project, MultiCharacterSyncGroup updated)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updated = updated ?? throw new ArgumentNullException(nameof(updated));
    }

    public string Description => $"Update sync lock '{_updated.Label}'";

    public void Execute()
    {
        var prev = _project.UpdateSyncGroup(_updated);
        _previous ??= prev;
    }

    public void Undo()
    {
        if (_previous is not null)
            _project.UpdateSyncGroup(_previous);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateSyncGroupCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_updated.SyncId, other._updated.SyncId, StringComparison.Ordinal))
        {
            _updated = other._updated;
            return true;
        }

        return false;
    }
}

public sealed class AddSceneSceneryCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly SceneScenery _scenery;
    private readonly int? _insertIndex;

    public AddSceneSceneryCommand(SceneProject project, SceneScenery scenery, int? insertIndex = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _scenery = scenery ?? throw new ArgumentNullException(nameof(scenery));
        _insertIndex = insertIndex;
    }

    public string Description => $"Import scenery '{_scenery.DisplayName}'";

    public void Execute() => _project.AddScenery(_scenery, _insertIndex);

    public void Undo() => _project.RemoveScenery(_scenery.SceneryId);
}

public sealed class RemoveSceneSceneryCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _sceneryId;
    private SceneScenery? _removed;
    private int _originalIndex;

    public RemoveSceneSceneryCommand(SceneProject project, string sceneryId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(sceneryId);
        _sceneryId = sceneryId;
    }

    public string Description => $"Remove scenery '{_removed?.DisplayName ?? _sceneryId}'";

    public void Execute() => (_removed, _originalIndex) = _project.RemoveScenery(_sceneryId);

    public void Undo()
    {
        if (_removed is not null)
            _project.AddScenery(_removed, _originalIndex);
    }
}

public sealed class UpdateSceneSceneryCommand : IEditCommand
{
    private readonly SceneProject _project;
    private SceneScenery _updated;
    private SceneScenery? _previous;

    public UpdateSceneSceneryCommand(SceneProject project, SceneScenery updated)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updated = updated ?? throw new ArgumentNullException(nameof(updated));
    }

    public string Description => $"Update scenery '{_updated.DisplayName}'";

    public void Execute()
    {
        var prev = _project.UpdateScenery(_updated);
        _previous ??= prev;
    }

    public void Undo()
    {
        if (_previous is not null)
            _project.UpdateScenery(_previous);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateSceneSceneryCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_updated.SceneryId, other._updated.SceneryId, StringComparison.Ordinal))
        {
            _updated = other._updated;
            return true;
        }

        return false;
    }
}

public sealed class UpsertTransformCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly SceneTransformCueTargetKind _targetKind;
    private readonly string _targetId;
    private float _timeSeconds;
    private SceneVec3? _position;
    private float? _pitchDegrees;
    private float? _yawDegrees;
    private float? _rollDegrees;
    private float? _scale;
    private string? _explicitLabel;
    private IReadOnlyList<SceneTransformCue>? _previousCues;
    private SceneTransformCue? _resultingCue;

    public UpsertTransformCueCommand(
        SceneProject project,
        SceneTransformCueTargetKind targetKind,
        string targetId,
        float timeSeconds,
        SceneVec3? position = null,
        float? yawDegrees = null,
        float? scale = null,
        string? explicitLabel = null,
        float? pitchDegrees = null,
        float? rollDegrees = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        _targetKind = targetKind;
        _targetId = targetId;
        _timeSeconds = TransformCueEvaluator.NormalizeCueTime(timeSeconds);
        _position = position;
        _pitchDegrees = pitchDegrees;
        _yawDegrees = yawDegrees;
        _rollDegrees = rollDegrees;
        _scale = scale;
        _explicitLabel = explicitLabel;
    }

    public SceneTransformCue? ResultingCue => _resultingCue;

    public string Description => $"Key transform ({_resultingCue?.TypeBadge ?? "Transform"}) @ {_timeSeconds:0.00}s";

    public void Execute()
    {
        var current = _project.GetTransformCues(_targetKind, _targetId);
        _previousCues ??= current;
        var (updatedList, cue) = TransformCueEvaluator.UpsertMergedCue(
            _previousCues,
            _timeSeconds,
            _position,
            _yawDegrees,
            _scale,
            explicitLabel: _explicitLabel,
            pitchDegrees: _pitchDegrees,
            rollDegrees: _rollDegrees);
        _resultingCue = cue;
        _project.SetTransformCues(_targetKind, _targetId, updatedList);
    }

    public void Undo()
    {
        if (_previousCues is not null)
            _project.SetTransformCues(_targetKind, _targetId, _previousCues);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpsertTransformCueCommand other &&
            ReferenceEquals(_project, other._project) &&
            _targetKind == other._targetKind &&
            string.Equals(_targetId, other._targetId, StringComparison.Ordinal) &&
            MathF.Abs(_timeSeconds - other._timeSeconds) <= SceneTransformCue.MergeWindowSeconds + 1e-5f)
        {
            _position = other._position ?? _position;
            _pitchDegrees = other._pitchDegrees ?? _pitchDegrees;
            _yawDegrees = other._yawDegrees ?? _yawDegrees;
            _rollDegrees = other._rollDegrees ?? _rollDegrees;
            _scale = other._scale ?? _scale;
            _explicitLabel = other._explicitLabel ?? _explicitLabel;
            return true;
        }

        return false;
    }
}

public sealed class UpdateTransformCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly SceneTransformCueTargetKind _targetKind;
    private readonly string _targetId;
    private SceneTransformCue _updatedCue;
    private IReadOnlyList<SceneTransformCue>? _previousCues;

    public UpdateTransformCueCommand(
        SceneProject project,
        SceneTransformCueTargetKind targetKind,
        string targetId,
        SceneTransformCue updatedCue)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        _targetKind = targetKind;
        _targetId = targetId;
        _updatedCue = updatedCue ?? throw new ArgumentNullException(nameof(updatedCue));
    }

    public string Description => $"Update transform cue '{_updatedCue.EffectiveLabel}'";

    public void Execute()
    {
        var current = _project.GetTransformCues(_targetKind, _targetId);
        _previousCues ??= current;
        var next = TransformCueEvaluator.UpdateCue(_previousCues, _updatedCue);
        _project.SetTransformCues(_targetKind, _targetId, next);
    }

    public void Undo()
    {
        if (_previousCues is not null)
            _project.SetTransformCues(_targetKind, _targetId, _previousCues);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateTransformCueCommand other &&
            ReferenceEquals(_project, other._project) &&
            _targetKind == other._targetKind &&
            string.Equals(_targetId, other._targetId, StringComparison.Ordinal) &&
            string.Equals(_updatedCue.CueId, other._updatedCue.CueId, StringComparison.Ordinal))
        {
            _updatedCue = other._updatedCue;
            return true;
        }

        return false;
    }
}

public sealed class RemoveTransformCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly SceneTransformCueTargetKind _targetKind;
    private readonly string _targetId;
    private readonly string _cueId;
    private IReadOnlyList<SceneTransformCue>? _previousCues;

    public RemoveTransformCueCommand(
        SceneProject project,
        SceneTransformCueTargetKind targetKind,
        string targetId,
        string cueId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(cueId);
        _targetKind = targetKind;
        _targetId = targetId;
        _cueId = cueId;
    }

    public string Description => $"Remove transform cue '{_cueId}'";

    public void Execute()
    {
        var current = _project.GetTransformCues(_targetKind, _targetId);
        _previousCues ??= current;
        var next = TransformCueEvaluator.RemoveCue(_previousCues, _cueId);
        _project.SetTransformCues(_targetKind, _targetId, next);
    }

    public void Undo()
    {
        if (_previousCues is not null)
            _project.SetTransformCues(_targetKind, _targetId, _previousCues);
    }
}

public sealed class AddCustomShaderCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly CustomShaderAttachment _shader;
    private readonly int? _insertIndex;

    public AddCustomShaderCommand(SceneProject project, CustomShaderAttachment shader, int? insertIndex = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _shader = shader ?? throw new ArgumentNullException(nameof(shader));
        _insertIndex = insertIndex;
    }

    public string Description => $"Add custom shader '{_shader.DisplayName}'";

    public void Execute() => _project.AddCustomShader(_shader, _insertIndex);

    public void Undo() => _project.RemoveCustomShader(_shader.ShaderId);
}

public sealed class UpdateCustomShaderCommand : IEditCommand
{
    private readonly SceneProject _project;
    private CustomShaderAttachment _updated;
    private CustomShaderAttachment? _previous;

    public UpdateCustomShaderCommand(SceneProject project, CustomShaderAttachment updated)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updated = updated ?? throw new ArgumentNullException(nameof(updated));
    }

    public string Description => $"Update custom shader '{_updated.DisplayName}'";

    public void Execute()
    {
        var prev = _project.UpdateCustomShader(_updated);
        _previous ??= prev;
    }

    public void Undo()
    {
        if (_previous is not null)
            _project.UpdateCustomShader(_previous);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateCustomShaderCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_updated.ShaderId, other._updated.ShaderId, StringComparison.Ordinal))
        {
            _updated = other._updated;
            return true;
        }

        return false;
    }
}

public sealed class RemoveCustomShaderCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _shaderId;
    private CustomShaderAttachment? _removed;
    private int _originalIndex;

    public RemoveCustomShaderCommand(SceneProject project, string shaderId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(shaderId);
        _shaderId = shaderId;
    }

    public string Description => $"Remove custom shader '{_removed?.DisplayName ?? _shaderId}'";

    public void Execute() => (_removed, _originalIndex) = _project.RemoveCustomShader(_shaderId);

    public void Undo()
    {
        if (_removed is not null)
            _project.AddCustomShader(_removed, _originalIndex);
    }
}

public sealed class AddTimelineMarkerCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly TimelineMarker _marker;

    public AddTimelineMarkerCommand(SceneProject project, TimelineMarker marker)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _marker = marker ?? throw new ArgumentNullException(nameof(marker));
    }

    public string Description => $"Add timeline marker '{_marker.EffectiveLabel}'";

    public void Execute() => _project.AddTimelineMarker(_marker);

    public void Undo() => _project.RemoveTimelineMarker(_marker.MarkerId);
}

public sealed class AddTimelineMarkersBatchCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly IReadOnlyList<TimelineMarker> _markers;

    public AddTimelineMarkersBatchCommand(SceneProject project, IReadOnlyList<TimelineMarker> markers)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _markers = markers ?? throw new ArgumentNullException(nameof(markers));
    }

    public string Description => $"Add {_markers.Count} timeline marker(s)";

    public void Execute()
    {
        foreach (var marker in _markers)
            _project.AddTimelineMarker(marker);
    }

    public void Undo()
    {
        for (var i = _markers.Count - 1; i >= 0; i--)
            _project.RemoveTimelineMarker(_markers[i].MarkerId);
    }
}

public sealed class UpdateTimelineMarkerCommand : IEditCommand
{
    private readonly SceneProject _project;
    private TimelineMarker _updated;
    private TimelineMarker? _previous;

    public UpdateTimelineMarkerCommand(SceneProject project, TimelineMarker updated)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updated = updated ?? throw new ArgumentNullException(nameof(updated));
    }

    public string Description => $"Update timeline marker '{_updated.EffectiveLabel}'";

    public void Execute()
    {
        var prev = _project.UpdateTimelineMarker(_updated);
        _previous ??= prev;
    }

    public void Undo()
    {
        if (_previous is not null)
            _project.UpdateTimelineMarker(_previous);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateTimelineMarkerCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_updated.MarkerId, other._updated.MarkerId, StringComparison.Ordinal))
        {
            _updated = other._updated;
            return true;
        }

        return false;
    }
}

public sealed class RemoveTimelineMarkerCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _markerId;
    private TimelineMarker? _removed;

    public RemoveTimelineMarkerCommand(SceneProject project, string markerId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(markerId);
        _markerId = markerId;
    }

    public string Description => $"Remove timeline marker '{_removed?.EffectiveLabel ?? _markerId}'";

    public void Execute() => _removed = _project.RemoveTimelineMarker(_markerId);

    public void Undo()
    {
        if (_removed is not null)
            _project.AddTimelineMarker(_removed);
    }
}

public sealed class AddCharacterExpressionCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private readonly CharacterExpressionCue _cue;

    public AddCharacterExpressionCueCommand(SceneProject project, string trackId, CharacterExpressionCue cue)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        _trackId = trackId;
        _cue = cue ?? throw new ArgumentNullException(nameof(cue));
    }

    public string Description => $"Add expression cue '{_cue.EffectiveLabel}'";

    public void Execute() => _project.AddCharacterExpressionCue(_trackId, _cue);

    public void Undo() => _project.RemoveCharacterExpressionCue(_trackId, _cue.CueId);
}

public sealed class RemoveCharacterExpressionCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private readonly string _cueId;
    private CharacterExpressionCue? _removedCue;

    public RemoveCharacterExpressionCueCommand(SceneProject project, string trackId, string cueId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentException.ThrowIfNullOrWhiteSpace(cueId);
        _trackId = trackId;
        _cueId = cueId;
    }

    public string Description => $"Remove expression cue '{_removedCue?.EffectiveLabel ?? _cueId}'";

    public void Execute() => _removedCue = _project.RemoveCharacterExpressionCue(_trackId, _cueId);

    public void Undo()
    {
        if (_removedCue is not null)
            _project.AddCharacterExpressionCue(_trackId, _removedCue);
    }
}

public sealed class UpdateCharacterExpressionCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _trackId;
    private CharacterExpressionCue _updatedCue;
    private CharacterExpressionCue? _previousCue;

    public UpdateCharacterExpressionCueCommand(SceneProject project, string trackId, CharacterExpressionCue updatedCue)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        _trackId = trackId;
        _updatedCue = updatedCue ?? throw new ArgumentNullException(nameof(updatedCue));
    }

    public string Description => $"Update expression cue '{_updatedCue.EffectiveLabel}'";

    public void Execute()
    {
        var prev = _project.UpdateCharacterExpressionCue(_trackId, _updatedCue);
        _previousCue ??= prev;
    }

    public void Undo()
    {
        if (_previousCue is not null)
            _project.UpdateCharacterExpressionCue(_trackId, _previousCue);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateCharacterExpressionCueCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_trackId, other._trackId, StringComparison.Ordinal) &&
            string.Equals(_updatedCue.CueId, other._updatedCue.CueId, StringComparison.Ordinal))
        {
            _updatedCue = other._updatedCue;
            return true;
        }

        return false;
    }
}

public sealed class AddPathSplineCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly PathSplineOwnerKind _ownerKind;
    private readonly string _ownerId;
    private readonly MotionPathSpline _spline;

    public AddPathSplineCommand(
        SceneProject project,
        PathSplineOwnerKind ownerKind,
        string ownerId,
        MotionPathSpline spline)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        _ownerKind = ownerKind;
        _ownerId = ownerId;
        _spline = spline ?? throw new ArgumentNullException(nameof(spline));
    }

    public string Description => $"Add motion path '{_spline.EffectiveLabel}'";

    public void Execute() => _project.AddPathSpline(_ownerKind, _ownerId, _spline);

    public void Undo() => _project.RemovePathSpline(_ownerKind, _ownerId, _spline.PathId);
}

public sealed class UpdatePathSplineCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly PathSplineOwnerKind _ownerKind;
    private readonly string _ownerId;
    private MotionPathSpline _updated;
    private MotionPathSpline? _previous;

    public UpdatePathSplineCommand(
        SceneProject project,
        PathSplineOwnerKind ownerKind,
        string ownerId,
        MotionPathSpline updated)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        _ownerKind = ownerKind;
        _ownerId = ownerId;
        _updated = updated ?? throw new ArgumentNullException(nameof(updated));
    }

    public string Description => $"Update motion path '{_updated.EffectiveLabel}'";

    public void Execute()
    {
        var prev = _project.UpdatePathSpline(_ownerKind, _ownerId, _updated);
        _previous ??= prev;
    }

    public void Undo()
    {
        if (_previous is not null)
            _project.UpdatePathSpline(_ownerKind, _ownerId, _previous);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdatePathSplineCommand other &&
            ReferenceEquals(_project, other._project) &&
            _ownerKind == other._ownerKind &&
            string.Equals(_ownerId, other._ownerId, StringComparison.Ordinal) &&
            string.Equals(_updated.PathId, other._updated.PathId, StringComparison.Ordinal))
        {
            _updated = other._updated;
            return true;
        }

        return false;
    }
}

public sealed class RemovePathSplineCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly PathSplineOwnerKind _ownerKind;
    private readonly string _ownerId;
    private readonly string _pathId;
    private MotionPathSpline? _removed;

    public RemovePathSplineCommand(
        SceneProject project,
        PathSplineOwnerKind ownerKind,
        string ownerId,
        string pathId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(pathId);
        _ownerKind = ownerKind;
        _ownerId = ownerId;
        _pathId = pathId;
    }

    public string Description => $"Remove motion path '{_removed?.EffectiveLabel ?? _pathId}'";

    public void Execute() => _removed = _project.RemovePathSpline(_ownerKind, _ownerId, _pathId);

    public void Undo()
    {
        if (_removed is not null)
            _project.AddPathSpline(_ownerKind, _ownerId, _removed);
    }
}

public sealed class UpdateEnvironmentTrackCommand : IEditCommand
{
    private readonly SceneProject _project;
    private EnvironmentTrack _updated;
    private EnvironmentTrack? _previous;

    public UpdateEnvironmentTrackCommand(SceneProject project, EnvironmentTrack updated)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updated = updated ?? throw new ArgumentNullException(nameof(updated));
    }

    public string Description => "Update environment / skybox settings";

    public void Execute()
    {
        var prev = _project.SetEnvironmentTrack(_updated);
        _previous ??= prev;
    }

    public void Undo()
    {
        if (_previous is not null)
            _project.SetEnvironmentTrack(_previous);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateEnvironmentTrackCommand other && ReferenceEquals(_project, other._project))
        {
            _updated = other._updated;
            return true;
        }

        return false;
    }
}

public sealed class AddSceneLightCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly SceneLight _light;
    private readonly int? _insertIndex;

    public AddSceneLightCommand(SceneProject project, SceneLight light, int? insertIndex = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _light = light ?? throw new ArgumentNullException(nameof(light));
        _insertIndex = insertIndex;
    }

    public string Description => $"Add {(_light.Kind.ToString().ToLowerInvariant())} light '{_light.DisplayName}'";

    public void Execute() => _project.AddLight(_light, _insertIndex);

    public void Undo() => _project.RemoveLight(_light.LightId);
}

public sealed class RemoveSceneLightCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _lightId;
    private SceneLight? _removed;
    private int _originalIndex;

    public RemoveSceneLightCommand(SceneProject project, string lightId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(lightId);
        _lightId = lightId;
    }

    public string Description => $"Remove light '{_removed?.DisplayName ?? _lightId}'";

    public void Execute() => (_removed, _originalIndex) = _project.RemoveLight(_lightId);

    public void Undo()
    {
        if (_removed is not null)
            _project.AddLight(_removed, _originalIndex);
    }
}

public sealed class UpdateSceneLightCommand : IEditCommand
{
    private readonly SceneProject _project;
    private SceneLight _updated;
    private SceneLight? _previous;

    public UpdateSceneLightCommand(SceneProject project, SceneLight updated)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updated = updated ?? throw new ArgumentNullException(nameof(updated));
    }

    public string Description => $"Update light '{_updated.DisplayName}'";

    public void Execute()
    {
        var prev = _project.UpdateLight(_updated);
        _previous ??= prev;
    }

    public void Undo()
    {
        if (_previous is not null)
            _project.UpdateLight(_previous);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateSceneLightCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_updated.LightId, other._updated.LightId, StringComparison.Ordinal))
        {
            _updated = other._updated;
            return true;
        }

        return false;
    }
}

public sealed class AddSceneLightCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _lightId;
    private readonly SceneLightCue _cue;

    public AddSceneLightCueCommand(SceneProject project, string lightId, SceneLightCue cue)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(lightId);
        _lightId = lightId;
        _cue = cue ?? throw new ArgumentNullException(nameof(cue));
    }

    public string Description => $"Add light cue '{_cue.EffectiveLabel}'";

    public void Execute() => _project.AddLightCue(_lightId, _cue);

    public void Undo() => _project.RemoveLightCue(_lightId, _cue.CueId);
}

public sealed class UpdateSceneLightCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _lightId;
    private SceneLightCue _updated;
    private SceneLightCue? _previous;

    public UpdateSceneLightCueCommand(SceneProject project, string lightId, SceneLightCue updated)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(lightId);
        _lightId = lightId;
        _updated = updated ?? throw new ArgumentNullException(nameof(updated));
    }

    public string Description => $"Update light cue '{_updated.EffectiveLabel}'";

    public void Execute()
    {
        var prev = _project.UpdateLightCue(_lightId, _updated);
        _previous ??= prev;
    }

    public void Undo()
    {
        if (_previous is not null)
            _project.UpdateLightCue(_lightId, _previous);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateSceneLightCueCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_lightId, other._lightId, StringComparison.Ordinal) &&
            string.Equals(_updated.CueId, other._updated.CueId, StringComparison.Ordinal))
        {
            _updated = other._updated;
            return true;
        }

        return false;
    }
}

public sealed class RemoveSceneLightCueCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _lightId;
    private readonly string _cueId;
    private SceneLightCue? _removed;

    public RemoveSceneLightCueCommand(SceneProject project, string lightId, string cueId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(lightId);
        ArgumentException.ThrowIfNullOrWhiteSpace(cueId);
        _lightId = lightId;
        _cueId = cueId;
    }

    public string Description => $"Remove light cue '{_removed?.EffectiveLabel ?? _cueId}'";

    public void Execute() => _removed = _project.RemoveLightCue(_lightId, _cueId);

    public void Undo()
    {
        if (_removed is not null)
            _project.AddLightCue(_lightId, _removed);
    }
}

public sealed class AddPostFxKeyframeCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly PostFxKeyframe _keyframe;

    public AddPostFxKeyframeCommand(SceneProject project, PostFxKeyframe keyframe)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _keyframe = keyframe ?? throw new ArgumentNullException(nameof(keyframe));
    }

    public string Description => $"Add Post-FX keyframe '{_keyframe.EffectiveLabel}'";

    public void Execute() => _project.AddPostFxKeyframe(_keyframe);

    public void Undo() => _project.RemovePostFxKeyframe(_keyframe.KeyframeId);
}

public sealed class UpdatePostFxKeyframeCommand : IEditCommand
{
    private readonly SceneProject _project;
    private PostFxKeyframe _updated;
    private PostFxKeyframe? _previous;

    public UpdatePostFxKeyframeCommand(SceneProject project, PostFxKeyframe updated)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _updated = updated ?? throw new ArgumentNullException(nameof(updated));
    }

    public string Description => $"Update Post-FX keyframe '{_updated.EffectiveLabel}'";

    public void Execute()
    {
        var prev = _project.UpdatePostFxKeyframe(_updated);
        _previous ??= prev;
    }

    public void Undo()
    {
        if (_previous is not null)
            _project.UpdatePostFxKeyframe(_previous);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdatePostFxKeyframeCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_updated.KeyframeId, other._updated.KeyframeId, StringComparison.Ordinal))
        {
            _updated = other._updated;
            return true;
        }

        return false;
    }
}

public sealed class RemovePostFxKeyframeCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _keyframeId;
    private PostFxKeyframe? _removed;

    public RemovePostFxKeyframeCommand(SceneProject project, string keyframeId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(keyframeId);
        _keyframeId = keyframeId;
    }

    public string Description => $"Remove Post-FX keyframe '{_removed?.EffectiveLabel ?? _keyframeId}'";

    public void Execute() => _removed = _project.RemovePostFxKeyframe(_keyframeId);

    public void Undo()
    {
        if (_removed is not null)
            _project.AddPostFxKeyframe(_removed);
    }
}

public sealed class SetPluginPropertyCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _pluginId;
    private readonly PluginInspectorTargetKind _targetKind;
    private readonly string _targetId;
    private readonly string _propertyId;
    private string _newValue;
    private bool _capturedPrevious;
    private bool _existedBefore;
    private string? _previousValue;

    public SetPluginPropertyCommand(
        SceneProject project,
        string pluginId,
        PluginInspectorTargetKind targetKind,
        string targetId,
        string propertyId,
        string newValue)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyId);
        _pluginId = pluginId;
        _targetKind = targetKind;
        _targetId = targetId;
        _propertyId = propertyId;
        _newValue = newValue ?? string.Empty;
    }

    public string Description => $"Set plugin property '{_pluginId}.{_propertyId}'";

    public void Execute()
    {
        var (existed, previous) = _project.SetPluginProperty(
            _pluginId,
            _targetKind,
            _targetId,
            _propertyId,
            _newValue);
        if (!_capturedPrevious)
        {
            _existedBefore = existed;
            _previousValue = previous;
            _capturedPrevious = true;
        }
    }

    public void Undo()
    {
        if (!_capturedPrevious)
            return;

        if (_existedBefore)
        {
            _project.SetPluginProperty(
                _pluginId,
                _targetKind,
                _targetId,
                _propertyId,
                _previousValue ?? string.Empty);
        }
        else
        {
            _project.RemovePluginProperty(_pluginId, _targetKind, _targetId, _propertyId);
        }
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is SetPluginPropertyCommand other &&
            ReferenceEquals(_project, other._project) &&
            string.Equals(_pluginId, other._pluginId, StringComparison.Ordinal) &&
            _targetKind == other._targetKind &&
            string.Equals(_targetId, other._targetId, StringComparison.Ordinal) &&
            string.Equals(_propertyId, other._propertyId, StringComparison.Ordinal))
        {
            _newValue = other._newValue;
            return true;
        }

        return false;
    }
}

public sealed class RemovePluginPropertyCommand : IEditCommand
{
    private readonly SceneProject _project;
    private readonly string _pluginId;
    private readonly PluginInspectorTargetKind _targetKind;
    private readonly string _targetId;
    private readonly string _propertyId;
    private bool _capturedPrevious;
    private bool _existedBefore;
    private string? _previousValue;

    public RemovePluginPropertyCommand(
        SceneProject project,
        string pluginId,
        PluginInspectorTargetKind targetKind,
        string targetId,
        string propertyId)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyId);
        _pluginId = pluginId;
        _targetKind = targetKind;
        _targetId = targetId;
        _propertyId = propertyId;
    }

    public string Description => $"Reset plugin property '{_pluginId}.{_propertyId}'";

    public void Execute()
    {
        var (existed, previous) = _project.RemovePluginProperty(
            _pluginId,
            _targetKind,
            _targetId,
            _propertyId);
        if (!_capturedPrevious)
        {
            _existedBefore = existed;
            _previousValue = previous;
            _capturedPrevious = true;
        }
    }

    public void Undo()
    {
        if (_capturedPrevious && _existedBefore)
        {
            _project.SetPluginProperty(
                _pluginId,
                _targetKind,
                _targetId,
                _propertyId,
                _previousValue ?? string.Empty);
        }
    }
}
