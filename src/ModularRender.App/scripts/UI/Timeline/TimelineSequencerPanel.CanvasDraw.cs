using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class TimelineSequencerPanel
{
    private sealed partial class SequencerCanvas
    {
        public override void _Draw()
        {
            var font = ThemeDB.FallbackFont;
            var size = Size;
            var palette = WorkspaceThemeManager.CurrentPalette;

            // Background
            DrawRect(new Rect2(0, 0, size.X, size.Y), palette.CanvasBackground);

            // Time Ruler strip
            DrawRect(new Rect2(0, 0, size.X, RulerHeight), palette.TimelineRulerBg);
            DrawLine(new Vector2(0, RulerHeight), new Vector2(size.X, RulerHeight), palette.TimelineRulerBorder, 1f);

            var maxSeconds = (int)MathF.Ceiling(size.X / _pixelsPerSecond);
            for (var s = 0; s <= maxSeconds; s++)
            {
                var x = s * _pixelsPerSecond;
                DrawLine(new Vector2(x, RulerHeight - 10f), new Vector2(x, RulerHeight), palette.TimelineRulerTickMajor, 1f);
                DrawLine(new Vector2(x, RulerHeight), new Vector2(x, size.Y), palette.CanvasGridMinor, 1f);

                if (font is not null)
                {
                    DrawString(
                        font,
                        new Vector2(x + 4f, 18f),
                        string.Create(CultureInfo.InvariantCulture, $"{s}.0s"),
                        HorizontalAlignment.Left,
                        -1f,
                        12,
                        palette.TimelineRulerText);
                }

                var halfX = (s + 0.5f) * _pixelsPerSecond;
                if (halfX < size.X)
                    DrawLine(new Vector2(halfX, RulerHeight - 5f), new Vector2(halfX, RulerHeight), palette.TimelineRulerTickMinor, 1f);
            }

            if (_project is null || _compiled is null)
                return;

            // Draw each track row (subtle alternating row tinting)
            for (var r = 0; r < _rows.Count; r++)
            {
                var yTop = RulerHeight + (r * TrackRowHeight);
                var row = _rows[r];

                var rowTint = (r % 2 == 1) ? palette.TimelineRowOdd : palette.TimelineRowEven;
                if (rowTint.A > 0.001f)
                    DrawRect(new Rect2(0, yTop, size.X, TrackRowHeight), rowTint);

                var isHighlighted =
                    (row.Kind == SequencerRowKind.Character &&
                     string.Equals(row.TrackId, _activeCharTrackId, StringComparison.Ordinal)) ||
                    (row.Kind == SequencerRowKind.CharacterLayer &&
                     string.Equals(row.TrackId, _activeCharTrackId, StringComparison.Ordinal) &&
                     string.Equals(row.CompiledLayer?.Layer.LayerId, _activeLayerId, StringComparison.Ordinal));
                if (isHighlighted)
                    DrawRect(new Rect2(0, yTop, size.X, TrackRowHeight), palette.AccentSoft);

                DrawLine(new Vector2(0, yTop + TrackRowHeight), new Vector2(size.X, yTop + TrackRowHeight), palette.BorderSubtle, 1f);

                switch (row.Kind)
                {
                    case SequencerRowKind.Character when row.CompiledCharacter is CompiledCharacterTrack cct && row.CompiledLayer is CompiledCharacterTimelineLayer singleLayer:
                        DrawCharacterLayerLane(font, cct, singleLayer, yTop);
                        DrawTransformCueAlignmentTicks(cct.Track.TransformCues, yTop);
                        DrawContactImpactMarkers(font, cct.Track.TrackId, yTop);
                        break;

                    case SequencerRowKind.CharacterGroupHeader when row.CompiledCharacter is CompiledCharacterTrack groupCct:
                        DrawCharacterGroupSummaryLane(font, groupCct, yTop);
                        DrawTransformCueAlignmentTicks(groupCct.Track.TransformCues, yTop);
                        DrawContactImpactMarkers(font, groupCct.Track.TrackId, yTop);
                        break;

                    case SequencerRowKind.CharacterLayer when row.CompiledCharacter is CompiledCharacterTrack layerCct && row.CompiledLayer is CompiledCharacterTimelineLayer compiledLayer:
                        DrawCharacterLayerLane(font, layerCct, compiledLayer, yTop);
                        DrawTransformCueAlignmentTicks(layerCct.Track.TransformCues, yTop);
                        break;

                    case SequencerRowKind.CharacterCues when row.CompiledCharacter is CompiledCharacterTrack cuesCct:
                        DrawCharacterCuesLane(font, cuesCct, yTop, size.X);
                        break;

                    case SequencerRowKind.CharacterExpressions when row.CompiledCharacter is CompiledCharacterTrack exprCct:
                        DrawCharacterExpressionsLane(font, exprCct, yTop, size.X);
                        break;

                    case SequencerRowKind.CharacterRagdoll when row.CompiledCharacter is CompiledCharacterTrack ragCct:
                        DrawCharacterRagdollLane(font, ragCct, yTop, size.X);
                        break;

                    case SequencerRowKind.TransformCues:
                        DrawTransformCuesLane(font, row.TransformTargetKind, row.TrackId, yTop, size.X);
                        break;

                    case SequencerRowKind.PathSplines:
                        DrawPathSplinesLane(font, row.TransformTargetKind, row.TrackId, yTop, size.X);
                        break;

                    case SequencerRowKind.SyncGroup:
                        DrawSyncGroupLane(font, _project.SyncGroups, yTop);
                        break;

                    case SequencerRowKind.SceneProp when row.SceneProp is SceneProp prop:
                        DrawPropSummaryLane(font, prop, yTop, size.X);
                        DrawTransformCueAlignmentTicks(prop.TransformCues, yTop);
                        break;

                    case SequencerRowKind.SceneScenery when row.SceneScenery is SceneScenery scenery:
                        DrawScenerySummaryLane(font, scenery, yTop, size.X);
                        DrawTransformCueAlignmentTicks(scenery.TransformCues, yTop);
                        break;

                    case SequencerRowKind.SceneLight when row.SceneLight is SceneLight light:
                        DrawLightLane(font, light, yTop, size.X);
                        DrawTransformCueAlignmentTicks(light.TransformCues, yTop);
                        break;

                    case SequencerRowKind.Camera:
                        DrawCameraLane(font, _project.CameraTrack, yTop);
                        break;

                    case SequencerRowKind.Environment:
                        DrawEnvironmentLane(font, _project.EnvironmentTrack, yTop, size.X);
                        break;

                    case SequencerRowKind.Audio when row.AudioTrack is AudioTrack audTrack:
                        DrawAudioLane(font, audTrack, yTop);
                        break;
                }
            }

            // End-of-scene marker
            if (_compiled.TotalDuration > 0f)
            {
                var endX = _compiled.TotalDuration * _pixelsPerSecond;
                DrawLine(new Vector2(endX, 0f), new Vector2(endX, size.Y), palette.TimelineEndMarker, 1.5f);
            }

            // Named Timeline Markers / Beat Bookmarks (vertical guidelines + ruler flag pins)
            DrawTimelineMarkers(font, size);

            // Active snap-to-marker highlight guide during drag/resize/drop
            if (_activeSnapGuideTime is float snapTime)
            {
                var snapX = snapTime * _pixelsPerSecond;
                DrawLine(new Vector2(snapX, 0f), new Vector2(snapX, size.Y), palette.TimelineSelectionBorder, 2f);
            }

            // Live animation drag-and-drop highlight on target row
            if (_hasAnimDropPreview)
            {
                var dropX = _dropPreviewTime * _pixelsPerSecond;
                if (_dropPreviewRowIdx >= 0 && _dropPreviewRowIdx < _rows.Count)
                {
                    var yTop = RulerHeight + (_dropPreviewRowIdx * TrackRowHeight);
                    DrawRect(new Rect2(0f, yTop, size.X, TrackRowHeight), palette.TimelineDropFill);
                    DrawRect(new Rect2(1f, yTop + 1f, size.X - 2f, TrackRowHeight - 2f), palette.TimelineDropBorder, filled: false, width: 2f);
                    DrawLine(new Vector2(dropX, yTop), new Vector2(dropX, yTop + TrackRowHeight), palette.TimelineDropBorder, 2.5f);

                    if (font is not null && !string.IsNullOrEmpty(_dropPreviewLabel))
                    {
                        var badgeW = MathF.Min(size.X - 12f, MathF.Max(140f, (_dropPreviewLabel.Length * 6.8f) + 16f));
                        var badgeX = Math.Clamp(dropX + 6f, 4f, MathF.Max(4f, size.X - badgeW - 4f));
                        DrawRect(new Rect2(badgeX, yTop + 6f, badgeW, TrackRowHeight - 12f), palette.HudOverlayBg);
                        DrawRect(new Rect2(badgeX, yTop + 6f, badgeW, TrackRowHeight - 12f), palette.TimelineDropBorder, filled: false, width: 1f);
                        DrawString(
                            font,
                            new Vector2(badgeX + 6f, yTop + 23f),
                            _dropPreviewLabel,
                            HorizontalAlignment.Left,
                            badgeW - 10f,
                            11,
                            palette.TextPrimary);
                    }
                }
            }

            // Playhead vertical line + triangle cap
            var playX = _playheadTime * _pixelsPerSecond;
            DrawLine(new Vector2(playX, 0f), new Vector2(playX, size.Y), palette.TimelinePlayhead, 2f);
            DrawColoredPolygon(
                [
                    new Vector2(playX - 6f, 0f),
                    new Vector2(playX + 6f, 0f),
                    new Vector2(playX, 10f)
                ],
                palette.TimelinePlayhead);
        }

        private void DrawCharacterGroupSummaryLane(Font? font, CompiledCharacterTrack cct, float yTop)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var isSelectedGroup = _selection.Kind == SequencerSelectionKind.CharacterTrack &&
                                  string.Equals(_selection.TrackId, cct.Track.TrackId, StringComparison.Ordinal);
            var startX = cct.StartTime * _pixelsPerSecond;
            var endX = cct.EndTime * _pixelsPerSecond;
            var width = MathF.Max(8f, endX - startX);
            var barRect = new Rect2(startX, yTop + 10f, width, TrackRowHeight - 20f);
            DrawRect(barRect, new Color(palette.AccentPrimary.R, palette.AccentPrimary.G, palette.AccentPrimary.B, isSelectedGroup ? 0.42f : 0.22f));
            DrawRect(barRect, isSelectedGroup ? palette.AccentHover : palette.BorderStrong, filled: false, width: isSelectedGroup ? 2f : 1f);

            // Highlight any BODY_PART_CONFLICT intervals on the group summary bar.
            foreach (var conflict in cct.BodyPartConflicts)
            {
                var cx0 = conflict.StartTime * _pixelsPerSecond;
                var cw = MathF.Max(4f, (conflict.EndTime - conflict.StartTime) * _pixelsPerSecond);
                DrawRect(new Rect2(cx0, yTop + 10f, cw, TrackRowHeight - 20f), new Color(palette.SeverityWarning.R, palette.SeverityWarning.G, palette.SeverityWarning.B, 0.45f));
            }

            if (font is not null && width > 40f)
            {
                var conflictSuffix = cct.BodyPartConflicts.Count > 0
                    ? $" | {cct.BodyPartConflicts.Count} overlap(s)"
                    : string.Empty;
                DrawString(
                    font,
                    new Vector2(startX + 6f, yTop + 24f),
                    $"{cct.Layers.Count} Layers (T0 highest){conflictSuffix}",
                    HorizontalAlignment.Left,
                    width - 10f,
                    11,
                    palette.TextSecondary);
            }
        }

        private void DrawCharacterLayerLane(
            Font? font,
            CompiledCharacterTrack cct,
            CompiledCharacterTimelineLayer compiledLayer,
            float yTop)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var layer = compiledLayer.Layer;
            var offset = layer.StartOffsetSeconds;
            var offsetPx = offset * _pixelsPerSecond;
            var dimmed = cct.Track.Muted || !cct.Track.Visible || layer.Muted;

            // Start-offset drag handle bar
            DrawRect(new Rect2(offsetPx - 2f, yTop + 4f, 4f, TrackRowHeight - 8f), palette.SeverityWarning);

            var segments = compiledLayer.CompiledGraphTrack.Segments;
            for (var i = 0; i < segments.Count; i++)
            {
                var seg = segments[i];
                var x0 = (offset + seg.StartTime) * _pixelsPerSecond;
                var w = MathF.Max(4f, seg.Duration * _pixelsPerSecond);
                var rect = new Rect2(x0, yTop + 4f, w, TrackRowHeight - 8f);

                var fill = GetSegmentFillColor(seg, dimmed, palette);
                DrawRect(rect, fill);
                DrawRect(rect, palette.IsLight ? fill.Darkened(0.22f) : fill.Lightened(0.32f), filled: false, width: 1f);

                if (font is not null && w > 28f)
                {
                    var name = _library.TryGetAnimation(seg.AnimationId, out var anim) && anim is not null
                        ? anim.EffectiveDisplayName
                        : seg.AnimationId;
                    var tag = seg.Role switch
                    {
                        ClipRole.Enter => "[In] ",
                        ClipRole.Exit => "[Out] ",
                        ClipRole.ReversedEnterExit => "[Rev] ",
                        _ => seg.IsBridgeSegment ? "[Brg] " : string.Empty
                    };
                    var maskSuffix = seg.AffectedBodyParts != BodyPartMask.FullBody
                        ? $" [{BodyPartMaskUtility.FormatDisplay(seg.AffectedBodyParts)}]"
                        : string.Empty;
                    DrawString(
                        font,
                        new Vector2(x0 + 5f, yTop + 24f),
                        $"{tag}{name}{maskSuffix}",
                        HorizontalAlignment.Left,
                        w - 8f,
                        12,
                        GetClipTextColor(palette));
                }
            }

            // Crossfade windows highlighted along top edge
            foreach (var fade in compiledLayer.CompiledGraphTrack.Crossfades)
            {
                var fx0 = (offset + fade.StartTime) * _pixelsPerSecond;
                var fw = MathF.Max(2f, fade.Duration * _pixelsPerSecond);
                DrawRect(new Rect2(fx0, yTop + 4f, fw, 5f), palette.TimelineCrossfadeBar);
            }

            // Warning bottom stripe on lower-priority overridden conflict intervals
            foreach (var conflict in cct.BodyPartConflicts)
            {
                if (conflict.LowerPriorityIndex != compiledLayer.PriorityIndex)
                    continue;

                var cx0 = conflict.StartTime * _pixelsPerSecond;
                var cw = MathF.Max(4f, (conflict.EndTime - conflict.StartTime) * _pixelsPerSecond);
                DrawRect(new Rect2(cx0, yTop + TrackRowHeight - 8f, cw, 4f), palette.SeverityWarning);
            }
        }

        private void DrawSyncGroupLane(Font? font, IReadOnlyList<MultiCharacterSyncGroup> syncGroups, float yTop)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            foreach (var sync in syncGroups)
            {
                var x0 = sync.StartTime * _pixelsPerSecond;
                var w = MathF.Max(8f, sync.DurationSeconds * _pixelsPerSecond);
                var rect = new Rect2(x0, yTop + 4f, w, TrackRowHeight - 8f);
                var isSelected = _selection.Kind == SequencerSelectionKind.SyncGroup &&
                                 string.Equals(_selection.ItemId, sync.SyncId, StringComparison.Ordinal);

                var fill = new Color(palette.AccentPrimary.R * 0.65f, palette.AccentPrimary.G * 0.72f, palette.AccentPrimary.B * 0.85f, 0.85f);
                DrawRect(rect, fill);
                DrawRect(
                    rect,
                    isSelected ? palette.SeverityWarning : palette.AccentHover,
                    filled: false,
                    width: isSelected ? 2f : 1f);

                if (font is not null && w > 24f)
                {
                    var ikBadge = sync.EnableHandContactIk ? " [IK]" : string.Empty;
                    DrawString(
                        font,
                        new Vector2(x0 + 5f, yTop + 24f),
                        $"{sync.Label}{ikBadge}",
                        HorizontalAlignment.Left,
                        w - 10f,
                        12,
                        GetClipTextColor(palette));
                }
            }
        }

        private void DrawPropSummaryLane(Font? font, SceneProp prop, float yTop, float totalWidth)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            if (prop.Kind == ScenePropKind.ParticleEmitter)
            {
                var ps = prop.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes);
                var xStart = MathF.Max(0f, ps.StartTimeSeconds * _pixelsPerSecond);
                var xEnd = ps.EndTimeSeconds is float endT
                    ? MathF.Min(totalWidth, MathF.Max(xStart + 8f, endT * _pixelsPerSecond))
                    : totalWidth;
                var spanRect = new Rect2(xStart, yTop + 6f, MathF.Max(6f, xEnd - xStart), TrackRowHeight - 12f);
                var barFill = prop.Visible
                    ? new Color(ps.StartColor.R * 0.65f, ps.StartColor.G * 0.65f, ps.StartColor.B * 0.65f, 0.42f)
                    : new Color(palette.SurfaceElevated.R, palette.SurfaceElevated.G, palette.SurfaceElevated.B, 0.25f);
                var barBorder = prop.Visible
                    ? new Color(ps.StartColor.R, ps.StartColor.G, ps.StartColor.B, 0.78f)
                    : palette.BorderSubtle;
                DrawRect(spanRect, barFill);
                DrawRect(spanRect, barBorder, filled: false, width: 1.2f);

                if (font is not null)
                {
                    var rangeStr = ps.EndTimeSeconds is float endSec
                        ? $"{ps.StartTimeSeconds:0.0}s–{endSec:0.0}s"
                        : $"{ps.StartTimeSeconds:0.0}s–∞";
                    var summary = $"VFX {ps.Preset} · {ps.ParticleCount}p · {rangeStr} · Seed {ps.Seed}";
                    DrawString(
                        font,
                        new Vector2(xStart + 8f, yTop + 24f),
                        summary,
                        HorizontalAlignment.Left,
                        MathF.Max(20f, spanRect.Size.X - 14f),
                        11,
                        palette.TextPrimary);
                }

                return;
            }

            var rect = new Rect2(0, yTop + 8f, totalWidth, TrackRowHeight - 16f);
            var fill = prop.Visible
                ? new Color(prop.Color.R * 0.55f, prop.Color.G * 0.55f, prop.Color.B * 0.55f, 0.35f)
                : new Color(palette.SurfaceElevated.R, palette.SurfaceElevated.G, palette.SurfaceElevated.B, 0.25f);
            DrawRect(rect, fill);

            if (font is not null)
            {
                var anchorSummary = prop.Anchors.FirstOrDefault() is PropAnchor a
                    ? $"Anchor '{a.Label}' @ ({prop.Transform.Position.X:0.0}, {prop.Transform.Position.Z:0.0}) yaw {prop.Transform.YawDegrees:0}deg" +
                      (a.SeatHeightMeters is float sh ? $" | Seat {sh:0.00}m" : string.Empty)
                    : $"{prop.Kind}";
                DrawString(
                    font,
                    new Vector2(8f, yTop + 24f),
                    anchorSummary,
                    HorizontalAlignment.Left,
                    totalWidth - 16f,
                    11,
                    palette.TextSecondary);
            }
        }

        private void DrawScenerySummaryLane(Font? font, SceneScenery scenery, float yTop, float totalWidth)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var rect = new Rect2(0, yTop + 8f, totalWidth, TrackRowHeight - 16f);
            var fill = scenery.Visible
                ? palette.TimelineLaneTintScenery
                : new Color(palette.SurfaceElevated.R, palette.SurfaceElevated.G, palette.SurfaceElevated.B, 0.25f);
            DrawRect(rect, fill);

            if (font is not null)
            {
                var fileName = System.IO.Path.GetFileName(scenery.AssetPath);
                var floorTag = scenery.HideReferenceFloor ? " | Floor Hidden" : string.Empty;
                var summary = $"glTF '{fileName}' @ ({scenery.Transform.Position.X:0.0}, {scenery.Transform.Position.Y:0.0}, {scenery.Transform.Position.Z:0.0}) yaw {scenery.Transform.YawDegrees:0}deg | {scenery.Transform.Scale:0.00}x{floorTag}";
                DrawString(
                    font,
                    new Vector2(8f, yTop + 24f),
                    summary,
                    HorizontalAlignment.Left,
                    totalWidth - 16f,
                    11,
                    palette.TextSecondary);
            }
        }

        private void DrawLightLane(Font? font, SceneLight light, float yTop, float totalWidth)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var rect = new Rect2(0, yTop + 7f, totalWidth, TrackRowHeight - 14f);
            var tint = new Color(light.Color.R, light.Color.G, light.Color.B, light.Enabled ? 0.16f : 0.06f);
            DrawRect(rect, tint);

            if (font is not null)
            {
                var summary = $"{light.Kind} · E:{light.Energy:0.0} · R:{light.Range:0.0}m{(light.CastShadows ? " · Shadows" : string.Empty)}";
                DrawString(
                    font,
                    new Vector2(8f, yTop + 24f),
                    summary,
                    HorizontalAlignment.Left,
                    totalWidth - 16f,
                    11,
                    palette.TextMuted);
            }

            foreach (var cue in light.Cues)
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillW = EstimateLightCuePillWidth(cue);
                var isSelected = _selection.Kind == SequencerSelectionKind.SceneLightCue &&
                                 string.Equals(_selection.TrackId, light.LightId, StringComparison.Ordinal) &&
                                 string.Equals(_selection.ItemId, cue.CueId, StringComparison.Ordinal);

                if (cue.TransitionSeconds > 1e-4f)
                {
                    var rampW = cue.TransitionSeconds * _pixelsPerSecond;
                    var rampCol = cue.Color is SceneColor cc
                        ? new Color(cc.R, cc.G, cc.B, 0.25f)
                        : new Color(light.Color.R, light.Color.G, light.Color.B, 0.22f);
                    DrawRect(new Rect2(cx, yTop + 8f, rampW, TrackRowHeight - 16f), rampCol);
                }

                var swatch = cue.Color ?? light.Color;
                var fillCol = new Color(
                    MathF.Max(0.22f, swatch.R * 0.72f),
                    MathF.Max(0.22f, swatch.G * 0.72f),
                    MathF.Max(0.22f, swatch.B * 0.72f),
                    cue.Enabled == false ? 0.45f : 0.92f);
                var pillRect = new Rect2(cx, yTop + 6f, pillW, TrackRowHeight - 12f);
                DrawRect(pillRect, fillCol);
                DrawRect(
                    pillRect,
                    isSelected ? palette.TimelineSelectionBorder : palette.BorderStrong,
                    filled: false,
                    width: isSelected ? 2f : 1f);

                if (font is not null)
                {
                    DrawString(
                        font,
                        new Vector2(cx + 6f, yTop + 23f),
                        cue.EffectiveLabel,
                        HorizontalAlignment.Left,
                        pillW - 10f,
                        11,
                        GetClipTextColor(palette));
                }
            }
        }

        private void DrawCameraLane(Font? font, CameraTrack camTrack, float yTop)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            foreach (var shot in camTrack.Shots)
            {
                var x0 = shot.StartTime * _pixelsPerSecond;
                var w = MathF.Max(6f, shot.DurationSeconds * _pixelsPerSecond);
                var rect = new Rect2(x0, yTop + 4f, w, TrackRowHeight - 8f);
                var isSelected = _selection.Kind == SequencerSelectionKind.CameraShot &&
                                 string.Equals(_selection.ItemId, shot.ShotId, StringComparison.Ordinal);

                var baseCol = camTrack.Enabled
                    ? palette.TimelineClipCamera
                    : palette.TimelineClipCameraDisabled;
                DrawRect(rect, baseCol);
                DrawRect(
                    rect,
                    isSelected ? palette.TimelineSelectionBorder : (palette.IsLight ? baseCol.Darkened(0.24f) : baseCol.Lightened(0.30f)),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                if (font is not null && w > 24f)
                {
                    var boneBadge = shot.Preset == DirectorShotPreset.ManualKeyframes
                        ? $"KF:{shot.Keyframes.Count}"
                        : shot.TargetBone.ToString();
                    DrawString(
                        font,
                        new Vector2(x0 + 5f, yTop + 24f),
                        $"{shot.EffectiveLabel} [{boneBadge}]",
                        HorizontalAlignment.Left,
                        w - 10f,
                        12,
                        GetClipTextColor(palette));
                }

                // Draw diamond markers for manual keyframes
                if (shot.Preset == DirectorShotPreset.ManualKeyframes)
                {
                    foreach (var kf in shot.Keyframes)
                    {
                        var kx = (shot.StartTime + kf.LocalTimeSeconds) * _pixelsPerSecond;
                        var ky = yTop + (TrackRowHeight * 0.5f);
                        DrawColoredPolygon(
                            [
                                new Vector2(kx, ky - 5f),
                                new Vector2(kx + 5f, ky),
                                new Vector2(kx, ky + 5f),
                                new Vector2(kx - 5f, ky)
                            ],
                            palette.TimelineSelectionBorder);
                    }
                }
            }
        }

        private void DrawContactImpactMarkers(Font? font, string characterTrackId, float yTop)
        {
            var impacts = ContactImpactProvider?.Invoke();
            if (impacts is null || impacts.Count == 0)
                return;

            var palette = WorkspaceThemeManager.CurrentPalette;
            var lastLabelEndX = float.NegativeInfinity;
            for (var i = 0; i < impacts.Count; i++)
            {
                var evt = impacts[i];
                if (!string.Equals(evt.ReceiverTrackId, characterTrackId, StringComparison.Ordinal))
                    continue;

                var x = evt.TimeSeconds * _pixelsPerSecond;
                var color = evt.ReactionKind switch
                {
                    ContactReactionKind.Knockdown => palette.SeverityError,
                    ContactReactionKind.ActiveRecoil => palette.TimelineClipRagdoll,
                    _ => palette.SeverityWarning
                };

                // Vertical impact tick + top diamond badge on the character lane.
                DrawLine(new Vector2(x, yTop + 2f), new Vector2(x, yTop + TrackRowHeight - 2f), new Color(color.R, color.G, color.B, 0.60f), 1.5f);
                var cy = yTop + 8f;
                const float r = 5f;
                DrawColoredPolygon(
                    [
                        new Vector2(x, cy - r),
                        new Vector2(x + r, cy),
                        new Vector2(x, cy + r),
                        new Vector2(x - r, cy)
                    ],
                    color);

                if (font is not null && x > lastLabelEndX + 4f)
                {
                    var badge = evt.ReactionKind switch
                    {
                        ContactReactionKind.Knockdown => $"KO:{evt.ReceiverRegion}",
                        ContactReactionKind.ActiveRecoil => $"Hit:{evt.ReceiverRegion}",
                        _ => "Bump"
                    };
                    var badgeW = MathF.Max(34f, (badge.Length * 5.6f) + 6f);
                    DrawRect(new Rect2(x + 6f, yTop + 2f, badgeW, 13f), palette.HudOverlayBg);
                    DrawRect(new Rect2(x + 6f, yTop + 2f, badgeW, 13f), color, filled: false, width: 1f);
                    DrawString(
                        font,
                        new Vector2(x + 9f, yTop + 12f),
                        badge,
                        HorizontalAlignment.Left,
                        badgeW - 4f,
                        10,
                        color);
                    lastLabelEndX = x + 6f + badgeW;
                }
            }
        }

        private void DrawTransformCueAlignmentTicks(IReadOnlyList<SceneTransformCue>? cues, float yTop)
        {
            if (cues is null || cues.Count == 0)
                return;

            var palette = WorkspaceThemeManager.CurrentPalette;
            var tickColor = new Color(palette.SeverityInfo.R, palette.SeverityInfo.G, palette.SeverityInfo.B, 0.45f);
            var capColor = new Color(palette.SeverityInfo.R, palette.SeverityInfo.G, palette.SeverityInfo.B, 0.80f);
            for (var i = 0; i < cues.Count; i++)
            {
                var x = cues[i].StartTime * _pixelsPerSecond;
                DrawLine(new Vector2(x, yTop + 1f), new Vector2(x, yTop + TrackRowHeight - 1f), tickColor, 1.25f);
                DrawColoredPolygon(
                    [
                        new Vector2(x, yTop + TrackRowHeight - 5f),
                        new Vector2(x + 3.5f, yTop + TrackRowHeight - 1f),
                        new Vector2(x - 3.5f, yTop + TrackRowHeight - 1f)
                    ],
                    capColor);
            }
        }

        private void DrawTransformCuesLane(Font? font, SceneTransformCueTargetKind targetKind, string ownerId, float yTop, float totalWidth)
        {
            if (_project is null)
                return;

            var palette = WorkspaceThemeManager.CurrentPalette;
            DrawRect(new Rect2(0, yTop + 6f, totalWidth, TrackRowHeight - 12f), palette.TimelineLaneTintTransform);

            var midY = yTop + (TrackRowHeight * 0.5f);
            var cues = _project.GetTransformCues(targetKind, ownerId);
            foreach (var cue in cues)
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillW = EstimateTransformCuePillWidth(cue);
                var isSelected = _selection.Kind == SequencerSelectionKind.TransformCue &&
                                 _selection.TargetKind == targetKind &&
                                 string.Equals(_selection.TrackId, ownerId, StringComparison.Ordinal) &&
                                 string.Equals(_selection.ItemId, cue.CueId, StringComparison.Ordinal);

                var channelCount = (cue.HasMove ? 1 : 0) + (cue.HasRotate ? 1 : 0) + (cue.HasScale ? 1 : 0);
                var fill = channelCount > 1
                    ? palette.TimelineClipTransformMulti
                    : cue.HasMove
                        ? palette.TimelineClipTransformMove
                        : cue.HasRotate
                            ? palette.TimelineClipTransformRotate
                            : palette.TimelineClipTransformScale;

                var rect = new Rect2(cx, yTop + 5f, pillW, TrackRowHeight - 10f);
                DrawRect(rect, fill);
                DrawRect(
                    rect,
                    isSelected ? palette.TimelineSelectionBorder : (palette.IsLight ? fill.Darkened(0.24f) : fill.Lightened(0.36f)),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                DrawColoredPolygon(
                    [
                        new Vector2(cx, midY - 5f),
                        new Vector2(cx + 5f, midY),
                        new Vector2(cx, midY + 5f),
                        new Vector2(cx - 5f, midY)
                    ],
                    isSelected ? palette.TimelineSelectionBorder : palette.SeverityInfo);

                if (font is not null)
                {
                    DrawString(
                        font,
                        new Vector2(cx + 8f, yTop + 23f),
                        cue.EffectiveLabel,
                        HorizontalAlignment.Left,
                        pillW - 12f,
                        11,
                        GetClipTextColor(palette));
                }
            }
        }

        private void DrawPathSplinesLane(Font? font, SceneTransformCueTargetKind targetKind, string ownerId, float yTop, float totalWidth)
        {
            if (_project is null)
                return;

            var palette = WorkspaceThemeManager.CurrentPalette;
            var laneBase = targetKind == SceneTransformCueTargetKind.Prop
                ? palette.SeverityWarning
                : palette.SeveritySuccess;
            var laneColor = new Color(laneBase.R, laneBase.G, laneBase.B, 0.12f);
            DrawRect(new Rect2(0, yTop + 6f, totalWidth, TrackRowHeight - 12f), laneColor);

            var ownerKind = targetKind == SceneTransformCueTargetKind.Prop
                ? PathSplineOwnerKind.Prop
                : PathSplineOwnerKind.Character;
            var splines = _project.GetPathSplines(ownerKind, ownerId);

            foreach (var sp in splines)
            {
                var x0 = sp.StartTime * _pixelsPerSecond;
                var w = MathF.Max(18f, sp.DurationSeconds * _pixelsPerSecond);
                var isSelected = _selection.Kind == SequencerSelectionKind.PathSpline &&
                                 _selection.TargetKind == targetKind &&
                                 string.Equals(_selection.TrackId, ownerId, StringComparison.Ordinal) &&
                                 string.Equals(_selection.ItemId, sp.PathId, StringComparison.Ordinal);

                var baseFill = new Color(laneBase.R, laneBase.G, laneBase.B, sp.Enabled ? 0.86f : 0.35f);
                var rect = new Rect2(x0, yTop + 6f, w, TrackRowHeight - 12f);
                DrawRect(rect, baseFill);
                DrawRect(
                    rect,
                    isSelected ? palette.TimelineSelectionBorder : palette.BorderStrong,
                    filled: false,
                    width: isSelected ? 2f : 1f);

                // Right-edge resize handle accent
                var clipText = GetClipTextColor(palette);
                DrawRect(
                    new Rect2(rect.End.X - 4f, rect.Position.Y + 3f, 3f, rect.Size.Y - 6f),
                    new Color(clipText.R, clipText.G, clipText.B, 0.45f));

                if (font is not null && w > 28f)
                {
                    var curveTag = sp.CurveKind switch
                    {
                        PathSplineCurveKind.CubicBezier => "Bezier",
                        PathSplineCurveKind.Linear => "Linear",
                        _ => "Catmull"
                    };
                    var loopTag = sp.LoopMode switch
                    {
                        PathLoopMode.Loop => " ↻",
                        PathLoopMode.PingPong => " ⇄",
                        _ => string.Empty
                    };
                    var label = $"{sp.EffectiveLabel} ({curveTag} · {sp.Waypoints.Count}pt){loopTag}";
                    DrawString(
                        font,
                        new Vector2(x0 + 6f, yTop + 24f),
                        label,
                        HorizontalAlignment.Left,
                        w - 14f,
                        11,
                        GetClipTextColor(palette));
                }
            }
        }

        private void DrawCharacterExpressionsLane(Font? font, CompiledCharacterTrack cct, float yTop, float totalWidth)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var es = cct.Track.ExpressionSettings ?? new CharacterExpressionSettings();
            var stripCol = new Color(palette.AccentPrimary.R, palette.AccentPrimary.G, palette.AccentPrimary.B, 0.14f);
            DrawRect(new Rect2(0, yTop + 6f, totalWidth, TrackRowHeight - 12f), stripCol);

            // Show baseline auto-blink / default gaze / default expression summary on the left
            if (font is not null && es.HasActiveFeatures)
            {
                var tags = new List<string>(3);
                if (es.DefaultExpression != FacialExpressionPreset.Neutral)
                    tags.Add(CharacterExpressionCue.FormatPresetName(es.DefaultExpression));
                if (es.AutoBlinkEnabled)
                    tags.Add($"Auto-Blink ({es.BlinkIntervalSeconds:0.0}s)");
                if (es.DefaultLookAtMode != EyeLookAtTargetKind.None)
                    tags.Add($"Look: {CharacterExpressionCue.FormatLookAtKind(es.DefaultLookAtMode)}");

                if (tags.Count > 0)
                {
                    DrawString(
                        font,
                        new Vector2(8f, yTop + 24f),
                        string.Join(" · ", tags),
                        HorizontalAlignment.Left,
                        totalWidth - 16f,
                        11,
                        palette.TextMuted);
                }
            }

            var midY = yTop + (TrackRowHeight * 0.5f);
            foreach (var cue in cct.Track.ExpressionCues)
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillW = EstimateExpressionCuePillWidth(cue);
                var isSelected = _selection.Kind == SequencerSelectionKind.CharacterExpressionCue &&
                                 string.Equals(_selection.TrackId, cct.Track.TrackId, StringComparison.Ordinal) &&
                                 string.Equals(_selection.ItemId, cue.CueId, StringComparison.Ordinal);

                // Transition ramp preview behind the pill
                var transW = cue.TransitionSeconds * _pixelsPerSecond;
                if (transW > 2f)
                {
                    DrawRect(
                        new Rect2(cx, yTop + 5f, transW, 4f),
                        new Color(palette.AccentHover.R, palette.AccentHover.G, palette.AccentHover.B, 0.85f));
                }

                var fill = cue.Expression switch
                {
                    FacialExpressionPreset.Happy or FacialExpressionPreset.Relaxed => new Color(palette.SeveritySuccess.R, palette.SeveritySuccess.G, palette.SeveritySuccess.B, 0.90f),
                    FacialExpressionPreset.Angry => new Color(palette.SeverityError.R, palette.SeverityError.G, palette.SeverityError.B, 0.90f),
                    FacialExpressionPreset.Sad => new Color(palette.SeverityInfo.R, palette.SeverityInfo.G, palette.SeverityInfo.B, 0.90f),
                    FacialExpressionPreset.Surprised => new Color(palette.SeverityWarning.R, palette.SeverityWarning.G, palette.SeverityWarning.B, 0.90f),
                    _ => palette.AccentPrimary
                };

                var rect = new Rect2(cx, yTop + 5f, pillW, TrackRowHeight - 10f);
                DrawRect(rect, fill);
                DrawRect(
                    rect,
                    isSelected ? palette.TimelineSelectionBorder : (palette.IsLight ? fill.Darkened(0.24f) : fill.Lightened(0.32f)),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                DrawColoredPolygon(
                    [
                        new Vector2(cx, midY - 5f),
                        new Vector2(cx + 5f, midY),
                        new Vector2(cx, midY + 5f),
                        new Vector2(cx - 5f, midY)
                    ],
                    isSelected ? palette.TimelineSelectionBorder : GetClipTextColor(palette));

                if (font is not null)
                {
                    DrawString(
                        font,
                        new Vector2(cx + 8f, yTop + 23f),
                        cue.EffectiveLabel,
                        HorizontalAlignment.Left,
                        pillW - 12f,
                        11,
                        GetClipTextColor(palette));
                }
            }
        }

        private void DrawCharacterCuesLane(Font? font, CompiledCharacterTrack cct, float yTop, float totalWidth)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            DrawRect(new Rect2(0, yTop + 6f, totalWidth, TrackRowHeight - 12f), palette.TimelineLaneTintCues);

            var midY = yTop + (TrackRowHeight * 0.5f);
            foreach (var cue in cct.Track.StateCues)
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillW = EstimateCharacterCuePillWidth(cue);
                var isSelected = _selection.Kind == SequencerSelectionKind.CharacterStateCue &&
                                 string.Equals(_selection.TrackId, cct.Track.TrackId, StringComparison.Ordinal) &&
                                 string.Equals(_selection.ItemId, cue.CueId, StringComparison.Ordinal);

                var fill = cue.HasMeshOverrides && cue.HasPhysicsOverrides
                    ? palette.TimelineClipCueBoth
                    : cue.HasPhysicsOverrides
                        ? palette.TimelineClipCuePhysics
                        : palette.TimelineClipCueMesh;

                var rect = new Rect2(cx, yTop + 5f, pillW, TrackRowHeight - 10f);
                DrawRect(rect, fill);
                DrawRect(
                    rect,
                    isSelected ? palette.TimelineSelectionBorder : (palette.IsLight ? fill.Darkened(0.24f) : fill.Lightened(0.36f)),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                // Diamond anchor at exact StartTime
                DrawColoredPolygon(
                    [
                        new Vector2(cx, midY - 5f),
                        new Vector2(cx + 5f, midY),
                        new Vector2(cx, midY + 5f),
                        new Vector2(cx - 5f, midY)
                    ],
                    isSelected ? palette.TimelineSelectionBorder : palette.TimelineHeaderTextParts);

                if (font is not null)
                {
                    DrawString(
                        font,
                        new Vector2(cx + 8f, yTop + 23f),
                        cue.EffectiveLabel,
                        HorizontalAlignment.Left,
                        pillW - 12f,
                        11,
                        GetClipTextColor(palette));
                }
            }
        }

        private void DrawCharacterRagdollLane(Font? font, CompiledCharacterTrack cct, float yTop, float totalWidth)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            DrawRect(new Rect2(0, yTop + 6f, totalWidth, TrackRowHeight - 12f), palette.TimelineLaneTintRagdoll);

            var totalDur = _compiled?.TotalDuration ?? 0f;
            foreach (var span in cct.Track.RagdollSpans)
            {
                var effEnd = span.GetEffectiveEndTime(totalDur);
                var x0 = span.StartTime * _pixelsPerSecond;
                var w = MathF.Max(10f, (effEnd - span.StartTime) * _pixelsPerSecond);
                var rect = new Rect2(x0, yTop + 4f, w, TrackRowHeight - 8f);

                var isSelected = _selection.Kind == SequencerSelectionKind.CharacterRagdollSpan &&
                                 string.Equals(_selection.TrackId, cct.Track.TrackId, StringComparison.Ordinal) &&
                                 string.Equals(_selection.ItemId, span.SpanId, StringComparison.Ordinal);

                var fill = span.Enabled
                    ? palette.TimelineClipRagdoll
                    : palette.TimelineClipRagdollDisabled;
                DrawRect(rect, fill);

                // Visual recovery blend-out tail on bounded spans
                if (span.Enabled && !span.HoldUntilEnd && span.BlendOutSeconds > 1e-4f)
                {
                    var effBlend = MathF.Min(span.BlendOutSeconds, (effEnd - span.StartTime) * 0.85f);
                    var bw = MathF.Min(w, effBlend * _pixelsPerSecond);
                    if (bw > 3f)
                    {
                        var blendRect = new Rect2(rect.End.X - bw, rect.Position.Y, bw, rect.Size.Y);
                        DrawRect(blendRect, new Color(palette.SeverityWarning.R, palette.SeverityWarning.G, palette.SeverityWarning.B, 0.38f));
                        DrawLine(
                            new Vector2(blendRect.Position.X, blendRect.Position.Y),
                            new Vector2(blendRect.End.X, blendRect.End.Y),
                            palette.TimelineSelectionBorder,
                            1.5f);
                    }
                }

                DrawRect(
                    rect,
                    isSelected ? palette.TimelineSelectionBorder : (palette.IsLight ? fill.Darkened(0.24f) : fill.Lightened(0.36f)),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                if (font is not null && w > 24f)
                {
                    var badge = span.HoldUntilEnd ? " [-> End]" : string.Empty;
                    var imp = span.ImpulseVelocity;
                    var impLenSq = (imp.X * imp.X) + (imp.Y * imp.Y) + (imp.Z * imp.Z);
                    if (impLenSq > 1e-4f)
                        badge += " [Impulse]";
                    else if (span.MuscleStiffness > 1e-3f)
                        badge += " [Active]";
                    if (!span.Enabled)
                        badge += " [Off]";

                    DrawString(
                        font,
                        new Vector2(x0 + 6f, yTop + 24f),
                        $"{span.EffectiveLabel}{badge}",
                        HorizontalAlignment.Left,
                        w - 10f,
                        12,
                        GetClipTextColor(palette));
                }
            }
        }

        private void DrawEnvironmentLane(Font? font, EnvironmentTrack envTrack, float yTop, float totalWidth)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var defInfo = LookbookPresetCatalog.Get(envTrack.DefaultPreset);
            var stripCol = defInfo.Tier == RenderTier.Stylized
                ? palette.TimelineLaneTintEnvStylized
                : palette.TimelineLaneTintEnvPbr;
            DrawRect(new Rect2(0, yTop + 6f, totalWidth, TrackRowHeight - 12f), stripCol);

            foreach (var cue in envTrack.Cues)
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var blendW = MathF.Max(14f, cue.TransitionDurationSeconds * _pixelsPerSecond);
                var isSelected = _selection.Kind == SequencerSelectionKind.EnvironmentCue &&
                                 string.Equals(_selection.ItemId, cue.CueId, StringComparison.Ordinal);

                var rect = new Rect2(cx, yTop + 5f, blendW, TrackRowHeight - 10f);
                var envFill = palette.TimelineClipEnvironment;
                DrawRect(rect, envFill);
                DrawRect(
                    rect,
                    isSelected ? palette.TimelineSelectionBorder : (palette.IsLight ? envFill.Darkened(0.24f) : envFill.Lightened(0.28f)),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                if (font is not null)
                {
                    DrawString(
                        font,
                        new Vector2(cx + 6f, yTop + 24f),
                        cue.EffectiveLabel,
                        HorizontalAlignment.Left,
                        -1f,
                        12,
                        GetClipTextColor(palette));
                }
            }

            // Draw Post-FX keyframe diamonds along the bottom edge of the Environment lane (Step 6.9)
            var postFxKfs = envTrack.PostFx?.Keyframes;
            if (postFxKfs is { Count: > 0 })
            {
                var cy = yTop + TrackRowHeight - 8f;
                for (var i = 0; i < postFxKfs.Count; i++)
                {
                    var kf = postFxKfs[i];
                    var kx = kf.TimeSeconds * _pixelsPerSecond;
                    var isSel = _selection.Kind == SequencerSelectionKind.EnvironmentDefault &&
                                string.Equals(_selection.ItemId, kf.KeyframeId, StringComparison.Ordinal);
                    var r = isSel ? 6.5f : 5.0f;
                    var col = isSel ? palette.TimelineSelectionBorder : new Color(0.98f, 0.74f, 0.26f);
                    Vector2[] pts =
                    [
                        new(kx, cy - r),
                        new(kx + r, cy),
                        new(kx, cy + r),
                        new(kx - r, cy)
                    ];
                    DrawColoredPolygon(pts, col);
                    DrawPolyline([pts[0], pts[1], pts[2], pts[3], pts[0]], palette.CanvasBackground, 1.0f);
                }
            }
        }

        private void DrawAudioLane(Font? font, AudioTrack audTrack, float yTop)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            foreach (var clip in audTrack.Clips)
            {
                var x0 = clip.StartTime * _pixelsPerSecond;
                var w = MathF.Max(8f, clip.DurationSeconds * _pixelsPerSecond);
                var rect = new Rect2(x0, yTop + 4f, w, TrackRowHeight - 8f);
                var isSelected = _selection.Kind == SequencerSelectionKind.AudioClip &&
                                 string.Equals(_selection.TrackId, audTrack.TrackId, StringComparison.Ordinal) &&
                                 string.Equals(_selection.ItemId, clip.ClipId, StringComparison.Ordinal);

                var fill = audTrack.Muted
                    ? palette.TimelineClipAudioMuted
                    : palette.TimelineClipAudio;
                DrawRect(rect, fill);

                // Render cached PCM waveform directly inside the audio clip bar
                Core.Audio.AudioWaveformData? waveform = null;
                var hasWaveform = WaveformProvider is not null &&
                                  WaveformProvider.TryGetWaveform(clip.AssetPath, out waveform) &&
                                  waveform is not null &&
                                  waveform.Buckets.Count > 0;
                if (hasWaveform && waveform is not null && w > 6f)
                    DrawClipWaveform(rect, clip, waveform, audTrack.Muted, palette);

                DrawRect(
                    rect,
                    isSelected ? palette.TimelineSelectionBorder : (palette.IsLight ? fill.Darkened(0.24f) : fill.Lightened(0.32f)),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                // Fade-in & fade-out envelope lines
                var fadeLineCol = new Color(GetClipTextColor(palette).R, GetClipTextColor(palette).G, GetClipTextColor(palette).B, 0.80f);
                var fadeInPx = MathF.Min(w, clip.FadeInSeconds * _pixelsPerSecond);
                if (fadeInPx > 2f)
                    DrawLine(new Vector2(x0, rect.End.Y), new Vector2(x0 + fadeInPx, rect.Position.Y), fadeLineCol, 1.5f);

                var fadeOutPx = MathF.Min(w, clip.FadeOutSeconds * _pixelsPerSecond);
                if (fadeOutPx > 2f)
                    DrawLine(new Vector2(rect.End.X - fadeOutPx, rect.Position.Y), new Vector2(rect.End.X, rect.End.Y), fadeLineCol, 1.5f);

                if (font is not null && w > 24f)
                {
                    if (hasWaveform)
                    {
                        var pillW = MathF.Min(w - 6f, MathF.Max(28f, (clip.Label.Length * 6.8f) + 10f));
                        DrawRect(
                            new Rect2(x0 + 3f, rect.Position.Y + 2f, pillW, 15f),
                            new Color(palette.BackgroundBase.R, palette.BackgroundBase.G, palette.BackgroundBase.B, 0.56f));
                    }

                    DrawString(
                        font,
                        new Vector2(x0 + 6f, hasWaveform ? rect.Position.Y + 13f : yTop + 24f),
                        clip.Label,
                        HorizontalAlignment.Left,
                        w - 10f,
                        11,
                        GetClipTextColor(palette));
                }
            }
        }

        private void DrawClipWaveform(
            Rect2 rect,
            AudioTrackClip clip,
            Core.Audio.AudioWaveformData waveform,
            bool muted,
            WorkspaceThemePalette palette)
        {
            var padX = 2f;
            var usableW = rect.Size.X - (padX * 2f);
            if (usableW <= 2f)
                return;

            var yMid = rect.Position.Y + (rect.Size.Y * 0.5f);
            var halfH = (rect.Size.Y * 0.5f) - 2.5f;
            if (halfH <= 1f)
                return;

            var baseAlpha = muted ? 0.28f : 0.62f;
            var rmsAlpha = muted ? 0.42f : 0.90f;
            var peakCol = new Color(GetClipTextColor(palette).R, GetClipTextColor(palette).G, GetClipTextColor(palette).B, baseAlpha);
            var rmsCol = new Color(GetClipTextColor(palette).R, GetClipTextColor(palette).G, GetClipTextColor(palette).B, rmsAlpha);
            var centerLineCol = new Color(GetClipTextColor(palette).R, GetClipTextColor(palette).G, GetClipTextColor(palette).B, 0.22f);

            DrawLine(new Vector2(rect.Position.X + padX, yMid), new Vector2(rect.End.X - padX, yMid), centerLineCol, 1f);

            const float stepPx = 2f;
            var volumeScale = Math.Clamp(clip.Volume, 0f, 2f);
            var duration = MathF.Max(1e-4f, clip.DurationSeconds);

            for (var dx = 0f; dx < usableW; dx += stepPx)
            {
                var localT0 = (dx / usableW) * duration;
                var localT1 = (MathF.Min(usableW, dx + stepPx) / usableW) * duration;
                var srcT0 = clip.TrimStartSeconds + localT0;
                var srcT1 = clip.TrimStartSeconds + localT1;

                var bucket = waveform.SampleRange(srcT0, srcT1);

                // Reflect fade-in/fade-out and volume gain visually
                var midLocalT = (localT0 + localT1) * 0.5f;
                var fadeGain = 1f;
                if (clip.FadeInSeconds > 1e-4f && midLocalT < clip.FadeInSeconds)
                    fadeGain *= Math.Clamp(midLocalT / clip.FadeInSeconds, 0f, 1f);
                if (clip.FadeOutSeconds > 1e-4f && midLocalT > duration - clip.FadeOutSeconds)
                    fadeGain *= Math.Clamp((duration - midLocalT) / clip.FadeOutSeconds, 0f, 1f);

                var gain = volumeScale * fadeGain;
                var peakTop = Math.Clamp(bucket.Max * gain, 0f, 1f) * halfH;
                var peakBot = Math.Clamp(-bucket.Min * gain, 0f, 1f) * halfH;
                var rmsH = Math.Clamp(bucket.Rms * gain, 0f, 1f) * halfH;

                var x = rect.Position.X + padX + dx + 0.5f;
                if (peakTop + peakBot > 0.6f)
                {
                    DrawLine(
                        new Vector2(x, yMid - MathF.Max(0.5f, peakTop)),
                        new Vector2(x, yMid + MathF.Max(0.5f, peakBot)),
                        peakCol,
                        1.4f);
                }

                if (rmsH > 0.6f)
                {
                    DrawLine(
                        new Vector2(x, yMid - rmsH),
                        new Vector2(x, yMid + rmsH),
                        rmsCol,
                        1.4f);
                }
            }
        }

        private void DrawTimelineMarkers(Font? font, Vector2 canvasSize)
        {
            if (_project is null || _project.TimelineMarkers.Count == 0)
                return;

            var palette = WorkspaceThemeManager.CurrentPalette;
            for (var i = 0; i < _project.TimelineMarkers.Count; i++)
            {
                var marker = _project.TimelineMarkers[i];
                var x = marker.TimeSeconds * _pixelsPerSecond;
                var isSelected = _selection.Kind == SequencerSelectionKind.TimelineMarker &&
                                 string.Equals(_selection.ItemId, marker.MarkerId, StringComparison.Ordinal);

                var mc = marker.EffectiveColor;
                var markerCol = new Color(mc.R, mc.G, mc.B, 1f);
                var guideCol = new Color(mc.R, mc.G, mc.B, isSelected ? 0.68f : 0.30f);

                // Full-height vertical marker guideline across all lanes
                DrawLine(new Vector2(x, RulerHeight), new Vector2(x, canvasSize.Y), guideCol, isSelected ? 1.8f : 1f);

                // Ruler flag stem + pin head
                DrawLine(new Vector2(x, 2f), new Vector2(x, RulerHeight), markerCol, isSelected ? 2f : 1.5f);

                var flagW = EstimateMarkerFlagWidth(marker);
                var flagRect = new Rect2(x, 2f, flagW, 15f);
                var flagFill = isSelected
                    ? markerCol
                    : new Color(mc.R, mc.G, mc.B, 0.85f);
                DrawRect(flagRect, flagFill);
                DrawRect(
                    flagRect,
                    isSelected ? palette.TimelineSelectionBorder : markerCol.Darkened(0.28f),
                    filled: false,
                    width: isSelected ? 1.8f : 1f);

                // Downward pointer notch on ruler bottom edge
                DrawColoredPolygon(
                    [
                        new Vector2(x - 4f, RulerHeight - 5f),
                        new Vector2(x + 4f, RulerHeight - 5f),
                        new Vector2(x, RulerHeight)
                    ],
                    markerCol);

                if (font is not null)
                {
                    var textCol = (mc.R * 0.299f + mc.G * 0.587f + mc.B * 0.114f) > 0.62f
                        ? new Color(0.08f, 0.09f, 0.11f, 1f)
                        : new Color(0.98f, 0.98f, 0.99f, 1f);
                    DrawString(
                        font,
                        new Vector2(x + 4f, 13f),
                        marker.EffectiveLabel,
                        HorizontalAlignment.Left,
                        flagW - 6f,
                        10,
                        textCol);
                }
            }
        }

        private static Color GetClipTextColor(WorkspaceThemePalette palette) =>
            palette.IsHighContrast ? palette.TextPrimary : palette.TextOnAccent;

        private static Color GetSegmentFillColor(CompiledSegment seg, bool dimmed, WorkspaceThemePalette palette)
        {
            var color = seg.IsBridgeSegment
                ? palette.TimelineClipBridge
                : seg.Role switch
                {
                    ClipRole.Enter => palette.TimelineClipEnter,
                    ClipRole.Exit or ClipRole.ReversedEnterExit => palette.TimelineClipExit,
                    _ => palette.TimelineClipMain
                };

            return dimmed ? color.Darkened(0.42f) : color;
        }
    }
}
