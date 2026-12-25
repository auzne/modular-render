using System;
using System.Collections.Generic;
using Godot;
using ModularRender.Core.Commands;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Base control for independent, lazily instantiated sections hosted by <see cref="SequencerInspectorPanel"/>.
/// Provides shared row layout, character dropdown population, transform-cue hint helpers, and context access.
/// </summary>
public abstract partial class SequencerInspectorSectionBase : VBoxContainer
{
    protected SequencerInspectorContext Context { get; }

    protected CommandHistory History => Context.History;
    protected SceneProject? Project => Context.Project;
    protected SequencerSelection Selection => Context.Selection;
    protected bool SuppressEvents => Context.SuppressEvents;

    protected SequencerInspectorSectionBase(SequencerInspectorContext context)
    {
        Context = context ?? throw new ArgumentNullException(nameof(context));
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Visible = false;
    }

    public abstract void Refresh();

    protected void RunSuppressed(Action action)
    {
        var prev = Context.SuppressEvents;
        Context.SuppressEvents = true;
        try
        {
            action();
        }
        finally
        {
            Context.SuppressEvents = prev;
        }
    }

    protected void PopulateCharacterDropdown(
        OptionButton dropdown,
        List<string?> idStorage,
        string includeAutoLabel,
        string? selectedId)
    {
        dropdown.Clear();
        idStorage.Clear();

        dropdown.AddItem(includeAutoLabel);
        idStorage.Add(null);

        var project = Project;
        if (project is null)
            return;

        var selectedIndex = 0;
        for (var i = 0; i < project.CharacterTracks.Count; i++)
        {
            var ct = project.CharacterTracks[i];
            dropdown.AddItem(ct.DisplayName);
            idStorage.Add(ct.TrackId);
            if (string.Equals(ct.TrackId, selectedId, StringComparison.Ordinal))
                selectedIndex = i + 1;
        }

        dropdown.Selected = selectedIndex;
    }

    protected (HBoxContainer Row, Label Label) CreateTransformCueHintRow()
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        var label = new Label
        {
            Text = Loc.T("sequencer_inspector.keying_transform_cue"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
        };
        var jumpZeroBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.go_to_start"),
            TooltipText = Loc.T("sequencer_inspector.go_to_start_tooltip")
        };
        jumpZeroBtn.Pressed += () => Context.RequestJumpToTime(0f);
        row.AddChild(label);
        row.AddChild(jumpZeroBtn);
        return (row, label);
    }

    protected static void UpdateTransformCueHintRow(HBoxContainer row, Label label, float playheadTime)
    {
        var cueTime = TransformCueEvaluator.NormalizeCueTime(playheadTime);
        var isCueMode = cueTime > 0f;
        row.Visible = isCueMode;
        if (isCueMode)
            label.Text = Loc.Format("sequencer_inspector.keying_transform_cue_at", $"{cueTime:0.00}");
    }

    protected static HBoxContainer MakeRow(string labelText, Control editor)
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
