using System;
using Godot;
using ModularRender.Core.Settings;

namespace ModularRender.App.UI;

/// <summary>
/// Converts Godot <see cref="InputEventKey"/> events into engine-agnostic <see cref="KeyBinding"/> chords
/// and formats display labels using platform conventions (<c>Cmd</c> on macOS, <c>Ctrl</c> on Linux/Windows).
/// </summary>
public static class GodotKeyBindingHelper
{
    private static readonly bool IsMacOs =
        string.Equals(OS.GetName(), "macOS", StringComparison.OrdinalIgnoreCase);

    public static bool UseMacLabels => IsMacOs;

    public static string FormatDisplay(KeyBinding binding) => binding.FormatDisplay(IsMacOs);

    public static string FormatAction(KeyboardShortcutMap shortcuts, string actionId) =>
        shortcuts.FormatBinding(actionId, IsMacOs);

    /// <summary>
    /// Appends a formatted shortcut hint (<c>"  [Ctrl+S]"</c>) to a menu label if the action is bound.
    /// </summary>
    public static string AppendMenuShortcut(string baseLabel, KeyboardShortcutMap shortcuts, string actionId)
    {
        var display = FormatAction(shortcuts, actionId);
        return string.IsNullOrEmpty(display) ? baseLabel : $"{baseLabel}  [{display}]";
    }

    /// <summary>
    /// Converts a pressed <see cref="InputEventKey"/> into a normalized <see cref="KeyBinding"/>.
    /// Returns <c>false</c> for standalone modifier keys or unsupported keys.
    /// </summary>
    public static bool TryFromKeyEvent(InputEventKey keyEvent, out KeyBinding binding)
    {
        binding = KeyBinding.None;
        if (keyEvent is null)
            return false;

        var key = keyEvent.Keycode != Key.None ? keyEvent.Keycode : keyEvent.PhysicalKeycode;
        if (IsModifierOnlyKey(key))
            return false;

        var canonical = MapGodotKeyToCanonical(key);
        if (canonical is null && keyEvent.PhysicalKeycode != Key.None && keyEvent.PhysicalKeycode != key)
            canonical = MapGodotKeyToCanonical(keyEvent.PhysicalKeycode);

        if (canonical is null)
            return false;

        binding = new KeyBinding(
            Key: canonical,
            Primary: keyEvent.IsCommandOrControlPressed(),
            Shift: keyEvent.ShiftPressed,
            Alt: keyEvent.AltPressed);
        return true;
    }

    public static bool IsModifierOnlyKey(Key key) => key is
        Key.None or
        Key.Ctrl or
        Key.Shift or
        Key.Alt or
        Key.Meta or
        Key.Capslock or
        Key.Numlock or
        Key.Scrolllock or
        Key.Hyper;

    public static string? MapGodotKeyToCanonical(Key key)
    {
        if (key is >= Key.A and <= Key.Z)
            return ((char)('A' + (key - Key.A))).ToString();

        if (key is >= Key.Key0 and <= Key.Key9)
            return ((char)('0' + (key - Key.Key0))).ToString();

        if (key is >= Key.Kp0 and <= Key.Kp9)
            return ((char)('0' + (key - Key.Kp0))).ToString();

        if (key is >= Key.F1 and <= Key.F12)
            return $"F{(int)(key - Key.F1) + 1}";

        return key switch
        {
            Key.Space => "Space",
            Key.Enter or Key.KpEnter => "Enter",
            Key.Tab => "Tab",
            Key.Escape => "Escape",
            Key.Backspace => "Backspace",
            Key.Delete => "Delete",
            Key.Insert => "Insert",
            Key.Home => "Home",
            Key.End => "End",
            Key.Pageup => "PageUp",
            Key.Pagedown => "PageDown",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Left => "Left",
            Key.Right => "Right",
            Key.Comma => "Comma",
            Key.Period or Key.KpPeriod => "Period",
            Key.Slash or Key.KpDivide => "Slash",
            Key.Backslash => "Backslash",
            Key.Semicolon => "Semicolon",
            Key.Apostrophe => "Quote",
            Key.Minus or Key.KpSubtract => "Minus",
            Key.Equal => "Equal",
            Key.Bracketleft => "BracketLeft",
            Key.Bracketright => "BracketRight",
            Key.Quoteleft => "Backquote",
            Key.Plus or Key.KpAdd => "Plus",
            _ => null
        };
    }
}
