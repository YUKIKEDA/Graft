namespace Graft.Docs;

/// <summary>
/// Drawing strategy computed by <see cref="HighlightGeometry.Compute"/>.
/// </summary>
internal enum HighlightDrawMode
{
    /// <summary>
    /// Skip drawing because no drawable interior remains.
    /// </summary>
    Skip,

    /// <summary>
    /// Stroke the computed path rectangle with the highlight border color.
    /// </summary>
    Stroke,

    /// <summary>
    /// Fill the computed rectangle solid with the highlight border color (thin <see cref="HighlightBorderPlacement.Inside"/> targets).
    /// </summary>
    Fill,
}

/// <summary>
/// Computed highlight drawing rectangle, corner radius, mode, and outer visual footprint shared by SVG and Skia renderers.
/// </summary>
/// <param name="DrawMode">Whether to skip, stroke, or fill the highlight rectangle.</param>
/// <param name="DrawRect">Rectangle coordinates passed to SVG <c>&lt;rect&gt;</c> and Skia <c>DrawRoundRect</c>.</param>
/// <param name="CornerRadius">Corner radius in pixels for <paramref name="DrawRect"/>.</param>
/// <param name="OuterFootprint">Outer visual bounding box covered by the highlight border.</param>
internal readonly record struct ResolvedHighlightGeometry(
    HighlightDrawMode DrawMode,
    PixelRect DrawRect,
    double CornerRadius,
    PixelRect OuterFootprint
);

/// <summary>
/// Shared highlight border placement geometry and validation helpers used by both <see cref="SvgRenderer"/>
/// and <c>Graft.Docs.Skia.SkiaAnnotationRenderer</c>.
/// </summary>
internal static class HighlightGeometry
{
    public static ResolvedHighlightGeometry Compute(
        PixelRect target,
        double strokeWidth,
        double cornerRadius,
        HighlightBorderPlacement placement,
        double offsetPx
    )
    {
        if (!double.IsFinite(target.X) || !double.IsFinite(target.Y) || !double.IsFinite(target.Width) || !double.IsFinite(target.Height))
        {
            throw new ArgumentOutOfRangeException(nameof(target), target, "Target rectangle coordinates and dimensions must be finite.");
        }

        if (!double.IsFinite(strokeWidth) || strokeWidth <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(strokeWidth), strokeWidth, "Stroke width must be finite and positive.");
        }

        if (!double.IsFinite(cornerRadius) || cornerRadius < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(cornerRadius), cornerRadius, "Corner radius must be finite and non-negative.");
        }

        ValidateBorderPlacement(placement, nameof(placement));
        ValidateBorderOffsetPx(offsetPx, nameof(offsetPx));

        if (target.Width <= 0.0 || target.Height <= 0.0)
        {
            return new ResolvedHighlightGeometry(HighlightDrawMode.Skip, default, 0.0, target);
        }

        switch (placement)
        {
            case HighlightBorderPlacement.Center:
            {
                var halfStroke = strokeWidth / 2.0;
                var drawRect = new PixelRect(
                    target.X - offsetPx,
                    target.Y - offsetPx,
                    target.Width + (2.0 * offsetPx),
                    target.Height + (2.0 * offsetPx)
                );
                var drawRadius = cornerRadius > 0.0 ? cornerRadius + offsetPx : 0.0;
                var outer = new PixelRect(
                    target.X - offsetPx - halfStroke,
                    target.Y - offsetPx - halfStroke,
                    target.Width + (2.0 * offsetPx) + strokeWidth,
                    target.Height + (2.0 * offsetPx) + strokeWidth
                );
                return new ResolvedHighlightGeometry(HighlightDrawMode.Stroke, drawRect, drawRadius, outer);
            }

            case HighlightBorderPlacement.Outside:
            {
                var delta = offsetPx + (strokeWidth / 2.0);
                var drawRect = new PixelRect(target.X - delta, target.Y - delta, target.Width + (2.0 * delta), target.Height + (2.0 * delta));
                var drawRadius = cornerRadius > 0.0 ? cornerRadius + delta : 0.0;
                var outerExpand = offsetPx + strokeWidth;
                var outer = new PixelRect(
                    target.X - outerExpand,
                    target.Y - outerExpand,
                    target.Width + (2.0 * outerExpand),
                    target.Height + (2.0 * outerExpand)
                );
                return new ResolvedHighlightGeometry(HighlightDrawMode.Stroke, drawRect, drawRadius, outer);
            }

            case HighlightBorderPlacement.Inside:
            {
                var availW = target.Width - (2.0 * offsetPx);
                var availH = target.Height - (2.0 * offsetPx);
                if (availW <= 0.0 || availH <= 0.0)
                {
                    return new ResolvedHighlightGeometry(HighlightDrawMode.Skip, default, 0.0, target);
                }

                if (availW <= strokeWidth || availH <= strokeWidth)
                {
                    var fillRect = new PixelRect(target.X + offsetPx, target.Y + offsetPx, availW, availH);
                    var fillRadius = Math.Max(0.0, cornerRadius - offsetPx);
                    return new ResolvedHighlightGeometry(HighlightDrawMode.Fill, fillRect, fillRadius, target);
                }

                var halfStroke = strokeWidth / 2.0;
                var strokeRect = new PixelRect(
                    target.X + offsetPx + halfStroke,
                    target.Y + offsetPx + halfStroke,
                    availW - strokeWidth,
                    availH - strokeWidth
                );
                var strokeRadius = Math.Max(0.0, cornerRadius - offsetPx - halfStroke);
                return new ResolvedHighlightGeometry(HighlightDrawMode.Stroke, strokeRect, strokeRadius, target);
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(placement), placement, "Unsupported highlight border placement.");
        }
    }

    public static void ValidateBorderPlacement(HighlightBorderPlacement placement, string paramName)
    {
        if (!Enum.IsDefined(placement))
        {
            throw new ArgumentOutOfRangeException(paramName, placement, "Unsupported highlight border placement.");
        }
    }

    public static void ValidateBorderOffsetPx(double offsetPx, string paramName)
    {
        if (!double.IsFinite(offsetPx) || offsetPx < 0.0)
        {
            throw new ArgumentOutOfRangeException(paramName, offsetPx, "Border offset must be a finite non-negative number.");
        }
    }

    public static void ValidateHighlightOptions(HighlightOptions options, string paramName = "options")
    {
        ArgumentNullException.ThrowIfNull(options, paramName);
        if (options.BorderPlacement is { } placement)
        {
            ValidateBorderPlacement(placement, paramName);
        }

        if (options.BorderOffsetPx is { } offsetPx)
        {
            ValidateBorderOffsetPx(offsetPx, paramName);
        }
    }

    public static string ToWireString(HighlightBorderPlacement placement) =>
        placement switch
        {
            HighlightBorderPlacement.Center => "center",
            HighlightBorderPlacement.Inside => "inside",
            HighlightBorderPlacement.Outside => "outside",
            _ => throw new ArgumentOutOfRangeException(nameof(placement), placement, "Unsupported highlight border placement."),
        };

    public static bool TryParse(string? value, out HighlightBorderPlacement placement)
    {
        switch (value)
        {
            case "center":
                placement = HighlightBorderPlacement.Center;
                return true;
            case "inside":
                placement = HighlightBorderPlacement.Inside;
                return true;
            case "outside":
                placement = HighlightBorderPlacement.Outside;
                return true;
            default:
                placement = default;
                return false;
        }
    }
}
