using System;
using Godot;
using ModularRender.App.UI;

namespace ModularRender.App.Plugins;

/// <summary>
/// Non-blocking, theme-aware floating tool window hosting a plugin's <c>FloatingWindow</c> panel.
/// </summary>
public sealed partial class PluginToolWindow : Window
{
    private readonly PanelContainer _rootPanel;

    public PluginToolWindow(
        string fullPanelId,
        string title,
        Control content,
        Vector2I defaultSize)
    {
        FullPanelId = fullPanelId ?? throw new ArgumentNullException(nameof(fullPanelId));
        ArgumentNullException.ThrowIfNull(content);

        Title = title;
        Size = new Vector2I(Math.Max(260, defaultSize.X), Math.Max(200, defaultSize.Y));
        MinSize = new Vector2I(240, 180);
        WrapControls = false;
        Exclusive = false;
        Transient = false;
        Visible = false;

        CloseRequested += Hide;
        DialogEscapeHelper.Attach(this);

        _rootPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _rootPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_rootPanel);

        content.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        content.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _rootPanel.AddChild(content);
    }

    public string FullPanelId { get; }

    public override void _EnterTree()
    {
        WorkspaceThemeManager.ThemeChanged += OnThemeChanged;
        ApplyCurrentTheme();
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(WorkspaceThemePalette _) => ApplyCurrentTheme();

    private void ApplyCurrentTheme()
    {
        Theme = WorkspaceThemeManager.CurrentTheme;
    }

    public void ShowAndFocus()
    {
        ApplyCurrentTheme();
        if (!Visible)
            PopupCentered();
        else
            GrabFocus();
    }
}
