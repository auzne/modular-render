using System;
using Godot;
using ModularRender.Core.Audio;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="SceneLight"/>.
/// </summary>
public sealed partial class SceneLightInspectorSection : SequencerInspectorSectionBase
{
    private static readonly SceneLightKind[] LightKindOrder =
    [
        SceneLightKind.Point,
        SceneLightKind.Spot,
        SceneLightKind.Area
    ];

    private readonly LineEdit _lightNameEdit;
    private readonly OptionButton _lightKindOption;
    private readonly CheckBox _lightEnabledCheck;
    private readonly HBoxContainer _lightTransformCueHintRow;
    private readonly Label _lightTransformCueHintLabel;
    private readonly SpinBox _lightPosXSpin;
    private readonly SpinBox _lightPosYSpin;
    private readonly SpinBox _lightPosZSpin;
    private readonly SpinBox _lightPitchSpin;
    private readonly SpinBox _lightYawSpin;
    private readonly SpinBox _lightRollSpin;
    private readonly Button _lightAddTransformCueBtn;
    private readonly ColorPickerButton _lightColorPicker;
    private readonly SpinBox _lightEnergySpin;
    private readonly SpinBox _lightRangeSpin;
    private readonly SpinBox _lightAttenSpin;
    private readonly CheckBox _lightShadowsCheck;
    private readonly SpinBox _lightShadowRadiusSpin;
    private readonly VBoxContainer _lightSpotBox;
    private readonly SpinBox _lightSpotAngleSpin;
    private readonly SpinBox _lightSpotAttenSpin;
    private readonly VBoxContainer _lightAreaBox;
    private readonly SpinBox _lightAreaWidthSpin;
    private readonly SpinBox _lightAreaHeightSpin;
    private readonly CheckBox _lightAudioReactiveCheck;
    private readonly VBoxContainer _lightAudioReactiveBox;
    private readonly OptionButton _lightAudioReactiveModeOption;
    private readonly SpinBox _lightAudioReactiveBoostSpin;
    private readonly SpinBox _lightAudioReactiveThresholdSpin;
    private readonly Button _lightAddCueBtn;
    private readonly Button _removeLightBtn;

    public SceneLightInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _lightNameEdit = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightNameEdit.TextSubmitted += _ => ApplyLightFromUi();
        _lightNameEdit.FocusExited += ApplyLightFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_name"), _lightNameEdit));

        _lightKindOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightKindOption.AddItem(Loc.T("sequencer_inspector.light_kind_point"));
        _lightKindOption.AddItem(Loc.T("sequencer_inspector.light_kind_spot"));
        _lightKindOption.AddItem(Loc.T("sequencer_inspector.light_kind_area"));
        _lightKindOption.ItemSelected += _ => ApplyLightFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_kind"), _lightKindOption));

        _lightEnabledCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_enabled") };
        _lightEnabledCheck.Toggled += _ => ApplyLightFromUi();
        AddChild(_lightEnabledCheck);

        (_lightTransformCueHintRow, _lightTransformCueHintLabel) = CreateTransformCueHintRow();
        AddChild(_lightTransformCueHintRow);

        _lightPosXSpin = new SpinBox { MinValue = -500.0, MaxValue = 500.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _lightPosYSpin = new SpinBox { MinValue = -500.0, MaxValue = 500.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _lightPosZSpin = new SpinBox { MinValue = -500.0, MaxValue = 500.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _lightPosXSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: true, editRot: false);
        _lightPosYSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: true, editRot: false);
        _lightPosZSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: true, editRot: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _lightPosXSpin));
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _lightPosYSpin));
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _lightPosZSpin));

        _lightPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 1.0, Format = "%s deg" };
        _lightYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 1.0, Format = "%s deg" };
        _lightRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 1.0, Format = "%s deg" };
        _lightPitchSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: false, editRot: true);
        _lightYawSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: false, editRot: true);
        _lightRollSpin.ValueChanged += _ => ApplyLightTransformChannel(editPos: false, editRot: true);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _lightPitchSpin));
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _lightYawSpin));
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _lightRollSpin));

        _lightAddTransformCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.key_transform_cue"),
            TooltipText = Loc.T("sequencer_inspector.key_transform_cue_light_tooltip")
        };
        _lightAddTransformCueBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string lid)
                Context.RequestAddTransformCue(SceneTransformCueTargetKind.Light, lid);
        };
        AddChild(_lightAddTransformCueBtn);

        AddChild(new HSeparator());

        _lightColorPicker = new ColorPickerButton
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 26),
            EditAlpha = false
        };
        _lightColorPicker.ColorChanged += _ => ApplyLightFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_color"), _lightColorPicker));

        _lightEnergySpin = new SpinBox { MinValue = 0.0, MaxValue = 500.0, Step = 0.1, AllowGreater = true };
        _lightEnergySpin.ValueChanged += _ => ApplyLightFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_energy"), _lightEnergySpin));

        _lightRangeSpin = new SpinBox { MinValue = 0.2, MaxValue = 500.0, Step = 0.25, Format = "%s m", AllowGreater = true };
        _lightRangeSpin.ValueChanged += _ => ApplyLightFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_range"), _lightRangeSpin));

        _lightAttenSpin = new SpinBox { MinValue = 0.05, MaxValue = 8.0, Step = 0.05 };
        _lightAttenSpin.ValueChanged += _ => ApplyLightFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_attenuation"), _lightAttenSpin));

        _lightShadowsCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_cast_shadows") };
        _lightShadowsCheck.Toggled += _ => ApplyLightFromUi();
        AddChild(_lightShadowsCheck);

        _lightShadowRadiusSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.02, Format = "%s m" };
        _lightShadowRadiusSpin.ValueChanged += _ => ApplyLightFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_shadow_radius"), _lightShadowRadiusSpin));

        _lightSpotBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _lightSpotAngleSpin = new SpinBox { MinValue = 2.0, MaxValue = 89.0, Step = 1.0, Format = "%s deg" };
        _lightSpotAngleSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightSpotBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_spot_angle"), _lightSpotAngleSpin));

        _lightSpotAttenSpin = new SpinBox { MinValue = 0.1, MaxValue = 8.0, Step = 0.05 };
        _lightSpotAttenSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightSpotBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_spot_softness"), _lightSpotAttenSpin));
        AddChild(_lightSpotBox);

        _lightAreaBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _lightAreaWidthSpin = new SpinBox { MinValue = 0.05, MaxValue = 50.0, Step = 0.1, Format = "%s m" };
        _lightAreaWidthSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightAreaBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_area_width"), _lightAreaWidthSpin));

        _lightAreaHeightSpin = new SpinBox { MinValue = 0.05, MaxValue = 50.0, Step = 0.1, Format = "%s m" };
        _lightAreaHeightSpin.ValueChanged += _ => ApplyLightFromUi();
        _lightAreaBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_field_area_height"), _lightAreaHeightSpin));
        AddChild(_lightAreaBox);

        AddChild(new HSeparator());

        _lightAudioReactiveCheck = new CheckBox { Text = Loc.T("sequencer_inspector.light_audio_reactive") };
        AddChild(_lightAudioReactiveCheck);

        _lightAudioReactiveBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _lightAudioReactiveCheck.Toggled += on =>
        {
            _lightAudioReactiveBox.Visible = on;
            ApplyLightFromUi();
        };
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
        AddChild(_lightAudioReactiveBox);

        AddChild(new HSeparator());

        _lightAddCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.light_add_cue"),
            TooltipText = Loc.T("sequencer_inspector.light_add_cue_tooltip")
        };
        _lightAddCueBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string lid)
                Context.RequestAddLightCue(lid);
        };
        AddChild(_lightAddCueBtn);

        _removeLightBtn = new Button { Text = Loc.T("sequencer_inspector.delete_light") };
        _removeLightBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string lid)
            {
                History.Execute(new RemoveSceneLightCommand(Project, lid), allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_removeLightBtn);
    }

    public override void Refresh()
    {
        if (Project is null || Selection.ItemId is not string lightId || Project.TryGetLight(lightId) is not SceneLight light)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.header_light", light.DisplayName));
        Visible = true;

        _lightNameEdit.Text = light.DisplayName;
        var kindIdx = Array.IndexOf(LightKindOrder, light.Kind);
        _lightKindOption.Selected = kindIdx >= 0 ? kindIdx : 0;
        _lightEnabledCheck.ButtonPressed = light.Enabled;

        var playhead = Context.GetPlayheadTime();
        var cueTime = TransformCueEvaluator.NormalizeCueTime(playhead);
        var isKeyingCue = cueTime > 0f;
        _lightTransformCueHintRow.Visible = isKeyingCue;
        if (isKeyingCue)
            _lightTransformCueHintLabel.Text = Loc.Format("sequencer_inspector.keying_transform_cue_at", cueTime);

        var evalSample = Context.EvaluationSampleProvider?.Invoke();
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

    private void ApplyLightTransformChannel(bool editPos, bool editRot)
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string lightId ||
            Project.TryGetLight(lightId) is not SceneLight existing)
        {
            return;
        }

        var cueTime = TransformCueEvaluator.NormalizeCueTime(Context.GetPlayheadTime());
        var newPos = new SceneVec3((float)_lightPosXSpin.Value, (float)_lightPosYSpin.Value, (float)_lightPosZSpin.Value);
        var newPitch = (float)_lightPitchSpin.Value;
        var newYaw = (float)_lightYawSpin.Value;
        var newRoll = (float)_lightRollSpin.Value;

        if (cueTime > 0f)
        {
            History.Execute(new UpsertTransformCueCommand(
                Project,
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
            History.Execute(new UpdateSceneLightCommand(Project, existing with { Transform = updatedT }));
    }

    private void ApplyLightFromUi()
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string lightId ||
            Project.TryGetLight(lightId) is not SceneLight existing)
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
            History.Execute(new UpdateSceneLightCommand(Project, updated));
    }
}
