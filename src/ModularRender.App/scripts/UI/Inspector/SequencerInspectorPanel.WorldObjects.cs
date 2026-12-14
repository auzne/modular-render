using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Interactions;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class SequencerInspectorPanel
{
    // Scene Prop section
    private VBoxContainer _propBox = null!;
    private LineEdit _propNameEdit = null!;
    private HBoxContainer _propTransformCueHintRow = null!;
    private Label _propTransformCueHintLabel = null!;
    private SpinBox _propPosXSpin = null!;
    private SpinBox _propPosYSpin = null!;
    private SpinBox _propPosZSpin = null!;
    private SpinBox _propPitchSpin = null!;
    private SpinBox _propYawSpin = null!;
    private SpinBox _propRollSpin = null!;
    private SpinBox _propScaleSpin = null!;
    private Control _propSeatHeightRow = null!;
    private SpinBox _propSeatHeightSpin = null!;
    private CheckBox _propVisibleCheck = null!;
    private Button _propAddTransformCueBtn = null!;
    private CustomShaderInspectorSection _propCustomShaders = null!;
    private Button _removePropBtn = null!;

    // Scene Scenery section
    private VBoxContainer _sceneryBox = null!;
    private LineEdit _sceneryNameEdit = null!;
    private Label _sceneryPathLabel = null!;
    private HBoxContainer _sceneryTransformCueHintRow = null!;
    private Label _sceneryTransformCueHintLabel = null!;
    private SpinBox _sceneryPosXSpin = null!;
    private SpinBox _sceneryPosYSpin = null!;
    private SpinBox _sceneryPosZSpin = null!;
    private SpinBox _sceneryPitchSpin = null!;
    private SpinBox _sceneryYawSpin = null!;
    private SpinBox _sceneryRollSpin = null!;
    private SpinBox _sceneryScaleSpin = null!;
    private CheckBox _sceneryVisibleCheck = null!;
    private CheckBox _sceneryHideFloorCheck = null!;
    private Button _sceneryAddTransformCueBtn = null!;
    private CustomShaderInspectorSection _sceneryCustomShaders = null!;
    private Button _removeSceneryBtn = null!;

    // Instantaneous Transform Cue section (Characters, Props, Sceneries)
    private VBoxContainer _transformCueBox = null!;
    private Label _transformCueOwnerLabel = null!;
    private LineEdit _transformCueLabelEdit = null!;
    private SpinBox _transformCueTimeSpin = null!;
    private CheckBox _transformCueMoveCheck = null!;
    private SpinBox _transformCuePosXSpin = null!;
    private SpinBox _transformCuePosYSpin = null!;
    private SpinBox _transformCuePosZSpin = null!;
    private CheckBox _transformCueRotateCheck = null!;
    private SpinBox _transformCuePitchSpin = null!;
    private SpinBox _transformCueYawSpin = null!;
    private SpinBox _transformCueRollSpin = null!;
    private CheckBox _transformCueScaleCheck = null!;
    private SpinBox _transformCueScaleSpin = null!;
    private Button _transformCueJumpBtn = null!;
    private Button _removeTransformCueBtn = null!;

    // Multi-Character Sync Group section
    private VBoxContainer _syncBox = null!;
    private LineEdit _syncLabelEdit = null!;
    private OptionButton _syncLeaderOption = null!;
    private OptionButton _syncFollowerOption = null!;
    private SpinBox _syncStartSpin = null!;
    private SpinBox _syncDurationSpin = null!;
    private SpinBox _syncBlendSpin = null!;
    private SpinBox _syncOffsetXSpin = null!;
    private SpinBox _syncOffsetZSpin = null!;
    private SpinBox _syncYawSpin = null!;
    private CheckBox _syncHandIkCheck = null!;
    private SpinBox _syncHeightRatioSpin = null!;
    private Button _removeSyncBtn = null!;
    private readonly List<string> _syncCharTrackIds = [];


    private void BuildPropSection(VBoxContainer root)
    {
        // --- Scene Prop UI ---
        _propBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_propBox);

        _propNameEdit = new LineEdit();
        _propNameEdit.TextSubmitted += _ => ApplyPropFromUi();
        _propNameEdit.FocusExited += ApplyPropFromUi;
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.prop_name"), _propNameEdit));

        (_propTransformCueHintRow, _propTransformCueHintLabel) = CreateTransformCueHintRow();
        _propBox.AddChild(_propTransformCueHintRow);

        _propPosXSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _propPosXSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _propPosXSpin));

        _propPosYSpin = new SpinBox { MinValue = -10.0, MaxValue = 10.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _propPosYSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _propPosYSpin));

        _propPosZSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _propPosZSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _propPosZSpin));

        _propPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _propPitchSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _propPitchSpin));

        _propYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _propYawSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _propYawSpin));

        _propRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _propRollSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _propRollSpin));

        _propScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Format = "%s x", AllowGreater = true };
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

        _propSeatHeightSpin = new SpinBox { MinValue = 0.22, MaxValue = 1.15, Step = 0.02, Value = 0.46, Format = "%s m" };
        _propSeatHeightSpin.ValueChanged += _ => ApplyPropFromUi();
        _propSeatHeightRow = MakeRow(Loc.T("sequencer_inspector.prop_seat_height"), _propSeatHeightSpin);
        _propBox.AddChild(_propSeatHeightRow);

        _propVisibleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.prop_visible"), ButtonPressed = true };
        _propVisibleCheck.Toggled += _ => ApplyPropFromUi();
        _propBox.AddChild(_propVisibleCheck);

        _propBox.AddChild(new HSeparator());
        _propCustomShaders = new CustomShaderInspectorSection(_history, CustomShaderTargetKind.Prop);
        _propCustomShaders.ReloadShaderFilesRequested += () => ReloadCustomShadersRequested?.Invoke();
        _propCustomShaders.ShaderStatusProvider = id => CustomShaderStatusProvider?.Invoke(id);
        _propBox.AddChild(_propCustomShaders);
        _propBox.AddChild(new HSeparator());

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

    }

    private void BuildScenerySection(VBoxContainer root)
    {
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

        _sceneryPosXSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _sceneryPosXSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _sceneryPosXSpin));

        _sceneryPosYSpin = new SpinBox { MinValue = -50.0, MaxValue = 50.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _sceneryPosYSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _sceneryPosYSpin));

        _sceneryPosZSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _sceneryPosZSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _sceneryPosZSpin));

        _sceneryPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _sceneryPitchSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _sceneryPitchSpin));

        _sceneryYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _sceneryYawSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _sceneryYawSpin));

        _sceneryRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _sceneryRollSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _sceneryRollSpin));

        _sceneryScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Format = "%s x", AllowGreater = true };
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

        _sceneryBox.AddChild(new HSeparator());
        _sceneryCustomShaders = new CustomShaderInspectorSection(_history, CustomShaderTargetKind.Scenery);
        _sceneryCustomShaders.ReloadShaderFilesRequested += () => ReloadCustomShadersRequested?.Invoke();
        _sceneryCustomShaders.ShaderStatusProvider = id => CustomShaderStatusProvider?.Invoke(id);
        _sceneryBox.AddChild(_sceneryCustomShaders);
        _sceneryBox.AddChild(new HSeparator());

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

    }

    private void BuildSyncSection(VBoxContainer root)
    {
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

        _syncStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _syncStartSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_start"), _syncStartSpin));

        _syncDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _syncDurationSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_duration"), _syncDurationSpin));

        _syncBlendSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Format = "%s s" };
        _syncBlendSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_blend"), _syncBlendSpin));

        _syncOffsetXSpin = new SpinBox { MinValue = -3.0, MaxValue = 3.0, Step = 0.04, Format = "%s m" };
        _syncOffsetXSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_offset_x"), _syncOffsetXSpin));

        _syncOffsetZSpin = new SpinBox { MinValue = -3.0, MaxValue = 3.0, Step = 0.04, Format = "%s m" };
        _syncOffsetZSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_offset_z"), _syncOffsetZSpin));

        _syncYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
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

    }

    private void BuildTransformCueSection(VBoxContainer root)
    {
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

        _transformCueTimeSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Format = "%s s", AllowGreater = true };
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

        _transformCuePosXSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _transformCuePosXSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _transformCuePosXSpin));

        _transformCuePosYSpin = new SpinBox { MinValue = -50.0, MaxValue = 50.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _transformCuePosYSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _transformCuePosYSpin));

        _transformCuePosZSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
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

        _transformCuePitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _transformCuePitchSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _transformCuePitchSpin));

        _transformCueYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _transformCueYawSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _transformCueYawSpin));

        _transformCueRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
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

        _transformCueScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Format = "%s x", AllowGreater = true };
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

        _propCustomShaders.Bind(_project, prop.PropId);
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
        _sceneryCustomShaders.Bind(_project, scenery.SceneryId);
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
}
