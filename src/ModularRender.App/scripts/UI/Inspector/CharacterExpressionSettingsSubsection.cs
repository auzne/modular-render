using System;
using System.Collections.Generic;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Reusable subsection for a character's baseline facial expression, eye look-at, and auto-blink settings,
/// plus shared expression/look-at dropdown helpers used by <see cref="CharacterExpressionCueInspectorSection"/>.
/// </summary>
public sealed partial class CharacterExpressionSettingsSubsection : VBoxContainer
{
    internal static readonly FacialExpressionPreset[] ExpressionPresetOrder =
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

    internal static readonly EyeLookAtTargetKind[] LookAtModeOrder =
    [
        EyeLookAtTargetKind.None,
        EyeLookAtTargetKind.Camera,
        EyeLookAtTargetKind.Character,
        EyeLookAtTargetKind.Prop,
        EyeLookAtTargetKind.WorldPoint
    ];

    private readonly SequencerInspectorContext _context;
    private readonly Action _onChanged;

    private readonly OptionButton _charExprPresetOption;
    private readonly SpinBox _charExprIntensitySpin;
    private readonly CheckBox _charAutoBlinkCheck;
    private readonly VBoxContainer _charAutoBlinkDetailsBox;
    private readonly SpinBox _charBlinkIntervalSpin;
    private readonly SpinBox _charBlinkDurationSpin;
    private readonly SpinBox _charBlinkJitterSpin;
    private readonly OptionButton _charLookAtModeOption;
    private readonly Control _charLookAtTargetRow;
    private readonly OptionButton _charLookAtTargetOption;
    private readonly List<string?> _charLookAtTargetIds = [];
    private readonly Control _charLookAtPointRow;
    private readonly SpinBox _charLookAtXSpin;
    private readonly SpinBox _charLookAtYSpin;
    private readonly SpinBox _charLookAtZSpin;
    private readonly Control _charLookAtHeadFollowRow;
    private readonly SpinBox _charLookAtHeadFollowSpin;

    public CharacterExpressionSettingsSubsection(SequencerInspectorContext context, Action onChanged)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
        SizeFlagsHorizontal = SizeFlags.ExpandFill;

        AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.expr_section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _charExprPresetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateExpressionPresets(_charExprPresetOption);
        _charExprPresetOption.ItemSelected += _ => _onChanged();
        AddChild(MakeRow(Loc.T("sequencer_inspector.expr_default"), _charExprPresetOption));

        _charExprIntensitySpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 1.0 };
        _charExprIntensitySpin.ValueChanged += _ => _onChanged();
        AddChild(MakeRow(Loc.T("sequencer_inspector.expr_intensity"), _charExprIntensitySpin));

        _charAutoBlinkCheck = new CheckBox { Text = Loc.T("sequencer_inspector.expr_auto_blink") };
        _charAutoBlinkCheck.Toggled += _ => _onChanged();
        AddChild(_charAutoBlinkCheck);

        _charAutoBlinkDetailsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _charAutoBlinkDetailsBox.AddThemeConstantOverride("separation", 4);
        AddChild(_charAutoBlinkDetailsBox);

        _charBlinkIntervalSpin = new SpinBox { MinValue = 0.5, MaxValue = 20.0, Step = 0.1, Value = 3.6, Format = "%s s" };
        _charBlinkIntervalSpin.ValueChanged += _ => _onChanged();
        _charAutoBlinkDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_blink_interval"), _charBlinkIntervalSpin));

        _charBlinkDurationSpin = new SpinBox { MinValue = 0.05, MaxValue = 0.6, Step = 0.01, Value = 0.15, Format = "%s s" };
        _charBlinkDurationSpin.ValueChanged += _ => _onChanged();
        _charAutoBlinkDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_blink_duration"), _charBlinkDurationSpin));

        _charBlinkJitterSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.75, Step = 0.05, Value = 0.35 };
        _charBlinkJitterSpin.ValueChanged += _ => _onChanged();
        _charAutoBlinkDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.expr_blink_jitter"), _charBlinkJitterSpin));

        _charLookAtModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PopulateLookAtModes(_charLookAtModeOption);
        _charLookAtModeOption.ItemSelected += _ => _onChanged();
        AddChild(MakeRow(Loc.T("sequencer_inspector.expr_look_at"), _charLookAtModeOption));

        _charLookAtTargetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLookAtTargetOption.ItemSelected += _ => _onChanged();
        _charLookAtTargetRow = MakeRow(Loc.T("sequencer_inspector.expr_look_target"), _charLookAtTargetOption);
        _charLookAtTargetRow.Visible = false;
        AddChild(_charLookAtTargetRow);

        var pointBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLookAtXSpin = new SpinBox { MinValue = -50, MaxValue = 50, Step = 0.1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLookAtYSpin = new SpinBox { MinValue = -20, MaxValue = 50, Step = 0.1, Value = 1.5, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLookAtZSpin = new SpinBox { MinValue = -50, MaxValue = 50, Step = 0.1, Value = 2.0, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLookAtXSpin.ValueChanged += _ => _onChanged();
        _charLookAtYSpin.ValueChanged += _ => _onChanged();
        _charLookAtZSpin.ValueChanged += _ => _onChanged();
        pointBox.AddChild(_charLookAtXSpin);
        pointBox.AddChild(_charLookAtYSpin);
        pointBox.AddChild(_charLookAtZSpin);
        _charLookAtPointRow = MakeRow(Loc.T("sequencer_inspector.expr_look_point"), pointBox);
        _charLookAtPointRow.Visible = false;
        AddChild(_charLookAtPointRow);

        _charLookAtHeadFollowSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.35 };
        _charLookAtHeadFollowSpin.ValueChanged += _ => _onChanged();
        _charLookAtHeadFollowRow = MakeRow(Loc.T("sequencer_inspector.expr_head_follow"), _charLookAtHeadFollowSpin);
        _charLookAtHeadFollowRow.Visible = false;
        AddChild(_charLookAtHeadFollowRow);
    }

    public void Refresh(CharacterTrack track)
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
        PopulateLookAtTargetDropdown(_context.Project, _charLookAtTargetOption, _charLookAtTargetIds, es.DefaultLookAtMode, track.TrackId, es.DefaultLookAtTargetId);
        _charLookAtTargetRow.Visible = es.DefaultLookAtMode is EyeLookAtTargetKind.Character or EyeLookAtTargetKind.Prop;
        _charLookAtPointRow.Visible = es.DefaultLookAtMode == EyeLookAtTargetKind.WorldPoint;
        _charLookAtHeadFollowRow.Visible = es.DefaultLookAtMode != EyeLookAtTargetKind.None;

        var wp = es.DefaultLookAtWorldPoint ?? new SceneVec3(0f, 1.5f, 2f);
        _charLookAtXSpin.Value = wp.X;
        _charLookAtYSpin.Value = wp.Y;
        _charLookAtZSpin.Value = wp.Z;
        _charLookAtHeadFollowSpin.Value = es.LookAtHeadFollowWeight;
    }

    public CharacterExpressionSettings BuildFromUi(CharacterExpressionSettings existing)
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

    internal static void PopulateLookAtTargetDropdown(
        SceneProject? project,
        OptionButton option,
        List<string?> idStorage,
        EyeLookAtTargetKind mode,
        string selfTrackId,
        string? selectedId)
    {
        option.Clear();
        idStorage.Clear();

        if (project is null)
            return;

        if (mode == EyeLookAtTargetKind.Character)
        {
            option.AddItem(Loc.T("sequencer_inspector.expr_target_auto_other"));
            idStorage.Add(null);

            var selIdx = 0;
            foreach (var ct in project.CharacterTracks)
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
            foreach (var prop in project.Props)
            {
                option.AddItem(prop.DisplayName);
                idStorage.Add(prop.PropId);
                if (string.Equals(prop.PropId, selectedId, StringComparison.Ordinal))
                    selIdx = idStorage.Count - 1;
            }

            option.Selected = selIdx;
        }
    }

    internal static void PopulateExpressionPresets(OptionButton option)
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

    internal static void PopulateLookAtModes(OptionButton option)
    {
        option.Clear();
        option.AddItem(Loc.T("common.none"));
        option.AddItem(Loc.T("sequencer_inspector.expr_look_camera"));
        option.AddItem(Loc.T("sequencer_inspector.expr_look_character"));
        option.AddItem(Loc.T("sequencer_inspector.expr_look_prop"));
        option.AddItem(Loc.T("sequencer_inspector.expr_look_world_point"));
    }

    private static HBoxContainer MakeRow(string labelText, Control editor)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(new Label
        {
            Text = labelText,
            CustomMinimumSize = new Vector2(72, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.85f,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            TooltipText = labelText
        });
        editor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        editor.SizeFlagsStretchRatio = 1.15f;
        row.AddChild(editor);
        return row;
    }
}
