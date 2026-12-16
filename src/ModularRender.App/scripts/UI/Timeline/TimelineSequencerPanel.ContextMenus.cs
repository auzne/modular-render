using System;
using System.Globalization;
using System.Linq;
using Godot;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class TimelineSequencerPanel
{
    // --- Context Menus (Track Headers & Canvas Lanes) ---

    private void BeginContextMenu(out int nextId)
    {
        _contextMenu.Clear();
        _contextActions.Clear();
        nextId = 1;
    }

    private void AddContextItem(ref int nextId, string label, Action action, bool disabled = false)
    {
        var id = nextId++;
        _contextMenu.AddItem(label, id);
        if (disabled)
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(id), true);
        _contextActions[id] = action;
    }

    private void PopupContextMenuAtCursor()
    {
        if (_contextMenu.ItemCount == 0)
            return;

        WorkspaceContextMenuHelper.ShowAtCursor(_contextMenu, this);
    }

    private void ShowCharacterHeaderContextMenu(string trackId)
    {
        if (_project is null || _project.TryGetCharacterTrack(trackId) is not CharacterTrack ct)
            return;

        BeginContextMenu(out var id);
        AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameCharacterTrack(trackId));
        AddContextItem(ref id, Loc.T("context_menu.add_layer"), () => AppendTimelineLayer(trackId));
        AddContextItem(ref id, Loc.T("context_menu.add_expr_cue_playhead"), () => AddCharacterExpressionCueAtTime(trackId, _playbackTime));
        AddContextItem(ref id, Loc.T("context_menu.add_path_playhead"), () => AddPathSplineAtTime(PathSplineOwnerKind.Character, trackId, _playbackTime));
        AddContextItem(ref id, "Add Ragdoll Span at Playhead", () => AddCharacterRagdollSpanAtTime(trackId, _playbackTime));
        AddContextItem(ref id, Loc.T("context_menu.toggle_visibility"), () =>
        {
            if (_project.TryGetCharacterTrack(trackId) is CharacterTrack cur)
                _history.Execute(new UpdateCharacterTrackCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
        });
        _contextMenu.AddSeparator();
        AddContextItem(
            ref id,
            Loc.T("context_menu.remove_character"),
            () => _history.Execute(new RemoveCharacterTrackCommand(_project, trackId), allowMerge: false),
            disabled: _project.CharacterTracks.Count <= 1);
        PopupContextMenuAtCursor();
    }

    private void ShowLayerHeaderContextMenu(string trackId, string layerId, int layerIdx, int layerCount)
    {
        if (_project is null || _project.TryGetTimelineLayer(trackId, layerId) is not CharacterTimelineLayer layer)
            return;

        BeginContextMenu(out var id);
        AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameTimelineLayer(trackId, layerId));
        AddContextItem(ref id, Loc.T("context_menu.focus_node"),
            () => SelectActiveGraph(trackId, layerId, selectInInspector: true, inspectLayerInsteadOfCharacter: true));
        AddContextItem(ref id, Loc.T("context_menu.add_layer"), () => AppendTimelineLayer(trackId));
        _contextMenu.AddSeparator();
        AddContextItem(
            ref id,
            Loc.T("context_menu.move_layer_up"),
            () => _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, trackId, layerIdx, layerIdx - 1), allowMerge: false),
            disabled: layerIdx <= 0);
        AddContextItem(
            ref id,
            Loc.T("context_menu.move_layer_down"),
            () => _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, trackId, layerIdx, layerIdx + 1), allowMerge: false),
            disabled: layerIdx >= layerCount - 1);
        AddContextItem(ref id, Loc.T("context_menu.toggle_mute"), () =>
        {
            if (_project.TryGetTimelineLayer(trackId, layerId) is CharacterTimelineLayer cur)
                _history.Execute(new UpdateCharacterTimelineLayerCommand(_project, trackId, cur with { Muted = !cur.Muted }), allowMerge: false);
        });
        _contextMenu.AddSeparator();
        AddContextItem(
            ref id,
            Loc.T("context_menu.remove_layer"),
            () => _history.Execute(new RemoveCharacterTimelineLayerCommand(_project, trackId, layerId), allowMerge: false),
            disabled: layerCount <= 1);
        PopupContextMenuAtCursor();
    }

    private void ShowPropContextMenu(string propId)
    {
        if (_project is null || _project.TryGetProp(propId) is null)
            return;

        BeginContextMenu(out var id);
        AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameProp(propId));
        AddContextItem(ref id, Loc.T("context_menu.add_path_playhead"), () => AddPathSplineAtTime(PathSplineOwnerKind.Prop, propId, _playbackTime));
        AddContextItem(ref id, Loc.T("context_menu.toggle_visibility"), () =>
        {
            if (_project.TryGetProp(propId) is SceneProp cur)
                _history.Execute(new UpdateScenePropCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
        });
        _contextMenu.AddSeparator();
        AddContextItem(ref id, Loc.T("context_menu.remove_prop"), () =>
        {
            _history.Execute(new RemoveScenePropCommand(_project, propId), allowMerge: false);
            ApplySelection(default);
        });
        PopupContextMenuAtCursor();
    }

    private void ShowSceneryContextMenu(string sceneryId)
    {
        if (_project is null || _project.TryGetScenery(sceneryId) is null)
            return;

        BeginContextMenu(out var id);
        AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameScenery(sceneryId));
        AddContextItem(ref id, Loc.T("context_menu.toggle_visibility"), () =>
        {
            if (_project.TryGetScenery(sceneryId) is SceneScenery cur)
                _history.Execute(new UpdateSceneSceneryCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
        });
        _contextMenu.AddSeparator();
        AddContextItem(ref id, "Remove Scenery  [Del]", () =>
        {
            _history.Execute(new RemoveSceneSceneryCommand(_project, sceneryId), allowMerge: false);
            ApplySelection(default);
        });
        PopupContextMenuAtCursor();
    }

    private void ShowLightContextMenu(string lightId)
    {
        if (_project is null || _project.TryGetLight(lightId) is not SceneLight light)
            return;

        BeginContextMenu(out var id);
        AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameLight(lightId));
        AddContextItem(ref id, Loc.T("context_menu.add_light_cue_playhead"), () => AddSceneLightCueAtTime(lightId, _playbackTime));
        AddContextItem(ref id, light.Enabled ? Loc.T("context_menu.disable_light") : Loc.T("context_menu.enable_light"), () =>
        {
            if (_project.TryGetLight(lightId) is SceneLight cur)
                _history.Execute(new UpdateSceneLightCommand(_project, cur with { Enabled = !cur.Enabled }), allowMerge: false);
        });
        _contextMenu.AddSeparator();
        AddContextItem(ref id, Loc.T("context_menu.remove_light"), () =>
        {
            _history.Execute(new RemoveSceneLightCommand(_project, lightId), allowMerge: false);
            ApplySelection(default);
        });
        PopupContextMenuAtCursor();
    }

    private void ShowAudioTrackHeaderContextMenu(string audioTrackId)
    {
        var track = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
        if (_project is null || track is null)
            return;

        BeginContextMenu(out var id);
        AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameAudioTrack(audioTrackId));
        AddContextItem(ref id, Loc.T("context_menu.add_audio_here"), () => AddAudioClipAtTime(_playbackTime, audioTrackId));
        AddContextItem(ref id, Loc.T("context_menu.toggle_mute"), () =>
        {
            var cur = _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
            if (cur is not null)
                _history.Execute(new UpdateAudioTrackCommand(_project, cur with { Muted = !cur.Muted }), allowMerge: false);
        });
        _contextMenu.AddSeparator();
        AddContextItem(ref id, Loc.T("context_menu.remove_audio_track"), () =>
        {
            _history.Execute(new RemoveAudioTrackCommand(_project, audioTrackId), allowMerge: false);
            ApplySelection(default);
        });
        PopupContextMenuAtCursor();
    }

    private void ShowCanvasContextMenu(SequencerRowDescriptor? row, float clickedTime)
    {
        if (_project is null || _isPlaybackLocked)
            return;

        _contextClickTime = MathF.Max(0f, clickedTime);
        var roundedTime = MathF.Round(_contextClickTime, 2);
        BeginContextMenu(out var id);

        if (row is null)
        {
            var hitMarker = _canvas.TryHitTimelineMarker(_contextClickTime * _pixelsPerSecond);
            if (hitMarker is not null)
            {
                AddContextItem(ref id, Loc.T("context_menu.jump_to_marker"), () => ScrubRequested?.Invoke(hitMarker.TimeSeconds));
                AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameTimelineMarker(hitMarker.MarkerId));
                AddContextItem(ref id, Loc.T("context_menu.delete_marker"),
                    () => _history.Execute(new RemoveTimelineMarkerCommand(_project, hitMarker.MarkerId), allowMerge: false));
                _contextMenu.AddSeparator();
            }

            AddContextItem(ref id, Loc.Format("context_menu.add_marker_here", roundedTime.ToString("0.00", CultureInfo.InvariantCulture)),
                () => AddTimelineMarkerAtTime(_contextClickTime, TimelineMarkerKind.Bookmark));
            AddContextItem(ref id, Loc.Format("context_menu.add_beat_marker_here", roundedTime.ToString("0.00", CultureInfo.InvariantCulture)),
                () => AddTimelineMarkerAtTime(_contextClickTime, TimelineMarkerKind.Beat));
            _contextMenu.AddSeparator();
            AddContextItem(ref id, Loc.Format("context_menu.jump_playhead", roundedTime.ToString("0.00", CultureInfo.InvariantCulture)),
                () => ScrubRequested?.Invoke(_contextClickTime));
            PopupContextMenuAtCursor();
            return;
        }

        switch (row.Kind)
        {
            case SequencerRowKind.Character or SequencerRowKind.CharacterLayer when row.CompiledCharacter is CompiledCharacterTrack cct && row.CompiledLayer is CompiledCharacterTimelineLayer singleLayer:
            {
                var trackId = cct.Track.TrackId;
                var layer = singleLayer.Layer;
                var localTime = _contextClickTime - layer.StartOffsetSeconds;
                var hitSeg = singleLayer.CompiledGraphTrack.Segments.LastOrDefault(
                    s => localTime >= s.StartTime && localTime <= s.EndTime);

                if (hitSeg is not null && !hitSeg.IsBridgeSegment)
                {
                    var capturedNode = hitSeg.SourceNodeId;
                    AddContextItem(ref id, Loc.T("context_menu.focus_node"), () =>
                    {
                        SelectActiveGraph(trackId, layer.LayerId, selectInInspector: true, inspectLayerInsteadOfCharacter: cct.Layers.Count > 1);
                        GraphNodeFocusRequested?.Invoke(trackId, layer.LayerId, capturedNode);
                    });
                }

                _contextTargetTrackId = trackId;
                _contextTargetLayerId = layer.LayerId;
                if (_menuAnimationIds.Count > 0)
                {
                    _contextMenu.AddSubmenuNodeItem("Add Animation to Track", _addAnimSubmenu);
                    _contextMenu.AddSubmenuNodeItem(
                        $"Add Animation on New Layer ({roundedTime.ToString("0.00", CultureInfo.InvariantCulture)}s)",
                        _addAnimLayerSubmenu);
                    _contextMenu.AddSeparator();
                }

                AddContextItem(ref id, Loc.T("context_menu.add_layer"), () => AppendTimelineLayer(trackId));
                AddContextItem(ref id, Loc.T("context_menu.add_expr_cue_here"), () => AddCharacterExpressionCueAtTime(trackId, _contextClickTime));
                AddContextItem(ref id, Loc.T("context_menu.add_path_here"), () => AddPathSplineAtTime(PathSplineOwnerKind.Character, trackId, _contextClickTime));
                AddContextItem(ref id, "Add Part / Physics Cue Here", () => AddCharacterStateCueAtTime(trackId, _contextClickTime));
                AddContextItem(ref id, "Add Ragdoll Span Here", () => AddCharacterRagdollSpanAtTime(trackId, _contextClickTime));

                if (cct.Layers.Count > 1)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameTimelineLayer(trackId, layer.LayerId));
                    var layerIdx = singleLayer.PriorityIndex;
                    _contextMenu.AddSeparator();
                    AddContextItem(ref id, Loc.T("context_menu.move_layer_up"),
                        () => _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, trackId, layerIdx, layerIdx - 1), allowMerge: false),
                        disabled: layerIdx <= 0);
                    AddContextItem(ref id, Loc.T("context_menu.move_layer_down"),
                        () => _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, trackId, layerIdx, layerIdx + 1), allowMerge: false),
                        disabled: layerIdx >= cct.Layers.Count - 1);
                    AddContextItem(ref id, Loc.T("context_menu.toggle_mute"), () =>
                    {
                        if (_project.TryGetTimelineLayer(trackId, layer.LayerId) is CharacterTimelineLayer cur)
                            _history.Execute(new UpdateCharacterTimelineLayerCommand(_project, trackId, cur with { Muted = !cur.Muted }), allowMerge: false);
                    });
                    AddContextItem(ref id, Loc.T("context_menu.remove_layer"),
                        () => _history.Execute(new RemoveCharacterTimelineLayerCommand(_project, trackId, layer.LayerId), allowMerge: false));
                }
                else
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameCharacterTrack(trackId));
                    AddContextItem(ref id, Loc.T("context_menu.toggle_visibility"), () =>
                    {
                        if (_project.TryGetCharacterTrack(trackId) is CharacterTrack cur)
                            _history.Execute(new UpdateCharacterTrackCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
                    });
                    AddContextItem(
                        ref id,
                        Loc.T("context_menu.remove_character"),
                        () => _history.Execute(new RemoveCharacterTrackCommand(_project, trackId), allowMerge: false),
                        disabled: _project.CharacterTracks.Count <= 1);
                }

                break;
            }

            case SequencerRowKind.CharacterGroupHeader when row.CompiledCharacter is CompiledCharacterTrack groupCct:
            {
                var trackId = groupCct.Track.TrackId;
                _contextTargetTrackId = trackId;
                _contextTargetLayerId = null;
                if (_menuAnimationIds.Count > 0)
                {
                    _contextMenu.AddSubmenuNodeItem(
                        $"Add Animation on New Layer ({roundedTime.ToString("0.00", CultureInfo.InvariantCulture)}s)",
                        _addAnimLayerSubmenu);
                    _contextMenu.AddSeparator();
                }
                AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameCharacterTrack(trackId));
                AddContextItem(ref id, Loc.T("context_menu.add_layer"), () => AppendTimelineLayer(trackId));
                AddContextItem(ref id, Loc.T("context_menu.add_expr_cue_here"), () => AddCharacterExpressionCueAtTime(trackId, _contextClickTime));
                AddContextItem(ref id, Loc.T("context_menu.add_path_here"), () => AddPathSplineAtTime(PathSplineOwnerKind.Character, trackId, _contextClickTime));
                AddContextItem(ref id, "Add Part / Physics Cue Here", () => AddCharacterStateCueAtTime(trackId, _contextClickTime));
                AddContextItem(ref id, "Add Ragdoll Span Here", () => AddCharacterRagdollSpanAtTime(trackId, _contextClickTime));
                AddContextItem(ref id, Loc.T("context_menu.toggle_visibility"), () =>
                {
                    if (_project.TryGetCharacterTrack(trackId) is CharacterTrack cur)
                        _history.Execute(new UpdateCharacterTrackCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
                });
                AddContextItem(
                    ref id,
                    Loc.T("context_menu.remove_character"),
                    () => _history.Execute(new RemoveCharacterTrackCommand(_project, trackId), allowMerge: false),
                    disabled: _project.CharacterTracks.Count <= 1);
                break;
            }

            case SequencerRowKind.CharacterExpressions when row.CompiledCharacter is CompiledCharacterTrack exprCct:
            {
                var trackId = exprCct.Track.TrackId;
                var hitCue = exprCct.Track.ExpressionCues.LastOrDefault(c => MathF.Abs((_contextClickTime - c.StartTime) * _pixelsPerSecond) <= 44f);
                if (hitCue is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameCharacterExpressionCue(trackId, hitCue.CueId));
                    AddContextItem(ref id, Loc.T("context_menu.delete_expr_cue"), () =>
                    {
                        _history.Execute(new RemoveCharacterExpressionCueCommand(_project, trackId, hitCue.CueId), allowMerge: false);
                    });
                    _contextMenu.AddSeparator();
                }

                AddContextItem(ref id, Loc.T("context_menu.add_expr_cue_here"), () => AddCharacterExpressionCueAtTime(trackId, _contextClickTime));
                break;
            }

            case SequencerRowKind.CharacterCues when row.CompiledCharacter is CompiledCharacterTrack cuesCct:
            {
                var trackId = cuesCct.Track.TrackId;
                var hitCue = cuesCct.Track.StateCues.LastOrDefault(c => MathF.Abs((_contextClickTime - c.StartTime) * _pixelsPerSecond) <= 44f);
                if (hitCue is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameCharacterStateCue(trackId, hitCue.CueId));
                    AddContextItem(ref id, "Delete Part / Physics Cue  [Del]", () =>
                    {
                        _history.Execute(new RemoveCharacterStateCueCommand(_project, trackId, hitCue.CueId), allowMerge: false);
                    });
                    _contextMenu.AddSeparator();
                }

                AddContextItem(ref id, "Add Part / Physics Cue Here", () => AddCharacterStateCueAtTime(trackId, _contextClickTime));
                break;
            }

            case SequencerRowKind.CharacterRagdoll when row.CompiledCharacter is CompiledCharacterTrack ragCct:
            {
                var trackId = ragCct.Track.TrackId;
                var totalDur = _compiledTimeline?.TotalDuration ?? 0f;
                var hitSpan = ragCct.Track.RagdollSpans.LastOrDefault(
                    s => _contextClickTime >= s.StartTime && _contextClickTime <= s.GetEffectiveEndTime(totalDur));
                if (hitSpan is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameCharacterRagdollSpan(trackId, hitSpan.SpanId));
                    AddContextItem(ref id, hitSpan.Enabled ? "Disable Ragdoll Span" : "Enable Ragdoll Span", () =>
                    {
                        if (_project.TryGetCharacterRagdollSpan(trackId, hitSpan.SpanId) is CharacterRagdollSpan cur)
                            _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, trackId, cur with { Enabled = !cur.Enabled }), allowMerge: false);
                    });
                    AddContextItem(ref id, "Re-Bake Ragdoll Cache", () => RebakeRagdollRequested?.Invoke(trackId));
                    AddContextItem(ref id, "Delete Ragdoll Span  [Del]", () =>
                    {
                        _history.Execute(new RemoveCharacterRagdollSpanCommand(_project, trackId, hitSpan.SpanId), allowMerge: false);
                    });
                    _contextMenu.AddSeparator();
                }

                AddContextItem(ref id, "Add Ragdoll Span Here", () => AddCharacterRagdollSpanAtTime(trackId, _contextClickTime));
                break;
            }

            case SequencerRowKind.TransformCues:
            {
                var ownerId = row.TrackId;
                var kind = row.TransformTargetKind;
                var cues = _project.GetTransformCues(kind, ownerId);
                var hitCue = cues.LastOrDefault(c => MathF.Abs((_contextClickTime - c.StartTime) * _pixelsPerSecond) <= 44f);
                if (hitCue is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameTransformCue(kind, ownerId, hitCue.CueId));
                    AddContextItem(ref id, "Jump Playhead to Cue", () => ScrubRequested?.Invoke(hitCue.StartTime));
                    AddContextItem(ref id, "Delete Transform Cue  [Del]", () =>
                    {
                        _history.Execute(new RemoveTransformCueCommand(_project, kind, ownerId, hitCue.CueId), allowMerge: false);
                    });
                    _contextMenu.AddSeparator();
                }

                AddContextItem(ref id, "Add Transform Cue Here", () => AddTransformCueAtTime(kind, ownerId, _contextClickTime));
                break;
            }

            case SequencerRowKind.PathSplines:
            {
                var ownerId = row.TrackId;
                var ownerKind = row.TransformTargetKind == SceneTransformCueTargetKind.Prop
                    ? PathSplineOwnerKind.Prop
                    : PathSplineOwnerKind.Character;
                var splines = _project.GetPathSplines(ownerKind, ownerId);
                var hitPath = splines.LastOrDefault(s => _contextClickTime >= s.StartTime && _contextClickTime <= s.EndTime);
                if (hitPath is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenamePathSpline(ownerKind, ownerId, hitPath.PathId));
                    AddContextItem(
                        ref id,
                        hitPath.Enabled ? Loc.T("context_menu.disable_path") : Loc.T("context_menu.enable_path"),
                        () =>
                        {
                            if (_project.TryGetPathSpline(ownerKind, ownerId, hitPath.PathId) is MotionPathSpline cur)
                                _history.Execute(new UpdatePathSplineCommand(_project, ownerKind, ownerId, cur with { Enabled = !cur.Enabled }), allowMerge: false);
                        });
                    AddContextItem(ref id, Loc.T("context_menu.delete_path"), () =>
                    {
                        _history.Execute(new RemovePathSplineCommand(_project, ownerKind, ownerId, hitPath.PathId), allowMerge: false);
                    });
                    _contextMenu.AddSeparator();
                }

                AddContextItem(ref id, Loc.T("context_menu.add_path_here"), () => AddPathSplineAtTime(ownerKind, ownerId, _contextClickTime));
                break;
            }

            case SequencerRowKind.Camera:
            {
                var hitShot = _project.CameraTrack.Shots.LastOrDefault(s => _contextClickTime >= s.StartTime && _contextClickTime <= s.EndTime);
                if (hitShot is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameCameraShot(hitShot.ShotId));
                    AddContextItem(ref id, Loc.T("context_menu.duplicate_shot"), () =>
                    {
                        var dupId = AllocateId("shot");
                        var dup = hitShot with { ShotId = dupId, StartTime = MathF.Round(hitShot.EndTime, 2) };
                        _history.Execute(new AddCameraShotCommand(_project, dup), allowMerge: false);
                    });
                    AddContextItem(ref id, Loc.T("context_menu.delete_shot"), () =>
                    {
                        _history.Execute(new RemoveCameraShotCommand(_project, hitShot.ShotId), allowMerge: false);
                    });
                }
                else
                {
                    _contextMenu.AddSubmenuNodeItem(Loc.T("context_menu.add_shot_here"), _addShotSubmenu);
                    AddContextItem(ref id, Loc.T("context_menu.toggle_camera_track"), () =>
                    {
                        var next = !_project.CameraTrack.Enabled;
                        _history.Execute(new SetCameraTrackEnabledCommand(_project, next), allowMerge: false);
                        CameraFollowChanged?.Invoke(next);
                    });
                }

                break;
            }

            case SequencerRowKind.Environment:
            {
                var hitCue = _project.EnvironmentTrack.Cues.LastOrDefault(
                    c => _contextClickTime >= c.StartTime && _contextClickTime <= c.StartTime + MathF.Max(0.25f, c.TransitionDurationSeconds));
                if (hitCue is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.delete_cue"),
                        () => _history.Execute(new RemoveEnvironmentCueCommand(_project, hitCue.CueId), allowMerge: false));
                }
                else
                {
                    AddContextItem(ref id, Loc.T("context_menu.add_cue_here"),
                        () => AddEnvironmentCueAtTime(_contextClickTime));
                }

                break;
            }

            case SequencerRowKind.Audio when row.AudioTrack is AudioTrack audTrack:
            {
                var hitClip = audTrack.Clips.LastOrDefault(c => _contextClickTime >= c.StartTime && _contextClickTime <= c.EndTime);
                if (hitClip is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameAudioClip(audTrack.TrackId, hitClip.ClipId));
                    AddContextItem(ref id, Loc.T("context_menu.detect_beats"),
                        () => DetectBeatMarkersFromAudioClip(audTrack.TrackId, hitClip.ClipId));
                    AddContextItem(ref id, Loc.T("context_menu.duplicate_audio"), () =>
                    {
                        var dupId = AllocateId("aclip");
                        var dup = hitClip with { ClipId = dupId, StartTime = MathF.Round(hitClip.EndTime, 2) };
                        _history.Execute(new AddAudioClipCommand(_project, audTrack.TrackId, dup), allowMerge: false);
                    });
                    AddContextItem(ref id, Loc.T("context_menu.delete_audio"),
                        () => _history.Execute(new RemoveAudioClipCommand(_project, audTrack.TrackId, hitClip.ClipId), allowMerge: false));
                }
                else
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameAudioTrack(audTrack.TrackId));
                    AddContextItem(ref id, Loc.T("context_menu.add_audio_here"),
                        () => AddAudioClipAtTime(_contextClickTime, audTrack.TrackId));
                    AddContextItem(ref id, Loc.T("context_menu.remove_audio_track"),
                        () => _history.Execute(new RemoveAudioTrackCommand(_project, audTrack.TrackId), allowMerge: false));
                }

                break;
            }

            case SequencerRowKind.SyncGroup:
            {
                var hitSync = _project.SyncGroups.LastOrDefault(s => _contextClickTime >= s.StartTime && _contextClickTime <= s.EndTime);
                if (hitSync is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameSyncGroup(hitSync.SyncId));
                    AddContextItem(ref id, Loc.T("context_menu.duplicate_sync"), () =>
                    {
                        var dupId = AllocateId("sync");
                        var dup = hitSync with { SyncId = dupId, StartTime = MathF.Round(hitSync.EndTime, 2) };
                        _history.Execute(new AddSyncGroupCommand(_project, dup), allowMerge: false);
                    });
                    AddContextItem(ref id, Loc.T("context_menu.delete_sync"),
                        () => _history.Execute(new RemoveSyncGroupCommand(_project, hitSync.SyncId), allowMerge: false));
                }
                else
                {
                    AddContextItem(
                        ref id,
                        Loc.T("context_menu.add_sync_here"),
                        () => AddSyncGroupAtTime(_contextClickTime),
                        disabled: _project.CharacterTracks.Count < 2);
                }

                break;
            }

            case SequencerRowKind.SceneProp when row.SceneProp is SceneProp prop:
            {
                AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameProp(prop.PropId));
                AddContextItem(ref id, Loc.T("context_menu.toggle_visibility"), () =>
                {
                    if (_project.TryGetProp(prop.PropId) is SceneProp cur)
                        _history.Execute(new UpdateScenePropCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
                });
                AddContextItem(ref id, Loc.T("context_menu.remove_prop"),
                    () => _history.Execute(new RemoveScenePropCommand(_project, prop.PropId), allowMerge: false));
                break;
            }

            case SequencerRowKind.SceneScenery when row.SceneScenery is SceneScenery scenery:
            {
                AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameScenery(scenery.SceneryId));
                AddContextItem(ref id, Loc.T("context_menu.toggle_visibility"), () =>
                {
                    if (_project.TryGetScenery(scenery.SceneryId) is SceneScenery cur)
                        _history.Execute(new UpdateSceneSceneryCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
                });
                AddContextItem(ref id, "Remove Scenery  [Del]",
                    () => _history.Execute(new RemoveSceneSceneryCommand(_project, scenery.SceneryId), allowMerge: false));
                break;
            }

            case SequencerRowKind.SceneLight when row.SceneLight is SceneLight light:
            {
                var hitCue = light.Cues.LastOrDefault(c => MathF.Abs((_contextClickTime - c.StartTime) * _pixelsPerSecond) <= 44f);
                if (hitCue is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameLightCue(light.LightId, hitCue.CueId));
                    AddContextItem(ref id, Loc.T("context_menu.delete_light_cue"),
                        () => _history.Execute(new RemoveSceneLightCueCommand(_project, light.LightId, hitCue.CueId), allowMerge: false));
                    _contextMenu.AddSeparator();
                }

                AddContextItem(ref id, Loc.T("context_menu.add_light_cue_here"), () => AddSceneLightCueAtTime(light.LightId, _contextClickTime));
                AddContextItem(ref id, Loc.T("context_menu.rename"), () => PromptRenameLight(light.LightId));
                AddContextItem(ref id, light.Enabled ? Loc.T("context_menu.disable_light") : Loc.T("context_menu.enable_light"), () =>
                {
                    if (_project.TryGetLight(light.LightId) is SceneLight cur)
                        _history.Execute(new UpdateSceneLightCommand(_project, cur with { Enabled = !cur.Enabled }), allowMerge: false);
                });
                AddContextItem(ref id, Loc.T("context_menu.remove_light"),
                    () => _history.Execute(new RemoveSceneLightCommand(_project, light.LightId), allowMerge: false));
                break;
            }
        }

        _contextMenu.AddSeparator();
        AddContextItem(
            ref id,
            Loc.Format("context_menu.jump_playhead", roundedTime.ToString("0.00", CultureInfo.InvariantCulture)),
            () => ScrubRequested?.Invoke(_contextClickTime));

        PopupContextMenuAtCursor();
    }
}
