using Godot;
using ModularRender.Core.Interactions;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="SceneScenery"/>.
/// </summary>
public sealed partial class SceneSceneryInspectorSection : SequencerInspectorSectionBase
{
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
    private readonly CustomShaderInspectorSection _sceneryCustomShaders;
    private readonly Button _removeSceneryBtn;

    public SceneSceneryInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _sceneryNameEdit = new LineEdit();
        _sceneryNameEdit.TextSubmitted += _ => ApplySceneryFromUi();
        _sceneryNameEdit.FocusExited += ApplySceneryFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_name"), _sceneryNameEdit));

        _sceneryPathLabel = new Label
        {
            ClipText = true,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_file"), _sceneryPathLabel));

        (_sceneryTransformCueHintRow, _sceneryTransformCueHintLabel) = CreateTransformCueHintRow();
        AddChild(_sceneryTransformCueHintRow);

        _sceneryPosXSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _sceneryPosXSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _sceneryPosXSpin));

        _sceneryPosYSpin = new SpinBox { MinValue = -50.0, MaxValue = 50.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _sceneryPosYSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _sceneryPosYSpin));

        _sceneryPosZSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _sceneryPosZSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _sceneryPosZSpin));

        _sceneryPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _sceneryPitchSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _sceneryPitchSpin));

        _sceneryYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _sceneryYawSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _sceneryYawSpin));

        _sceneryRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _sceneryRollSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _sceneryRollSpin));

        _sceneryScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Format = "%s x", AllowGreater = true };
        _sceneryScaleSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: false, editScale: true);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_scale"), _sceneryScaleSpin));

        _sceneryAddTransformCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.key_transform_cue"),
            TooltipText = Loc.T("sequencer_inspector.key_transform_cue_scenery_tooltip")
        };
        _sceneryAddTransformCueBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string scId)
                Context.RequestAddTransformCue(SceneTransformCueTargetKind.Scenery, scId);
        };
        AddChild(_sceneryAddTransformCueBtn);

        _sceneryVisibleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.char_visible"), ButtonPressed = true };
        _sceneryVisibleCheck.Toggled += _ => ApplySceneryFromUi();
        AddChild(_sceneryVisibleCheck);

        _sceneryHideFloorCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.scenery_hide_floor"),
            TooltipText = Loc.T("sequencer_inspector.scenery_hide_floor_tooltip"),
            ButtonPressed = true
        };
        _sceneryHideFloorCheck.Toggled += _ => ApplySceneryFromUi();
        AddChild(_sceneryHideFloorCheck);

        AddChild(new HSeparator());
        _sceneryCustomShaders = new CustomShaderInspectorSection(History, CustomShaderTargetKind.Scenery);
        _sceneryCustomShaders.ReloadShaderFilesRequested += () => Context.RequestReloadCustomShaders();
        _sceneryCustomShaders.ShaderStatusProvider = id => Context.CustomShaderStatusProvider?.Invoke(id);
        AddChild(_sceneryCustomShaders);
        AddChild(new HSeparator());

        _removeSceneryBtn = new Button { Text = Loc.T("sequencer_inspector.remove_scenery") };
        _removeSceneryBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string sceneryId)
            {
                History.Execute(new RemoveSceneSceneryCommand(Project, sceneryId), allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_removeSceneryBtn);
    }

    public override void Refresh()
    {
        if (Project is null || Selection.ItemId is not string sceneryId ||
            Project.TryGetScenery(sceneryId) is not SceneScenery scenery)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.header_scenery", scenery.DisplayName));
        Visible = true;

        var playhead = Context.GetPlayheadTime();
        var liveTransform = Context.EvaluationSampleProvider?.Invoke() is TimelineEvaluationSample sample &&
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
        _sceneryCustomShaders.Bind(Project, scenery.SceneryId);
    }

    private void ApplySceneryFromUi()
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string sceneryId)
            return;

        var existing = Project.TryGetScenery(sceneryId);
        if (existing is null)
            return;

        var updated = existing with
        {
            DisplayName = string.IsNullOrWhiteSpace(_sceneryNameEdit.Text) ? existing.DisplayName : _sceneryNameEdit.Text.Trim(),
            Transform = TransformCueEvaluator.NormalizeCueTime(Context.GetPlayheadTime()) <= 0f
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
            History.Execute(new UpdateSceneSceneryCommand(Project, updated));
    }

    private void ApplySceneryTransformChannel(bool editPos, bool editRot, bool editScale)
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string scId)
            return;

        var cueTime = TransformCueEvaluator.NormalizeCueTime(Context.GetPlayheadTime());
        if (cueTime <= 0f)
        {
            ApplySceneryFromUi();
            return;
        }

        History.Execute(new UpsertTransformCueCommand(
            Project,
            SceneTransformCueTargetKind.Scenery,
            scId,
            cueTime,
            position: editPos ? new SceneVec3((float)_sceneryPosXSpin.Value, (float)_sceneryPosYSpin.Value, (float)_sceneryPosZSpin.Value) : null,
            yawDegrees: editRot ? (float)_sceneryYawSpin.Value : null,
            scale: editScale ? (float)_sceneryScaleSpin.Value : null,
            pitchDegrees: editRot ? (float)_sceneryPitchSpin.Value : null,
            rollDegrees: editRot ? (float)_sceneryRollSpin.Value : null));
    }
}
