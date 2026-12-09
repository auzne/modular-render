using System;
using System.Collections.Generic;
using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// A Godot <see cref="Tree"/> subclass that supports mouse-draggable column title dividers
/// with hover cursor feedback, highlighted header separators, and per-column minimum widths.
/// </summary>
public sealed partial class ResizableColumnTree : Tree
{
    private const float DividerHitHalfWidthPx = 6f;
    private const int DefaultMinColumnWidthPx = 64;

    private readonly HashSet<int> _nonResizableColumns = [];
    private readonly Dictionary<int, int> _minWidths = [];

    private int _hoveredDividerCol = -1;
    private int _draggingCol = -1;
    private float _dragStartMouseX;
    private int[] _dragStartWidths = [];

    /// <summary>
    /// Fired continuously while a column is resized by dragging its right header divider
    /// (<c>(columnIndex, newWidthPx)</c>).
    /// </summary>
    public event Action<int, int>? ColumnResized;

    public ResizableColumnTree()
    {
        MouseExited += OnMouseExited;
    }

    public void SetColumnResizable(int column, bool resizable)
    {
        if (resizable)
            _nonResizableColumns.Remove(column);
        else
            _nonResizableColumns.Add(column);
    }

    public void SetColumnMinResizeWidth(int column, int minWidthPx)
    {
        _minWidths[column] = Math.Max(24, minWidthPx);
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (!ColumnTitlesVisible || Columns <= 1)
            return;

        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed)
            {
                var hitCol = HitTestHeaderDivider(mb.Position);
                if (hitCol >= 0)
                {
                    BeginColumnDrag(hitCol, mb.Position.X);
                    AcceptEvent();
                }
            }
            else if (_draggingCol >= 0)
            {
                EndColumnDrag(mb.Position);
                AcceptEvent();
            }
            return;
        }

        if (@event is InputEventMouseMotion motion)
        {
            if (_draggingCol >= 0)
            {
                UpdateColumnDrag(motion.Position.X);
                AcceptEvent();
                return;
            }

            var hitCol = HitTestHeaderDivider(motion.Position);
            if (hitCol != _hoveredDividerCol)
            {
                _hoveredDividerCol = hitCol;
                MouseDefaultCursorShape = hitCol >= 0 ? CursorShape.Hsize : CursorShape.Arrow;
                QueueRedraw();
            }
        }
    }

    public override void _Draw()
    {
        if (!ColumnTitlesVisible || Columns <= 1)
            return;

        var headerHeight = ComputeHeaderHeight();
        var topY = GetPanelTopInset() + 4f;
        var bottomY = Math.Max(topY + 4f, headerHeight - 4f);
        var palette = WorkspaceThemeManager.CurrentPalette;
        var idleColor = new Color(palette.BorderStrong.R, palette.BorderStrong.G, palette.BorderStrong.B, 0.55f);
        var activeColor = palette.AccentPrimary;

        var x = GetContentLeftOrigin();
        for (var col = 0; col < Columns - 1; col++)
        {
            x += GetColumnWidth(col);
            if (_nonResizableColumns.Contains(col))
                continue;

            if (x < 0f || x > Size.X)
                continue;

            var isActive = col == _draggingCol || col == _hoveredDividerCol;
            var color = isActive ? activeColor : idleColor;
            var width = isActive ? 2f : 1f;
            DrawLine(new Vector2(x, topY), new Vector2(x, bottomY), color, width, antialiased: false);

            if (col == _draggingCol)
            {
                var guideColor = new Color(activeColor.R, activeColor.G, activeColor.B, 0.35f);
                DrawLine(new Vector2(x, headerHeight), new Vector2(x, Size.Y), guideColor, 1f, antialiased: false);
            }
        }
    }

    private void BeginColumnDrag(int col, float mouseX)
    {
        _draggingCol = col;
        _hoveredDividerCol = col;
        _dragStartMouseX = mouseX;
        MouseDefaultCursorShape = CursorShape.Hsize;

        var colCount = Columns;
        _dragStartWidths = new int[colCount];
        for (var i = 0; i < colCount; i++)
            _dragStartWidths[i] = Math.Max(GetMinWidth(i), GetColumnWidth(i));

        // Lock columns 0..N-2 to their current rendered pixel widths so dragging one divider never causes neighbors to jump.
        for (var i = 0; i < colCount - 1; i++)
        {
            SetColumnExpand(i, false);
            SetColumnCustomMinimumWidth(i, _dragStartWidths[i]);
        }

        // Keep the trailing column flexible so it absorbs deltas and fills remaining dialog width.
        var lastCol = colCount - 1;
        SetColumnExpand(lastCol, true);
        SetColumnCustomMinimumWidth(lastCol, GetMinWidth(lastCol));

        QueueRedraw();
    }

    private void UpdateColumnDrag(float mouseX)
    {
        if (_draggingCol < 0 || _draggingCol >= _dragStartWidths.Length || _draggingCol >= Columns - 1)
            return;

        var delta = (int)MathF.Round(mouseX - _dragStartMouseX);
        var minW = GetMinWidth(_draggingCol);
        var newWidth = Math.Max(minW, _dragStartWidths[_draggingCol] + delta);

        if (GetColumnWidth(_draggingCol) == newWidth)
            return;

        SetColumnCustomMinimumWidth(_draggingCol, newWidth);
        ColumnResized?.Invoke(_draggingCol, newWidth);
        QueueRedraw();
    }

    private void EndColumnDrag(Vector2 mousePos)
    {
        _draggingCol = -1;
        _hoveredDividerCol = HitTestHeaderDivider(mousePos);
        MouseDefaultCursorShape = _hoveredDividerCol >= 0 ? CursorShape.Hsize : CursorShape.Arrow;
        QueueRedraw();
    }

    private void OnMouseExited()
    {
        if (_draggingCol >= 0)
            return;

        if (_hoveredDividerCol != -1 || MouseDefaultCursorShape != CursorShape.Arrow)
        {
            _hoveredDividerCol = -1;
            MouseDefaultCursorShape = CursorShape.Arrow;
            QueueRedraw();
        }
    }

    private int HitTestHeaderDivider(Vector2 pos)
    {
        var headerHeight = ComputeHeaderHeight();
        if (pos.Y < 0f || pos.Y > headerHeight)
            return -1;

        var x = GetContentLeftOrigin();
        var bestCol = -1;
        var bestDist = DividerHitHalfWidthPx + 0.01f;

        for (var col = 0; col < Columns - 1; col++)
        {
            x += GetColumnWidth(col);
            if (_nonResizableColumns.Contains(col))
                continue;

            var dist = MathF.Abs(pos.X - x);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestCol = col;
            }
        }

        return bestCol;
    }

    private int GetMinWidth(int column) =>
        _minWidths.TryGetValue(column, out var minW) ? minW : DefaultMinColumnWidthPx;

    private float GetContentLeftOrigin()
    {
        var panel = GetThemeStylebox("panel");
        var leftMargin = panel is not null ? Math.Max(0f, panel.ContentMarginLeft) : 0f;
        return leftMargin - GetScroll().X;
    }

    private float GetPanelTopInset()
    {
        var panel = GetThemeStylebox("panel");
        return panel is not null ? Math.Max(0f, panel.ContentMarginTop) : 0f;
    }

    private float ComputeHeaderHeight()
    {
        var font = GetThemeFont("title_button_font");
        var fontSize = GetThemeFontSize("title_button_font_size");
        var titleBox = GetThemeStylebox("title_button_normal");

        var fontH = font is not null ? font.GetHeight(fontSize > 0 ? fontSize : 14) : 18f;
        var vPad = titleBox is not null
            ? Math.Max(0f, titleBox.ContentMarginTop) + Math.Max(0f, titleBox.ContentMarginBottom)
            : 8f;

        return Math.Max(26f, GetPanelTopInset() + fontH + vPad + 2f);
    }
}
