using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using ModularRender.Core.Plugins;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class SequencerInspectorPanel
{
    private VBoxContainer _pluginPropsBox = null!;
    private VBoxContainer _pluginPropsContent = null!;

    public Func<PluginInspectorTargetKind, IReadOnlyList<RegisteredPluginInspectorProperty>>? PluginPropertiesProvider { get; set; }
    public event Action<string, PluginPropertyTarget, string, string?>? PluginPropertyChanged;

    private void BuildPluginPropertiesSection(VBoxContainer root)
    {
        _pluginPropsBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _pluginPropsBox.AddThemeConstantOverride("separation", 6);
        root.AddChild(_pluginPropsBox);

        _pluginPropsBox.AddChild(new HSeparator());

        var header = new Label
        {
            Text = Loc.T("plugins.inspector_section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
        };
        _pluginPropsBox.AddChild(header);

        _pluginPropsContent = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _pluginPropsContent.AddThemeConstantOverride("separation", 6);
        _pluginPropsBox.AddChild(_pluginPropsContent);
    }

    public static PluginPropertyTarget ResolvePluginPropertyTarget(SequencerSelection selection)
    {
        return selection.Kind switch
        {
            SequencerSelectionKind.CharacterTrack or
            SequencerSelectionKind.CharacterLayer or
            SequencerSelectionKind.CharacterStateCue or
            SequencerSelectionKind.CharacterExpressionCue or
            SequencerSelectionKind.CharacterRagdollSpan when !string.IsNullOrWhiteSpace(selection.TrackId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Character, selection.TrackId!),

            SequencerSelectionKind.SceneProp when !string.IsNullOrWhiteSpace(selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Prop, selection.ItemId!),

            SequencerSelectionKind.SceneScenery when !string.IsNullOrWhiteSpace(selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Scenery, selection.ItemId!),

            SequencerSelectionKind.SceneLight or SequencerSelectionKind.SceneLightCue when !string.IsNullOrWhiteSpace(selection.TrackId ?? selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Light, selection.TrackId ?? selection.ItemId!),

            SequencerSelectionKind.CameraShot when !string.IsNullOrWhiteSpace(selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Camera, selection.ItemId!),

            SequencerSelectionKind.EnvironmentDefault or SequencerSelectionKind.EnvironmentCue
                => new PluginPropertyTarget(PluginInspectorTargetKind.Environment, selection.ItemId ?? "__environment__"),

            SequencerSelectionKind.AudioTrack or SequencerSelectionKind.AudioClip when !string.IsNullOrWhiteSpace(selection.TrackId ?? selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Audio, selection.TrackId ?? selection.ItemId!),

            SequencerSelectionKind.TimelineMarker when !string.IsNullOrWhiteSpace(selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Marker, selection.ItemId!),

            _ => PluginPropertyTarget.Project
        };
    }

    private void RefreshPluginPropertiesSection()
    {
        foreach (var child in _pluginPropsContent.GetChildren())
        {
            _pluginPropsContent.RemoveChild(child);
            child.QueueFree();
        }

        if (_project is null || PluginPropertiesProvider is null)
        {
            _pluginPropsBox.Visible = false;
            return;
        }

        var target = ResolvePluginPropertyTarget(_selection);
        var props = PluginPropertiesProvider(target.TargetKind);
        if (props.Count == 0)
        {
            _pluginPropsBox.Visible = false;
            return;
        }

        _pluginPropsBox.Visible = true;

        foreach (var pluginGroup in props.GroupBy(p => (p.PluginId, p.PluginName)))
        {
            var groupTitle = new Label
            {
                Text = pluginGroup.Key.PluginName,
                ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
            };
            groupTitle.AddThemeFontSizeOverride("font_size", 12);
            _pluginPropsContent.AddChild(groupTitle);

            foreach (var registered in pluginGroup)
            {
                var def = registered.Definition;
                var storedValue = _project.GetPluginProperty(registered.PluginId, target.TargetKind, target.TargetId, def.Id);
                var effectiveValue = storedValue ?? def.DefaultValue ?? string.Empty;
                var hasOverride = storedValue is not null;

                var row = BuildPluginPropertyRow(registered, target, effectiveValue, hasOverride);
                _pluginPropsContent.AddChild(row);
            }
        }
    }

    private Control BuildPluginPropertyRow(
        RegisteredPluginInspectorProperty registered,
        PluginPropertyTarget target,
        string currentValue,
        bool hasOverride)
    {
        var def = registered.Definition;
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 4);

        var editor = BuildPluginPropertyEditor(registered, target, currentValue);
        var fieldRow = MakeRow(def.Label, editor);
        fieldRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        if (!string.IsNullOrWhiteSpace(def.Description))
            fieldRow.TooltipText = def.Description;
        row.AddChild(fieldRow);

        var resetBtn = new Button
        {
            Text = "↺",
            TooltipText = Loc.T("plugins.reset_property_tooltip"),
            Disabled = !hasOverride || def.ReadOnly,
            CustomMinimumSize = new Vector2(24, 0)
        };
        resetBtn.Pressed += () =>
        {
            if (_suppressEvents || _project is null)
                return;

            _history.Execute(new RemovePluginPropertyCommand(
                _project,
                registered.PluginId,
                target.TargetKind,
                target.TargetId,
                def.Id));
            PluginPropertyChanged?.Invoke(registered.PluginId, target, def.Id, def.DefaultValue);
            Refresh();
        };
        row.AddChild(resetBtn);

        return row;
    }

    private Control BuildPluginPropertyEditor(
        RegisteredPluginInspectorProperty registered,
        PluginPropertyTarget target,
        string currentValue)
    {
        var def = registered.Definition;
        var pluginId = registered.PluginId;
        var propId = def.Id;

        void CommitValue(string newValue)
        {
            if (_suppressEvents || _project is null)
                return;

            _history.Execute(new SetPluginPropertyCommand(
                _project,
                pluginId,
                target.TargetKind,
                target.TargetId,
                propId,
                newValue));
            PluginPropertyChanged?.Invoke(pluginId, target, propId, newValue);
        }

        switch (def.Type)
        {
            case PluginPropertyType.Bool:
            {
                var check = new CheckBox
                {
                    ButtonPressed = bool.TryParse(currentValue, out var b) && b,
                    Disabled = def.ReadOnly
                };
                check.Toggled += pressed => CommitValue(pressed ? "true" : "false");
                return check;
            }

            case PluginPropertyType.Int:
            {
                double.TryParse(currentValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed);
                var spin = new SpinBox
                {
                    MinValue = def.Min,
                    MaxValue = def.Max,
                    Step = Math.Max(1f, MathF.Round(def.Step)),
                    Rounded = true,
                    Value = Math.Clamp(Math.Round(parsed), def.Min, def.Max),
                    Editable = !def.ReadOnly
                };
                spin.ValueChanged += v => CommitValue(((int)Math.Round(v)).ToString(CultureInfo.InvariantCulture));
                return spin;
            }

            case PluginPropertyType.Float:
            {
                double.TryParse(currentValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed);
                var spin = new SpinBox
                {
                    MinValue = def.Min,
                    MaxValue = def.Max,
                    Step = def.Step <= 0f ? 0.1f : def.Step,
                    Value = Math.Clamp(parsed, def.Min, def.Max),
                    Editable = !def.ReadOnly
                };
                spin.ValueChanged += v => CommitValue(v.ToString("0.####", CultureInfo.InvariantCulture));
                return spin;
            }

            case PluginPropertyType.Color:
            {
                var color = Color.FromHtml(string.IsNullOrWhiteSpace(currentValue) ? "#ffffff" : currentValue);
                var picker = new ColorPickerButton
                {
                    Color = color,
                    Disabled = def.ReadOnly,
                    CustomMinimumSize = new Vector2(0, 26)
                };
                picker.ColorChanged += c => CommitValue("#" + c.ToHtml(includeAlpha: true));
                return picker;
            }

            case PluginPropertyType.Enum:
            {
                var opt = new OptionButton { Disabled = def.ReadOnly };
                var selectedIdx = 0;
                for (var i = 0; i < def.EnumOptions.Count; i++)
                {
                    opt.AddItem(def.EnumOptions[i], i);
                    if (string.Equals(def.EnumOptions[i], currentValue, StringComparison.Ordinal))
                        selectedIdx = i;
                }

                if (def.EnumOptions.Count > 0)
                    opt.Selected = selectedIdx;

                var options = def.EnumOptions;
                opt.ItemSelected += idx =>
                {
                    if (idx >= 0 && idx < options.Count)
                        CommitValue(options[(int)idx]);
                };
                return opt;
            }

            default:
            {
                var edit = new LineEdit
                {
                    Text = currentValue,
                    Editable = !def.ReadOnly
                };
                edit.TextChanged += CommitValue;
                return edit;
            }
        }
    }
}
