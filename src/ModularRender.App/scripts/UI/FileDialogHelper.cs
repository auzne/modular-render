using System;
using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// Shared helper for creating consistently configured native/Godot <see cref="FileDialog"/> instances
/// without repeating headless/native-dialog and filter boilerplate across workspace panels and modals.
/// </summary>
public static class FileDialogHelper
{
    public static FileDialog Create(
        Node parent,
        string title,
        FileDialog.FileModeEnum fileMode,
        string[] filters,
        bool isHeadless,
        bool useNativeDialog,
        Action<string>? onFileSelected = null,
        Action<string>? onDirSelected = null,
        Action? onCanceled = null,
        Vector2I? size = null,
        bool exclusive = true,
        bool transient = true)
    {
        ArgumentNullException.ThrowIfNull(parent);

        var dialog = new FileDialog
        {
            Title = title,
            FileMode = fileMode,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = !isHeadless && useNativeDialog,
            Exclusive = exclusive,
            Transient = transient,
            Filters = filters,
            Size = size ?? new Vector2I(760, 520)
        };

        if (onFileSelected is not null)
            dialog.FileSelected += path => onFileSelected(path);
        if (onDirSelected is not null)
            dialog.DirSelected += dir => onDirSelected(dir);
        if (onCanceled is not null)
            dialog.Canceled += () => onCanceled();

        parent.AddChild(dialog);
        return dialog;
    }

    public static void ApplyNativePreference(FileDialog? dialog, bool isHeadless, bool useNativeDialog)
    {
        if (dialog is not null && GodotObject.IsInstanceValid(dialog))
            dialog.UseNativeDialog = !isHeadless && useNativeDialog;
    }
}
