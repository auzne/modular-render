using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class TimelineSequencerPanel
{
    private void RebuildHeadersAndRows()
    {
        if (_project is null || _compiledTimeline is null)
            return;

        _suppressUiSignals = true;
        try
        {
            _activeCharSelector.Clear();
            _graphSelectorEntries.Clear();
            var selectedIdx = 0;

            for (var i = 0; i < _project.CharacterTracks.Count; i++)
            {
                var ct = _project.CharacterTracks[i];
                var layers = ct.EffectiveTimelines;
                if (layers.Count == 1)
                {
                    var layer = layers[0];
                    var entryIdx = _graphSelectorEntries.Count;
                    _activeCharSelector.AddItem(ct.DisplayName);
                    _graphSelectorEntries.Add((ct.TrackId, layer.LayerId));
                    if (string.Equals(ct.TrackId, _activeCharacterTrackId, StringComparison.Ordinal))
                        selectedIdx = entryIdx;
                }
                else
                {
                    for (var l = 0; l < layers.Count; l++)
                    {
                        var layer = layers[l];
                        var entryIdx = _graphSelectorEntries.Count;
                        _activeCharSelector.AddItem($"{ct.DisplayName} / T{l}: {layer.Name}");
                        _graphSelectorEntries.Add((ct.TrackId, layer.LayerId));
                        if (string.Equals(ct.TrackId, _activeCharacterTrackId, StringComparison.Ordinal) &&
                            string.Equals(layer.LayerId, _activeLayerId, StringComparison.Ordinal))
                        {
                            selectedIdx = entryIdx;
                        }
                    }
                }
            }

            if (_graphSelectorEntries.Count > 0)
                _activeCharSelector.Selected = selectedIdx;

            _cameraTrackToggle.ButtonPressed = _project.CameraTrack.Enabled;
        }
        finally
        {
            _suppressUiSignals = false;
        }

        // Preserve keyboard focus inside the timeline when rebuilding header buttons so pressing Delete/F2
        // right after clicking a track/row name continues to work instead of dropping focus to null.
        var hadFocusInHeaders = IsFocusInsideControl(_headersColumn);

        // Detach reusable corner time label before clearing header rows.
        if (_rulerCornerTimeLabel.GetParent() is Node parent)
            parent.RemoveChild(_rulerCornerTimeLabel);

        foreach (var child in _headersColumn.GetChildren())
        {
            _headersColumn.RemoveChild(child);
            child.QueueFree();
        }

        var palette = WorkspaceThemeManager.CurrentPalette;

        // Row 0: Ruler corner header
        var cornerCell = CreateHeaderCell(RulerHeight, palette.SurfaceHeader);
        cornerCell.AddChild(_rulerCornerTimeLabel);
        _headersColumn.AddChild(cornerCell);

        var rows = new List<SequencerRowDescriptor>();

        // Character Track Rows (Option A: compact single row for 1-layer characters, grouped header + T0/T1... rows for multi-layer)
        foreach (var compiledChar in _compiledTimeline.CharacterTracks)
        {
            var ct = compiledChar.Track;
            var isActiveChar = string.Equals(ct.TrackId, _activeCharacterTrackId, StringComparison.Ordinal);
            var isMultiLayer = compiledChar.Layers.Count > 1;
            var isSelectedCharHeader = IsSceneObjectSelected(SceneObjectKind.Character, ct.TrackId) &&
                                       (_selectedObjects.Count >= 2 || _selection.Kind == SequencerSelectionKind.CharacterTrack);
            var capturedTrackId = ct.TrackId;

            var charBg = isSelectedCharHeader
                ? palette.ButtonPressed
                : (isActiveChar && !isMultiLayer ? palette.ButtonPressed : palette.SurfacePanel);
            var charCell = CreateHeaderCell(TrackRowHeight, charBg);
            var rowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            charCell.AddChild(rowBox);

            var charLabelText = isMultiLayer
                ? (isSelectedCharHeader ? $"* {ct.DisplayName} ({compiledChar.Layers.Count}L)" : Loc.Format("timeline.character_layers_badge", ct.DisplayName, compiledChar.Layers.Count))
                : (isSelectedCharHeader || isActiveChar ? $"* {ct.DisplayName}" : ct.DisplayName);

            var selectBtn = new Button
            {
                Text = charLabelText,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = !isSelectedCharHeader && !(isActiveChar && !isMultiLayer),
                TooltipText = isMultiLayer
                    ? $"Select character '{ct.DisplayName}' ({compiledChar.Layers.Count} timeline layers — F2 to rename, Del to delete character and all layers)"
                    : $"Edit '{ct.DisplayName}' in Scene Flow Graph (Start +{ct.StartOffsetSeconds:0.00}s — F2 to rename, Del to delete)"
            };
            selectBtn.Pressed += () =>
            {
                if (IsMultiSelectModifierHeld())
                    ToggleObjectInSelection(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: capturedTrackId));
                else
                    SelectActiveCharacter(capturedTrackId, selectInInspector: true);
                _canvas.GrabFocus();
            };
            selectBtn.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                {
                    SelectActiveCharacter(capturedTrackId, selectInInspector: true);
                    _canvas.GrabFocus();
                    ShowCharacterHeaderContextMenu(capturedTrackId);
                    selectBtn.AcceptEvent();
                }
            };
            rowBox.AddChild(selectBtn);

            var addLayerBtn = new Button
            {
                Text = Loc.T("timeline.add_layer"),
                TooltipText = Loc.T("timeline.add_layer_tooltip"),
                CustomMinimumSize = new Vector2(30, 0)
            };
            addLayerBtn.Pressed += () => AppendTimelineLayer(capturedTrackId);
            rowBox.AddChild(addLayerBtn);

            var visBtn = new Button
            {
                Text = ct.Visible ? "V" : "-",
                TooltipText = Loc.T("timeline.toggle_visibility_tooltip"),
                CustomMinimumSize = new Vector2(26, 0)
            };
            visBtn.Pressed += () =>
            {
                if (_project?.TryGetCharacterTrack(capturedTrackId) is CharacterTrack cur)
                    _history.Execute(new UpdateCharacterTrackCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
            };
            rowBox.AddChild(visBtn);

            _headersColumn.AddChild(charCell);

            if (!isMultiLayer)
            {
                rows.Add(new SequencerRowDescriptor(
                    SequencerRowKind.Character,
                    ct.TrackId,
                    CompiledCharacter: compiledChar,
                    CompiledLayer: compiledChar.Layers[0]));
            }
            else
            {
                // Multi-layer character summary header row on canvas
                rows.Add(new SequencerRowDescriptor(
                    SequencerRowKind.CharacterGroupHeader,
                    ct.TrackId,
                    CompiledCharacter: compiledChar));

                // Stacked ordered timeline layer rows: Timeline 0 (highest priority) -> Timeline N-1 (lowest)
                for (var layerIdx = 0; layerIdx < compiledChar.Layers.Count; layerIdx++)
                {
                    var compiledLayer = compiledChar.Layers[layerIdx];
                    var layer = compiledLayer.Layer;
                    var isSelectedLayer = _selection.Kind == SequencerSelectionKind.CharacterLayer &&
                                          string.Equals(_selection.TrackId, ct.TrackId, StringComparison.Ordinal) &&
                                          string.Equals(_selection.ItemId, layer.LayerId, StringComparison.Ordinal);
                    var isActiveLayerGraph = isActiveChar && string.Equals(layer.LayerId, _activeLayerId, StringComparison.Ordinal);
                    var layerBg = isSelectedLayer ? palette.ButtonPressed : palette.SurfaceElevated;

                    var layerCell = CreateHeaderCell(TrackRowHeight, layerBg);
                    var layerRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                    layerCell.AddChild(layerRow);

                    var capturedLayerId = layer.LayerId;
                    var capturedLayerIdx = layerIdx;

                    var layerBtn = new Button
                    {
                        Text = isSelectedLayer
                            ? $"* T{layerIdx}: {layer.Name}"
                            : (isActiveLayerGraph ? $"> T{layerIdx}: {layer.Name}" : $"  T{layerIdx}: {layer.Name}"),
                        SizeFlagsHorizontal = SizeFlags.ExpandFill,
                        Alignment = HorizontalAlignment.Left,
                        ClipText = true,
                        Flat = !isSelectedLayer,
                        TooltipText = Loc.Format("timeline.layer_priority_tooltip", layerIdx, layerIdx == 0 ? Loc.T("timeline.layer_highest_suffix") : string.Empty)
                    };
                    layerBtn.Pressed += () =>
                    {
                        SelectActiveGraph(capturedTrackId, capturedLayerId, selectInInspector: true, inspectLayerInsteadOfCharacter: true);
                        _canvas.GrabFocus();
                    };
                    layerBtn.GuiInput += @event =>
                    {
                        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                        {
                            SelectActiveGraph(capturedTrackId, capturedLayerId, selectInInspector: true, inspectLayerInsteadOfCharacter: true);
                            _canvas.GrabFocus();
                            ShowLayerHeaderContextMenu(capturedTrackId, capturedLayerId, capturedLayerIdx, compiledChar.Layers.Count);
                            layerBtn.AcceptEvent();
                        }
                    };
                    layerRow.AddChild(layerBtn);

                    var upBtn = new Button
                    {
                        Text = "^",
                        Disabled = layerIdx == 0,
                        TooltipText = Loc.T("timeline.layer_up_tooltip"),
                        CustomMinimumSize = new Vector2(22, 0)
                    };
                    upBtn.Pressed += () =>
                    {
                        if (_project is not null && capturedLayerIdx > 0)
                            _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, capturedTrackId, capturedLayerIdx, capturedLayerIdx - 1), allowMerge: false);
                    };
                    layerRow.AddChild(upBtn);

                    var downBtn = new Button
                    {
                        Text = "v",
                        Disabled = layerIdx >= compiledChar.Layers.Count - 1,
                        TooltipText = Loc.T("timeline.layer_down_tooltip"),
                        CustomMinimumSize = new Vector2(22, 0)
                    };
                    downBtn.Pressed += () =>
                    {
                        if (_project is not null && capturedLayerIdx < compiledChar.Layers.Count - 1)
                            _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, capturedTrackId, capturedLayerIdx, capturedLayerIdx + 1), allowMerge: false);
                    };
                    layerRow.AddChild(downBtn);

                    var muteBtn = new Button
                    {
                        Text = "M",
                        ToggleMode = true,
                        ButtonPressed = layer.Muted,
                        TooltipText = Loc.T("timeline.layer_mute_tooltip"),
                        CustomMinimumSize = new Vector2(24, 0)
                    };
                    muteBtn.Toggled += muted =>
                    {
                        var currentLayer = _project?.TryGetTimelineLayer(capturedTrackId, capturedLayerId);
                        if (_project is not null && currentLayer is not null && currentLayer.Muted != muted)
                            _history.Execute(new UpdateCharacterTimelineLayerCommand(_project, capturedTrackId, currentLayer with { Muted = muted }), allowMerge: false);
                    };
                    layerRow.AddChild(muteBtn);

                    var removeBtn = new Button
                    {
                        Text = "x",
                        TooltipText = Loc.T("timeline.layer_remove_tooltip"),
                        CustomMinimumSize = new Vector2(22, 0)
                    };
                    removeBtn.Pressed += () =>
                    {
                        if (_project is not null)
                            _history.Execute(new RemoveCharacterTimelineLayerCommand(_project, capturedTrackId, capturedLayerId), allowMerge: false);
                    };
                    layerRow.AddChild(removeBtn);

                    _headersColumn.AddChild(layerCell);
                    rows.Add(new SequencerRowDescriptor(
                        SequencerRowKind.CharacterLayer,
                        ct.TrackId,
                        CompiledCharacter: compiledChar,
                        CompiledLayer: compiledLayer));
                }
            }

            // Compact Parts / Physics Cues sub-row (only shown when this character has 1+ timed cues)
            // Compact Facial Expression, Eye Look-At & Blink sub-row
            if (ct.ExpressionCues.Count > 0 || (ct.ExpressionSettings?.HasActiveFeatures ?? false))
            {
                var exprRowSelected = _selection.Kind == SequencerSelectionKind.CharacterExpressionCue &&
                                      string.Equals(_selection.TrackId, ct.TrackId, StringComparison.Ordinal);
                var exprCell = CreateHeaderCell(TrackRowHeight, exprRowSelected ? palette.ButtonPressed : palette.SurfaceElevated);
                var exprRowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                exprCell.AddChild(exprRowBox);

                var exprLbl = new Label
                {
                    Text = ct.ExpressionCues.Count > 0
                        ? Loc.Format("timeline.expression_row", ct.ExpressionCues.Count)
                        : Loc.T("timeline.expression_row_base"),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    ClipText = true
                };
                WorkspaceThemeManager.SetLabelColor(exprLbl, palette.AccentHover);
                exprRowBox.AddChild(exprLbl);

                var addExprMiniBtn = new Button
                {
                    Text = "+",
                    TooltipText = Loc.T("timeline.add_expression_tooltip"),
                    CustomMinimumSize = new Vector2(22, 0)
                };
                addExprMiniBtn.Pressed += () => AddCharacterExpressionCueAtTime(capturedTrackId, _playbackTime);
                exprRowBox.AddChild(addExprMiniBtn);

                _headersColumn.AddChild(exprCell);
                rows.Add(new SequencerRowDescriptor(
                    SequencerRowKind.CharacterExpressions,
                    ct.TrackId,
                    CompiledCharacter: compiledChar));
            }

            if (ct.StateCues.Count > 0)
            {
                var cueRowSelected = _selection.Kind == SequencerSelectionKind.CharacterStateCue &&
                                     string.Equals(_selection.TrackId, ct.TrackId, StringComparison.Ordinal);
                var cueCell = CreateHeaderCell(TrackRowHeight, cueRowSelected ? palette.ButtonPressed : palette.SurfaceElevated);
                var cueRowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                cueCell.AddChild(cueRowBox);

                var cueLbl = new Label
                {
                    Text = Loc.Format("timeline.parts_physics_row", ct.StateCues.Count),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    ClipText = true
                };
                WorkspaceThemeManager.SetLabelColor(cueLbl, palette.TimelineHeaderTextParts);
                cueRowBox.AddChild(cueLbl);

                var addCueMiniBtn = new Button
                {
                    Text = "+",
                    TooltipText = Loc.T("timeline.add_part_cue_tooltip"),
                    CustomMinimumSize = new Vector2(22, 0)
                };
                addCueMiniBtn.Pressed += () => AddCharacterStateCueAtTime(capturedTrackId, _playbackTime);
                cueRowBox.AddChild(addCueMiniBtn);

                _headersColumn.AddChild(cueCell);
                rows.Add(new SequencerRowDescriptor(
                    SequencerRowKind.CharacterCues,
                    ct.TrackId,
                    CompiledCharacter: compiledChar));
            }

            // Compact Deterministic Ragdoll sub-row (only shown when this character has 1+ ragdoll spans)
            if (ct.RagdollSpans.Count > 0)
            {
                var ragRowSelected = _selection.Kind == SequencerSelectionKind.CharacterRagdollSpan &&
                                     string.Equals(_selection.TrackId, ct.TrackId, StringComparison.Ordinal);
                var ragCell = CreateHeaderCell(TrackRowHeight, ragRowSelected ? palette.ButtonPressed : palette.TimelineHeaderBgRagdoll);
                var ragRowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                ragCell.AddChild(ragRowBox);

                var ragLbl = new Label
                {
                    Text = Loc.Format("timeline.ragdoll_row", ct.RagdollSpans.Count),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    ClipText = true
                };
                WorkspaceThemeManager.SetLabelColor(ragLbl, palette.TimelineHeaderTextRagdoll);
                ragRowBox.AddChild(ragLbl);

                var addRagMiniBtn = new Button
                {
                    Text = "+",
                    TooltipText = Loc.T("timeline.add_ragdoll_tooltip"),
                    CustomMinimumSize = new Vector2(22, 0)
                };
                addRagMiniBtn.Pressed += () => AddCharacterRagdollSpanAtTime(capturedTrackId, _playbackTime);
                ragRowBox.AddChild(addRagMiniBtn);

                _headersColumn.AddChild(ragCell);
                rows.Add(new SequencerRowDescriptor(
                    SequencerRowKind.CharacterRagdoll,
                    ct.TrackId,
                    CompiledCharacter: compiledChar));
            }

            // Compact Transform sub-row (only shown when this character has 1+ instantaneous transform cues)
            if (ct.TransformCues.Count > 0)
            {
                AddTransformCuesSubRow(
                    rows,
                    palette,
                    SceneTransformCueTargetKind.Character,
                    ct.TrackId,
                    ct.TransformCues.Count);
            }

            // Compact Motion Path sub-row (only shown when this character has 1+ path splines)
            if (ct.PathSplines.Count > 0)
            {
                AddPathSplinesSubRow(
                    rows,
                    palette,
                    SceneTransformCueTargetKind.Character,
                    ct.TrackId,
                    ct.PathSplines.Count);
            }
        }

        // Multi-Character Sync Locks Row (shown when any sync group exists)
        if (_project.SyncGroups.Count > 0)
        {
            var syncCell = CreateHeaderCell(TrackRowHeight, palette.SurfaceElevated);
            var syncRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            syncCell.AddChild(syncRow);
            var syncLbl = new Label
            {
                Text = Loc.T("timeline.sync_row_label"),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                ClipText = true
            };
            WorkspaceThemeManager.SetLabelColor(syncLbl, palette.SeverityInfo);
            syncRow.AddChild(syncLbl);
            _headersColumn.AddChild(syncCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.SyncGroup, "sync_locks"));
        }

        // Interactive Props Rows (shown when any scene prop exists)
        foreach (var prop in _project.Props)
        {
            var capturedPropId = prop.PropId;
            var isSelectedProp = IsSceneObjectSelected(SceneObjectKind.Prop, prop.PropId);
            var propCell = CreateHeaderCell(TrackRowHeight, isSelectedProp ? palette.ButtonPressed : palette.SurfacePanel);
            var propRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            propCell.AddChild(propRow);

            var propBtn = new Button
            {
                Text = isSelectedProp && _selectedObjects.Count >= 2
                    ? $"* {Loc.Format("timeline.prop_row", prop.DisplayName)}"
                    : Loc.Format("timeline.prop_row", prop.DisplayName),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = !isSelectedProp,
                TooltipText = Loc.Format("timeline.prop_row_tooltip", prop.DisplayName, prop.Kind, prop.Anchors.Count)
            };
            propBtn.Pressed += () =>
            {
                var propSel = new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: capturedPropId);
                if (IsMultiSelectModifierHeld())
                {
                    ToggleObjectInSelection(propSel);
                }
                else
                {
                    ApplySelection(propSel);
                    RebuildHeadersAndRows();
                }
                _canvas.GrabFocus();
            };
            propBtn.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                {
                    ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: capturedPropId));
                    RebuildHeadersAndRows();
                    _canvas.GrabFocus();
                    ShowPropContextMenu(capturedPropId);
                    propBtn.AcceptEvent();
                }
            };
            propRow.AddChild(propBtn);

            var propVisBtn = new Button
            {
                Text = prop.Visible ? "V" : "-",
                TooltipText = Loc.T("timeline.toggle_visibility_tooltip"),
                CustomMinimumSize = new Vector2(26, 0)
            };
            propVisBtn.Pressed += () =>
            {
                if (_project?.TryGetProp(capturedPropId) is SceneProp cur)
                    _history.Execute(new UpdateScenePropCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
            };
            propRow.AddChild(propVisBtn);

            _headersColumn.AddChild(propCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.SceneProp, prop.PropId, SceneProp: prop));

            if (prop.TransformCues.Count > 0)
            {
                AddTransformCuesSubRow(
                    rows,
                    palette,
                    SceneTransformCueTargetKind.Prop,
                    prop.PropId,
                    prop.TransformCues.Count);
            }

            if (prop.PathSplines.Count > 0)
            {
                AddPathSplinesSubRow(
                    rows,
                    palette,
                    SceneTransformCueTargetKind.Prop,
                    prop.PropId,
                    prop.PathSplines.Count);
            }
        }

        // Imported Sceneries Rows
        foreach (var scenery in _project.Sceneries)
        {
            var capturedSceneryId = scenery.SceneryId;
            var isSelectedScenery = IsSceneObjectSelected(SceneObjectKind.Scenery, scenery.SceneryId);
            var scCell = CreateHeaderCell(TrackRowHeight, isSelectedScenery ? palette.ButtonPressed : palette.TimelineHeaderBgScenery);
            var scRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            scCell.AddChild(scRow);

            var scBtn = new Button
            {
                Text = isSelectedScenery && _selectedObjects.Count >= 2
                    ? $"* {Loc.Format("timeline.scenery_row", scenery.DisplayName)}"
                    : Loc.Format("timeline.scenery_row", scenery.DisplayName),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = !isSelectedScenery,
                TooltipText = Loc.Format("timeline.scenery_row_tooltip", scenery.DisplayName, scenery.AssetPath)
            };
            scBtn.AddThemeColorOverride("font_color", palette.TimelineHeaderTextScenery);
            scBtn.AddThemeColorOverride("font_hover_color", palette.TimelineHeaderTextScenery);
            scBtn.Pressed += () =>
            {
                var scSel = new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: capturedSceneryId);
                if (IsMultiSelectModifierHeld())
                {
                    ToggleObjectInSelection(scSel);
                }
                else
                {
                    ApplySelection(scSel);
                    RebuildHeadersAndRows();
                }
                _canvas.GrabFocus();
            };
            scBtn.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                {
                    ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: capturedSceneryId));
                    RebuildHeadersAndRows();
                    _canvas.GrabFocus();
                    ShowSceneryContextMenu(capturedSceneryId);
                    scBtn.AcceptEvent();
                }
            };
            scRow.AddChild(scBtn);

            var scVisBtn = new Button
            {
                Text = scenery.Visible ? "V" : "-",
                TooltipText = Loc.T("timeline.toggle_visibility_tooltip"),
                CustomMinimumSize = new Vector2(26, 0)
            };
            scVisBtn.Pressed += () =>
            {
                if (_project?.TryGetScenery(capturedSceneryId) is SceneScenery cur)
                    _history.Execute(new UpdateSceneSceneryCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
            };
            scRow.AddChild(scVisBtn);

            _headersColumn.AddChild(scCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.SceneScenery, scenery.SceneryId, SceneScenery: scenery));

            if (scenery.TransformCues.Count > 0)
            {
                AddTransformCuesSubRow(
                    rows,
                    palette,
                    SceneTransformCueTargetKind.Scenery,
                    scenery.SceneryId,
                    scenery.TransformCues.Count);
            }
        }

        // Placeable Custom Lights Rows (Point, Spot, Area)
        foreach (var light in _project.Lights)
        {
            var capturedLightId = light.LightId;
            var isSelectedLight = IsSceneObjectSelected(SceneObjectKind.Light, light.LightId) ||
                                  (_selection.Kind == SequencerSelectionKind.SceneLightCue &&
                                   string.Equals(_selection.TrackId, light.LightId, StringComparison.Ordinal));
            var lightCell = CreateHeaderCell(TrackRowHeight, isSelectedLight ? palette.ButtonPressed : palette.SurfacePanel);
            var lightRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            lightCell.AddChild(lightRow);

            var lightBtn = new Button
            {
                Text = isSelectedLight && _selectedObjects.Count >= 2
                    ? $"* {Loc.Format("timeline.light_row", light.DisplayName)}"
                    : Loc.Format("timeline.light_row", light.DisplayName),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = !isSelectedLight,
                TooltipText = Loc.Format("timeline.light_row_tooltip", light.DisplayName, light.Kind, light.Energy)
            };
            lightBtn.Pressed += () =>
            {
                var lightSel = new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: capturedLightId);
                if (IsMultiSelectModifierHeld())
                {
                    ToggleObjectInSelection(lightSel);
                }
                else
                {
                    ApplySelection(lightSel);
                    RebuildHeadersAndRows();
                }
                _canvas.GrabFocus();
            };
            lightBtn.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                {
                    ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: capturedLightId));
                    RebuildHeadersAndRows();
                    _canvas.GrabFocus();
                    ShowLightContextMenu(capturedLightId);
                    lightBtn.AcceptEvent();
                }
            };
            lightRow.AddChild(lightBtn);

            var addLightCueMiniBtn = new Button
            {
                Text = "+",
                TooltipText = Loc.T("timeline.add_light_cue_tooltip"),
                CustomMinimumSize = new Vector2(22, 0)
            };
            addLightCueMiniBtn.Pressed += () => AddSceneLightCueAtTime(capturedLightId, _playbackTime);
            lightRow.AddChild(addLightCueMiniBtn);

            var lightEnBtn = new Button
            {
                Text = light.Enabled ? "L" : "-",
                TooltipText = Loc.T("timeline.toggle_light_enabled_tooltip"),
                CustomMinimumSize = new Vector2(26, 0)
            };
            lightEnBtn.Pressed += () =>
            {
                if (_project?.TryGetLight(capturedLightId) is SceneLight cur)
                    _history.Execute(new UpdateSceneLightCommand(_project, cur with { Enabled = !cur.Enabled }), allowMerge: false);
            };
            lightRow.AddChild(lightEnBtn);

            _headersColumn.AddChild(lightCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.SceneLight, light.LightId, SceneLight: light));

            if (light.TransformCues.Count > 0)
            {
                AddTransformCuesSubRow(
                    rows,
                    palette,
                    SceneTransformCueTargetKind.Light,
                    light.LightId,
                    light.TransformCues.Count);
            }
        }

        // Camera Track Row
        {
            var camCell = CreateHeaderCell(TrackRowHeight, palette.TimelineHeaderBgCamera);
            var rowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            camCell.AddChild(rowBox);

            var label = new Label
            {
                Text = _project.CameraTrack.Enabled ? "Camera (Director)" : "Camera [Bypassed]",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                ClipText = true
            };
            WorkspaceThemeManager.SetLabelColor(label, palette.TimelineHeaderTextCamera);
            rowBox.AddChild(label);
            _headersColumn.AddChild(camCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.Camera, _project.CameraTrack.TrackId));
        }

        // Environment / Lookbook Row
        {
            var envCell = CreateHeaderCell(TrackRowHeight, palette.TimelineHeaderBgEnvironment);
            var rowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            envCell.AddChild(rowBox);

            var defPreset = LookbookPresetCatalog.Get(_project.EnvironmentTrack.DefaultPreset);
            var envBtn = new Button
            {
                Text = Loc.Format("timeline.lookbook_row", defPreset.DisplayName),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = true,
                TooltipText = Loc.T("timeline.lookbook_row_tooltip")
            };
            envBtn.AddThemeColorOverride("font_color", palette.TimelineHeaderTextEnvironment);
            envBtn.AddThemeColorOverride("font_hover_color", palette.TimelineHeaderTextEnvironment);
            envBtn.Pressed += () =>
            {
                ApplySelection(new SequencerSelection(SequencerSelectionKind.EnvironmentDefault));
            };
            rowBox.AddChild(envBtn);
            _headersColumn.AddChild(envCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.Environment, _project.EnvironmentTrack.TrackId));
        }

        // Audio Track Rows
        foreach (var audioTrack in _project.AudioTracks)
        {
            var capturedTrackId = audioTrack.TrackId;
            var isSelectedAudio = _selection.Kind == SequencerSelectionKind.AudioTrack &&
                                  string.Equals(_selection.TrackId, audioTrack.TrackId, StringComparison.Ordinal);
            var audCell = CreateHeaderCell(TrackRowHeight, isSelectedAudio ? palette.ButtonPressed : palette.TimelineHeaderBgAudio);
            var rowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            audCell.AddChild(rowBox);

            var audBtn = new Button
            {
                Text = Loc.Format("timeline.audio_row", audioTrack.Name),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = !isSelectedAudio,
                TooltipText = Loc.Format("timeline.audio_row_tooltip", audioTrack.Name)
            };
            audBtn.AddThemeColorOverride("font_color", palette.TimelineHeaderTextAudio);
            audBtn.AddThemeColorOverride("font_hover_color", palette.TimelineHeaderTextAudio);
            audBtn.Pressed += () =>
            {
                ApplySelection(new SequencerSelection(SequencerSelectionKind.AudioTrack, TrackId: capturedTrackId));
                RebuildHeadersAndRows();
                _canvas.GrabFocus();
            };
            audBtn.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                {
                    ApplySelection(new SequencerSelection(SequencerSelectionKind.AudioTrack, TrackId: capturedTrackId));
                    RebuildHeadersAndRows();
                    _canvas.GrabFocus();
                    ShowAudioTrackHeaderContextMenu(capturedTrackId);
                    audBtn.AcceptEvent();
                }
            };
            rowBox.AddChild(audBtn);
            var muteBtn = new Button
            {
                Text = "M",
                ToggleMode = true,
                ButtonPressed = audioTrack.Muted,
                TooltipText = Loc.T("timeline.mute_audio_tooltip"),
                CustomMinimumSize = new Vector2(26, 0)
            };
            muteBtn.Toggled += muted =>
            {
                var current = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, capturedTrackId, StringComparison.Ordinal));
                if (_project is not null && current is not null && current.Muted != muted)
                    _history.Execute(new UpdateAudioTrackCommand(_project, current with { Muted = muted }), allowMerge: false);
            };
            rowBox.AddChild(muteBtn);

            var soloBtn = new Button
            {
                Text = "S",
                ToggleMode = true,
                ButtonPressed = audioTrack.Solo,
                TooltipText = Loc.T("timeline.solo_audio_tooltip"),
                CustomMinimumSize = new Vector2(26, 0)
            };
            soloBtn.Toggled += solo =>
            {
                var current = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, capturedTrackId, StringComparison.Ordinal));
                if (_project is not null && current is not null && current.Solo != solo)
                    _history.Execute(new UpdateAudioTrackCommand(_project, current with { Solo = solo }), allowMerge: false);
            };
            rowBox.AddChild(soloBtn);

            _headersColumn.AddChild(audCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.Audio, audioTrack.TrackId, AudioTrack: audioTrack));
        }

        _canvas.BindData(_project, _compiledTimeline, rows, _activeCharacterTrackId, _activeLayerId, _selection, _pixelsPerSecond, _playbackTime);

        if (hadFocusInHeaders)
            _canvas.GrabFocus();
    }

    private static PanelContainer CreateHeaderCell(float height, Color bgColor)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var style = new StyleBoxFlat
        {
            BgColor = bgColor,
            BorderWidthBottom = 1,
            BorderWidthRight = 1,
            BorderColor = palette.BorderSubtle,
            ContentMarginLeft = 6,
            ContentMarginRight = 4,
            ContentMarginTop = 2,
            ContentMarginBottom = 2
        };

        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(HeaderColumnWidth, height),
            SizeFlagsVertical = SizeFlags.ShrinkBegin
        };
        panel.AddThemeStyleboxOverride("panel", style);
        return panel;
    }

    private void AddTransformCuesSubRow(
        List<SequencerRowDescriptor> rows,
        WorkspaceThemePalette palette,
        SceneTransformCueTargetKind targetKind,
        string ownerId,
        int cueCount)
    {
        var isSelected = _selection.Kind == SequencerSelectionKind.TransformCue &&
                         _selection.TargetKind == targetKind &&
                         string.Equals(_selection.TrackId, ownerId, StringComparison.Ordinal);
        var cell = CreateHeaderCell(TrackRowHeight, isSelected ? palette.ButtonPressed : palette.TimelineHeaderBgTransform);
        var box = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        cell.AddChild(box);

        var tfLbl = new Label
        {
            Text = Loc.Format("timeline.transform_row", cueCount),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true
        };
        WorkspaceThemeManager.SetLabelColor(tfLbl, palette.TimelineHeaderTextTransform);
        box.AddChild(tfLbl);

        var addBtn = new Button
        {
            Text = "+",
            TooltipText = Loc.T("timeline.add_transform_cue_tooltip"),
            CustomMinimumSize = new Vector2(22, 0)
        };
        addBtn.Pressed += () => AddTransformCueAtTime(targetKind, ownerId, _playbackTime);
        box.AddChild(addBtn);

        _headersColumn.AddChild(cell);
        rows.Add(new SequencerRowDescriptor(
            SequencerRowKind.TransformCues,
            ownerId,
            TransformTargetKind: targetKind));
    }

    private void AddPathSplinesSubRow(
        List<SequencerRowDescriptor> rows,
        WorkspaceThemePalette palette,
        SceneTransformCueTargetKind targetKind,
        string ownerId,
        int pathCount)
    {
        var isSelected = _selection.Kind == SequencerSelectionKind.PathSpline &&
                         _selection.TargetKind == targetKind &&
                         string.Equals(_selection.TrackId, ownerId, StringComparison.Ordinal);
        var cell = CreateHeaderCell(TrackRowHeight, isSelected ? palette.ButtonPressed : palette.SurfaceElevated);
        var box = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        cell.AddChild(box);

        var pathLbl = new Label
        {
            Text = Loc.Format("timeline.path_row", pathCount),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true
        };
        WorkspaceThemeManager.SetLabelColor(pathLbl, palette.SeveritySuccess);
        box.AddChild(pathLbl);

        var ownerKind = targetKind == SceneTransformCueTargetKind.Prop
            ? PathSplineOwnerKind.Prop
            : PathSplineOwnerKind.Character;
        var addBtn = new Button
        {
            Text = "+",
            TooltipText = Loc.T("timeline.add_path_tooltip"),
            CustomMinimumSize = new Vector2(22, 0)
        };
        addBtn.Pressed += () => AddPathSplineAtTime(ownerKind, ownerId, _playbackTime);
        box.AddChild(addBtn);

        _headersColumn.AddChild(cell);
        rows.Add(new SequencerRowDescriptor(
            SequencerRowKind.PathSplines,
            ownerId,
            TransformTargetKind: targetKind));
    }

    private static bool IsMultiSelectModifierHeld() =>
        Input.IsKeyPressed(Key.Shift) || Input.IsKeyPressed(Key.Ctrl) || Input.IsKeyPressed(Key.Meta);
}
