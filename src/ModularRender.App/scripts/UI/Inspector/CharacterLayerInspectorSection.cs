using System;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="CharacterTimelineLayer"/>.
/// </summary>
public sealed partial class CharacterLayerInspectorSection : SequencerInspectorSectionBase
{
    private readonly LineEdit _layerNameEdit;
    private readonly Label _layerPriorityLabel;
    private readonly Button _layerMoveUpBtn;
    private readonly Button _layerMoveDownBtn;
    private readonly SpinBox _layerOffsetSpin;
    private readonly CheckBox _layerLoopCheck;
    private readonly CheckBox _layerMutedCheck;
    private readonly Button _removeLayerBtn;

    public CharacterLayerInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _layerNameEdit = new LineEdit();
        _layerNameEdit.TextSubmitted += _ => ApplyLayerFromUi();
        _layerNameEdit.FocusExited += ApplyLayerFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.layer_name"), _layerNameEdit));

        _layerPriorityLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.layer_priority_highest"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
        };
        AddChild(MakeRow(Loc.T("sequencer_inspector.layer_priority"), _layerPriorityLabel));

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
        AddChild(priorityBtnsRow);

        _layerOffsetSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _layerOffsetSpin.ValueChanged += _ => ApplyLayerFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.layer_start_offset"), _layerOffsetSpin));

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
        AddChild(layerFlagsRow);

        _removeLayerBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.layer_remove")
        };
        _removeLayerBtn.Pressed += () =>
        {
            if (Project is not null &&
                Selection.TrackId is string tid &&
                Selection.ItemId is string lid &&
                Project.TryGetCharacterTrack(tid) is CharacterTrack ct &&
                ct.EffectiveTimelines.Count > 1)
            {
                History.Execute(new RemoveCharacterTimelineLayerCommand(Project, tid, lid), allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_removeLayerBtn);
    }

    public override void Refresh()
    {
        if (Project is null || Selection.TrackId is not string tid || Selection.ItemId is not string lid)
        {
            Context.ShowEmpty();
            return;
        }

        var track = Project.TryGetCharacterTrack(tid);
        if (track is null)
        {
            Context.ShowEmpty();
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
            Context.ShowEmpty();
            return;
        }

        var layer = layers[layerIdx];
        Context.SetHeader(Loc.Format("sequencer_inspector.layer_header", layer.Name, layerIdx));
        Visible = true;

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

    private void ApplyLayerFromUi()
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid || Selection.ItemId is not string lid)
            return;

        var existing = Project.TryGetTimelineLayer(tid, lid);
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
            History.Execute(new UpdateCharacterTimelineLayerCommand(Project, tid, updated));
    }

    private void MoveSelectedLayerBy(int delta)
    {
        if (Project is null || Selection.TrackId is not string tid || Selection.ItemId is not string lid)
            return;

        var track = Project.TryGetCharacterTrack(tid);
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
            History.Execute(new ReorderCharacterTimelineLayerCommand(Project, tid, idx, target), allowMerge: false);
    }
}
