using System;
using System.Collections.Generic;
using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// Manages Chrome-style integrated window chrome (borderless native window, interactive OS drag &amp; edge
/// resizing via Godot 4's <see cref="DisplayServer.WindowStartDrag"/> / <see cref="DisplayServer.WindowStartResize"/>,
/// taskbar-safe maximize/restore, 1px outer frame border, and theme-matched Minimize/Maximize/Close buttons).
/// Safely becomes a no-op in headless/CLI runs and supports live toggling back to OS decorations from Settings.
/// </summary>
public sealed partial class WindowChromeController : Control
{
    private const float EdgeThickness = 5f;
    private const float TopEdgeThickness = 4f;
    private const float TopCornerSize = 6f;
    private const float BottomCornerSize = 10f;

    private sealed class WindowButtonGroup
    {
        public required Control Root { get; init; }
        public required Button MinimizeButton { get; init; }
        public required Button MaximizeButton { get; init; }
        public required Button CloseButton { get; init; }
    }

    private readonly bool _isHeadless;
    private readonly bool _isWindows;
    private readonly List<WindowButtonGroup> _buttonGroups = [];
    private readonly List<Control> _resizeHandles = [];

    private bool _integratedEnabled;
    private bool _isCustomMaximizedWindows;
    private Rect2I _savedWindowedRect;
    private bool _lastKnownMaximized;
    private bool _isViewerFullscreen;
    private DisplayServer.WindowMode _savedWindowModeBeforeFullscreen = DisplayServer.WindowMode.Windowed;
    private bool _savedCustomMaximizedBeforeFullscreen;
    private Rect2I _savedRectBeforeFullscreen;

    public WindowChromeController()
    {
        Name = "WindowChromeController";
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
        _isWindows = string.Equals(OS.GetName(), "Windows", StringComparison.OrdinalIgnoreCase);

        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        ZIndex = 100;

        BuildResizeHandles();
    }

    public event Action? CloseRequested;

    public bool IsIntegratedChromeEnabled => _integratedEnabled && !_isHeadless;

    public override void _EnterTree()
    {
        WorkspaceThemeManager.ThemeChanged += OnThemeChanged;
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= OnThemeChanged;
    }

    public override void _Process(double delta)
    {
        if (!IsIntegratedChromeEnabled)
            return;

        var maximized = QueryIsMaximizedOrFullscreen();
        if (maximized != _lastKnownMaximized)
        {
            _lastKnownMaximized = maximized;
            SyncMaximizeStateVisuals();
        }
    }

    public override void _Draw()
    {
        if (!IsIntegratedChromeEnabled || _lastKnownMaximized)
            return;

        var p = WorkspaceThemeManager.CurrentPalette;
        var rect = new Rect2(new Vector2(0.5f, 0.5f), new Vector2(MathF.Max(0f, Size.X - 1f), MathF.Max(0f, Size.Y - 1f)));
        DrawRect(rect, p.BorderStrong, filled: false, width: 1f);
    }

    public void SetIntegratedChromeEnabled(bool enabled)
    {
        if (_isHeadless)
        {
            _integratedEnabled = false;
            UpdateControlsVisibility();
            return;
        }

        if (_integratedEnabled == enabled)
        {
            UpdateControlsVisibility();
            return;
        }

        if (!enabled && _isCustomMaximizedWindows)
            RestoreWindowsCustomMaximize();

        _integratedEnabled = enabled;

        try
        {
            DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, enabled);
        }
        catch (Exception)
        {
            // Ignore window flag failures on restricted display servers.
        }

        _lastKnownMaximized = QueryIsMaximizedOrFullscreen();
        UpdateControlsVisibility();
        SyncMaximizeStateVisuals();
        QueueRedraw();
    }

    /// <summary>
    /// Builds a sleek, theme-matched Minimize / Maximize-Restore / Close button strip that automatically
    /// hides when native OS window decorations are enabled and syncs its Maximize/Restore glyph live.
    /// </summary>
    public Control CreateWindowButtonsContainer(bool includeLeadingSeparator = false)
    {
        var root = new HBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            Visible = IsIntegratedChromeEnabled
        };
        root.AddThemeConstantOverride("separation", 2);

        if (includeLeadingSeparator)
        {
            var sep = new VSeparator { MouseFilter = MouseFilterEnum.Ignore };
            root.AddChild(sep);
        }

        var minBtn = new Button
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.WindowControlButton,
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.WindowMinimize, Colors.White, 13),
            CustomMinimumSize = new Vector2(32f, 26f),
            FocusMode = FocusModeEnum.None,
            TooltipText = Loc.T("window.minimize")
        };
        minBtn.Pressed += MinimizeWindow;
        root.AddChild(minBtn);

        var maxBtn = new Button
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.WindowControlButton,
            Icon = WorkspaceIcons.Get(
                _lastKnownMaximized ? WorkspaceIconKind.WindowRestore : WorkspaceIconKind.WindowMaximize,
                Colors.White,
                13),
            CustomMinimumSize = new Vector2(32f, 26f),
            FocusMode = FocusModeEnum.None,
            TooltipText = Loc.T(_lastKnownMaximized ? "window.restore" : "window.maximize")
        };
        maxBtn.Pressed += ToggleMaximizeRestore;
        root.AddChild(maxBtn);

        var closeBtn = new Button
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.WindowCloseButton,
            Icon = WorkspaceIcons.Get(WorkspaceIconKind.WindowClose, Colors.White, 13),
            CustomMinimumSize = new Vector2(34f, 26f),
            FocusMode = FocusModeEnum.None,
            TooltipText = Loc.T("window.close")
        };
        closeBtn.Pressed += () => CloseRequested?.Invoke();
        root.AddChild(closeBtn);

        _buttonGroups.Add(new WindowButtonGroup
        {
            Root = root,
            MinimizeButton = minBtn,
            MaximizeButton = maxBtn,
            CloseButton = closeBtn
        });

        return root;
    }

    /// <summary>
    /// Makes any non-interactive area of <paramref name="surface"/> act as a native window title bar:
    /// LMB drag initiates OS window dragging and LMB double-click toggles Maximize / Restore.
    /// </summary>
    public void AttachDragSurface(Control surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        surface.GuiInput += @event =>
        {
            if (!IsIntegratedChromeEnabled)
                return;

            if (@event is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb)
                return;

            if (mb.DoubleClick)
            {
                ToggleMaximizeRestore();
                surface.AcceptEvent();
                return;
            }

            StartWindowDrag(mb.GlobalPosition);
            surface.AcceptEvent();
        };
    }

    /// <summary>
    /// Creates a slim transparent header strip with drag support and top-right window controls for
    /// full-screen overlays (Project Launcher, Settings) so window controls remain reachable everywhere.
    /// </summary>
    public Control CreateOverlayChromeStrip()
    {
        var strip = new HBoxContainer
        {
            Name = "OverlayWindowChromeStrip",
            MouseFilter = MouseFilterEnum.Stop,
            Visible = IsIntegratedChromeEnabled
        };
        strip.SetAnchorsPreset(LayoutPreset.TopWide);
        strip.OffsetLeft = 8f;
        strip.OffsetTop = 5f;
        strip.OffsetRight = -8f;
        strip.OffsetBottom = 35f;
        strip.AddThemeConstantOverride("separation", 4);

        var dragSpacer = new Control
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Pass
        };
        strip.AddChild(dragSpacer);
        AttachDragSurface(strip);
        AttachDragSurface(dragSpacer);

        var buttons = CreateWindowButtonsContainer(includeLeadingSeparator: false);
        strip.AddChild(buttons);

        // Keep the entire strip synced with integrated chrome visibility
        _overlayStrips.Add(strip);
        return strip;
    }

    private readonly List<Control> _overlayStrips = [];

    private void MinimizeWindow()
    {
        if (_isHeadless)
            return;

        try
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Minimized);
        }
        catch (Exception)
        {
            // Ignore in restricted display servers.
        }
    }

    /// <summary>
    /// Enters or exits OS fullscreen mode while preserving the exact prior windowed/maximized
    /// state (including Windows borderless taskbar-safe maximize state) so exiting returns cleanly.
    /// </summary>
    public void SetWindowFullscreen(bool enabled)
    {
        if (_isHeadless || _isViewerFullscreen == enabled)
            return;

        _isViewerFullscreen = enabled;

        try
        {
            if (enabled)
            {
                _savedWindowModeBeforeFullscreen = DisplayServer.WindowGetMode();
                _savedCustomMaximizedBeforeFullscreen = _isWindows && _isCustomMaximizedWindows;
                if (_savedCustomMaximizedBeforeFullscreen)
                {
                    _savedRectBeforeFullscreen = _savedWindowedRect;
                }
                else
                {
                    _savedRectBeforeFullscreen = new Rect2I(
                        DisplayServer.WindowGetPosition(),
                        DisplayServer.WindowGetSize());
                }

                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
            }
            else
            {
                if (_savedCustomMaximizedBeforeFullscreen && _integratedEnabled)
                {
                    DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                    DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, true);
                    _savedWindowedRect = _savedRectBeforeFullscreen;
                    var screen = DisplayServer.WindowGetCurrentScreen();
                    var usable = DisplayServer.ScreenGetUsableRect(screen);
                    if (usable.Size.X > 200 && usable.Size.Y > 200)
                    {
                        DisplayServer.WindowSetPosition(usable.Position);
                        DisplayServer.WindowSetSize(usable.Size);
                        _isCustomMaximizedWindows = true;
                    }
                }
                else
                {
                    var restoreMode = _savedWindowModeBeforeFullscreen is DisplayServer.WindowMode.Fullscreen or DisplayServer.WindowMode.ExclusiveFullscreen
                        ? DisplayServer.WindowMode.Maximized
                        : _savedWindowModeBeforeFullscreen;
                    DisplayServer.WindowSetMode(restoreMode);
                    if (_integratedEnabled)
                        DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, true);
                    if (restoreMode == DisplayServer.WindowMode.Windowed &&
                        _savedRectBeforeFullscreen.Size.X > 200 &&
                        _savedRectBeforeFullscreen.Size.Y > 200)
                    {
                        DisplayServer.WindowSetPosition(_savedRectBeforeFullscreen.Position);
                        DisplayServer.WindowSetSize(_savedRectBeforeFullscreen.Size);
                    }
                }
            }
        }
        catch (Exception)
        {
            // Ignore in restricted display servers.
        }

        _lastKnownMaximized = QueryIsMaximizedOrFullscreen();
        SyncMaximizeStateVisuals();
        QueueRedraw();
    }

    public void ToggleMaximizeRestore()
    {
        if (_isHeadless)
            return;

        try
        {
            if (_isWindows && _integratedEnabled)
            {
                if (_isCustomMaximizedWindows)
                {
                    RestoreWindowsCustomMaximize();
                }
                else
                {
                    var pos = DisplayServer.WindowGetPosition();
                    var size = DisplayServer.WindowGetSize();
                    _savedWindowedRect = new Rect2I(pos, size);
                    var screen = DisplayServer.WindowGetCurrentScreen();
                    var usable = DisplayServer.ScreenGetUsableRect(screen);
                    if (usable.Size.X > 200 && usable.Size.Y > 200)
                    {
                        DisplayServer.WindowSetPosition(usable.Position);
                        DisplayServer.WindowSetSize(usable.Size);
                        _isCustomMaximizedWindows = true;
                    }
                    else
                    {
                        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Maximized);
                    }
                }
            }
            else
            {
                var mode = DisplayServer.WindowGetMode();
                DisplayServer.WindowSetMode(
                    mode is DisplayServer.WindowMode.Maximized or DisplayServer.WindowMode.Fullscreen or DisplayServer.WindowMode.ExclusiveFullscreen
                        ? DisplayServer.WindowMode.Windowed
                        : DisplayServer.WindowMode.Maximized);
            }
        }
        catch (Exception)
        {
            // Ignore in restricted display servers.
        }

        _lastKnownMaximized = QueryIsMaximizedOrFullscreen();
        SyncMaximizeStateVisuals();
    }

    private void StartWindowDrag(Vector2 clickPositionInWindow)
    {
        if (_isHeadless)
            return;

        try
        {
            if (_isWindows && _isCustomMaximizedWindows)
            {
                var oldWidth = MathF.Max(1f, Size.X);
                var ratioX = Math.Clamp(clickPositionInWindow.X / oldWidth, 0.1f, 0.9f);
                var mouseScreen = DisplayServer.MouseGetPosition();
                RestoreWindowsCustomMaximize();
                var restoredW = Math.Max(400, _savedWindowedRect.Size.X);
                var targetX = mouseScreen.X - (int)MathF.Round(restoredW * ratioX);
                var targetY = mouseScreen.Y - (int)MathF.Round(Math.Clamp(clickPositionInWindow.Y, 6f, 28f));
                DisplayServer.WindowSetPosition(new Vector2I(targetX, targetY));
            }

            DisplayServer.WindowStartDrag();
        }
        catch (Exception)
        {
            // Ignore in restricted display servers.
        }
    }

    private void RestoreWindowsCustomMaximize()
    {
        _isCustomMaximizedWindows = false;
        if (_savedWindowedRect.Size.X > 200 && _savedWindowedRect.Size.Y > 200)
        {
            DisplayServer.WindowSetPosition(_savedWindowedRect.Position);
            DisplayServer.WindowSetSize(_savedWindowedRect.Size);
        }
    }

    private bool QueryIsMaximizedOrFullscreen()
    {
        if (_isHeadless)
            return false;

        if (_isWindows && _isCustomMaximizedWindows)
            return true;

        try
        {
            var mode = DisplayServer.WindowGetMode();
            return mode is DisplayServer.WindowMode.Maximized
                or DisplayServer.WindowMode.Fullscreen
                or DisplayServer.WindowMode.ExclusiveFullscreen;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void OnThemeChanged(WorkspaceThemePalette _)
    {
        QueueRedraw();
    }

    private void UpdateControlsVisibility()
    {
        var visible = IsIntegratedChromeEnabled;
        foreach (var group in _buttonGroups)
        {
            if (IsInstanceValid(group.Root))
                group.Root.Visible = visible;
        }

        foreach (var strip in _overlayStrips)
        {
            if (IsInstanceValid(strip))
                strip.Visible = visible;
        }

        UpdateResizeHandlesVisibility();
    }

    private void SyncMaximizeStateVisuals()
    {
        var icon = WorkspaceIcons.Get(
            _lastKnownMaximized ? WorkspaceIconKind.WindowRestore : WorkspaceIconKind.WindowMaximize,
            Colors.White,
            13);
        var tooltip = Loc.T(_lastKnownMaximized ? "window.restore" : "window.maximize");

        foreach (var group in _buttonGroups)
        {
            if (IsInstanceValid(group.MaximizeButton))
            {
                group.MaximizeButton.Icon = icon;
                group.MaximizeButton.TooltipText = tooltip;
            }
        }

        UpdateResizeHandlesVisibility();
        QueueRedraw();
    }

    private void UpdateResizeHandlesVisibility()
    {
        var showHandles = IsIntegratedChromeEnabled && !_lastKnownMaximized;
        foreach (var handle in _resizeHandles)
        {
            if (IsInstanceValid(handle))
                handle.Visible = showHandles;
        }
    }

    private void BuildResizeHandles()
    {
        // Edges first, corners on top so diagonal resize grabs cleanly without overlapping TopBar buttons.
        AddResizeStrip("ResizeLeft", DisplayServer.WindowResizeEdge.Left, CursorShape.Hsize,
            anchorLeft: 0f, anchorTop: 0f, anchorRight: 0f, anchorBottom: 1f,
            offLeft: 0f, offTop: TopCornerSize, offRight: EdgeThickness, offBottom: -BottomCornerSize);

        AddResizeStrip("ResizeRight", DisplayServer.WindowResizeEdge.Right, CursorShape.Hsize,
            anchorLeft: 1f, anchorTop: 0f, anchorRight: 1f, anchorBottom: 1f,
            offLeft: -EdgeThickness, offTop: TopCornerSize, offRight: 0f, offBottom: -BottomCornerSize);

        AddResizeStrip("ResizeTop", DisplayServer.WindowResizeEdge.Top, CursorShape.Vsize,
            anchorLeft: 0f, anchorTop: 0f, anchorRight: 1f, anchorBottom: 0f,
            offLeft: TopCornerSize, offTop: 0f, offRight: -TopCornerSize, offBottom: TopEdgeThickness);

        AddResizeStrip("ResizeBottom", DisplayServer.WindowResizeEdge.Bottom, CursorShape.Vsize,
            anchorLeft: 0f, anchorTop: 1f, anchorRight: 1f, anchorBottom: 1f,
            offLeft: BottomCornerSize, offTop: -EdgeThickness, offRight: -BottomCornerSize, offBottom: 0f);

        AddResizeStrip("ResizeTopLeft", DisplayServer.WindowResizeEdge.TopLeft, CursorShape.Fdiagsize,
            anchorLeft: 0f, anchorTop: 0f, anchorRight: 0f, anchorBottom: 0f,
            offLeft: 0f, offTop: 0f, offRight: TopCornerSize, offBottom: TopCornerSize);

        AddResizeStrip("ResizeTopRight", DisplayServer.WindowResizeEdge.TopRight, CursorShape.Bdiagsize,
            anchorLeft: 1f, anchorTop: 0f, anchorRight: 1f, anchorBottom: 0f,
            offLeft: -TopCornerSize, offTop: 0f, offRight: 0f, offBottom: TopCornerSize);

        AddResizeStrip("ResizeBottomLeft", DisplayServer.WindowResizeEdge.BottomLeft, CursorShape.Bdiagsize,
            anchorLeft: 0f, anchorTop: 1f, anchorRight: 0f, anchorBottom: 1f,
            offLeft: 0f, offTop: -BottomCornerSize, offRight: BottomCornerSize, offBottom: 0f);

        AddResizeStrip("ResizeBottomRight", DisplayServer.WindowResizeEdge.BottomRight, CursorShape.Fdiagsize,
            anchorLeft: 1f, anchorTop: 1f, anchorRight: 1f, anchorBottom: 1f,
            offLeft: -BottomCornerSize, offTop: -BottomCornerSize, offRight: 0f, offBottom: 0f);
    }

    private void AddResizeStrip(
        string name,
        DisplayServer.WindowResizeEdge edge,
        CursorShape cursor,
        float anchorLeft,
        float anchorTop,
        float anchorRight,
        float anchorBottom,
        float offLeft,
        float offTop,
        float offRight,
        float offBottom)
    {
        var strip = new Control
        {
            Name = name,
            AnchorLeft = anchorLeft,
            AnchorTop = anchorTop,
            AnchorRight = anchorRight,
            AnchorBottom = anchorBottom,
            OffsetLeft = offLeft,
            OffsetTop = offTop,
            OffsetRight = offRight,
            OffsetBottom = offBottom,
            MouseFilter = MouseFilterEnum.Stop,
            MouseDefaultCursorShape = cursor,
            Visible = false
        };
        strip.GuiInput += @event =>
        {
            if (!IsIntegratedChromeEnabled || _lastKnownMaximized)
                return;

            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
            {
                try
                {
                    DisplayServer.WindowStartResize(edge);
                }
                catch (Exception)
                {
                    // Ignore in restricted display servers.
                }

                strip.AcceptEvent();
            }
        };
        AddChild(strip);
        _resizeHandles.Add(strip);
    }
}
