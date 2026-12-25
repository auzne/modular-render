using System;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="SceneTransformCue"/>.
/// </summary>
public sealed partial class TransformCueInspectorSection : SequencerInspectorSectionBase
{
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

    public TransformCueInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _transformCueOwnerLabel = new Label
        {
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel,
            ClipText = true
        };
        AddChild(_transformCueOwnerLabel);

        _transformCueLabelEdit = new LineEdit { PlaceholderText = Loc.T("sequencer_inspector.transform_cue_placeholder") };
        _transformCueLabelEdit.TextSubmitted += _ => ApplyTransformCueFromUi();
        _transformCueLabelEdit.FocusExited += ApplyTransformCueFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _transformCueLabelEdit));

        _transformCueTimeSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Format = "%s s", AllowGreater = true };
        _transformCueTimeSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_time"), _transformCueTimeSpin));

        AddChild(new HSeparator());

        _transformCueMoveCheck = new CheckBox { Text = Loc.T("sequencer_inspector.transform_cue_move") };
        _transformCueMoveCheck.Toggled += _ =>
        {
            SetTransformCueChannelEditability();
            ApplyTransformCueFromUi();
        };
        AddChild(_transformCueMoveCheck);

        _transformCuePosXSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _transformCuePosXSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _transformCuePosXSpin));

        _transformCuePosYSpin = new SpinBox { MinValue = -50.0, MaxValue = 50.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _transformCuePosYSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _transformCuePosYSpin));

        _transformCuePosZSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _transformCuePosZSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _transformCuePosZSpin));

        AddChild(new HSeparator());

        _transformCueRotateCheck = new CheckBox { Text = Loc.T("sequencer_inspector.transform_cue_rotate") };
        _transformCueRotateCheck.Toggled += _ =>
        {
            SetTransformCueChannelEditability();
            ApplyTransformCueFromUi();
        };
        AddChild(_transformCueRotateCheck);

        _transformCuePitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _transformCuePitchSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _transformCuePitchSpin));

        _transformCueYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _transformCueYawSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _transformCueYawSpin));

        _transformCueRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _transformCueRollSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _transformCueRollSpin));

        AddChild(new HSeparator());

        _transformCueScaleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.field_scale") };
        _transformCueScaleCheck.Toggled += _ =>
        {
            SetTransformCueChannelEditability();
            ApplyTransformCueFromUi();
        };
        AddChild(_transformCueScaleCheck);

        _transformCueScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Format = "%s x", AllowGreater = true };
        _transformCueScaleSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_scale"), _transformCueScaleSpin));

        AddChild(new HSeparator());

        _transformCueJumpBtn = new Button { Text = Loc.T("sequencer_inspector.transform_cue_jump") };
        _transformCueJumpBtn.Pressed += () =>
        {
            if (Project is not null && Selection.TrackId is string ownerId && Selection.ItemId is string cueId &&
                Project.TryGetTransformCue(Selection.TargetKind, ownerId, cueId) is SceneTransformCue cue)
            {
                Context.RequestJumpToTime(cue.StartTime);
            }
        };
        AddChild(_transformCueJumpBtn);

        _removeTransformCueBtn = new Button { Text = Loc.T("sequencer_inspector.delete_transform_cue") };
        _removeTransformCueBtn.Pressed += () =>
        {
            if (Project is not null && Selection.TrackId is string ownerId && Selection.ItemId is string cueId)
            {
                History.Execute(new RemoveTransformCueCommand(Project, Selection.TargetKind, ownerId, cueId), allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_removeTransformCueBtn);
    }

    public override void Refresh()
    {
        if (Project is null ||
            Selection.TrackId is not string ownerId ||
            Selection.ItemId is not string cueId ||
            Project.TryGetTransformCue(Selection.TargetKind, ownerId, cueId) is not SceneTransformCue cue)
        {
            Context.ShowEmpty();
            return;
        }

        var ownerName = Selection.TargetKind switch
        {
            SceneTransformCueTargetKind.Character => Project.TryGetCharacterTrack(ownerId)?.DisplayName ?? ownerId,
            SceneTransformCueTargetKind.Prop => Project.TryGetProp(ownerId)?.DisplayName ?? ownerId,
            SceneTransformCueTargetKind.Scenery => Project.TryGetScenery(ownerId)?.DisplayName ?? ownerId,
            _ => ownerId
        };

        var fallbackTransform = ResolveBaseTransformForOwner(Selection.TargetKind, ownerId);

        Context.SetHeader(Loc.Format("sequencer_inspector.header_transform_cue", cue.EffectiveLabel));
        Visible = true;
        _transformCueOwnerLabel.Text = Loc.Format("sequencer_inspector.transform_cue_owner", Selection.TargetKind, ownerName, cue.TypeBadge);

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
        if (Project is null)
            return SceneTransform.Identity;

        var sample = Context.EvaluationSampleProvider?.Invoke();
        return targetKind switch
        {
            SceneTransformCueTargetKind.Character => sample is not null && sample.CharactersByTrackId.TryGetValue(ownerId, out var c)
                ? c.WorldTransform
                : (Project.TryGetCharacterTrack(ownerId)?.InitialTransform ?? SceneTransform.Identity),
            SceneTransformCueTargetKind.Prop => sample is not null && sample.PropTransformsById.TryGetValue(ownerId, out var p)
                ? p
                : (Project.TryGetProp(ownerId)?.Transform ?? SceneTransform.Identity),
            SceneTransformCueTargetKind.Scenery => sample is not null && sample.SceneryTransformsById.TryGetValue(ownerId, out var s)
                ? s
                : (Project.TryGetScenery(ownerId)?.Transform ?? SceneTransform.Identity),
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
        if (SuppressEvents || Project is null ||
            Selection.TrackId is not string ownerId ||
            Selection.ItemId is not string cueId ||
            Project.TryGetTransformCue(Selection.TargetKind, ownerId, cueId) is not SceneTransformCue existing)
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
            History.Execute(new UpdateTransformCueCommand(Project, Selection.TargetKind, ownerId, updated));
    }
}
