namespace Graft.Docs;

/// <summary>
/// Axis-aligned rectangle in output PNG pixel coordinates.
/// </summary>
/// <param name="X">Left edge in pixels.</param>
/// <param name="Y">Top edge in pixels.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
public readonly record struct PixelRect(double X, double Y, double Width, double Height)
{
    /// <summary>
    /// Gets the right edge in pixels.
    /// </summary>
    public double Right => X + Width;

    /// <summary>
    /// Gets the bottom edge in pixels.
    /// </summary>
    public double Bottom => Y + Height;

    /// <summary>
    /// Gets the horizontal center coordinate.
    /// </summary>
    public double CenterX => X + (Width / 2.0);

    /// <summary>
    /// Gets the vertical center coordinate.
    /// </summary>
    public double CenterY => Y + (Height / 2.0);

    /// <summary>
    /// Computes the overlapping area between this rectangle and <paramref name="other"/>.
    /// </summary>
    /// <param name="other">Other rectangle.</param>
    /// <returns>Intersection area in square pixels (0 when disjoint).</returns>
    public double OverlapArea(PixelRect other)
    {
        var left = Math.Max(X, other.X);
        var top = Math.Max(Y, other.Y);
        var right = Math.Min(Right, other.Right);
        var bottom = Math.Min(Bottom, other.Bottom);
        if (right <= left || bottom <= top)
        {
            return 0;
        }

        return (right - left) * (bottom - top);
    }
}

/// <summary>
/// Computed placement geometry for a callout bubble and its leader anchor point.
/// </summary>
/// <param name="Bubble">Clamped bubble rectangle in image pixels.</param>
/// <param name="AnchorX">Leader line anchor X on the target rectangle.</param>
/// <param name="AnchorY">Leader line anchor Y on the target rectangle.</param>
/// <param name="Side">Chosen side (<see cref="CalloutPlacement.Top"/>, <see cref="CalloutPlacement.Bottom"/>, <see cref="CalloutPlacement.Left"/>, or <see cref="CalloutPlacement.Right"/>).</param>
public readonly record struct ResolvedCalloutLayout(PixelRect Bubble, double AnchorX, double AnchorY, CalloutPlacement Side);

/// <summary>
/// Heuristic layout engine that places callout bubbles without overlapping targets or clipping outside the image.
/// </summary>
public static class CalloutLayoutEngine
{
    private const double MarginPx = 8.0;
    private const double GapPx = 12.0;
    private const double TagGapPx = CalloutPathGeometry.TagPointerHeight;
    private const double MinBubbleWidth = 64.0;
    private const double MinTagBubbleWidth = 36.0;
    private const double HorizontalPadding = 20.0;
    private const double BubbleHeight = 32.0;

    /// <summary>
    /// Estimates the callout bubble dimensions for <paramref name="label"/> without native text measurement.
    /// </summary>
    /// <param name="label">Callout text.</param>
    /// <param name="fontSize">Approximate font size in pixels.</param>
    /// <returns>Estimated width and height in pixels.</returns>
    public static (double Width, double Height) EstimateBubbleSize(string label, double fontSize = 14.0)
    {
        if (!double.IsFinite(fontSize) || fontSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fontSize), fontSize, "Font size must be finite and positive.");
        }

        var safeLabel = label ?? string.Empty;
        var textWidth = AnnotationTextMetrics.EstimateTextWidth(safeLabel, fontSize);
        var width = Math.Max(MinBubbleWidth, textWidth + HorizontalPadding);
        var height = Math.Max(BubbleHeight, fontSize + 16.0);
        return (width, height);
    }

    /// <summary>
    /// Resolves a callout bubble position around <paramref name="target"/> within <paramref name="imageWidth"/> by <paramref name="imageHeight"/>.
    /// </summary>
    /// <param name="target">Target element bounding box.</param>
    /// <param name="label">Callout label text.</param>
    /// <param name="preferredPlacement">Requested side or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <param name="imageWidth">Image width in pixels.</param>
    /// <param name="imageHeight">Image height in pixels.</param>
    /// <param name="obstacles">Element rectangles to avoid overlapping.</param>
    /// <param name="existingBubbles">Already-placed callout bubbles to avoid overlapping.</param>
    /// <returns>Resolved bubble rectangle, leader anchor, and chosen side.</returns>
    public static ResolvedCalloutLayout PlaceCallout(
        PixelRect target,
        string label,
        CalloutPlacement preferredPlacement,
        int imageWidth,
        int imageHeight,
        IReadOnlyList<PixelRect> obstacles,
        IReadOnlyList<PixelRect> existingBubbles
    ) => PlaceCalloutCore(target, EstimateBubbleSize(label), GapPx, preferredPlacement, imageWidth, imageHeight, obstacles, existingBubbles);

    internal static (double Width, double Height) EstimateBubbleSize(
        string label,
        double fontSize,
        AnnotationPadding padding,
        int numericFontWeight = 400,
        CalloutStyle calloutStyle = CalloutStyle.Leader
    )
    {
        if (!double.IsFinite(fontSize) || fontSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fontSize), fontSize, "Font size must be finite and positive.");
        }

        var safeLabel = label ?? string.Empty;
        var textWidth = AnnotationTextMetrics.EstimateTextWidth(safeLabel, fontSize, numericFontWeight);
        var minWidth = calloutStyle == CalloutStyle.Tag ? MinTagBubbleWidth : MinBubbleWidth;
        var width = Math.Max(minWidth, textWidth + padding.Left + padding.Right);
        var contentHeight = Math.Max(1.0, (fontSize * 1.15) + padding.Top + padding.Bottom);
        var height = calloutStyle == CalloutStyle.Tag ? contentHeight : Math.Max(fontSize + padding.Top + padding.Bottom, contentHeight);
        return (width, height);
    }

    internal static ResolvedCalloutLayout PlaceCallout(
        PixelRect target,
        string label,
        CalloutPlacement preferredPlacement,
        int imageWidth,
        int imageHeight,
        IReadOnlyList<PixelRect> obstacles,
        IReadOnlyList<PixelRect> existingBubbles,
        double fontSize,
        AnnotationPadding padding,
        int numericFontWeight,
        CalloutStyle calloutStyle
    )
    {
        var estimated = EstimateBubbleSize(label, fontSize, padding, numericFontWeight, calloutStyle);
        var gap = calloutStyle == CalloutStyle.Tag ? TagGapPx : GapPx;
        return PlaceCalloutCore(target, estimated, gap, preferredPlacement, imageWidth, imageHeight, obstacles, existingBubbles);
    }

    private static ResolvedCalloutLayout PlaceCalloutCore(
        PixelRect target,
        (double Width, double Height) estimatedSize,
        double gapPx,
        CalloutPlacement preferredPlacement,
        int imageWidth,
        int imageHeight,
        IReadOnlyList<PixelRect> obstacles,
        IReadOnlyList<PixelRect> existingBubbles
    )
    {
        ArgumentNullException.ThrowIfNull(obstacles);
        ArgumentNullException.ThrowIfNull(existingBubbles);

        if (imageWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(imageWidth), imageWidth, "Image width must be positive.");
        }

        if (imageHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(imageHeight), imageHeight, "Image height must be positive.");
        }

        ValidateRect(target, requirePositiveSize: true, nameof(target));

        if (!Enum.IsDefined(preferredPlacement))
        {
            throw new ArgumentOutOfRangeException(nameof(preferredPlacement), preferredPlacement, "Unsupported callout placement.");
        }

        for (var i = 0; i < obstacles.Count; i++)
        {
            ValidateRect(obstacles[i], requirePositiveSize: false, nameof(obstacles));
        }

        for (var i = 0; i < existingBubbles.Count; i++)
        {
            ValidateRect(existingBubbles[i], requirePositiveSize: false, nameof(existingBubbles));
        }

        var (bubbleW, bubbleH) = estimatedSize;
        bubbleW = Math.Min(bubbleW, Math.Min(imageWidth, Math.Max(1.0, imageWidth - (2 * MarginPx))));
        bubbleH = Math.Min(bubbleH, Math.Min(imageHeight, Math.Max(1.0, imageHeight - (2 * MarginPx))));

        CalloutPlacement[] sides =
            preferredPlacement == CalloutPlacement.Auto
                ? [CalloutPlacement.Top, CalloutPlacement.Bottom, CalloutPlacement.Right, CalloutPlacement.Left]
                : [preferredPlacement];

        ResolvedCalloutLayout? best = null;
        var bestScore = double.PositiveInfinity;

        foreach (var side in sides)
        {
            var raw = CandidateBubble(target, bubbleW, bubbleH, side, gapPx);
            var clipPenalty = ComputeClipPenalty(raw, imageWidth, imageHeight);
            var clamped = Clamp(raw, imageWidth, imageHeight);

            var overlapPenalty = 0.0;
            foreach (var obstacle in obstacles)
            {
                overlapPenalty += clamped.OverlapArea(obstacle) * 2.0;
            }

            foreach (var bubble in existingBubbles)
            {
                overlapPenalty += clamped.OverlapArea(bubble) * 3.0;
            }

            var score = (clipPenalty * 10.0) + overlapPenalty;
            if (best is null || score < bestScore)
            {
                bestScore = score;
                var (anchorX, anchorY) = AnchorPoint(target, side);
                best = new ResolvedCalloutLayout(clamped, anchorX, anchorY, side);
            }
        }

        return best!.Value;
    }

    private static PixelRect CandidateBubble(PixelRect target, double bubbleW, double bubbleH, CalloutPlacement side, double gapPx) =>
        side switch
        {
            CalloutPlacement.Top => new PixelRect(target.CenterX - (bubbleW / 2.0), target.Y - gapPx - bubbleH, bubbleW, bubbleH),
            CalloutPlacement.Bottom => new PixelRect(target.CenterX - (bubbleW / 2.0), target.Bottom + gapPx, bubbleW, bubbleH),
            CalloutPlacement.Left => new PixelRect(target.X - gapPx - bubbleW, target.CenterY - (bubbleH / 2.0), bubbleW, bubbleH),
            CalloutPlacement.Right => new PixelRect(target.Right + gapPx, target.CenterY - (bubbleH / 2.0), bubbleW, bubbleH),
            _ => new PixelRect(target.CenterX - (bubbleW / 2.0), target.Y - gapPx - bubbleH, bubbleW, bubbleH),
        };

    private static (double X, double Y) AnchorPoint(PixelRect target, CalloutPlacement side) =>
        side switch
        {
            CalloutPlacement.Top => (target.CenterX, target.Y),
            CalloutPlacement.Bottom => (target.CenterX, target.Bottom),
            CalloutPlacement.Left => (target.X, target.CenterY),
            CalloutPlacement.Right => (target.Right, target.CenterY),
            _ => (target.CenterX, target.Y),
        };

    private static void ValidateRect(PixelRect rect, bool requirePositiveSize, string paramName)
    {
        if (!double.IsFinite(rect.X) || !double.IsFinite(rect.Y) || !double.IsFinite(rect.Width) || !double.IsFinite(rect.Height))
        {
            throw new ArgumentOutOfRangeException(paramName, rect, "Rectangle coordinates and dimensions must be finite.");
        }

        if (requirePositiveSize ? (rect.Width <= 0 || rect.Height <= 0) : (rect.Width < 0 || rect.Height < 0))
        {
            var requirement = requirePositiveSize ? "positive" : "non-negative";
            throw new ArgumentOutOfRangeException(paramName, rect, $"Rectangle width and height must be {requirement}.");
        }
    }

    private static double EffectiveMargin(double imageSize, double rectSize) => Math.Min(MarginPx, Math.Max(0.0, (imageSize - rectSize) / 2.0));

    private static double ComputeClipPenalty(PixelRect rect, int imageWidth, int imageHeight)
    {
        var marginX = EffectiveMargin(imageWidth, rect.Width);
        var marginY = EffectiveMargin(imageHeight, rect.Height);
        var overflowLeft = Math.Max(0, marginX - rect.X);
        var overflowTop = Math.Max(0, marginY - rect.Y);
        var overflowRight = Math.Max(0, rect.Right - (imageWidth - marginX));
        var overflowBottom = Math.Max(0, rect.Bottom - (imageHeight - marginY));
        return ((overflowLeft + overflowRight) * rect.Height) + ((overflowTop + overflowBottom) * rect.Width);
    }

    private static PixelRect Clamp(PixelRect rect, int imageWidth, int imageHeight)
    {
        var marginX = EffectiveMargin(imageWidth, rect.Width);
        var marginY = EffectiveMargin(imageHeight, rect.Height);
        var maxX = Math.Max(marginX, imageWidth - marginX - rect.Width);
        var maxY = Math.Max(marginY, imageHeight - marginY - rect.Height);
        var x = Math.Clamp(rect.X, marginX, maxX);
        var y = Math.Clamp(rect.Y, marginY, maxY);
        return new PixelRect(x, y, rect.Width, rect.Height);
    }
}
