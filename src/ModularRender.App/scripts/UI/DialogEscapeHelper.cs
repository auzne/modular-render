using System;
using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// Attaches consistent <c>Escape</c>-to-close behavior to any Godot <see cref="Window"/>,
/// <see cref="AcceptDialog"/>, <see cref="ConfirmationDialog"/>, or <see cref="FileDialog"/>
/// without hijacking <c>Escape</c> from nested popups, dropdowns, or child dialogs.
/// </summary>
public static partial class DialogEscapeHelper
{
    private const string HandlerNodeName = "__DialogEscapeHandler";

    /// <summary>
    /// Attaches an <c>Escape</c>-to-close listener to <paramref name="window"/>.
    /// Calling this multiple times on the same window updates the optional <paramref name="canClose"/> predicate.
    /// </summary>
    public static void Attach(Window window, Func<bool>? canClose = null)
    {
        ArgumentNullException.ThrowIfNull(window);

        var existing = window.GetNodeOrNull<DialogEscapeHandlerNode>(HandlerNodeName);
        if (existing is not null)
        {
            existing.CanClose = canClose;
            return;
        }

        var handler = new DialogEscapeHandlerNode(window, canClose)
        {
            Name = HandlerNodeName
        };
        window.AddChild(handler);
    }

    /// <summary>
    /// Returns <see langword="true"/> when any descendant <see cref="Window"/> (including
    /// <see cref="PopupMenu"/>, <see cref="PopupPanel"/>, <see cref="FileDialog"/>, or nested modals)
    /// under <paramref name="root"/> is currently visible.
    /// </summary>
    public static bool HasVisibleChildWindow(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            if (child is Window win && win.Visible)
                return true;

            if (child.GetChildCount() > 0 && HasVisibleChildWindow(child))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Attempts to close the deepest / topmost visible dialog <see cref="Window"/> under <paramref name="root"/>
    /// (excluding transient <see cref="Popup"/> tooltips/menus, which handle <c>Escape</c> themselves).
    /// Useful as a fallback when a non-exclusive floating dialog is open while the main window has focus.
    /// </summary>
    public static bool TryCloseTopmostVisibleDialog(Node root)
    {
        var topmost = FindDeepestVisibleDialog(root);
        if (topmost is null)
            return false;

        RequestClose(topmost);
        return true;
    }

    internal static void RequestClose(Window window)
    {
        if (!GodotObject.IsInstanceValid(window) || !window.Visible)
            return;

        if (window is AcceptDialog acceptDialog)
        {
            acceptDialog.Hide();
            acceptDialog.EmitSignal(AcceptDialog.SignalName.Canceled);
            return;
        }

        window.EmitSignal(Window.SignalName.CloseRequested);
    }

    private static Window? FindDeepestVisibleDialog(Node root)
    {
        Window? found = null;
        foreach (var child in root.GetChildren())
        {
            if (child.GetChildCount() > 0)
            {
                var nested = FindDeepestVisibleDialog(child);
                if (nested is not null)
                    found = nested;
            }

            if (child is Window win && win.Visible && win is not Popup)
            {
                if (!HasVisibleChildWindow(win))
                    found = win;
            }
        }

        return found;
    }

    private sealed partial class DialogEscapeHandlerNode : Node
    {
        private readonly Window _window;

        public DialogEscapeHandlerNode()
        {
            _window = null!;
        }

        public DialogEscapeHandlerNode(Window window, Func<bool>? canClose)
        {
            _window = window;
            CanClose = canClose;
            ProcessMode = ProcessModeEnum.Always;
        }

        public Func<bool>? CanClose { get; set; }

        public override void _Input(InputEvent @event)
        {
            if (_window is null || !GodotObject.IsInstanceValid(_window) || !_window.Visible)
                return;

            if (@event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } key)
                return;

            if (key.CtrlPressed || key.AltPressed || key.ShiftPressed || key.MetaPressed)
                return;

            // Never close the parent window while a child PopupMenu, OptionButton dropdown,
            // ColorPicker popup, FileDialog, or confirmation dialog is open on top of it.
            if (HasVisibleChildWindow(_window))
                return;

            if (CanClose is not null && !CanClose())
                return;

            _window.SetInputAsHandled();
            RequestClose(_window);
        }
    }
}
