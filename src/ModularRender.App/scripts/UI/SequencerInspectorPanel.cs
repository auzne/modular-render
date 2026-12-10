using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.App.Viewport;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Audio;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public enum SequencerSelectionKind
{
    None,
    CharacterTrack,
    CharacterLayer,
    CharacterStateCue,
    CharacterRagdollSpan,
    TransformCue,
    SceneProp,
    SceneScenery,
    SyncGroup,
    CameraShot,
    EnvironmentDefault,
    EnvironmentCue,
    AudioTrack,
    AudioClip
}

public readonly record struct SequencerSelection(
    SequencerSelectionKind Kind,
    string? TrackId = null,
    string? ItemId = null,
    SceneTransformCueTargetKind TargetKind = SceneTransformCueTargetKind.Character);

/// <summary>
/// Context-sensitive inspector inside the Timeline Sequencer dock for editing the selected
/// <see cref="CharacterTrack"/>, <see cref="CameraShot"/> (Director Assist &amp; manual keyframes),
/// <see cref="EnvironmentCue"/> / Lookbook preset, or <see cref="AudioTrackClip"/> via shared <see cref="CommandHistory"/>.
/// </summary>
public sealed partial class SequencerInspectorPanel : PanelContainer
{
    private static readonly DirectorShotPreset[] PresetOrder =
    [
        DirectorShotPreset.EstablishingWide,
        DirectorShotPreset.MediumTracking,
        DirectorShotPreset.OverTheShoulder,
        DirectorShotPreset.CloseUpPortrait,
        DirectorShotPreset.HeroOrbit,
        DirectorShotPreset.ManualKeyframes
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

    private static readonly RagdollImpulseTarget[] RagdollImpulseTargetOrder =
    [
        RagdollImpulseTarget.Torso,
        RagdollImpulseTarget.FullBody,
        RagdollImpulseTarget.Head,
        RagdollImpulseTarget.Hips
    ];

    private readonly CommandHistory _history;
    private readonly Func<(SceneVec3 Position, SceneVec3 Target, float FovDegrees)> _captureViewportCamera;
    private readonly Func<float> _getPlayheadTime;

    private SceneProject? _project;
    private SequencerSelection _selection;
    private bool _suppressEvents;

    private readonly VBoxContainer _rootBox;
    private readonly Label _headerLabel;
    private readonly Label _playbackLockBanner;
    private readonly Label _emptyLabel;
    private readonly PlaybackLockUiHelper _playbackLock = new();

    // Character section
    private readonly VBoxContainer _charBox;
    private readonly LineEdit _charNameEdit;
    private readonly LineEdit _charBodyTypesEdit;
    private readonly SpinBox _charOffsetSpin;
    private readonly SpinBox _charPosXSpin;
    private readonly SpinBox _charPosYSpin;
    private readonly SpinBox _charPosZSpin;
    private readonly SpinBox _charPitchSpin;
    private readonly SpinBox _charYawSpin;
    private readonly SpinBox _charRollSpin;
    private readonly SpinBox _charScaleSpin;
    private readonly HBoxContainer _charTransformCueHintRow;
    private readonly Label _charTransformCueHintLabel;
    private readonly Button _charAddTransformCueBtn;
    private readonly CheckBox _charLoopCheck;
    private readonly CheckBox _charRootMotionCheck;
    private readonly CheckBox _charScaleRootMotionCheck;
    private readonly CheckBox _charVisibleCheck;
    private readonly CheckBox _charMutedCheck;
    private readonly Label _charPhysicsStatusLabel;
    private readonly CheckBox _charPhysicsEnabledCheck;
    private readonly SpinBox _charPhysicsStiffnessSpin;
    private readonly SpinBox _charPhysicsGravitySpin;
    private readonly SpinBox _charPhysicsDragSpin;
    private readonly SpinBox _charPhysicsWindXSpin;
    private readonly SpinBox _charPhysicsWindZSpin;
    private readonly SpinBox _charPhysicsTurbulenceSpin;
    private readonly SpinBox _charPhysicsFpsSpin;
    private readonly Button _charRebakePhysicsBtn;
    private readonly VBoxContainer _charPhysicsChainsSection;
    private readonly Button _charPhysicsChainsToggleBtn;
    private readonly Button _charPhysicsAllOnBtn;
    private readonly Button _charPhysicsAllOffBtn;
    private readonly Tree _charPhysicsChainsTree;
    private readonly HashSet<string> _collapsedPhysicsCategories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<string>> _physicsChainsByCategory = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<SecondaryMotionChainInfo> _currentPhysicsChains = [];
    private bool _physicsChainsExpanded = true;

    private readonly VBoxContainer _charMeshPartsSection;
    private readonly Button _charMeshPartsToggleBtn;
    private readonly Button _charMeshShowAllBtn;
    private readonly LineEdit _charMeshFilterEdit;
    private readonly HFlowContainer _charMeshPresetsBox;
    private readonly Tree _charMeshPartsTree;
    private IReadOnlyList<string> _currentMeshParts = [];
    private IReadOnlyList<CharacterMeshPartPreset> _currentMeshPresets = [];
    private bool _meshPartsExpanded = true;

    private readonly Button _addCharStateCueBtn;
    private readonly Button _addCharRagdollSpanBtn;
    private readonly Button _addCharLayerBtn;
    private readonly Button _removeCharBtn;

    // Character Ragdoll Span section (Step 3.5 Deterministic Ragdoll)
    private readonly VBoxContainer _ragdollBox;
    private readonly Label _ragdollStatusLabel;
    private readonly LineEdit _ragdollLabelEdit;
    private readonly CheckBox _ragdollEnabledCheck;
    private readonly SpinBox _ragdollStartSpin;
    private readonly SpinBox _ragdollDurationSpin;
    private readonly CheckBox _ragdollHoldUntilEndCheck;
    private readonly SpinBox _ragdollBlendOutSpin;
    private readonly SpinBox _ragdollGravitySpin;
    private readonly SpinBox _ragdollDampingSpin;
    private readonly SpinBox _ragdollMuscleSpin;
    private readonly SpinBox _ragdollFrictionSpin;
    private readonly SpinBox _ragdollBounceSpin;
    private readonly SpinBox _ragdollInheritVelSpin;
    private readonly OptionButton _ragdollImpulseTargetOption;
    private readonly SpinBox _ragdollImpulseXSpin;
    private readonly SpinBox _ragdollImpulseYSpin;
    private readonly SpinBox _ragdollImpulseZSpin;
    private readonly CheckBox _ragdollCollideFloorCheck;
    private readonly SpinBox _ragdollFloorHeightSpin;
    private readonly CheckBox _ragdollCollidePropsCheck;
    private readonly CheckBox _ragdollCollideSceneryCheck;
    private readonly CheckBox _ragdollSelfCollideCheck;
    private readonly SpinBox _ragdollFpsSpin;
    private readonly SpinBox _ragdollSubStepsSpin;
    private readonly Button _ragdollRebakeBtn;
    private readonly Button _removeRagdollBtn;

    // Character State Cue section (timed mesh visibility & physics overrides)
    private readonly VBoxContainer _charCueBox;
    private readonly LineEdit _charCueLabelEdit;
    private readonly SpinBox _charCueStartSpin;
    private readonly OptionButton _charCuePhysicsModeOption;
    private readonly LineEdit _charCueMeshFilterEdit;
    private readonly HFlowContainer _charCuePresetsBox;
    private readonly Tree _charCueMeshTree;
    private readonly Tree _charCuePhysicsTree;
    private readonly Button _removeCharCueBtn;
    private readonly Dictionary<string, IReadOnlyList<string>> _cuePhysicsChainsByCategory = new(StringComparer.OrdinalIgnoreCase);

    // Character Timeline Layer section
    private readonly VBoxContainer _layerBox;
    private readonly LineEdit _layerNameEdit;
    private readonly Label _layerPriorityLabel;
    private readonly Button _layerMoveUpBtn;
    private readonly Button _layerMoveDownBtn;
    private readonly SpinBox _layerOffsetSpin;
    private readonly CheckBox _layerLoopCheck;
    private readonly CheckBox _layerMutedCheck;
    private readonly Button _removeLayerBtn;

    // Camera shot section
    private readonly VBoxContainer _camBox;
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
    private readonly CheckBox _camDistOverrideCheck;
    private readonly SpinBox _camDistSpin;
    private readonly CheckBox _camDofCheck;
    private readonly VBoxContainer _camKeyframesBox;
    private readonly Label _camKeyframesInfoLabel;
    private readonly OptionButton _camKfInterpOption;
    private readonly Button _captureKeyframeBtn;
    private readonly Button _clearKeyframesBtn;
    private readonly Button _deleteShotBtn;
    private readonly List<string?> _camCharTrackIds = [];

    // Environment / Lookbook section
    private readonly VBoxContainer _envBox;
    private readonly OptionButton _envPresetOption;
    private readonly VBoxContainer _envCueFieldsBox;
    private readonly SpinBox _envStartSpin;
    private readonly SpinBox _envTransitionSpin;
    private readonly CheckBox _envAzimuthCheck;
    private readonly SpinBox _envAzimuthSpin;
    private readonly CheckBox _envElevationCheck;
    private readonly SpinBox _envElevationSpin;
    private readonly CheckBox _envEnergyCheck;
    private readonly SpinBox _envEnergySpin;
    private readonly CheckBox _envExposureCheck;
    private readonly SpinBox _envExposureSpin;
    private readonly Button _deleteCueBtn;

    // Audio clip section
    private readonly VBoxContainer _audioBox;
    private readonly LineEdit _audioLabelEdit;
    private readonly LineEdit _audioPathEdit;
    private readonly SpinBox _audioStartSpin;
    private readonly SpinBox _audioDurationSpin;
    private readonly SpinBox _audioTrimSpin;
    private readonly SpinBox _audioVolumeSpin;
    private readonly SpinBox _audioFadeInSpin;
    private readonly SpinBox _audioFadeOutSpin;
    private readonly OptionButton _audioTargetCharOption;
    private readonly OptionButton _audioLipSyncModeOption;
    private readonly LineEdit _audioRhubarbPathEdit;
    private readonly SpinBox _audioLipSyncGainSpin;
    private readonly Button _deleteAudioClipBtn;
    private readonly List<string?> _audioCharTrackIds = [];
    private readonly FileDialog _audioFileDialog;
    private readonly FileDialog _rhubarbFileDialog;

    // Scene Prop section
    private readonly VBoxContainer _propBox;
    private readonly LineEdit _propNameEdit;
    private readonly HBoxContainer _propTransformCueHintRow;
    private readonly Label _propTransformCueHintLabel;
    private readonly SpinBox _propPosXSpin;
    private readonly SpinBox _propPosYSpin;
    private readonly SpinBox _propPosZSpin;
    private readonly SpinBox _propPitchSpin;
    private readonly SpinBox _propYawSpin;
    private readonly SpinBox _propRollSpin;
    private readonly SpinBox _propScaleSpin;
    private readonly Control _propSeatHeightRow;
    private readonly SpinBox _propSeatHeightSpin;
    private readonly CheckBox _propVisibleCheck;
    private readonly Button _propAddTransformCueBtn;
    private readonly Button _removePropBtn;

    // Scene Scenery section
    private readonly VBoxContainer _sceneryBox;
    private readonly LineEdit _sceneryNameEdit;
    private readonly Label _sceneryPathLabel;
    private readonly HBoxContainer _sceneryTransformCueHintRow;
    private readonly Label _sceneryTransformCueHintLabel;
    private readonly SpinBox _sceneryPosXSpin;
    private readonly SpinBox _sceneryPosYSpin;
    private readonly SpinBox _sceneryPosZSpin;
    private readonly SpinBox _sceneryPitchSpin;
    private readonly SpinBox _sceneryYawSpin;
    private readonly SpinBox _sceneryRollSpin;
    private readonly SpinBox _sceneryScaleSpin;
    private readonly CheckBox _sceneryVisibleCheck;
    private readonly CheckBox _sceneryHideFloorCheck;
    private readonly Button _sceneryAddTransformCueBtn;
    private readonly Button _removeSceneryBtn;

    // Instantaneous Transform Cue section (Characters, Props, Sceneries)
    private readonly VBoxContainer _transformCueBox;
    private readonly Label _transformCueOwnerLabel;
    private readonly LineEdit _transformCueLabelEdit;
    private readonly SpinBox _transformCueTimeSpin;
    private readonly CheckBox _transformCueMoveCheck;
    private readonly SpinBox _transformCuePosXSpin;
    private readonly SpinBox _transformCuePosYSpin;
    private readonly SpinBox _transformCuePosZSpin;
    private readonly CheckBox _transformCueRotateCheck;
    private readonly SpinBox _transformCuePitchSpin;
    private readonly SpinBox _transformCueYawSpin;
    private readonly SpinBox _transformCueRollSpin;
    private readonly CheckBox _transformCueScaleCheck;
    private readonly SpinBox _transformCueScaleSpin;
    private readonly Button _transformCueJumpBtn;
    private readonly Button _removeTransformCueBtn;

    // Multi-Character Sync Group section
    private readonly VBoxContainer _syncBox;
    private readonly LineEdit _syncLabelEdit;
    private readonly OptionButton _syncLeaderOption;
    private readonly OptionButton _syncFollowerOption;
    private readonly SpinBox _syncStartSpin;
    private readonly SpinBox _syncDurationSpin;
    private readonly SpinBox _syncBlendSpin;
    private readonly SpinBox _syncOffsetXSpin;
    private readonly SpinBox _syncOffsetZSpin;
    private readonly SpinBox _syncYawSpin;
    private readonly CheckBox _syncHandIkCheck;
    private readonly SpinBox _syncHeightRatioSpin;
    private readonly Button _removeSyncBtn;
    private readonly List<string> _syncCharTrackIds = [];

    public SequencerInspectorPanel(
        CommandHistory history,
        Func<(SceneVec3 Position, SceneVec3 Target, float FovDegrees)> captureViewportCamera,
        Func<float> getPlayheadTime)
    {
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _captureViewportCamera = captureViewportCamera ?? throw new ArgumentNullException(nameof(captureViewportCamera));
        _getPlayheadTime = getPlayheadTime ?? throw new ArgumentNullException(nameof(getPlayheadTime));

        CustomMinimumSize = new Vector2(220, 0);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        AddChild(scroll);

        var root = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rootBox = root;
        scroll.AddChild(root);

        _headerLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.header"),
            Modulate = new Color(0.92f, 0.96f, 1.0f)
        };
        root.AddChild(_headerLabel);

        _playbackLockBanner = PlaybackLockUiHelper.CreateLockBanner(Loc.T("sequencer_inspector.playback_locked_banner"));
        root.AddChild(_playbackLockBanner);

        _emptyLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.empty_prompt"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.68f, 0.75f, 0.82f)
        };
        root.AddChild(_emptyLabel);

        // --- Character Track UI ---
        _charBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_charBox);

        _charNameEdit = new LineEdit();
        _charNameEdit.TextSubmitted += _ => ApplyCharacterFromUi();
        _charNameEdit.FocusExited += ApplyCharacterFromUi;
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_name"), _charNameEdit));

        _charBodyTypesEdit = new LineEdit
        {
            PlaceholderText = Loc.T("sequencer_inspector.field_body_types_placeholder"),
            TooltipText = Loc.T("sequencer_inspector.field_body_types_tooltip")
        };
        _charBodyTypesEdit.TextSubmitted += _ => ApplyCharacterFromUi();
        _charBodyTypesEdit.FocusExited += ApplyCharacterFromUi;
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_body_types"), _charBodyTypesEdit));

        _charOffsetSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Suffix = "s" };
        _charOffsetSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start_offset"), _charOffsetSpin));

        (_charTransformCueHintRow, _charTransformCueHintLabel) = CreateTransformCueHintRow();
        _charBox.AddChild(_charTransformCueHintRow);

        _charPosXSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _charPosXSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: true, editRot: false, editScale: false);
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _charPosXSpin));

        _charPosYSpin = new SpinBox { MinValue = -10.0, MaxValue = 10.0, Step = 0.05, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _charPosYSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: true, editRot: false, editScale: false);
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _charPosYSpin));

        _charPosZSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _charPosZSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: true, editRot: false, editScale: false);
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _charPosZSpin));

        _charPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _charPitchSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: false, editRot: true, editScale: false);
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _charPitchSpin));

        _charYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _charYawSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: false, editRot: true, editScale: false);
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _charYawSpin));

        _charRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _charRollSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: false, editRot: true, editScale: false);
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _charRollSpin));

        _charScaleSpin = new SpinBox { MinValue = 0.05, MaxValue = 10.0, Step = 0.05, Value = 1.0, Suffix = "x", AllowGreater = true };
        _charScaleSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: false, editRot: false, editScale: true);
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_scale"), _charScaleSpin));

        _charAddTransformCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.key_transform_cue"),
            TooltipText = Loc.T("sequencer_inspector.key_transform_cue_char_tooltip")
        };
        _charAddTransformCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.TrackId is string tid)
                AddTransformCueRequested?.Invoke(SceneTransformCueTargetKind.Character, tid);
        };
        _charBox.AddChild(_charAddTransformCueBtn);

        var charFlagsRow1 = new HBoxContainer();
        _charLoopCheck = new CheckBox { Text = Loc.T("sequencer_inspector.char_loop"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLoopCheck.Toggled += _ => ApplyCharacterFromUi();
        _charRootMotionCheck = new CheckBox { Text = Loc.T("sequencer_inspector.char_root_motion"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charRootMotionCheck.Toggled += _ => ApplyCharacterFromUi();
        charFlagsRow1.AddChild(_charLoopCheck);
        charFlagsRow1.AddChild(_charRootMotionCheck);
        _charBox.AddChild(charFlagsRow1);

        _charScaleRootMotionCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.char_scale_root_motion"),
            TooltipText = Loc.T("sequencer_inspector.char_scale_root_motion_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _charScaleRootMotionCheck.Toggled += _ => ApplyCharacterFromUi();
        _charBox.AddChild(_charScaleRootMotionCheck);

        var charFlagsRow2 = new HBoxContainer();
        _charVisibleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.char_visible"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charVisibleCheck.Toggled += _ => ApplyCharacterFromUi();
        _charMutedCheck = new CheckBox { Text = Loc.T("sequencer_inspector.char_mute_pose"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charMutedCheck.Toggled += _ => ApplyCharacterFromUi();
        charFlagsRow2.AddChild(_charVisibleCheck);
        charFlagsRow2.AddChild(_charMutedCheck);
        _charBox.AddChild(charFlagsRow2);

        _charBox.AddChild(new HSeparator());
        _charBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.spring_section"),
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
        });

        _charPhysicsStatusLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.spring_none"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.68f, 0.76f, 0.84f)
        };
        _charBox.AddChild(_charPhysicsStatusLabel);

        _charPhysicsEnabledCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.spring_enable"),
            ButtonPressed = true
        };
        _charPhysicsEnabledCheck.Toggled += _ => ApplyCharacterFromUi();
        _charBox.AddChild(_charPhysicsEnabledCheck);

        _charPhysicsStiffnessSpin = new SpinBox { MinValue = 0.0, MaxValue = 4.0, Step = 0.05, Value = 1.0, Suffix = "x" };
        _charPhysicsStiffnessSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_stiffness"), _charPhysicsStiffnessSpin));

        _charPhysicsGravitySpin = new SpinBox { MinValue = 0.0, MaxValue = 4.0, Step = 0.05, Value = 1.0, Suffix = "x" };
        _charPhysicsGravitySpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_gravity"), _charPhysicsGravitySpin));

        _charPhysicsDragSpin = new SpinBox { MinValue = 0.1, MaxValue = 4.0, Step = 0.05, Value = 1.0, Suffix = "x" };
        _charPhysicsDragSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_drag"), _charPhysicsDragSpin));

        _charPhysicsWindXSpin = new SpinBox { MinValue = -10.0, MaxValue = 10.0, Step = 0.1, Value = 0.0, Suffix = "m/s" };
        _charPhysicsWindXSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_wind_x"), _charPhysicsWindXSpin));

        _charPhysicsWindZSpin = new SpinBox { MinValue = -10.0, MaxValue = 10.0, Step = 0.1, Value = 0.0, Suffix = "m/s" };
        _charPhysicsWindZSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_wind_z"), _charPhysicsWindZSpin));

        _charPhysicsTurbulenceSpin = new SpinBox { MinValue = 0.0, MaxValue = 3.0, Step = 0.05, Value = 0.0 };
        _charPhysicsTurbulenceSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_wind_gusts"), _charPhysicsTurbulenceSpin));

        _charPhysicsFpsSpin = new SpinBox { MinValue = 24, MaxValue = 120, Step = 6, Value = 60, Suffix = "Hz" };
        _charPhysicsFpsSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_bake_rate"), _charPhysicsFpsSpin));

        _charRebakePhysicsBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.rebake_physics"),
            TooltipText = Loc.T("sequencer_inspector.rebake_physics_tooltip")
        };
        _charRebakePhysicsBtn.Pressed += () =>
        {
            if (_selection.TrackId is string tid)
                RebakeSecondaryMotionRequested?.Invoke(tid);
        };
        _charBox.AddChild(_charRebakePhysicsBtn);

        _charPhysicsChainsSection = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charPhysicsChainsSection.AddThemeConstantOverride("separation", 4);

        var chainsHeaderRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        chainsHeaderRow.AddThemeConstantOverride("separation", 4);
        _charPhysicsChainsToggleBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.physics_parts"),
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = Loc.T("sequencer_inspector.physics_parts_tooltip")
        };
        chainsHeaderRow.AddChild(_charPhysicsChainsToggleBtn);

        _charPhysicsAllOnBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.all_on"),
            TooltipText = Loc.T("sequencer_inspector.all_on_tooltip")
        };
        _charPhysicsAllOnBtn.Pressed += () => SetAllPhysicsChainsEnabled(true);
        chainsHeaderRow.AddChild(_charPhysicsAllOnBtn);

        _charPhysicsAllOffBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.all_off"),
            TooltipText = Loc.T("sequencer_inspector.all_off_tooltip")
        };
        _charPhysicsAllOffBtn.Pressed += () => SetAllPhysicsChainsEnabled(false);
        chainsHeaderRow.AddChild(_charPhysicsAllOffBtn);
        _charPhysicsChainsSection.AddChild(chainsHeaderRow);

        _charPhysicsChainsTree = new Tree
        {
            Columns = 1,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Single,
            CustomMinimumSize = new Vector2(0, 175),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _charPhysicsChainsTree.ItemEdited += OnPhysicsChainTreeItemEdited;
        _charPhysicsChainsTree.ItemCollapsed += OnPhysicsChainTreeItemCollapsed;
        _charPhysicsChainsSection.AddChild(_charPhysicsChainsTree);

        _charPhysicsChainsToggleBtn.Pressed += () =>
        {
            _physicsChainsExpanded = !_physicsChainsExpanded;
            _charPhysicsChainsTree.Visible = _physicsChainsExpanded;
            UpdatePhysicsChainsHeaderText();
        };

        _charBox.AddChild(_charPhysicsChainsSection);
        _charBox.AddChild(new HSeparator());

        // --- Baseline Mesh Parts / Costume Visibility ---
        _charMeshPartsSection = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charMeshPartsSection.AddThemeConstantOverride("separation", 4);

        var meshHeaderRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        meshHeaderRow.AddThemeConstantOverride("separation", 4);
        _charMeshPartsToggleBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.mesh_parts"),
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = Loc.T("sequencer_inspector.mesh_parts_tooltip")
        };
        meshHeaderRow.AddChild(_charMeshPartsToggleBtn);

        _charMeshShowAllBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.show_all"),
            TooltipText = Loc.T("sequencer_inspector.show_all_tooltip")
        };
        _charMeshShowAllBtn.Pressed += ShowAllBaselineMeshParts;
        meshHeaderRow.AddChild(_charMeshShowAllBtn);
        _charMeshPartsSection.AddChild(meshHeaderRow);

        _charMeshFilterEdit = new LineEdit
        {
            PlaceholderText = Loc.T("sequencer_inspector.filter_mesh_parts"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _charMeshFilterEdit.TextChanged += _ => RebuildBaselineMeshPartsFromCurrentTrack();
        _charMeshPartsSection.AddChild(_charMeshFilterEdit);

        _charMeshPresetsBox = new HFlowContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charMeshPartsSection.AddChild(_charMeshPresetsBox);

        _charMeshPartsTree = new Tree
        {
            Columns = 1,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Single,
            CustomMinimumSize = new Vector2(0, 155),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _charMeshPartsTree.ItemEdited += OnBaselineMeshPartTreeItemEdited;
        _charMeshPartsSection.AddChild(_charMeshPartsTree);

        _charMeshPartsToggleBtn.Pressed += () =>
        {
            _meshPartsExpanded = !_meshPartsExpanded;
            _charMeshFilterEdit.Visible = _meshPartsExpanded;
            _charMeshPresetsBox.Visible = _meshPartsExpanded && _currentMeshPresets.Count > 0;
            _charMeshPartsTree.Visible = _meshPartsExpanded;
            UpdateMeshPartsHeaderText();
        };

        _charBox.AddChild(_charMeshPartsSection);
        _charBox.AddChild(new HSeparator());

        _addCharStateCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.add_part_cue"),
            TooltipText = Loc.T("sequencer_inspector.add_part_cue_tooltip")
        };
        _addCharStateCueBtn.Pressed += () =>
        {
            if (_selection.TrackId is string tid)
                AddCharacterStateCueRequested?.Invoke(tid);
        };
        _charBox.AddChild(_addCharStateCueBtn);

        _addCharRagdollSpanBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.add_ragdoll_span"),
            TooltipText = Loc.T("sequencer_inspector.add_ragdoll_span_tooltip")
        };
        _addCharRagdollSpanBtn.Pressed += () =>
        {
            if (_selection.TrackId is string tid)
                AddCharacterRagdollSpanRequested?.Invoke(tid);
        };
        _charBox.AddChild(_addCharRagdollSpanBtn);

        _addCharLayerBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.add_layer_button"),
            TooltipText = Loc.T("timeline.add_layer_tooltip")
        };
        _addCharLayerBtn.Pressed += () =>
        {
            if (_selection.TrackId is string tid)
                AddTimelineLayerRequested?.Invoke(tid);
        };
        _charBox.AddChild(_addCharLayerBtn);

        _removeCharBtn = new Button { Text = Loc.T("sequencer_inspector.remove_char_track") };
        _removeCharBtn.Pressed += () =>
        {
            if (_project is not null && _selection.TrackId is string tid && _project.CharacterTracks.Count > 1)
            {
                _history.Execute(new RemoveCharacterTrackCommand(_project, tid));
                SelectionDeleted?.Invoke();
            }
        };
        _charBox.AddChild(_removeCharBtn);

        // --- Character State Cue UI (Timed Mesh Visibility & Physics Overrides) ---
        _charCueBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _charCueBox.AddThemeConstantOverride("separation", 6);
        root.AddChild(_charCueBox);

        _charCueLabelEdit = new LineEdit { PlaceholderText = Loc.T("sequencer_inspector.cue_label_placeholder") };
        _charCueLabelEdit.TextSubmitted += _ => ApplyCharacterStateCueHeaderFromUi();
        _charCueLabelEdit.FocusExited += ApplyCharacterStateCueHeaderFromUi;
        _charCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_cue_label"), _charCueLabelEdit));

        _charCueStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Suffix = "s" };
        _charCueStartSpin.ValueChanged += _ => ApplyCharacterStateCueHeaderFromUi();
        _charCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start_time"), _charCueStartSpin));

        _charCuePhysicsModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charCuePhysicsModeOption.AddItem(Loc.T("sequencer_inspector.physics_mode_unchanged"), 0);
        _charCuePhysicsModeOption.AddItem(Loc.T("sequencer_inspector.physics_mode_enable"), 1);
        _charCuePhysicsModeOption.AddItem(Loc.T("sequencer_inspector.physics_mode_disable"), 2);
        _charCuePhysicsModeOption.ItemSelected += _ => ApplyCharacterStateCueHeaderFromUi();
        _charCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_master_physics"), _charCuePhysicsModeOption));

        _charCueBox.AddChild(new HSeparator());
        var cueMeshHeader = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        cueMeshHeader.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.cue_mesh_parts"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
        });
        var clearCueMeshBtn = new Button { Text = Loc.T("common.clear") };
        clearCueMeshBtn.Pressed += ClearCueMeshOverrides;
        cueMeshHeader.AddChild(clearCueMeshBtn);
        _charCueBox.AddChild(cueMeshHeader);

        _charCueMeshFilterEdit = new LineEdit
        {
            PlaceholderText = Loc.T("sequencer_inspector.filter_mesh_parts"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _charCueMeshFilterEdit.TextChanged += _ => RefreshCharacterStateCueInspector();
        _charCueBox.AddChild(_charCueMeshFilterEdit);

        _charCuePresetsBox = new HFlowContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charCueBox.AddChild(_charCuePresetsBox);

        _charCueMeshTree = new Tree
        {
            Columns = 2,
            HideRoot = true,
            ColumnTitlesVisible = true,
            SelectMode = Tree.SelectModeEnum.Row,
            CustomMinimumSize = new Vector2(0, 155),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _charCueMeshTree.SetColumnTitle(0, Loc.T("sequencer_inspector.col_part"));
        _charCueMeshTree.SetColumnTitle(1, Loc.T("sequencer_inspector.col_action"));
        _charCueMeshTree.SetColumnExpand(0, true);
        _charCueMeshTree.SetColumnExpandRatio(0, 2);
        _charCueMeshTree.SetColumnExpand(1, true);
        _charCueMeshTree.SetColumnExpandRatio(1, 1);
        _charCueMeshTree.ItemEdited += OnCueMeshTreeItemEdited;
        _charCueBox.AddChild(_charCueMeshTree);

        _charCueBox.AddChild(new HSeparator());
        var cuePhysHeader = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        cuePhysHeader.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.cue_physics_parts"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
        });
        var clearCuePhysBtn = new Button { Text = Loc.T("common.clear") };
        clearCuePhysBtn.Pressed += ClearCuePhysicsOverrides;
        cuePhysHeader.AddChild(clearCuePhysBtn);
        _charCueBox.AddChild(cuePhysHeader);

        _charCuePhysicsTree = new Tree
        {
            Columns = 2,
            HideRoot = true,
            ColumnTitlesVisible = true,
            SelectMode = Tree.SelectModeEnum.Row,
            CustomMinimumSize = new Vector2(0, 165),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _charCuePhysicsTree.SetColumnTitle(0, Loc.T("sequencer_inspector.col_group_chain"));
        _charCuePhysicsTree.SetColumnTitle(1, Loc.T("sequencer_inspector.col_action"));
        _charCuePhysicsTree.SetColumnExpand(0, true);
        _charCuePhysicsTree.SetColumnExpandRatio(0, 2);
        _charCuePhysicsTree.SetColumnExpand(1, true);
        _charCuePhysicsTree.SetColumnExpandRatio(1, 1);
        _charCuePhysicsTree.ItemEdited += OnCuePhysicsTreeItemEdited;
        _charCueBox.AddChild(_charCuePhysicsTree);

        _removeCharCueBtn = new Button { Text = Loc.T("sequencer_inspector.delete_part_cue") };
        _removeCharCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.TrackId is string tid && _selection.ItemId is string cid)
            {
                _history.Execute(new RemoveCharacterStateCueCommand(_project, tid, cid), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _charCueBox.AddChild(_removeCharCueBtn);

        // --- Character Ragdoll Span UI (Step 3.5 Deterministic Ragdoll) ---
        _ragdollBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _ragdollBox.AddThemeConstantOverride("separation", 5);
        root.AddChild(_ragdollBox);

        _ragdollStatusLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.ragdoll_cache_pending"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.95f, 0.78f, 0.52f)
        };
        _ragdollBox.AddChild(_ragdollStatusLabel);

        _ragdollLabelEdit = new LineEdit { PlaceholderText = Loc.T("sequencer_inspector.ragdoll_label_placeholder") };
        _ragdollLabelEdit.TextSubmitted += _ => ApplyRagdollSpanFromUi();
        _ragdollLabelEdit.FocusExited += ApplyRagdollSpanFromUi;
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _ragdollLabelEdit));

        _ragdollEnabledCheck = new CheckBox { Text = Loc.T("common.enabled"), ButtonPressed = true };
        _ragdollEnabledCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(_ragdollEnabledCheck);

        _ragdollStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Suffix = "s" };
        _ragdollStartSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start_time"), _ragdollStartSpin));

        _ragdollDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 120.0, Step = 0.05, Value = 3.0, Suffix = "s" };
        _ragdollDurationSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_duration"), _ragdollDurationSpin));

        _ragdollHoldUntilEndCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.ragdoll_hold_until_end"),
            TooltipText = Loc.T("sequencer_inspector.ragdoll_hold_until_end_tooltip")
        };
        _ragdollHoldUntilEndCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(_ragdollHoldUntilEndCheck);

        _ragdollBlendOutSpin = new SpinBox { MinValue = 0.0, MaxValue = 5.0, Step = 0.05, Value = 0.35, Suffix = "s" };
        _ragdollBlendOutSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_blend_out"), _ragdollBlendOutSpin));

        _ragdollBox.AddChild(new HSeparator());
        _ragdollBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.ragdoll_physics_section"),
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
        });

        _ragdollGravitySpin = new SpinBox { MinValue = 0.0, MaxValue = 4.0, Step = 0.05, Value = 1.0, Suffix = "x" };
        _ragdollGravitySpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_gravity"), _ragdollGravitySpin));

        _ragdollDampingSpin = new SpinBox { MinValue = 0.0, MaxValue = 4.0, Step = 0.05, Value = 0.25 };
        _ragdollDampingSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_air_damping"), _ragdollDampingSpin));

        _ragdollMuscleSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.0 };
        _ragdollMuscleSpin.TooltipText = Loc.T("sequencer_inspector.ragdoll_muscle_tooltip");
        _ragdollMuscleSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_muscle_tone"), _ragdollMuscleSpin));

        _ragdollFrictionSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.72 };
        _ragdollFrictionSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_friction"), _ragdollFrictionSpin));

        _ragdollBounceSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.9, Step = 0.05, Value = 0.12 };
        _ragdollBounceSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_bounciness"), _ragdollBounceSpin));

        _ragdollInheritVelSpin = new SpinBox { MinValue = 0.0, MaxValue = 3.0, Step = 0.05, Value = 1.0, Suffix = "x" };
        _ragdollInheritVelSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_inherit_vel"), _ragdollInheritVelSpin));

        _ragdollBox.AddChild(new HSeparator());
        _ragdollBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.ragdoll_impulse_section"),
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
        });

        var impulsePresetRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        impulsePresetRow.AddThemeConstantOverride("separation", 4);
        var limpPresetBtn = new Button { Text = Loc.T("sequencer_inspector.ragdoll_preset_limp"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        limpPresetBtn.Pressed += () => ApplyRagdollImpulsePreset(SceneVec3.Zero, RagdollImpulseTarget.FullBody, muscle: 0.0f);
        var shovePresetBtn = new Button { Text = Loc.T("sequencer_inspector.ragdoll_preset_shove"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        shovePresetBtn.Pressed += () => ApplyRagdollImpulsePreset(new SceneVec3(0f, 1.2f, -4.5f), RagdollImpulseTarget.Torso, muscle: 0.0f);
        var launchPresetBtn = new Button { Text = Loc.T("sequencer_inspector.ragdoll_preset_launch"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        launchPresetBtn.Pressed += () => ApplyRagdollImpulsePreset(new SceneVec3(0f, 4.8f, -2.5f), RagdollImpulseTarget.FullBody, muscle: 0.0f);
        impulsePresetRow.AddChild(limpPresetBtn);
        impulsePresetRow.AddChild(shovePresetBtn);
        impulsePresetRow.AddChild(launchPresetBtn);
        _ragdollBox.AddChild(impulsePresetRow);

        _ragdollImpulseTargetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_torso"));
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_full_body"));
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_head"));
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_hips"));
        _ragdollImpulseTargetOption.ItemSelected += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_target"), _ragdollImpulseTargetOption));

        _ragdollImpulseXSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.25, Suffix = "m/s" };
        _ragdollImpulseXSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_impulse_x"), _ragdollImpulseXSpin));

        _ragdollImpulseYSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.25, Suffix = "m/s" };
        _ragdollImpulseYSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_impulse_y"), _ragdollImpulseYSpin));

        _ragdollImpulseZSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.25, Suffix = "m/s" };
        _ragdollImpulseZSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_impulse_z"), _ragdollImpulseZSpin));

        _ragdollBox.AddChild(new HSeparator());
        _ragdollBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.ragdoll_collisions_section"),
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
        });

        _ragdollCollideFloorCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_collide_floor"), ButtonPressed = true };
        _ragdollCollideFloorCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(_ragdollCollideFloorCheck);

        _ragdollFloorHeightSpin = new SpinBox { MinValue = -50.0, MaxValue = 50.0, Step = 0.05, Value = 0.0, Suffix = "m" };
        _ragdollFloorHeightSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_floor_height"), _ragdollFloorHeightSpin));

        var ragColRow = new HBoxContainer();
        _ragdollCollidePropsCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_collide_props"), ButtonPressed = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _ragdollCollidePropsCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        _ragdollCollideSceneryCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_collide_scenery"), ButtonPressed = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _ragdollCollideSceneryCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        ragColRow.AddChild(_ragdollCollidePropsCheck);
        ragColRow.AddChild(_ragdollCollideSceneryCheck);
        _ragdollBox.AddChild(ragColRow);

        _ragdollSelfCollideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_self_collide"), ButtonPressed = true };
        _ragdollSelfCollideCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(_ragdollSelfCollideCheck);

        _ragdollFpsSpin = new SpinBox { MinValue = 24, MaxValue = 120, Step = 6, Value = 60, Suffix = "Hz" };
        _ragdollFpsSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_bake_rate"), _ragdollFpsSpin));

        _ragdollSubStepsSpin = new SpinBox { MinValue = 1, MaxValue = 12, Step = 1, Value = 4 };
        _ragdollSubStepsSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_sub_steps"), _ragdollSubStepsSpin));

        _ragdollRebakeBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.rebake_ragdoll"),
            TooltipText = Loc.T("sequencer_inspector.rebake_ragdoll_tooltip")
        };
        _ragdollRebakeBtn.Pressed += () =>
        {
            if (_selection.TrackId is string tid)
                RebakeRagdollRequested?.Invoke(tid);
        };
        _ragdollBox.AddChild(_ragdollRebakeBtn);

        _removeRagdollBtn = new Button { Text = Loc.T("sequencer_inspector.delete_ragdoll") };
        _removeRagdollBtn.Pressed += () =>
        {
            if (_project is not null && _selection.TrackId is string tid && _selection.ItemId is string sid)
            {
                _history.Execute(new RemoveCharacterRagdollSpanCommand(_project, tid, sid), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _ragdollBox.AddChild(_removeRagdollBtn);

        // --- Character Timeline Layer UI ---
        _layerBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_layerBox);

        _layerNameEdit = new LineEdit();
        _layerNameEdit.TextSubmitted += _ => ApplyLayerFromUi();
        _layerNameEdit.FocusExited += ApplyLayerFromUi;
        _layerBox.AddChild(MakeRow(Loc.T("sequencer_inspector.layer_name"), _layerNameEdit));

        _layerPriorityLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.layer_priority_highest"),
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
        };
        _layerBox.AddChild(MakeRow(Loc.T("sequencer_inspector.layer_priority"), _layerPriorityLabel));

        var priorityBtnsRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _layerMoveUpBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.layer_move_up"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _layerMoveUpBtn.Pressed += () => MoveSelectedLayerBy(-1);
        priorityBtnsRow.AddChild(_layerMoveUpBtn);

        _layerMoveDownBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.layer_move_down"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _layerMoveDownBtn.Pressed += () => MoveSelectedLayerBy(+1);
        priorityBtnsRow.AddChild(_layerMoveDownBtn);
        _layerBox.AddChild(priorityBtnsRow);

        _layerOffsetSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Suffix = "s" };
        _layerOffsetSpin.ValueChanged += _ => ApplyLayerFromUi();
        _layerBox.AddChild(MakeRow(Loc.T("sequencer_inspector.layer_start_offset"), _layerOffsetSpin));

        var layerFlagsRow = new HBoxContainer();
        _layerLoopCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.layer_loop"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _layerLoopCheck.Toggled += _ => ApplyLayerFromUi();
        _layerMutedCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.layer_mute"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _layerMutedCheck.Toggled += _ => ApplyLayerFromUi();
        layerFlagsRow.AddChild(_layerLoopCheck);
        layerFlagsRow.AddChild(_layerMutedCheck);
        _layerBox.AddChild(layerFlagsRow);

        _removeLayerBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.layer_remove")
        };
        _removeLayerBtn.Pressed += () =>
        {
            if (_project is not null &&
                _selection.TrackId is string tid &&
                _selection.ItemId is string lid &&
                _project.TryGetCharacterTrack(tid) is CharacterTrack ct &&
                ct.EffectiveTimelines.Count > 1)
            {
                _history.Execute(new RemoveCharacterTimelineLayerCommand(_project, tid, lid), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _layerBox.AddChild(_removeLayerBtn);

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

        _camStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Suffix = "s" };
        _camStartSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start"), _camStartSpin));

        _camDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 60.0, Step = 0.05, Suffix = "s" };
        _camDurationSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_duration"), _camDurationSpin));

        _camSmoothingSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.5, Step = 0.02, Suffix = "s" };
        _camSmoothingSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_smoothing"), _camSmoothingSpin));

        _camOrbitSpeedSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 2.0, Suffix = "deg/s" };
        _camOrbitSpeedSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camOrbitSpeedRow = MakeRow(Loc.T("sequencer_inspector.field_orbit_speed"), _camOrbitSpeedSpin);
        _camBox.AddChild(_camOrbitSpeedRow);

        _camFovOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.cam_override_fov") };
        _camFovOverrideCheck.Toggled += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(_camFovOverrideCheck);

        _camFovSpin = new SpinBox { MinValue = 15.0, MaxValue = 110.0, Step = 1.0, Value = 45.0, Suffix = "deg" };
        _camFovSpin.ValueChanged += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_fov"), _camFovSpin));

        _camDistOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.cam_override_dist") };
        _camDistOverrideCheck.Toggled += _ => ApplyCameraShotFromUi();
        _camBox.AddChild(_camDistOverrideCheck);

        _camDistSpin = new SpinBox { MinValue = 0.4, MaxValue = 20.0, Step = 0.1, Value = 3.0, Suffix = "m" };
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
            Modulate = new Color(0.75f, 0.88f, 0.96f)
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

        _envStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Suffix = "s" };
        _envStartSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_cue_start"), _envStartSpin));

        _envTransitionSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Suffix = "s" };
        _envTransitionSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_blend_dur"), _envTransitionSpin));

        _envAzimuthCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_override_azimuth") };
        _envAzimuthCheck.Toggled += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(_envAzimuthCheck);

        _envAzimuthSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _envAzimuthSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_azimuth"), _envAzimuthSpin));

        _envElevationCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_override_elevation") };
        _envElevationCheck.Toggled += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(_envElevationCheck);

        _envElevationSpin = new SpinBox { MinValue = 5.0, MaxValue = 88.0, Step = 2.0, Suffix = "deg" };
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

        _audioStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Suffix = "s" };
        _audioStartSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start"), _audioStartSpin));

        _audioDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 120.0, Step = 0.05, Suffix = "s" };
        _audioDurationSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_duration"), _audioDurationSpin));

        _audioTrimSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Suffix = "s" };
        _audioTrimSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_trim_in"), _audioTrimSpin));

        _audioVolumeSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Value = 1.0 };
        _audioVolumeSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_volume"), _audioVolumeSpin));

        _audioFadeInSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Suffix = "s" };
        _audioFadeInSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_fade_in"), _audioFadeInSpin));

        _audioFadeOutSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Suffix = "s" };
        _audioFadeOutSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_fade_out"), _audioFadeOutSpin));

        _audioTargetCharOption = new OptionButton();
        _audioTargetCharOption.ItemSelected += _ => ApplyAudioClipFromUi();
        _audioBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_voice_actor"), _audioTargetCharOption));

        _audioBox.AddChild(new HSeparator());
        _audioBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.lipsync_section"),
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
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
            Title = Loc.T("sequencer_inspector.browse_rhubarb_title"),
            Filters = ["*.json ; Rhubarb Lip Sync JSON"]
        };
        _rhubarbFileDialog.FileSelected += path =>
        {
            _audioRhubarbPathEdit.Text = path;
            ApplyAudioClipFromUi();
        };
        AddChild(_rhubarbFileDialog);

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

        // --- Scene Prop UI ---
        _propBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_propBox);

        _propNameEdit = new LineEdit();
        _propNameEdit.TextSubmitted += _ => ApplyPropFromUi();
        _propNameEdit.FocusExited += ApplyPropFromUi;
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.prop_name"), _propNameEdit));

        (_propTransformCueHintRow, _propTransformCueHintLabel) = CreateTransformCueHintRow();
        _propBox.AddChild(_propTransformCueHintRow);

        _propPosXSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _propPosXSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _propPosXSpin));

        _propPosYSpin = new SpinBox { MinValue = -10.0, MaxValue = 10.0, Step = 0.05, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _propPosYSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _propPosYSpin));

        _propPosZSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _propPosZSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _propPosZSpin));

        _propPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _propPitchSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _propPitchSpin));

        _propYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _propYawSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _propYawSpin));

        _propRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _propRollSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _propRollSpin));

        _propScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Suffix = "x", AllowGreater = true };
        _propScaleSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: false, editScale: true);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_scale"), _propScaleSpin));

        _propAddTransformCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.key_transform_cue"),
            TooltipText = Loc.T("sequencer_inspector.key_transform_cue_prop_tooltip")
        };
        _propAddTransformCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string pid)
                AddTransformCueRequested?.Invoke(SceneTransformCueTargetKind.Prop, pid);
        };
        _propBox.AddChild(_propAddTransformCueBtn);

        _propSeatHeightSpin = new SpinBox { MinValue = 0.22, MaxValue = 1.15, Step = 0.02, Value = 0.46, Suffix = "m" };
        _propSeatHeightSpin.ValueChanged += _ => ApplyPropFromUi();
        _propSeatHeightRow = MakeRow(Loc.T("sequencer_inspector.prop_seat_height"), _propSeatHeightSpin);
        _propBox.AddChild(_propSeatHeightRow);

        _propVisibleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.prop_visible"), ButtonPressed = true };
        _propVisibleCheck.Toggled += _ => ApplyPropFromUi();
        _propBox.AddChild(_propVisibleCheck);

        _removePropBtn = new Button { Text = Loc.T("sequencer_inspector.prop_remove") };
        _removePropBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string propId)
            {
                _history.Execute(new RemoveScenePropCommand(_project, propId), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _propBox.AddChild(_removePropBtn);

        // --- Imported Scenery UI ---
        _sceneryBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_sceneryBox);

        _sceneryNameEdit = new LineEdit();
        _sceneryNameEdit.TextSubmitted += _ => ApplySceneryFromUi();
        _sceneryNameEdit.FocusExited += ApplySceneryFromUi;
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_name"), _sceneryNameEdit));

        _sceneryPathLabel = new Label
        {
            ClipText = true,
            Modulate = new Color(0.70f, 0.78f, 0.85f)
        };
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_file"), _sceneryPathLabel));

        (_sceneryTransformCueHintRow, _sceneryTransformCueHintLabel) = CreateTransformCueHintRow();
        _sceneryBox.AddChild(_sceneryTransformCueHintRow);

        _sceneryPosXSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _sceneryPosXSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _sceneryPosXSpin));

        _sceneryPosYSpin = new SpinBox { MinValue = -50.0, MaxValue = 50.0, Step = 0.05, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _sceneryPosYSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _sceneryPosYSpin));

        _sceneryPosZSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _sceneryPosZSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _sceneryPosZSpin));

        _sceneryPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _sceneryPitchSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _sceneryPitchSpin));

        _sceneryYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _sceneryYawSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _sceneryYawSpin));

        _sceneryRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _sceneryRollSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _sceneryRollSpin));

        _sceneryScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Suffix = "x", AllowGreater = true };
        _sceneryScaleSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: false, editScale: true);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_scale"), _sceneryScaleSpin));

        _sceneryAddTransformCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.key_transform_cue"),
            TooltipText = Loc.T("sequencer_inspector.key_transform_cue_scenery_tooltip")
        };
        _sceneryAddTransformCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string scId)
                AddTransformCueRequested?.Invoke(SceneTransformCueTargetKind.Scenery, scId);
        };
        _sceneryBox.AddChild(_sceneryAddTransformCueBtn);

        _sceneryVisibleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.char_visible"), ButtonPressed = true };
        _sceneryVisibleCheck.Toggled += _ => ApplySceneryFromUi();
        _sceneryBox.AddChild(_sceneryVisibleCheck);

        _sceneryHideFloorCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.scenery_hide_floor"),
            TooltipText = Loc.T("sequencer_inspector.scenery_hide_floor_tooltip"),
            ButtonPressed = true
        };
        _sceneryHideFloorCheck.Toggled += _ => ApplySceneryFromUi();
        _sceneryBox.AddChild(_sceneryHideFloorCheck);

        _removeSceneryBtn = new Button { Text = Loc.T("sequencer_inspector.remove_scenery") };
        _removeSceneryBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string sceneryId)
            {
                _history.Execute(new RemoveSceneSceneryCommand(_project, sceneryId), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _sceneryBox.AddChild(_removeSceneryBtn);

        // --- Multi-Character Sync Lock UI ---
        _syncBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_syncBox);

        _syncLabelEdit = new LineEdit();
        _syncLabelEdit.TextSubmitted += _ => ApplySyncGroupFromUi();
        _syncLabelEdit.FocusExited += ApplySyncGroupFromUi;
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_label"), _syncLabelEdit));

        _syncLeaderOption = new OptionButton();
        _syncLeaderOption.ItemSelected += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_leader"), _syncLeaderOption));

        _syncFollowerOption = new OptionButton();
        _syncFollowerOption.ItemSelected += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_follower"), _syncFollowerOption));

        _syncStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Suffix = "s" };
        _syncStartSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_start"), _syncStartSpin));

        _syncDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 120.0, Step = 0.05, Suffix = "s" };
        _syncDurationSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_duration"), _syncDurationSpin));

        _syncBlendSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Suffix = "s" };
        _syncBlendSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_blend"), _syncBlendSpin));

        _syncOffsetXSpin = new SpinBox { MinValue = -3.0, MaxValue = 3.0, Step = 0.04, Suffix = "m" };
        _syncOffsetXSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_offset_x"), _syncOffsetXSpin));

        _syncOffsetZSpin = new SpinBox { MinValue = -3.0, MaxValue = 3.0, Step = 0.04, Suffix = "m" };
        _syncOffsetZSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_offset_z"), _syncOffsetZSpin));

        _syncYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _syncYawSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_yaw"), _syncYawSpin));

        _syncHandIkCheck = new CheckBox { Text = Loc.T("sequencer_inspector.sync_hand_ik"), ButtonPressed = true };
        _syncHandIkCheck.Toggled += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(_syncHandIkCheck);

        _syncHeightRatioSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.5 };
        _syncHeightRatioSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_height_ratio"), _syncHeightRatioSpin));

        _removeSyncBtn = new Button { Text = Loc.T("sequencer_inspector.sync_remove") };
        _removeSyncBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string syncId)
            {
                _history.Execute(new RemoveSyncGroupCommand(_project, syncId), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _syncBox.AddChild(_removeSyncBtn);

        // --- Instantaneous Transform Cue UI ---
        _transformCueBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_transformCueBox);

        _transformCueOwnerLabel = new Label
        {
            Modulate = WorkspaceThemeManager.CurrentPalette.TextSecondary,
            ClipText = true
        };
        _transformCueBox.AddChild(_transformCueOwnerLabel);

        _transformCueLabelEdit = new LineEdit { PlaceholderText = Loc.T("sequencer_inspector.transform_cue_placeholder") };
        _transformCueLabelEdit.TextSubmitted += _ => ApplyTransformCueFromUi();
        _transformCueLabelEdit.FocusExited += ApplyTransformCueFromUi;
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _transformCueLabelEdit));

        _transformCueTimeSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Suffix = "s", AllowGreater = true };
        _transformCueTimeSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_time"), _transformCueTimeSpin));

        _transformCueBox.AddChild(new HSeparator());

        _transformCueMoveCheck = new CheckBox { Text = Loc.T("sequencer_inspector.transform_cue_move") };
        _transformCueMoveCheck.Toggled += enabled =>
        {
            SetTransformCueChannelEditability();
            ApplyTransformCueFromUi();
        };
        _transformCueBox.AddChild(_transformCueMoveCheck);

        _transformCuePosXSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _transformCuePosXSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _transformCuePosXSpin));

        _transformCuePosYSpin = new SpinBox { MinValue = -50.0, MaxValue = 50.0, Step = 0.05, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _transformCuePosYSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _transformCuePosYSpin));

        _transformCuePosZSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Suffix = "m", AllowGreater = true, AllowLesser = true };
        _transformCuePosZSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _transformCuePosZSpin));

        _transformCueBox.AddChild(new HSeparator());

        _transformCueRotateCheck = new CheckBox { Text = Loc.T("sequencer_inspector.transform_cue_rotate") };
        _transformCueRotateCheck.Toggled += _ =>
        {
            SetTransformCueChannelEditability();
            ApplyTransformCueFromUi();
        };
        _transformCueBox.AddChild(_transformCueRotateCheck);

        _transformCuePitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _transformCuePitchSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _transformCuePitchSpin));

        _transformCueYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _transformCueYawSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _transformCueYawSpin));

        _transformCueRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Suffix = "deg" };
        _transformCueRollSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _transformCueRollSpin));

        _transformCueBox.AddChild(new HSeparator());

        _transformCueScaleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.field_scale") };
        _transformCueScaleCheck.Toggled += _ =>
        {
            SetTransformCueChannelEditability();
            ApplyTransformCueFromUi();
        };
        _transformCueBox.AddChild(_transformCueScaleCheck);

        _transformCueScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Suffix = "x", AllowGreater = true };
        _transformCueScaleSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_scale"), _transformCueScaleSpin));

        _transformCueBox.AddChild(new HSeparator());

        _transformCueJumpBtn = new Button { Text = Loc.T("sequencer_inspector.transform_cue_jump") };
        _transformCueJumpBtn.Pressed += () =>
        {
            if (_project is not null && _selection.TrackId is string ownerId && _selection.ItemId is string cueId &&
                _project.TryGetTransformCue(_selection.TargetKind, ownerId, cueId) is SceneTransformCue cue)
            {
                JumpToTimeRequested?.Invoke(cue.StartTime);
            }
        };
        _transformCueBox.AddChild(_transformCueJumpBtn);

        _removeTransformCueBtn = new Button { Text = Loc.T("sequencer_inspector.delete_transform_cue") };
        _removeTransformCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.TrackId is string ownerId && _selection.ItemId is string cueId)
            {
                _history.Execute(new RemoveTransformCueCommand(_project, _selection.TargetKind, ownerId, cueId), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _transformCueBox.AddChild(_removeTransformCueBtn);
    }

    public event Action? SelectionDeleted;
    public event Action<string>? AddTimelineLayerRequested;
    public event Action<string>? AddCharacterStateCueRequested;
    public event Action<string>? AddCharacterRagdollSpanRequested;
    public event Action<SceneTransformCueTargetKind, string>? AddTransformCueRequested;
    public event Action<float>? JumpToTimeRequested;
    public event Action<string>? RebakeSecondaryMotionRequested;
    public event Action<string>? RebakeRagdollRequested;

    public Func<string, SecondaryMotionActorStatus?>? SecondaryMotionStatusProvider { get; set; }
    public Func<TimelineEvaluationSample?>? EvaluationSampleProvider { get; set; }

    public void RefreshForPlayheadTime()
    {
        if (_project is null || _playbackLock.IsLocked)
            return;

        if (_selection.Kind is not (SequencerSelectionKind.CharacterTrack or SequencerSelectionKind.SceneProp or SequencerSelectionKind.SceneScenery))
            return;

        // Avoid interrupting active typing inside a SpinBox/LineEdit.
        var focus = GetViewport()?.GuiGetFocusOwner();
        if (focus is not null && IsAncestorOf(focus) && focus is LineEdit)
            return;

        Refresh();
    }

    public void Bind(SceneProject? project, SequencerSelection selection)
    {
        _project = project;
        _selection = selection;
        Refresh();
    }

    public void Refresh()
    {
        _suppressEvents = true;
        try
        {
            _charBox.Visible = false;
            _charCueBox.Visible = false;
            _ragdollBox.Visible = false;
            _transformCueBox.Visible = false;
            _layerBox.Visible = false;
            _propBox.Visible = false;
            _sceneryBox.Visible = false;
            _syncBox.Visible = false;
            _camBox.Visible = false;
            _envBox.Visible = false;
            _audioBox.Visible = false;
            _emptyLabel.Visible = false;

            if (_project is null || _selection.Kind == SequencerSelectionKind.None)
            {
                _headerLabel.Text = Loc.T("sequencer_inspector.header");
                _emptyLabel.Visible = true;
                return;
            }

            switch (_selection.Kind)
            {
                case SequencerSelectionKind.CharacterTrack:
                    RefreshCharacterInspector();
                    break;
                case SequencerSelectionKind.CharacterLayer:
                    RefreshLayerInspector();
                    break;
                case SequencerSelectionKind.CharacterStateCue:
                    RefreshCharacterStateCueInspector();
                    break;
                case SequencerSelectionKind.CharacterRagdollSpan:
                    RefreshRagdollSpanInspector();
                    break;
                case SequencerSelectionKind.TransformCue:
                    RefreshTransformCueInspector();
                    break;
                case SequencerSelectionKind.SceneProp:
                    RefreshPropInspector();
                    break;
                case SequencerSelectionKind.SceneScenery:
                    RefreshSceneryInspector();
                    break;
                case SequencerSelectionKind.SyncGroup:
                    RefreshSyncGroupInspector();
                    break;
                case SequencerSelectionKind.CameraShot:
                    RefreshCameraShotInspector();
                    break;
                case SequencerSelectionKind.EnvironmentDefault:
                case SequencerSelectionKind.EnvironmentCue:
                    RefreshEnvironmentInspector();
                    break;
                case SequencerSelectionKind.AudioTrack:
                    if (_selection.TrackId is string audId &&
                        _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audId, StringComparison.Ordinal)) is AudioTrack selAud)
                    {
                        _headerLabel.Text = Loc.Format("sequencer_inspector.header_audio_track", selAud.Name);
                        _emptyLabel.Text = Loc.Format("sequencer_inspector.empty_audio_track", selAud.Name, selAud.Role, selAud.Clips.Count);
                        _emptyLabel.Visible = true;
                    }
                    else
                    {
                        _headerLabel.Text = Loc.T("sequencer_inspector.header");
                        _emptyLabel.Visible = true;
                    }
                    break;
                case SequencerSelectionKind.AudioClip:
                    RefreshAudioClipInspector();
                    break;
                default:
                    _emptyLabel.Visible = true;
                    break;
            }
        }
        finally
        {
            _suppressEvents = false;
            _playbackLock.ReapplyIfLocked(_rootBox);
        }
    }

    public void SetPlaybackEditLocked(bool locked)
    {
        _playbackLock.SetLocked(_rootBox, _playbackLockBanner, locked);
    }

    private void RefreshCharacterInspector()
    {
        if (_project is null || _selection.TrackId is not string tid)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var track = _project.TryGetCharacterTrack(tid);
        if (track is null)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_character", track.DisplayName);
        _charBox.Visible = true;

        var playhead = _getPlayheadTime();
        var liveTransform = EvaluationSampleProvider?.Invoke() is TimelineEvaluationSample sample &&
                            sample.CharactersByTrackId.TryGetValue(track.TrackId, out var evalChar)
            ? evalChar.WorldTransform
            : TransformCueEvaluator.EvaluateStaticTransform(track.InitialTransform, track.TransformCues, playhead);
        UpdateTransformCueHintRow(_charTransformCueHintRow, _charTransformCueHintLabel, playhead);

        _charNameEdit.Text = track.DisplayName;
        _charBodyTypesEdit.Text = BodyTypeCompatibility.FormatCsv(track.BodyTypes);
        _charOffsetSpin.Value = track.StartOffsetSeconds;
        _charPosXSpin.Value = liveTransform.Position.X;
        _charPosYSpin.Value = liveTransform.Position.Y;
        _charPosZSpin.Value = liveTransform.Position.Z;
        _charPitchSpin.Value = liveTransform.PitchDegrees;
        _charYawSpin.Value = liveTransform.YawDegrees;
        _charRollSpin.Value = liveTransform.RollDegrees;
        _charScaleSpin.Value = liveTransform.Scale;
        _charLoopCheck.ButtonPressed = track.LoopTrack;
        _charRootMotionCheck.ButtonPressed = track.EnableRootMotion;
        _charScaleRootMotionCheck.ButtonPressed = track.ScaleRootMotionWithCharacterScale;
        _charVisibleCheck.ButtonPressed = track.Visible;
        _charMutedCheck.ButtonPressed = track.Muted;

        var sm = track.SecondaryMotion ?? new SecondaryMotionSettings();
        _charPhysicsEnabledCheck.ButtonPressed = sm.Enabled;
        _charPhysicsStiffnessSpin.Value = sm.StiffnessScale;
        _charPhysicsGravitySpin.Value = sm.GravityScale;
        _charPhysicsDragSpin.Value = sm.DragScale;
        _charPhysicsWindXSpin.Value = sm.WindVelocity.X;
        _charPhysicsWindZSpin.Value = sm.WindVelocity.Z;
        _charPhysicsTurbulenceSpin.Value = sm.WindTurbulence;
        _charPhysicsFpsSpin.Value = sm.SimulationFps;

        var physStatus = SecondaryMotionStatusProvider?.Invoke(track.TrackId);
        if (physStatus is { HasSimulationData: true } activeStatus)
        {
            var enabledChainsCount = activeStatus.Chains.Count(c => !sm.IsChainDisabled(c.Name));
            var bakeText = activeStatus.IsBaked
                ? $"Baked {activeStatus.BakedFrameCount}f @ {activeStatus.BakedFps:0}Hz"
                : sm.Enabled ? (enabledChainsCount > 0 ? "Auto-bake pending" : "All parts off") : "Disabled";
            _charPhysicsStatusLabel.Text = Loc.Format("sequencer_inspector.spring_status_detail", activeStatus.SourceFormat, enabledChainsCount, activeStatus.ChainCount, activeStatus.JointCount, activeStatus.ColliderCount, bakeText);
            _charPhysicsStatusLabel.Modulate = new Color(0.55f, 0.90f, 0.72f);
            _charRebakePhysicsBtn.Disabled = !sm.Enabled || enabledChainsCount == 0;
            RebuildPhysicsChainsTree(activeStatus.Chains, sm);
        }
        else
        {
            _charPhysicsStatusLabel.Text = Loc.T("sequencer_inspector.spring_none_detail");
            _charPhysicsStatusLabel.Modulate = new Color(0.68f, 0.76f, 0.84f);
            _charRebakePhysicsBtn.Disabled = true;
            _currentPhysicsChains = [];
            _charPhysicsChainsSection.Visible = false;
        }

        if (physStatus is SecondaryMotionActorStatus actorStatus && actorStatus.MeshPartNames.Count > 0)
        {
            RebuildBaselineMeshPartsTree(actorStatus.MeshPartNames, actorStatus.MeshPartPresets, track);
        }
        else
        {
            _currentMeshParts = [];
            _currentMeshPresets = [];
            _charMeshPartsSection.Visible = false;
        }

        _removeCharBtn.Disabled = _project.CharacterTracks.Count <= 1;
    }

    private void RefreshLayerInspector()
    {
        if (_project is null || _selection.TrackId is not string tid || _selection.ItemId is not string lid)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var track = _project.TryGetCharacterTrack(tid);
        if (track is null)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var layers = track.EffectiveTimelines;
        var layerIdx = -1;
        for (var i = 0; i < layers.Count; i++)
        {
            if (string.Equals(layers[i].LayerId, lid, StringComparison.Ordinal))
            {
                layerIdx = i;
                break;
            }
        }

        if (layerIdx < 0)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var layer = layers[layerIdx];
        _headerLabel.Text = Loc.Format("sequencer_inspector.layer_header", layer.Name, layerIdx);
        _layerBox.Visible = true;

        _layerNameEdit.Text = layer.Name;
        _layerPriorityLabel.Text = layerIdx == 0
            ? Loc.T("sequencer_inspector.layer_priority_highest")
            : Loc.Format("sequencer_inspector.layer_priority_below", layerIdx, layerIdx - 1);
        _layerMoveUpBtn.Disabled = layerIdx <= 0;
        _layerMoveDownBtn.Disabled = layerIdx >= layers.Count - 1;
        _layerOffsetSpin.Value = layer.StartOffsetSeconds;
        _layerLoopCheck.ButtonPressed = layer.LoopLayer;
        _layerMutedCheck.ButtonPressed = layer.Muted;
        _removeLayerBtn.Disabled = layers.Count <= 1;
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
        _camTargetCharOption.Disabled = isManual;
        _camTargetBoneOption.Disabled = isManual;
        _camFramingOption.Disabled = isManual;
        _camSmoothingSpin.Editable = !isManual;
        _camOrbitSpeedRow.Visible = shot.Preset == DirectorShotPreset.HeroOrbit;
        _camKeyframesBox.Visible = isManual;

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

    private void RefreshPropInspector()
    {
        if (_project is null || _selection.ItemId is not string propId ||
            _project.TryGetProp(propId) is not SceneProp prop)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.prop_header", prop.DisplayName);
        _propBox.Visible = true;

        var playhead = _getPlayheadTime();
        var liveTransform = EvaluationSampleProvider?.Invoke() is TimelineEvaluationSample sample &&
                            sample.PropTransformsById.TryGetValue(prop.PropId, out var evalProp)
            ? evalProp
            : TransformCueEvaluator.EvaluateStaticTransform(prop.Transform, prop.TransformCues, playhead);
        UpdateTransformCueHintRow(_propTransformCueHintRow, _propTransformCueHintLabel, playhead);

        _propNameEdit.Text = prop.DisplayName;
        _propPosXSpin.Value = liveTransform.Position.X;
        _propPosYSpin.Value = liveTransform.Position.Y;
        _propPosZSpin.Value = liveTransform.Position.Z;
        _propPitchSpin.Value = liveTransform.PitchDegrees;
        _propYawSpin.Value = liveTransform.YawDegrees;
        _propRollSpin.Value = liveTransform.RollDegrees;
        _propScaleSpin.Value = liveTransform.Scale;
        _propVisibleCheck.ButtonPressed = prop.Visible;

        var primaryAnchor = prop.Anchors.FirstOrDefault();
        var hasSeat = primaryAnchor?.SeatHeightMeters.HasValue == true;
        _propSeatHeightRow.Visible = hasSeat;
        if (hasSeat)
            _propSeatHeightSpin.Value = primaryAnchor!.SeatHeightMeters!.Value;
    }

    private void RefreshSyncGroupInspector()
    {
        if (_project is null || _selection.ItemId is not string syncId ||
            _project.TryGetSyncGroup(syncId) is not MultiCharacterSyncGroup sync)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.sync_header", sync.Label);
        _syncBox.Visible = true;

        _syncLabelEdit.Text = sync.Label;
        _syncStartSpin.Value = sync.StartTime;
        _syncDurationSpin.Value = sync.DurationSeconds;
        _syncBlendSpin.Value = sync.BlendSeconds;
        _syncOffsetXSpin.Value = sync.RelativeOffset.X;
        _syncOffsetZSpin.Value = sync.RelativeOffset.Z;
        _syncYawSpin.Value = sync.RelativeYawDegrees;
        _syncHandIkCheck.ButtonPressed = sync.EnableHandContactIk;
        _syncHeightRatioSpin.Value = sync.ContactHeightRatio;
        _syncHeightRatioSpin.Editable = sync.EnableHandContactIk;

        _syncLeaderOption.Clear();
        _syncFollowerOption.Clear();
        _syncCharTrackIds.Clear();

        var leaderIdx = 0;
        var followerIdx = 0;
        for (var i = 0; i < _project.CharacterTracks.Count; i++)
        {
            var ct = _project.CharacterTracks[i];
            _syncCharTrackIds.Add(ct.TrackId);
            _syncLeaderOption.AddItem(ct.DisplayName);
            _syncFollowerOption.AddItem(ct.DisplayName);
            if (string.Equals(ct.TrackId, sync.LeaderCharacterTrackId, StringComparison.Ordinal))
                leaderIdx = i;
            if (string.Equals(ct.TrackId, sync.FollowerCharacterTrackId, StringComparison.Ordinal))
                followerIdx = i;
        }

        if (_syncCharTrackIds.Count > 0)
        {
            _syncLeaderOption.Selected = leaderIdx;
            _syncFollowerOption.Selected = followerIdx;
        }
    }

    private void ApplyPropFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string propId)
            return;

        var existing = _project.TryGetProp(propId);
        if (existing is null)
            return;

        var anchors = existing.Anchors;
        if (_propSeatHeightRow.Visible && anchors.Count > 0 && anchors[0].SeatHeightMeters.HasValue)
        {
            var updatedAnchors = anchors.ToArray();
            updatedAnchors[0] = updatedAnchors[0] with { SeatHeightMeters = (float)_propSeatHeightSpin.Value };
            anchors = updatedAnchors;
        }

        var updated = existing with
        {
            DisplayName = string.IsNullOrWhiteSpace(_propNameEdit.Text) ? existing.DisplayName : _propNameEdit.Text.Trim(),
            Transform = TransformCueEvaluator.NormalizeCueTime(_getPlayheadTime()) <= 0f
                ? new SceneTransform(
                    new SceneVec3((float)_propPosXSpin.Value, (float)_propPosYSpin.Value, (float)_propPosZSpin.Value),
                    yawDegrees: (float)_propYawSpin.Value,
                    scale: (float)_propScaleSpin.Value,
                    pitchDegrees: (float)_propPitchSpin.Value,
                    rollDegrees: (float)_propRollSpin.Value)
                : existing.Transform,
            Visible = _propVisibleCheck.ButtonPressed,
            Anchors = anchors
        };

        if (updated != existing)
            _history.Execute(new UpdateScenePropCommand(_project, updated));
    }

    private void RefreshSceneryInspector()
    {
        if (_project is null || _selection.ItemId is not string sceneryId ||
            _project.TryGetScenery(sceneryId) is not SceneScenery scenery)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_scenery", scenery.DisplayName);
        _sceneryBox.Visible = true;

        var playhead = _getPlayheadTime();
        var liveTransform = EvaluationSampleProvider?.Invoke() is TimelineEvaluationSample sample &&
                            sample.SceneryTransformsById.TryGetValue(scenery.SceneryId, out var evalScenery)
            ? evalScenery
            : TransformCueEvaluator.EvaluateStaticTransform(scenery.Transform, scenery.TransformCues, playhead);
        UpdateTransformCueHintRow(_sceneryTransformCueHintRow, _sceneryTransformCueHintLabel, playhead);

        _sceneryNameEdit.Text = scenery.DisplayName;
        _sceneryPathLabel.Text = System.IO.Path.GetFileName(scenery.AssetPath);
        _sceneryPathLabel.TooltipText = scenery.AssetPath;
        _sceneryPosXSpin.Value = liveTransform.Position.X;
        _sceneryPosYSpin.Value = liveTransform.Position.Y;
        _sceneryPosZSpin.Value = liveTransform.Position.Z;
        _sceneryPitchSpin.Value = liveTransform.PitchDegrees;
        _sceneryYawSpin.Value = liveTransform.YawDegrees;
        _sceneryRollSpin.Value = liveTransform.RollDegrees;
        _sceneryScaleSpin.Value = liveTransform.Scale;
        _sceneryVisibleCheck.ButtonPressed = scenery.Visible;
        _sceneryHideFloorCheck.ButtonPressed = scenery.HideReferenceFloor;
    }

    private void ApplySceneryFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string sceneryId)
            return;

        var existing = _project.TryGetScenery(sceneryId);
        if (existing is null)
            return;

        var updated = existing with
        {
            DisplayName = string.IsNullOrWhiteSpace(_sceneryNameEdit.Text) ? existing.DisplayName : _sceneryNameEdit.Text.Trim(),
            Transform = TransformCueEvaluator.NormalizeCueTime(_getPlayheadTime()) <= 0f
                ? new SceneTransform(
                    new SceneVec3((float)_sceneryPosXSpin.Value, (float)_sceneryPosYSpin.Value, (float)_sceneryPosZSpin.Value),
                    yawDegrees: (float)_sceneryYawSpin.Value,
                    scale: (float)_sceneryScaleSpin.Value,
                    pitchDegrees: (float)_sceneryPitchSpin.Value,
                    rollDegrees: (float)_sceneryRollSpin.Value)
                : existing.Transform,
            Visible = _sceneryVisibleCheck.ButtonPressed,
            HideReferenceFloor = _sceneryHideFloorCheck.ButtonPressed
        };

        if (updated != existing)
            _history.Execute(new UpdateSceneSceneryCommand(_project, updated));
    }

    private void ApplySyncGroupFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string syncId)
            return;

        var existing = _project.TryGetSyncGroup(syncId);
        if (existing is null || _syncCharTrackIds.Count < 2)
            return;

        var leaderId = _syncCharTrackIds[Math.Clamp(_syncLeaderOption.Selected, 0, _syncCharTrackIds.Count - 1)];
        var followerId = _syncCharTrackIds[Math.Clamp(_syncFollowerOption.Selected, 0, _syncCharTrackIds.Count - 1)];
        if (string.Equals(leaderId, followerId, StringComparison.Ordinal))
            return;

        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(_syncLabelEdit.Text) ? existing.Label : _syncLabelEdit.Text.Trim(),
            LeaderCharacterTrackId = leaderId,
            FollowerCharacterTrackId = followerId,
            StartTime = (float)_syncStartSpin.Value,
            DurationSeconds = (float)_syncDurationSpin.Value,
            BlendSeconds = (float)_syncBlendSpin.Value,
            RelativeOffset = new SceneVec3((float)_syncOffsetXSpin.Value, existing.RelativeOffset.Y, (float)_syncOffsetZSpin.Value),
            RelativeYawDegrees = (float)_syncYawSpin.Value,
            EnableHandContactIk = _syncHandIkCheck.ButtonPressed,
            ContactHeightRatio = (float)_syncHeightRatioSpin.Value
        };

        if (updated != existing)
            _history.Execute(new UpdateSyncGroupCommand(_project, updated));
    }

    private void PopulateCharacterDropdown(
        OptionButton dropdown,
        List<string?> idStorage,
        string includeAutoLabel,
        string? selectedId)
    {
        dropdown.Clear();
        idStorage.Clear();

        dropdown.AddItem(includeAutoLabel);
        idStorage.Add(null);

        if (_project is null)
            return;

        var selectedIndex = 0;
        for (var i = 0; i < _project.CharacterTracks.Count; i++)
        {
            var ct = _project.CharacterTracks[i];
            dropdown.AddItem(ct.DisplayName);
            idStorage.Add(ct.TrackId);
            if (string.Equals(ct.TrackId, selectedId, StringComparison.Ordinal))
                selectedIndex = i + 1;
        }

        dropdown.Selected = selectedIndex;
    }

    private void ApplyCharacterFromUi()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid)
            return;

        var existing = _project.TryGetCharacterTrack(tid);
        if (existing is null)
            return;

        var name = string.IsNullOrWhiteSpace(_charNameEdit.Text) ? existing.DisplayName : _charNameEdit.Text.Trim();
        var bodyTypes = BodyTypeCompatibility.ParseCsv(_charBodyTypesEdit.Text);
        var bodyTypesChanged = !existing.BodyTypes.SequenceEqual(bodyTypes, StringComparer.Ordinal);
        var updated = existing with
        {
            DisplayName = name,
            BodyTypes = bodyTypesChanged ? bodyTypes : existing.BodyTypes,
            StartOffsetSeconds = (float)_charOffsetSpin.Value,
            InitialTransform = TransformCueEvaluator.NormalizeCueTime(_getPlayheadTime()) <= 0f
                ? new SceneTransform(
                    position: new SceneVec3((float)_charPosXSpin.Value, (float)_charPosYSpin.Value, (float)_charPosZSpin.Value),
                    yawDegrees: (float)_charYawSpin.Value,
                    scale: (float)_charScaleSpin.Value,
                    pitchDegrees: (float)_charPitchSpin.Value,
                    rollDegrees: (float)_charRollSpin.Value)
                : existing.InitialTransform,
            LoopTrack = _charLoopCheck.ButtonPressed,
            EnableRootMotion = _charRootMotionCheck.ButtonPressed,
            ScaleRootMotionWithCharacterScale = _charScaleRootMotionCheck.ButtonPressed,
            Visible = _charVisibleCheck.ButtonPressed,
            Muted = _charMutedCheck.ButtonPressed,
            SecondaryMotion = (existing.SecondaryMotion ?? new SecondaryMotionSettings()) with
            {
                Enabled = _charPhysicsEnabledCheck.ButtonPressed,
                StiffnessScale = (float)_charPhysicsStiffnessSpin.Value,
                GravityScale = (float)_charPhysicsGravitySpin.Value,
                DragScale = (float)_charPhysicsDragSpin.Value,
                WindVelocity = new SceneVec3((float)_charPhysicsWindXSpin.Value, existing.SecondaryMotion?.WindVelocity.Y ?? 0f, (float)_charPhysicsWindZSpin.Value),
                WindTurbulence = (float)_charPhysicsTurbulenceSpin.Value,
                SimulationFps = Math.Clamp((int)Math.Round(_charPhysicsFpsSpin.Value), 24, 120)
            }
        };

        if (bodyTypesChanged || updated != existing)
            _history.Execute(new UpdateCharacterTrackCommand(_project, updated));
    }

    private void RebuildPhysicsChainsTree(
        IReadOnlyList<SecondaryMotionChainInfo> chains,
        SecondaryMotionSettings settings)
    {
        _currentPhysicsChains = chains;
        _physicsChainsByCategory.Clear();
        _charPhysicsChainsTree.Clear();

        if (chains.Count == 0)
        {
            _charPhysicsChainsSection.Visible = false;
            return;
        }

        _charPhysicsChainsSection.Visible = true;
        _charPhysicsChainsTree.Visible = _physicsChainsExpanded;
        _charPhysicsChainsSection.Modulate = settings.Enabled
            ? Colors.White
            : new Color(0.70f, 0.72f, 0.76f, 0.85f);

        var prevSuppress = _suppressEvents;
        _suppressEvents = true;
        try
        {
            var root = _charPhysicsChainsTree.CreateItem();
            var palette = WorkspaceThemeManager.CurrentPalette;

            var grouped = chains
                .GroupBy(c => c.Category, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g =>
                {
                    for (var i = 0; i < SecondaryMotionCategorizer.CategoryOrder.Count; i++)
                    {
                        if (string.Equals(SecondaryMotionCategorizer.CategoryOrder[i], g.Key, StringComparison.OrdinalIgnoreCase))
                            return i;
                    }

                    return SecondaryMotionCategorizer.CategoryOrder.Count;
                })
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var group in grouped)
            {
                var categoryName = group.Key;
                var items = group.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToArray();
                _physicsChainsByCategory[categoryName] = items.Select(i => i.Name).ToArray();

                var enabledInGroup = items.Count(i => !settings.IsChainDisabled(i.Name));
                var groupItem = _charPhysicsChainsTree.CreateItem(root);
                groupItem.SetCellMode(0, TreeItem.TreeCellMode.Check);
                groupItem.SetEditable(0, true);
                groupItem.SetText(0, $"{categoryName} ({enabledInGroup}/{items.Length})");
                groupItem.SetMetadata(0, $"cat:{categoryName}");
                groupItem.SetCustomColor(0, palette.AccentHover);

                if (enabledInGroup == 0)
                {
                    groupItem.SetChecked(0, false);
                }
                else if (enabledInGroup == items.Length)
                {
                    groupItem.SetChecked(0, true);
                }
                else
                {
                    groupItem.SetIndeterminate(0, true);
                }

                // Start categories collapsed if there are many chains so the tree stays compact,
                // unless the user already toggled it explicitly.
                groupItem.Collapsed = _collapsedPhysicsCategories.Contains(categoryName);

                foreach (var chain in items)
                {
                    var isEnabled = !settings.IsChainDisabled(chain.Name);
                    var childItem = _charPhysicsChainsTree.CreateItem(groupItem);
                    childItem.SetCellMode(0, TreeItem.TreeCellMode.Check);
                    childItem.SetEditable(0, true);
                    childItem.SetChecked(0, isEnabled);
                    var jointSuffix = chain.JointCount == 1 ? "1 joint" : $"{chain.JointCount} joints";
                    childItem.SetText(0, $"{chain.Name} ({jointSuffix})");
                    childItem.SetMetadata(0, $"chain:{chain.Name}");
                    childItem.SetCustomColor(0, isEnabled ? palette.TextPrimary : palette.TextMuted);
                }
            }

            UpdatePhysicsChainsHeaderText(settings);
        }
        finally
        {
            _suppressEvents = prevSuppress;
        }
    }

    private void UpdatePhysicsChainsHeaderText(SecondaryMotionSettings? settings = null)
    {
        var sm = settings;
        if (sm is null && _project is not null && _selection.TrackId is string tid)
            sm = _project.TryGetCharacterTrack(tid)?.SecondaryMotion;

        var total = _currentPhysicsChains.Count;
        var enabled = sm is null
            ? total
            : _currentPhysicsChains.Count(c => !sm.IsChainDisabled(c.Name));
        var arrow = _physicsChainsExpanded ? "v" : ">";
        _charPhysicsChainsToggleBtn.Text = Loc.Format("sequencer_inspector.physics_parts_count", arrow, enabled, total);
    }

    private void OnPhysicsChainTreeItemCollapsed(TreeItem item)
    {
        var meta = item.GetMetadata(0).AsString();
        if (string.IsNullOrEmpty(meta) || !meta.StartsWith("cat:", StringComparison.Ordinal))
            return;

        var cat = meta["cat:".Length..];
        if (item.Collapsed)
            _collapsedPhysicsCategories.Add(cat);
        else
            _collapsedPhysicsCategories.Remove(cat);
    }

    private void OnPhysicsChainTreeItemEdited()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid)
            return;

        var edited = _charPhysicsChainsTree.GetEdited();
        if (edited is null)
            return;

        var existing = _project.TryGetCharacterTrack(tid);
        if (existing is null)
            return;

        var meta = edited.GetMetadata(0).AsString();
        if (string.IsNullOrEmpty(meta))
            return;

        var isChecked = edited.IsChecked(0);
        var sm = existing.SecondaryMotion ?? new SecondaryMotionSettings();
        var disabledSet = new HashSet<string>(sm.DisabledChains ?? [], StringComparer.OrdinalIgnoreCase);

        if (meta.StartsWith("cat:", StringComparison.Ordinal))
        {
            var cat = meta["cat:".Length..];
            if (_physicsChainsByCategory.TryGetValue(cat, out var chainNames))
            {
                foreach (var name in chainNames)
                {
                    if (isChecked)
                        disabledSet.Remove(name);
                    else
                        disabledSet.Add(name);
                }
            }
        }
        else if (meta.StartsWith("chain:", StringComparison.Ordinal))
        {
            var chainName = meta["chain:".Length..];
            if (isChecked)
                disabledSet.Remove(chainName);
            else
                disabledSet.Add(chainName);
        }
        else
        {
            return;
        }

        CommitDisabledPhysicsChains(existing, sm, disabledSet);
    }

    private void SetAllPhysicsChainsEnabled(bool enabled)
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid)
            return;

        var existing = _project.TryGetCharacterTrack(tid);
        if (existing is null || _currentPhysicsChains.Count == 0)
            return;

        var sm = existing.SecondaryMotion ?? new SecondaryMotionSettings();
        var disabledSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!enabled)
        {
            foreach (var c in _currentPhysicsChains)
                disabledSet.Add(c.Name);
        }

        CommitDisabledPhysicsChains(existing, sm, disabledSet);
    }

    private void CommitDisabledPhysicsChains(
        CharacterTrack existing,
        SecondaryMotionSettings sm,
        HashSet<string> disabledSet)
    {
        var sorted = disabledSet.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        var currentSorted = (sm.DisabledChains ?? []).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        if (sorted.SequenceEqual(currentSorted, StringComparer.OrdinalIgnoreCase))
            return;

        var updated = existing with
        {
            SecondaryMotion = sm with { DisabledChains = sorted }
        };
        _history.Execute(new UpdateCharacterTrackCommand(_project!, updated), allowMerge: false);
    }

    private void RebuildBaselineMeshPartsFromCurrentTrack()
    {
        if (_project is null || _selection.TrackId is not string tid)
            return;

        if (_project.TryGetCharacterTrack(tid) is CharacterTrack track)
            RebuildBaselineMeshPartsTree(_currentMeshParts, _currentMeshPresets, track);
    }

    private void RebuildBaselineMeshPartsTree(
        IReadOnlyList<string> partNames,
        IReadOnlyList<CharacterMeshPartPreset> presets,
        CharacterTrack track)
    {
        _currentMeshParts = partNames;
        _currentMeshPresets = presets;
        _charMeshPartsTree.Clear();

        if (partNames.Count == 0)
        {
            _charMeshPartsSection.Visible = false;
            return;
        }

        _charMeshPartsSection.Visible = true;
        _charMeshFilterEdit.Visible = _meshPartsExpanded;
        _charMeshPartsTree.Visible = _meshPartsExpanded;

        var hiddenSet = new HashSet<string>(track.HiddenMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var filter = _charMeshFilterEdit.Text?.Trim() ?? string.Empty;
        var hasFilter = !string.IsNullOrEmpty(filter);

        // Rebuild optional MMD Material Morph preset buttons
        foreach (var child in _charMeshPresetsBox.GetChildren())
            child.QueueFree();
        _charMeshPresetsBox.Visible = _meshPartsExpanded && presets.Count > 0;
        foreach (var preset in presets)
        {
            var captured = preset;
            var allHidden = preset.HiddenPartNames.All(p => hiddenSet.Contains(p));
            var btn = new Button
            {
                Text = preset.Name,
                ToggleMode = true,
                ButtonPressed = allHidden,
                TooltipText = Loc.Format("sequencer_inspector.preset_toggle_tooltip", preset.Name, string.Join(", ", preset.HiddenPartNames))
            };
            btn.Toggled += pressed => ToggleBaselineMeshPreset(captured, pressed);
            _charMeshPresetsBox.AddChild(btn);
        }

        var prevSuppress = _suppressEvents;
        _suppressEvents = true;
        try
        {
            var root = _charMeshPartsTree.CreateItem();
            var palette = WorkspaceThemeManager.CurrentPalette;

            for (var i = 0; i < partNames.Count; i++)
            {
                var partName = partNames[i];
                if (hasFilter && !partName.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    continue;

                var isVisible = !hiddenSet.Contains(partName);
                var item = _charMeshPartsTree.CreateItem(root);
                item.SetCellMode(0, TreeItem.TreeCellMode.Check);
                item.SetEditable(0, true);
                item.SetChecked(0, isVisible);
                item.SetText(0, partName);
                item.SetMetadata(0, partName);
                item.SetCustomColor(0, isVisible ? palette.TextPrimary : palette.TextMuted);
            }

            UpdateMeshPartsHeaderText(track);
        }
        finally
        {
            _suppressEvents = prevSuppress;
        }
    }

    private void UpdateMeshPartsHeaderText(CharacterTrack? track = null)
    {
        var ct = track;
        if (ct is null && _project is not null && _selection.TrackId is string tid)
            ct = _project.TryGetCharacterTrack(tid);

        var hiddenSet = new HashSet<string>(ct?.HiddenMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var total = _currentMeshParts.Count;
        var visible = _currentMeshParts.Count(p => !hiddenSet.Contains(p));
        var arrow = _meshPartsExpanded ? "v" : ">";
        _charMeshPartsToggleBtn.Text = Loc.Format("sequencer_inspector.mesh_parts_count", arrow, visible, total);
    }

    private void OnBaselineMeshPartTreeItemEdited()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid)
            return;

        var edited = _charMeshPartsTree.GetEdited();
        if (edited is null)
            return;

        var existing = _project.TryGetCharacterTrack(tid);
        if (existing is null)
            return;

        var partName = edited.GetMetadata(0).AsString();
        if (string.IsNullOrWhiteSpace(partName))
            return;

        var isVisible = edited.IsChecked(0);
        var hiddenSet = new HashSet<string>(existing.HiddenMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        if (isVisible)
            hiddenSet.Remove(partName);
        else
            hiddenSet.Add(partName);

        CommitBaselineHiddenMeshParts(existing, hiddenSet);
    }

    private void ToggleBaselineMeshPreset(CharacterMeshPartPreset preset, bool hidePresetParts)
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid)
            return;

        var existing = _project.TryGetCharacterTrack(tid);
        if (existing is null)
            return;

        var hiddenSet = new HashSet<string>(existing.HiddenMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var part in preset.HiddenPartNames)
        {
            if (hidePresetParts)
                hiddenSet.Add(part);
            else
                hiddenSet.Remove(part);
        }

        CommitBaselineHiddenMeshParts(existing, hiddenSet);
    }

    private void ShowAllBaselineMeshParts()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid)
            return;

        var existing = _project.TryGetCharacterTrack(tid);
        if (existing is null || existing.HiddenMeshParts.Count == 0)
            return;

        CommitBaselineHiddenMeshParts(existing, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    private void CommitBaselineHiddenMeshParts(CharacterTrack existing, HashSet<string> hiddenSet)
    {
        var sorted = hiddenSet.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        var curSorted = (existing.HiddenMeshParts ?? []).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        if (sorted.SequenceEqual(curSorted, StringComparer.OrdinalIgnoreCase))
            return;

        _history.Execute(new UpdateCharacterTrackCommand(_project!, existing with { HiddenMeshParts = sorted }), allowMerge: false);
    }

    // --- Character State Cue Inspector (Timed Mesh & Physics Overrides) ---

    private void RefreshCharacterStateCueInspector()
    {
        if (_project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var track = _project.TryGetCharacterTrack(tid);
        var cue = _project.TryGetCharacterStateCue(tid, cid);
        if (track is null || cue is null)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_part_cue", track.DisplayName);
        _charCueBox.Visible = true;

        var prevSuppress = _suppressEvents;
        _suppressEvents = true;
        try
        {
            _charCueLabelEdit.Text = cue.Label;
            _charCueStartSpin.Value = cue.StartTime;
            _charCuePhysicsModeOption.Selected = cue.PhysicsEnabled switch
            {
                true => 1,
                false => 2,
                null => 0
            };

            var status = SecondaryMotionStatusProvider?.Invoke(tid);
            var meshParts = status?.MeshPartNames ?? [];
            var presets = status?.MeshPartPresets ?? [];
            var chains = status?.Chains ?? [];

            var showSet = new HashSet<string>(cue.ShowMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
            var hideSet = new HashSet<string>(cue.HideMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
            var enSet = new HashSet<string>(cue.EnablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);
            var disSet = new HashSet<string>(cue.DisablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);

            // Rebuild Cue MMD Presets (quick Hide / Show buttons)
            foreach (var child in _charCuePresetsBox.GetChildren())
                child.QueueFree();
            _charCuePresetsBox.Visible = presets.Count > 0;
            foreach (var preset in presets)
            {
                var captured = preset;
                var isHidingPreset = preset.HiddenPartNames.All(p => hideSet.Contains(p));
                var btn = new Button
                {
                    Text = isHidingPreset ? $"[Hide] {preset.Name}" : preset.Name,
                    TooltipText = Loc.Format("sequencer_inspector.preset_cue_toggle_tooltip", preset.Name, string.Join(", ", preset.HiddenPartNames))
                };
                btn.Pressed += () => ApplyPresetToCue(captured);
                _charCuePresetsBox.AddChild(btn);
            }

            // Rebuild Cue Mesh Parts Tree
            _charCueMeshTree.Clear();
            var meshRoot = _charCueMeshTree.CreateItem();
            var filter = _charCueMeshFilterEdit.Text?.Trim() ?? string.Empty;
            var hasFilter = !string.IsNullOrEmpty(filter);
            var palette = WorkspaceThemeManager.CurrentPalette;

            foreach (var part in meshParts)
            {
                if (hasFilter && !part.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    continue;

                var stateIdx = showSet.Contains(part) ? 1 : (hideSet.Contains(part) ? 2 : 0);
                var item = _charCueMeshTree.CreateItem(meshRoot);
                item.SetText(0, part);
                item.SetMetadata(0, part);
                item.SetCellMode(1, TreeItem.TreeCellMode.Range);
                item.SetEditable(1, true);
                item.SetText(1, "Unchanged,Show,Hide");
                item.SetRange(1, stateIdx);
                item.SetCustomColor(1, stateIdx switch
                {
                    1 => new Color(0.55f, 0.92f, 0.68f),
                    2 => new Color(0.95f, 0.55f, 0.48f),
                    _ => palette.TextMuted
                });
            }

            // Rebuild Cue Physics Parts Tree (Categories + Individual Chains)
            _charCuePhysicsTree.Clear();
            _cuePhysicsChainsByCategory.Clear();
            var physRoot = _charCuePhysicsTree.CreateItem();
            var grouped = chains
                .GroupBy(c => c.Category, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g =>
                {
                    for (var i = 0; i < SecondaryMotionCategorizer.CategoryOrder.Count; i++)
                    {
                        if (string.Equals(SecondaryMotionCategorizer.CategoryOrder[i], g.Key, StringComparison.OrdinalIgnoreCase))
                            return i;
                    }

                    return SecondaryMotionCategorizer.CategoryOrder.Count;
                })
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var group in grouped)
            {
                var catName = group.Key;
                var items = group.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToArray();
                _cuePhysicsChainsByCategory[catName] = items.Select(i => i.Name).ToArray();

                var allEn = items.All(i => enSet.Contains(i.Name));
                var allDis = items.All(i => disSet.Contains(i.Name));
                var catIdx = allEn ? 1 : (allDis ? 2 : 0);

                var catItem = _charCuePhysicsTree.CreateItem(physRoot);
                catItem.SetText(0, $"{catName} ({items.Length})");
                catItem.SetMetadata(0, $"cat:{catName}");
                catItem.SetCustomColor(0, palette.AccentHover);
                catItem.SetCellMode(1, TreeItem.TreeCellMode.Range);
                catItem.SetEditable(1, true);
                catItem.SetText(1, "Unchanged,Enable,Disable");
                catItem.SetRange(1, catIdx);
                catItem.SetCustomColor(1, catIdx switch
                {
                    1 => new Color(0.55f, 0.92f, 0.68f),
                    2 => new Color(0.95f, 0.55f, 0.48f),
                    _ => palette.TextMuted
                });

                foreach (var chain in items)
                {
                    var chainIdx = enSet.Contains(chain.Name) ? 1 : (disSet.Contains(chain.Name) ? 2 : 0);
                    var childItem = _charCuePhysicsTree.CreateItem(catItem);
                    childItem.SetText(0, chain.Name);
                    childItem.SetMetadata(0, $"chain:{chain.Name}");
                    childItem.SetCellMode(1, TreeItem.TreeCellMode.Range);
                    childItem.SetEditable(1, true);
                    childItem.SetText(1, "Unchanged,Enable,Disable");
                    childItem.SetRange(1, chainIdx);
                    childItem.SetCustomColor(1, chainIdx switch
                    {
                        1 => new Color(0.55f, 0.92f, 0.68f),
                        2 => new Color(0.95f, 0.55f, 0.48f),
                        _ => palette.TextMuted
                    });
                }
            }
        }
        finally
        {
            _suppressEvents = prevSuppress;
        }
    }

    private void ApplyCharacterStateCueHeaderFromUi()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (existing is null)
            return;

        var label = string.IsNullOrWhiteSpace(_charCueLabelEdit.Text) ? existing.EffectiveLabel : _charCueLabelEdit.Text.Trim();
        var start = MathF.Round(MathF.Max(0f, (float)_charCueStartSpin.Value), 2);
        bool? physEnabled = _charCuePhysicsModeOption.Selected switch
        {
            1 => true,
            2 => false,
            _ => null
        };

        var updated = existing with
        {
            Label = label,
            StartTime = start,
            PhysicsEnabled = physEnabled
        };

        if (updated != existing)
            _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated));
    }

    private void OnCueMeshTreeItemEdited()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var edited = _charCueMeshTree.GetEdited();
        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (edited is null || existing is null)
            return;

        var partName = edited.GetMetadata(0).AsString();
        if (string.IsNullOrWhiteSpace(partName))
            return;

        var choice = (int)Math.Round(edited.GetRange(1));
        var showSet = new HashSet<string>(existing.ShowMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var hideSet = new HashSet<string>(existing.HideMeshParts ?? [], StringComparer.OrdinalIgnoreCase);

        showSet.Remove(partName);
        hideSet.Remove(partName);
        if (choice == 1)
            showSet.Add(partName);
        else if (choice == 2)
            hideSet.Add(partName);

        var updated = existing with
        {
            ShowMeshParts = showSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            HideMeshParts = hideSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray()
        };
        _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated), allowMerge: false);
    }

    private void ApplyPresetToCue(CharacterMeshPartPreset preset)
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (existing is null)
            return;

        var showSet = new HashSet<string>(existing.ShowMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var hideSet = new HashSet<string>(existing.HideMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var alreadyHiding = preset.HiddenPartNames.All(p => hideSet.Contains(p));

        foreach (var p in preset.HiddenPartNames)
        {
            showSet.Remove(p);
            hideSet.Remove(p);
            if (alreadyHiding)
                showSet.Add(p);
            else
                hideSet.Add(p);
        }

        var updated = existing with
        {
            ShowMeshParts = showSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            HideMeshParts = hideSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray()
        };
        _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated), allowMerge: false);
    }

    private void ClearCueMeshOverrides()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (existing is null || !existing.HasMeshOverrides)
            return;

        var updated = existing with { ShowMeshParts = [], HideMeshParts = [] };
        _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated), allowMerge: false);
    }

    private void OnCuePhysicsTreeItemEdited()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var edited = _charCuePhysicsTree.GetEdited();
        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (edited is null || existing is null)
            return;

        var meta = edited.GetMetadata(0).AsString();
        if (string.IsNullOrWhiteSpace(meta))
            return;

        var choice = (int)Math.Round(edited.GetRange(1));
        var enSet = new HashSet<string>(existing.EnablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);
        var disSet = new HashSet<string>(existing.DisablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);

        void SetChainChoice(string chainName)
        {
            enSet.Remove(chainName);
            disSet.Remove(chainName);
            if (choice == 1)
                enSet.Add(chainName);
            else if (choice == 2)
                disSet.Add(chainName);
        }

        if (meta.StartsWith("cat:", StringComparison.Ordinal))
        {
            var cat = meta["cat:".Length..];
            if (_cuePhysicsChainsByCategory.TryGetValue(cat, out var names))
            {
                foreach (var name in names)
                    SetChainChoice(name);
            }
        }
        else if (meta.StartsWith("chain:", StringComparison.Ordinal))
        {
            SetChainChoice(meta["chain:".Length..]);
        }
        else
        {
            return;
        }

        var updated = existing with
        {
            EnablePhysicsChains = enSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            DisablePhysicsChains = disSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray()
        };
        _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated), allowMerge: false);
    }

    private void ClearCuePhysicsOverrides()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (existing is null || !existing.HasPhysicsOverrides)
            return;

        var updated = existing with
        {
            PhysicsEnabled = null,
            EnablePhysicsChains = [],
            DisablePhysicsChains = []
        };
        _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated), allowMerge: false);
    }

    private void ApplyLayerFromUi()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string lid)
            return;

        var existing = _project.TryGetTimelineLayer(tid, lid);
        if (existing is null)
            return;

        var name = string.IsNullOrWhiteSpace(_layerNameEdit.Text) ? existing.Name : _layerNameEdit.Text.Trim();
        var updated = existing with
        {
            Name = name,
            StartOffsetSeconds = (float)_layerOffsetSpin.Value,
            LoopLayer = _layerLoopCheck.ButtonPressed,
            Muted = _layerMutedCheck.ButtonPressed
        };

        if (updated != existing)
            _history.Execute(new UpdateCharacterTimelineLayerCommand(_project, tid, updated));
    }

    private void MoveSelectedLayerBy(int delta)
    {
        if (_project is null || _selection.TrackId is not string tid || _selection.ItemId is not string lid)
            return;

        var track = _project.TryGetCharacterTrack(tid);
        if (track is null)
            return;

        var layers = track.EffectiveTimelines;
        var idx = -1;
        for (var i = 0; i < layers.Count; i++)
        {
            if (string.Equals(layers[i].LayerId, lid, StringComparison.Ordinal))
            {
                idx = i;
                break;
            }
        }

        if (idx < 0)
            return;

        var target = Math.Clamp(idx + delta, 0, layers.Count - 1);
        if (target != idx)
            _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, tid, idx, target), allowMerge: false);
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
            DepthOfFieldEnabled = _camDofCheck.ButtonPressed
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
        if (_selection.Kind == SequencerSelectionKind.EnvironmentDefault)
        {
            if (_project.EnvironmentTrack.DefaultPreset != chosenPreset)
                _history.Execute(new SetDefaultLookbookPresetCommand(_project, chosenPreset));
            return;
        }

        if (_selection.ItemId is not string cueId)
            return;

        var existing = _project.EnvironmentTrack.Cues.FirstOrDefault(
            c => string.Equals(c.CueId, cueId, StringComparison.Ordinal));
        if (existing is null)
            return;

        var updated = existing with
        {
            Preset = chosenPreset,
            StartTime = (float)_envStartSpin.Value,
            TransitionDurationSeconds = (float)_envTransitionSpin.Value,
            SunAzimuthDegreesOverride = _envAzimuthCheck.ButtonPressed ? (float)_envAzimuthSpin.Value : null,
            SunElevationDegreesOverride = _envElevationCheck.ButtonPressed ? (float)_envElevationSpin.Value : null,
            KeyLightEnergyOverride = _envEnergyCheck.ButtonPressed ? (float)_envEnergySpin.Value : null,
            ExposureOverride = _envExposureCheck.ButtonPressed ? (float)_envExposureSpin.Value : null
        };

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

    private void RefreshRagdollSpanInspector()
    {
        if (_project is null ||
            _selection.TrackId is not string tid ||
            _selection.ItemId is not string sid ||
            _project.TryGetCharacterTrack(tid) is not CharacterTrack track ||
            _project.TryGetCharacterRagdollSpan(tid, sid) is not CharacterRagdollSpan span)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_ragdoll", track.DisplayName, span.EffectiveLabel);
        _ragdollBox.Visible = true;

        var status = SecondaryMotionStatusProvider?.Invoke(tid);
        if (status is SecondaryMotionActorStatus actorStatus)
        {
            var rs = actorStatus.RagdollStatus;
            if (!span.Enabled)
            {
                _ragdollStatusLabel.Text = Loc.T("sequencer_inspector.ragdoll_disabled");
                _ragdollStatusLabel.Modulate = new Color(0.68f, 0.74f, 0.80f);
            }
            else if (rs.IsBaked)
            {
                _ragdollStatusLabel.Text =
                    $"Baked {rs.TotalBakedFrames}f · {rs.SimulatedBoneCount} bones · {rs.PropColliderCount} prop box(es) · {rs.SceneryTriangleCount} scenery tri(s)";
                _ragdollStatusLabel.Modulate = new Color(0.55f, 0.90f, 0.72f);
            }
            else
            {
                _ragdollStatusLabel.Text = Loc.T("sequencer_inspector.ragdoll_pending");
                _ragdollStatusLabel.Modulate = new Color(0.95f, 0.78f, 0.52f);
            }
        }
        else
        {
            _ragdollStatusLabel.Text = Loc.T("sequencer_inspector.ragdoll_ready");
            _ragdollStatusLabel.Modulate = new Color(0.95f, 0.78f, 0.52f);
        }

        _ragdollLabelEdit.Text = span.Label;
        _ragdollEnabledCheck.ButtonPressed = span.Enabled;
        _ragdollStartSpin.Value = span.StartTime;
        _ragdollDurationSpin.Value = span.DurationSeconds;
        _ragdollDurationSpin.Editable = !span.HoldUntilEnd;
        _ragdollHoldUntilEndCheck.ButtonPressed = span.HoldUntilEnd;
        _ragdollBlendOutSpin.Value = span.BlendOutSeconds;
        _ragdollBlendOutSpin.Editable = !span.HoldUntilEnd;

        _ragdollGravitySpin.Value = span.GravityScale;
        _ragdollDampingSpin.Value = span.Damping;
        _ragdollMuscleSpin.Value = span.MuscleStiffness;
        _ragdollFrictionSpin.Value = span.Friction;
        _ragdollBounceSpin.Value = span.Bounciness;
        _ragdollInheritVelSpin.Value = span.InheritVelocityScale;

        var targetIdx = Array.IndexOf(RagdollImpulseTargetOrder, span.ImpulseTarget);
        _ragdollImpulseTargetOption.Selected = targetIdx >= 0 ? targetIdx : 0;
        _ragdollImpulseXSpin.Value = span.ImpulseVelocity.X;
        _ragdollImpulseYSpin.Value = span.ImpulseVelocity.Y;
        _ragdollImpulseZSpin.Value = span.ImpulseVelocity.Z;

        _ragdollCollideFloorCheck.ButtonPressed = span.CollideWithFloor;
        _ragdollFloorHeightSpin.Value = span.FloorHeight;
        _ragdollFloorHeightSpin.Editable = span.CollideWithFloor;
        _ragdollCollidePropsCheck.ButtonPressed = span.CollideWithProps;
        _ragdollCollideSceneryCheck.ButtonPressed = span.CollideWithScenery;
        _ragdollSelfCollideCheck.ButtonPressed = span.SelfCollision;
        _ragdollFpsSpin.Value = span.SimulationFps;
        _ragdollSubStepsSpin.Value = span.SubSteps;
        _ragdollRebakeBtn.Disabled = !span.Enabled;
    }

    private void ApplyRagdollSpanFromUi()
    {
        if (_suppressEvents ||
            _project is null ||
            _selection.TrackId is not string tid ||
            _selection.ItemId is not string sid ||
            _project.TryGetCharacterRagdollSpan(tid, sid) is not CharacterRagdollSpan existing)
        {
            return;
        }

        var holdUntilEnd = _ragdollHoldUntilEndCheck.ButtonPressed;
        var collideFloor = _ragdollCollideFloorCheck.ButtonPressed;
        _ragdollDurationSpin.Editable = !holdUntilEnd;
        _ragdollBlendOutSpin.Editable = !holdUntilEnd;
        _ragdollFloorHeightSpin.Editable = collideFloor;

        var target = RagdollImpulseTargetOrder[Math.Clamp(_ragdollImpulseTargetOption.Selected, 0, RagdollImpulseTargetOrder.Length - 1)];
        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(_ragdollLabelEdit.Text) ? existing.Label : _ragdollLabelEdit.Text.Trim(),
            Enabled = _ragdollEnabledCheck.ButtonPressed,
            StartTime = (float)_ragdollStartSpin.Value,
            DurationSeconds = MathF.Max(0.1f, (float)_ragdollDurationSpin.Value),
            HoldUntilEnd = holdUntilEnd,
            BlendOutSeconds = (float)_ragdollBlendOutSpin.Value,
            GravityScale = (float)_ragdollGravitySpin.Value,
            Damping = (float)_ragdollDampingSpin.Value,
            MuscleStiffness = (float)_ragdollMuscleSpin.Value,
            Friction = (float)_ragdollFrictionSpin.Value,
            Bounciness = (float)_ragdollBounceSpin.Value,
            InheritVelocityScale = (float)_ragdollInheritVelSpin.Value,
            ImpulseTarget = target,
            ImpulseVelocity = new SceneVec3(
                (float)_ragdollImpulseXSpin.Value,
                (float)_ragdollImpulseYSpin.Value,
                (float)_ragdollImpulseZSpin.Value),
            CollideWithFloor = collideFloor,
            FloorHeight = (float)_ragdollFloorHeightSpin.Value,
            CollideWithProps = _ragdollCollidePropsCheck.ButtonPressed,
            CollideWithScenery = _ragdollCollideSceneryCheck.ButtonPressed,
            SelfCollision = _ragdollSelfCollideCheck.ButtonPressed,
            SimulationFps = (int)Math.Clamp(Math.Round(_ragdollFpsSpin.Value), 24, 120),
            SubSteps = (int)Math.Clamp(Math.Round(_ragdollSubStepsSpin.Value), 1, 12)
        };

        if (updated != existing)
            _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, tid, updated));
    }

    private void ApplyRagdollImpulsePreset(SceneVec3 velocity, RagdollImpulseTarget target, float muscle)
    {
        if (_project is null ||
            _selection.TrackId is not string tid ||
            _selection.ItemId is not string sid ||
            _project.TryGetCharacterRagdollSpan(tid, sid) is not CharacterRagdollSpan existing)
        {
            return;
        }

        var updated = existing with
        {
            ImpulseVelocity = velocity,
            ImpulseTarget = target,
            MuscleStiffness = muscle
        };

        if (updated != existing)
            _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, tid, updated), allowMerge: false);
    }

    private (HBoxContainer Row, Label Label) CreateTransformCueHintRow()
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        var label = new Label
        {
            Text = Loc.T("sequencer_inspector.keying_transform_cue"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
        };
        var jumpZeroBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.go_to_start"),
            TooltipText = Loc.T("sequencer_inspector.go_to_start_tooltip")
        };
        jumpZeroBtn.Pressed += () => JumpToTimeRequested?.Invoke(0f);
        row.AddChild(label);
        row.AddChild(jumpZeroBtn);
        return (row, label);
    }

    private static void UpdateTransformCueHintRow(HBoxContainer row, Label label, float playheadTime)
    {
        var cueTime = TransformCueEvaluator.NormalizeCueTime(playheadTime);
        var isCueMode = cueTime > 0f;
        row.Visible = isCueMode;
        if (isCueMode)
            label.Text = Loc.Format("sequencer_inspector.keying_transform_cue_at", $"{cueTime:0.00}");
    }

    private void ApplyCharacterTransformChannel(bool editPos, bool editRot, bool editScale)
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid)
            return;

        var cueTime = TransformCueEvaluator.NormalizeCueTime(_getPlayheadTime());
        if (cueTime <= 0f)
        {
            ApplyCharacterFromUi();
            return;
        }

        _history.Execute(new UpsertTransformCueCommand(
            _project,
            SceneTransformCueTargetKind.Character,
            tid,
            cueTime,
            position: editPos ? new SceneVec3((float)_charPosXSpin.Value, (float)_charPosYSpin.Value, (float)_charPosZSpin.Value) : null,
            yawDegrees: editRot ? (float)_charYawSpin.Value : null,
            scale: editScale ? (float)_charScaleSpin.Value : null,
            pitchDegrees: editRot ? (float)_charPitchSpin.Value : null,
            rollDegrees: editRot ? (float)_charRollSpin.Value : null));
    }

    private void ApplyPropTransformChannel(bool editPos, bool editRot, bool editScale)
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string pid)
            return;

        var cueTime = TransformCueEvaluator.NormalizeCueTime(_getPlayheadTime());
        if (cueTime <= 0f)
        {
            ApplyPropFromUi();
            return;
        }

        _history.Execute(new UpsertTransformCueCommand(
            _project,
            SceneTransformCueTargetKind.Prop,
            pid,
            cueTime,
            position: editPos ? new SceneVec3((float)_propPosXSpin.Value, (float)_propPosYSpin.Value, (float)_propPosZSpin.Value) : null,
            yawDegrees: editRot ? (float)_propYawSpin.Value : null,
            scale: editScale ? (float)_propScaleSpin.Value : null,
            pitchDegrees: editRot ? (float)_propPitchSpin.Value : null,
            rollDegrees: editRot ? (float)_propRollSpin.Value : null));
    }

    private void ApplySceneryTransformChannel(bool editPos, bool editRot, bool editScale)
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string scId)
            return;

        var cueTime = TransformCueEvaluator.NormalizeCueTime(_getPlayheadTime());
        if (cueTime <= 0f)
        {
            ApplySceneryFromUi();
            return;
        }

        _history.Execute(new UpsertTransformCueCommand(
            _project,
            SceneTransformCueTargetKind.Scenery,
            scId,
            cueTime,
            position: editPos ? new SceneVec3((float)_sceneryPosXSpin.Value, (float)_sceneryPosYSpin.Value, (float)_sceneryPosZSpin.Value) : null,
            yawDegrees: editRot ? (float)_sceneryYawSpin.Value : null,
            scale: editScale ? (float)_sceneryScaleSpin.Value : null,
            pitchDegrees: editRot ? (float)_sceneryPitchSpin.Value : null,
            rollDegrees: editRot ? (float)_sceneryRollSpin.Value : null));
    }

    private void RefreshTransformCueInspector()
    {
        if (_project is null ||
            _selection.TrackId is not string ownerId ||
            _selection.ItemId is not string cueId ||
            _project.TryGetTransformCue(_selection.TargetKind, ownerId, cueId) is not SceneTransformCue cue)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var ownerName = _selection.TargetKind switch
        {
            SceneTransformCueTargetKind.Character => _project.TryGetCharacterTrack(ownerId)?.DisplayName ?? ownerId,
            SceneTransformCueTargetKind.Prop => _project.TryGetProp(ownerId)?.DisplayName ?? ownerId,
            SceneTransformCueTargetKind.Scenery => _project.TryGetScenery(ownerId)?.DisplayName ?? ownerId,
            _ => ownerId
        };

        var fallbackTransform = ResolveBaseTransformForOwner(_selection.TargetKind, ownerId);

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_transform_cue", cue.EffectiveLabel);
        _transformCueBox.Visible = true;
        _transformCueOwnerLabel.Text = Loc.Format("sequencer_inspector.transform_cue_owner", _selection.TargetKind, ownerName, cue.TypeBadge);

        _transformCueLabelEdit.Text = cue.Label ?? string.Empty;
        _transformCueTimeSpin.Value = cue.StartTime;

        _transformCueMoveCheck.ButtonPressed = cue.HasMove;
        var pos = cue.Position ?? fallbackTransform.Position;
        _transformCuePosXSpin.Value = pos.X;
        _transformCuePosYSpin.Value = pos.Y;
        _transformCuePosZSpin.Value = pos.Z;

        _transformCueRotateCheck.ButtonPressed = cue.HasRotate;
        _transformCuePitchSpin.Value = cue.PitchDegrees ?? fallbackTransform.PitchDegrees;
        _transformCueYawSpin.Value = cue.YawDegrees ?? fallbackTransform.YawDegrees;
        _transformCueRollSpin.Value = cue.RollDegrees ?? fallbackTransform.RollDegrees;

        _transformCueScaleCheck.ButtonPressed = cue.HasScale;
        _transformCueScaleSpin.Value = cue.Scale ?? fallbackTransform.Scale;

        SetTransformCueChannelEditability();
    }

    private SceneTransform ResolveBaseTransformForOwner(SceneTransformCueTargetKind targetKind, string ownerId)
    {
        if (_project is null)
            return SceneTransform.Identity;

        var sample = EvaluationSampleProvider?.Invoke();
        return targetKind switch
        {
            SceneTransformCueTargetKind.Character => sample is not null && sample.CharactersByTrackId.TryGetValue(ownerId, out var c)
                ? c.WorldTransform
                : (_project.TryGetCharacterTrack(ownerId)?.InitialTransform ?? SceneTransform.Identity),
            SceneTransformCueTargetKind.Prop => sample is not null && sample.PropTransformsById.TryGetValue(ownerId, out var p)
                ? p
                : (_project.TryGetProp(ownerId)?.Transform ?? SceneTransform.Identity),
            SceneTransformCueTargetKind.Scenery => sample is not null && sample.SceneryTransformsById.TryGetValue(ownerId, out var s)
                ? s
                : (_project.TryGetScenery(ownerId)?.Transform ?? SceneTransform.Identity),
            _ => SceneTransform.Identity
        };
    }

    private void SetTransformCueChannelEditability()
    {
        var moveOn = _transformCueMoveCheck.ButtonPressed;
        _transformCuePosXSpin.Editable = moveOn;
        _transformCuePosYSpin.Editable = moveOn;
        _transformCuePosZSpin.Editable = moveOn;
        var rotOn = _transformCueRotateCheck.ButtonPressed;
        _transformCuePitchSpin.Editable = rotOn;
        _transformCueYawSpin.Editable = rotOn;
        _transformCueRollSpin.Editable = rotOn;
        _transformCueScaleSpin.Editable = _transformCueScaleCheck.ButtonPressed;
    }

    private void ApplyTransformCueFromUi()
    {
        if (_suppressEvents || _project is null ||
            _selection.TrackId is not string ownerId ||
            _selection.ItemId is not string cueId ||
            _project.TryGetTransformCue(_selection.TargetKind, ownerId, cueId) is not SceneTransformCue existing)
        {
            return;
        }

        var trimmedLabel = (_transformCueLabelEdit.Text ?? string.Empty).Trim();
        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(trimmedLabel) ? null : trimmedLabel,
            StartTime = MathF.Round(MathF.Max(0f, (float)_transformCueTimeSpin.Value), 2),
            Position = _transformCueMoveCheck.ButtonPressed
                ? new SceneVec3((float)_transformCuePosXSpin.Value, (float)_transformCuePosYSpin.Value, (float)_transformCuePosZSpin.Value)
                : null,
            PitchDegrees = _transformCueRotateCheck.ButtonPressed
                ? (float)_transformCuePitchSpin.Value
                : null,
            YawDegrees = _transformCueRotateCheck.ButtonPressed
                ? (float)_transformCueYawSpin.Value
                : null,
            RollDegrees = _transformCueRotateCheck.ButtonPressed
                ? (float)_transformCueRollSpin.Value
                : null,
            Scale = _transformCueScaleCheck.ButtonPressed
                ? (float)_transformCueScaleSpin.Value
                : null
        };

        if (updated != existing)
            _history.Execute(new UpdateTransformCueCommand(_project, _selection.TargetKind, ownerId, updated));
    }

    private static HBoxContainer MakeRow(string labelText, Control editor)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(new Label
        {
            Text = labelText,
            CustomMinimumSize = new Vector2(88, 0)
        });
        editor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(editor);
        return row;
    }
}
