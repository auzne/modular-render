using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class SequencerInspectorPanel
{
    private VBoxContainer _multiSelectBox = null!;
    private Label _multiSummaryLabel = null!;
    private Label _multiNamesLabel = null!;
    private VBoxContainer _multiScaleSection = null!;
    private Label _multiScaleHintLabel = null!;
    private SpinBox _multiExactScaleSpin = null!;
    private SpinBox _multiMultiplyScaleSpin = null!;
    private SpinBox _multiOffsetXSpin = null!;
    private SpinBox _multiOffsetYSpin = null!;
    private SpinBox _multiOffsetZSpin = null!;
    private SpinBox _multiRotYawSpin = null!;
    private SpinBox _multiRotPitchSpin = null!;
    private SpinBox _multiRotRollSpin = null!;
    private Button _multiShowAllBtn = null!;
    private Button _multiHideAllBtn = null!;
    private Button _multiDeleteBtn = null!;

    public event Action<IReadOnlyList<SceneObjectRef>>? MultiSelectionChangedRequested;

    private void BuildMultiSelectSection(VBoxContainer root)
    {
        _multiSelectBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _multiSelectBox.AddThemeConstantOverride("separation", 6);
        root.AddChild(_multiSelectBox);

        _multiSummaryLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _multiSelectBox.AddChild(_multiSummaryLabel);

        _multiNamesLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        _multiSelectBox.AddChild(_multiNamesLabel);

        // Quick selection helper buttons
        var quickSelRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        quickSelRow.AddThemeConstantOverride("separation", 4);
        var selAllBtn = new Button { Text = Loc.T("multi_select.select_all"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        selAllBtn.Pressed += () =>
        {
            if (_project is not null)
                MultiSelectionChangedRequested?.Invoke(BatchSceneObjectUpdater.GetAllSceneObjects(_project));
        };
        var selCharsBtn = new Button { Text = Loc.T("multi_select.select_chars"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        selCharsBtn.Pressed += () =>
        {
            if (_project is not null)
            {
                MultiSelectionChangedRequested?.Invoke(
                    _project.CharacterTracks.Select(c => new SceneObjectRef(SceneObjectKind.Character, c.TrackId)).ToList());
            }
        };
        var selPropsBtn = new Button { Text = Loc.T("multi_select.select_props"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        selPropsBtn.Pressed += () =>
        {
            if (_project is not null)
            {
                MultiSelectionChangedRequested?.Invoke(
                    _project.Props.Select(p => new SceneObjectRef(SceneObjectKind.Prop, p.PropId)).ToList());
            }
        };
        var clearSelBtn = new Button { Text = Loc.T("multi_select.clear_selection") };
        clearSelBtn.Pressed += () => MultiSelectionChangedRequested?.Invoke([]);
        quickSelRow.AddChild(selAllBtn);
        quickSelRow.AddChild(selCharsBtn);
        quickSelRow.AddChild(selPropsBtn);
        quickSelRow.AddChild(clearSelBtn);
        _multiSelectBox.AddChild(quickSelRow);

        var tipLabel = new Label
        {
            Text = Loc.T("multi_select.viewport_tip"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        _multiSelectBox.AddChild(tipLabel);

        // --- Scale / Size Section ---
        _multiScaleSection = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _multiScaleSection.AddThemeConstantOverride("separation", 4);
        _multiScaleSection.AddChild(new HSeparator());

        var scaleHeader = new Label
        {
            Text = Loc.T("multi_select.section_scale"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        };
        _multiScaleSection.AddChild(scaleHeader);

        _multiScaleHintLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        _multiScaleSection.AddChild(_multiScaleHintLabel);

        var exactScaleRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        exactScaleRow.AddThemeConstantOverride("separation", 4);
        _multiExactScaleSpin = new SpinBox
        {
            MinValue = 0.05,
            MaxValue = 100.0,
            Step = 0.05,
            Value = 1.0,
            AllowGreater = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        var applyExactScaleBtn = new Button { Text = Loc.T("multi_select.apply_scale") };
        applyExactScaleBtn.Pressed += () =>
        {
            if (_project is null || _suppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildSetUniformScaleCommand(_project, _multiSelection, (float)_multiExactScaleSpin.Value);
            if (cmd is not null)
                _history.Execute(cmd, allowMerge: false);
        };
        exactScaleRow.AddChild(_multiExactScaleSpin);
        exactScaleRow.AddChild(applyExactScaleBtn);
        _multiScaleSection.AddChild(MakeRow(Loc.T("multi_select.exact_scale"), exactScaleRow));

        var multScaleRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        multScaleRow.AddThemeConstantOverride("separation", 4);
        _multiMultiplyScaleSpin = new SpinBox
        {
            MinValue = 0.1,
            MaxValue = 10.0,
            Step = 0.05,
            Value = 1.25,
            Format = "%sx",
            AllowGreater = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        var applyMultScaleBtn = new Button { Text = Loc.T("multi_select.multiply_scale") };
        applyMultScaleBtn.Pressed += () => ApplyBatchMultiplyScale((float)_multiMultiplyScaleSpin.Value);
        multScaleRow.AddChild(_multiMultiplyScaleSpin);
        multScaleRow.AddChild(applyMultScaleBtn);
        _multiScaleSection.AddChild(MakeRow(Loc.T("multi_select.relative_scale"), multScaleRow));

        var presetScaleRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        presetScaleRow.AddThemeConstantOverride("separation", 4);
        foreach (var mult in new[] { 0.5f, 0.75f, 1.25f, 1.5f, 2.0f })
        {
            var capturedMult = mult;
            var btn = new Button
            {
                Text = $"{mult:0.##}x",
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            btn.Pressed += () => ApplyBatchMultiplyScale(capturedMult);
            presetScaleRow.AddChild(btn);
        }
        _multiScaleSection.AddChild(presetScaleRow);
        _multiSelectBox.AddChild(_multiScaleSection);

        // --- Position Offset & Align Section ---
        _multiSelectBox.AddChild(new HSeparator());
        var posHeader = new Label
        {
            Text = Loc.T("multi_select.section_position"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        };
        _multiSelectBox.AddChild(posHeader);

        _multiOffsetXSpin = new SpinBox { MinValue = -500, MaxValue = 500, Step = 0.1, Value = 0, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _multiOffsetYSpin = new SpinBox { MinValue = -500, MaxValue = 500, Step = 0.1, Value = 0, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _multiOffsetZSpin = new SpinBox { MinValue = -500, MaxValue = 500, Step = 0.1, Value = 0, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _multiSelectBox.AddChild(MakeRow(Loc.T("multi_select.offset_x"), _multiOffsetXSpin));
        _multiSelectBox.AddChild(MakeRow(Loc.T("multi_select.offset_y"), _multiOffsetYSpin));
        _multiSelectBox.AddChild(MakeRow(Loc.T("multi_select.offset_z"), _multiOffsetZSpin));

        var posActionRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        posActionRow.AddThemeConstantOverride("separation", 4);
        var shiftPosBtn = new Button { Text = Loc.T("multi_select.shift_position"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        shiftPosBtn.Pressed += () =>
        {
            if (_project is null || _suppressEvents)
                return;
            var delta = new SceneVec3((float)_multiOffsetXSpin.Value, (float)_multiOffsetYSpin.Value, (float)_multiOffsetZSpin.Value);
            var cmd = BatchSceneObjectUpdater.BuildTranslateOffsetCommand(_project, _multiSelection, delta);
            if (cmd is not null)
            {
                _history.Execute(cmd, allowMerge: false);
                _multiOffsetXSpin.Value = 0;
                _multiOffsetYSpin.Value = 0;
                _multiOffsetZSpin.Value = 0;
            }
        };
        var snapFloorBtn = new Button { Text = Loc.T("multi_select.snap_floor"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        snapFloorBtn.Pressed += () =>
        {
            if (_project is null || _suppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildSetPositionAxisCommand(_project, _multiSelection, y: 0f);
            if (cmd is not null)
                _history.Execute(cmd, allowMerge: false);
        };
        posActionRow.AddChild(shiftPosBtn);
        posActionRow.AddChild(snapFloorBtn);
        _multiSelectBox.AddChild(posActionRow);

        // --- Rotation Section ---
        _multiSelectBox.AddChild(new HSeparator());
        var rotHeader = new Label
        {
            Text = Loc.T("multi_select.section_rotation"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        };
        _multiSelectBox.AddChild(rotHeader);

        _multiRotYawSpin = new SpinBox { MinValue = -360, MaxValue = 360, Step = 5, Value = 0, Format = "%s°", AllowGreater = true, AllowLesser = true };
        _multiRotPitchSpin = new SpinBox { MinValue = -360, MaxValue = 360, Step = 5, Value = 0, Format = "%s°", AllowGreater = true, AllowLesser = true };
        _multiRotRollSpin = new SpinBox { MinValue = -360, MaxValue = 360, Step = 5, Value = 0, Format = "%s°", AllowGreater = true, AllowLesser = true };
        _multiSelectBox.AddChild(MakeRow(Loc.T("multi_select.delta_yaw"), _multiRotYawSpin));
        _multiSelectBox.AddChild(MakeRow(Loc.T("multi_select.delta_pitch"), _multiRotPitchSpin));
        _multiSelectBox.AddChild(MakeRow(Loc.T("multi_select.delta_roll"), _multiRotRollSpin));

        var rotActionRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rotActionRow.AddThemeConstantOverride("separation", 4);
        var applyRotBtn = new Button { Text = Loc.T("multi_select.rotate_offset"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        applyRotBtn.Pressed += () =>
        {
            if (_project is null || _suppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildRotateOffsetCommand(
                _project,
                _multiSelection,
                (float)_multiRotYawSpin.Value,
                (float)_multiRotPitchSpin.Value,
                (float)_multiRotRollSpin.Value);
            if (cmd is not null)
            {
                _history.Execute(cmd, allowMerge: false);
                _multiRotYawSpin.Value = 0;
                _multiRotPitchSpin.Value = 0;
                _multiRotRollSpin.Value = 0;
            }
        };
        var resetRotScaleBtn = new Button { Text = Loc.T("multi_select.reset_rot_scale"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        resetRotScaleBtn.Pressed += () =>
        {
            if (_project is null || _suppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildResetRotationAndScaleCommand(_project, _multiSelection);
            if (cmd is not null)
                _history.Execute(cmd, allowMerge: false);
        };
        rotActionRow.AddChild(applyRotBtn);
        rotActionRow.AddChild(resetRotScaleBtn);
        _multiSelectBox.AddChild(rotActionRow);

        // --- Visibility & Batch Delete Section ---
        _multiSelectBox.AddChild(new HSeparator());
        var visRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        visRow.AddThemeConstantOverride("separation", 4);
        _multiShowAllBtn = new Button { Text = Loc.T("multi_select.show_all"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _multiShowAllBtn.Pressed += () =>
        {
            if (_project is null || _suppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildSetVisibilityCommand(_project, _multiSelection, visible: true);
            if (cmd is not null)
                _history.Execute(cmd, allowMerge: false);
        };
        _multiHideAllBtn = new Button { Text = Loc.T("multi_select.hide_all"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _multiHideAllBtn.Pressed += () =>
        {
            if (_project is null || _suppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildSetVisibilityCommand(_project, _multiSelection, visible: false);
            if (cmd is not null)
                _history.Execute(cmd, allowMerge: false);
        };
        visRow.AddChild(_multiShowAllBtn);
        visRow.AddChild(_multiHideAllBtn);
        _multiSelectBox.AddChild(visRow);

        _multiDeleteBtn = new Button
        {
            Text = Loc.Format("multi_select.delete_selected", 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _multiDeleteBtn.Pressed += () =>
        {
            if (_project is null || _suppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildDeleteSelectedCommand(_project, _multiSelection);
            if (cmd is not null)
            {
                _history.Execute(cmd, allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _multiSelectBox.AddChild(_multiDeleteBtn);
    }

    private void ApplyBatchMultiplyScale(float multiplier)
    {
        if (_project is null || _suppressEvents)
            return;

        var cmd = BatchSceneObjectUpdater.BuildMultiplyScaleCommand(_project, _multiSelection, multiplier);
        if (cmd is not null)
            _history.Execute(cmd, allowMerge: false);
    }

    private void RefreshMultiSelectInspector()
    {
        if (_project is null || _multiSelection.Count < 2)
            return;

        var summary = BatchSceneObjectUpdater.Summarize(_project, _multiSelection);
        if (summary.TotalCount < 2)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("multi_select.header", summary.TotalCount);

        var parts = new List<string>();
        if (summary.CharacterCount > 0) parts.Add(Loc.Format("multi_select.count_chars", summary.CharacterCount));
        if (summary.PropCount > 0) parts.Add(Loc.Format("multi_select.count_props", summary.PropCount));
        if (summary.SceneryCount > 0) parts.Add(Loc.Format("multi_select.count_sceneries", summary.SceneryCount));
        if (summary.LightCount > 0) parts.Add(Loc.Format("multi_select.count_lights", summary.LightCount));
        _multiSummaryLabel.Text = string.Join(" · ", parts);

        const int maxListedNames = 8;
        var namesText = summary.DisplayNames.Count <= maxListedNames
            ? string.Join(", ", summary.DisplayNames)
            : $"{string.Join(", ", summary.DisplayNames.Take(maxListedNames))} +{summary.DisplayNames.Count - maxListedNames}";
        _multiNamesLabel.Text = namesText;

        _multiScaleSection.Visible = summary.ScalableCount > 0;
        if (summary.ScalableCount > 0)
        {
            _multiExactScaleSpin.Value = summary.AverageScale;
            _multiScaleHintLabel.Text = summary.IsScaleMixed
                ? Loc.Format("multi_select.scale_mixed_hint", summary.AverageScale)
                : Loc.Format("multi_select.scale_uniform_hint", summary.AverageScale);
        }

        _multiShowAllBtn.Disabled = summary.AllVisible;
        _multiHideAllBtn.Disabled = summary.AllHidden;
        _multiDeleteBtn.Text = Loc.Format("multi_select.delete_selected", summary.TotalCount);
        _multiSelectBox.Visible = true;
    }
}
