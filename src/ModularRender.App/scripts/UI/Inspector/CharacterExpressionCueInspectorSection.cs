using System;
using System.Collections.Generic;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="CharacterExpressionCue"/>.
/// </summary>
public sealed partial class CharacterExpressionCueInspectorSection : SequencerInspectorSectionBase
{
    private readonly LineEdit _exprCueLabelEdit;
    private readonly SpinBox _exprCueStartSpin;
    private readonly SpinBox _exprCueTransSpin;
    private readonly CheckBox _exprCueUseExprCheck;
    private readonly VBoxContainer _exprCueExprDetailsBox;
    private readonly OptionButton _exprCuePresetOption;
    private readonly SpinBox _exprCueIntensitySpin;
    private readonly OptionButton _exprCueBlinkModeOption;
    private readonly CheckBox _exprCueUseLookAtCheck;
    private readonly VBoxContainer _exprCueLookAtDetailsBox;
    private readonly OptionButton _exprCueLookAtModeOption;
    private readonly Control _exprCueLookAtTargetRow;
    private readonly OptionButton _exprCueLookAtTargetOption;
    private readonly List<string?> _exprCueLookAtTargetIds = [];
    private readonly Control _exprCueLookAtPointRow;
    private readonly SpinBox _exprCueLookAtXSpin;
    private readonly SpinBox _exprCueLookAtYSpin;
    private readonly SpinBox _exprCueLookAtZSpin;
    private readonly CheckBox _exprCueHeadFollowOverrideCheck;
    private readonly SpinBox _exprCueHeadFollowSpin;
    private readonly Button _removeExprCueBtn;

    public CharacterExpressionCueInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        AddThemeConstantOverride("separation", 6);

        _exprCueLabelEdit = new LineEdit { PlaceholderText = Loc.T("sequencer_inspector.expr_cue_label_placeholder") };
        _exprCueLabelEdit.TextSubmitted += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueLabelEdit.FocusExited += ApplyCharacterExpressionCueFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_cue_label"), _exprCueLabelEdit));

        _exprCueStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.02, Format = "%s s" };
        _exprCueStartSpin.ValueChanged += _ => ApplyCharacterExpressionCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_start_time"), _exprCueStartSpin));

        _exprCueTransSpin = new SpinBox { MinValue = 0.0, MaxValue = 5.0, Step = 0.05, Value = 0.25, Format = "%s s" };
        _exprCueTransSpin.ValueChanged += _ => ApplyCharacterExpressionCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_blend_dur"), _exprCueTransSpin));

        AddChild(new HSeparator());

        _exprCueUseExprCheck = new CheckBox { Text = Loc.T("sequencer_inspector.expr_cue_override_expr") };
        _exprCueUseExprCheck.Toggled += _ => ApplyCharacterExpressionCueFromUi();
        AddChild(_exprCueUseExprCheck);

        _exprCueExprDetailsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _exprCueExprDetailsBox.AddThemeConstantOverride("separation", 4);
        AddChild(_exprCueExprDetailsBox);

        _exprCuePresetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        CharacterExpressionSettingsSubsection.PopulateExpressionPresets(_exprCuePresetOption);
        _exprCuePresetOption.ItemSelected += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueExprDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_preset"), _exprCuePresetOption));

        _exprCueIntensitySpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 1.0 };
        _exprCueIntensitySpin.ValueChanged += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueExprDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_intensity"), _exprCueIntensitySpin));

        AddChild(new HSeparator());

        _exprCueBlinkModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _exprCueBlinkModeOption.AddItem(Loc.T("sequencer_inspector.expr_blink_keep"), 0);
        _exprCueBlinkModeOption.AddItem(Loc.T("sequencer_inspector.expr_blink_force_closed"), 1);
        _exprCueBlinkModeOption.AddItem(Loc.T("sequencer_inspector.expr_blink_force_open"), 2);
        _exprCueBlinkModeOption.AddItem(Loc.T("sequencer_inspector.expr_blink_pause_auto"), 3);
        _exprCueBlinkModeOption.AddItem(Loc.T("sequencer_inspector.expr_blink_resume_auto"), 4);
        _exprCueBlinkModeOption.ItemSelected += _ => ApplyCharacterExpressionCueFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.expr_blink_mode"), _exprCueBlinkModeOption));

        AddChild(new HSeparator());

        _exprCueUseLookAtCheck = new CheckBox { Text = Loc.T("sequencer_inspector.expr_cue_override_look") };
        _exprCueUseLookAtCheck.Toggled += _ => ApplyCharacterExpressionCueFromUi();
        AddChild(_exprCueUseLookAtCheck);

        _exprCueLookAtDetailsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _exprCueLookAtDetailsBox.AddThemeConstantOverride("separation", 4);
        AddChild(_exprCueLookAtDetailsBox);

        _exprCueLookAtModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        CharacterExpressionSettingsSubsection.PopulateLookAtModes(_exprCueLookAtModeOption);
        _exprCueLookAtModeOption.ItemSelected += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueLookAtDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_look_at"), _exprCueLookAtModeOption));

        _exprCueLookAtTargetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _exprCueLookAtTargetOption.ItemSelected += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueLookAtTargetRow = MakeRow(Loc.T("sequencer_inspector.expr_look_target"), _exprCueLookAtTargetOption);
        _exprCueLookAtDetailsBox.AddChild(_exprCueLookAtTargetRow);

        var cuePointBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _exprCueLookAtXSpin = new SpinBox { MinValue = -50, MaxValue = 50, Step = 0.1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _exprCueLookAtYSpin = new SpinBox { MinValue = -20, MaxValue = 50, Step = 0.1, Value = 1.5, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _exprCueLookAtZSpin = new SpinBox { MinValue = -50, MaxValue = 50, Step = 0.1, Value = 2.0, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _exprCueLookAtXSpin.ValueChanged += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueLookAtYSpin.ValueChanged += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueLookAtZSpin.ValueChanged += _ => ApplyCharacterExpressionCueFromUi();
        cuePointBox.AddChild(_exprCueLookAtXSpin);
        cuePointBox.AddChild(_exprCueLookAtYSpin);
        cuePointBox.AddChild(_exprCueLookAtZSpin);
        _exprCueLookAtPointRow = MakeRow(Loc.T("sequencer_inspector.expr_look_point"), cuePointBox);
        _exprCueLookAtDetailsBox.AddChild(_exprCueLookAtPointRow);

        _exprCueHeadFollowOverrideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.expr_override_head_follow") };
        _exprCueHeadFollowOverrideCheck.Toggled += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueLookAtDetailsBox.AddChild(_exprCueHeadFollowOverrideCheck);

        _exprCueHeadFollowSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.35 };
        _exprCueHeadFollowSpin.ValueChanged += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueLookAtDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_head_follow"), _exprCueHeadFollowSpin));

        _removeExprCueBtn = new Button { Text = Loc.T("sequencer_inspector.delete_expr_cue") };
        _removeExprCueBtn.Pressed += () =>
        {
            if (Project is not null &&
                Selection.TrackId is string trackId &&
                Selection.ItemId is string cueId)
            {
                History.Execute(new RemoveCharacterExpressionCueCommand(Project, trackId, cueId), allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_removeExprCueBtn);
    }

    public override void Refresh()
    {
        if (Project is null ||
            Selection.TrackId is not string trackId ||
            Selection.ItemId is not string cueId ||
            Project.TryGetCharacterExpressionCue(trackId, cueId) is not CharacterExpressionCue cue)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.header_expr_cue", cue.EffectiveLabel));
        Visible = true;

        _exprCueLabelEdit.Text = cue.Label ?? string.Empty;
        _exprCueStartSpin.Value = cue.StartTime;
        _exprCueTransSpin.Value = cue.TransitionSeconds;

        _exprCueUseExprCheck.ButtonPressed = cue.Expression.HasValue;
        _exprCueExprDetailsBox.Visible = cue.Expression.HasValue;
        _exprCuePresetOption.Selected = Math.Max(0, Array.IndexOf(CharacterExpressionSettingsSubsection.ExpressionPresetOrder, cue.Expression ?? FacialExpressionPreset.Happy));
        _exprCueIntensitySpin.Value = cue.Intensity;

        var blinkModeIdx = cue.BlinkOverride is float bo
            ? (bo >= 0.5f ? 1 : 2)
            : cue.AutoBlinkEnabledOverride is bool ab
                ? (ab ? 4 : 3)
                : 0;
        _exprCueBlinkModeOption.Selected = blinkModeIdx;

        _exprCueUseLookAtCheck.ButtonPressed = cue.LookAtMode.HasValue;
        _exprCueLookAtDetailsBox.Visible = cue.LookAtMode.HasValue;
        var mode = cue.LookAtMode ?? EyeLookAtTargetKind.Camera;
        _exprCueLookAtModeOption.Selected = Math.Max(0, Array.IndexOf(CharacterExpressionSettingsSubsection.LookAtModeOrder, mode));
        CharacterExpressionSettingsSubsection.PopulateLookAtTargetDropdown(Project, _exprCueLookAtTargetOption, _exprCueLookAtTargetIds, mode, trackId, cue.LookAtTargetId);
        _exprCueLookAtTargetRow.Visible = mode is EyeLookAtTargetKind.Character or EyeLookAtTargetKind.Prop;
        _exprCueLookAtPointRow.Visible = mode == EyeLookAtTargetKind.WorldPoint;

        var wp = cue.LookAtWorldPoint ?? new SceneVec3(0f, 1.5f, 2f);
        _exprCueLookAtXSpin.Value = wp.X;
        _exprCueLookAtYSpin.Value = wp.Y;
        _exprCueLookAtZSpin.Value = wp.Z;

        _exprCueHeadFollowOverrideCheck.ButtonPressed = cue.LookAtHeadFollowWeightOverride.HasValue;
        _exprCueHeadFollowSpin.Value = cue.LookAtHeadFollowWeightOverride ?? 0.35f;
        _exprCueHeadFollowSpin.Editable = cue.LookAtHeadFollowWeightOverride.HasValue;
    }

    private void ApplyCharacterExpressionCueFromUi()
    {
        if (SuppressEvents ||
            Project is null ||
            Selection.TrackId is not string trackId ||
            Selection.ItemId is not string cueId ||
            Project.TryGetCharacterExpressionCue(trackId, cueId) is not CharacterExpressionCue existing)
        {
            return;
        }

        var presetOrder = CharacterExpressionSettingsSubsection.ExpressionPresetOrder;
        var lookModeOrder = CharacterExpressionSettingsSubsection.LookAtModeOrder;

        FacialExpressionPreset? expr = _exprCueUseExprCheck.ButtonPressed
            ? presetOrder[Math.Clamp(_exprCuePresetOption.Selected, 0, presetOrder.Length - 1)]
            : null;

        float? blinkOverride = null;
        bool? autoBlinkOverride = null;
        switch (_exprCueBlinkModeOption.Selected)
        {
            case 1: blinkOverride = 1.0f; break;
            case 2: blinkOverride = 0.0f; break;
            case 3: autoBlinkOverride = false; break;
            case 4: autoBlinkOverride = true; break;
        }

        EyeLookAtTargetKind? lookMode = _exprCueUseLookAtCheck.ButtonPressed
            ? lookModeOrder[Math.Clamp(_exprCueLookAtModeOption.Selected, 0, lookModeOrder.Length - 1)]
            : null;

        var lookTargetId = lookMode is EyeLookAtTargetKind.Character or EyeLookAtTargetKind.Prop &&
                           _exprCueLookAtTargetOption.Selected >= 0 &&
                           _exprCueLookAtTargetOption.Selected < _exprCueLookAtTargetIds.Count
            ? _exprCueLookAtTargetIds[_exprCueLookAtTargetOption.Selected]
            : null;

        var lookWorldPoint = lookMode == EyeLookAtTargetKind.WorldPoint
            ? new SceneVec3((float)_exprCueLookAtXSpin.Value, (float)_exprCueLookAtYSpin.Value, (float)_exprCueLookAtZSpin.Value)
            : existing.LookAtWorldPoint;

        float? headFollowOverride = _exprCueUseLookAtCheck.ButtonPressed && _exprCueHeadFollowOverrideCheck.ButtonPressed
            ? (float)_exprCueHeadFollowSpin.Value
            : null;

        var trimmedLabel = _exprCueLabelEdit.Text.Trim();
        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(trimmedLabel) ? null : trimmedLabel,
            StartTime = MathF.Round((float)_exprCueStartSpin.Value, 3),
            TransitionSeconds = (float)_exprCueTransSpin.Value,
            Expression = expr,
            Intensity = (float)_exprCueIntensitySpin.Value,
            BlinkOverride = blinkOverride,
            AutoBlinkEnabledOverride = autoBlinkOverride,
            LookAtMode = lookMode,
            LookAtTargetId = lookTargetId,
            LookAtWorldPoint = lookWorldPoint,
            LookAtHeadFollowWeightOverride = headFollowOverride
        };

        if (updated != existing)
            History.Execute(new UpdateCharacterExpressionCueCommand(Project, trackId, updated));
    }
}
