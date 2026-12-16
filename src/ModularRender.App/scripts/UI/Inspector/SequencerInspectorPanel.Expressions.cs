using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class SequencerInspectorPanel
{
    private static readonly FacialExpressionPreset[] ExpressionPresetOrder =
    [
        FacialExpressionPreset.Neutral,
        FacialExpressionPreset.Happy,
        FacialExpressionPreset.Angry,
        FacialExpressionPreset.Sad,
        FacialExpressionPreset.Surprised,
        FacialExpressionPreset.Relaxed,
        FacialExpressionPreset.WinkLeft,
        FacialExpressionPreset.WinkRight
    ];

    private static readonly EyeLookAtTargetKind[] LookAtModeOrder =
    [
        EyeLookAtTargetKind.None,
        EyeLookAtTargetKind.Camera,
        EyeLookAtTargetKind.Character,
        EyeLookAtTargetKind.Prop,
        EyeLookAtTargetKind.WorldPoint
    ];

    // --- Character Inspector: Baseline Expression, Gaze & Blink controls ---
    private OptionButton _charExprPresetOption = null!;
    private SpinBox _charExprIntensitySpin = null!;
    private CheckBox _charAutoBlinkCheck = null!;
    private VBoxContainer _charAutoBlinkDetailsBox = null!;
    private SpinBox _charBlinkIntervalSpin = null!;
    private SpinBox _charBlinkDurationSpin = null!;
    private SpinBox _charBlinkJitterSpin = null!;
    private OptionButton _charLookAtModeOption = null!;
    private Control _charLookAtTargetRow = null!;
    private OptionButton _charLookAtTargetOption = null!;
    private readonly List<string?> _charLookAtTargetIds = [];
    private Control _charLookAtPointRow = null!;
    private SpinBox _charLookAtXSpin = null!;
    private SpinBox _charLookAtYSpin = null!;
    private SpinBox _charLookAtZSpin = null!;
    private Control _charLookAtHeadFollowRow = null!;
    private SpinBox _charLookAtHeadFollowSpin = null!;
    private Button _addCharExprCueBtn = null!;

    // --- Expression / Gaze Cue Inspector ---
    private VBoxContainer _charExprCueBox = null!;
    private LineEdit _exprCueLabelEdit = null!;
    private SpinBox _exprCueStartSpin = null!;
    private SpinBox _exprCueTransSpin = null!;
    private CheckBox _exprCueUseExprCheck = null!;
    private VBoxContainer _exprCueExprDetailsBox = null!;
    private OptionButton _exprCuePresetOption = null!;
    private SpinBox _exprCueIntensitySpin = null!;
    private OptionButton _exprCueBlinkModeOption = null!;
    private CheckBox _exprCueUseLookAtCheck = null!;
    private VBoxContainer _exprCueLookAtDetailsBox = null!;
    private OptionButton _exprCueLookAtModeOption = null!;
    private Control _exprCueLookAtTargetRow = null!;
    private OptionButton _exprCueLookAtTargetOption = null!;
    private readonly List<string?> _exprCueLookAtTargetIds = [];
    private Control _exprCueLookAtPointRow = null!;
    private SpinBox _exprCueLookAtXSpin = null!;
    private SpinBox _exprCueLookAtYSpin = null!;
    private SpinBox _exprCueLookAtZSpin = null!;
    private CheckBox _exprCueHeadFollowOverrideCheck = null!;
    private SpinBox _exprCueHeadFollowSpin = null!;
    private Button _removeExprCueBtn = null!;

    private void BuildCharacterExpressionSettingsSubsection(VBoxContainer parent)
    {
        parent.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.expr_section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _charExprPresetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateExpressionPresets(_charExprPresetOption);
        _charExprPresetOption.ItemSelected += _ => ApplyCharacterFromUi();
        parent.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_default"), _charExprPresetOption));

        _charExprIntensitySpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 1.0 };
        _charExprIntensitySpin.ValueChanged += _ => ApplyCharacterFromUi();
        parent.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_intensity"), _charExprIntensitySpin));

        _charAutoBlinkCheck = new CheckBox { Text = Loc.T("sequencer_inspector.expr_auto_blink") };
        _charAutoBlinkCheck.Toggled += _ => ApplyCharacterFromUi();
        parent.AddChild(_charAutoBlinkCheck);

        _charAutoBlinkDetailsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _charAutoBlinkDetailsBox.AddThemeConstantOverride("separation", 4);
        parent.AddChild(_charAutoBlinkDetailsBox);

        _charBlinkIntervalSpin = new SpinBox { MinValue = 0.5, MaxValue = 20.0, Step = 0.1, Value = 3.6, Format = "%s s" };
        _charBlinkIntervalSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charAutoBlinkDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_blink_interval"), _charBlinkIntervalSpin));

        _charBlinkDurationSpin = new SpinBox { MinValue = 0.05, MaxValue = 0.6, Step = 0.01, Value = 0.15, Format = "%s s" };
        _charBlinkDurationSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charAutoBlinkDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_blink_duration"), _charBlinkDurationSpin));

        _charBlinkJitterSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.75, Step = 0.05, Value = 0.35 };
        _charBlinkJitterSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charAutoBlinkDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_blink_jitter"), _charBlinkJitterSpin));

        _charLookAtModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateLookAtModes(_charLookAtModeOption);
        _charLookAtModeOption.ItemSelected += _ => ApplyCharacterFromUi();
        parent.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_look_at"), _charLookAtModeOption));

        _charLookAtTargetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLookAtTargetOption.ItemSelected += _ => ApplyCharacterFromUi();
        _charLookAtTargetRow = MakeRow(Loc.T("sequencer_inspector.expr_look_target"), _charLookAtTargetOption);
        _charLookAtTargetRow.Visible = false;
        parent.AddChild(_charLookAtTargetRow);

        var pointBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLookAtXSpin = new SpinBox { MinValue = -50, MaxValue = 50, Step = 0.1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLookAtYSpin = new SpinBox { MinValue = -20, MaxValue = 50, Step = 0.1, Value = 1.5, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLookAtZSpin = new SpinBox { MinValue = -50, MaxValue = 50, Step = 0.1, Value = 2.0, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLookAtXSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charLookAtYSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charLookAtZSpin.ValueChanged += _ => ApplyCharacterFromUi();
        pointBox.AddChild(_charLookAtXSpin);
        pointBox.AddChild(_charLookAtYSpin);
        pointBox.AddChild(_charLookAtZSpin);
        _charLookAtPointRow = MakeRow(Loc.T("sequencer_inspector.expr_look_point"), pointBox);
        _charLookAtPointRow.Visible = false;
        parent.AddChild(_charLookAtPointRow);

        _charLookAtHeadFollowSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.35 };
        _charLookAtHeadFollowSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charLookAtHeadFollowRow = MakeRow(Loc.T("sequencer_inspector.expr_head_follow"), _charLookAtHeadFollowSpin);
        _charLookAtHeadFollowRow.Visible = false;
        parent.AddChild(_charLookAtHeadFollowRow);
    }

    private void RefreshCharacterExpressionSettings(CharacterTrack track)
    {
        var es = track.ExpressionSettings ?? new CharacterExpressionSettings();
        _charExprPresetOption.Selected = Math.Max(0, Array.IndexOf(ExpressionPresetOrder, es.DefaultExpression));
        _charExprIntensitySpin.Value = es.DefaultIntensity;
        _charExprIntensitySpin.Editable = es.DefaultExpression != FacialExpressionPreset.Neutral;

        _charAutoBlinkCheck.ButtonPressed = es.AutoBlinkEnabled;
        _charAutoBlinkDetailsBox.Visible = es.AutoBlinkEnabled;
        _charBlinkIntervalSpin.Value = es.BlinkIntervalSeconds;
        _charBlinkDurationSpin.Value = es.BlinkDurationSeconds;
        _charBlinkJitterSpin.Value = es.BlinkJitter;

        _charLookAtModeOption.Selected = Math.Max(0, Array.IndexOf(LookAtModeOrder, es.DefaultLookAtMode));
        PopulateLookAtTargetDropdown(_charLookAtTargetOption, _charLookAtTargetIds, es.DefaultLookAtMode, track.TrackId, es.DefaultLookAtTargetId);
        _charLookAtTargetRow.Visible = es.DefaultLookAtMode is EyeLookAtTargetKind.Character or EyeLookAtTargetKind.Prop;
        _charLookAtPointRow.Visible = es.DefaultLookAtMode == EyeLookAtTargetKind.WorldPoint;
        _charLookAtHeadFollowRow.Visible = es.DefaultLookAtMode != EyeLookAtTargetKind.None;

        var wp = es.DefaultLookAtWorldPoint ?? new SceneVec3(0f, 1.5f, 2f);
        _charLookAtXSpin.Value = wp.X;
        _charLookAtYSpin.Value = wp.Y;
        _charLookAtZSpin.Value = wp.Z;
        _charLookAtHeadFollowSpin.Value = es.LookAtHeadFollowWeight;
    }

    private CharacterExpressionSettings BuildExpressionSettingsFromUi(CharacterExpressionSettings existing)
    {
        var preset = ExpressionPresetOrder[Math.Clamp(_charExprPresetOption.Selected, 0, ExpressionPresetOrder.Length - 1)];
        var lookMode = LookAtModeOrder[Math.Clamp(_charLookAtModeOption.Selected, 0, LookAtModeOrder.Length - 1)];
        var targetId = lookMode is EyeLookAtTargetKind.Character or EyeLookAtTargetKind.Prop &&
                       _charLookAtTargetOption.Selected >= 0 &&
                       _charLookAtTargetOption.Selected < _charLookAtTargetIds.Count
            ? _charLookAtTargetIds[_charLookAtTargetOption.Selected]
            : null;
        var worldPt = lookMode == EyeLookAtTargetKind.WorldPoint
            ? new SceneVec3((float)_charLookAtXSpin.Value, (float)_charLookAtYSpin.Value, (float)_charLookAtZSpin.Value)
            : existing.DefaultLookAtWorldPoint;

        return existing with
        {
            DefaultExpression = preset,
            DefaultIntensity = (float)_charExprIntensitySpin.Value,
            AutoBlinkEnabled = _charAutoBlinkCheck.ButtonPressed,
            BlinkIntervalSeconds = (float)_charBlinkIntervalSpin.Value,
            BlinkDurationSeconds = (float)_charBlinkDurationSpin.Value,
            BlinkJitter = (float)_charBlinkJitterSpin.Value,
            DefaultLookAtMode = lookMode,
            DefaultLookAtTargetId = targetId,
            DefaultLookAtWorldPoint = worldPt,
            LookAtHeadFollowWeight = (float)_charLookAtHeadFollowSpin.Value
        };
    }

    private void BuildCharacterExpressionCueSection(VBoxContainer root)
    {
        _charExprCueBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _charExprCueBox.AddThemeConstantOverride("separation", 6);
        root.AddChild(_charExprCueBox);

        _exprCueLabelEdit = new LineEdit { PlaceholderText = Loc.T("sequencer_inspector.expr_cue_label_placeholder") };
        _exprCueLabelEdit.TextSubmitted += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueLabelEdit.FocusExited += ApplyCharacterExpressionCueFromUi;
        _charExprCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_cue_label"), _exprCueLabelEdit));

        _exprCueStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.02, Format = "%s s" };
        _exprCueStartSpin.ValueChanged += _ => ApplyCharacterExpressionCueFromUi();
        _charExprCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start_time"), _exprCueStartSpin));

        _exprCueTransSpin = new SpinBox { MinValue = 0.0, MaxValue = 5.0, Step = 0.05, Value = 0.25, Format = "%s s" };
        _exprCueTransSpin.ValueChanged += _ => ApplyCharacterExpressionCueFromUi();
        _charExprCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_blend_dur"), _exprCueTransSpin));

        _charExprCueBox.AddChild(new HSeparator());

        _exprCueUseExprCheck = new CheckBox { Text = Loc.T("sequencer_inspector.expr_cue_override_expr") };
        _exprCueUseExprCheck.Toggled += _ => ApplyCharacterExpressionCueFromUi();
        _charExprCueBox.AddChild(_exprCueUseExprCheck);

        _exprCueExprDetailsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _exprCueExprDetailsBox.AddThemeConstantOverride("separation", 4);
        _charExprCueBox.AddChild(_exprCueExprDetailsBox);

        _exprCuePresetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateExpressionPresets(_exprCuePresetOption);
        _exprCuePresetOption.ItemSelected += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueExprDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_preset"), _exprCuePresetOption));

        _exprCueIntensitySpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 1.0 };
        _exprCueIntensitySpin.ValueChanged += _ => ApplyCharacterExpressionCueFromUi();
        _exprCueExprDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_intensity"), _exprCueIntensitySpin));

        _charExprCueBox.AddChild(new HSeparator());

        _exprCueBlinkModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _exprCueBlinkModeOption.AddItem(Loc.T("sequencer_inspector.expr_blink_keep"), 0);
        _exprCueBlinkModeOption.AddItem(Loc.T("sequencer_inspector.expr_blink_force_closed"), 1);
        _exprCueBlinkModeOption.AddItem(Loc.T("sequencer_inspector.expr_blink_force_open"), 2);
        _exprCueBlinkModeOption.AddItem(Loc.T("sequencer_inspector.expr_blink_pause_auto"), 3);
        _exprCueBlinkModeOption.AddItem(Loc.T("sequencer_inspector.expr_blink_resume_auto"), 4);
        _exprCueBlinkModeOption.ItemSelected += _ => ApplyCharacterExpressionCueFromUi();
        _charExprCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_blink_mode"), _exprCueBlinkModeOption));

        _charExprCueBox.AddChild(new HSeparator());

        _exprCueUseLookAtCheck = new CheckBox { Text = Loc.T("sequencer_inspector.expr_cue_override_look") };
        _exprCueUseLookAtCheck.Toggled += _ => ApplyCharacterExpressionCueFromUi();
        _charExprCueBox.AddChild(_exprCueUseLookAtCheck);

        _exprCueLookAtDetailsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _exprCueLookAtDetailsBox.AddThemeConstantOverride("separation", 4);
        _charExprCueBox.AddChild(_exprCueLookAtDetailsBox);

        _exprCueLookAtModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateLookAtModes(_exprCueLookAtModeOption);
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
            if (_project is not null &&
                _selection.TrackId is string trackId &&
                _selection.ItemId is string cueId)
            {
                _history.Execute(new RemoveCharacterExpressionCueCommand(_project, trackId, cueId), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _charExprCueBox.AddChild(_removeExprCueBtn);
    }

    private void RefreshCharacterExpressionCueInspector()
    {
        if (_project is null ||
            _selection.TrackId is not string trackId ||
            _selection.ItemId is not string cueId ||
            _project.TryGetCharacterExpressionCue(trackId, cueId) is not CharacterExpressionCue cue)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_expr_cue", cue.EffectiveLabel);
        _charExprCueBox.Visible = true;

        _exprCueLabelEdit.Text = cue.Label ?? string.Empty;
        _exprCueStartSpin.Value = cue.StartTime;
        _exprCueTransSpin.Value = cue.TransitionSeconds;

        _exprCueUseExprCheck.ButtonPressed = cue.Expression.HasValue;
        _exprCueExprDetailsBox.Visible = cue.Expression.HasValue;
        _exprCuePresetOption.Selected = Math.Max(0, Array.IndexOf(ExpressionPresetOrder, cue.Expression ?? FacialExpressionPreset.Happy));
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
        _exprCueLookAtModeOption.Selected = Math.Max(0, Array.IndexOf(LookAtModeOrder, mode));
        PopulateLookAtTargetDropdown(_exprCueLookAtTargetOption, _exprCueLookAtTargetIds, mode, trackId, cue.LookAtTargetId);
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
        if (_suppressEvents ||
            _project is null ||
            _selection.TrackId is not string trackId ||
            _selection.ItemId is not string cueId ||
            _project.TryGetCharacterExpressionCue(trackId, cueId) is not CharacterExpressionCue existing)
        {
            return;
        }

        FacialExpressionPreset? expr = _exprCueUseExprCheck.ButtonPressed
            ? ExpressionPresetOrder[Math.Clamp(_exprCuePresetOption.Selected, 0, ExpressionPresetOrder.Length - 1)]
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
            ? LookAtModeOrder[Math.Clamp(_exprCueLookAtModeOption.Selected, 0, LookAtModeOrder.Length - 1)]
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
            _history.Execute(new UpdateCharacterExpressionCueCommand(_project, trackId, updated));
    }

    private void PopulateLookAtTargetDropdown(
        OptionButton option,
        List<string?> idStorage,
        EyeLookAtTargetKind mode,
        string selfTrackId,
        string? selectedId)
    {
        option.Clear();
        idStorage.Clear();

        if (_project is null)
            return;

        if (mode == EyeLookAtTargetKind.Character)
        {
            option.AddItem(Loc.T("sequencer_inspector.expr_target_auto_other"));
            idStorage.Add(null);

            var selIdx = 0;
            foreach (var ct in _project.CharacterTracks)
            {
                if (string.Equals(ct.TrackId, selfTrackId, StringComparison.Ordinal))
                    continue;

                option.AddItem(ct.DisplayName);
                idStorage.Add(ct.TrackId);
                if (string.Equals(ct.TrackId, selectedId, StringComparison.Ordinal))
                    selIdx = idStorage.Count - 1;
            }

            option.Selected = selIdx;
        }
        else if (mode == EyeLookAtTargetKind.Prop)
        {
            option.AddItem(Loc.T("common.none"));
            idStorage.Add(null);

            var selIdx = 0;
            foreach (var prop in _project.Props)
            {
                option.AddItem(prop.DisplayName);
                idStorage.Add(prop.PropId);
                if (string.Equals(prop.PropId, selectedId, StringComparison.Ordinal))
                    selIdx = idStorage.Count - 1;
            }

            option.Selected = selIdx;
        }
    }

    private static void PopulateExpressionPresets(OptionButton option)
    {
        option.Clear();
        option.AddItem(Loc.T("sequencer_inspector.expr_neutral"));
        option.AddItem(Loc.T("sequencer_inspector.expr_happy"));
        option.AddItem(Loc.T("sequencer_inspector.expr_angry"));
        option.AddItem(Loc.T("sequencer_inspector.expr_sad"));
        option.AddItem(Loc.T("sequencer_inspector.expr_surprised"));
        option.AddItem(Loc.T("sequencer_inspector.expr_relaxed"));
        option.AddItem(Loc.T("sequencer_inspector.expr_wink_left"));
        option.AddItem(Loc.T("sequencer_inspector.expr_wink_right"));
    }

    private static void PopulateLookAtModes(OptionButton option)
    {
        option.Clear();
        option.AddItem(Loc.T("common.none"));
        option.AddItem(Loc.T("sequencer_inspector.expr_look_camera"));
        option.AddItem(Loc.T("sequencer_inspector.expr_look_character"));
        option.AddItem(Loc.T("sequencer_inspector.expr_look_prop"));
        option.AddItem(Loc.T("sequencer_inspector.expr_look_world_point"));
    }
}
