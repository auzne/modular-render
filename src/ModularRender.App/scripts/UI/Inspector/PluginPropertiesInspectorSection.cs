using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using ModularRender.Core.Plugins;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section rendering plugin-registered custom properties
/// for the active selection target.
/// </summary>
public sealed partial class PluginPropertiesInspectorSection : SequencerInspectorSectionBase
{
    private readonly VBoxContainer _pluginPropsContent;

    public PluginPropertiesInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        AddThemeConstantOverride("separation", 6);
        AddChild(new HSeparator());

        AddChild(new Label
        {
            Text = Loc.T("plugins.inspector_section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
        });

        _pluginPropsContent = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _pluginPropsContent.AddThemeConstantOverride("separation", 6);
        AddChild(_pluginPropsContent);
    }

    public override void Refresh()
    {
        if (Project is null || Context.PluginPropertiesProvider is null)
        {
            ClearAndHide();
            return;
        }

        var target = SequencerInspectorPanel.ResolvePluginPropertyTarget(Selection);
        var props = Context.PluginPropertiesProvider(target.TargetKind);
        RefreshWithProperties(target, props);
    }

    public void RefreshWithProperties(
        PluginPropertyTarget target,
        IReadOnlyList<RegisteredPluginInspectorProperty> props)
    {
        foreach (var child in _pluginPropsContent.GetChildren())
        {
            _pluginPropsContent.RemoveChild(child);
            child.QueueFree();
        }

        if (Project is null || props.Count == 0)
        {
            Visible = false;
            return;
        }

        Visible = true;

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
                var storedValue = Project.GetPluginProperty(registered.PluginId, target.TargetKind, target.TargetId, def.Id);
                var effectiveValue = storedValue ?? def.DefaultValue ?? string.Empty;
                var hasOverride = storedValue is not null;

                var row = BuildPluginPropertyRow(registered, target, effectiveValue, hasOverride);
                _pluginPropsContent.AddChild(row);
            }
        }

        WorkspaceDockHost.ApplyResponsiveSizing(_pluginPropsContent);
    }

    public void ClearAndHide()
    {
        foreach (var child in _pluginPropsContent.GetChildren())
        {
            _pluginPropsContent.RemoveChild(child);
            child.QueueFree();
        }
        Visible = false;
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
            if (SuppressEvents || Project is null)
                return;

            History.Execute(new RemovePluginPropertyCommand(
                Project,
                registered.PluginId,
                target.TargetKind,
                target.TargetId,
                def.Id));
            Context.NotifyPluginPropertyChanged(registered.PluginId, target, def.Id, def.DefaultValue);
            Context.RequestRefresh();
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
            if (SuppressEvents || Project is null)
                return;

            History.Execute(new SetPluginPropertyCommand(
                Project,
                pluginId,
                target.TargetKind,
                target.TargetId,
                propId,
                newValue));
            Context.NotifyPluginPropertyChanged(pluginId, target, propId, newValue);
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
