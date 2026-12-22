using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using ModularRender.App.UI;
using ModularRender.Core.Plugins;

namespace ModularRender.App.Plugins;

/// <summary>
/// Theme-aware Godot <see cref="Control"/> renderer for engine-agnostic plugin <see cref="PluginPanelViewModel"/>s.
/// Renders headings, labels, separators, text/number/slider/checkbox/dropdown/color fields, buttons,
/// status badges, and log output views using Modular Render's active workspace theme.
/// </summary>
public sealed partial class PluginDeclarativePanelView : PanelContainer
{
    private readonly string _pluginId;
    private readonly string _panelId;
    private readonly Func<IReadOnlyDictionary<string, string>, PluginPanelViewModel?> _viewModelProvider;
    private readonly Action<string, string?, IReadOnlyDictionary<string, string>> _onWidgetChanged;
    private readonly Action<string, IReadOnlyDictionary<string, string>> _onActionRequested;

    private readonly VBoxContainer _widgetsHost;
    private readonly Label _statusLabel;
    private readonly Dictionary<string, string> _widgetValues = new(StringComparer.Ordinal);
    private bool _suppressEvents;

    public PluginDeclarativePanelView(
        string pluginId,
        string panelId,
        Func<IReadOnlyDictionary<string, string>, PluginPanelViewModel?> viewModelProvider,
        Action<string, string?, IReadOnlyDictionary<string, string>> onWidgetChanged,
        Action<string, IReadOnlyDictionary<string, string>> onActionRequested)
    {
        _pluginId = pluginId ?? throw new ArgumentNullException(nameof(pluginId));
        _panelId = panelId ?? throw new ArgumentNullException(nameof(panelId));
        _viewModelProvider = viewModelProvider ?? throw new ArgumentNullException(nameof(viewModelProvider));
        _onWidgetChanged = onWidgetChanged ?? throw new ArgumentNullException(nameof(onWidgetChanged));
        _onActionRequested = onActionRequested ?? throw new ArgumentNullException(nameof(onActionRequested));

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var outerVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        outerVBox.AddThemeConstantOverride("separation", 6);
        AddChild(outerVBox);

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        outerVBox.AddChild(scroll);

        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        margin.AddThemeConstantOverride("margin_left", 8);
        margin.AddThemeConstantOverride("margin_right", 8);
        margin.AddThemeConstantOverride("margin_top", 8);
        margin.AddThemeConstantOverride("margin_bottom", 8);
        scroll.AddChild(margin);

        _widgetsHost = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _widgetsHost.AddThemeConstantOverride("separation", 8);
        margin.AddChild(_widgetsHost);

        _statusLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            Visible = false
        };
        _statusLabel.AddThemeFontSizeOverride("font_size", 11);
        outerVBox.AddChild(_statusLabel);
    }

    public string PluginId => _pluginId;
    public string PanelId => _panelId;
    public IReadOnlyDictionary<string, string> WidgetValues => _widgetValues;

    public override void _EnterTree()
    {
        WorkspaceThemeManager.ThemeChanged += OnThemeChanged;
        RefreshView();
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(WorkspaceThemePalette _) => RefreshView();

    public void RefreshView()
    {
        // Avoid tearing down a text input while the user is actively typing in this panel.
        var focus = GetViewport()?.GuiGetFocusOwner();
        if (focus is LineEdit or TextEdit && IsAncestorOf(focus))
            return;

        _suppressEvents = true;
        try
        {
            foreach (var child in _widgetsHost.GetChildren())
            {
                _widgetsHost.RemoveChild(child);
                child.QueueFree();
            }

            var vm = _viewModelProvider(_widgetValues);
            if (vm is null)
            {
                _statusLabel.Visible = false;
                _widgetsHost.AddChild(new Label
                {
                    Text = Loc.T("plugins.panel_unavailable"),
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
                });
                return;
            }

            foreach (var widget in vm.Widgets)
            {
                if (widget.Value is not null && !_widgetValues.ContainsKey(widget.Id))
                    _widgetValues[widget.Id] = widget.Value;

                var control = BuildWidgetControl(widget, vm);
                if (control is not null)
                    _widgetsHost.AddChild(control);
            }

            if (!string.IsNullOrWhiteSpace(vm.StatusText))
            {
                _statusLabel.Text = vm.StatusText;
                _statusLabel.Visible = true;
            }
            else
            {
                _statusLabel.Visible = false;
            }
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private Control? BuildWidgetControl(PluginWidgetDefinition widget, PluginPanelViewModel vm)
    {
        var currentVal = _widgetValues.TryGetValue(widget.Id, out var stored)
            ? stored
            : widget.Value ?? string.Empty;

        switch (widget.Kind)
        {
            case PluginWidgetKind.Heading:
            {
                var lbl = new Label
                {
                    Text = widget.Label,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
                };
                lbl.AddThemeFontSizeOverride("font_size", 14);
                return lbl;
            }

            case PluginWidgetKind.Label:
            {
                var lbl = new Label
                {
                    Text = widget.Label,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
                };
                return lbl;
            }

            case PluginWidgetKind.Separator:
                return new HSeparator();

            case PluginWidgetKind.StatusBadge:
            {
                var palette = WorkspaceThemeManager.CurrentPalette;
                var panel = new PanelContainer
                {
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
                };
                var lbl = new Label
                {
                    Text = string.IsNullOrWhiteSpace(currentVal) ? widget.Label : $"{widget.Label}: {currentVal}",
                    AutowrapMode = TextServer.AutowrapMode.WordSmart
                };
                var toneColor = (widget.Tone ?? string.Empty).ToLowerInvariant() switch
                {
                    "accent" => palette.AccentPrimary,
                    "success" => palette.SeveritySuccess,
                    "warning" => palette.SeverityWarning,
                    "danger" or "error" => palette.SeverityError,
                    _ => palette.TextPrimary
                };
                lbl.AddThemeColorOverride("font_color", toneColor);
                panel.AddChild(lbl);
                return panel;
            }

            case PluginWidgetKind.TextInput:
            {
                var edit = new LineEdit
                {
                    Text = currentVal,
                    PlaceholderText = widget.Description ?? string.Empty,
                    Editable = !widget.ReadOnly,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                var wid = widget.Id;
                edit.TextChanged += text => EmitWidgetValue(wid, text);
                return WrapField(widget.Label, widget.Description, edit);
            }

            case PluginWidgetKind.MultilineText:
            {
                var edit = new TextEdit
                {
                    Text = currentVal,
                    PlaceholderText = widget.Description ?? string.Empty,
                    Editable = !widget.ReadOnly,
                    CustomMinimumSize = new Vector2(0, 72),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                var wid = widget.Id;
                edit.TextChanged += () => EmitWidgetValue(wid, edit.Text);
                return WrapField(widget.Label, widget.Description, edit);
            }

            case PluginWidgetKind.Number:
            {
                double.TryParse(currentVal, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed);
                var spin = new SpinBox
                {
                    MinValue = widget.Min,
                    MaxValue = widget.Max,
                    Step = widget.Step <= 0f ? 0.1f : widget.Step,
                    Value = Math.Clamp(parsed, widget.Min, widget.Max),
                    Editable = !widget.ReadOnly,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                var wid = widget.Id;
                spin.ValueChanged += v => EmitWidgetValue(wid, v.ToString(CultureInfo.InvariantCulture));
                return WrapField(widget.Label, widget.Description, spin);
            }

            case PluginWidgetKind.Slider:
            {
                double.TryParse(currentVal, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed);
                var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                row.AddThemeConstantOverride("separation", 6);
                var slider = new HSlider
                {
                    MinValue = widget.Min,
                    MaxValue = widget.Max,
                    Step = widget.Step <= 0f ? 0.1f : widget.Step,
                    Value = Math.Clamp(parsed, widget.Min, widget.Max),
                    Editable = !widget.ReadOnly,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                var valLbl = new Label
                {
                    Text = slider.Value.ToString("0.##", CultureInfo.InvariantCulture),
                    CustomMinimumSize = new Vector2(44, 0),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
                };
                var wid = widget.Id;
                slider.ValueChanged += v =>
                {
                    valLbl.Text = v.ToString("0.##", CultureInfo.InvariantCulture);
                    EmitWidgetValue(wid, v.ToString(CultureInfo.InvariantCulture));
                };
                row.AddChild(slider);
                row.AddChild(valLbl);
                return WrapField(widget.Label, widget.Description, row);
            }

            case PluginWidgetKind.Checkbox:
            {
                var isChecked = bool.TryParse(currentVal, out var b) && b;
                var check = new CheckBox
                {
                    Text = widget.Label,
                    ButtonPressed = isChecked,
                    Disabled = widget.ReadOnly,
                    TooltipText = widget.Description ?? string.Empty
                };
                var wid = widget.Id;
                check.Toggled += pressed => EmitWidgetValue(wid, pressed ? "true" : "false");
                return check;
            }

            case PluginWidgetKind.Dropdown:
            {
                var opt = new OptionButton
                {
                    Disabled = widget.ReadOnly,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                var selectedIdx = 0;
                for (var i = 0; i < widget.Options.Count; i++)
                {
                    opt.AddItem(widget.Options[i], i);
                    if (string.Equals(widget.Options[i], currentVal, StringComparison.Ordinal))
                        selectedIdx = i;
                }

                if (widget.Options.Count > 0)
                    opt.Selected = selectedIdx;

                var wid = widget.Id;
                var options = widget.Options;
                opt.ItemSelected += idx =>
                {
                    if (idx >= 0 && idx < options.Count)
                        EmitWidgetValue(wid, options[(int)idx]);
                };
                return WrapField(widget.Label, widget.Description, opt);
            }

            case PluginWidgetKind.Color:
            {
                var color = Color.FromHtml(string.IsNullOrWhiteSpace(currentVal) ? "#ffffff" : currentVal);
                var picker = new ColorPickerButton
                {
                    Color = color,
                    Disabled = widget.ReadOnly,
                    CustomMinimumSize = new Vector2(0, 28),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                var wid = widget.Id;
                picker.ColorChanged += c => EmitWidgetValue(wid, "#" + c.ToHtml(includeAlpha: true));
                return WrapField(widget.Label, widget.Description, picker);
            }

            case PluginWidgetKind.Button:
            {
                var btn = new Button
                {
                    Text = widget.Label,
                    TooltipText = widget.Description ?? string.Empty,
                    Disabled = widget.ReadOnly || string.IsNullOrWhiteSpace(widget.ActionId),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                if (!string.IsNullOrWhiteSpace(widget.ActionId))
                {
                    var actionId = widget.ActionId;
                    btn.Pressed += () => _onActionRequested(actionId, _widgetValues);
                }

                return btn;
            }

            case PluginWidgetKind.LogView:
            {
                var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                box.AddThemeConstantOverride("separation", 4);
                if (!string.IsNullOrWhiteSpace(widget.Label))
                {
                    box.AddChild(new Label
                    {
                        Text = widget.Label,
                        ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
                    });
                }

                var logEdit = new TextEdit
                {
                    Text = vm.LogLines.Count > 0 ? string.Join('\n', vm.LogLines) : Loc.T("plugins.log_empty"),
                    Editable = false,
                    CustomMinimumSize = new Vector2(0, 110),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                box.AddChild(logEdit);
                return box;
            }

            default:
                return null;
        }
    }

    private void EmitWidgetValue(string widgetId, string value)
    {
        if (_suppressEvents)
            return;

        _widgetValues[widgetId] = value;
        _onWidgetChanged(widgetId, value, _widgetValues);
    }

    private static VBoxContainer WrapField(string label, string? description, Control editor)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 3);
        if (!string.IsNullOrWhiteSpace(label))
        {
            box.AddChild(new Label
            {
                Text = label,
                TooltipText = description ?? string.Empty,
                ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
            });
        }

        box.AddChild(editor);
        return box;
    }
}
