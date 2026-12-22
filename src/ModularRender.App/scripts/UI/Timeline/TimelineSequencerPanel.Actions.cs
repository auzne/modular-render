using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Animations;
using ModularRender.Core.Audio;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class TimelineSequencerPanel
{
    public bool DeleteSelectedItem()
    {
        if (_project is null || _isPlaybackLocked)
            return false;

        if (_selectedObjects.Count >= 2)
        {
            var batchCmd = BatchSceneObjectUpdater.BuildDeleteSelectedCommand(_project, _selectedObjects);
            if (batchCmd is null)
                return false;

            _history.Execute(batchCmd, allowMerge: false);
            ApplySelection(default);
            return true;
        }

        switch (_selection.Kind)
        {
            case SequencerSelectionKind.CharacterTrack when _selection.TrackId is string charId:
                if (_project.CharacterTracks.Count <= 1 || _project.TryGetCharacterTrack(charId) is null)
                    return false;
                _history.Execute(new RemoveCharacterTrackCommand(_project, charId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.CharacterLayer when _selection.TrackId is string layerCharId && _selection.ItemId is string layerId:
                if (_project.TryGetCharacterTrack(layerCharId) is not CharacterTrack ct || ct.EffectiveTimelines.Count <= 1)
                    return false;
                _history.Execute(new RemoveCharacterTimelineLayerCommand(_project, layerCharId, layerId), allowMerge: false);
                ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: layerCharId));
                return true;

            case SequencerSelectionKind.SceneProp when _selection.ItemId is string propId:
                if (_project.TryGetProp(propId) is null)
                    return false;
                _history.Execute(new RemoveScenePropCommand(_project, propId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.SceneScenery when _selection.ItemId is string sceneryId:
                if (_project.TryGetScenery(sceneryId) is null)
                    return false;
                _history.Execute(new RemoveSceneSceneryCommand(_project, sceneryId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.SceneLight when _selection.ItemId is string lightId:
                if (_project.TryGetLight(lightId) is null)
                    return false;
                _history.Execute(new RemoveSceneLightCommand(_project, lightId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.SceneLightCue when _selection.TrackId is string cueLightId && _selection.ItemId is string lightCueId:
                if (_project.TryGetLightCue(cueLightId, lightCueId) is null)
                    return false;
                _history.Execute(new RemoveSceneLightCueCommand(_project, cueLightId, lightCueId), allowMerge: false);
                ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: cueLightId));
                return true;

            case SequencerSelectionKind.SyncGroup when _selection.ItemId is string syncId:
                if (_project.TryGetSyncGroup(syncId) is null)
                    return false;
                _history.Execute(new RemoveSyncGroupCommand(_project, syncId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.CameraShot when _selection.ItemId is string shotId:
                if (!_project.CameraTrack.Shots.Any(s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal)))
                    return false;
                _history.Execute(new RemoveCameraShotCommand(_project, shotId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.EnvironmentCue when _selection.ItemId is string cueId:
                if (!_project.EnvironmentTrack.Cues.Any(c => string.Equals(c.CueId, cueId, StringComparison.Ordinal)))
                    return false;
                _history.Execute(new RemoveEnvironmentCueCommand(_project, cueId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.CharacterStateCue when _selection.TrackId is string cueTrackId && _selection.ItemId is string charCueId:
                if (_project.TryGetCharacterStateCue(cueTrackId, charCueId) is null)
                    return false;
                _history.Execute(new RemoveCharacterStateCueCommand(_project, cueTrackId, charCueId), allowMerge: false);
                ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cueTrackId));
                return true;

            case SequencerSelectionKind.CharacterExpressionCue when _selection.TrackId is string exprTrackId && _selection.ItemId is string exprCueId:
                if (_project.TryGetCharacterExpressionCue(exprTrackId, exprCueId) is null)
                    return false;
                _history.Execute(new RemoveCharacterExpressionCueCommand(_project, exprTrackId, exprCueId), allowMerge: false);
                ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: exprTrackId));
                return true;

            case SequencerSelectionKind.CharacterRagdollSpan when _selection.TrackId is string ragTrackId && _selection.ItemId is string ragSpanId:
                if (_project.TryGetCharacterRagdollSpan(ragTrackId, ragSpanId) is null)
                    return false;
                _history.Execute(new RemoveCharacterRagdollSpanCommand(_project, ragTrackId, ragSpanId), allowMerge: false);
                ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: ragTrackId));
                return true;

            case SequencerSelectionKind.TransformCue when _selection.TrackId is string tOwnerId && _selection.ItemId is string tCueId:
                if (_project.TryGetTransformCue(_selection.TargetKind, tOwnerId, tCueId) is null)
                    return false;
                _history.Execute(new RemoveTransformCueCommand(_project, _selection.TargetKind, tOwnerId, tCueId), allowMerge: false);
                ApplySelection(_selection.TargetKind switch
                {
                    SceneTransformCueTargetKind.Character => new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: tOwnerId),
                    SceneTransformCueTargetKind.Prop => new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: tOwnerId),
                    SceneTransformCueTargetKind.Scenery => new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: tOwnerId),
                    SceneTransformCueTargetKind.Light => new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: tOwnerId),
                    _ => default
                });
                return true;

            case SequencerSelectionKind.PathSpline when _selection.TrackId is string pOwnerId && _selection.ItemId is string pathId:
            {
                var ownerKind = _selection.TargetKind == SceneTransformCueTargetKind.Prop
                    ? PathSplineOwnerKind.Prop
                    : PathSplineOwnerKind.Character;
                if (_project.TryGetPathSpline(ownerKind, pOwnerId, pathId) is null)
                    return false;
                _history.Execute(new RemovePathSplineCommand(_project, ownerKind, pOwnerId, pathId), allowMerge: false);
                ApplySelection(ownerKind == PathSplineOwnerKind.Prop
                    ? new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: pOwnerId)
                    : new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: pOwnerId));
                return true;
            }

            case SequencerSelectionKind.AudioTrack when _selection.TrackId is string audTrackId:
                if (!_project.AudioTracks.Any(t => string.Equals(t.TrackId, audTrackId, StringComparison.Ordinal)))
                    return false;
                _history.Execute(new RemoveAudioTrackCommand(_project, audTrackId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.AudioClip when _selection.TrackId is string clipTrackId && _selection.ItemId is string clipId:
                if (!_project.AudioTracks.Any(t => string.Equals(t.TrackId, clipTrackId, StringComparison.Ordinal) &&
                                                   t.Clips.Any(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal))))
                    return false;
                _history.Execute(new RemoveAudioClipCommand(_project, clipTrackId, clipId), allowMerge: false);
                ApplySelection(new SequencerSelection(SequencerSelectionKind.AudioTrack, TrackId: clipTrackId));
                return true;

            case SequencerSelectionKind.TimelineMarker when _selection.ItemId is string markerId:
                if (_project.TryGetTimelineMarker(markerId) is null)
                    return false;
                _history.Execute(new RemoveTimelineMarkerCommand(_project, markerId), allowMerge: false);
                ApplySelection(default);
                return true;

            default:
                return false;
        }
    }

    public bool BeginRenameSelectedItem()
    {
        if (_project is null || _isPlaybackLocked)
            return false;

        switch (_selection.Kind)
        {
            case SequencerSelectionKind.CharacterTrack when _selection.TrackId is string charId:
                return PromptRenameCharacterTrack(charId);

            case SequencerSelectionKind.CharacterLayer when _selection.TrackId is string layerCharId && _selection.ItemId is string layerId:
                return PromptRenameTimelineLayer(layerCharId, layerId);

            case SequencerSelectionKind.CharacterStateCue when _selection.TrackId is string cueCharId && _selection.ItemId is string charCueId:
                return PromptRenameCharacterStateCue(cueCharId, charCueId);

            case SequencerSelectionKind.CharacterExpressionCue when _selection.TrackId is string exprCharId && _selection.ItemId is string exprCueId:
                return PromptRenameCharacterExpressionCue(exprCharId, exprCueId);

            case SequencerSelectionKind.CharacterRagdollSpan when _selection.TrackId is string ragCharId && _selection.ItemId is string ragSpanId:
                return PromptRenameCharacterRagdollSpan(ragCharId, ragSpanId);

            case SequencerSelectionKind.TransformCue when _selection.TrackId is string tOwnerId && _selection.ItemId is string tCueId:
                return PromptRenameTransformCue(_selection.TargetKind, tOwnerId, tCueId);

            case SequencerSelectionKind.PathSpline when _selection.TrackId is string pOwnerId && _selection.ItemId is string pathId:
                return PromptRenamePathSpline(
                    _selection.TargetKind == SceneTransformCueTargetKind.Prop
                        ? PathSplineOwnerKind.Prop
                        : PathSplineOwnerKind.Character,
                    pOwnerId,
                    pathId);

            case SequencerSelectionKind.SceneProp when _selection.ItemId is string propId:
                return PromptRenameProp(propId);

            case SequencerSelectionKind.SceneScenery when _selection.ItemId is string sceneryId:
                return PromptRenameScenery(sceneryId);

            case SequencerSelectionKind.SceneLight when _selection.ItemId is string lightId:
                return PromptRenameLight(lightId);

            case SequencerSelectionKind.SceneLightCue when _selection.TrackId is string cueLightId && _selection.ItemId is string lightCueId:
                return PromptRenameLightCue(cueLightId, lightCueId);

            case SequencerSelectionKind.AudioTrack when _selection.TrackId is string audTrackId:
                return PromptRenameAudioTrack(audTrackId);

            case SequencerSelectionKind.SyncGroup when _selection.ItemId is string syncId:
                return PromptRenameSyncGroup(syncId);

            case SequencerSelectionKind.CameraShot when _selection.ItemId is string shotId:
                return PromptRenameCameraShot(shotId);

            case SequencerSelectionKind.AudioClip when _selection.TrackId is string clipTrackId && _selection.ItemId is string clipId:
                return PromptRenameAudioClip(clipTrackId, clipId);

            case SequencerSelectionKind.TimelineMarker when _selection.ItemId is string markerId:
                return PromptRenameTimelineMarker(markerId);

            default:
                return false;
        }
    }

    public void RefreshAnimationLibraryMenus()
    {
        _menuAnimationIds.Clear();
        var toolbarPopup = _addAnimationMenu.GetPopup();
        toolbarPopup.Clear();
        _addAnimSubmenu.Clear();
        _addAnimLayerSubmenu.Clear();

        var ordered = _library.Animations.Values
            .OrderBy(a => a.GroupId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.EffectiveDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        for (var i = 0; i < ordered.Length; i++)
        {
            var anim = ordered[i];
            _menuAnimationIds.Add(anim.Id);
            var partTag = anim.AffectedBodyParts != BodyPartMask.FullBody
                ? $" ({BodyPartMaskUtility.FormatDisplay(anim.AffectedBodyParts)})"
                : string.Empty;
            var label = $"[{anim.GroupId}] {anim.EffectiveDisplayName}{partTag}";
            toolbarPopup.AddItem(label, i);
            _addAnimSubmenu.AddItem(label, i);
            _addAnimLayerSubmenu.AddItem(label, i);
        }

        _addAnimationMenu.Disabled = ordered.Length == 0;
    }

    private void OnAnimationDroppedOnCanvas(string animationId, SequencerRowDescriptor? row, float dropTime)
    {
        if (_project is null)
            return;

        string? targetTrackId = null;
        string? targetLayerId = null;
        var forceNewLayer = false;

        if (row is not null)
        {
            switch (row.Kind)
            {
                case SequencerRowKind.Character or SequencerRowKind.CharacterLayer
                    when row.CompiledCharacter is CompiledCharacterTrack cct && row.CompiledLayer is CompiledCharacterTimelineLayer compiledLayer:
                    targetTrackId = cct.Track.TrackId;
                    targetLayerId = compiledLayer.Layer.LayerId;

                    // If dragging a partial-body animation (e.g. Wave Hello, Nod Agree) directly on top of
                    // an existing non-empty lane interval, automatically layer it at the dropped timestamp.
                    if (_library.TryGetAnimation(animationId, out var droppedAnim) &&
                        droppedAnim is not null &&
                        droppedAnim.AffectedBodyParts != BodyPartMask.FullBody &&
                        compiledLayer.CompiledGraphTrack.Segments.Count > 0 &&
                        dropTime >= compiledLayer.StartTime - 0.05f &&
                        dropTime <= compiledLayer.EndTime + 0.05f)
                    {
                        forceNewLayer = true;
                    }
                    break;

                case SequencerRowKind.CharacterGroupHeader when row.CompiledCharacter is CompiledCharacterTrack groupCct:
                    targetTrackId = groupCct.Track.TrackId;
                    forceNewLayer = true;
                    break;

                case SequencerRowKind.CharacterCues or SequencerRowKind.CharacterRagdoll
                    when row.CompiledCharacter is CompiledCharacterTrack subCct:
                    targetTrackId = subCct.Track.TrackId;
                    targetLayerId = subCct.Track.EffectiveTimelines.FirstOrDefault()?.LayerId;
                    break;
            }
        }

        AddAnimationToTimeline(animationId, targetTrackId, targetLayerId, dropTime, forceNewLayer);
    }

    public void AddAnimationToTimeline(
        string animationId,
        string? targetTrackId,
        string? targetLayerId,
        float targetTimeSeconds,
        bool forceNewLayer)
    {
        if (_project is null)
            return;

        if (!_library.TryGetAnimation(animationId, out var anim) || anim is null)
            return;

        var track = (!string.IsNullOrWhiteSpace(targetTrackId) ? _project.TryGetCharacterTrack(targetTrackId) : null)
            ?? (!string.IsNullOrWhiteSpace(_activeCharacterTrackId) ? _project.TryGetCharacterTrack(_activeCharacterTrackId) : null)
            ?? _project.CharacterTracks.FirstOrDefault();

        if (track is null)
            return;

        var snappedTime = MathF.Max(0f, MathF.Round(targetTimeSeconds * 20f) / 20f);
        if (snappedTime < 0.08f)
            snappedTime = 0f;

        if (forceNewLayer)
        {
            var nextIndex = track.EffectiveTimelines.Count;
            var layerId = AllocateId($"layer_{track.TrackId}");
            var graphId = AllocateId($"graph_{track.TrackId}_layer");
            var nodeId = AllocateId("n_tl");

            var newGraph = new SceneFlowGraph(graphId);
            newGraph.AddNode(new SceneFlowNode
            {
                NodeId = nodeId,
                AnimationId = anim.Id,
                Label = anim.EffectiveDisplayName,
                Position = new GraphPosition(AnimationGraphController.DefaultOriginX, AnimationGraphController.DefaultOriginY)
            });
            newGraph.SetEntryNode(nodeId);

            var newLayer = new CharacterTimelineLayer
            {
                LayerId = layerId,
                Name = $"{anim.EffectiveDisplayName} (L{nextIndex})",
                GraphId = graphId,
                StartOffsetSeconds = snappedTime
            };

            _history.Execute(new AddCharacterTimelineLayerCommand(_project, track.TrackId, newLayer, newGraph), allowMerge: false);
            SelectActiveGraph(track.TrackId, layerId, selectInInspector: true, inspectLayerInsteadOfCharacter: true);
            GraphNodeFocusRequested?.Invoke(track.TrackId, layerId, nodeId);
            return;
        }

        var layer = (!string.IsNullOrWhiteSpace(targetLayerId) ? _project.TryGetTimelineLayer(track.TrackId, targetLayerId) : null)
            ?? (!string.IsNullOrWhiteSpace(_activeLayerId) ? _project.TryGetTimelineLayer(track.TrackId, _activeLayerId) : null)
            ?? track.EffectiveTimelines.FirstOrDefault();

        if (layer is null)
            return;

        var graph = _project.GetGraphForLayer(track.TrackId, layer.LayerId);
        var newNodeId = AllocateUniqueNodeId(graph, anim.AnimationId);
        var commands = new List<IEditCommand>();

        if (graph.Nodes.Count == 0)
        {
            var newNode = new SceneFlowNode
            {
                NodeId = newNodeId,
                AnimationId = anim.Id,
                Label = anim.EffectiveDisplayName,
                Position = new GraphPosition(AnimationGraphController.DefaultOriginX, AnimationGraphController.DefaultOriginY)
            };
            commands.Add(new AddNodeCommand(graph, newNode));
            commands.Add(new SetEntryNodeCommand(graph, newNodeId));
            if (MathF.Abs(layer.StartOffsetSeconds - snappedTime) > 0.005f)
            {
                commands.Add(new UpdateCharacterTimelineLayerCommand(
                    _project,
                    track.TrackId,
                    layer with { StartOffsetSeconds = snappedTime }));
            }
        }
        else
        {
            var tailNode = FindTailNode(graph);
            var pos = tailNode is not null
                ? new GraphPosition(tailNode.Position.X, tailNode.Position.Y + AnimationGraphController.VerticalNodeStepY)
                : new GraphPosition(
                    AnimationGraphController.DefaultOriginX,
                    AnimationGraphController.DefaultOriginY + (graph.Nodes.Count * AnimationGraphController.VerticalNodeStepY));

            var newNode = new SceneFlowNode
            {
                NodeId = newNodeId,
                AnimationId = anim.Id,
                Label = anim.EffectiveDisplayName,
                Position = pos
            };
            commands.Add(new AddNodeCommand(graph, newNode));

            if (string.IsNullOrWhiteSpace(graph.EntryNodeId))
            {
                commands.Add(new SetEntryNodeCommand(graph, newNodeId));
            }
            else if (tailNode is not null)
            {
                var linkId = AllocateUniqueLinkId(graph);
                commands.Add(new AddLinkCommand(graph, new SceneFlowLink
                {
                    LinkId = linkId,
                    FromNodeId = tailNode.NodeId,
                    ToNodeId = newNodeId
                }));
            }
        }

        _history.Execute(new CompositeCommand($"Add '{anim.EffectiveDisplayName}' to '{track.DisplayName}'", commands), allowMerge: false);
        SelectActiveGraph(track.TrackId, layer.LayerId, selectInInspector: true, inspectLayerInsteadOfCharacter: track.EffectiveTimelines.Count > 1);
        GraphNodeFocusRequested?.Invoke(track.TrackId, layer.LayerId, newNodeId);
    }

    private string AllocateUniqueNodeId(SceneFlowGraph graph, string animShortName)
    {
        var stem = string.IsNullOrWhiteSpace(animShortName) ? "anim" : animShortName.Replace(' ', '_');
        var candidate = $"n_{stem}_{_nextGeneratedId++}";
        while (graph.Nodes.ContainsKey(candidate))
            candidate = $"n_{stem}_{_nextGeneratedId++}";
        return candidate;
    }

    private string AllocateUniqueLinkId(SceneFlowGraph graph)
    {
        var candidate = $"l_tl_{_nextGeneratedId++}";
        while (graph.Links.ContainsKey(candidate))
            candidate = $"l_tl_{_nextGeneratedId++}";
        return candidate;
    }

    private static SceneFlowNode? FindTailNode(SceneFlowGraph graph)
    {
        if (graph.Nodes.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(graph.EntryNodeId) &&
            graph.Nodes.TryGetValue(graph.EntryNodeId, out var current))
        {
            var visited = new HashSet<string>(StringComparer.Ordinal) { current.NodeId };
            while (true)
            {
                var nextLink = graph.Links.Values.FirstOrDefault(l =>
                    string.Equals(l.FromNodeId, current.NodeId, StringComparison.Ordinal) &&
                    graph.Nodes.ContainsKey(l.ToNodeId) &&
                    !visited.Contains(l.ToNodeId));
                if (nextLink is null)
                    break;

                current = graph.Nodes[nextLink.ToNodeId];
                visited.Add(current.NodeId);
            }

            return current;
        }

        return graph.Nodes.Values.OrderByDescending(n => n.Position.X).FirstOrDefault();
    }

    private void OpenRenameDialog(string title, string currentName, Action<string> onRename)
    {
        _renameDialog.Title = title;
        _pendingRenameAction = onRename;
        _renameEdit.Text = currentName;
        _renameDialog.PopupCentered();
        _renameEdit.GrabFocus();
        _renameEdit.SelectAll();
    }

    private void CommitPendingRename()
    {
        var action = _pendingRenameAction;
        _pendingRenameAction = null;
        var trimmed = _renameEdit.Text.Trim();
        if (action is not null && !string.IsNullOrWhiteSpace(trimmed))
            action(trimmed);
    }

    private bool PromptRenameCharacterTrack(string trackId)
    {
        if (_project?.TryGetCharacterTrack(trackId) is not CharacterTrack ct)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_character_title"),
            ct.DisplayName,
            newName =>
            {
                if (_project?.TryGetCharacterTrack(trackId) is CharacterTrack cur &&
                    !string.Equals(cur.DisplayName, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateCharacterTrackCommand(_project, cur with { DisplayName = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameTimelineLayer(string trackId, string layerId)
    {
        if (_project?.TryGetTimelineLayer(trackId, layerId) is not CharacterTimelineLayer layer)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_layer_title"),
            layer.Name,
            newName =>
            {
                if (_project?.TryGetTimelineLayer(trackId, layerId) is CharacterTimelineLayer cur &&
                    !string.Equals(cur.Name, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateCharacterTimelineLayerCommand(_project, trackId, cur with { Name = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameCharacterStateCue(string trackId, string cueId)
    {
        if (_project?.TryGetCharacterStateCue(trackId, cueId) is not CharacterStateCue cue)
            return false;

        OpenRenameDialog(
            "Rename Part / Physics Cue",
            cue.EffectiveLabel,
            newName =>
            {
                if (_project?.TryGetCharacterStateCue(trackId, cueId) is CharacterStateCue cur &&
                    !string.Equals(cur.Label, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateCharacterStateCueCommand(_project, trackId, cur with { Label = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameProp(string propId)
    {
        if (_project?.TryGetProp(propId) is not SceneProp prop)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_prop_title"),
            prop.DisplayName,
            newName =>
            {
                if (_project?.TryGetProp(propId) is SceneProp cur &&
                    !string.Equals(cur.DisplayName, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateScenePropCommand(_project, cur with { DisplayName = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameScenery(string sceneryId)
    {
        if (_project?.TryGetScenery(sceneryId) is not SceneScenery scenery)
            return false;

        OpenRenameDialog(
            "Rename Scenery",
            scenery.DisplayName,
            newName =>
            {
                if (_project?.TryGetScenery(sceneryId) is SceneScenery cur &&
                    !string.Equals(cur.DisplayName, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateSceneSceneryCommand(_project, cur with { DisplayName = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameAudioTrack(string audioTrackId)
    {
        var track = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
        if (track is null)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_audio_track_title"),
            track.Name,
            newName =>
            {
                var cur = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
                if (_project is not null && cur is not null && !string.Equals(cur.Name, newName, StringComparison.Ordinal))
                    _history.Execute(new UpdateAudioTrackCommand(_project, cur with { Name = newName }), allowMerge: false);
            });
        return true;
    }

    private bool PromptRenameSyncGroup(string syncId)
    {
        if (_project?.TryGetSyncGroup(syncId) is not MultiCharacterSyncGroup sync)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_sync_title"),
            sync.Label,
            newName =>
            {
                if (_project?.TryGetSyncGroup(syncId) is MultiCharacterSyncGroup cur &&
                    !string.Equals(cur.Label, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateSyncGroupCommand(_project, cur with { Label = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameCameraShot(string shotId)
    {
        var shot = _project?.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal));
        if (shot is null)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_shot_title"),
            shot.EffectiveLabel,
            newName =>
            {
                var cur = _project?.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal));
                if (_project is not null && cur is not null && !string.Equals(cur.EffectiveLabel, newName, StringComparison.Ordinal))
                    _history.Execute(new UpdateCameraShotCommand(_project, cur with { Label = newName }), allowMerge: false);
            });
        return true;
    }

    private bool PromptRenameAudioClip(string audioTrackId, string clipId)
    {
        var track = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
        var clip = track?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal));
        if (clip is null)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_audio_clip_title"),
            clip.Label,
            newName =>
            {
                var curTrack = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
                var cur = curTrack?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal));
                if (_project is not null && cur is not null && !string.Equals(cur.Label, newName, StringComparison.Ordinal))
                    _history.Execute(new UpdateAudioClipCommand(_project, audioTrackId, cur with { Label = newName }), allowMerge: false);
            });
        return true;
    }

    private void AppendTimelineLayer(string trackId)
    {
        if (_project is null || _project.TryGetCharacterTrack(trackId) is not CharacterTrack track)
            return;

        var nextIndex = track.EffectiveTimelines.Count;
        var layerId = AllocateId($"{trackId}_tl");
        var graphId = AllocateId($"graph_{trackId}_tl");
        var layerName = Loc.Format("timeline.layer_default_name", nextIndex);

        var newGraph = new SceneFlowGraph(graphId);
        if (_library.TryGetAnimation("builtin_starter/emote:wave_hello", out var waveAnim) && waveAnim is not null)
        {
            newGraph.AddNode(new SceneFlowNode
            {
                NodeId = "n_layer_0",
                AnimationId = waveAnim.Id,
                Label = waveAnim.EffectiveDisplayName,
                Position = new GraphPosition(AnimationGraphController.DefaultOriginX, AnimationGraphController.DefaultOriginY)
            });
            newGraph.SetEntryNode("n_layer_0");
        }

        var newLayer = new CharacterTimelineLayer
        {
            LayerId = layerId,
            Name = layerName,
            GraphId = graphId,
            StartOffsetSeconds = MathF.Round(_playbackTime, 2)
        };

        // Newly added timelines always append below the lowest-priority timeline.
        _history.Execute(new AddCharacterTimelineLayerCommand(_project, trackId, newLayer, newGraph), allowMerge: false);
        SelectActiveGraph(trackId, layerId, selectInInspector: true, inspectLayerInsteadOfCharacter: true);
    }

    private void AddCameraShotAtPlayhead(DirectorShotPreset preset) => AddCameraShotAtTime(preset, _playbackTime);

    private void AddCameraShotAtTime(DirectorShotPreset preset, float timeSeconds)
    {
        if (_project is null)
            return;

        var startTime = MathF.Round(MathF.Max(0f, timeSeconds), 2);
        var shotId = AllocateId("shot");
        var duration = preset == DirectorShotPreset.DollyPath ? 4.0f : 2.5f;
        MotionPathSpline? dollyPath = null;
        if (preset == DirectorShotPreset.DollyPath)
        {
            var focus = new SceneVec3(0f, 1.25f, 0f);
            if (!string.IsNullOrWhiteSpace(_activeCharacterTrackId) &&
                _project.TryGetCharacterTrack(_activeCharacterTrackId) is CharacterTrack focusChar)
            {
                focus = focusChar.InitialTransform.Position + new SceneVec3(0f, 1.25f, 0f);
            }

            dollyPath = MotionPathSpline.CreateDefaultCameraDollyPath(
                $"{shotId}_dolly",
                focus,
                startTime,
                duration);
        }

        var shot = new CameraShot
        {
            ShotId = shotId,
            StartTime = startTime,
            DurationSeconds = duration,
            Preset = preset,
            TargetCharacterTrackId = _activeCharacterTrackId,
            TargetBone = CameraShot.GetDefaultTargetBone(preset),
            DollyPath = dollyPath
        };

        _history.Execute(new AddCameraShotCommand(_project, shot), allowMerge: false);
        _selection = new SequencerSelection(SequencerSelectionKind.CameraShot, ItemId: shotId);
        _canvas.SetSelection(_selection);
        _inspector.Bind(_project, _selection);
    }

    private void AddCharacterStateCueAtTime(string trackId, float timeSeconds)
    {
        if (_project?.TryGetCharacterTrack(trackId) is not CharacterTrack ct)
            return;

        var cueId = AllocateId("ccue");
        var cue = new CharacterStateCue
        {
            CueId = cueId,
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            Label = $"Cue {ct.StateCues.Count + 1}"
        };

        _history.Execute(new AddCharacterStateCueCommand(_project, trackId, cue), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterStateCue, TrackId: trackId, ItemId: cueId));
        RebuildHeadersAndRows();
        _canvas.GrabFocus();
    }

    private void AddExpressionCueAtPlayhead()
    {
        var trackId = _activeCharacterTrackId ?? _project?.CharacterTracks.FirstOrDefault()?.TrackId;
        if (!string.IsNullOrWhiteSpace(trackId))
            AddCharacterExpressionCueAtTime(trackId, _playbackTime);
    }

    private void AddCharacterExpressionCueAtTime(string trackId, float timeSeconds)
    {
        if (_project?.TryGetCharacterTrack(trackId) is not CharacterTrack)
            return;

        var cueId = AllocateId("ecue");
        var cue = new CharacterExpressionCue
        {
            CueId = cueId,
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            TransitionSeconds = 0.25f,
            Expression = FacialExpressionPreset.Happy,
            Intensity = 1.0f
        };

        _history.Execute(new AddCharacterExpressionCueCommand(_project, trackId, cue), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterExpressionCue, TrackId: trackId, ItemId: cueId));
        RebuildHeadersAndRows();
        _canvas.GrabFocus();
    }

    private bool PromptRenameCharacterExpressionCue(string trackId, string cueId)
    {
        if (_project?.TryGetCharacterExpressionCue(trackId, cueId) is not CharacterExpressionCue cue)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_expr_cue_title"),
            cue.EffectiveLabel,
            newName =>
            {
                if (_project?.TryGetCharacterExpressionCue(trackId, cueId) is CharacterExpressionCue cur)
                {
                    var trimmed = newName.Trim();
                    _history.Execute(new UpdateCharacterExpressionCueCommand(
                        _project,
                        trackId,
                        cur with { Label = string.IsNullOrWhiteSpace(trimmed) ? null : trimmed }), allowMerge: false);
                }
            });
        return true;
    }

    private void AddRagdollSpanAtPlayhead()
    {
        var trackId = _activeCharacterTrackId ?? _project?.CharacterTracks.FirstOrDefault()?.TrackId;
        if (!string.IsNullOrWhiteSpace(trackId))
            AddCharacterRagdollSpanAtTime(trackId, _playbackTime);
    }

    private void AddCharacterRagdollSpanAtTime(string trackId, float timeSeconds)
    {
        if (_project?.TryGetCharacterTrack(trackId) is not CharacterTrack ct)
            return;

        var spanId = AllocateId("ragdoll");
        var span = new CharacterRagdollSpan
        {
            SpanId = spanId,
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            DurationSeconds = 3.0f,
            Label = $"Ragdoll {ct.RagdollSpans.Count + 1}"
        };

        _history.Execute(new AddCharacterRagdollSpanCommand(_project, trackId, span), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterRagdollSpan, TrackId: trackId, ItemId: spanId));
        RebuildHeadersAndRows();
        _canvas.GrabFocus();
    }

    private bool PromptRenameCharacterRagdollSpan(string trackId, string spanId)
    {
        if (_project?.TryGetCharacterRagdollSpan(trackId, spanId) is not CharacterRagdollSpan span)
            return false;

        OpenRenameDialog(
            "Rename Ragdoll Span",
            span.EffectiveLabel,
            newName =>
            {
                if (_project?.TryGetCharacterRagdollSpan(trackId, spanId) is CharacterRagdollSpan cur &&
                    !string.Equals(cur.Label, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, trackId, cur with { Label = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private void AddEnvironmentCueAtPlayhead() => AddEnvironmentCueAtTime(_playbackTime);

    private void AddEnvironmentCueAtTime(float timeSeconds)
    {
        if (_project is null)
            return;

        var cueId = AllocateId("cue");
        var cue = new EnvironmentCue
        {
            CueId = cueId,
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            TransitionDurationSeconds = 0.4f,
            Preset = _project.EnvironmentTrack.DefaultPreset
        };

        _history.Execute(new AddEnvironmentCueCommand(_project, cue), allowMerge: false);
        _selection = new SequencerSelection(SequencerSelectionKind.EnvironmentCue, ItemId: cueId);
        _canvas.SetSelection(_selection);
        _inspector.Bind(_project, _selection);
    }

    private void AddAudioClipAtPlayhead() => AddAudioClipAtTime(_playbackTime, targetTrackId: null);

    private void AddAudioClipAtTime(float timeSeconds, string? targetTrackId)
    {
        if (_project is null)
            return;

        var targetTrack = targetTrackId is not null
            ? _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, targetTrackId, StringComparison.Ordinal))
            : _project.AudioTracks.FirstOrDefault();
        if (targetTrack is null)
        {
            var newTrack = new AudioTrack
            {
                TrackId = "audio_main",
                Name = "Score & Foley",
                Role = AudioBusRole.Music
            };
            _history.Execute(new AddAudioTrackCommand(_project, newTrack), allowMerge: false);
            targetTrack = newTrack;
        }

        var clipId = AllocateId("aclip");
        var clip = new AudioTrackClip
        {
            ClipId = clipId,
            Label = $"Cue {_nextGeneratedId}",
            AssetPath = "audio/cue_placeholder.ogg",
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            DurationSeconds = 2.0f,
            FadeInSeconds = 0.15f,
            FadeOutSeconds = 0.25f,
            TargetCharacterTrackId = _activeCharacterTrackId
        };

        _history.Execute(new AddAudioClipCommand(_project, targetTrack.TrackId, clip), allowMerge: false);
        _selection = new SequencerSelection(SequencerSelectionKind.AudioClip, TrackId: targetTrack.TrackId, ItemId: clipId);
        _canvas.SetSelection(_selection);
        _inspector.Bind(_project, _selection);
    }

    private void AddSceneProp(ScenePropKind kind)
    {
        if (_project is null)
            return;

        var propId = AllocateId("prop");
        var offsetIdx = _project.Props.Count;
        var pos = new SceneVec3(0.6f + (offsetIdx * 0.9f), 0f, 1.5f);
        var prop = SceneProp.CreatePreset(propId, kind, new SceneTransform(pos, yawDegrees: 180f, scale: 1.0f));

        _history.Execute(new AddScenePropCommand(_project, prop), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: propId));
    }

    public void AddParticleEmitterProp(ParticleVfxPreset preset)
    {
        if (_project is null)
            return;

        var propId = AllocateId("vfx");
        var pos = preset == ParticleVfxPreset.Sparks
            ? new SceneVec3(0f, 0.2f, 0f)
            : new SceneVec3(0f, 0f, 0f);
        var prop = SceneProp.CreateParticleEmitter(propId, preset, new SceneTransform(pos, yawDegrees: 0f, scale: 1.0f));
        _history.Execute(new AddScenePropCommand(_project, prop), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: propId));
    }

    private void AddSyncGroupAtPlayhead() => AddSyncGroupAtTime(_playbackTime);

    private void AddSyncGroupAtTime(float timeSeconds)
    {
        if (_project is null || _project.CharacterTracks.Count < 2)
            return;

        var leaderId = _activeCharacterTrackId ?? _project.CharacterTracks[0].TrackId;
        var follower = _project.CharacterTracks.FirstOrDefault(t => !string.Equals(t.TrackId, leaderId, StringComparison.Ordinal));
        if (follower is null)
            return;

        var syncId = AllocateId("sync");
        var sync = new MultiCharacterSyncGroup
        {
            SyncId = syncId,
            Label = "Hand-Hold Sync",
            AnimationId = "builtin_starter/locomotion:hand_hold_walk",
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            DurationSeconds = 2.0f,
            BlendSeconds = 0.25f,
            LeaderCharacterTrackId = leaderId,
            FollowerCharacterTrackId = follower.TrackId,
            RelativeOffset = new SceneVec3(0.68f, 0f, 0f),
            RelativeYawDegrees = 0f,
            EnableHandContactIk = true
        };

        _history.Execute(new AddSyncGroupCommand(_project, sync), allowMerge: false);
        _selection = new SequencerSelection(SequencerSelectionKind.SyncGroup, ItemId: syncId);
        _canvas.SetSelection(_selection);
        _inspector.Bind(_project, _selection);
    }

    private string AllocateId(string prefix)
    {
        return $"{prefix}_{_nextGeneratedId++}";
    }

    private void AddTransformCueAtTime(SceneTransformCueTargetKind targetKind, string ownerId, float timeSeconds)
    {
        if (_project is null || _isPlaybackLocked)
            return;

        var evalSample = _inspector.EvaluationSampleProvider?.Invoke();
        var liveTransform = targetKind switch
        {
            SceneTransformCueTargetKind.Character => evalSample is not null && evalSample.CharactersByTrackId.TryGetValue(ownerId, out var c)
                ? c.WorldTransform
                : (_project.TryGetCharacterTrack(ownerId)?.InitialTransform ?? SceneTransform.Identity),
            SceneTransformCueTargetKind.Prop => evalSample is not null && evalSample.PropTransformsById.TryGetValue(ownerId, out var p)
                ? p
                : (_project.TryGetProp(ownerId)?.Transform ?? SceneTransform.Identity),
            SceneTransformCueTargetKind.Scenery => evalSample is not null && evalSample.SceneryTransformsById.TryGetValue(ownerId, out var s)
                ? s
                : (_project.TryGetScenery(ownerId)?.Transform ?? SceneTransform.Identity),
            SceneTransformCueTargetKind.Light => evalSample is not null && evalSample.LightsById.TryGetValue(ownerId, out var l)
                ? l.WorldTransform
                : (_project.TryGetLight(ownerId)?.Transform ?? SceneTransform.Identity),
            _ => SceneTransform.Identity
        };

        var cmd = new UpsertTransformCueCommand(
            _project,
            targetKind,
            ownerId,
            TransformCueEvaluator.NormalizeCueTime(timeSeconds),
            position: liveTransform.Position,
            yawDegrees: liveTransform.YawDegrees,
            scale: liveTransform.Scale,
            pitchDegrees: liveTransform.PitchDegrees,
            rollDegrees: liveTransform.RollDegrees);
        _history.Execute(cmd, allowMerge: false);
        if (cmd.ResultingCue is SceneTransformCue created)
        {
            ApplySelection(new SequencerSelection(
                SequencerSelectionKind.TransformCue,
                TrackId: ownerId,
                ItemId: created.CueId,
                TargetKind: targetKind));
        }
    }

    private bool PromptRenameTransformCue(SceneTransformCueTargetKind targetKind, string ownerId, string cueId)
    {
        if (_project?.TryGetTransformCue(targetKind, ownerId, cueId) is not SceneTransformCue cue)
            return false;

        OpenRenameDialog(
            "Rename Transform Cue",
            cue.Label ?? cue.TypeBadge,
            newName =>
            {
                if (_project?.TryGetTransformCue(targetKind, ownerId, cueId) is SceneTransformCue cur)
                {
                    var trimmed = newName.Trim();
                    _history.Execute(new UpdateTransformCueCommand(
                        _project,
                        targetKind,
                        ownerId,
                        cur with { Label = string.IsNullOrWhiteSpace(trimmed) ? null : trimmed }), allowMerge: false);
                }
            });
        return true;
    }

    public void AddMarkerAtPlayhead() => AddTimelineMarkerAtTime(_playbackTime, TimelineMarkerKind.Bookmark);

    public bool JumpToRelativeMarker(bool previous)
    {
        if (_project is null || _project.TimelineMarkers.Count == 0)
            return false;

        var target = previous
            ? TimelineMarkerSnapHelper.FindPreviousMarker(_project.TimelineMarkers, _playbackTime)
            : TimelineMarkerSnapHelper.FindNextMarker(_project.TimelineMarkers, _playbackTime);
        if (target is null)
            return false;

        ApplySelection(new SequencerSelection(SequencerSelectionKind.TimelineMarker, ItemId: target.MarkerId));
        ScrubRequested?.Invoke(target.TimeSeconds);
        return true;
    }

    private void AddTimelineMarkerAtTime(float timeSeconds, TimelineMarkerKind kind)
    {
        if (_project is null || _isPlaybackLocked)
            return;

        var markerId = AllocateId("marker");
        var index = _project.TimelineMarkers.Count + 1;
        var label = kind == TimelineMarkerKind.Beat
            ? Loc.Format("timeline.default_beat_label", index)
            : Loc.Format("timeline.default_marker_label", index);

        var marker = new TimelineMarker
        {
            MarkerId = markerId,
            TimeSeconds = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            Label = label,
            Kind = kind
        };

        _history.Execute(new AddTimelineMarkerCommand(_project, marker), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.TimelineMarker, ItemId: markerId));
        _canvas.QueueRedraw();
    }

    private bool PromptRenameTimelineMarker(string markerId)
    {
        if (_project?.TryGetTimelineMarker(markerId) is not TimelineMarker marker)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_marker_title"),
            marker.EffectiveLabel,
            newName =>
            {
                if (_project?.TryGetTimelineMarker(markerId) is TimelineMarker cur)
                {
                    var trimmed = newName.Trim();
                    if (!string.IsNullOrWhiteSpace(trimmed) && !string.Equals(cur.Label, trimmed, StringComparison.Ordinal))
                        _history.Execute(new UpdateTimelineMarkerCommand(_project, cur with { Label = trimmed }), allowMerge: false);
                }
            });
        return true;
    }

    private void DetectBeatMarkersFromAudioClip(string audioTrackId, string clipId)
    {
        if (_project is null || _isPlaybackLocked)
            return;

        var track = _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
        var clip = track?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal));
        if (clip is null)
            return;

        if (_canvas.WaveformProvider is null || !_canvas.WaveformProvider.TryGetWaveform(clip.AssetPath, out var waveform) || waveform is null)
        {
            StatusReported?.Invoke(Loc.Format("timeline.detect_beats_no_waveform", clip.Label), true);
            return;
        }

        var sourceBeats = AudioWaveformExtractor.DetectBeatTimestamps(waveform, sensitivity: 0.5f, minSpacingSeconds: 0.25f);
        var toAdd = new List<TimelineMarker>();
        var beatIndex = 1;

        foreach (var srcBeat in sourceBeats)
        {
            if (srcBeat < clip.TrimStartSeconds)
                continue;

            var timelineTime = MathF.Round(clip.StartTime + (srcBeat - clip.TrimStartSeconds), 2);
            if (timelineTime > clip.EndTime + 0.01f)
                break;

            // Avoid duplicating an already-existing marker within 0.06s.
            if (_project.TimelineMarkers.Any(m => MathF.Abs(m.TimeSeconds - timelineTime) < 0.06f))
                continue;

            toAdd.Add(new TimelineMarker
            {
                MarkerId = AllocateId("beat"),
                TimeSeconds = timelineTime,
                Label = Loc.Format("timeline.default_beat_label", beatIndex++),
                Kind = TimelineMarkerKind.Beat
            });
        }

        if (toAdd.Count == 0)
        {
            StatusReported?.Invoke(Loc.Format("timeline.detect_beats_none", clip.Label), false);
            return;
        }

        _history.Execute(new AddTimelineMarkersBatchCommand(_project, toAdd), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.TimelineMarker, ItemId: toAdd[0].MarkerId));
        _canvas.QueueRedraw();
        StatusReported?.Invoke(Loc.Format("timeline.detect_beats_added", toAdd.Count, clip.Label), false);
    }

    private void AddPathSplineAtPlayhead()
    {
        if (_project is null || _isPlaybackLocked)
            return;

        if (_selection.Kind == SequencerSelectionKind.SceneProp && _selection.ItemId is string propId)
        {
            AddPathSplineAtTime(PathSplineOwnerKind.Prop, propId, _playbackTime);
            return;
        }

        if (_selection.Kind == SequencerSelectionKind.PathSpline && _selection.TrackId is string pOwnerId)
        {
            var ownerKind = _selection.TargetKind == SceneTransformCueTargetKind.Prop
                ? PathSplineOwnerKind.Prop
                : PathSplineOwnerKind.Character;
            AddPathSplineAtTime(ownerKind, pOwnerId, _playbackTime);
            return;
        }

        if (_selection.Kind == SequencerSelectionKind.CameraShot)
        {
            AddCameraShotAtTime(DirectorShotPreset.DollyPath, _playbackTime);
            return;
        }

        var charTrackId = _activeCharacterTrackId ?? _project.CharacterTracks.FirstOrDefault()?.TrackId;
        if (!string.IsNullOrWhiteSpace(charTrackId))
        {
            AddPathSplineAtTime(PathSplineOwnerKind.Character, charTrackId, _playbackTime);
            return;
        }

        var firstProp = _project.Props.FirstOrDefault();
        if (firstProp is not null)
        {
            AddPathSplineAtTime(PathSplineOwnerKind.Prop, firstProp.PropId, _playbackTime);
            return;
        }

        AddCameraShotAtTime(DirectorShotPreset.DollyPath, _playbackTime);
    }

    private void AddPathSplineAtTime(PathSplineOwnerKind ownerKind, string ownerId, float timeSeconds)
    {
        if (_project is null || _isPlaybackLocked)
            return;

        if (ownerKind == PathSplineOwnerKind.CameraShot)
        {
            AddCameraShotAtTime(DirectorShotPreset.DollyPath, timeSeconds);
            return;
        }

        var evalSample = _inspector.EvaluationSampleProvider?.Invoke();
        SceneTransform originTransform;
        string defaultLabel;
        IReadOnlyList<MotionPathSpline> existing;

        if (ownerKind == PathSplineOwnerKind.Prop)
        {
            if (_project.TryGetProp(ownerId) is not SceneProp prop)
                return;
            existing = prop.PathSplines;
            originTransform = evalSample is not null && evalSample.PropTransformsById.TryGetValue(ownerId, out var pt)
                ? pt
                : prop.Transform;
            defaultLabel = Loc.Format("timeline.default_path_label", existing.Count + 1);
        }
        else
        {
            if (_project.TryGetCharacterTrack(ownerId) is not CharacterTrack ct)
                return;
            existing = ct.PathSplines;
            originTransform = evalSample is not null && evalSample.CharactersByTrackId.TryGetValue(ownerId, out var cs)
                ? cs.WorldTransform
                : ct.InitialTransform;
            defaultLabel = Loc.Format("timeline.default_path_label", existing.Count + 1);
        }

        var pathId = PathSplineEvaluator.AllocatePathId(existing);
        var spline = MotionPathSpline.CreateDefaultActorPath(
            pathId,
            originTransform.Position,
            originTransform.YawDegrees,
            MathF.Round(MathF.Max(0f, timeSeconds), 2),
            durationSeconds: 4.0f,
            label: defaultLabel);

        _history.Execute(new AddPathSplineCommand(_project, ownerKind, ownerId, spline), allowMerge: false);
        ApplySelection(new SequencerSelection(
            SequencerSelectionKind.PathSpline,
            TrackId: ownerId,
            ItemId: pathId,
            TargetKind: ownerKind == PathSplineOwnerKind.Prop
                ? SceneTransformCueTargetKind.Prop
                : SceneTransformCueTargetKind.Character));
        RebuildHeadersAndRows();
        _canvas.GrabFocus();
    }

    private bool PromptRenamePathSpline(PathSplineOwnerKind ownerKind, string ownerId, string pathId)
    {
        if (_project?.TryGetPathSpline(ownerKind, ownerId, pathId) is not MotionPathSpline spline)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_path_title"),
            spline.EffectiveLabel,
            newName =>
            {
                if (_project?.TryGetPathSpline(ownerKind, ownerId, pathId) is MotionPathSpline cur)
                {
                    var trimmed = newName.Trim();
                    if (!string.IsNullOrWhiteSpace(trimmed) && !string.Equals(cur.Label, trimmed, StringComparison.Ordinal))
                        _history.Execute(new UpdatePathSplineCommand(_project, ownerKind, ownerId, cur with { Label = trimmed }), allowMerge: false);
                }
            });
        return true;
    }

    private void AddSceneLight(SceneLightKind kind)
    {
        if (_project is null || _isPlaybackLocked)
            return;

        var lightId = SceneLightEvaluator.AllocateLightId(_project.Lights);
        var idx = _project.Lights.Count;
        var offsetX = (idx % 2 == 0 ? 1.8f : -1.8f) + ((idx / 2) * 0.6f);
        var pos = new SceneVec3(offsetX, kind == SceneLightKind.Point ? 2.1f : 2.8f, 1.8f);
        var label = kind switch
        {
            SceneLightKind.Spot => Loc.Format("timeline.default_spot_light", idx + 1),
            SceneLightKind.Area => Loc.Format("timeline.default_area_light", idx + 1),
            _ => Loc.Format("timeline.default_point_light", idx + 1)
        };
        var light = SceneLight.CreatePreset(lightId, kind, pos, label);

        _history.Execute(new AddSceneLightCommand(_project, light), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: lightId));
        RebuildHeadersAndRows();
        _canvas.GrabFocus();
    }

    private void AddSceneLightCueAtTime(string lightId, float timeSeconds)
    {
        if (_project is null || _isPlaybackLocked || _project.TryGetLight(lightId) is not SceneLight light)
            return;

        var eval = SceneLightEvaluator.EvaluateAtTime(light, timeSeconds);
        var cueId = SceneLightEvaluator.AllocateCueId(light.Cues);
        var cue = new SceneLightCue
        {
            CueId = cueId,
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            TransitionSeconds = 0.35f,
            Color = eval.Color,
            Energy = eval.Energy
        };

        _history.Execute(new AddSceneLightCueCommand(_project, lightId, cue), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneLightCue, TrackId: lightId, ItemId: cueId));
        RebuildHeadersAndRows();
        _canvas.GrabFocus();
    }

    private bool PromptRenameLight(string lightId)
    {
        if (_project?.TryGetLight(lightId) is not SceneLight light)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_light_title"),
            light.DisplayName,
            newName =>
            {
                if (_project?.TryGetLight(lightId) is SceneLight cur &&
                    !string.Equals(cur.DisplayName, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateSceneLightCommand(_project, cur with { DisplayName = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameLightCue(string lightId, string cueId)
    {
        if (_project?.TryGetLightCue(lightId, cueId) is not SceneLightCue cue)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_light_cue_title"),
            cue.EffectiveLabel,
            newName =>
            {
                if (_project?.TryGetLightCue(lightId, cueId) is SceneLightCue cur)
                {
                    var trimmed = newName.Trim();
                    _history.Execute(new UpdateSceneLightCueCommand(
                        _project,
                        lightId,
                        cur with { Label = string.IsNullOrWhiteSpace(trimmed) ? null : trimmed }), allowMerge: false);
                }
            });
        return true;
    }
}
