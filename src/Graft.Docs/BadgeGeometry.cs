namespace Graft.Docs;

/// <summary>
/// Computed geometry for a circle or auto-expanded horizontal pill badge.
/// </summary>
/// <param name="IsPill"><see langword="true"/> when the badge expands into a rounded horizontal pill; <see langword="false"/> for a circle.</param>
/// <param name="CenterX">Clamped center X coordinate in output image pixels.</param>
/// <param name="CenterY">Clamped center Y coordinate in output image pixels.</param>
/// <param name="TextCenterX">Horizontal text anchor X (accounts for asymmetric horizontal padding).</param>
/// <param name="Width">Total badge width in pixels (equals <paramref name="Height"/> when <paramref name="IsPill"/> is <see langword="false"/>).</param>
/// <param name="Height">Total badge height in pixels (<c>2 * badgeRadius</c>).</param>
/// <param name="Radius">Circle radius or pill corner radius (<c>Height / 2</c>).</param>
internal readonly record struct BadgeLayout(
    bool IsPill,
    double CenterX,
    double CenterY,
    double TextCenterX,
    double Width,
    double Height,
    double Radius
)
{
    public double X => CenterX - (Width / 2.0);

    public double Y => CenterY - (Height / 2.0);

    public PixelRect Bounds => new(X, Y, Width, Height);
}

/// <summary>
/// Shared badge sizing and positioning math consumed by both <see cref="SvgRenderer"/> and <c>SkiaAnnotationRenderer</c>.
/// </summary>
internal static class BadgeGeometry
{
    private const double MinCircleTextClearancePx = 4.0;
    private const double EdgeMarginPx = 2.0;

    /// <summary>
    /// Computes circle vs pill dimensions and clamped coordinates for a badge anchored to <paramref name="target"/>.
    /// </summary>
    /// <param name="target">Target bounding box in output pixel coordinates.</param>
    /// <param name="label">Badge display text (either stringified step or custom label).</param>
    /// <param name="badgeRadius">Theme badge circle radius in pixels.</param>
    /// <param name="fontSize">Resolved badge font size in pixels.</param>
    /// <param name="numericFontWeight">Resolved numeric font weight in [100, 900].</param>
    /// <param name="padding">Optional explicit padding override from <see cref="AnnotationStyle.Padding"/>.</param>
    /// <param name="imageWidth">Output image width in pixels.</param>
    /// <param name="imageHeight">Output image height in pixels.</param>
    /// <returns>Computed <see cref="BadgeLayout"/>.</returns>
    public static BadgeLayout Compute(
        PixelRect target,
        string label,
        double badgeRadius,
        double fontSize,
        int numericFontWeight,
        AnnotationPadding? padding,
        int imageWidth,
        int imageHeight
    )
    {
        var diameter = 2.0 * badgeRadius;
        var textElementCount = AnnotationTextMetrics.CountTextElements(label);
        var estimatedTextWidth = AnnotationTextMetrics.EstimateTextWidth(label, fontSize, numericFontWeight);

        double padLeft;
        double padRight;
        double hPad;
        double requiredCircleHorizontal;
        if (padding is { } explicitPadding)
        {
            padLeft = explicitPadding.Left;
            padRight = explicitPadding.Right;
            hPad = (padLeft + padRight) / 2.0;
            requiredCircleHorizontal = Math.Max(2.0 * MinCircleTextClearancePx, padLeft + padRight);
        }
        else
        {
            hPad = Math.Max(8.0, badgeRadius * 0.65);
            padLeft = hPad;
            padRight = hPad;
            requiredCircleHorizontal = 2.0 * MinCircleTextClearancePx;
        }

        var isPill = textElementCount >= 3 || (estimatedTextWidth + requiredCircleHorizontal > diameter);
        var width = isPill ? Math.Max(diameter + hPad, estimatedTextWidth + padLeft + padRight) : diameter;
        var height = diameter;
        var halfW = width / 2.0;
        var halfH = height / 2.0;

        var marginX = halfW + EdgeMarginPx;
        var marginY = halfH + EdgeMarginPx;
        var cx = Math.Clamp(target.X, marginX, Math.Max(marginX, imageWidth - marginX));
        var cy = Math.Clamp(target.Y, marginY, Math.Max(marginY, imageHeight - marginY));
        var textCenterX = isPill ? cx + ((padLeft - padRight) / 2.0) : cx;

        return new BadgeLayout(isPill, cx, cy, textCenterX, width, height, badgeRadius);
    }
}
