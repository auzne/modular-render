using System;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="SceneLightCue"/>.
/// </summary>
public sealed partial class SceneLightCueInspectorSection : SequencerInspectorSectionBase
{
    private readonly LineEdit _lightCueLabelEdit;
    private readonly SpinBox _lightCueStartSpin;
    private readonly SpinBox _lightCueTransitionSpin;
    private readonly CheckBox _lightCueEnableOverrideCheck;
    private readonly CheckBox _lightCueEnabledValCheck;
    private readonly CheckBox _lightCueColorOverrideCheck;
    private readonly ColorPickerButton _lightCueColorPicker;
    private readonly CheckBox _lightCueEnergyOverrideCheck;
    private readonly SpinBox _lightCueEnergySpin;
    private readonly CheckBox _lightCueShadowOverrideCheck;
    private readonly CheckBox _lightCueShadowValCheck;
    private readonly CheckBox _lightCueRangeOverrideCheck;
    private readonly SpinBox _lightCueRangeSpin;
    private readonly CheckBox _lightCueSpotOverrideCheck;
    private readonly SpinBox _lightCueSpotAngleSpin;
    private readonly Button _deleteLightCueBtn;

    public SceneLightCueInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _lightCueLabelEdit = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightCueLabelEdit.TextSubmitted += _ => ApplyLightCueFromUi();
        _lightCueLabelEdit.FocusExited += ApplyLightCueFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _lightCueLabelEdit));

        _lightCueStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Format = "%s s", AllowGreater = true };
        _lightCueStartSpin.ValueChanged += _ => ApplyLightCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_start"), _lightCueStartSpin));

        _lightCueTransitionSpin = new SpinBox { MinValue = 0.0, MaxValue = 30.0, Step = 0.05, Format = "%s s" };
        _lightCueTransitionSpin.ValueChanged += _ => ApplyLightCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_blend_dur"), _lightCueTransitionSpin));

        AddChild(new HSeparator());

        _lightCueEnableOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_enabled") };
        _lightCueEnableOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        AddChild(_lightCueEnableOverrideCheck);

        _lightCueEnabledValCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_enabled") };
        _lightCueEnabledValCheck.Toggled += _ => ApplyLightCueFromUi();
        AddChild(_lightCueEnabledValCheck);

        _lightCueColorOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_color") };
        _lightCueColorOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        AddChild(_lightCueColorOverrideCheck);

        _lightCueColorPicker = new ColorPickerButton
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 26),
            EditAlpha = false
        };
        _lightCueColorPicker.ColorChanged += _ => ApplyLightCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_color"), _lightCueColorPicker));

        _lightCueEnergyOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_energy") };
        _lightCueEnergyOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        AddChild(_lightCueEnergyOverrideCheck);

        _lightCueEnergySpin = new SpinBox { MinValue = 0.0, MaxValue = 500.0, Step = 0.1, AllowGreater = true };
        _lightCueEnergySpin.ValueChanged += _ => ApplyLightCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_energy"), _lightCueEnergySpin));

        _lightCueShadowOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_shadows") };
        _lightCueShadowOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        AddChild(_lightCueShadowOverrideCheck);

        _lightCueShadowValCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cast_shadows") };
        _lightCueShadowValCheck.Toggled += _ => ApplyLightCueFromUi();
        AddChild(_lightCueShadowValCheck);

        _lightCueRangeOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_range") };
        _lightCueRangeOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        AddChild(_lightCueRangeOverrideCheck);

        _lightCueRangeSpin = new SpinBox { MinValue = 0.2, MaxValue = 500.0, Step = 0.25, Format = "%s m", AllowGreater = true };
        _lightCueRangeSpin.ValueChanged += _ => ApplyLightCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_range"), _lightCueRangeSpin));

        _lightCueSpotOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_spot") };
        _lightCueSpotOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        AddChild(_lightCueSpotOverrideCheck);

        _lightCueSpotAngleSpin = new SpinBox { MinValue = 2.0, MaxValue = 89.0, Step = 1.0, Format = "%s deg" };
        _lightCueSpotAngleSpin.ValueChanged += _ => ApplyLightCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_spot_angle"), _lightCueSpotAngleSpin));

        _deleteLightCueBtn = new Button { Text = Loc.T("sequencer_inspector.delete_light_cue") };
        _deleteLightCueBtn.Pressed += () =>
        {
            if (Project is not null && Selection.TrackId is string lid && Selection.ItemId is string cid)
            {
                History.Execute(new RemoveSceneLightCueCommand(Project, lid, cid), allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_deleteLightCueBtn);
    }

    public override void Refresh()
    {
        if (Project is null ||
            Selection.TrackId is not string lightId ||
            Selection.ItemId is not string cueId ||
            Project.TryGetLight(lightId) is not SceneLight light ||
            Project.TryGetLightCue(lightId, cueId) is not SceneLightCue cue)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.header_light_cue", cue.EffectiveLabel, light.DisplayName));
        Visible = true;

        _lightCueLabelEdit.Text = cue.Label ?? string.Empty;
        _lightCueStartSpin.Value = cue.StartTime;
        _lightCueTransitionSpin.Value = cue.TransitionSeconds;

        _lightCueEnableOverrideCheck.ButtonPressed = cue.Enabled.HasValue;
        _lightCueEnabledValCheck.ButtonPressed = cue.Enabled ?? light.Enabled;
        _lightCueEnabledValCheck.Disabled = !cue.Enabled.HasValue;

        _lightCueColorOverrideCheck.ButtonPressed = cue.Color.HasValue;
        var col = cue.Color ?? light.Color;
        _lightCueColorPicker.Color = new Color(col.R, col.G, col.B, 1f);
        _lightCueColorPicker.Disabled = !cue.Color.HasValue;

        _lightCueEnergyOverrideCheck.ButtonPressed = cue.Energy.HasValue;
        _lightCueEnergySpin.Value = cue.Energy ?? light.Energy;
        _lightCueEnergySpin.Editable = cue.Energy.HasValue;

        _lightCueShadowOverrideCheck.ButtonPressed = cue.CastShadows.HasValue;
        _lightCueShadowValCheck.ButtonPressed = cue.CastShadows ?? light.CastShadows;
        _lightCueShadowValCheck.Disabled = !cue.CastShadows.HasValue;

        _lightCueRangeOverrideCheck.ButtonPressed = cue.Range.HasValue;
        _lightCueRangeSpin.Value = cue.Range ?? light.Range;
        _lightCueRangeSpin.Editable = cue.Range.HasValue;

        var isSpot = light.Kind == SceneLightKind.Spot;
        _lightCueSpotOverrideCheck.Visible = isSpot;
        _lightCueSpotAngleSpin.GetParent<Control>().Visible = isSpot;
        _lightCueSpotOverrideCheck.ButtonPressed = cue.SpotAngleDegrees.HasValue;
        _lightCueSpotAngleSpin.Value = cue.SpotAngleDegrees ?? light.SpotAngleDegrees;
        _lightCueSpotAngleSpin.Editable = cue.SpotAngleDegrees.HasValue;
    }

    private void ApplyLightCueFromUi()
    {
        if (SuppressEvents || Project is null ||
            Selection.TrackId is not string lightId ||
            Selection.ItemId is not string cueId ||
            Project.TryGetLightCue(lightId, cueId) is not SceneLightCue existing)
        {
            return;
        }

        var col = _lightCueColorPicker.Color;
        var labelTrimmed = _lightCueLabelEdit.Text.Trim();
        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(labelTrimmed) ? null : labelTrimmed,
            StartTime = MathF.Max(0f, (float)_lightCueStartSpin.Value),
            TransitionSeconds = MathF.Max(0f, (float)_lightCueTransitionSpin.Value),
            Enabled = _lightCueEnableOverrideCheck.ButtonPressed ? _lightCueEnabledValCheck.ButtonPressed : null,
            Color = _lightCueColorOverrideCheck.ButtonPressed ? new SceneColor(col.R, col.G, col.B, 1f) : null,
            Energy = _lightCueEnergyOverrideCheck.ButtonPressed ? MathF.Max(0f, (float)_lightCueEnergySpin.Value) : null,
            CastShadows = _lightCueShadowOverrideCheck.ButtonPressed ? _lightCueShadowValCheck.ButtonPressed : null,
            Range = _lightCueRangeOverrideCheck.ButtonPressed ? Math.Clamp((float)_lightCueRangeSpin.Value, 0.2f, 500f) : null,
            SpotAngleDegrees = _lightCueSpotOverrideCheck.ButtonPressed ? Math.Clamp((float)_lightCueSpotAngleSpin.Value, 2f, 89f) : null
        };

        if (updated != existing)
            History.Execute(new UpdateSceneLightCueCommand(Project, lightId, updated));
    }
}
