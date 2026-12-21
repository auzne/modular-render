using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Audio;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class SequencerInspectorPanel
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

    private static readonly LookbookPresetId[] LookbookOrder =
    [
        LookbookPresetId.SoftStudioPbr,
        LookbookPresetId.GoldenHourRim,
        LookbookPresetId.HighContrastNoir,
        LookbookPresetId.AnimeCelInkOutlines,
        LookbookPresetId.ClayMannequin
    ];

    private static readonly LipSyncMode[] LipSyncModeOrder =
    [
        LipSyncMode.Auto,
        LipSyncMode.AudioEnvelope,
        LipSyncMode.RhubarbJson,
        LipSyncMode.Off
    ];

    private static readonly TimelineMarkerKind[] MarkerKindOrder =
    [
        TimelineMarkerKind.Bookmark,
        TimelineMarkerKind.Beat,
        TimelineMarkerKind.Dialogue,
        TimelineMarkerKind.Action
    ];


    // Camera shot section
    private VBoxContainer _camBox = null!;
    private OptionButton _camPresetOption = null!;
    private OptionButton _camTargetCharOption = null!;
    private OptionButton _camTargetBoneOption = null!;
    private OptionButton _camFramingOption = null!;
    private SpinBox _camStartSpin = null!;
    private SpinBox _camDurationSpin = null!;
    private SpinBox _camSmoothingSpin = null!;
    private Control _camOrbitSpeedRow = null!;
    private SpinBox _camOrbitSpeedSpin = null!;
    private CheckBox _camFovOverrideCheck = null!;
    private SpinBox _camFovSpin = null!;
    private CheckBox _camDistOverrideCheck = null!;
    private SpinBox _camDistSpin = null!;
    private CheckBox _camDofCheck = null!;
    private VBoxContainer _camKeyframesBox = null!;
    private Label _camKeyframesInfoLabel = null!;
    private OptionButton _camKfInterpOption = null!;
    private Button _captureKeyframeBtn = null!;
    private Button _clearKeyframesBtn = null!;
    private VBoxContainer _camDollyBox = null!;
    private OptionButton _camDollyLookAtOption = null!;
    private VBoxContainer _camDollyLookPtBox = null!;
    private SpinBox _camDollyLookXSpin = null!;
    private SpinBox _camDollyLookYSpin = null!;
    private SpinBox _camDollyLookZSpin = null!;
    private Button _saveShotPresetBtn = null!;
    private Button _deleteShotBtn = null!;
    private readonly List<string?> _camCharTrackIds = [];

    // Environment / Lookbook section
    private VBoxContainer _envBox = null!;
    private OptionButton _envPresetOption = null!;
    private VBoxContainer _envCueFieldsBox = null!;
    private SpinBox _envStartSpin = null!;
    private SpinBox _envTransitionSpin = null!;
    private CheckBox _envAzimuthCheck = null!;
    private SpinBox _envAzimuthSpin = null!;
    private CheckBox _envElevationCheck = null!;
    private SpinBox _envElevationSpin = null!;
    private CheckBox _envEnergyCheck = null!;
    private SpinBox _envEnergySpin = null!;
    private CheckBox _envExposureCheck = null!;
    private SpinBox _envExposureSpin = null!;
    private LineEdit _envSkyboxPathEdit = null!;
    private CheckBox _envSkyboxEnabledCheck = null!;
    private SpinBox _envSkyboxRotSpin = null!;
    private SpinBox _envSkyboxEnergySpin = null!;
    private FileDialog _envSkyboxFileDialog = null!;
    private Button _deleteCueBtn = null!;
    private CustomShaderInspectorSection _envCustomShaders = null!;

    // Audio clip section
    private VBoxContainer _audioBox = null!;
    private LineEdit _audioLabelEdit = null!;
    private LineEdit _audioPathEdit = null!;
    private SpinBox _audioStartSpin = null!;
    private SpinBox _audioDurationSpin = null!;
    private SpinBox _audioTrimSpin = null!;
    private SpinBox _audioVolumeSpin = null!;
    private SpinBox _audioFadeInSpin = null!;
    private SpinBox _audioFadeOutSpin = null!;
    private Button _audioDetectBeatsBtn = null!;

    // Timeline marker section
    private VBoxContainer _markerBox = null!;
    private LineEdit _markerLabelEdit = null!;
    private SpinBox _markerTimeSpin = null!;
    private OptionButton _markerKindOption = null!;
    private ColorPickerButton _markerColorPicker = null!;
    private Button _markerResetColorBtn = null!;
    private LineEdit _markerNotesEdit = null!;
    private Button _markerPrevBtn = null!;
    private Button _markerNextBtn = null!;
    private Button _markerJumpBtn = null!;
    private Button _deleteMarkerBtn = null!;
    private OptionButton _audioTargetCharOption = null!;
    private OptionButton _audioLipSyncModeOption = null!;
    private LineEdit _audioRhubarbPathEdit = null!;
    private SpinBox _audioLipSyncGainSpin = null!;
    private Button _deleteAudioClipBtn = null!;
    private readonly List<string?> _audioCharTrackIds = [];
    private FileDialog _audioFileDialog = null!;
    private FileDialog _rhubarbFileDialog = null!;


    private void BuildCameraSection(VBoxContainer root)
    {
        // --- Camera Shot UI ---
        _camBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_camBox);

        _camPresetOption = new OptionButton();
        foreach (var p in PresetOrder)
            _camPresetOption.AddItem(CameraShot.GetPresetDisplayName(p));
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_preset"), _camPresetOption));

        _camTargetCharOption = new OptionButton();
        _camTargetCharOption.ItemSelected += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_target_actor"), _camTargetCharOption));

        _camTargetBoneOption = new OptionButton();
        foreach (var b in TargetBoneOrder)
            _camTargetBoneOption.AddItem(b.ToString());
        _camTargetBoneOption.ItemSelected += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_target_bone"), _camTargetBoneOption));

        _camPresetOption.ItemSelected += idx =>
        {
            if (_suppressEvents)
                return;

            var chosenPreset = PresetOrder[Math.Clamp((int)idx, 0, PresetOrder.Length - 1)];
            var recBone = CameraShot.GetDefaultTargetBone(chosenPreset);
            var boneIdx = Array.IndexOf(TargetBoneOrder, recBone);
            if (boneIdx >= 0)
            {
                _suppressEvents = true;
                _camTargetBoneOption.Selected = boneIdx;
                _suppressEvents = false;
            }

            ApplyCameraShotFromUi();
        };

        _camFramingOption = new OptionButton();
        _camFramingOption.AddItem(Loc.T("sequencer_inspector.framing_center"));
        _camFramingOption.AddItem(Loc.T("sequencer_inspector.framing_left_third"));
        _camFramingOption.AddItem(Loc.T("sequencer_inspector.framing_right_third"));
        _camFramingOption.ItemSelected += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_framing"), _camFramingOption));

        _camStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _camStartSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start"), _camStartSpin));

        _camDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 60.0, Step = 0.05, Format = "%s s" };
        _camDurationSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_duration"), _camDurationSpin));

        _camSmoothingSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.5, Step = 0.02, Format = "%s s" };
        _camSmoothingSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_smoothing"), _camSmoothingSpin));

        _camOrbitSpeedSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 2.0, Format = "%s deg/s" };
        _camOrbitSpeedSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camOrbitSpeedRow = MakeRow(Loc.T("sequencer_inspector.field_orbit_speed"), _camOrbitSpeedSpin);
        _camBox.AddChild(_camOrbitSpeedRow);

        _camFovOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.cam_override_fov") };
        _camFovOverrideCheck.Toggled += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(_camFovOverrideCheck);

        _camFovSpin = new SpinBox { MinValue = 15.0, MaxValue = 110.0, Step = 1.0, Value = 45.0, Format = "%s deg" };
        _camFovSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_fov"), _camFovSpin));

        _camDistOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.cam_override_dist") };
        _camDistOverrideCheck.Toggled += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(_camDistOverrideCheck);

        _camDistSpin = new SpinBox { MinValue = 0.4, MaxValue = 20.0, Step = 0.1, Value = 3.0, Format = "%s m" };
        _camDistSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_distance"), _camDistSpin));

        _camDofCheck = new CheckBox { Text = Loc.T("sequencer_inspector.cam_dof") };
        _camDofCheck.Toggled += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(_camDofCheck);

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
        _camBox.AddChild(_camKeyframesBox);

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
        _camBox.AddChild(_camDollyBox);

        _saveShotPresetBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.save_shot_preset"),
            TooltipText = Loc.T("sequencer_inspector.save_shot_preset_tooltip")
        };
        _saveShotPresetBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string shotId)
                SaveCameraShotPresetRequested?.Invoke(shotId);
        };
        _camBox.AddChild(_saveShotPresetBtn);

        _deleteShotBtn = new Button { Text = Loc.T("sequencer_inspector.delete_cam_shot") };
        _deleteShotBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string shotId)
            {
                _history.Execute(new RemoveCameraShotCommand(_project, shotId));
                SelectionDeleted?.Invoke();
            }
        };
        _camBox.AddChild(_deleteShotBtn);

    }

    private void BuildEnvironmentSection(VBoxContainer root)
    {
        // --- Environment / Lookbook UI ---
        _envBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_envBox);

        _envPresetOption = new OptionButton();
        foreach (var presetId in LookbookOrder)
        {
            var def = LookbookPresetCatalog.Get(presetId);
            var tierTag = def.Tier == RenderTier.Stylized ? "Stylized" : "PBR";
            _envPresetOption.AddItem($"{def.DisplayName} [{tierTag}]");
        }
        _envPresetOption.ItemSelected += _ => ApplyEnvironmentFromUi();
        _envBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_lookbook"), _envPresetOption));

        _envCueFieldsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _envBox.AddChild(_envCueFieldsBox);

        _envStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _envStartSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_cue_start"), _envStartSpin));

        _envTransitionSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Format = "%s s" };
        _envTransitionSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_blend_dur"), _envTransitionSpin));

        _envAzimuthCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_override_azimuth") };
        _envAzimuthCheck.Toggled += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(_envAzimuthCheck);

        _envAzimuthSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _envAzimuthSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_azimuth"), _envAzimuthSpin));

        _envElevationCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_override_elevation") };
        _envElevationCheck.Toggled += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(_envElevationCheck);

        _envElevationSpin = new SpinBox { MinValue = 5.0, MaxValue = 88.0, Step = 2.0, Format = "%s deg" };
        _envElevationSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_elevation"), _envElevationSpin));

        _envEnergyCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_override_energy") };
        _envEnergyCheck.Toggled += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(_envEnergyCheck);

        _envEnergySpin = new SpinBox { MinValue = 0.0, MaxValue = 5.0, Step = 0.05 };
        _envEnergySpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_key_energy"), _envEnergySpin));

        _envExposureCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_override_exposure") };
        _envExposureCheck.Toggled += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(_envExposureCheck);

        _envExposureSpin = new SpinBox { MinValue = 0.2, MaxValue = 3.0, Step = 0.05 };
        _envExposureSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_exposure"), _envExposureSpin));

        _deleteCueBtn = new Button { Text = Loc.T("sequencer_inspector.delete_lookbook_cue") };
        _deleteCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string cueId)
            {
                _history.Execute(new RemoveEnvironmentCueCommand(_project, cueId));
                SelectionDeleted?.Invoke();
            }
        };
        _envCueFieldsBox.AddChild(_deleteCueBtn);

        _envBox.AddChild(new HSeparator());
        _envBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.env_skybox_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _envSkyboxEnabledCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_skybox_enabled"), ButtonPressed = true };
        _envSkyboxEnabledCheck.Toggled += _ => ApplyEnvironmentFromUi();
        _envBox.AddChild(_envSkyboxEnabledCheck);

        var skyRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _envSkyboxPathEdit = new LineEdit
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            PlaceholderText = Loc.T("sequencer_inspector.env_skybox_placeholder")
        };
        _envSkyboxPathEdit.TextSubmitted += _ => ApplyEnvironmentFromUi();
        _envSkyboxPathEdit.FocusExited += () => ApplyEnvironmentFromUi();
        skyRow.AddChild(_envSkyboxPathEdit);

        var browseSkyBtn = new Button { Text = Loc.T("common.browse") };
        browseSkyBtn.Pressed += () => _envSkyboxFileDialog?.PopupCenteredRatio(0.55f);
        skyRow.AddChild(browseSkyBtn);

        var clearSkyBtn = new Button { Text = "x", TooltipText = Loc.T("common.clear") };
        clearSkyBtn.Pressed += () =>
        {
            _envSkyboxPathEdit.Text = string.Empty;
            ApplyEnvironmentFromUi();
        };
        skyRow.AddChild(clearSkyBtn);
        _envBox.AddChild(MakeRow(Loc.T("sequencer_inspector.env_skybox_file"), skyRow));

        _envSkyboxRotSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _envSkyboxRotSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envBox.AddChild(MakeRow(Loc.T("sequencer_inspector.env_skybox_rotation"), _envSkyboxRotSpin));

        _envSkyboxEnergySpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Value = 1.0 };
        _envSkyboxEnergySpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envBox.AddChild(MakeRow(Loc.T("sequencer_inspector.env_skybox_energy"), _envSkyboxEnergySpin));

        var useNativeSkyDialog = !string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
        _envSkyboxFileDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = useNativeSkyDialog,
            Exclusive = true,
            Transient = true,
            Title = Loc.T("sequencer_inspector.env_skybox_browse_title"),
            Filters = ["*.hdr, *.exr ; HDRI / EXR Environment Maps", "*.png, *.jpg, *.jpeg ; Equirectangular Images"]
        };
        _envSkyboxFileDialog.FileSelected += path =>
        {
            _envSkyboxPathEdit.Text = path;
            ApplyEnvironmentFromUi();
        };
        AddChild(_envSkyboxFileDialog);

        _envBox.AddChild(new HSeparator());
        BuildEnvironmentPostFxSection(_envBox);

        _envBox.AddChild(new HSeparator());
        _envCustomShaders = new CustomShaderInspectorSection(_history, CustomShaderTargetKind.Environment);
        _envCustomShaders.ReloadShaderFilesRequested += () => ReloadCustomShadersRequested?.Invoke();
        _envCustomShaders.ShaderStatusProvider = id => CustomShaderStatusProvider?.Invoke(id);
        _envBox.AddChild(_envCustomShaders);

    }

    private void BuildAudioSection(VBoxContainer root)
    {
        // --- Audio Clip UI ---
        _audioBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_audioBox);

        _audioLabelEdit = new LineEdit();
        _audioLabelEdit.TextSubmitted += _ => ApplyAudioClipFromUi();
        _audioLabelEdit.FocusExited += ApplyAudioClipFromUi;
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _audioLabelEdit));

        var audioPathRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _audioPathEdit = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _audioPathEdit.TextSubmitted += _ => ApplyAudioClipFromUi();
        _audioPathEdit.FocusExited += ApplyAudioClipFromUi;
        audioPathRow.AddChild(_audioPathEdit);

        var browseAudioBtn = new Button { Text = Loc.T("common.browse") };
        browseAudioBtn.Pressed += () => _audioFileDialog?.PopupCenteredRatio(0.55f);
        audioPathRow.AddChild(browseAudioBtn);
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_asset"), audioPathRow));

        _audioStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _audioStartSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start"), _audioStartSpin));

        _audioDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _audioDurationSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_duration"), _audioDurationSpin));

        _audioTrimSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _audioTrimSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_trim_in"), _audioTrimSpin));

        _audioVolumeSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Value = 1.0 };
        _audioVolumeSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_volume"), _audioVolumeSpin));

        _audioFadeInSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Format = "%s s" };
        _audioFadeInSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_fade_in"), _audioFadeInSpin));

        _audioFadeOutSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Format = "%s s" };
        _audioFadeOutSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_fade_out"), _audioFadeOutSpin));

        _audioTargetCharOption = new OptionButton();
        _audioTargetCharOption.ItemSelected += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_voice_actor"), _audioTargetCharOption));

        _audioBox.AddChild(new HSeparator());
        _audioBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.lipsync_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _audioLipSyncModeOption = new OptionButton();
        _audioLipSyncModeOption.AddItem(Loc.T("sequencer_inspector.lipsync_mode_auto"));
        _audioLipSyncModeOption.AddItem(Loc.T("sequencer_inspector.lipsync_mode_envelope"));
        _audioLipSyncModeOption.AddItem(Loc.T("sequencer_inspector.lipsync_mode_rhubarb"));
        _audioLipSyncModeOption.AddItem(Loc.T("sequencer_inspector.lipsync_mode_off"));
        _audioLipSyncModeOption.ItemSelected += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.lipsync_mode"), _audioLipSyncModeOption));

        var rhubarbRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _audioRhubarbPathEdit = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _audioRhubarbPathEdit.TextSubmitted += _ => ApplyAudioClipFromUi();
        _audioRhubarbPathEdit.FocusExited += ApplyAudioClipFromUi;
        rhubarbRow.AddChild(_audioRhubarbPathEdit);

        var browseRhubarbBtn = new Button { Text = Loc.T("common.browse") };
        browseRhubarbBtn.Pressed += () => _rhubarbFileDialog?.PopupCenteredRatio(0.55f);
        rhubarbRow.AddChild(browseRhubarbBtn);

        var clearRhubarbBtn = new Button { Text = "x", TooltipText = Loc.T("common.clear") };
        clearRhubarbBtn.Pressed += () =>
        {
            _audioRhubarbPathEdit.Text = string.Empty;
            ApplyAudioClipFromUi();
        };
        rhubarbRow.AddChild(clearRhubarbBtn);
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.lipsync_rhubarb_path"), rhubarbRow));

        _audioLipSyncGainSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Value = 1.0 };
        _audioLipSyncGainSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.lipsync_gain"), _audioLipSyncGainSpin));

        var useNativeDialog = !string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        _audioFileDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = useNativeDialog,
            Exclusive = true,
            Transient = true,
            Title = Loc.T("sequencer_inspector.browse_audio_title"),
            Filters = ["*.wav ; WAV Audio", "*.ogg ; OGG Audio", "*.mp3 ; MP3 Audio"]
        };
        _audioFileDialog.FileSelected += path =>
        {
            _audioPathEdit.Text = path;
            ApplyAudioClipFromUi();
        };
        AddChild(_audioFileDialog);

        _rhubarbFileDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = useNativeDialog,
            Exclusive = true,
            Transient = true,
            Title = Loc.T("sequencer_inspector.browse_rhubarb_title"),
            Filters = ["*.json ; Rhubarb Lip Sync JSON"]
        };
        _rhubarbFileDialog.FileSelected += path =>
        {
            _audioRhubarbPathEdit.Text = path;
            ApplyAudioClipFromUi();
        };
        AddChild(_rhubarbFileDialog);

        _audioDetectBeatsBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.audio_detect_beats"),
            TooltipText = Loc.T("sequencer_inspector.audio_detect_beats_tooltip")
        };
        _audioDetectBeatsBtn.Pressed += () =>
        {
            if (_selection.TrackId is string trackId && _selection.ItemId is string clipId)
                DetectBeatMarkersRequested?.Invoke(trackId, clipId);
        };
        _audioBox.AddChild(_audioDetectBeatsBtn);

        _deleteAudioClipBtn = new Button { Text = Loc.T("sequencer_inspector.delete_audio_clip") };
        _deleteAudioClipBtn.Pressed += () =>
        {
            if (_project is not null &&
                _selection.TrackId is string trackId &&
                _selection.ItemId is string clipId)
            {
                _history.Execute(new RemoveAudioClipCommand(_project, trackId, clipId));
                SelectionDeleted?.Invoke();
            }
        };
        _audioBox.AddChild(_deleteAudioClipBtn);

    }

    private void RefreshCameraShotInspector()
    {
        if (_project is null || _selection.ItemId is not string shotId)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var shot = _project.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal));
        if (shot is null)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_cam_shot", shot.EffectiveLabel);
        _camBox.Visible = true;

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
            {
                PopulatePathSplineSection(
                    PathSplineOwnerKind.CameraShot,
                    shot.ShotId,
                    dollySpline,
                    effectiveDuration: shot.DurationSeconds,
                    isCameraDolly: true);
            }
        }
    }

    private void RefreshEnvironmentInspector()
    {
        if (_project is null)
        {
            _emptyLabel.Visible = true;
            return;
        }

        if (_selection.Kind == SequencerSelectionKind.EnvironmentDefault)
        {
            _headerLabel.Text = Loc.T("sequencer_inspector.header_lookbook_default");
            _envBox.Visible = true;
            _envCueFieldsBox.Visible = false;
            var defIdx = Array.IndexOf(LookbookOrder, _project.EnvironmentTrack.DefaultPreset);
            _envPresetOption.Selected = defIdx >= 0 ? defIdx : 0;
            _envSkyboxEnabledCheck.Visible = true;
            _envSkyboxEnabledCheck.ButtonPressed = _project.EnvironmentTrack.CustomSkyboxEnabled;
            _envSkyboxPathEdit.Text = _project.EnvironmentTrack.CustomSkyboxPath ?? string.Empty;
            _envSkyboxRotSpin.Value = _project.EnvironmentTrack.CustomSkyboxRotationDegrees;
            _envSkyboxEnergySpin.Value = _project.EnvironmentTrack.CustomSkyboxEnergy;
            RefreshEnvironmentPostFxDefaultUi();
            _envCustomShaders.Bind(_project, "environment");
            return;
        }

        var cue = _project.EnvironmentTrack.Cues.FirstOrDefault(
            c => string.Equals(c.CueId, _selection.ItemId, StringComparison.Ordinal));
        if (cue is null)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_lookbook_cue", cue.EffectiveLabel);
        _envBox.Visible = true;
        _envCueFieldsBox.Visible = true;

        var presetDef = LookbookPresetCatalog.Get(cue.Preset);
        var idx = Array.IndexOf(LookbookOrder, cue.Preset);
        _envPresetOption.Selected = idx >= 0 ? idx : 0;
        _envStartSpin.Value = cue.StartTime;
        _envTransitionSpin.Value = cue.TransitionDurationSeconds;

        _envAzimuthCheck.ButtonPressed = cue.SunAzimuthDegreesOverride.HasValue;
        _envAzimuthSpin.Value = cue.SunAzimuthDegreesOverride ?? presetDef.SunAzimuthDegrees;
        _envAzimuthSpin.Editable = cue.SunAzimuthDegreesOverride.HasValue;

        _envElevationCheck.ButtonPressed = cue.SunElevationDegreesOverride.HasValue;
        _envElevationSpin.Value = cue.SunElevationDegreesOverride ?? presetDef.SunElevationDegrees;
        _envElevationSpin.Editable = cue.SunElevationDegreesOverride.HasValue;

        _envEnergyCheck.ButtonPressed = cue.KeyLightEnergyOverride.HasValue;
        _envEnergySpin.Value = cue.KeyLightEnergyOverride ?? presetDef.KeyLightEnergy;
        _envEnergySpin.Editable = cue.KeyLightEnergyOverride.HasValue;

        _envExposureCheck.ButtonPressed = cue.ExposureOverride.HasValue;
        _envExposureSpin.Value = cue.ExposureOverride ?? presetDef.Exposure;
        _envExposureSpin.Editable = cue.ExposureOverride.HasValue;

        _envSkyboxEnabledCheck.Visible = false;
        _envSkyboxPathEdit.Text = cue.CustomSkyboxPathOverride ?? string.Empty;
        _envSkyboxRotSpin.Value = cue.CustomSkyboxRotationOverride ?? _project.EnvironmentTrack.CustomSkyboxRotationDegrees;
        _envSkyboxEnergySpin.Value = cue.CustomSkyboxEnergyOverride ?? _project.EnvironmentTrack.CustomSkyboxEnergy;
        RefreshEnvironmentPostFxCueUi(cue);
        _envCustomShaders.Bind(_project, "environment");
    }

    private void RefreshAudioClipInspector()
    {
        if (_project is null ||
            _selection.TrackId is not string trackId ||
            _selection.ItemId is not string clipId)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var track = _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
        var clip = track?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal));
        if (track is null || clip is null)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_audio_clip", clip.Label);
        _audioBox.Visible = true;

        _audioLabelEdit.Text = clip.Label;
        _audioPathEdit.Text = clip.AssetPath;
        _audioStartSpin.Value = clip.StartTime;
        _audioDurationSpin.Value = clip.DurationSeconds;
        _audioTrimSpin.Value = clip.TrimStartSeconds;
        _audioVolumeSpin.Value = clip.Volume;
        _audioFadeInSpin.Value = clip.FadeInSeconds;
        _audioFadeOutSpin.Value = clip.FadeOutSeconds;

        PopulateCharacterDropdown(_audioTargetCharOption, _audioCharTrackIds, includeAutoLabel: "(Global / None)", clip.TargetCharacterTrackId);

        var modeIdx = Array.IndexOf(LipSyncModeOrder, clip.LipSyncMode);
        _audioLipSyncModeOption.Selected = modeIdx >= 0 ? modeIdx : 0;
        _audioRhubarbPathEdit.Text = clip.LipSyncDataPath ?? string.Empty;
        _audioLipSyncGainSpin.Value = clip.LipSyncGain;
    }

    private void ApplyCameraShotFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string shotId)
            return;

        var existing = _project.CameraTrack.Shots.FirstOrDefault(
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
                _project.TryGetCharacterTrack(targetCharId) is CharacterTrack focusChar)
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
            DistanceOverride = _camDistOverrideCheck.ButtonPressed ? (float)_camDistSpin.Value : null,
            DepthOfFieldEnabled = _camDofCheck.ButtonPressed,
            DollyPath = dollyPath,
            DollyLookAtMode = dollyMode,
            DollyLookAtPoint = dollyLookPt
        };

        if (updated != existing)
            _history.Execute(new UpdateCameraShotCommand(_project, updated));
    }

    private void OnCaptureCameraKeyframePressed()
    {
        if (_project is null || _selection.ItemId is not string shotId)
            return;

        var existing = _project.CameraTrack.Shots.FirstOrDefault(
            s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal));
        if (existing is null)
            return;

        var (pos, target, fov) = _captureViewportCamera();
        var localTime = Math.Clamp(_getPlayheadTime() - existing.StartTime, 0f, existing.DurationSeconds);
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

        _history.Execute(new UpdateCameraShotCommand(_project, existing with { Keyframes = merged }), allowMerge: false);
    }

    private void OnClearCameraKeyframesPressed()
    {
        if (_project is null || _selection.ItemId is not string shotId)
            return;

        var existing = _project.CameraTrack.Shots.FirstOrDefault(
            s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal));
        if (existing is null || existing.Keyframes.Count == 0)
            return;

        _history.Execute(new UpdateCameraShotCommand(_project, existing with { Keyframes = [] }), allowMerge: false);
    }

    private void ApplyEnvironmentFromUi()
    {
        if (_suppressEvents || _project is null)
            return;

        var chosenPreset = LookbookOrder[Math.Clamp(_envPresetOption.Selected, 0, LookbookOrder.Length - 1)];
        var skyPathTrimmed = _envSkyboxPathEdit.Text.Trim();
        var skyPathVal = string.IsNullOrWhiteSpace(skyPathTrimmed) ? null : skyPathTrimmed;

        if (_selection.Kind == SequencerSelectionKind.EnvironmentDefault)
        {
            var curEnv = _project.EnvironmentTrack;
            var nextPostFx = BuildUpdatedBasePostFxFromUi(curEnv.PostFx ?? new EnvironmentPostFxSettings());
            var nextEnv = curEnv with
            {
                DefaultPreset = chosenPreset,
                CustomSkyboxPath = skyPathVal,
                CustomSkyboxEnabled = _envSkyboxEnabledCheck.ButtonPressed,
                CustomSkyboxRotationDegrees = (float)_envSkyboxRotSpin.Value,
                CustomSkyboxEnergy = MathF.Max(0f, (float)_envSkyboxEnergySpin.Value),
                PostFx = nextPostFx
            };
            if (nextEnv != curEnv)
                _history.Execute(new UpdateEnvironmentTrackCommand(_project, nextEnv));
            return;
        }

        if (_selection.ItemId is not string cueId)
            return;

        var existing = _project.EnvironmentTrack.Cues.FirstOrDefault(
            c => string.Equals(c.CueId, cueId, StringComparison.Ordinal));
        if (existing is null)
            return;

        var rotSpinVal = (float)_envSkyboxRotSpin.Value;
        var energySpinVal = MathF.Max(0f, (float)_envSkyboxEnergySpin.Value);
        var updated = existing with
        {
            Preset = chosenPreset,
            StartTime = (float)_envStartSpin.Value,
            TransitionDurationSeconds = (float)_envTransitionSpin.Value,
            SunAzimuthDegreesOverride = _envAzimuthCheck.ButtonPressed ? (float)_envAzimuthSpin.Value : null,
            SunElevationDegreesOverride = _envElevationCheck.ButtonPressed ? (float)_envElevationSpin.Value : null,
            KeyLightEnergyOverride = _envEnergyCheck.ButtonPressed ? (float)_envEnergySpin.Value : null,
            ExposureOverride = _envExposureCheck.ButtonPressed ? (float)_envExposureSpin.Value : null,
            CustomSkyboxPathOverride = skyPathVal,
            CustomSkyboxRotationOverride = MathF.Abs(rotSpinVal - _project.EnvironmentTrack.CustomSkyboxRotationDegrees) > 1e-3f || skyPathVal is not null ? rotSpinVal : null,
            CustomSkyboxEnergyOverride = MathF.Abs(energySpinVal - _project.EnvironmentTrack.CustomSkyboxEnergy) > 1e-3f || skyPathVal is not null ? energySpinVal : null
        };
        updated = ApplyCuePostFxOverridesFromUi(updated);

        if (updated != existing)
            _history.Execute(new UpdateEnvironmentCueCommand(_project, updated));
    }

    private void ApplyAudioClipFromUi()
    {
        if (_suppressEvents ||
            _project is null ||
            _selection.TrackId is not string trackId ||
            _selection.ItemId is not string clipId)
        {
            return;
        }

        var track = _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
        var existing = track?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal));
        if (existing is null)
            return;

        var targetCharId = _audioTargetCharOption.Selected >= 0 && _audioTargetCharOption.Selected < _audioCharTrackIds.Count
            ? _audioCharTrackIds[_audioTargetCharOption.Selected]
            : null;
        var lipSyncMode = LipSyncModeOrder[Math.Clamp(_audioLipSyncModeOption.Selected, 0, LipSyncModeOrder.Length - 1)];
        var rhubarbPath = string.IsNullOrWhiteSpace(_audioRhubarbPathEdit.Text)
            ? null
            : _audioRhubarbPathEdit.Text.Trim();

        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(_audioLabelEdit.Text) ? existing.Label : _audioLabelEdit.Text.Trim(),
            AssetPath = string.IsNullOrWhiteSpace(_audioPathEdit.Text) ? existing.AssetPath : _audioPathEdit.Text.Trim(),
            StartTime = (float)_audioStartSpin.Value,
            DurationSeconds = (float)_audioDurationSpin.Value,
            TrimStartSeconds = (float)_audioTrimSpin.Value,
            Volume = (float)_audioVolumeSpin.Value,
            FadeInSeconds = (float)_audioFadeInSpin.Value,
            FadeOutSeconds = (float)_audioFadeOutSpin.Value,
            TargetCharacterTrackId = targetCharId,
            LipSyncMode = lipSyncMode,
            LipSyncDataPath = rhubarbPath,
            LipSyncGain = (float)_audioLipSyncGainSpin.Value
        };

        if (updated != existing)
            _history.Execute(new UpdateAudioClipCommand(_project, trackId, updated));
    }

    private void BuildMarkerSection(VBoxContainer root)
    {
        _markerBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_markerBox);

        _markerLabelEdit = new LineEdit();
        _markerLabelEdit.TextSubmitted += _ => ApplyMarkerFromUi();
        _markerLabelEdit.FocusExited += ApplyMarkerFromUi;
        _markerBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _markerLabelEdit));

        var timeRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _markerTimeSpin = new SpinBox
        {
            MinValue = 0.0,
            MaxValue = 600.0,
            Step = 0.01,
            Format = "%s s",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _markerTimeSpin.ValueChanged += _ => ApplyMarkerFromUi();
        timeRow.AddChild(_markerTimeSpin);

        _markerJumpBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.marker_jump"),
            TooltipText = Loc.T("sequencer_inspector.marker_jump_tooltip")
        };
        _markerJumpBtn.Pressed += () => JumpToTimeRequested?.Invoke((float)_markerTimeSpin.Value);
        timeRow.AddChild(_markerJumpBtn);
        _markerBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_time"), timeRow));

        _markerKindOption = new OptionButton();
        _markerKindOption.AddItem(Loc.T("sequencer_inspector.marker_kind_bookmark"));
        _markerKindOption.AddItem(Loc.T("sequencer_inspector.marker_kind_beat"));
        _markerKindOption.AddItem(Loc.T("sequencer_inspector.marker_kind_dialogue"));
        _markerKindOption.AddItem(Loc.T("sequencer_inspector.marker_kind_action"));
        _markerKindOption.ItemSelected += _ => ApplyMarkerFromUi();
        _markerBox.AddChild(MakeRow(Loc.T("sequencer_inspector.marker_kind"), _markerKindOption));

        var colorRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _markerColorPicker = new ColorPickerButton
        {
            EditAlpha = false,
            CustomMinimumSize = new Vector2(64, 24),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _markerColorPicker.ColorChanged += _ => ApplyMarkerFromUi(useCustomColor: true);
        colorRow.AddChild(_markerColorPicker);

        _markerResetColorBtn = new Button { Text = Loc.T("common.reset") };
        _markerResetColorBtn.Pressed += () => ApplyMarkerFromUi(clearCustomColor: true);
        colorRow.AddChild(_markerResetColorBtn);
        _markerBox.AddChild(MakeRow(Loc.T("sequencer_inspector.marker_color"), colorRow));

        _markerNotesEdit = new LineEdit
        {
            PlaceholderText = Loc.T("sequencer_inspector.marker_notes_placeholder")
        };
        _markerNotesEdit.TextSubmitted += _ => ApplyMarkerFromUi();
        _markerNotesEdit.FocusExited += ApplyMarkerFromUi;
        _markerBox.AddChild(MakeRow(Loc.T("sequencer_inspector.marker_notes"), _markerNotesEdit));

        var navRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _markerPrevBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.marker_prev"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _markerPrevBtn.Pressed += () => NavigateMarkerRelative(previous: true);
        navRow.AddChild(_markerPrevBtn);

        _markerNextBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.marker_next"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _markerNextBtn.Pressed += () => NavigateMarkerRelative(previous: false);
        navRow.AddChild(_markerNextBtn);
        _markerBox.AddChild(navRow);

        _deleteMarkerBtn = new Button { Text = Loc.T("sequencer_inspector.delete_marker") };
        _deleteMarkerBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string markerId)
            {
                _history.Execute(new RemoveTimelineMarkerCommand(_project, markerId), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _markerBox.AddChild(_deleteMarkerBtn);
    }

    private void RefreshMarkerInspector()
    {
        if (_project is null ||
            _selection.ItemId is not string markerId ||
            _project.TryGetTimelineMarker(markerId) is not TimelineMarker marker)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_marker", marker.EffectiveLabel);
        _markerBox.Visible = true;
        _markerLabelEdit.Text = marker.Label;
        _markerTimeSpin.Value = marker.TimeSeconds;
        _markerKindOption.Selected = Math.Max(0, Array.IndexOf(MarkerKindOrder, marker.Kind));
        var col = marker.EffectiveColor;
        _markerColorPicker.Color = new Color(col.R, col.G, col.B, 1f);
        _markerResetColorBtn.Disabled = marker.Color is null;
        _markerNotesEdit.Text = marker.Notes ?? string.Empty;

        _markerPrevBtn.Disabled = TimelineMarkerSnapHelper.FindPreviousMarker(_project.TimelineMarkers, marker.TimeSeconds) is null;
        _markerNextBtn.Disabled = TimelineMarkerSnapHelper.FindNextMarker(_project.TimelineMarkers, marker.TimeSeconds) is null;
    }

    private void ApplyMarkerFromUi() => ApplyMarkerFromUi(useCustomColor: false, clearCustomColor: false);

    private void ApplyMarkerFromUi(bool useCustomColor = false, bool clearCustomColor = false)
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string markerId)
            return;

        var existing = _project.TryGetTimelineMarker(markerId);
        if (existing is null)
            return;

        var kind = MarkerKindOrder[Math.Clamp(_markerKindOption.Selected, 0, MarkerKindOrder.Length - 1)];
        var customColor = clearCustomColor
            ? null
            : useCustomColor
                ? new SceneColor(_markerColorPicker.Color.R, _markerColorPicker.Color.G, _markerColorPicker.Color.B)
                : existing.Color;

        var notes = string.IsNullOrWhiteSpace(_markerNotesEdit.Text) ? null : _markerNotesEdit.Text.Trim();
        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(_markerLabelEdit.Text) ? existing.Label : _markerLabelEdit.Text.Trim(),
            TimeSeconds = MathF.Round((float)_markerTimeSpin.Value, 3),
            Kind = kind,
            Color = customColor,
            Notes = notes
        };

        if (updated != existing)
            _history.Execute(new UpdateTimelineMarkerCommand(_project, updated));
    }

    private void NavigateMarkerRelative(bool previous)
    {
        if (_project is null || _selection.ItemId is not string markerId)
            return;

        var current = _project.TryGetTimelineMarker(markerId);
        if (current is null)
            return;

        var target = previous
            ? TimelineMarkerSnapHelper.FindPreviousMarker(_project.TimelineMarkers, current.TimeSeconds)
            : TimelineMarkerSnapHelper.FindNextMarker(_project.TimelineMarkers, current.TimeSeconds);
        if (target is null)
            return;

        SelectTimelineMarkerRequested?.Invoke(target.MarkerId);
        JumpToTimeRequested?.Invoke(target.TimeSeconds);
    }
}
