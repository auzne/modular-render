using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// Positions and shows <see cref="PopupMenu"/> context menus at the cursor in the parent
/// window's coordinate space so embedded and native subwindows align accurately across
/// window offsets, multi-monitor layouts, and display scaling.
/// </summary>
public static class WorkspaceContextMenuHelper
{
    public static void ShowAtCursor(PopupMenu menu, Control anchor)
    {
        if (menu.ItemCount == 0 || !anchor.IsInsideTree())
            return;

        Godot.Viewport? viewport = anchor.GetWindow() ?? anchor.GetViewport();
        if (viewport is null)
            return;

        var mousePos = viewport.GetMousePosition();
        var pos = new Vector2I(Mathf.RoundToInt(mousePos.X), Mathf.RoundToInt(mousePos.Y));
        menu.ResetSize();
        menu.PopupOnParent(new Rect2I(pos, Vector2I.One));
    }
}
