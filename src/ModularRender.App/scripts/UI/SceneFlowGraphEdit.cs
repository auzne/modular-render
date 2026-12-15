using System;
using System.Collections.Generic;
using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// Custom <see cref="GraphEdit"/> tailored for Modular Render's vertical (top-to-bottom) Scene Flow Graph:
/// renders compact rounded S-channel connection wires between vertically stacked nodes (avoiding wide
/// horizontal loops and node overlap) while preserving smooth cubic Bezier wires for horizontal layouts.
/// </summary>
public sealed partial class SceneFlowGraphEdit : GraphEdit
{
    public SceneFlowGraphEdit()
    {
        RightDisconnects = true;
        ShowArrangeButton = false;
        ConnectionLinesThickness = 2.5f;
        ConnectionLinesAntialiased = true;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
    }

    public override Vector2[] _GetConnectionLine(Vector2 fromPosition, Vector2 toPosition)
    {
        var dx = toPosition.X - fromPosition.X;
        var dy = toPosition.Y - fromPosition.Y;
        var zoomScale = Mathf.Clamp(Zoom, 0.35f, 2.0f);

        // Vertical top-to-bottom flow (output on right of upper node -> input on left of lower node):
        // route a tight rounded S-channel neatly through the vertical gap between nodes.
        if (dy > 20f * zoomScale && dx <= 48f * zoomScale)
        {
            var stub = Mathf.Clamp(22f * zoomScale, 10f, 34f);
            var rightX = MathF.Max(fromPosition.X + stub, toPosition.X + stub);
            var leftX = MathF.Min(toPosition.X - stub, fromPosition.X - stub);
            var midY = (fromPosition.Y + toPosition.Y) * 0.5f;

            var halfVert = MathF.Max(2f, (midY - fromPosition.Y) * 0.5f);
            var halfHoriz = MathF.Max(2f, (rightX - leftX) * 0.5f);
            var r = Mathf.Clamp(MathF.Min(stub * 0.65f, MathF.Min(halfVert, halfHoriz)), 3f, 16f * zoomScale);

            var pts = new List<Vector2>(28) { fromPosition };
            AppendRoundedCorner(pts, new Vector2(rightX - r, fromPosition.Y), new Vector2(rightX, fromPosition.Y), new Vector2(rightX, fromPosition.Y + r));
            AppendRoundedCorner(pts, new Vector2(rightX, midY - r), new Vector2(rightX, midY), new Vector2(rightX - r, midY));
            AppendRoundedCorner(pts, new Vector2(leftX + r, midY), new Vector2(leftX, midY), new Vector2(leftX, midY + r));
            AppendRoundedCorner(pts, new Vector2(leftX, toPosition.Y - r), new Vector2(leftX, toPosition.Y), new Vector2(leftX + r, toPosition.Y));
            pts.Add(toPosition);
            return pts.ToArray();
        }

        // Standard smooth horizontal cubic Bezier for left-to-right (or backward) connections.
        var tangent = Mathf.Clamp(MathF.Abs(dx) * 0.45f, 26f * zoomScale, 140f * zoomScale);
        var c1 = new Vector2(fromPosition.X + tangent, fromPosition.Y);
        var c2 = new Vector2(toPosition.X - tangent, toPosition.Y);
        const int steps = 20;
        var curve = new Vector2[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)steps;
            var u = 1f - t;
            curve[i] =
                (u * u * u * fromPosition) +
                (3f * u * u * t * c1) +
                (3f * u * t * t * c2) +
                (t * t * t * toPosition);
        }

        return curve;
    }

    private static void AppendRoundedCorner(List<Vector2> output, Vector2 start, Vector2 control, Vector2 end)
    {
        const int arcSteps = 4;
        for (var i = 0; i <= arcSteps; i++)
        {
            var t = i / (float)arcSteps;
            var u = 1f - t;
            var pt = (u * u * start) + (2f * u * t * control) + (t * t * end);
            if (output.Count == 0 || output[^1].DistanceSquaredTo(pt) > 0.25f)
                output.Add(pt);
        }
    }
}
