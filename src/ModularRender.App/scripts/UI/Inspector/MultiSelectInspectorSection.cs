using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for batch-editing multiple selected scene objects.
/// </summary>
public sealed partial class MultiSelectInspectorSection : SequencerInspectorSectionBase
{
    private readonly Label _multiSummaryLabel;
    private readonly Label _multiNamesLabel;
    private readonly VBoxContainer _multiScaleSection;
    private readonly Label _multiScaleHintLabel;
    private readonly SpinBox _multiExactScaleSpin;
    private readonly SpinBox _multiMultiplyScaleSpin;
    private readonly SpinBox _multiOffsetXSpin;
    private readonly SpinBox _multiOffsetYSpin;
    private readonly SpinBox _multiOffsetZSpin;
    private readonly SpinBox _multiRotYawSpin;
    private readonly SpinBox _multiRotPitchSpin;
    private readonly SpinBox _multiRotRollSpin;
    private readonly Button _multiShowAllBtn;
    private readonly Button _multiHideAllBtn;
    private readonly Button _multiDeleteBtn;

    public MultiSelectInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        AddThemeConstantOverride("separation", 6);

        _multiSummaryLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        AddChild(_multiSummaryLabel);

        _multiNamesLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        AddChild(_multiNamesLabel);

        // Quick selection helper buttons
        var quickSelRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        quickSelRow.AddThemeConstantOverride("separation", 4);
        var selAllBtn = new Button { Text = Loc.T("multi_select.select_all"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        selAllBtn.Pressed += () =>
        {
            if (Project is not null)
                Context.RequestMultiSelectionChanged(BatchSceneObjectUpdater.GetAllSceneObjects(Project));
        };
        var selCharsBtn = new Button { Text = Loc.T("multi_select.select_chars"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        selCharsBtn.Pressed += () =>
        {
            if (Project is not null)
            {
                Context.RequestMultiSelectionChanged(
                    Project.CharacterTracks.Select(c => new SceneObjectRef(SceneObjectKind.Character, c.TrackId)).ToList());
            }
        };
        var selPropsBtn = new Button { Text = Loc.T("multi_select.select_props"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        selPropsBtn.Pressed += () =>
        {
            if (Project is not null)
            {
                Context.RequestMultiSelectionChanged(
                    Project.Props.Select(p => new SceneObjectRef(SceneObjectKind.Prop, p.PropId)).ToList());
            }
        };
        var clearSelBtn = new Button { Text = Loc.T("multi_select.clear_selection") };
        clearSelBtn.Pressed += () => Context.RequestMultiSelectionChanged([]);
        quickSelRow.AddChild(selAllBtn);
        quickSelRow.AddChild(selCharsBtn);
        quickSelRow.AddChild(selPropsBtn);
        quickSelRow.AddChild(clearSelBtn);
        AddChild(quickSelRow);

        var tipLabel = new Label
        {
            Text = Loc.T("multi_select.viewport_tip"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        AddChild(tipLabel);

        // Scale / Size Section
        _multiScaleSection = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _multiScaleSection.AddThemeConstantOverride("separation", 4);
        _multiScaleSection.AddChild(new HSeparator());

        _multiScaleSection.AddChild(new Label
        {
            Text = Loc.T("multi_select.section_scale"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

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
            if (Project is null || SuppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildSetUniformScaleCommand(Project, Context.MultiSelection, (float)_multiExactScaleSpin.Value);
            if (cmd is not null)
                History.Execute(cmd, allowMerge: false);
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
        AddChild(_multiScaleSection);

        // Position Offset & Align Section
        AddChild(new HSeparator());
        AddChild(new Label
        {
            Text = Loc.T("multi_select.section_position"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _multiOffsetXSpin = new SpinBox { MinValue = -500, MaxValue = 500, Step = 0.1, Value = 0, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _multiOffsetYSpin = new SpinBox { MinValue = -500, MaxValue = 500, Step = 0.1, Value = 0, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _multiOffsetZSpin = new SpinBox { MinValue = -500, MaxValue = 500, Step = 0.1, Value = 0, Format = "%s m", AllowGreater = true, AllowLesser = true };
        AddChild(MakeRow(Loc.T("multi_select.offset_x"), _multiOffsetXSpin));
        AddChild(MakeRow(Loc.T("multi_select.offset_y"), _multiOffsetYSpin));
        AddChild(MakeRow(Loc.T("multi_select.offset_z"), _multiOffsetZSpin));

        var posActionRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        posActionRow.AddThemeConstantOverride("separation", 4);
        var shiftPosBtn = new Button { Text = Loc.T("multi_select.shift_position"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        shiftPosBtn.Pressed += () =>
        {
            if (Project is null || SuppressEvents)
                return;
            var delta = new SceneVec3((float)_multiOffsetXSpin.Value, (float)_multiOffsetYSpin.Value, (float)_multiOffsetZSpin.Value);
            var cmd = BatchSceneObjectUpdater.BuildTranslateOffsetCommand(Project, Context.MultiSelection, delta);
            if (cmd is not null)
            {
                History.Execute(cmd, allowMerge: false);
                _multiOffsetXSpin.Value = 0;
                _multiOffsetYSpin.Value = 0;
                _multiOffsetZSpin.Value = 0;
            }
        };
        var snapFloorBtn = new Button { Text = Loc.T("multi_select.snap_floor"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        snapFloorBtn.Pressed += () =>
        {
            if (Project is null || SuppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildSetPositionAxisCommand(Project, Context.MultiSelection, y: 0f);
            if (cmd is not null)
                History.Execute(cmd, allowMerge: false);
        };
        posActionRow.AddChild(shiftPosBtn);
        posActionRow.AddChild(snapFloorBtn);
        AddChild(posActionRow);

        // Rotation Section
        AddChild(new HSeparator());
        AddChild(new Label
        {
            Text = Loc.T("multi_select.section_rotation"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _multiRotYawSpin = new SpinBox { MinValue = -360, MaxValue = 360, Step = 5, Value = 0, Format = "%s°", AllowGreater = true, AllowLesser = true };
        _multiRotPitchSpin = new SpinBox { MinValue = -360, MaxValue = 360, Step = 5, Value = 0, Format = "%s°", AllowGreater = true, AllowLesser = true };
        _multiRotRollSpin = new SpinBox { MinValue = -360, MaxValue = 360, Step = 5, Value = 0, Format = "%s°", AllowGreater = true, AllowLesser = true };
        AddChild(MakeRow(Loc.T("multi_select.delta_yaw"), _multiRotYawSpin));
        AddChild(MakeRow(Loc.T("multi_select.delta_pitch"), _multiRotPitchSpin));
        AddChild(MakeRow(Loc.T("multi_select.delta_roll"), _multiRotRollSpin));

        var rotActionRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rotActionRow.AddThemeConstantOverride("separation", 4);
        var applyRotBtn = new Button { Text = Loc.T("multi_select.rotate_offset"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        applyRotBtn.Pressed += () =>
        {
            if (Project is null || SuppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildRotateOffsetCommand(
                Project,
                Context.MultiSelection,
                (float)_multiRotYawSpin.Value,
                (float)_multiRotPitchSpin.Value,
                (float)_multiRotRollSpin.Value);
            if (cmd is not null)
            {
                History.Execute(cmd, allowMerge: false);
                _multiRotYawSpin.Value = 0;
                _multiRotPitchSpin.Value = 0;
                _multiRotRollSpin.Value = 0;
            }
        };
        var resetRotScaleBtn = new Button { Text = Loc.T("multi_select.reset_rot_scale"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        resetRotScaleBtn.Pressed += () =>
        {
            if (Project is null || SuppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildResetRotationAndScaleCommand(Project, Context.MultiSelection);
            if (cmd is not null)
                History.Execute(cmd, allowMerge: false);
        };
        rotActionRow.AddChild(applyRotBtn);
        rotActionRow.AddChild(resetRotScaleBtn);
        AddChild(rotActionRow);

        // Visibility & Batch Delete Section
        AddChild(new HSeparator());
        var visRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        visRow.AddThemeConstantOverride("separation", 4);
        _multiShowAllBtn = new Button { Text = Loc.T("multi_select.show_all"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _multiShowAllBtn.Pressed += () =>
        {
            if (Project is null || SuppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildSetVisibilityCommand(Project, Context.MultiSelection, visible: true);
            if (cmd is not null)
                History.Execute(cmd, allowMerge: false);
        };
        _multiHideAllBtn = new Button { Text = Loc.T("multi_select.hide_all"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _multiHideAllBtn.Pressed += () =>
        {
            if (Project is null || SuppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildSetVisibilityCommand(Project, Context.MultiSelection, visible: false);
            if (cmd is not null)
                History.Execute(cmd, allowMerge: false);
        };
        visRow.AddChild(_multiShowAllBtn);
        visRow.AddChild(_multiHideAllBtn);
        AddChild(visRow);

        _multiDeleteBtn = new Button
        {
            Text = Loc.Format("multi_select.delete_selected", 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _multiDeleteBtn.Pressed += () =>
        {
            if (Project is null || SuppressEvents)
                return;
            var cmd = BatchSceneObjectUpdater.BuildDeleteSelectedCommand(Project, Context.MultiSelection);
            if (cmd is not null)
            {
                History.Execute(cmd, allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_multiDeleteBtn);
    }

    public override void Refresh()
    {
        if (Project is null || Context.MultiSelection.Count < 2)
            return;

        var summary = BatchSceneObjectUpdater.Summarize(Project, Context.MultiSelection);
        if (summary.TotalCount < 2)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("multi_select.header", summary.TotalCount));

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
        Visible = true;
    }

    private void ApplyBatchMultiplyScale(float multiplier)
    {
        if (Project is null || SuppressEvents)
            return;

        var cmd = BatchSceneObjectUpdater.BuildMultiplyScaleCommand(Project, Context.MultiSelection, multiplier);
        if (cmd is not null)
            History.Execute(cmd, allowMerge: false);
    }
}
