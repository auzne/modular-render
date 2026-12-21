using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using ModularRender.Core.Animations;
using ModularRender.Core.Audio;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

public sealed partial class TimelineSequencerPanel
{
    /// <summary>
    /// Custom-drawn time-proportional multi-track lane canvas with interactive ruler scrubbing,
    /// segment selection, and direct drag/resize manipulation backed by <see cref="CommandHistory"/>.
    /// </summary>
    private sealed partial class SequencerCanvas : Control
    {
        private readonly CoreAnimationLibrary _library;
        private readonly CommandHistory _history;

        private SceneProject? _project;
        private CompiledTimeline? _compiled;
        private IReadOnlyList<SequencerRowDescriptor> _rows = [];
        private string? _activeCharTrackId;
        private string? _activeLayerId;
        private SequencerSelection _selection;
        private float _pixelsPerSecond = 115f;
        private float _playheadTime;

        private DragOperation _dragOp;
        private IReadOnlyList<(string LayerId, float InitialOffset)>? _dragGroupInitialOffsets;
        private bool _dragHasMoved;
        private float _pendingClickScrubTime = -1f;
        private bool _hasAnimDropPreview;
        private int _dropPreviewRowIdx = -1;
        private float _dropPreviewTime;
        private string _dropPreviewLabel = string.Empty;
        private float? _activeSnapGuideTime;

        public SequencerCanvas(CoreAnimationLibrary library, CommandHistory history)
        {
            _library = library;
            _history = history;
            MouseFilter = MouseFilterEnum.Stop;
            FocusMode = FocusModeEnum.Click;
            ClipContents = true;
        }

        public event Action<float>? ScrubRequested;
        public event Action<SequencerSelection>? SelectionRequested;
        public event Action<string, string, string>? GraphNodeFocusRequested;
        public event Action<SequencerRowDescriptor?, float>? ContextMenuRequested;
        public event Action<string, SequencerRowDescriptor?, float>? AnimationDropped;
        public event Action<int, bool>? ScrollWheelRequested;
        public event Action<bool, float, float>? ZoomWheelRequested;

        public bool InvertScrollAxes { get; set; }
        public bool SnapToMarkers { get; set; } = true;
        public Func<IReadOnlyList<ContactImpactEvent>>? ContactImpactProvider { get; set; }
        public AudioWaveformProvider? WaveformProvider { get; set; }

        public TimelineMarker? TryHitTimelineMarker(float mouseX)
        {
            if (_project is null || _project.TimelineMarkers.Count == 0)
                return null;

            for (var i = _project.TimelineMarkers.Count - 1; i >= 0; i--)
            {
                var marker = _project.TimelineMarkers[i];
                var mx = marker.TimeSeconds * _pixelsPerSecond;
                var flagW = EstimateMarkerFlagWidth(marker);
                if (mouseX >= mx - 7f && mouseX <= mx + flagW + 4f)
                    return marker;
            }

            return null;
        }

        private static float EstimateMarkerFlagWidth(TimelineMarker marker)
        {
            var label = marker.EffectiveLabel;
            return Math.Clamp((label.Length * 6.4f) + 12f, 22f, 128f);
        }

        private float ApplyMarkerSnap(float candidateTime, string? excludeMarkerId = null)
        {
            var clamped = MathF.Max(0f, candidateTime);
            if (!SnapToMarkers || _project is null || _project.TimelineMarkers.Count == 0 || Input.IsKeyPressed(Key.Alt))
            {
                SetActiveSnapGuide(null);
                return MathF.Round(clamped, 2);
            }

            var res = TimelineMarkerSnapHelper.SnapTime(
                clamped,
                _project.TimelineMarkers,
                _pixelsPerSecond,
                TimelineMarkerSnapHelper.DefaultSnapThresholdPixels,
                excludeMarkerId);

            SetActiveSnapGuide(res.DidSnap ? res.TimeSeconds : null);
            return res.DidSnap ? res.TimeSeconds : MathF.Round(clamped, 2);
        }

        private float ApplyMarkerSpanSnap(float candidateStart, float durationSeconds)
        {
            var clamped = MathF.Max(0f, candidateStart);
            if (!SnapToMarkers || _project is null || _project.TimelineMarkers.Count == 0 || Input.IsKeyPressed(Key.Alt))
            {
                SetActiveSnapGuide(null);
                return MathF.Round(clamped, 2);
            }

            var res = TimelineMarkerSnapHelper.SnapSpanStart(
                clamped,
                durationSeconds,
                _project.TimelineMarkers,
                _pixelsPerSecond,
                TimelineMarkerSnapHelper.DefaultSnapThresholdPixels);

            SetActiveSnapGuide(res.DidSnap && res.SnappedMarker is not null ? res.SnappedMarker.TimeSeconds : null);
            return res.DidSnap ? MathF.Round(res.TimeSeconds, 3) : MathF.Round(clamped, 2);
        }

        private float ApplyMarkerEndResizeSnap(float itemStart, float candidateDuration, float minDuration = 0.2f)
        {
            var clampedDur = MathF.Max(minDuration, candidateDuration);
            if (!SnapToMarkers || _project is null || _project.TimelineMarkers.Count == 0 || Input.IsKeyPressed(Key.Alt))
            {
                SetActiveSnapGuide(null);
                return MathF.Round(clampedDur, 2);
            }

            var candidateEnd = itemStart + clampedDur;
            var res = TimelineMarkerSnapHelper.SnapTime(
                candidateEnd,
                _project.TimelineMarkers,
                _pixelsPerSecond,
                TimelineMarkerSnapHelper.DefaultSnapThresholdPixels);

            if (res.DidSnap && res.TimeSeconds >= itemStart + minDuration)
            {
                SetActiveSnapGuide(res.TimeSeconds);
                return MathF.Round(res.TimeSeconds - itemStart, 3);
            }

            SetActiveSnapGuide(null);
            return MathF.Round(clampedDur, 2);
        }

        private void SetActiveSnapGuide(float? snapTime)
        {
            if (_activeSnapGuideTime == snapTime)
                return;
            _activeSnapGuideTime = snapTime;
            QueueRedraw();
        }

        public void BindData(
            SceneProject project,
            CompiledTimeline compiled,
            IReadOnlyList<SequencerRowDescriptor> rows,
            string? activeCharTrackId,
            string? activeLayerId,
            SequencerSelection selection,
            float pixelsPerSecond,
            float playheadTime)
        {
            _project = project;
            _compiled = compiled;
            _rows = rows;
            _activeCharTrackId = activeCharTrackId;
            _activeLayerId = activeLayerId;
            _selection = selection;
            _pixelsPerSecond = pixelsPerSecond;
            _playheadTime = playheadTime;
            UpdateCanvasMinimumSize();
            QueueRedraw();
        }

        public void SetZoom(float pixelsPerSecond)
        {
            _pixelsPerSecond = pixelsPerSecond;
            UpdateCanvasMinimumSize();
            QueueRedraw();
        }

        public void SetPlayheadTime(float timeSeconds)
        {
            _playheadTime = timeSeconds;
            QueueRedraw();
        }

        public void SetSelection(SequencerSelection selection)
        {
            _selection = selection;
            QueueRedraw();
        }

        private void UpdateCanvasMinimumSize()
        {
            var duration = MathF.Max(6.0f, (_compiled?.TotalDuration ?? 6.0f) + 1.5f);
            var width = MathF.Max(680f, (duration * _pixelsPerSecond) + 40f);
            var height = RulerHeight + (_rows.Count * TrackRowHeight);
            CustomMinimumSize = new Vector2(width, height);
        }

        public bool IsPlaybackLocked { get; set; }

        public override bool _CanDropData(Vector2 atPosition, Variant data)
        {
            if (IsPlaybackLocked)
            {
                ClearDropPreview();
                return false;
            }

            var animId = AnimationGraphController.TryParseAnimationDragPayload(data);
            if (string.IsNullOrWhiteSpace(animId) || !_library.TryGetAnimation(animId, out var anim) || anim is null)
            {
                ClearDropPreview();
                return false;
            }

            var rawDropTime = MathF.Max(0f, atPosition.X / _pixelsPerSecond);
            var dropSnap = SnapToMarkers && _project is not null && !Input.IsKeyPressed(Key.Alt)
                ? TimelineMarkerSnapHelper.SnapTime(rawDropTime, _project.TimelineMarkers, _pixelsPerSecond)
                : default;
            var dropTime = dropSnap.DidSnap
                ? dropSnap.TimeSeconds
                : MathF.Max(0f, MathF.Round(rawDropTime * 20f) / 20f);
            SetActiveSnapGuide(dropSnap.DidSnap ? dropTime : null);
            var rowIdx = ResolveDropRowIndex(atPosition.Y);
            var row = rowIdx >= 0 && rowIdx < _rows.Count ? _rows[rowIdx] : null;
            var label = BuildDropPreviewLabel(anim, row, dropTime);

            if (!_hasAnimDropPreview ||
                _dropPreviewRowIdx != rowIdx ||
                MathF.Abs(_dropPreviewTime - dropTime) > 0.01f ||
                !string.Equals(_dropPreviewLabel, label, StringComparison.Ordinal))
            {
                _hasAnimDropPreview = true;
                _dropPreviewRowIdx = rowIdx;
                _dropPreviewTime = dropTime;
                _dropPreviewLabel = label;
                QueueRedraw();
            }

            return true;
        }

        public override void _DropData(Vector2 atPosition, Variant data)
        {
            if (IsPlaybackLocked)
            {
                ClearDropPreview();
                return;
            }

            var animId = AnimationGraphController.TryParseAnimationDragPayload(data);
            var rawDropTime = MathF.Max(0f, atPosition.X / _pixelsPerSecond);
            var snapRes = SnapToMarkers && _project is not null && !Input.IsKeyPressed(Key.Alt)
                ? TimelineMarkerSnapHelper.SnapTime(rawDropTime, _project.TimelineMarkers, _pixelsPerSecond)
                : default;
            var dropTime = snapRes.DidSnap
                ? snapRes.TimeSeconds
                : MathF.Max(0f, MathF.Round(rawDropTime * 20f) / 20f);
            var rowIdx = ResolveDropRowIndex(atPosition.Y);
            var row = rowIdx >= 0 && rowIdx < _rows.Count ? _rows[rowIdx] : null;
            ClearDropPreview();

            if (!string.IsNullOrWhiteSpace(animId))
                AnimationDropped?.Invoke(animId, row, dropTime);
        }

        public override void _Notification(int what)
        {
            base._Notification(what);
            if (what == NotificationDragEnd || what == NotificationMouseExit)
                ClearDropPreview();
        }

        private void ClearDropPreview()
        {
            var needsRedraw = _hasAnimDropPreview || _activeSnapGuideTime.HasValue;
            if (!needsRedraw)
                return;

            _hasAnimDropPreview = false;
            _dropPreviewRowIdx = -1;
            _dropPreviewLabel = string.Empty;
            _activeSnapGuideTime = null;
            QueueRedraw();
        }

        private int ResolveDropRowIndex(float y)
        {
            if (y > RulerHeight)
            {
                var idx = (int)MathF.Floor((y - RulerHeight) / TrackRowHeight);
                if (idx >= 0 && idx < _rows.Count)
                {
                    var kind = _rows[idx].Kind;
                    if (kind is SequencerRowKind.Character or SequencerRowKind.CharacterLayer
                        or SequencerRowKind.CharacterGroupHeader or SequencerRowKind.CharacterCues or SequencerRowKind.CharacterRagdoll)
                    {
                        return idx;
                    }
                }
            }

            // Fallback to active character/layer row or first character row.
            for (var i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                if (r.Kind == SequencerRowKind.CharacterLayer &&
                    string.Equals(r.TrackId, _activeCharTrackId, StringComparison.Ordinal) &&
                    string.Equals(r.CompiledLayer?.Layer.LayerId, _activeLayerId, StringComparison.Ordinal))
                {
                    return i;
                }
                if (r.Kind == SequencerRowKind.Character &&
                    string.Equals(r.TrackId, _activeCharTrackId, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            for (var i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Kind is SequencerRowKind.Character or SequencerRowKind.CharacterLayer)
                    return i;
            }

            return -1;
        }

        private static string BuildDropPreviewLabel(ModularAnimation anim, SequencerRowDescriptor? row, float dropTime)
        {
            var timeStr = dropTime.ToString("0.00", CultureInfo.InvariantCulture);
            if (row is null)
                return $"+ {anim.EffectiveDisplayName}";

            if (row.Kind == SequencerRowKind.CharacterGroupHeader && row.CompiledCharacter is CompiledCharacterTrack gCct)
                return $"+ {anim.EffectiveDisplayName} -> New Layer on {gCct.Track.DisplayName} ({timeStr}s)";

            if (row.Kind is SequencerRowKind.Character or SequencerRowKind.CharacterLayer &&
                row.CompiledCharacter is CompiledCharacterTrack cct &&
                row.CompiledLayer is CompiledCharacterTimelineLayer layer)
            {
                if (layer.CompiledGraphTrack.Segments.Count == 0)
                    return $"+ {anim.EffectiveDisplayName} on {cct.Track.DisplayName} ({timeStr}s)";

                if (anim.AffectedBodyParts != BodyPartMask.FullBody &&
                    dropTime >= layer.StartTime - 0.05f &&
                    dropTime <= layer.EndTime + 0.05f)
                {
                    return $"+ {anim.EffectiveDisplayName} -> New Layer ({timeStr}s)";
                }

                return $"+ Append {anim.EffectiveDisplayName} -> {cct.Track.DisplayName}";
            }

            return $"+ {anim.EffectiveDisplayName}";
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (_project is null || _compiled is null)
                return;

            switch (@event)
            {
                case InputEventMouseButton { ButtonIndex: MouseButton.Left } mb:
                    if (mb.Pressed)
                    {
                        GrabFocus();
                        BeginLeftClick(mb.Position);
                    }
                    else
                    {
                        if (_dragOp.Mode != DragMode.None && !_dragHasMoved && _pendingClickScrubTime >= 0f)
                            ScrubRequested?.Invoke(_pendingClickScrubTime);

                        _dragOp = default;
                        _dragGroupInitialOffsets = null;
                        _dragHasMoved = false;
                        _pendingClickScrubTime = -1f;
                        SetActiveSnapGuide(null);
                    }
                    AcceptEvent();
                    break;

                case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } rmb:
                    GrabFocus();
                    HandleRightClick(rmb.Position);
                    AcceptEvent();
                    break;

                case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown, Pressed: true } wheel:
                {
                    var factor = wheel.Factor > 0f ? wheel.Factor : 1f;
                    if (wheel.IsCommandOrControlPressed())
                    {
                        ZoomWheelRequested?.Invoke(wheel.ButtonIndex == MouseButton.WheelUp, factor, wheel.Position.X);
                        AcceptEvent();
                        break;
                    }

                    var sign = wheel.ButtonIndex == MouseButton.WheelDown ? 1 : -1;
                    var scrollHorizontal = InvertScrollAxes ? !wheel.ShiftPressed : wheel.ShiftPressed;
                    if (scrollHorizontal)
                    {
                        var step = (int)MathF.Round(72f * factor);
                        ScrollWheelRequested?.Invoke(sign * Math.Max(1, step), false);
                    }
                    else
                    {
                        var step = (int)MathF.Round(TrackRowHeight * 1.25f * factor);
                        ScrollWheelRequested?.Invoke(sign * Math.Max(1, step), true);
                    }

                    // Always accept wheel events even at scroll boundaries so vertical/horizontal scrolling never spills across axes.
                    AcceptEvent();
                    break;
                }

                case InputEventMouseButton { ButtonIndex: MouseButton.WheelLeft or MouseButton.WheelRight, Pressed: true } hWheel:
                {
                    var sign = hWheel.ButtonIndex == MouseButton.WheelRight ? 1 : -1;
                    var factor = hWheel.Factor > 0f ? hWheel.Factor : 1f;
                    var step = (int)MathF.Round(72f * factor);
                    ScrollWheelRequested?.Invoke(sign * Math.Max(1, step), false);
                    AcceptEvent();
                    break;
                }

                case InputEventMouseMotion mm when _dragOp.Mode != DragMode.None:
                    ContinueDrag(mm.Position);
                    AcceptEvent();
                    break;

                case InputEventMouseMotion hoverMm:
                    UpdateHoverCursor(hoverMm.Position);
                    break;
            }
        }

        private void HandleRightClick(Vector2 pos)
        {
            var clickedTime = MathF.Max(0f, pos.X / _pixelsPerSecond);
            if (pos.Y <= RulerHeight)
            {
                ContextMenuRequested?.Invoke(null, clickedTime);
                return;
            }

            var rowIdx = (int)MathF.Floor((pos.Y - RulerHeight) / TrackRowHeight);
            var row = rowIdx >= 0 && rowIdx < _rows.Count ? _rows[rowIdx] : null;
            ContextMenuRequested?.Invoke(row, clickedTime);
        }

        private void BeginLeftClick(Vector2 pos)
        {
            if (_project is null || _compiled is null)
                return;

            var clickedTime = MathF.Max(0f, pos.X / _pixelsPerSecond);

            // Clicking inside Time Ruler: check marker pins first, otherwise scrub immediately.
            if (pos.Y <= RulerHeight)
            {
                var hitMarker = TryHitTimelineMarker(pos.X);
                if (hitMarker is not null)
                {
                    SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.TimelineMarker, ItemId: hitMarker.MarkerId));
                    if (IsPlaybackLocked)
                    {
                        ScrubRequested?.Invoke(hitMarker.TimeSeconds);
                        return;
                    }

                    _dragHasMoved = false;
                    _pendingClickScrubTime = hitMarker.TimeSeconds;
                    _dragOp = new DragOperation(DragMode.MoveTimelineMarker, string.Empty, hitMarker.MarkerId, pos.X, hitMarker.TimeSeconds, 0f);
                    return;
                }

                _dragHasMoved = true;
                _pendingClickScrubTime = -1f;
                _dragOp = new DragOperation(DragMode.ScrubRuler, string.Empty, string.Empty, pos.X, clickedTime, 0f);
                ScrubRequested?.Invoke(clickedTime);
                return;
            }

            var rowIdx = (int)MathF.Floor((pos.Y - RulerHeight) / TrackRowHeight);
            if (rowIdx < 0 || rowIdx >= _rows.Count)
            {
                _dragHasMoved = true;
                _pendingClickScrubTime = -1f;
                _dragOp = new DragOperation(DragMode.ScrubRuler, string.Empty, string.Empty, pos.X, clickedTime, 0f);
                ScrubRequested?.Invoke(clickedTime);
                return;
            }

            var row = _rows[rowIdx];
            switch (row.Kind)
            {
                case SequencerRowKind.Character when row.CompiledCharacter is CompiledCharacterTrack cct && row.CompiledLayer is CompiledCharacterTimelineLayer singleLayer:
                    HandleLayerLaneClick(cct, singleLayer, isMultiLayer: false, pos.X, clickedTime);
                    break;

                case SequencerRowKind.CharacterGroupHeader when row.CompiledCharacter is CompiledCharacterTrack groupCct:
                    HandleCharacterGroupLaneClick(groupCct, pos.X, clickedTime);
                    break;

                case SequencerRowKind.CharacterLayer when row.CompiledCharacter is CompiledCharacterTrack layerCct && row.CompiledLayer is CompiledCharacterTimelineLayer compiledLayer:
                    HandleLayerLaneClick(layerCct, compiledLayer, isMultiLayer: true, pos.X, clickedTime);
                    break;

                case SequencerRowKind.CharacterCues when row.CompiledCharacter is CompiledCharacterTrack cuesCct:
                    HandleCharacterCuesLaneClick(cuesCct, pos.X, clickedTime);
                    break;

                case SequencerRowKind.CharacterExpressions when row.CompiledCharacter is CompiledCharacterTrack exprCct:
                    HandleCharacterExpressionsLaneClick(exprCct, pos.X, clickedTime);
                    break;

                case SequencerRowKind.CharacterRagdoll when row.CompiledCharacter is CompiledCharacterTrack ragCct:
                    HandleCharacterRagdollLaneClick(ragCct, pos.X, clickedTime);
                    break;

                case SequencerRowKind.TransformCues:
                    HandleTransformCuesLaneClick(row.TransformTargetKind, row.TrackId, pos.X, clickedTime);
                    break;

                case SequencerRowKind.PathSplines:
                    HandlePathSplinesLaneClick(row.TransformTargetKind, row.TrackId, pos.X, clickedTime);
                    break;

                case SequencerRowKind.SyncGroup:
                    HandleSyncLaneClick(pos.X, clickedTime);
                    break;

                case SequencerRowKind.SceneProp when row.SceneProp is SceneProp prop:
                    SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: prop.PropId));
                    ScrubRequested?.Invoke(clickedTime);
                    break;

                case SequencerRowKind.SceneScenery when row.SceneScenery is SceneScenery scenery:
                    SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: scenery.SceneryId));
                    ScrubRequested?.Invoke(clickedTime);
                    break;

                case SequencerRowKind.SceneLight when row.SceneLight is SceneLight light:
                    HandleSceneLightLaneClick(light, pos.X, clickedTime);
                    break;

                case SequencerRowKind.Camera:
                    HandleCameraLaneClick(pos.X, clickedTime);
                    break;

                case SequencerRowKind.Environment:
                    HandleEnvironmentLaneClick(pos.X, clickedTime);
                    break;

                case SequencerRowKind.Audio when row.AudioTrack is AudioTrack audTrack:
                    HandleAudioLaneClick(audTrack, pos.X, clickedTime);
                    break;
            }
        }

        private void HandleCharacterGroupLaneClick(
            CompiledCharacterTrack cct,
            float mouseX,
            float clickedTime)
        {
            var startPx = cct.StartTime * _pixelsPerSecond;
            var endPx = MathF.Max(startPx + 8f, cct.EndTime * _pixelsPerSecond);
            var selection = new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId);
            SelectionRequested?.Invoke(selection);

            if (mouseX >= startPx - 10f && mouseX <= endPx)
            {
                var layers = cct.Track.EffectiveTimelines;
                var initialOffsets = new (string LayerId, float InitialOffset)[layers.Count];
                var minOffset = float.MaxValue;
                for (var i = 0; i < layers.Count; i++)
                {
                    initialOffsets[i] = (layers[i].LayerId, layers[i].StartOffsetSeconds);
                    if (layers[i].StartOffsetSeconds < minOffset)
                        minOffset = layers[i].StartOffsetSeconds;
                }

                if (minOffset == float.MaxValue)
                    minOffset = 0f;

                _dragGroupInitialOffsets = initialOffsets;
                _dragHasMoved = MathF.Abs(mouseX - startPx) <= 10f;
                _pendingClickScrubTime = _dragHasMoved ? -1f : clickedTime;
                _dragOp = new DragOperation(
                    DragMode.MoveCharacterGroupOffset,
                    cct.Track.TrackId,
                    string.Empty,
                    mouseX,
                    minOffset,
                    0f);
                return;
            }

            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleLayerLaneClick(
            CompiledCharacterTrack cct,
            CompiledCharacterTimelineLayer compiledLayer,
            bool isMultiLayer,
            float mouseX,
            float clickedTime)
        {
            var layer = compiledLayer.Layer;
            var offsetPx = layer.StartOffsetSeconds * _pixelsPerSecond;
            var endPx = MathF.Max(offsetPx + 12f, compiledLayer.EndTime * _pixelsPerSecond);
            var selection = isMultiLayer
                ? new SequencerSelection(SequencerSelectionKind.CharacterLayer, TrackId: cct.Track.TrackId, ItemId: layer.LayerId)
                : new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId);

            // Grabbing the left start-offset handle drags StartOffsetSeconds immediately.
            if (MathF.Abs(mouseX - offsetPx) <= 10f)
            {
                SelectionRequested?.Invoke(selection);
                _dragHasMoved = true;
                _pendingClickScrubTime = -1f;
                _dragOp = new DragOperation(
                    isMultiLayer ? DragMode.MoveLayerOffset : DragMode.MoveCharacterOffset,
                    cct.Track.TrackId,
                    layer.LayerId,
                    mouseX,
                    layer.StartOffsetSeconds,
                    0f);
                return;
            }

            // Clicking inside a compiled segment selects the layer/character + focuses its SceneFlowNode,
            // and allows dragging horizontally to move StartOffsetSeconds (plain click scrubs on mouse-up).
            if (mouseX >= offsetPx && mouseX <= endPx)
            {
                var localTime = clickedTime - layer.StartOffsetSeconds;
                var hitSeg = compiledLayer.CompiledGraphTrack.Segments.LastOrDefault(
                    s => localTime >= s.StartTime && localTime <= s.EndTime);

                SelectionRequested?.Invoke(selection);
                if (hitSeg is not null && !hitSeg.IsBridgeSegment)
                    GraphNodeFocusRequested?.Invoke(cct.Track.TrackId, layer.LayerId, hitSeg.SourceNodeId);

                _dragHasMoved = false;
                _pendingClickScrubTime = clickedTime;
                _dragOp = new DragOperation(
                    isMultiLayer ? DragMode.MoveLayerOffset : DragMode.MoveCharacterOffset,
                    cct.Track.TrackId,
                    layer.LayerId,
                    mouseX,
                    layer.StartOffsetSeconds,
                    0f);
                return;
            }

            SelectionRequested?.Invoke(selection);
            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleCharacterCuesLaneClick(CompiledCharacterTrack cct, float mouseX, float clickedTime)
        {
            foreach (var cue in cct.Track.StateCues.Reverse())
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillWidth = EstimateCharacterCuePillWidth(cue);
                if (mouseX >= cx - 8f && mouseX <= cx + pillWidth + 6f)
                {
                    SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CharacterStateCue, TrackId: cct.Track.TrackId, ItemId: cue.CueId));
                    _dragHasMoved = false;
                    _pendingClickScrubTime = cue.StartTime;
                    _dragOp = new DragOperation(DragMode.MoveCharacterStateCue, cct.Track.TrackId, cue.CueId, mouseX, cue.StartTime, 0f);
                    return;
                }
            }

            SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId));
            ScrubRequested?.Invoke(clickedTime);
        }

        private static float EstimateCharacterCuePillWidth(CharacterStateCue cue)
        {
            var labelLen = Math.Max(4, cue.EffectiveLabel.Length);
            return Math.Clamp(22f + (labelLen * 6.8f), 48f, 150f);
        }

        private void HandleCharacterExpressionsLaneClick(CompiledCharacterTrack cct, float mouseX, float clickedTime)
        {
            foreach (var cue in cct.Track.ExpressionCues.Reverse())
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillWidth = EstimateExpressionCuePillWidth(cue);
                if (mouseX >= cx - 8f && mouseX <= cx + pillWidth + 6f)
                {
                    SelectionRequested?.Invoke(new SequencerSelection(
                        SequencerSelectionKind.CharacterExpressionCue,
                        TrackId: cct.Track.TrackId,
                        ItemId: cue.CueId));
                    _dragHasMoved = false;
                    _pendingClickScrubTime = cue.StartTime;
                    _dragOp = new DragOperation(DragMode.MoveCharacterExpressionCue, cct.Track.TrackId, cue.CueId, mouseX, cue.StartTime, 0f);
                    return;
                }
            }

            SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId));
            ScrubRequested?.Invoke(clickedTime);
        }

        private static float EstimateExpressionCuePillWidth(CharacterExpressionCue cue)
        {
            var labelLen = Math.Max(4, cue.EffectiveLabel.Length);
            return Math.Clamp(22f + (labelLen * 6.6f), 50f, 165f);
        }

        private void HandleTransformCuesLaneClick(SceneTransformCueTargetKind targetKind, string ownerId, float mouseX, float clickedTime)
        {
            if (_project is null)
                return;

            var cues = _project.GetTransformCues(targetKind, ownerId);
            foreach (var cue in cues.Reverse())
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillWidth = EstimateTransformCuePillWidth(cue);
                if (mouseX >= cx - 8f && mouseX <= cx + pillWidth + 6f)
                {
                    SelectionRequested?.Invoke(new SequencerSelection(
                        SequencerSelectionKind.TransformCue,
                        TrackId: ownerId,
                        ItemId: cue.CueId,
                        TargetKind: targetKind));
                    _dragHasMoved = false;
                    _pendingClickScrubTime = cue.StartTime;
                    _dragOp = new DragOperation(DragMode.MoveTransformCue, ownerId, cue.CueId, mouseX, cue.StartTime, 0f, targetKind);
                    return;
                }
            }

            SelectionRequested?.Invoke(targetKind switch
            {
                SceneTransformCueTargetKind.Character => new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: ownerId),
                SceneTransformCueTargetKind.Prop => new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: ownerId),
                SceneTransformCueTargetKind.Scenery => new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: ownerId),
                SceneTransformCueTargetKind.Light => new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: ownerId),
                _ => default
            });
            ScrubRequested?.Invoke(clickedTime);
        }

        private static float EstimateTransformCuePillWidth(SceneTransformCue cue)
        {
            var labelLen = Math.Max(3, cue.EffectiveLabel.Length);
            return Math.Clamp(22f + (labelLen * 6.8f), 44f, 145f);
        }

        private void HandlePathSplinesLaneClick(SceneTransformCueTargetKind targetKind, string ownerId, float mouseX, float clickedTime)
        {
            if (_project is null)
                return;

            var ownerKind = targetKind == SceneTransformCueTargetKind.Prop
                ? PathSplineOwnerKind.Prop
                : PathSplineOwnerKind.Character;
            var splines = _project.GetPathSplines(ownerKind, ownerId);
            var hitPath = splines.LastOrDefault(s => clickedTime >= s.StartTime && clickedTime <= s.EndTime);
            if (hitPath is not null)
            {
                SelectionRequested?.Invoke(new SequencerSelection(
                    SequencerSelectionKind.PathSpline,
                    TrackId: ownerId,
                    ItemId: hitPath.PathId,
                    TargetKind: targetKind));

                var rightEdgePx = hitPath.EndTime * _pixelsPerSecond;
                if (MathF.Abs(mouseX - rightEdgePx) <= 9f)
                {
                    _dragHasMoved = true;
                    _pendingClickScrubTime = -1f;
                    _dragOp = new DragOperation(
                        DragMode.ResizePathSpline,
                        ownerId,
                        hitPath.PathId,
                        mouseX,
                        hitPath.StartTime,
                        hitPath.DurationSeconds,
                        targetKind);
                }
                else
                {
                    _dragHasMoved = false;
                    _pendingClickScrubTime = clickedTime;
                    _dragOp = new DragOperation(
                        DragMode.MovePathSpline,
                        ownerId,
                        hitPath.PathId,
                        mouseX,
                        hitPath.StartTime,
                        hitPath.DurationSeconds,
                        targetKind);
                }

                return;
            }

            SelectionRequested?.Invoke(targetKind == SceneTransformCueTargetKind.Prop
                ? new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: ownerId)
                : new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: ownerId));
            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleCharacterRagdollLaneClick(CompiledCharacterTrack cct, float mouseX, float clickedTime)
        {
            var totalDur = _compiled?.TotalDuration ?? 0f;
            var hitSpan = cct.Track.RagdollSpans.LastOrDefault(
                s => clickedTime >= s.StartTime && clickedTime <= s.GetEffectiveEndTime(totalDur));
            if (hitSpan is not null)
            {
                SelectionRequested?.Invoke(new SequencerSelection(
                    SequencerSelectionKind.CharacterRagdollSpan,
                    TrackId: cct.Track.TrackId,
                    ItemId: hitSpan.SpanId));

                var rightEdgePx = hitSpan.GetEffectiveEndTime(totalDur) * _pixelsPerSecond;
                if (!hitSpan.HoldUntilEnd && MathF.Abs(mouseX - rightEdgePx) <= 9f)
                {
                    _dragHasMoved = true;
                    _pendingClickScrubTime = -1f;
                    _dragOp = new DragOperation(
                        DragMode.ResizeCharacterRagdollSpan,
                        cct.Track.TrackId,
                        hitSpan.SpanId,
                        mouseX,
                        hitSpan.StartTime,
                        hitSpan.DurationSeconds);
                }
                else
                {
                    _dragHasMoved = false;
                    _pendingClickScrubTime = clickedTime;
                    _dragOp = new DragOperation(
                        DragMode.MoveCharacterRagdollSpan,
                        cct.Track.TrackId,
                        hitSpan.SpanId,
                        mouseX,
                        hitSpan.StartTime,
                        hitSpan.DurationSeconds);
                }

                return;
            }

            SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId));
            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleSyncLaneClick(float mouseX, float clickedTime)
        {
            if (_project is null)
                return;

            var hitSync = _project.SyncGroups.LastOrDefault(s => clickedTime >= s.StartTime && clickedTime <= s.EndTime);
            if (hitSync is not null)
            {
                SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.SyncGroup, ItemId: hitSync.SyncId));
                var rightEdgePx = hitSync.EndTime * _pixelsPerSecond;
                if (MathF.Abs(mouseX - rightEdgePx) <= 9f)
                {
                    _dragHasMoved = true;
                    _dragOp = new DragOperation(DragMode.ResizeSyncGroup, string.Empty, hitSync.SyncId, mouseX, hitSync.StartTime, hitSync.DurationSeconds);
                }
                else
                {
                    _dragHasMoved = false;
                    _dragOp = new DragOperation(DragMode.MoveSyncGroup, string.Empty, hitSync.SyncId, mouseX, hitSync.StartTime, hitSync.DurationSeconds);
                }
                return;
            }

            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleSceneLightLaneClick(SceneLight light, float mouseX, float clickedTime)
        {
            foreach (var cue in light.Cues.Reverse())
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillW = EstimateLightCuePillWidth(cue);
                if (mouseX >= cx - 8f && mouseX <= cx + pillW + 6f)
                {
                    SelectionRequested?.Invoke(new SequencerSelection(
                        SequencerSelectionKind.SceneLightCue,
                        TrackId: light.LightId,
                        ItemId: cue.CueId));
                    _dragHasMoved = false;
                    _pendingClickScrubTime = cue.StartTime;
                    _dragOp = new DragOperation(DragMode.MoveSceneLightCue, light.LightId, cue.CueId, mouseX, cue.StartTime, cue.TransitionSeconds);
                    return;
                }
            }

            SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: light.LightId));
            ScrubRequested?.Invoke(clickedTime);
        }

        private static float EstimateLightCuePillWidth(SceneLightCue cue)
        {
            var labelLen = Math.Max(3, cue.EffectiveLabel.Length);
            return Math.Clamp(18f + (labelLen * 6.8f), 42f, 148f);
        }

        private void HandleCameraLaneClick(float mouseX, float clickedTime)
        {
            if (_project is null)
                return;

            var hitShot = _project.CameraTrack.Shots.LastOrDefault(
                s => clickedTime >= s.StartTime && clickedTime <= s.EndTime);

            if (hitShot is not null)
            {
                SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CameraShot, ItemId: hitShot.ShotId));
                var rightEdgePx = hitShot.EndTime * _pixelsPerSecond;
                if (MathF.Abs(mouseX - rightEdgePx) <= 9f)
                {
                    _dragHasMoved = true;
                    _dragOp = new DragOperation(DragMode.ResizeCameraShot, string.Empty, hitShot.ShotId, mouseX, hitShot.StartTime, hitShot.DurationSeconds);
                }
                else
                {
                    _dragHasMoved = false;
                    _dragOp = new DragOperation(DragMode.MoveCameraShot, string.Empty, hitShot.ShotId, mouseX, hitShot.StartTime, hitShot.DurationSeconds);
                }

                return;
            }

            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleEnvironmentLaneClick(float mouseX, float clickedTime)
        {
            if (_project is null)
                return;

            // Hit-test Post-FX keyframe diamonds first so users can select & drag curves directly on the lane.
            var postFxKfs = _project.EnvironmentTrack.PostFx?.Keyframes;
            if (postFxKfs is { Count: > 0 })
            {
                for (var i = postFxKfs.Count - 1; i >= 0; i--)
                {
                    var kf = postFxKfs[i];
                    var kx = kf.TimeSeconds * _pixelsPerSecond;
                    if (MathF.Abs(mouseX - kx) <= 8f)
                    {
                        SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.EnvironmentDefault, ItemId: kf.KeyframeId));
                        _dragOp = new DragOperation(DragMode.MovePostFxKeyframe, string.Empty, kf.KeyframeId, mouseX, kf.TimeSeconds, 0f);
                        return;
                    }
                }
            }

            foreach (var cue in _project.EnvironmentTrack.Cues.Reverse())
            {
                var cueStartPx = cue.StartTime * _pixelsPerSecond;
                var cueEndPx = (cue.StartTime + MathF.Max(0.25f, cue.TransitionDurationSeconds)) * _pixelsPerSecond;
                if (mouseX >= cueStartPx - 8f && mouseX <= cueEndPx + 6f)
                {
                    SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.EnvironmentCue, ItemId: cue.CueId));
                    _dragOp = new DragOperation(DragMode.MoveEnvironmentCue, string.Empty, cue.CueId, mouseX, cue.StartTime, cue.TransitionDurationSeconds);
                    return;
                }
            }

            SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.EnvironmentDefault));
            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleAudioLaneClick(AudioTrack track, float mouseX, float clickedTime)
        {
            var hitClip = track.Clips.LastOrDefault(c => clickedTime >= c.StartTime && clickedTime <= c.EndTime);
            if (hitClip is not null)
            {
                SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.AudioClip, TrackId: track.TrackId, ItemId: hitClip.ClipId));
                var rightEdgePx = hitClip.EndTime * _pixelsPerSecond;
                if (MathF.Abs(mouseX - rightEdgePx) <= 9f)
                {
                    _dragHasMoved = true;
                    _dragOp = new DragOperation(DragMode.ResizeAudioClip, track.TrackId, hitClip.ClipId, mouseX, hitClip.StartTime, hitClip.DurationSeconds);
                }
                else
                {
                    _dragHasMoved = false;
                    _dragOp = new DragOperation(DragMode.MoveAudioClip, track.TrackId, hitClip.ClipId, mouseX, hitClip.StartTime, hitClip.DurationSeconds);
                }
                return;
            }

            SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.AudioTrack, TrackId: track.TrackId));
            ScrubRequested?.Invoke(clickedTime);
        }

        private void ContinueDrag(Vector2 pos)
        {
            if (_project is null)
                return;

            if (IsPlaybackLocked && _dragOp.Mode != DragMode.ScrubRuler)
                return;

            var deltaPx = pos.X - _dragOp.StartMouseX;
            if (!_dragHasMoved)
            {
                if (MathF.Abs(deltaPx) < 4f)
                    return;

                _dragHasMoved = true;
                _pendingClickScrubTime = -1f;
            }

            var deltaSeconds = deltaPx / _pixelsPerSecond;
            switch (_dragOp.Mode)
            {
                case DragMode.ScrubRuler:
                    ScrubRequested?.Invoke(MathF.Max(0f, pos.X / _pixelsPerSecond));
                    break;

                case DragMode.MoveTimelineMarker:
                {
                    var marker = _project.TryGetTimelineMarker(_dragOp.ItemId);
                    if (marker is not null)
                    {
                        var newTime = ApplyMarkerSnap(_dragOp.InitialStart + deltaSeconds, excludeMarkerId: marker.MarkerId);
                        if (MathF.Abs(newTime - marker.TimeSeconds) > 0.005f)
                            _history.Execute(new UpdateTimelineMarkerCommand(_project, marker with { TimeSeconds = newTime }));
                    }

                    break;
                }

                case DragMode.MoveCharacterOffset:
                {
                    var ct = _project.TryGetCharacterTrack(_dragOp.TrackId);
                    if (ct is not null)
                    {
                        var newOffset = ApplyMarkerSnap(_dragOp.InitialStart + deltaSeconds);
                        if (MathF.Abs(newOffset - ct.StartOffsetSeconds) > 0.005f)
                            _history.Execute(new UpdateCharacterTrackCommand(_project, ct with { StartOffsetSeconds = newOffset }));
                    }

                    break;
                }

                case DragMode.MoveLayerOffset:
                {
                    var layer = _project.TryGetTimelineLayer(_dragOp.TrackId, _dragOp.ItemId);
                    if (layer is not null)
                    {
                        var newOffset = ApplyMarkerSnap(_dragOp.InitialStart + deltaSeconds);
                        if (MathF.Abs(newOffset - layer.StartOffsetSeconds) > 0.005f)
                            _history.Execute(new UpdateCharacterTimelineLayerCommand(_project, _dragOp.TrackId, layer with { StartOffsetSeconds = newOffset }));
                    }

                    break;
                }

                case DragMode.MoveCharacterGroupOffset:
                {
                    var ct = _project.TryGetCharacterTrack(_dragOp.TrackId);
                    if (ct is not null && _dragGroupInitialOffsets is { Count: > 0 } initialOffsets)
                    {
                        // Clamp group delta so the earliest layer never goes below 0.0s.
                        var snappedStart = ApplyMarkerSnap(_dragOp.InitialStart + deltaSeconds);
                        var roundedDelta = MathF.Round(snappedStart - _dragOp.InitialStart, 3);
                        var currentLayers = ct.EffectiveTimelines;
                        if (currentLayers.Count == initialOffsets.Count)
                        {
                            var changed = false;
                            var updatedLayers = new List<CharacterTimelineLayer>(currentLayers.Count);
                            for (var i = 0; i < currentLayers.Count; i++)
                            {
                                var targetOffset = MathF.Round(MathF.Max(0f, initialOffsets[i].InitialOffset + roundedDelta), 3);
                                if (MathF.Abs(targetOffset - currentLayers[i].StartOffsetSeconds) > 0.005f)
                                    changed = true;
                                updatedLayers.Add(currentLayers[i] with { StartOffsetSeconds = targetOffset });
                            }

                            if (changed)
                            {
                                var primaryOffset = updatedLayers[0].StartOffsetSeconds;
                                _history.Execute(new UpdateCharacterTrackCommand(
                                    _project,
                                    ct with
                                    {
                                        StartOffsetSeconds = primaryOffset,
                                        Timelines = updatedLayers
                                    }));
                            }
                        }
                    }

                    break;
                }

                case DragMode.MoveSyncGroup:
                {
                    var sync = _project.TryGetSyncGroup(_dragOp.ItemId);
                    if (sync is not null)
                    {
                        var newStart = ApplyMarkerSpanSnap(_dragOp.InitialStart + deltaSeconds, sync.DurationSeconds);
                        if (MathF.Abs(newStart - sync.StartTime) > 0.005f)
                            _history.Execute(new UpdateSyncGroupCommand(_project, sync with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.MoveTransformCue:
                {
                    var cue = _project.TryGetTransformCue(_dragOp.TransformTargetKind, _dragOp.TrackId, _dragOp.ItemId);
                    if (cue is not null)
                    {
                        var newStart = ApplyMarkerSnap(_dragOp.InitialStart + deltaSeconds);
                        if (MathF.Abs(newStart - cue.StartTime) > 0.005f)
                            _history.Execute(new UpdateTransformCueCommand(_project, _dragOp.TransformTargetKind, _dragOp.TrackId, cue with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.MovePathSpline:
                {
                    var ownerKind = _dragOp.TransformTargetKind == SceneTransformCueTargetKind.Prop
                        ? PathSplineOwnerKind.Prop
                        : PathSplineOwnerKind.Character;
                    var sp = _project.TryGetPathSpline(ownerKind, _dragOp.TrackId, _dragOp.ItemId);
                    if (sp is not null)
                    {
                        var newStart = ApplyMarkerSpanSnap(_dragOp.InitialStart + deltaSeconds, sp.DurationSeconds);
                        if (MathF.Abs(newStart - sp.StartTime) > 0.005f)
                            _history.Execute(new UpdatePathSplineCommand(_project, ownerKind, _dragOp.TrackId, sp with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.ResizePathSpline:
                {
                    var ownerKind = _dragOp.TransformTargetKind == SceneTransformCueTargetKind.Prop
                        ? PathSplineOwnerKind.Prop
                        : PathSplineOwnerKind.Character;
                    var sp = _project.TryGetPathSpline(ownerKind, _dragOp.TrackId, _dragOp.ItemId);
                    if (sp is not null)
                    {
                        var newDur = ApplyMarkerEndResizeSnap(sp.StartTime, _dragOp.InitialDuration + deltaSeconds);
                        if (MathF.Abs(newDur - sp.DurationSeconds) > 0.005f)
                            _history.Execute(new UpdatePathSplineCommand(_project, ownerKind, _dragOp.TrackId, sp with { DurationSeconds = newDur }));
                    }

                    break;
                }

                case DragMode.ResizeSyncGroup:
                {
                    var sync = _project.TryGetSyncGroup(_dragOp.ItemId);
                    if (sync is not null)
                    {
                        var newDur = ApplyMarkerEndResizeSnap(sync.StartTime, _dragOp.InitialDuration + deltaSeconds);
                        if (MathF.Abs(newDur - sync.DurationSeconds) > 0.005f)
                            _history.Execute(new UpdateSyncGroupCommand(_project, sync with { DurationSeconds = newDur }));
                    }

                    break;
                }

                case DragMode.MoveCameraShot:
                {
                    var shot = _project.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, _dragOp.ItemId, StringComparison.Ordinal));
                    if (shot is not null)
                    {
                        var newStart = ApplyMarkerSpanSnap(_dragOp.InitialStart + deltaSeconds, shot.DurationSeconds);
                        if (MathF.Abs(newStart - shot.StartTime) > 0.005f)
                            _history.Execute(new UpdateCameraShotCommand(_project, shot with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.ResizeCameraShot:
                {
                    var shot = _project.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, _dragOp.ItemId, StringComparison.Ordinal));
                    if (shot is not null)
                    {
                        var newDur = ApplyMarkerEndResizeSnap(shot.StartTime, _dragOp.InitialDuration + deltaSeconds);
                        if (MathF.Abs(newDur - shot.DurationSeconds) > 0.005f)
                            _history.Execute(new UpdateCameraShotCommand(_project, shot with { DurationSeconds = newDur }));
                    }

                    break;
                }

                case DragMode.MoveEnvironmentCue:
                {
                    var cue = _project.EnvironmentTrack.Cues.FirstOrDefault(c => string.Equals(c.CueId, _dragOp.ItemId, StringComparison.Ordinal));
                    if (cue is not null)
                    {
                        var newStart = ApplyMarkerSnap(_dragOp.InitialStart + deltaSeconds);
                        if (MathF.Abs(newStart - cue.StartTime) > 0.005f)
                            _history.Execute(new UpdateEnvironmentCueCommand(_project, cue with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.MovePostFxKeyframe:
                {
                    var kf = _project.TryGetPostFxKeyframe(_dragOp.ItemId);
                    if (kf is not null)
                    {
                        var newTime = ApplyMarkerSnap(_dragOp.InitialStart + deltaSeconds);
                        if (MathF.Abs(newTime - kf.TimeSeconds) > 0.005f)
                            _history.Execute(new UpdatePostFxKeyframeCommand(_project, kf with { TimeSeconds = newTime }));
                    }

                    break;
                }

                case DragMode.MoveSceneLightCue:
                {
                    var cue = _project.TryGetLightCue(_dragOp.TrackId, _dragOp.ItemId);
                    if (cue is not null)
                    {
                        var newStart = ApplyMarkerSnap(_dragOp.InitialStart + deltaSeconds);
                        if (MathF.Abs(newStart - cue.StartTime) > 0.005f)
                            _history.Execute(new UpdateSceneLightCueCommand(_project, _dragOp.TrackId, cue with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.MoveCharacterStateCue:
                {
                    var cue = _project.TryGetCharacterStateCue(_dragOp.TrackId, _dragOp.ItemId);
                    if (cue is not null)
                    {
                        var newStart = ApplyMarkerSnap(_dragOp.InitialStart + deltaSeconds);
                        if (MathF.Abs(newStart - cue.StartTime) > 0.005f)
                            _history.Execute(new UpdateCharacterStateCueCommand(_project, _dragOp.TrackId, cue with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.MoveCharacterExpressionCue:
                {
                    var cue = _project.TryGetCharacterExpressionCue(_dragOp.TrackId, _dragOp.ItemId);
                    if (cue is not null)
                    {
                        var newStart = ApplyMarkerSnap(_dragOp.InitialStart + deltaSeconds);
                        if (MathF.Abs(newStart - cue.StartTime) > 0.005f)
                            _history.Execute(new UpdateCharacterExpressionCueCommand(_project, _dragOp.TrackId, cue with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.MoveCharacterRagdollSpan:
                {
                    var span = _project.TryGetCharacterRagdollSpan(_dragOp.TrackId, _dragOp.ItemId);
                    if (span is not null)
                    {
                        var newStart = span.HoldUntilEnd
                            ? ApplyMarkerSnap(_dragOp.InitialStart + deltaSeconds)
                            : ApplyMarkerSpanSnap(_dragOp.InitialStart + deltaSeconds, span.DurationSeconds);
                        if (MathF.Abs(newStart - span.StartTime) > 0.005f)
                            _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, _dragOp.TrackId, span with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.ResizeCharacterRagdollSpan:
                {
                    var span = _project.TryGetCharacterRagdollSpan(_dragOp.TrackId, _dragOp.ItemId);
                    if (span is not null && !span.HoldUntilEnd)
                    {
                        var newDur = ApplyMarkerEndResizeSnap(span.StartTime, _dragOp.InitialDuration + deltaSeconds);
                        if (MathF.Abs(newDur - span.DurationSeconds) > 0.005f)
                            _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, _dragOp.TrackId, span with { DurationSeconds = newDur }));
                    }

                    break;
                }

                case DragMode.MoveAudioClip:
                {
                    var track = _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, _dragOp.TrackId, StringComparison.Ordinal));
                    var clip = track?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, _dragOp.ItemId, StringComparison.Ordinal));
                    if (clip is not null)
                    {
                        var newStart = ApplyMarkerSpanSnap(_dragOp.InitialStart + deltaSeconds, clip.DurationSeconds);
                        if (MathF.Abs(newStart - clip.StartTime) > 0.005f)
                            _history.Execute(new UpdateAudioClipCommand(_project, _dragOp.TrackId, clip with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.ResizeAudioClip:
                {
                    var track = _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, _dragOp.TrackId, StringComparison.Ordinal));
                    var clip = track?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, _dragOp.ItemId, StringComparison.Ordinal));
                    if (clip is not null)
                    {
                        var newDur = ApplyMarkerEndResizeSnap(clip.StartTime, _dragOp.InitialDuration + deltaSeconds);
                        if (MathF.Abs(newDur - clip.DurationSeconds) > 0.005f)
                            _history.Execute(new UpdateAudioClipCommand(_project, _dragOp.TrackId, clip with { DurationSeconds = newDur }));
                    }

                    break;
                }
            }
        }

        private void UpdateHoverCursor(Vector2 pos)
        {
            if (IsPlaybackLocked || _project is null || _compiled is null)
            {
                MouseDefaultCursorShape = CursorShape.Arrow;
                return;
            }

            if (pos.Y <= RulerHeight)
            {
                MouseDefaultCursorShape = TryHitTimelineMarker(pos.X) is not null
                    ? CursorShape.Move
                    : CursorShape.Arrow;
                return;
            }

            var rowIdx = (int)MathF.Floor((pos.Y - RulerHeight) / TrackRowHeight);
            if (rowIdx < 0 || rowIdx >= _rows.Count)
            {
                MouseDefaultCursorShape = CursorShape.Arrow;
                return;
            }

            var mouseX = pos.X;
            var hoverTime = MathF.Max(0f, mouseX / _pixelsPerSecond);
            var row = _rows[rowIdx];

            switch (row.Kind)
            {
                case SequencerRowKind.Character or SequencerRowKind.CharacterLayer when row.CompiledLayer is CompiledCharacterTimelineLayer singleLayer:
                {
                    var offsetPx = singleLayer.Layer.StartOffsetSeconds * _pixelsPerSecond;
                    var endPx = MathF.Max(offsetPx + 12f, singleLayer.EndTime * _pixelsPerSecond);
                    if (MathF.Abs(mouseX - offsetPx) <= 10f)
                        MouseDefaultCursorShape = CursorShape.Hsize;
                    else if (mouseX >= offsetPx && mouseX <= endPx)
                        MouseDefaultCursorShape = CursorShape.Move;
                    else
                        MouseDefaultCursorShape = CursorShape.Arrow;
                    return;
                }

                case SequencerRowKind.CharacterGroupHeader when row.CompiledCharacter is CompiledCharacterTrack groupCct:
                {
                    var startPx = groupCct.StartTime * _pixelsPerSecond;
                    var endPx = MathF.Max(startPx + 8f, groupCct.EndTime * _pixelsPerSecond);
                    MouseDefaultCursorShape = mouseX >= startPx - 10f && mouseX <= endPx
                        ? CursorShape.Move
                        : CursorShape.Arrow;
                    return;
                }

                case SequencerRowKind.CharacterCues when row.CompiledCharacter is CompiledCharacterTrack cuesCct:
                {
                    foreach (var cue in cuesCct.Track.StateCues.Reverse())
                    {
                        var cx = cue.StartTime * _pixelsPerSecond;
                        var pillW = EstimateCharacterCuePillWidth(cue);
                        if (mouseX >= cx - 8f && mouseX <= cx + pillW + 6f)
                        {
                            MouseDefaultCursorShape = CursorShape.Move;
                            return;
                        }
                    }

                    break;
                }

                case SequencerRowKind.CharacterExpressions when row.CompiledCharacter is CompiledCharacterTrack exprCct:
                {
                    foreach (var cue in exprCct.Track.ExpressionCues.Reverse())
                    {
                        var cx = cue.StartTime * _pixelsPerSecond;
                        var pillW = EstimateExpressionCuePillWidth(cue);
                        if (mouseX >= cx - 8f && mouseX <= cx + pillW + 6f)
                        {
                            MouseDefaultCursorShape = CursorShape.Move;
                            return;
                        }
                    }

                    break;
                }

                case SequencerRowKind.CharacterRagdoll when row.CompiledCharacter is CompiledCharacterTrack ragCct:
                {
                    var totalDur = _compiled?.TotalDuration ?? 0f;
                    var hitSpan = ragCct.Track.RagdollSpans.LastOrDefault(
                        s => hoverTime >= s.StartTime && hoverTime <= s.GetEffectiveEndTime(totalDur));
                    if (hitSpan is not null)
                    {
                        var rightEdgePx = hitSpan.GetEffectiveEndTime(totalDur) * _pixelsPerSecond;
                        MouseDefaultCursorShape = !hitSpan.HoldUntilEnd && MathF.Abs(mouseX - rightEdgePx) <= 9f
                            ? CursorShape.Hsize
                            : CursorShape.Move;
                        return;
                    }

                    break;
                }

                case SequencerRowKind.TransformCues:
                {
                    var cues = _project.GetTransformCues(row.TransformTargetKind, row.TrackId);
                    foreach (var cue in cues.Reverse())
                    {
                        var cx = cue.StartTime * _pixelsPerSecond;
                        var pillW = EstimateTransformCuePillWidth(cue);
                        if (mouseX >= cx - 8f && mouseX <= cx + pillW + 6f)
                        {
                            MouseDefaultCursorShape = CursorShape.Move;
                            return;
                        }
                    }

                    break;
                }

                case SequencerRowKind.PathSplines:
                {
                    var ownerKind = row.TransformTargetKind == SceneTransformCueTargetKind.Prop
                        ? PathSplineOwnerKind.Prop
                        : PathSplineOwnerKind.Character;
                    var splines = _project.GetPathSplines(ownerKind, row.TrackId);
                    var hitPath = splines.LastOrDefault(s => hoverTime >= s.StartTime && hoverTime <= s.EndTime);
                    if (hitPath is not null)
                    {
                        MouseDefaultCursorShape = MathF.Abs(mouseX - (hitPath.EndTime * _pixelsPerSecond)) <= 9f
                            ? CursorShape.Hsize
                            : CursorShape.Move;
                        return;
                    }

                    break;
                }

                case SequencerRowKind.SyncGroup:
                {
                    var hitSync = _project.SyncGroups.LastOrDefault(s => hoverTime >= s.StartTime && hoverTime <= s.EndTime);
                    if (hitSync is not null)
                    {
                        MouseDefaultCursorShape = MathF.Abs(mouseX - (hitSync.EndTime * _pixelsPerSecond)) <= 9f
                            ? CursorShape.Hsize
                            : CursorShape.Move;
                        return;
                    }

                    break;
                }

                case SequencerRowKind.SceneLight when row.SceneLight is SceneLight hoverLight:
                {
                    foreach (var cue in hoverLight.Cues.Reverse())
                    {
                        var cx = cue.StartTime * _pixelsPerSecond;
                        var pillW = EstimateLightCuePillWidth(cue);
                        if (mouseX >= cx - 8f && mouseX <= cx + pillW + 6f)
                        {
                            MouseDefaultCursorShape = CursorShape.Move;
                            return;
                        }
                    }

                    break;
                }

                case SequencerRowKind.Camera:
                {
                    var hitShot = _project.CameraTrack.Shots.LastOrDefault(s => hoverTime >= s.StartTime && hoverTime <= s.EndTime);
                    if (hitShot is not null)
                    {
                        MouseDefaultCursorShape = MathF.Abs(mouseX - (hitShot.EndTime * _pixelsPerSecond)) <= 9f
                            ? CursorShape.Hsize
                            : CursorShape.Move;
                        return;
                    }

                    break;
                }

                case SequencerRowKind.Environment:
                {
                    foreach (var cue in _project.EnvironmentTrack.Cues.Reverse())
                    {
                        var cueStartPx = cue.StartTime * _pixelsPerSecond;
                        var cueEndPx = (cue.StartTime + MathF.Max(0.25f, cue.TransitionDurationSeconds)) * _pixelsPerSecond;
                        if (mouseX >= cueStartPx - 8f && mouseX <= cueEndPx + 6f)
                        {
                            MouseDefaultCursorShape = CursorShape.Move;
                            return;
                        }
                    }

                    break;
                }

                case SequencerRowKind.Audio when row.AudioTrack is AudioTrack audTrack:
                {
                    var hitClip = audTrack.Clips.LastOrDefault(c => hoverTime >= c.StartTime && hoverTime <= c.EndTime);
                    if (hitClip is not null)
                    {
                        MouseDefaultCursorShape = MathF.Abs(mouseX - (hitClip.EndTime * _pixelsPerSecond)) <= 9f
                            ? CursorShape.Hsize
                            : CursorShape.Move;
                        return;
                    }

                    break;
                }
            }

            MouseDefaultCursorShape = CursorShape.Arrow;
        }

        private enum DragMode
        {
            None,
            ScrubRuler,
            MoveCharacterOffset,
            MoveLayerOffset,
            MoveCharacterGroupOffset,
            MoveSyncGroup,
            ResizeSyncGroup,
            MoveCameraShot,
            ResizeCameraShot,
            MoveEnvironmentCue,
            MovePostFxKeyframe,
            MoveSceneLightCue,
            MoveCharacterStateCue,
            MoveCharacterExpressionCue,
            MoveCharacterRagdollSpan,
            ResizeCharacterRagdollSpan,
            MoveTransformCue,
            MovePathSpline,
            ResizePathSpline,
            MoveAudioClip,
            ResizeAudioClip,
            MoveTimelineMarker
        }

        private readonly record struct DragOperation(
            DragMode Mode,
            string TrackId,
            string ItemId,
            float StartMouseX,
            float InitialStart,
            float InitialDuration,
            SceneTransformCueTargetKind TransformTargetKind = SceneTransformCueTargetKind.Character);
    }
}
