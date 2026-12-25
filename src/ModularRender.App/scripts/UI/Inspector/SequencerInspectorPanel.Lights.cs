using System;
using System.Linq;
using Godot;
using ModularRender.Core.Audio;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class SequencerInspectorPanel
{
    private static readonly SceneLightKind[] LightKindOrder =
    [
        SceneLightKind.Point,
        SceneLightKind.Spot,
        SceneLightKind.Area
    ];

    // Placeable Scene Light section (Step 6.5)
    private VBoxContainer _lightBox = null!;
    private LineEdit _lightNameEdit = null!;
    private OptionButton _lightKindOption = null!;
    private CheckBox _lightEnabledCheck = null!;
    private HBoxContainer _lightTransformCueHintRow = null!;
    private Label _lightTransformCueHintLabel = null!;
    private SpinBox _lightPosXSpin = null!;
    private SpinBox _lightPosYSpin = null!;
    private SpinBox _lightPosZSpin = null!;
    private SpinBox _lightPitchSpin = null!;
    private SpinBox _lightYawSpin = null!;
    private SpinBox _lightRollSpin = null!;
    private Button _lightAddTransformCueBtn = null!;
    private ColorPickerButton _lightColorPicker = null!;
    private SpinBox _lightEnergySpin = null!;
    private SpinBox _lightRangeSpin = null!;
    private SpinBox _lightAttenSpin = null!;
    private CheckBox _lightShadowsCheck = null!;
    private SpinBox _lightShadowRadiusSpin = null!;
    private VBoxContainer _lightSpotBox = null!;
    private SpinBox _lightSpotAngleSpin = null!;
    private SpinBox _lightSpotAttenSpin = null!;
    private VBoxContainer _lightAreaBox = null!;
    private SpinBox _lightAreaWidthSpin = null!;
    private SpinBox _lightAreaHeightSpin = null!;
    private CheckBox _lightAudioReactiveCheck = null!;
    private VBoxContainer _lightAudioReactiveBox = null!;
    private OptionButton _lightAudioReactiveModeOption = null!;
    private SpinBox _lightAudioReactiveBoostSpin = null!;
    private SpinBox _lightAudioReactiveThresholdSpin = null!;
    private Button _lightAddCueBtn = null!;
    private Button _removeLightBtn = null!;

    // Scene Light Cue section (Step 6.5)
    private VBoxContainer _lightCueBox = null!;
    private LineEdit _lightCueLabelEdit = null!;
    private SpinBox _lightCueStartSpin = null!;
    private SpinBox _lightCueTransitionSpin = null!;
    private CheckBox _lightCueEnableOverrideCheck = null!;
    private CheckBox _lightCueEnabledValCheck = null!;
    private CheckBox _lightCueColorOverrideCheck = null!;
    private ColorPickerButton _lightCueColorPicker = null!;
    private CheckBox _lightCueEnergyOverrideCheck = null!;
    private SpinBox _lightCueEnergySpin = null!;
    private CheckBox _lightCueShadowOverrideCheck = null!;
    private CheckBox _lightCueShadowValCheck = null!;
    private CheckBox _lightCueRangeOverrideCheck = null!;
    private SpinBox _lightCueRangeSpin = null!;
    private CheckBox _lightCueSpotOverrideCheck = null!;
    private SpinBox _lightCueSpotAngleSpin = null!;
    private Button _deleteLightCueBtn = null!;

    public event Action<string>? AddLightCueRequested;

    private void BuildLightSections(VBoxContainer root)
    {
        // --- Placeable Scene Light Inspector ---
        _lightBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_lightBox);

        _lightNameEdit = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightNameEdit.TextSubmitted += _ => ApplyLightFromUi();
        _lightNameEdit.FocusExited += () => ApplyLightFromUi();
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_name"), _lightNameEdit));

        _lightKindOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightKindOption.AddItem(Loc.T("sequencer_inspector.light_kind_point"));
        _lightKindOption.AddItem(Loc.T("sequencer_inspector.light_kind_spot"));
        _lightKindOption.AddItem(Loc.T("sequencer_inspector.light_kind_area"));
        _lightKindOption.ItemSelected += _ => ApplyLightFromUi();
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_kind"), _lightKindOption));

        _lightEnabledCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_enabled") };
        _lightEnabledCheck.Toggled += _ => ApplyLightFromUi();
        _lightBox.AddChild(_lightEnabledCheck);

        (_lightTransformCueHintRow, _lightTransformCueHintLabel) = CreateTransformCueHintRow();
        _lightBox.AddChild(_lightTransformCueHintRow);

        _lightPosXSpin = new SpinBox { MinValue = -500.0, MaxValue = 500.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _lightPosYSpin = new SpinBox { MinValue = -500.0, MaxValue = 500.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _lightPosZSpin = new SpinBox { MinValue = -500.0, MaxValue = 500.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _lightPosXSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: true, editRot: false);
        _lightPosYSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: true, editRot: false);
        _lightPosZSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: true, editRot: false);
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _lightPosXSpin));
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _lightPosYSpin));
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _lightPosZSpin));

        _lightPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 1.0, Format = "%s deg" };
        _lightYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 1.0, Format = "%s deg" };
        _lightRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 1.0, Format = "%s deg" };
        _lightPitchSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: false, editRot: true);
        _lightYawSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: false, editRot: true);
        _lightRollSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: false, editRot: true);
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _lightPitchSpin));
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _lightYawSpin));
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _lightRollSpin));

        _lightAddTransformCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.key_transform_cue"),
            TooltipText = Loc.T("sequencer_inspector.key_transform_cue_light_tooltip")
        };
        _lightAddTransformCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string lid)
                AddTransformCueRequested?.Invoke(SceneTransformCueTargetKind.Light, lid);
        };
        _lightBox.AddChild(_lightAddTransformCueBtn);

        _lightBox.AddChild(new HSeparator());

        _lightColorPicker = new ColorPickerButton
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 26),
            EditAlpha = false
        };
        _lightColorPicker.ColorChanged += _ => ApplyLightFromUi();
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_color"), _lightColorPicker));

        _lightEnergySpin = new SpinBox { MinValue = 0.0, MaxValue = 500.0, Step = 0.1, AllowGreater = true };
        _lightEnergySpin.ValueChanged += _ => ApplyLightFromUi();
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_energy"), _lightEnergySpin));

        _lightRangeSpin = new SpinBox { MinValue = 0.2, MaxValue = 500.0, Step = 0.25, Format = "%s m", AllowGreater = true };
        _lightRangeSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_range"), _lightRangeSpin));

        _lightAttenSpin = new SpinBox { MinValue = 0.05, MaxValue = 8.0, Step = 0.05 };
        _lightAttenSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_attenuation"), _lightAttenSpin));

        _lightShadowsCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cast_shadows") };
        _lightShadowsCheck.Toggled += _ => ApplyLightFromUi();
        _lightBox.AddChild(_lightShadowsCheck);

        _lightShadowRadiusSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.02, Format = "%s m" };
        _lightShadowRadiusSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_shadow_radius"), _lightShadowRadiusSpin));

        _lightSpotBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _lightSpotAngleSpin = new SpinBox { MinValue = 2.0, MaxValue = 89.0, Step = 1.0, Format = "%s deg" };
        _lightSpotAngleSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightSpotBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_spot_angle"), _lightSpotAngleSpin));

        _lightSpotAttenSpin = new SpinBox { MinValue = 0.1, MaxValue = 8.0, Step = 0.05 };
        _lightSpotAttenSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightSpotBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_spot_softness"), _lightSpotAttenSpin));
        _lightBox.AddChild(_lightSpotBox);

        _lightAreaBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _lightAreaWidthSpin = new SpinBox { MinValue = 0.05, MaxValue = 50.0, Step = 0.1, Format = "%s m" };
        _lightAreaWidthSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightAreaBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_area_width"), _lightAreaWidthSpin));

        _lightAreaHeightSpin = new SpinBox { MinValue = 0.05, MaxValue = 50.0, Step = 0.1, Format = "%s m" };
        _lightAreaHeightSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightAreaBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_area_height"), _lightAreaHeightSpin));
        _lightBox.AddChild(_lightAreaBox);

        _lightBox.AddChild(new HSeparator());

        _lightAudioReactiveCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_audio_reactive") };
        _lightAudioReactiveCheck.Toggled += on =>
        {
            _lightAudioReactiveBox.Visible = on;
            ApplyLightFromUi();
        };
        _lightBox.AddChild(_lightAudioReactiveCheck);

        _lightAudioReactiveBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _lightAudioReactiveModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightAudioReactiveModeOption.AddItem(Loc.T("sequencer_inspector.light_audio_mode_rms"), (int)AudioReactiveMode.RmsEnvelope);
        _lightAudioReactiveModeOption.AddItem(Loc.T("sequencer_inspector.light_audio_mode_peak"), (int)AudioReactiveMode.PeakAmplitude);
        _lightAudioReactiveModeOption.AddItem(Loc.T("sequencer_inspector.light_audio_mode_beat"), (int)AudioReactiveMode.BeatPulse);
        _lightAudioReactiveModeOption.ItemSelected += _ => ApplyLightFromUi();
        _lightAudioReactiveBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_audio_reactive_mode"), _lightAudioReactiveModeOption));

        _lightAudioReactiveBoostSpin = new SpinBox { MinValue = 0.0, MaxValue = 100.0, Step = 0.25, Value = 3.0, AllowGreater = true };
        _lightAudioReactiveBoostSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightAudioReactiveBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_audio_reactive_boost"), _lightAudioReactiveBoostSpin));

        _lightAudioReactiveThresholdSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.95, Step = 0.02, Value = 0.05 };
        _lightAudioReactiveThresholdSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightAudioReactiveBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_audio_reactive_threshold"), _lightAudioReactiveThresholdSpin));
        _lightBox.AddChild(_lightAudioReactiveBox);

        _lightBox.AddChild(new HSeparator());

        _lightAddCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.light_add_cue"),
            TooltipText = Loc.T("sequencer_inspector.light_add_cue_tooltip")
        };
        _lightAddCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string lid)
                AddLightCueRequested?.Invoke(lid);
        };
        _lightBox.AddChild(_lightAddCueBtn);

        _removeLightBtn = new Button { Text = Loc.T("sequencer_inspector.delete_light") };
        _removeLightBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string lid)
            {
                _history.Execute(new RemoveSceneLightCommand(_project, lid), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _lightBox.AddChild(_removeLightBtn);

        // --- Scene Light Cue Inspector ---
        _lightCueBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_lightCueBox);

        _lightCueLabelEdit = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightCueLabelEdit.TextSubmitted += _ => ApplyLightCueFromUi();
        _lightCueLabelEdit.FocusExited += () => ApplyLightCueFromUi();
        _lightCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _lightCueLabelEdit));

        _lightCueStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Format = "%s s", AllowGreater = true };
        _lightCueStartSpin.ValueChanged += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start"), _lightCueStartSpin));

        _lightCueTransitionSpin = new SpinBox { MinValue = 0.0, MaxValue = 30.0, Step = 0.05, Format = "%s s" };
        _lightCueTransitionSpin.ValueChanged += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_blend_dur"), _lightCueTransitionSpin));

        _lightCueBox.AddChild(new HSeparator());

        _lightCueEnableOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_enabled") };
        _lightCueEnableOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(_lightCueEnableOverrideCheck);

        _lightCueEnabledValCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_enabled") };
        _lightCueEnabledValCheck.Toggled += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(_lightCueEnabledValCheck);

        _lightCueColorOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_color") };
        _lightCueColorOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(_lightCueColorOverrideCheck);

        _lightCueColorPicker = new ColorPickerButton
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 26),
            EditAlpha = false
        };
        _lightCueColorPicker.ColorChanged += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_color"), _lightCueColorPicker));

        _lightCueEnergyOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_energy") };
        _lightCueEnergyOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(_lightCueEnergyOverrideCheck);

        _lightCueEnergySpin = new SpinBox { MinValue = 0.0, MaxValue = 500.0, Step = 0.1, AllowGreater = true };
        _lightCueEnergySpin.ValueChanged += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_energy"), _lightCueEnergySpin));

        _lightCueShadowOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_shadows") };
        _lightCueShadowOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(_lightCueShadowOverrideCheck);

        _lightCueShadowValCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cast_shadows") };
        _lightCueShadowValCheck.Toggled += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(_lightCueShadowValCheck);

        _lightCueRangeOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_range") };
        _lightCueRangeOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(_lightCueRangeOverrideCheck);

        _lightCueRangeSpin = new SpinBox { MinValue = 0.2, MaxValue = 500.0, Step = 0.25, Format = "%s m", AllowGreater = true };
        _lightCueRangeSpin.ValueChanged += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_range"), _lightCueRangeSpin));

        _lightCueSpotOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cue_override_spot") };
        _lightCueSpotOverrideCheck.Toggled += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(_lightCueSpotOverrideCheck);

        _lightCueSpotAngleSpin = new SpinBox { MinValue = 2.0, MaxValue = 89.0, Step = 1.0, Format = "%s deg" };
        _lightCueSpotAngleSpin.ValueChanged += _ => ApplyLightCueFromUi();
        _lightCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_spot_angle"), _lightCueSpotAngleSpin));

        _deleteLightCueBtn = new Button { Text = Loc.T("sequencer_inspector.delete_light_cue") };
        _deleteLightCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.TrackId is string lid && _selection.ItemId is string cid)
            {
                _history.Execute(new RemoveSceneLightCueCommand(_project, lid, cid), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _lightCueBox.AddChild(_deleteLightCueBtn);
    }

    private void RefreshLightInspector()
    {
        if (_project is null || _selection.ItemId is not string lightId || _project.TryGetLight(lightId) is not SceneLight light)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_light", light.DisplayName);
        _lightBox.Visible = true;

        _lightNameEdit.Text = light.DisplayName;
        var kindIdx = Array.IndexOf(LightKindOrder, light.Kind);
        _lightKindOption.Selected = kindIdx >= 0 ? kindIdx : 0;
        _lightEnabledCheck.ButtonPressed = light.Enabled;

        var playhead = _getPlayheadTime();
        var cueTime = TransformCueEvaluator.NormalizeCueTime(playhead);
        var isKeyingCue = cueTime > 0f;
        _lightTransformCueHintRow.Visible = isKeyingCue;
        if (isKeyingCue)
            _lightTransformCueHintLabel.Text = Loc.Format("sequencer_inspector.keying_transform_cue_at", cueTime);

        var evalSample = EvaluationSampleProvider?.Invoke();
        var evalTransform = evalSample is not null && evalSample.LightsById.TryGetValue(lightId, out var ev)
            ? ev.WorldTransform
            : TransformCueEvaluator.EvaluateStaticTransform(light.Transform, light.TransformCues, playhead);

        _lightPosXSpin.Value = evalTransform.Position.X;
        _lightPosYSpin.Value = evalTransform.Position.Y;
        _lightPosZSpin.Value = evalTransform.Position.Z;
        _lightPitchSpin.Value = evalTransform.PitchDegrees;
        _lightYawSpin.Value = evalTransform.YawDegrees;
        _lightRollSpin.Value = evalTransform.RollDegrees;

        _lightColorPicker.Color = new Color(light.Color.R, light.Color.G, light.Color.B, 1f);
        _lightEnergySpin.Value = light.Energy;
        _lightRangeSpin.Value = light.Range;
        _lightAttenSpin.Value = light.Attenuation;
        _lightShadowsCheck.ButtonPressed = light.CastShadows;
        _lightShadowRadiusSpin.Value = light.ShadowRadius;

        _lightSpotBox.Visible = light.Kind == SceneLightKind.Spot;
        _lightSpotAngleSpin.Value = light.SpotAngleDegrees;
        _lightSpotAttenSpin.Value = light.SpotAttenuation;

        _lightAreaBox.Visible = light.Kind == SceneLightKind.Area;
        _lightAreaWidthSpin.Value = light.AreaWidth;
        _lightAreaHeightSpin.Value = light.AreaHeight;

        var ar = light.AudioReactive;
        var arEnabled = ar is { Enabled: true };
        _lightAudioReactiveCheck.ButtonPressed = arEnabled;
        _lightAudioReactiveBox.Visible = arEnabled;
        var modeIdx = _lightAudioReactiveModeOption.GetItemIndex((int)(ar?.Mode ?? AudioReactiveMode.RmsEnvelope));
        _lightAudioReactiveModeOption.Selected = modeIdx >= 0 ? modeIdx : 0;
        _lightAudioReactiveBoostSpin.Value = ar?.MaxOutput ?? 3.0f;
        _lightAudioReactiveThresholdSpin.Value = ar?.Threshold ?? 0.05f;
    }

    private void RefreshLightCueInspector()
    {
        if (_project is null ||
            _selection.TrackId is not string lightId ||
            _selection.ItemId is not string cueId ||
            _project.TryGetLight(lightId) is not SceneLight light ||
            _project.TryGetLightCue(lightId, cueId) is not SceneLightCue cue)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_light_cue", cue.EffectiveLabel, light.DisplayName);
        _lightCueBox.Visible = true;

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

    private void ApplyLightTransformChannel(bool editPos, bool editRot)
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string lightId ||
            _project.TryGetLight(lightId) is not SceneLight existing)
        {
            return;
        }

        var cueTime = TransformCueEvaluator.NormalizeCueTime(_getPlayheadTime());
        var newPos = new SceneVec3((float)_lightPosXSpin.Value, (float)_lightPosYSpin.Value, (float)_lightPosZSpin.Value);
        var newPitch = (float)_lightPitchSpin.Value;
        var newYaw = (float)_lightYawSpin.Value;
        var newRoll = (float)_lightRollSpin.Value;

        if (cueTime > 0f)
        {
            _history.Execute(new UpsertTransformCueCommand(
                _project,
                SceneTransformCueTargetKind.Light,
                lightId,
                cueTime,
                position: editPos ? newPos : null,
                yawDegrees: editRot ? newYaw : null,
                pitchDegrees: editRot ? newPitch : null,
                rollDegrees: editRot ? newRoll : null));
            return;
        }

        var updatedT = existing.Transform with
        {
            Position = editPos ? newPos : existing.Transform.Position,
            PitchDegrees = editRot ? newPitch : existing.Transform.PitchDegrees,
            YawDegrees = editRot ? newYaw : existing.Transform.YawDegrees,
            RollDegrees = editRot ? newRoll : existing.Transform.RollDegrees
        };

        if (updatedT != existing.Transform)
            _history.Execute(new UpdateSceneLightCommand(_project, existing with { Transform = updatedT }));
    }

    private void ApplyLightFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string lightId ||
            _project.TryGetLight(lightId) is not SceneLight existing)
        {
            return;
        }

        var kind = LightKindOrder[Math.Clamp(_lightKindOption.Selected, 0, LightKindOrder.Length - 1)];
        var name = string.IsNullOrWhiteSpace(_lightNameEdit.Text) ? existing.DisplayName : _lightNameEdit.Text.Trim();
        var col = _lightColorPicker.Color;

        var updated = existing with
        {
            DisplayName = name,
            Kind = kind,
            Enabled = _lightEnabledCheck.ButtonPressed,
            Color = new SceneColor(col.R, col.G, col.B, 1f),
            Energy = MathF.Max(0f, (float)_lightEnergySpin.Value),
            Range = Math.Clamp((float)_lightRangeSpin.Value, 0.2f, 500f),
            Attenuation = Math.Clamp((float)_lightAttenSpin.Value, 0.05f, 8f),
            CastShadows = _lightShadowsCheck.ButtonPressed,
            ShadowRadius = Math.Clamp((float)_lightShadowRadiusSpin.Value, 0f, 10f),
            SpotAngleDegrees = Math.Clamp((float)_lightSpotAngleSpin.Value, 2f, 89f),
            SpotAttenuation = Math.Clamp((float)_lightSpotAttenSpin.Value, 0.1f, 8f),
            AreaWidth = Math.Clamp((float)_lightAreaWidthSpin.Value, 0.05f, 50f),
            AreaHeight = Math.Clamp((float)_lightAreaHeightSpin.Value, 0.05f, 50f),
            AudioReactive = _lightAudioReactiveCheck.ButtonPressed
                ? (existing.AudioReactive ?? new AudioReactiveBinding()) with
                {
                    Enabled = true,
                    Mode = (AudioReactiveMode)_lightAudioReactiveModeOption.GetSelectedId(),
                    MinOutput = 0f,
                    MaxOutput = MathF.Max(0f, (float)_lightAudioReactiveBoostSpin.Value),
                    Threshold = Math.Clamp((float)_lightAudioReactiveThresholdSpin.Value, 0f, 0.95f)
                }
                : (existing.AudioReactive is not null ? existing.AudioReactive with { Enabled = false } : null)
        };

        if (updated != existing)
            _history.Execute(new UpdateSceneLightCommand(_project, updated));
    }

    private void ApplyLightCueFromUi()
    {
        if (_suppressEvents || _project is null ||
            _selection.TrackId is not string lightId ||
            _selection.ItemId is not string cueId ||
            _project.TryGetLightCue(lightId, cueId) is not SceneLightCue existing)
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
            _history.Execute(new UpdateSceneLightCueCommand(_project, lightId, updated));
    }
}
