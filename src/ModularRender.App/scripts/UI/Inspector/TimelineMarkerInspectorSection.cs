using System;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="TimelineMarker"/>.
/// </summary>
public sealed partial class TimelineMarkerInspectorSection : SequencerInspectorSectionBase
{
    private static readonly TimelineMarkerKind[] MarkerKindOrder =
    [
        TimelineMarkerKind.Bookmark,
        TimelineMarkerKind.Beat,
        TimelineMarkerKind.Dialogue,
        TimelineMarkerKind.Action
    ];

    private readonly LineEdit _markerLabelEdit;
    private readonly SpinBox _markerTimeSpin;
    private readonly OptionButton _markerKindOption;
    private readonly ColorPickerButton _markerColorPicker;
    private readonly Button _markerResetColorBtn;
    private readonly LineEdit _markerNotesEdit;
    private readonly Button _markerPrevBtn;
    private readonly Button _markerNextBtn;
    private readonly Button _markerJumpBtn;
    private readonly Button _deleteMarkerBtn;

    public TimelineMarkerInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _markerLabelEdit = new LineEdit();
        _markerLabelEdit.TextSubmitted += _ => ApplyMarkerFromUi();
        _markerLabelEdit.FocusExited += ApplyMarkerFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _markerLabelEdit));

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
        _markerJumpBtn.Pressed += () => Context.RequestJumpToTime((float)_markerTimeSpin.Value);
        timeRow.AddChild(_markerJumpBtn);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_time"), timeRow));

        _markerKindOption = new OptionButton();
        _markerKindOption.AddItem(Loc.T("sequencer_inspector.marker_kind_bookmark"));
        _markerKindOption.AddItem(Loc.T("sequencer_inspector.marker_kind_beat"));
        _markerKindOption.AddItem(Loc.T("sequencer_inspector.marker_kind_dialogue"));
        _markerKindOption.AddItem(Loc.T("sequencer_inspector.marker_kind_action"));
        _markerKindOption.ItemSelected += _ => ApplyMarkerFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.marker_kind"), _markerKindOption));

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
        AddChild(MakeRow(Loc.T("sequencer_inspector.marker_color"), colorRow));

        _markerNotesEdit = new LineEdit
        {
            PlaceholderText = Loc.T("sequencer_inspector.marker_notes_placeholder")
        };
        _markerNotesEdit.TextSubmitted += _ => ApplyMarkerFromUi();
        _markerNotesEdit.FocusExited += ApplyMarkerFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.marker_notes"), _markerNotesEdit));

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
        AddChild(navRow);

        _deleteMarkerBtn = new Button { Text = Loc.T("sequencer_inspector.delete_marker") };
        _deleteMarkerBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string markerId)
            {
                History.Execute(new RemoveTimelineMarkerCommand(Project, markerId), allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_deleteMarkerBtn);
    }

    public override void Refresh()
    {
        if (Project is null ||
            Selection.ItemId is not string markerId ||
            Project.TryGetTimelineMarker(markerId) is not TimelineMarker marker)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.header_marker", marker.EffectiveLabel));
        Visible = true;
        _markerLabelEdit.Text = marker.Label;
        _markerTimeSpin.Value = marker.TimeSeconds;
        _markerKindOption.Selected = Math.Max(0, Array.IndexOf(MarkerKindOrder, marker.Kind));
        var col = marker.EffectiveColor;
        _markerColorPicker.Color = new Color(col.R, col.G, col.B, 1f);
        _markerResetColorBtn.Disabled = marker.Color is null;
        _markerNotesEdit.Text = marker.Notes ?? string.Empty;

        _markerPrevBtn.Disabled = TimelineMarkerSnapHelper.FindPreviousMarker(Project.TimelineMarkers, marker.TimeSeconds) is null;
        _markerNextBtn.Disabled = TimelineMarkerSnapHelper.FindNextMarker(Project.TimelineMarkers, marker.TimeSeconds) is null;
    }

    private void ApplyMarkerFromUi() => ApplyMarkerFromUi(useCustomColor: false, clearCustomColor: false);

    private void ApplyMarkerFromUi(bool useCustomColor = false, bool clearCustomColor = false)
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string markerId)
            return;

        var existing = Project.TryGetTimelineMarker(markerId);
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
            History.Execute(new UpdateTimelineMarkerCommand(Project, updated));
    }

    private void NavigateMarkerRelative(bool previous)
    {
        if (Project is null || Selection.ItemId is not string markerId)
            return;

        var current = Project.TryGetTimelineMarker(markerId);
        if (current is null)
            return;

        var target = previous
            ? TimelineMarkerSnapHelper.FindPreviousMarker(Project.TimelineMarkers, current.TimeSeconds)
            : TimelineMarkerSnapHelper.FindNextMarker(Project.TimelineMarkers, current.TimeSeconds);
        if (target is null)
            return;

        Context.RequestSelectTimelineMarker(target.MarkerId);
        Context.RequestJumpToTime(target.TimeSeconds);
    }
}
