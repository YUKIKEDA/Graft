using System.Globalization;
using System.Text;

namespace Graft.Docs;

/// <summary>
/// Kind of command in a closed callout contour path.
/// </summary>
internal enum CalloutPathCommandKind
{
    MoveTo,
    LineTo,
    CornerArcTo,
    Close,
}

/// <summary>
/// Single vector path command shared between <see cref="SvgRenderer"/> and <c>SkiaAnnotationRenderer</c>.
/// </summary>
/// <param name="Kind">Path command kind.</param>
/// <param name="X">Destination X coordinate (unused for <see cref="CalloutPathCommandKind.Close"/>).</param>
/// <param name="Y">Destination Y coordinate (unused for <see cref="CalloutPathCommandKind.Close"/>).</param>
/// <param name="Radius">Corner arc radius for <see cref="CalloutPathCommandKind.CornerArcTo"/>.</param>
internal readonly record struct CalloutPathCommand(CalloutPathCommandKind Kind, double X, double Y, double Radius = 0.0);

/// <summary>
/// Generates continuous, seam-free closed contour paths for <see cref="CalloutStyle.Speech"/> and <see cref="CalloutStyle.Tag"/> callouts.
/// </summary>
internal static class CalloutPathGeometry
{
    internal const double SpeechMaxTailBaseWidth = 16.0;
    internal const double SpeechTailSideRatio = 0.35;
    internal const double TagPointerHeight = 6.0;
    internal const double TagPointerBaseWidth = 10.0;
    private const double CornerTailClearancePx = 2.0;

    /// <summary>
    /// Builds the single closed contour path combining the rounded rectangle bubble and its directional tail/pointer.
    /// </summary>
    /// <param name="layout">Computed bubble rectangle, anchor point, and placement side.</param>
    /// <param name="calloutStyle">Callout style (<see cref="CalloutStyle.Speech"/> or <see cref="CalloutStyle.Tag"/>).</param>
    /// <param name="cornerRadius">Desired corner radius in pixels.</param>
    /// <returns>Ordered list of clockwise contour commands ending with <see cref="CalloutPathCommandKind.Close"/>.</returns>
    public static IReadOnlyList<CalloutPathCommand> BuildContour(ResolvedCalloutLayout layout, CalloutStyle calloutStyle, double cornerRadius)
    {
        var bubble = layout.Bubble;
        var x = bubble.X;
        var y = bubble.Y;
        var w = bubble.Width;
        var h = bubble.Height;
        var right = bubble.Right;
        var bottom = bubble.Bottom;
        var r = Math.Clamp(cornerRadius, 0.0, Math.Min(w, h) / 2.0);

        var hasTail = TryComputeTail(layout, calloutStyle, r, out var tailEdge, out var t0, out var t1, out var tipX, out var tipY);

        var commands = new List<CalloutPathCommand>(16) { new(CalloutPathCommandKind.MoveTo, x + r, y) };

        // Top edge (left -> right).
        if (hasTail && tailEdge == CalloutPlacement.Top)
        {
            commands.Add(new(CalloutPathCommandKind.LineTo, x + t0, y));
            commands.Add(new(CalloutPathCommandKind.LineTo, tipX, tipY));
            commands.Add(new(CalloutPathCommandKind.LineTo, x + t1, y));
        }

        commands.Add(new(CalloutPathCommandKind.LineTo, right - r, y));

        // Top-right corner.
        if (r > 0)
        {
            commands.Add(new(CalloutPathCommandKind.CornerArcTo, right, y + r, r));
        }

        // Right edge (top -> bottom).
        if (hasTail && tailEdge == CalloutPlacement.Right)
        {
            commands.Add(new(CalloutPathCommandKind.LineTo, right, y + t0));
            commands.Add(new(CalloutPathCommandKind.LineTo, tipX, tipY));
            commands.Add(new(CalloutPathCommandKind.LineTo, right, y + t1));
        }

        commands.Add(new(CalloutPathCommandKind.LineTo, right, bottom - r));

        // Bottom-right corner.
        if (r > 0)
        {
            commands.Add(new(CalloutPathCommandKind.CornerArcTo, right - r, bottom, r));
        }

        // Bottom edge (right -> left).
        if (hasTail && tailEdge == CalloutPlacement.Bottom)
        {
            commands.Add(new(CalloutPathCommandKind.LineTo, x + t1, bottom));
            commands.Add(new(CalloutPathCommandKind.LineTo, tipX, tipY));
            commands.Add(new(CalloutPathCommandKind.LineTo, x + t0, bottom));
        }

        commands.Add(new(CalloutPathCommandKind.LineTo, x + r, bottom));

        // Bottom-left corner.
        if (r > 0)
        {
            commands.Add(new(CalloutPathCommandKind.CornerArcTo, x, bottom - r, r));
        }

        // Left edge (bottom -> top).
        if (hasTail && tailEdge == CalloutPlacement.Left)
        {
            commands.Add(new(CalloutPathCommandKind.LineTo, x, y + t1));
            commands.Add(new(CalloutPathCommandKind.LineTo, tipX, tipY));
            commands.Add(new(CalloutPathCommandKind.LineTo, x, y + t0));
        }

        commands.Add(new(CalloutPathCommandKind.LineTo, x, y + r));

        // Top-left corner.
        if (r > 0)
        {
            commands.Add(new(CalloutPathCommandKind.CornerArcTo, x + r, y, r));
        }

        commands.Add(new(CalloutPathCommandKind.Close, 0, 0));
        return commands;
    }

    /// <summary>
    /// Formats <paramref name="commands"/> as an SVG path <c>d</c> attribute string using <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    /// <param name="commands">Contour commands produced by <see cref="BuildContour"/>.</param>
    /// <returns>SVG path data string.</returns>
    public static string ToSvgPathData(IReadOnlyList<CalloutPathCommand> commands)
    {
        var sb = new StringBuilder(128);
        for (var i = 0; i < commands.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            var cmd = commands[i];
            switch (cmd.Kind)
            {
                case CalloutPathCommandKind.MoveTo:
                    sb.Append('M').Append(Format(cmd.X)).Append(',').Append(Format(cmd.Y));
                    break;
                case CalloutPathCommandKind.LineTo:
                    sb.Append('L').Append(Format(cmd.X)).Append(',').Append(Format(cmd.Y));
                    break;
                case CalloutPathCommandKind.CornerArcTo:
                    var r = Format(cmd.Radius);
                    sb.Append('A').Append(r).Append(',').Append(r).Append(" 0 0,1 ").Append(Format(cmd.X)).Append(',').Append(Format(cmd.Y));
                    break;
                case CalloutPathCommandKind.Close:
                    sb.Append('Z');
                    break;
            }
        }

        return sb.ToString();
    }

    private static bool TryComputeTail(
        ResolvedCalloutLayout layout,
        CalloutStyle calloutStyle,
        double cornerRadius,
        out CalloutPlacement bubbleEdge,
        out double t0,
        out double t1,
        out double tipX,
        out double tipY
    )
    {
        t0 = 0;
        t1 = 0;
        tipX = 0;
        tipY = 0;

        // Target-facing edge of the bubble is opposite to the bubble's placement side.
        bubbleEdge = layout.Side switch
        {
            CalloutPlacement.Top => CalloutPlacement.Bottom,
            CalloutPlacement.Bottom => CalloutPlacement.Top,
            CalloutPlacement.Left => CalloutPlacement.Right,
            CalloutPlacement.Right => CalloutPlacement.Left,
            _ => CalloutPlacement.Bottom,
        };

        var bubble = layout.Bubble;
        var isHorizontalEdge = bubbleEdge is CalloutPlacement.Top or CalloutPlacement.Bottom;
        var sideLength = isHorizontalEdge ? bubble.Width : bubble.Height;
        var edgeStart = isHorizontalEdge ? bubble.X : bubble.Y;
        var anchorAlongEdge = (isHorizontalEdge ? layout.AnchorX : layout.AnchorY) - edgeStart;

        var minPos = cornerRadius + CornerTailClearancePx;
        var maxPos = sideLength - cornerRadius - CornerTailClearancePx;
        var available = maxPos - minPos;
        if (available < 2.0)
        {
            return false;
        }

        var desiredBaseWidth =
            calloutStyle == CalloutStyle.Tag ? TagPointerBaseWidth : Math.Min(SpeechMaxTailBaseWidth, sideLength * SpeechTailSideRatio);
        var baseWidth = Math.Min(desiredBaseWidth, available);
        if (baseWidth < 2.0)
        {
            return false;
        }

        var halfBase = baseWidth / 2.0;
        var center = Math.Clamp(anchorAlongEdge, minPos + halfBase, maxPos - halfBase);
        t0 = center - halfBase;
        t1 = center + halfBase;

        if (calloutStyle == CalloutStyle.Tag)
        {
            switch (bubbleEdge)
            {
                case CalloutPlacement.Bottom:
                    tipX = bubble.X + center;
                    tipY = bubble.Bottom + TagPointerHeight;
                    return true;
                case CalloutPlacement.Top:
                    tipX = bubble.X + center;
                    tipY = bubble.Y - TagPointerHeight;
                    return true;
                case CalloutPlacement.Right:
                    tipX = bubble.Right + TagPointerHeight;
                    tipY = bubble.Y + center;
                    return true;
                case CalloutPlacement.Left:
                    tipX = bubble.X - TagPointerHeight;
                    tipY = bubble.Y + center;
                    return true;
                default:
                    return false;
            }
        }

        // Speech tail points directly to the target anchor when that anchor lies strictly outside the bubble edge.
        var outwardDistance = bubbleEdge switch
        {
            CalloutPlacement.Bottom => layout.AnchorY - bubble.Bottom,
            CalloutPlacement.Top => bubble.Y - layout.AnchorY,
            CalloutPlacement.Right => layout.AnchorX - bubble.Right,
            CalloutPlacement.Left => bubble.X - layout.AnchorX,
            _ => 0.0,
        };
        if (outwardDistance <= 1.0)
        {
            return false;
        }

        tipX = layout.AnchorX;
        tipY = layout.AnchorY;
        return true;
    }

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
