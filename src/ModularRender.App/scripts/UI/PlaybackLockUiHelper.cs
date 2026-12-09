using System.Collections.Generic;
using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// Shared helper that cleanly disables/restores interactive editing controls inside an inspector
/// container while timeline playback is running (keeping scroll containers readable and preserving
/// each control's original disabled/editable state when playback pauses).
/// </summary>
public sealed class PlaybackLockUiHelper
{
    private readonly Dictionary<ulong, bool> _savedEditableState = [];
    private bool _isLocked;

    public bool IsLocked => _isLocked;

    public static Label CreateLockBanner(string text = "Playback running — pause to edit")
    {
        return new Label
        {
            Text = text,
            Visible = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = WorkspaceThemeManager.CurrentPalette.SeverityWarning
        };
    }

    public void SetLocked(Node rootContainer, Control banner, bool locked)
    {
        if (locked == _isLocked)
        {
            if (locked)
                ApplyLockRecursive(rootContainer);
            return;
        }

        _isLocked = locked;
        banner.Visible = locked;

        if (locked)
        {
            _savedEditableState.Clear();
            ApplyLockRecursive(rootContainer);
        }
        else
        {
            RestoreRecursive(rootContainer);
            _savedEditableState.Clear();
        }
    }

    public void ReapplyIfLocked(Node rootContainer)
    {
        if (_isLocked)
            ApplyLockRecursive(rootContainer);
    }

    private void ApplyLockRecursive(Node node)
    {
        var id = node.GetInstanceId();
        switch (node)
        {
            case BaseButton btn:
                _savedEditableState.TryAdd(id, btn.Disabled);
                btn.Disabled = true;
                break;

            case SpinBox spin:
                _savedEditableState.TryAdd(id, spin.Editable);
                spin.Editable = false;
                break;

            case LineEdit edit:
                _savedEditableState.TryAdd(id, edit.Editable);
                edit.Editable = false;
                break;

            case Slider slider:
                _savedEditableState.TryAdd(id, slider.Editable);
                slider.Editable = false;
                break;

            case TextEdit textEdit:
                _savedEditableState.TryAdd(id, textEdit.Editable);
                textEdit.Editable = false;
                break;

            case Tree tree:
                _savedEditableState.TryAdd(id, tree.MouseFilter == Control.MouseFilterEnum.Ignore);
                tree.MouseFilter = Control.MouseFilterEnum.Ignore;
                break;
        }

        foreach (var child in node.GetChildren())
            ApplyLockRecursive(child);
    }

    private void RestoreRecursive(Node node)
    {
        var id = node.GetInstanceId();
        if (_savedEditableState.TryGetValue(id, out var saved))
        {
            switch (node)
            {
                case BaseButton btn:
                    btn.Disabled = saved;
                    break;
                case SpinBox spin:
                    spin.Editable = saved;
                    break;
                case LineEdit edit:
                    edit.Editable = saved;
                    break;
                case Slider slider:
                    slider.Editable = saved;
                    break;
                case TextEdit textEdit:
                    textEdit.Editable = saved;
                    break;
                case Tree tree:
                    tree.MouseFilter = saved ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
                    break;
            }
        }

        foreach (var child in node.GetChildren())
            RestoreRecursive(child);
    }
}
