using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="CameraShot"/>.
/// </summary>
public sealed partial class CameraShotInspectorSection : SequencerInspectorSectionBase
{
    private static readonly DirectorShotPreset[] PresetOrder =
    [
        DirectorShotPreset.EstablishingWide,
        DirectorShotPreset.MediumTracking,
        DirectorShotPreset.OverTheShoulder,
        DirectorShotPreset.CloseUpPortrait,
        DirectorShotPreset.HeroOrbit,
        DirectorShotPreset.DollyPath,
        DirectorShotPreset.ManualKeyframes
    ];

    private static readonly CameraDollyLookAtMode[] DollyLookAtOrder =
    [
        CameraDollyLookAtMode.TargetActor,
        CameraDollyLookAtMode.PathTangent,
        CameraDollyLookAtMode.FixedPoint
    ];

    private static readonly HumanoidBone[] TargetBoneOrder =
    [
        HumanoidBone.Chest,
        HumanoidBone.Head,
        HumanoidBone.UpperChest,
        HumanoidBone.Hips
    ];

    private readonly OptionButton _camPresetOption;
    private readonly OptionButton _camTargetCharOption;
    private readonly OptionButton _camTargetBoneOption;
    private readonly OptionButton _camFramingOption;
    private readonly SpinBox _camStartSpin;
    private readonly SpinBox _camDurationSpin;
    private readonly SpinBox _camSmoothingSpin;
    private readonly Control _camOrbitSpeedRow;
    private readonly SpinBox _camOrbitSpeedSpin;
    private readonly CheckBox _camFovOverrideCheck;
    private readonly SpinBox _camFovSpin;
    private readonly AudioReactiveBindingEditor _camFovAudioEditor;
    private readonly CheckBox _camDistOverrideCheck;
    private readonly SpinBox _camDistSpin;
    private readonly CheckBox _camDofCheck;
    private readonly VBoxContainer _camKeyframesBox;
    private readonly Label _camKeyframesInfoLabel;
    private readonly OptionButton _camKfInterpOption;
    private readonly Button _captureKeyframeBtn;
    private readonly Button _clearKeyframesBtn;
    private readonly VBoxContainer _camDollyBox;
    private readonly OptionButton _camDollyLookAtOption;
    private readonly VBoxContainer _camDollyLookPtBox;
    private readonly SpinBox _camDollyLookXSpin;
    private readonly SpinBox _camDollyLookYSpin;
    private readonly SpinBox _camDollyLookZSpin;
    private readonly Button _saveShotPresetBtn;
    private readonly Button _deleteShotBtn;
    private readonly List<string?> _camCharTrackIds = [];

    public CameraShotInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _camPresetOption = new OptionButton();
        foreach (var p in PresetOrder)
            _camPresetOption.AddItem(CameraShot.GetPresetDisplayName(p));
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_preset"), _camPresetOption));

        _camTargetCharOption = new OptionButton();
        _camTargetCharOption.ItemSelected += _ => ApplyCameraShotFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_target_actor"), _camTargetCharOption));

        _camTargetBoneOption = new OptionButton();
        foreach (var b in TargetBoneOrder)
            _camTargetBoneOption.AddItem(b.ToString());
        _camTargetBoneOption.ItemSelected += _ => ApplyCameraShotFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_target_bone"), _camTargetBoneOption));

        _camPresetOption.ItemSelected += idx =>
        {
            if (SuppressEvents)
                return;

            var chosenPreset = PresetOrder[Math.Clamp((int)idx, 0, PresetOrder.Length - 1)];
            var recBone = CameraShot.GetDefaultTargetBone(chosenPreset);
            var boneIdx = Array.IndexOf(TargetBoneOrder, recBone);
            if (boneIdx >= 0)
            {
                RunSuppressed(() => _camTargetBoneOption.Selected = boneIdx);
            }

            ApplyCameraShotFromUi();
        };

        _camFramingOption = new OptionButton();
        _camFramingOption.AddItem(Loc.T("sequencer_inspector.framing_center"));
        _camFramingOption.AddItem(Loc.T("sequencer_inspector.framing_left_third"));
        _camFramingOption.AddItem(Loc.T("sequencer_inspector.framing_right_third"));
        _camFramingOption.ItemSelected += _ => ApplyCameraShotFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_framing"), _camFramingOption));

        _camStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _camStartSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_start"), _camStartSpin));

        _camDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 60.0, Step = 0.05, Format = "%s s" };
        _camDurationSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_duration"), _camDurationSpin));

        _camSmoothingSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.5, Step = 0.02, Format = "%s s" };
        _camSmoothingSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_smoothing"), _camSmoothingSpin));

        _camOrbitSpeedSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 2.0, Format = "%s deg/s" };
        _camOrbitSpeedSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camOrbitSpeedRow = MakeRow(Loc.T("sequencer_inspector.field_orbit_speed"), _camOrbitSpeedSpin);
        AddChild(_camOrbitSpeedRow);

        _camFovOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.cam_override_fov") };
        _camFovOverrideCheck.Toggled += _ => ApplyCameraShotFromUi();
        AddChild(_camFovOverrideCheck);

        _camFovSpin = new SpinBox { MinValue = 15.0, MaxValue = 110.0, Step = 1.0, Value = 45.0, Format = "%s deg" };
        _camFovSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_fov"), _camFovSpin));

        _camFovAudioEditor = new AudioReactiveBindingEditor(
            toggleText: Loc.T("sequencer_inspector.cam_fov_audio_reactive"),
            boostLabel: Loc.T("sequencer_inspector.cam_fov_audio_pulse"),
            minBoost: -30.0f,
            maxBoost: 30.0f,
            boostStep: 0.5f,
            defaultBoost: -6.0f,
            onChanged: ApplyCameraShotFromUi,
            boostFormat: "%s deg");
        AddChild(_camFovAudioEditor);

        _camDistOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.cam_override_dist") };
        _camDistOverrideCheck.Toggled += _ => ApplyCameraShotFromUi();
        AddChild(_camDistOverrideCheck);

        _camDistSpin = new SpinBox { MinValue = 0.4, MaxValue = 20.0, Step = 0.1, Value = 3.0, Format = "%s m" };
        _camDistSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_distance"), _camDistSpin));

        _camDofCheck = new CheckBox { Text = Loc.T("sequencer_inspector.cam_dof") };
        _camDofCheck.Toggled += _ => ApplyCameraShotFromUi();
        AddChild(_camDofCheck);

        _camKeyframesBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _camKeyframesBox.AddChild(new HSeparator());
        _camKeyframesInfoLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.cam_keyframes_zero"),
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _camKeyframesBox.AddChild(_camKeyframesInfoLabel);

        _camKfInterpOption = new OptionButton();
        _camKfInterpOption.AddItem(Loc.T("sequencer_inspector.kf_smoothstep"));
        _camKfInterpOption.AddItem(Loc.T("sequencer_inspector.kf_linear"));
        _camKfInterpOption.AddItem(Loc.T("sequencer_inspector.kf_hold"));
        _camKeyframesBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_curve"), _camKfInterpOption));

        _captureKeyframeBtn = new Button { Text = Loc.T("sequencer_inspector.cam_add_kf") };
        _captureKeyframeBtn.Pressed += OnCaptureCameraKeyframePressed;
        _camKeyframesBox.AddChild(_captureKeyframeBtn);

        _clearKeyframesBtn = new Button { Text = Loc.T("sequencer_inspector.cam_clear_kf") };
        _clearKeyframesBtn.Pressed += OnClearCameraKeyframesPressed;
        _camKeyframesBox.AddChild(_clearKeyframesBtn);
        AddChild(_camKeyframesBox);

        _camDollyBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _camDollyBox.AddChild(new HSeparator());
        _camDollyBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.cam_dolly_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _camDollyLookAtOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _camDollyLookAtOption.AddItem(Loc.T("sequencer_inspector.cam_dolly_look_actor"));
        _camDollyLookAtOption.AddItem(Loc.T("sequencer_inspector.cam_dolly_look_tangent"));
        _camDollyLookAtOption.AddItem(Loc.T("sequencer_inspector.cam_dolly_look_fixed"));
        _camDollyLookAtOption.ItemSelected += _ => ApplyCameraShotFromUi();
        _camDollyBox.AddChild(MakeRow(Loc.T("sequencer_inspector.cam_dolly_look_mode"), _camDollyLookAtOption));

        _camDollyLookPtBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _camDollyLookXSpin = new SpinBox { MinValue = -500.0, MaxValue = 500.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _camDollyLookYSpin = new SpinBox { MinValue = -500.0, MaxValue = 500.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _camDollyLookZSpin = new SpinBox { MinValue = -500.0, MaxValue = 500.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _camDollyLookXSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camDollyLookYSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camDollyLookZSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camDollyLookPtBox.AddChild(MakeRow("Look X", _camDollyLookXSpin));
        _camDollyLookPtBox.AddChild(MakeRow("Look Y", _camDollyLookYSpin));
        _camDollyLookPtBox.AddChild(MakeRow("Look Z", _camDollyLookZSpin));
        _camDollyBox.AddChild(_camDollyLookPtBox);
        AddChild(_camDollyBox);

        _saveShotPresetBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.save_shot_preset"),
            TooltipText = Loc.T("sequencer_inspector.save_shot_preset_tooltip")
        };
        _saveShotPresetBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string shotId)
                Context.RequestSaveCameraShotPreset(shotId);
        };
        AddChild(_saveShotPresetBtn);

        _deleteShotBtn = new Button { Text = Loc.T("sequencer_inspector.delete_cam_shot") };
        _deleteShotBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string shotId)
            {
                History.Execute(new RemoveCameraShotCommand(Project, shotId));
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_deleteShotBtn);
    }

    public override void Refresh()
    {
        if (Project is null || Selection.ItemId is not string shotId)
        {
            Context.ShowEmpty();
            return;
        }

        var shot = Project.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal));
        if (shot is null)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.header_cam_shot", shot.EffectiveLabel));
        Visible = true;

        var presetIdx = Array.IndexOf(PresetOrder, shot.Preset);
        _camPresetOption.Selected = presetIdx >= 0 ? presetIdx : 0;

        PopulateCharacterDropdown(_camTargetCharOption, _camCharTrackIds, includeAutoLabel: "(Auto: First Visible)", shot.TargetCharacterTrackId);

        var boneIdx = Array.IndexOf(TargetBoneOrder, shot.TargetBone);
        _camTargetBoneOption.Selected = boneIdx >= 0 ? boneIdx : 0;

        _camFramingOption.Selected = shot.Framing switch
        {
            FramingRuleOfThirds.LeftThird => 1,
            FramingRuleOfThirds.RightThird => 2,
            _ => 0
        };

        var isManual = shot.Preset == DirectorShotPreset.ManualKeyframes;
        var isDolly = shot.Preset == DirectorShotPreset.DollyPath;
        var dollyTracksActor = isDolly && shot.DollyLookAtMode == CameraDollyLookAtMode.TargetActor;
        _camTargetCharOption.Disabled = isManual || (isDolly && !dollyTracksActor);
        _camTargetBoneOption.Disabled = isManual || (isDolly && !dollyTracksActor);
        _camFramingOption.Disabled = isManual || (isDolly && shot.DollyLookAtMode == CameraDollyLookAtMode.PathTangent);
        _camSmoothingSpin.Editable = !isManual && (!isDolly || dollyTracksActor);
        _camOrbitSpeedRow.Visible = shot.Preset == DirectorShotPreset.HeroOrbit;
        _camKeyframesBox.Visible = isManual;
        _camDollyBox.Visible = isDolly;

        _camStartSpin.Value = shot.StartTime;
        _camDurationSpin.Value = shot.DurationSeconds;
        _camSmoothingSpin.Value = shot.SmoothingSeconds;
        _camOrbitSpeedSpin.Value = shot.OrbitSpeedDegreesPerSecond;

        _camFovOverrideCheck.ButtonPressed = shot.FovDegreesOverride.HasValue;
        _camFovSpin.Value = shot.FovDegreesOverride ?? 45.0f;
        _camFovSpin.Editable = shot.FovDegreesOverride.HasValue;
        _camFovAudioEditor.Refresh(shot.FovAudioReactive, Project.AudioTracks);

        _camDistOverrideCheck.ButtonPressed = shot.DistanceOverride.HasValue;
        _camDistSpin.Value = shot.DistanceOverride ?? 2.8f;
        _camDistSpin.Editable = shot.DistanceOverride.HasValue;

        _camDofCheck.ButtonPressed = shot.DepthOfFieldEnabled;
        _camKeyframesInfoLabel.Text = Loc.Format("sequencer_inspector.cam_keyframes_count", shot.Keyframes.Count);
        _clearKeyframesBtn.Disabled = shot.Keyframes.Count == 0;

        if (isDolly)
        {
            var lookIdx = Array.IndexOf(DollyLookAtOrder, shot.DollyLookAtMode);
            _camDollyLookAtOption.Selected = lookIdx >= 0 ? lookIdx : 0;
            _camDollyLookPtBox.Visible = shot.DollyLookAtMode == CameraDollyLookAtMode.FixedPoint;
            var lookPt = shot.DollyLookAtPoint ?? new SceneVec3(0f, 1.15f, 0f);
            _camDollyLookXSpin.Value = lookPt.X;
            _camDollyLookYSpin.Value = lookPt.Y;
            _camDollyLookZSpin.Value = lookPt.Z;

            if (shot.DollyPath is MotionPathSpline dollySpline)
                Context.ShowCameraDollyPath(shot.ShotId, dollySpline, shot.DurationSeconds);
        }
    }

    private void ApplyCameraShotFromUi()
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string shotId)
            return;

        var existing = Project.CameraTrack.Shots.FirstOrDefault(
            s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal));
        if (existing is null)
            return;

        var preset = PresetOrder[Math.Clamp(_camPresetOption.Selected, 0, PresetOrder.Length - 1)];
        var targetCharId = _camTargetCharOption.Selected >= 0 && _camTargetCharOption.Selected < _camCharTrackIds.Count
            ? _camCharTrackIds[_camTargetCharOption.Selected]
            : null;
        var bone = TargetBoneOrder[Math.Clamp(_camTargetBoneOption.Selected, 0, TargetBoneOrder.Length - 1)];
        var framing = _camFramingOption.Selected switch
        {
            1 => FramingRuleOfThirds.LeftThird,
            2 => FramingRuleOfThirds.RightThird,
            _ => FramingRuleOfThirds.Center
        };

        var dollyMode = DollyLookAtOrder[Math.Clamp(_camDollyLookAtOption.Selected, 0, DollyLookAtOrder.Length - 1)];
        MotionPathSpline? dollyPath = existing.DollyPath;
        if (preset == DirectorShotPreset.DollyPath && (dollyPath is null || dollyPath.Waypoints.Count < 2))
        {
            var focus = new SceneVec3(0f, 1.25f, 0f);
            if (!string.IsNullOrWhiteSpace(targetCharId) &&
                Project.TryGetCharacterTrack(targetCharId) is CharacterTrack focusChar)
            {
                focus = focusChar.InitialTransform.Position + new SceneVec3(0f, 1.25f, 0f);
            }

            dollyPath = MotionPathSpline.CreateDefaultCameraDollyPath(
                $"{existing.ShotId}_dolly",
                focus,
                (float)_camStartSpin.Value,
                (float)_camDurationSpin.Value);
        }

        SceneVec3? dollyLookPt = dollyMode == CameraDollyLookAtMode.FixedPoint
            ? new SceneVec3((float)_camDollyLookXSpin.Value, (float)_camDollyLookYSpin.Value, (float)_camDollyLookZSpin.Value)
            : existing.DollyLookAtPoint;

        var updated = existing with
        {
            Preset = preset,
            TargetCharacterTrackId = targetCharId,
            TargetBone = bone,
            Framing = framing,
            StartTime = (float)_camStartSpin.Value,
            DurationSeconds = (float)_camDurationSpin.Value,
            SmoothingSeconds = (float)_camSmoothingSpin.Value,
            OrbitSpeedDegreesPerSecond = (float)_camOrbitSpeedSpin.Value,
            FovDegreesOverride = _camFovOverrideCheck.ButtonPressed ? (float)_camFovSpin.Value : null,
            FovAudioReactive = _camFovAudioEditor.BuildBinding(existing.FovAudioReactive),
            DistanceOverride = _camDistOverrideCheck.ButtonPressed ? (float)_camDistSpin.Value : null,
            DepthOfFieldEnabled = _camDofCheck.ButtonPressed,
            DollyPath = dollyPath,
            DollyLookAtMode = dollyMode,
            DollyLookAtPoint = dollyLookPt
        };

        if (updated != existing)
            History.Execute(new UpdateCameraShotCommand(Project, updated));
    }

    private void OnCaptureCameraKeyframePressed()
    {
        if (Project is null || Selection.ItemId is not string shotId)
            return;

        var existing = Project.CameraTrack.Shots.FirstOrDefault(
            s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal));
        if (existing is null)
            return;

        var (pos, target, fov) = Context.CaptureViewportCamera();
        var localTime = Math.Clamp(Context.GetPlayheadTime() - existing.StartTime, 0f, existing.DurationSeconds);
        var interp = _camKfInterpOption.Selected switch
        {
            1 => KeyframeInterpolation.Linear,
            2 => KeyframeInterpolation.Hold,
            _ => KeyframeInterpolation.SmoothStep
        };

        var newKf = new CameraKeyframe
        {
            LocalTimeSeconds = MathF.Round(localTime, 2),
            Position = pos,
            LookAtTarget = target,
            FovDegrees = fov,
            Interpolation = interp
        };

        var merged = existing.Keyframes
            .Where(k => MathF.Abs(k.LocalTimeSeconds - newKf.LocalTimeSeconds) > 0.02f)
            .Append(newKf)
            .OrderBy(k => k.LocalTimeSeconds)
            .ToArray();

        History.Execute(new UpdateCameraShotCommand(Project, existing with { Keyframes = merged }), allowMerge: false);
    }

    private void OnClearCameraKeyframesPressed()
    {
        if (Project is null || Selection.ItemId is not string shotId)
            return;

        var existing = Project.CameraTrack.Shots.FirstOrDefault(
            s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal));
        if (existing is null || existing.Keyframes.Count == 0)
            return;

        History.Execute(new UpdateCameraShotCommand(Project, existing with { Keyframes = [] }), allowMerge: false);
    }
}
