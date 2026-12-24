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
/// <param name="Bubble">Bubble rectangle in image pixels.</param>
/// <param name="AnchorX">Leader line anchor X on the target rectangle.</param>
/// <param name="AnchorY">Leader line anchor Y on the target rectangle.</param>
/// <param name="Side">Chosen side (<see cref="CalloutPlacement.Top"/>, <see cref="CalloutPlacement.Bottom"/>, <see cref="CalloutPlacement.Left"/>, or <see cref="CalloutPlacement.Right"/>).</param>
public readonly record struct ResolvedCalloutLayout(PixelRect Bubble, double AnchorX, double AnchorY, CalloutPlacement Side);

/// <summary>
/// Computed placement geometry for a circle or horizontal pill badge.
/// </summary>
/// <param name="Bounds">Badge bounding box in image pixels.</param>
/// <param name="CenterX">Badge center X coordinate in image pixels.</param>
/// <param name="CenterY">Badge center Y coordinate in image pixels.</param>
/// <param name="Radius">Badge circle radius or pill corner radius in image pixels.</param>
public readonly record struct ResolvedBadgeLayout(PixelRect Bounds, double CenterX, double CenterY, double Radius)
{
    /// <summary>
    /// Gets a value indicating whether the badge expands into a horizontal rounded pill rather than a circle.
    /// </summary>
    public bool IsPill { get; init; }

    /// <summary>
    /// Gets the horizontal text anchor X coordinate inside the badge (accounts for asymmetric horizontal padding).
    /// </summary>
    public double TextCenterX { get; init; } = CenterX;
}

/// <summary>
/// Deterministic layout engine that places badges and callout bubbles without overlapping obstacles or clipping outside the image.
/// </summary>
public static class CalloutLayoutEngine
{
    private const double LegacyMarginPx = 8.0;
    private const double StrictEdgeMarginPx = 4.0;
    private const double GapPx = 12.0;
    private const double BadgeInitialGapPx = 2.0;
    private const double TagGapPx = CalloutPathGeometry.TagPointerHeight;
    private const double MinBubbleWidth = 64.0;
    private const double MinTagBubbleWidth = 36.0;
    private const double HorizontalPadding = 20.0;
    private const double BubbleHeight = 32.0;
    private const double SlideStridePx = 16.0;
    private const int MaxBlockingObstaclesReported = 16;

    private static readonly double[] CalloutGapRings = [12.0, 24.0, 40.0, 64.0, 96.0, 140.0];
    private static readonly double[] TagCalloutGapRings = [TagGapPx, 12.0, 24.0, 40.0, 64.0, 96.0, 140.0];
    private static readonly double[] BadgeGapRings = [2.0, 8.0, 16.0, 28.0, 44.0];
    private static readonly double[] BadgeSlideOffsets = [12.0, -12.0, 24.0, -24.0, 36.0, -36.0];
    private static readonly CalloutPlacement[] AutoSideOrder =
    [
        CalloutPlacement.Top,
        CalloutPlacement.Bottom,
        CalloutPlacement.Right,
        CalloutPlacement.Left,
    ];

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
    /// Computes deterministic placements for all badges and callouts in <paramref name="document"/>.
    /// </summary>
    /// <param name="document">Annotated screenshot document specifying bounds, obstacles, theme, annotations, and layout mode.</param>
    /// <returns>An immutable <see cref="AnnotationLayoutPlan"/> shared across SVG and baked PNG renderers.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Canvas dimensions or <see cref="AnnotatedScreenshot.LayoutMode"/> are invalid.</exception>
    /// <exception cref="AnnotationLayoutException">
    /// Thrown under <see cref="AnnotationLayoutMode.Strict"/> when any badge or callout has no collision-free slot inside the canvas.
    /// </exception>
    public static AnnotationLayoutPlan ComputeLayout(AnnotatedScreenshot document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var canvasWidth = document.Screenshot.PixelWidth;
        var canvasHeight = document.Screenshot.PixelHeight;
        if (canvasWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(document), canvasWidth, "Screenshot pixel width must be positive.");
        }

        if (canvasHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(document), canvasHeight, "Screenshot pixel height must be positive.");
        }

        if (!Enum.IsDefined(document.LayoutMode))
        {
            throw new ArgumentOutOfRangeException(nameof(document), document.LayoutMode, "Unsupported annotation layout mode.");
        }

        var theme = document.Theme;
        SvgRenderer.ValidateTheme(theme);
        AnnotationStyleResolver.ValidateDocumentAnnotations(document);

        var obstacles = BuildObstacleContext(document, theme);
        var placedBadges = new Dictionary<int, ResolvedBadgeLayout>();
        var placedCallouts = new Dictionary<int, ResolvedCalloutLayout>();

        // Phase 1: place all badges first (compact markers anchored tightly to targets).
        for (var i = 0; i < document.Annotations.Count; i++)
        {
            var annotation = document.Annotations[i];
            if (!string.Equals(annotation.Type, AnnotationSpec.BadgeType, StringComparison.Ordinal))
            {
                continue;
            }

            var targetRect = document.ResolveBounds(annotation);
            var anchorBase = obstacles.AnchorBasesByTargetRect.TryGetValue(targetRect, out var highlightedBase) ? highlightedBase : targetRect;
            var targetIdLabel = annotation.TargetId ?? SvgRenderer.FormatTargetAttribute(annotation);

            var badgeLabel = AnnotationStyleResolver.ResolveBadgeText(annotation);
            var badgeStyle = AnnotationStyleResolver.ResolveBadge(theme, annotation.Style);
            var badgeMetrics = BadgeGeometry.Compute(
                anchorBase,
                badgeLabel,
                theme.BadgeRadius,
                badgeStyle.FontSize,
                badgeStyle.NumericFontWeight,
                badgeStyle.Padding,
                canvasWidth,
                canvasHeight
            );
            var badgeRingHalfStroke = badgeStyle.StrokeWidth / 2.0;
            var (resolvedBadge, outerFootprint) = PlaceBadgeCore(
                i,
                targetIdLabel,
                badgeLabel,
                anchorBase,
                badgeMetrics,
                badgeRingHalfStroke,
                canvasWidth,
                canvasHeight,
                obstacles,
                document.LayoutMode
            );
            placedBadges[i] = resolvedBadge;
            obstacles.PlacedAnnotations.Add(outerFootprint);
        }

        // Phase 2: place all callouts in declaration order.
        for (var i = 0; i < document.Annotations.Count; i++)
        {
            var annotation = document.Annotations[i];
            if (!string.Equals(annotation.Type, AnnotationSpec.CalloutType, StringComparison.Ordinal))
            {
                continue;
            }

            var targetRect = document.ResolveBounds(annotation);
            var anchorBase = obstacles.AnchorBasesByTargetRect.TryGetValue(targetRect, out var highlightedBase) ? highlightedBase : targetRect;
            var targetIdLabel = annotation.TargetId ?? SvgRenderer.FormatTargetAttribute(annotation);

            var sanitizedLabel = SvgRenderer.SanitizeXmlText(annotation.Label ?? string.Empty);
            var calloutStyle = AnnotationStyleResolver.ResolveCallout(theme, annotation);
            var (bubbleW, bubbleH) = EstimateBubbleSize(
                sanitizedLabel,
                calloutStyle.FontSize,
                calloutStyle.Padding,
                calloutStyle.NumericFontWeight,
                calloutStyle.CalloutStyle
            );
            var halfCalloutBorder = calloutStyle.StrokeWidth / 2.0;
            var preferred = annotation.Placement ?? CalloutPlacement.Auto;
            if (!Enum.IsDefined(preferred))
            {
                throw new ArgumentOutOfRangeException(nameof(document), preferred, "Unsupported callout placement.");
            }

            var (resolvedCallout, outerFootprint) = PlaceCalloutCore(
                i,
                targetIdLabel,
                sanitizedLabel,
                anchorBase,
                bubbleW,
                bubbleH,
                halfCalloutBorder,
                calloutStyle.CalloutStyle,
                preferred,
                canvasWidth,
                canvasHeight,
                obstacles,
                document.LayoutMode
            );
            placedCallouts[i] = resolvedCallout;
            obstacles.PlacedAnnotations.Add(outerFootprint);
        }

        return new AnnotationLayoutPlan(placedBadges, placedCallouts);
    }

    /// <summary>
    /// Resolves a callout bubble position around <paramref name="target"/> within <paramref name="imageWidth"/> by <paramref name="imageHeight"/>
    /// using backward-compatible best-effort clamping semantics.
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

    /// <summary>
    /// Resolves a callout bubble position around <paramref name="target"/> using the unified multi-candidate layout engine
    /// under the specified <paramref name="layoutMode"/>.
    /// </summary>
    /// <param name="target">Target element bounding box.</param>
    /// <param name="label">Callout label text.</param>
    /// <param name="preferredPlacement">Requested side or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <param name="imageWidth">Image width in pixels.</param>
    /// <param name="imageHeight">Image height in pixels.</param>
    /// <param name="obstacles">Element rectangles to avoid overlapping.</param>
    /// <param name="existingBubbles">Already-placed callout bubbles to avoid overlapping.</param>
    /// <param name="layoutMode">Strict fail-fast or best-effort fallback mode.</param>
    /// <returns>Resolved bubble rectangle, leader anchor, and chosen side.</returns>
    /// <exception cref="AnnotationLayoutException">
    /// Thrown when <paramref name="layoutMode"/> is <see cref="AnnotationLayoutMode.Strict"/> and no collision-free slot exists.
    /// </exception>
    public static ResolvedCalloutLayout PlaceCallout(
        PixelRect target,
        string label,
        CalloutPlacement preferredPlacement,
        int imageWidth,
        int imageHeight,
        IReadOnlyList<PixelRect> obstacles,
        IReadOnlyList<PixelRect> existingBubbles,
        AnnotationLayoutMode layoutMode
    )
    {
        ValidatePlaceCalloutArgs(target, preferredPlacement, imageWidth, imageHeight, obstacles, existingBubbles);
        if (!Enum.IsDefined(layoutMode))
        {
            throw new ArgumentOutOfRangeException(nameof(layoutMode), layoutMode, "Unsupported annotation layout mode.");
        }

        var (bubbleW, bubbleH) = EstimateBubbleSize(label);
        var context = new ObstacleContext();
        foreach (var obs in obstacles)
        {
            if (obs.Width > 0 && obs.Height > 0)
            {
                context.LeafAndAvoidObstacles.Add(obs);
            }
        }

        if (target.Width > 0 && target.Height > 0)
        {
            context.TargetAndHighlightObstacles.Add(target);
        }

        foreach (var bubble in existingBubbles)
        {
            if (bubble.Width > 0 && bubble.Height > 0)
            {
                context.PlacedAnnotations.Add(bubble);
            }
        }

        var (layout, _) = PlaceCalloutCore(
            annotationIndex: 0,
            targetId: null,
            label: label ?? string.Empty,
            anchorBase: target,
            bubbleW: bubbleW,
            bubbleH: bubbleH,
            halfBorder: 0.0,
            calloutStyle: CalloutStyle.Leader,
            preferredPlacement: preferredPlacement,
            canvasWidth: imageWidth,
            canvasHeight: imageHeight,
            obstacles: context,
            layoutMode: layoutMode
        );
        return layout;
    }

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

    internal static PixelRect ComputeHighlightOuterFootprint(PixelRect target, double strokeWidth) =>
        ComputeHighlightOuterFootprint(target, strokeWidth, cornerRadius: 0.0, HighlightBorderPlacement.Center, borderOffsetPx: 0.0);

    internal static PixelRect ComputeHighlightOuterFootprint(
        PixelRect target,
        double strokeWidth,
        double cornerRadius,
        HighlightBorderPlacement placement,
        double borderOffsetPx
    ) => HighlightGeometry.Compute(target, strokeWidth, cornerRadius, placement, borderOffsetPx).OuterFootprint;

    internal static bool IntersectsSegmentCorridor(PixelRect rect, double x1, double y1, double x2, double y2, double halfWidth)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return false;
        }

        if (SegmentIntersectsRect(x1, y1, x2, y2, rect))
        {
            return true;
        }

        var radiusSq = halfWidth * halfWidth;
        if (DistanceSqPointToRect(x1, y1, rect) <= radiusSq || DistanceSqPointToRect(x2, y2, rect) <= radiusSq)
        {
            return true;
        }

        return DistanceSqPointToSegment(rect.X, rect.Y, x1, y1, x2, y2) <= radiusSq
            || DistanceSqPointToSegment(rect.Right, rect.Y, x1, y1, x2, y2) <= radiusSq
            || DistanceSqPointToSegment(rect.X, rect.Bottom, x1, y1, x2, y2) <= radiusSq
            || DistanceSqPointToSegment(rect.Right, rect.Bottom, x1, y1, x2, y2) <= radiusSq;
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
        ValidatePlaceCalloutArgs(target, preferredPlacement, imageWidth, imageHeight, obstacles, existingBubbles);

        var (bubbleW, bubbleH) = estimatedSize;
        bubbleW = Math.Min(bubbleW, Math.Min(imageWidth, Math.Max(1.0, imageWidth - (2 * LegacyMarginPx))));
        bubbleH = Math.Min(bubbleH, Math.Min(imageHeight, Math.Max(1.0, imageHeight - (2 * LegacyMarginPx))));

        CalloutPlacement[] sides = preferredPlacement == CalloutPlacement.Auto ? AutoSideOrder : [preferredPlacement];

        ResolvedCalloutLayout? best = null;
        var bestScore = double.PositiveInfinity;

        foreach (var side in sides)
        {
            var raw = CandidateBubble(target, bubbleW, bubbleH, side, gapPx);
            var clipPenalty = ComputeClipPenalty(raw, imageWidth, imageHeight, LegacyMarginPx);
            var clamped = Clamp(raw, imageWidth, imageHeight, LegacyMarginPx);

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

    private static ObstacleContext BuildObstacleContext(AnnotatedScreenshot document, AnnotationTheme theme)
    {
        var context = new ObstacleContext();
        var seenLeaf = new HashSet<PixelRect>();
        var seenTarget = new HashSet<PixelRect>();

        foreach (var obstacle in document.Screenshot.Obstacles)
        {
            if (obstacle.Width > 0 && obstacle.Height > 0)
            {
                var rect = new PixelRect(obstacle.X, obstacle.Y, obstacle.Width, obstacle.Height);
                if (seenLeaf.Add(rect))
                {
                    context.LeafAndAvoidObstacles.Add(rect);
                }
            }
        }

        foreach (var avoid in document.AvoidObstacles)
        {
            if (avoid.Width > 0 && avoid.Height > 0 && seenLeaf.Add(avoid))
            {
                context.LeafAndAvoidObstacles.Add(avoid);
            }
        }

        foreach (var bound in document.Bounds)
        {
            if (bound.Width > 0 && bound.Height > 0)
            {
                var rect = new PixelRect(bound.X, bound.Y, bound.Width, bound.Height);
                if (seenTarget.Add(rect))
                {
                    context.TargetAndHighlightObstacles.Add(rect);
                }
            }
        }

        foreach (var annotation in document.Annotations)
        {
            if (string.Equals(annotation.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal))
            {
                var rect = document.ResolveBounds(annotation);
                var hlStyle = AnnotationStyleResolver.ResolveHighlight(theme, annotation.Style);
                var placement = annotation.BorderPlacement ?? theme.HighlightBorderPlacement ?? HighlightBorderPlacement.Center;
                var offsetPx = annotation.BorderOffsetPx ?? theme.HighlightBorderOffsetPx ?? 0.0;
                var geometry = HighlightGeometry.Compute(rect, hlStyle.StrokeWidth, hlStyle.CornerRadius, placement, offsetPx);
                if (geometry.DrawMode == HighlightDrawMode.Skip)
                {
                    continue;
                }

                if (rect.Width > 0 && rect.Height > 0 && seenTarget.Add(rect))
                {
                    context.TargetAndHighlightObstacles.Add(rect);
                }

                var outer = geometry.OuterFootprint;
                if (outer.Width > 0 && outer.Height > 0 && seenTarget.Add(outer))
                {
                    context.TargetAndHighlightObstacles.Add(outer);
                }

                if (context.AnchorBasesByTargetRect.TryGetValue(rect, out var existing))
                {
                    context.AnchorBasesByTargetRect[rect] = UnionRect(existing, outer);
                }
                else
                {
                    context.AnchorBasesByTargetRect[rect] = outer;
                }
            }
            else if (string.Equals(annotation.Type, AnnotationSpec.ArrowType, StringComparison.Ordinal))
            {
                var (from, to) = document.ResolveArrowBounds(annotation);
                if (from.Width > 0 && from.Height > 0 && seenTarget.Add(from))
                {
                    context.TargetAndHighlightObstacles.Add(from);
                }

                if (to.Width > 0 && to.Height > 0 && seenTarget.Add(to))
                {
                    context.TargetAndHighlightObstacles.Add(to);
                }

                var x1 = from.CenterX;
                var y1 = from.CenterY;
                var x2 = to.CenterX;
                var y2 = to.CenterY;
                var arrowStyle = AnnotationStyleResolver.ResolveArrow(theme, annotation.Style);
                context.ArrowCorridors.Add(new ArrowCorridor(x1, y1, x2, y2, (arrowStyle.StrokeWidth / 2.0) + 2.0));

                if (!string.IsNullOrWhiteSpace(annotation.Label))
                {
                    var sanitized = SvgRenderer.SanitizeXmlText(annotation.Label);
                    var labelW = AnnotationTextMetrics.EstimateTextWidth(sanitized, arrowStyle.FontSize, arrowStyle.NumericFontWeight) + 8.0;
                    var labelH = arrowStyle.FontSize + 4.0;
                    var midX = (x1 + x2) / 2.0;
                    var baselineY = ((y1 + y2) / 2.0) - 6.0;
                    var labelRect = new PixelRect(midX - (labelW / 2.0), baselineY - arrowStyle.FontSize, labelW, labelH);
                    if (seenTarget.Add(labelRect))
                    {
                        context.TargetAndHighlightObstacles.Add(labelRect);
                    }
                }
            }
            else if (annotation.TargetIds is not null || annotation.Rect is not null)
            {
                var rect = document.ResolveBounds(annotation);
                if (rect.Width > 0 && rect.Height > 0 && seenTarget.Add(rect))
                {
                    context.TargetAndHighlightObstacles.Add(rect);
                }
            }
        }

        return context;
    }

    private static (ResolvedBadgeLayout Layout, PixelRect OuterFootprint) PlaceBadgeCore(
        int annotationIndex,
        string? targetId,
        string label,
        PixelRect anchorBase,
        BadgeLayout badgeMetrics,
        double ringHalfStroke,
        int canvasWidth,
        int canvasHeight,
        ObstacleContext obstacles,
        AnnotationLayoutMode layoutMode
    )
    {
        var outerW = badgeMetrics.Width + (2.0 * ringHalfStroke);
        var outerH = badgeMetrics.Height + (2.0 * ringHalfStroke);
        var halfOuterW = outerW / 2.0;
        var halfOuterH = outerH / 2.0;
        var textOffsetX = badgeMetrics.TextCenterX - badgeMetrics.CenterX;
        var marginX = EffectiveMargin(canvasWidth, outerW, StrictEdgeMarginPx);
        var marginY = EffectiveMargin(canvasHeight, outerH, StrictEdgeMarginPx);

        var evaluatedForFallback = new List<PixelRect>();

        // Tier 1: outside corners around anchorBase with gap = 2px.
        var tier1 = GenerateBadgeCornerCandidates(anchorBase, outerW, outerH, BadgeInitialGapPx);
        if (TryPickBestBadge(tier1, anchorBase, canvasWidth, canvasHeight, marginX, marginY, obstacles, evaluatedForFallback, out var winner))
        {
            return ToResolvedBadge(winner, badgeMetrics.Radius, badgeMetrics.IsPill, textOffsetX, ringHalfStroke);
        }

        // Tier 2: outside edge midpoints with gap = 2px.
        var tier2 = GenerateBadgeMidpointCandidates(anchorBase, outerW, outerH, BadgeInitialGapPx);
        if (TryPickBestBadge(tier2, anchorBase, canvasWidth, canvasHeight, marginX, marginY, obstacles, evaluatedForFallback, out winner))
        {
            return ToResolvedBadge(winner, badgeMetrics.Radius, badgeMetrics.IsPill, textOffsetX, ringHalfStroke);
        }

        // Tier 3: symmetric edge slide offsets and expanding distance rings (2, 8, 16, 28, 44 px).
        foreach (var gap in BadgeGapRings)
        {
            var ringCandidates = new List<PixelRect>();
            if (gap > BadgeInitialGapPx)
            {
                ringCandidates.AddRange(GenerateBadgeCornerCandidates(anchorBase, outerW, outerH, gap));
                ringCandidates.AddRange(GenerateBadgeMidpointCandidates(anchorBase, outerW, outerH, gap));
            }

            foreach (var slide in BadgeSlideOffsets)
            {
                ringCandidates.Add(new PixelRect(anchorBase.CenterX - halfOuterW + slide, anchorBase.Y - gap - outerH, outerW, outerH));
                ringCandidates.Add(new PixelRect(anchorBase.X - gap - outerW, anchorBase.CenterY - halfOuterH + slide, outerW, outerH));
                ringCandidates.Add(new PixelRect(anchorBase.Right + gap, anchorBase.CenterY - halfOuterH + slide, outerW, outerH));
                ringCandidates.Add(new PixelRect(anchorBase.CenterX - halfOuterW + slide, anchorBase.Bottom + gap, outerW, outerH));
            }

            // Canvas-margin-aligned slots on the four sides around the target.
            var maxX = Math.Max(marginX, canvasWidth - marginX - outerW);
            var maxY = Math.Max(marginY, canvasHeight - marginY - outerH);
            var clampedX = Math.Clamp(anchorBase.X, marginX, maxX);
            var clampedRightX = Math.Clamp(anchorBase.Right - outerW, marginX, maxX);
            var clampedY = Math.Clamp(anchorBase.Y, marginY, maxY);
            var clampedBottomY = Math.Clamp(anchorBase.Bottom - outerH, marginY, maxY);
            ringCandidates.Add(new PixelRect(clampedX, anchorBase.Y - gap - outerH, outerW, outerH));
            ringCandidates.Add(new PixelRect(clampedRightX, anchorBase.Y - gap - outerH, outerW, outerH));
            ringCandidates.Add(new PixelRect(clampedX, anchorBase.Bottom + gap, outerW, outerH));
            ringCandidates.Add(new PixelRect(clampedRightX, anchorBase.Bottom + gap, outerW, outerH));
            ringCandidates.Add(new PixelRect(anchorBase.X - gap - outerW, clampedY, outerW, outerH));
            ringCandidates.Add(new PixelRect(anchorBase.X - gap - outerW, clampedBottomY, outerW, outerH));
            ringCandidates.Add(new PixelRect(anchorBase.Right + gap, clampedY, outerW, outerH));
            ringCandidates.Add(new PixelRect(anchorBase.Right + gap, clampedBottomY, outerW, outerH));

            if (
                TryPickBestBadge(ringCandidates, anchorBase, canvasWidth, canvasHeight, marginX, marginY, obstacles, evaluatedForFallback, out winner)
            )
            {
                return ToResolvedBadge(winner, badgeMetrics.Radius, badgeMetrics.IsPill, textOffsetX, ringHalfStroke);
            }
        }

        // Tier 4: outer canvas perimeter / canvasPadding margin bands at 16px stride.
        var perimeterCandidates = GeneratePerimeterCandidates(outerW, outerH, canvasWidth, canvasHeight, marginX, marginY);
        if (
            TryPickBestBadge(
                perimeterCandidates,
                anchorBase,
                canvasWidth,
                canvasHeight,
                marginX,
                marginY,
                obstacles,
                evaluatedForFallback,
                out winner
            )
        )
        {
            return ToResolvedBadge(winner, badgeMetrics.Radius, badgeMetrics.IsPill, textOffsetX, ringHalfStroke);
        }

        if (layoutMode == AnnotationLayoutMode.Strict)
        {
            throw CreateLayoutException(
                annotationIndex,
                AnnotationSpec.BadgeType,
                targetId,
                label,
                canvasWidth,
                canvasHeight,
                evaluatedForFallback,
                obstacles
            );
        }

        // BestEffort fallback: choose minimum-penalty clamped badge placement.
        var fallbackCenter = PickBestEffortRect(evaluatedForFallback, anchorBase, outerW, outerH, canvasWidth, canvasHeight, obstacles);
        return ToResolvedBadge(fallbackCenter, badgeMetrics.Radius, badgeMetrics.IsPill, textOffsetX, ringHalfStroke);
    }

    private static (ResolvedCalloutLayout Layout, PixelRect OuterFootprint) PlaceCalloutCore(
        int annotationIndex,
        string? targetId,
        string label,
        PixelRect anchorBase,
        double bubbleW,
        double bubbleH,
        double halfBorder,
        CalloutStyle calloutStyle,
        CalloutPlacement preferredPlacement,
        int canvasWidth,
        int canvasHeight,
        ObstacleContext obstacles,
        AnnotationLayoutMode layoutMode
    )
    {
        var borderTwice = halfBorder * 2.0;
        var outerW = bubbleW + borderTwice;
        var outerH = bubbleH + borderTwice;
        var marginX = EffectiveMargin(canvasWidth, outerW, StrictEdgeMarginPx);
        var marginY = EffectiveMargin(canvasHeight, outerH, StrictEdgeMarginPx);
        var isTag = calloutStyle == CalloutStyle.Tag;
        var gapRings = isTag ? TagCalloutGapRings : CalloutGapRings;
        var initialGap = isTag ? TagGapPx : GapPx;
        var tagPointerHeight = isTag ? CalloutPathGeometry.TagPointerHeight : 0.0;

        CalloutPlacement[] sides = preferredPlacement == CalloutPlacement.Auto ? AutoSideOrder : [preferredPlacement];
        var evaluatedForFallback = new List<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)>();

        // Tier 1-N: expanding gap rings across allowed sides with centered, symmetric slide, and margin-aligned slots.
        foreach (var gap in gapRings)
        {
            var ringCandidates = new List<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)>();
            foreach (var side in sides)
            {
                AddSideCandidatesForRing(ringCandidates, anchorBase, outerW, outerH, side, gap, canvasWidth, canvasHeight, marginX, marginY);
            }

            if (
                TryPickBestCallout(
                    ringCandidates,
                    canvasWidth,
                    canvasHeight,
                    marginX,
                    marginY,
                    tagPointerHeight,
                    obstacles,
                    evaluatedForFallback,
                    out var winner
                )
            )
            {
                return ToResolvedCallout(winner, halfBorder, tagPointerHeight);
            }
        }

        // Explicit-side outer margin band check (stays strictly on the requested side of anchorBase).
        if (preferredPlacement != CalloutPlacement.Auto)
        {
            var sideBand = GenerateExplicitSideMarginCandidates(
                anchorBase,
                outerW,
                outerH,
                preferredPlacement,
                canvasWidth,
                canvasHeight,
                marginX,
                marginY
            );
            if (
                TryPickBestCallout(
                    sideBand,
                    canvasWidth,
                    canvasHeight,
                    marginX,
                    marginY,
                    tagPointerHeight,
                    obstacles,
                    evaluatedForFallback,
                    out var sideWinner
                )
            )
            {
                return ToResolvedCallout(sideWinner, halfBorder, tagPointerHeight);
            }
        }
        else
        {
            // Auto diagonal corner slots across the same gap rings.
            foreach (var gap in gapRings)
            {
                var diagCandidates = GenerateDiagonalCalloutCandidates(anchorBase, outerW, outerH, gap, canvasWidth, canvasHeight, marginX, marginY);
                if (
                    TryPickBestCallout(
                        diagCandidates,
                        canvasWidth,
                        canvasHeight,
                        marginX,
                        marginY,
                        tagPointerHeight,
                        obstacles,
                        evaluatedForFallback,
                        out var diagWinner
                    )
                )
                {
                    return ToResolvedCallout(diagWinner, halfBorder, tagPointerHeight);
                }
            }

            // Auto four outer canvas-perimeter / canvasPadding margin bands at 16px stride.
            var perimeterRects = GeneratePerimeterCandidates(outerW, outerH, canvasWidth, canvasHeight, marginX, marginY);
            var perimeterCandidates = new List<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)>(perimeterRects.Count);
            foreach (var rect in perimeterRects)
            {
                var side = InferSideFromCenter(anchorBase, rect);
                var (ax, ay) = AnchorPoint(anchorBase, side);
                perimeterCandidates.Add((rect, side, ax, ay));
            }

            if (
                TryPickBestCallout(
                    perimeterCandidates,
                    canvasWidth,
                    canvasHeight,
                    marginX,
                    marginY,
                    tagPointerHeight,
                    obstacles,
                    evaluatedForFallback,
                    out var perimWinner
                )
            )
            {
                return ToResolvedCallout(perimWinner, halfBorder, tagPointerHeight);
            }
        }

        if (layoutMode == AnnotationLayoutMode.Strict)
        {
            var failedRects = new List<PixelRect>(evaluatedForFallback.Count);
            foreach (var item in evaluatedForFallback)
            {
                failedRects.Add(ExpandForTagPointer(item.Outer, item.Side, tagPointerHeight));
            }

            throw CreateLayoutException(
                annotationIndex,
                AnnotationSpec.CalloutType,
                targetId,
                label,
                canvasWidth,
                canvasHeight,
                failedRects,
                obstacles
            );
        }

        // BestEffort fallback: clamp size if wider/taller than canvas, then pick lowest-penalty clamped candidate.
        var clampedBubbleW = Math.Min(bubbleW, Math.Min(canvasWidth, Math.Max(1.0, canvasWidth - (2 * StrictEdgeMarginPx))));
        var clampedBubbleH = Math.Min(bubbleH, Math.Min(canvasHeight, Math.Max(1.0, canvasHeight - (2 * StrictEdgeMarginPx))));
        var clampedOuterW = Math.Min(clampedBubbleW + borderTwice, canvasWidth);
        var clampedOuterH = Math.Min(clampedBubbleH + borderTwice, canvasHeight);

        (PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)? best = null;
        var bestScore = double.PositiveInfinity;

        if (evaluatedForFallback.Count == 0)
        {
            foreach (var side in sides)
            {
                var raw = CandidateBubble(anchorBase, clampedOuterW, clampedOuterH, side, initialGap);
                var (ax, ay) = AnchorPoint(anchorBase, side);
                evaluatedForFallback.Add((raw, side, ax, ay));
            }
        }

        foreach (var candidate in evaluatedForFallback)
        {
            var sized = new PixelRect(candidate.Outer.X, candidate.Outer.Y, clampedOuterW, clampedOuterH);
            var clipPenalty = ComputeClipPenalty(sized, canvasWidth, canvasHeight, StrictEdgeMarginPx);
            var clamped = Clamp(sized, canvasWidth, canvasHeight, StrictEdgeMarginPx);
            var collisionRect = ExpandForTagPointer(clamped, candidate.Side, tagPointerHeight);
            var penalty = (clipPenalty * 10.0) + ComputeObstaclePenalty(collisionRect, obstacles);
            var distSq = DistanceSq(candidate.AnchorX, candidate.AnchorY, clamped.CenterX, clamped.CenterY);
            var score = penalty + (Math.Sqrt(distSq) * 0.01);
            if (best is null || score < bestScore)
            {
                bestScore = score;
                best = (clamped, candidate.Side, candidate.AnchorX, candidate.AnchorY);
            }
        }

        var chosen = best!.Value;
        return ToResolvedCallout(chosen, halfBorder, tagPointerHeight);
    }

    private static PixelRect ExpandForTagPointer(PixelRect rect, CalloutPlacement side, double tagPointerHeight)
    {
        if (tagPointerHeight <= 0)
        {
            return rect;
        }

        // Tag pointer extends from the target-facing edge (opposite to bubble placement side).
        return side switch
        {
            CalloutPlacement.Top => new PixelRect(rect.X, rect.Y, rect.Width, rect.Height + tagPointerHeight),
            CalloutPlacement.Bottom => new PixelRect(rect.X, rect.Y - tagPointerHeight, rect.Width, rect.Height + tagPointerHeight),
            CalloutPlacement.Left => new PixelRect(rect.X, rect.Y, rect.Width + tagPointerHeight, rect.Height),
            CalloutPlacement.Right => new PixelRect(rect.X - tagPointerHeight, rect.Y, rect.Width + tagPointerHeight, rect.Height),
            _ => rect,
        };
    }

    private static List<PixelRect> GenerateBadgeCornerCandidates(PixelRect anchorBase, double width, double height, double gap)
    {
        var l = anchorBase.X;
        var r = anchorBase.Right;
        var t = anchorBase.Y;
        var b = anchorBase.Bottom;

        return
        [
            new PixelRect(l, t - gap - height, width, height),
            new PixelRect(l - gap - width, t, width, height),
            new PixelRect(l - gap - width, t - gap - height, width, height),
            new PixelRect(r - width, t - gap - height, width, height),
            new PixelRect(r + gap, t, width, height),
            new PixelRect(r + gap, t - gap - height, width, height),
            new PixelRect(l, b + gap, width, height),
            new PixelRect(l - gap - width, b - height, width, height),
            new PixelRect(l - gap - width, b + gap, width, height),
            new PixelRect(r - width, b + gap, width, height),
            new PixelRect(r + gap, b - height, width, height),
            new PixelRect(r + gap, b + gap, width, height),
        ];
    }

    private static List<PixelRect> GenerateBadgeMidpointCandidates(PixelRect anchorBase, double width, double height, double gap)
    {
        var halfW = width / 2.0;
        var halfH = height / 2.0;
        return
        [
            new PixelRect(anchorBase.CenterX - halfW, anchorBase.Y - gap - height, width, height),
            new PixelRect(anchorBase.X - gap - width, anchorBase.CenterY - halfH, width, height),
            new PixelRect(anchorBase.Right + gap, anchorBase.CenterY - halfH, width, height),
            new PixelRect(anchorBase.CenterX - halfW, anchorBase.Bottom + gap, width, height),
        ];
    }

    private static List<PixelRect> GeneratePerimeterCandidates(
        double width,
        double height,
        int canvasWidth,
        int canvasHeight,
        double marginX,
        double marginY
    )
    {
        var list = new List<PixelRect>();
        if (
            !double.IsFinite(width)
            || !double.IsFinite(height)
            || !double.IsFinite(marginX)
            || !double.IsFinite(marginY)
            || !double.IsFinite(SlideStridePx)
            || SlideStridePx <= 0
            || width > canvasWidth
            || height > canvasHeight
        )
        {
            return list;
        }

        var maxX = Math.Max(marginX, canvasWidth - marginX - width);
        var maxY = Math.Max(marginY, canvasHeight - marginY - height);
        if (!double.IsFinite(maxX) || !double.IsFinite(maxY))
        {
            return list;
        }

        for (var x = marginX; x < maxX; )
        {
            list.Add(new PixelRect(x, marginY, width, height));
            list.Add(new PixelRect(x, maxY, width, height));
            var nextX = x + SlideStridePx;
            if (!double.IsFinite(nextX) || nextX <= x)
            {
                break;
            }

            x = nextX;
        }

        list.Add(new PixelRect(maxX, marginY, width, height));
        list.Add(new PixelRect(maxX, maxY, width, height));

        for (var y = marginY; y < maxY; )
        {
            list.Add(new PixelRect(marginX, y, width, height));
            list.Add(new PixelRect(maxX, y, width, height));
            var nextY = y + SlideStridePx;
            if (!double.IsFinite(nextY) || nextY <= y)
            {
                break;
            }

            y = nextY;
        }

        list.Add(new PixelRect(marginX, maxY, width, height));
        list.Add(new PixelRect(maxX, maxY, width, height));
        return list;
    }

    private static void AddSideCandidatesForRing(
        List<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)> list,
        PixelRect anchorBase,
        double outerW,
        double outerH,
        CalloutPlacement side,
        double gap,
        int canvasWidth,
        int canvasHeight,
        double marginX,
        double marginY
    )
    {
        var (ax, ay) = AnchorPoint(anchorBase, side);
        var centered = CandidateBubble(anchorBase, outerW, outerH, side, gap);
        list.Add((centered, side, ax, ay));

        var maxX = Math.Max(marginX, canvasWidth - marginX - outerW);
        var maxY = Math.Max(marginY, canvasHeight - marginY - outerH);

        if (side is CalloutPlacement.Top or CalloutPlacement.Bottom)
        {
            var y = centered.Y;
            if (!double.IsFinite(y) || !double.IsFinite(marginX) || !double.IsFinite(maxX) || maxX < marginX)
            {
                return;
            }

            AddSlidingCandidates(list, centered.X, marginX, maxX, y, outerW, outerH, side, ax, ay, horizontal: true);
            list.Add((new PixelRect(marginX, y, outerW, outerH), side, ax, ay));
            list.Add((new PixelRect(maxX, y, outerW, outerH), side, ax, ay));
        }
        else
        {
            var x = centered.X;
            if (!double.IsFinite(x) || !double.IsFinite(marginY) || !double.IsFinite(maxY) || maxY < marginY)
            {
                return;
            }

            AddSlidingCandidates(list, centered.Y, marginY, maxY, x, outerW, outerH, side, ax, ay, horizontal: false);
            list.Add((new PixelRect(x, marginY, outerW, outerH), side, ax, ay));
            list.Add((new PixelRect(x, maxY, outerW, outerH), side, ax, ay));
        }
    }

    private static void AddSlidingCandidates(
        List<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)> list,
        double centeredCoord,
        double minCoord,
        double maxCoord,
        double fixedCoord,
        double outerW,
        double outerH,
        CalloutPlacement side,
        double ax,
        double ay,
        bool horizontal
    )
    {
        if (!double.IsFinite(centeredCoord) || !double.IsFinite(SlideStridePx) || SlideStridePx <= 0)
        {
            return;
        }

        // Clamp the slide origin to the valid canvas band so out-of-range targets cannot trigger unbounded loops or IEEE-754 stalls.
        var origin = Math.Clamp(centeredCoord, minCoord, maxCoord);
        var span = maxCoord - minCoord;
        if (!double.IsFinite(span) || span <= 0)
        {
            return;
        }

        var maxSlide = Math.Min(span, Math.Max(origin - minCoord, maxCoord - origin));
        for (var delta = SlideStridePx; delta <= maxSlide; )
        {
            var positive = origin + delta;
            if (positive <= maxCoord + 0.001)
            {
                var rect = horizontal ? new PixelRect(positive, fixedCoord, outerW, outerH) : new PixelRect(fixedCoord, positive, outerW, outerH);
                list.Add((rect, side, ax, ay));
            }

            var negative = origin - delta;
            if (negative >= minCoord - 0.001)
            {
                var rect = horizontal ? new PixelRect(negative, fixedCoord, outerW, outerH) : new PixelRect(fixedCoord, negative, outerW, outerH);
                list.Add((rect, side, ax, ay));
            }

            var nextDelta = delta + SlideStridePx;
            if (!double.IsFinite(nextDelta) || nextDelta <= delta)
            {
                break;
            }

            delta = nextDelta;
        }
    }

    private static List<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)> GenerateExplicitSideMarginCandidates(
        PixelRect anchorBase,
        double outerW,
        double outerH,
        CalloutPlacement side,
        int canvasWidth,
        int canvasHeight,
        double marginX,
        double marginY
    )
    {
        var list = new List<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)>();
        if (
            !double.IsFinite(outerW)
            || !double.IsFinite(outerH)
            || !double.IsFinite(marginX)
            || !double.IsFinite(marginY)
            || !double.IsFinite(SlideStridePx)
            || SlideStridePx <= 0
            || outerW > canvasWidth
            || outerH > canvasHeight
        )
        {
            return list;
        }

        var (ax, ay) = AnchorPoint(anchorBase, side);
        var maxX = Math.Max(marginX, canvasWidth - marginX - outerW);
        var maxY = Math.Max(marginY, canvasHeight - marginY - outerH);
        if (!double.IsFinite(maxX) || !double.IsFinite(maxY))
        {
            return list;
        }

        switch (side)
        {
            case CalloutPlacement.Top:
                if (marginY + outerH <= anchorBase.Y)
                {
                    AddAxisBandCandidates(list, marginX, maxX, marginY, outerW, outerH, side, ax, ay, horizontal: true);
                }

                break;

            case CalloutPlacement.Bottom:
                if (maxY >= anchorBase.Bottom)
                {
                    AddAxisBandCandidates(list, marginX, maxX, maxY, outerW, outerH, side, ax, ay, horizontal: true);
                }

                break;

            case CalloutPlacement.Left:
                if (marginX + outerW <= anchorBase.X)
                {
                    AddAxisBandCandidates(list, marginY, maxY, marginX, outerW, outerH, side, ax, ay, horizontal: false);
                }

                break;

            case CalloutPlacement.Right:
                if (maxX >= anchorBase.Right)
                {
                    AddAxisBandCandidates(list, marginY, maxY, maxX, outerW, outerH, side, ax, ay, horizontal: false);
                }

                break;
        }

        return list;
    }

    private static void AddAxisBandCandidates(
        List<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)> list,
        double minCoord,
        double maxCoord,
        double fixedCoord,
        double outerW,
        double outerH,
        CalloutPlacement side,
        double ax,
        double ay,
        bool horizontal
    )
    {
        for (var pos = minCoord; pos < maxCoord; )
        {
            var rect = horizontal ? new PixelRect(pos, fixedCoord, outerW, outerH) : new PixelRect(fixedCoord, pos, outerW, outerH);
            list.Add((rect, side, ax, ay));
            var nextPos = pos + SlideStridePx;
            if (!double.IsFinite(nextPos) || nextPos <= pos)
            {
                break;
            }

            pos = nextPos;
        }

        var endRect = horizontal ? new PixelRect(maxCoord, fixedCoord, outerW, outerH) : new PixelRect(fixedCoord, maxCoord, outerW, outerH);
        list.Add((endRect, side, ax, ay));
    }

    private static List<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)> GenerateDiagonalCalloutCandidates(
        PixelRect anchorBase,
        double outerW,
        double outerH,
        double gap,
        int canvasWidth,
        int canvasHeight,
        double marginX,
        double marginY
    )
    {
        var maxX = Math.Max(marginX, canvasWidth - marginX - outerW);
        var maxY = Math.Max(marginY, canvasHeight - marginY - outerH);

        PixelRect[] rawRects =
        [
            new PixelRect(anchorBase.Right + gap, anchorBase.Y - gap - outerH, outerW, outerH),
            new PixelRect(anchorBase.X - gap - outerW, anchorBase.Y - gap - outerH, outerW, outerH),
            new PixelRect(anchorBase.Right + gap, anchorBase.Bottom + gap, outerW, outerH),
            new PixelRect(anchorBase.X - gap - outerW, anchorBase.Bottom + gap, outerW, outerH),
            new PixelRect(Math.Clamp(anchorBase.Right + gap, marginX, maxX), marginY, outerW, outerH),
            new PixelRect(marginX, Math.Clamp(anchorBase.Y - gap - outerH, marginY, maxY), outerW, outerH),
            new PixelRect(maxX, Math.Clamp(anchorBase.Bottom + gap, marginY, maxY), outerW, outerH),
            new PixelRect(marginX, maxY, outerW, outerH),
        ];

        var list = new List<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)>(rawRects.Length);
        foreach (var rect in rawRects)
        {
            var side = InferSideFromCenter(anchorBase, rect);
            var (ax, ay) = AnchorPoint(anchorBase, side);
            list.Add((rect, side, ax, ay));
        }

        return list;
    }

    private static bool TryPickBestBadge(
        IReadOnlyList<PixelRect> candidates,
        PixelRect anchorBase,
        int canvasWidth,
        int canvasHeight,
        double marginX,
        double marginY,
        ObstacleContext obstacles,
        List<PixelRect> evaluatedForFallback,
        out PixelRect winner
    )
    {
        var found = false;
        winner = default;
        var bestDistSq = double.PositiveInfinity;

        for (var i = 0; i < candidates.Count; i++)
        {
            var rect = candidates[i];
            evaluatedForFallback.Add(rect);
            if (!IsStrictlyValid(rect, canvasWidth, canvasHeight, marginX, marginY, obstacles))
            {
                continue;
            }

            var distSq = DistanceSqPointToRect(rect.CenterX, rect.CenterY, anchorBase);
            if (!found || distSq < bestDistSq - 1e-6)
            {
                found = true;
                bestDistSq = distSq;
                winner = rect;
            }
        }

        return found;
    }

    private static bool TryPickBestCallout(
        IReadOnlyList<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)> candidates,
        int canvasWidth,
        int canvasHeight,
        double marginX,
        double marginY,
        double tagPointerHeight,
        ObstacleContext obstacles,
        List<(PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY)> evaluatedForFallback,
        out (PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY) winner
    )
    {
        var found = false;
        winner = default;
        var bestCrossings = int.MaxValue;
        var bestDistSq = double.PositiveInfinity;

        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            evaluatedForFallback.Add(candidate);
            var collisionRect = ExpandForTagPointer(candidate.Outer, candidate.Side, tagPointerHeight);
            if (!IsStrictlyValid(collisionRect, canvasWidth, canvasHeight, marginX, marginY, obstacles))
            {
                continue;
            }

            var crossings = CountLeaderCrossings(
                candidate.AnchorX,
                candidate.AnchorY,
                candidate.Outer.CenterX,
                candidate.Outer.CenterY,
                obstacles.PlacedAnnotations
            );
            var distSq = DistanceSq(candidate.AnchorX, candidate.AnchorY, candidate.Outer.CenterX, candidate.Outer.CenterY);
            if (!found || crossings < bestCrossings || (crossings == bestCrossings && distSq < bestDistSq - 1e-6))
            {
                found = true;
                bestCrossings = crossings;
                bestDistSq = distSq;
                winner = candidate;
            }
        }

        return found;
    }

    private static bool IsStrictlyValid(PixelRect rect, int canvasWidth, int canvasHeight, double marginX, double marginY, ObstacleContext obstacles)
    {
        if (
            !double.IsFinite(rect.X)
            || !double.IsFinite(rect.Y)
            || !double.IsFinite(rect.Width)
            || !double.IsFinite(rect.Height)
            || rect.Width > canvasWidth
            || rect.Height > canvasHeight
        )
        {
            return false;
        }

        const double eps = 1e-6;
        if (
            rect.X < marginX - eps
            || rect.Y < marginY - eps
            || rect.Right > (canvasWidth - marginX) + eps
            || rect.Bottom > (canvasHeight - marginY) + eps
        )
        {
            return false;
        }

        foreach (var obs in obstacles.LeafAndAvoidObstacles)
        {
            if (rect.OverlapArea(obs) > 0)
            {
                return false;
            }
        }

        foreach (var obs in obstacles.TargetAndHighlightObstacles)
        {
            if (rect.OverlapArea(obs) > 0)
            {
                return false;
            }
        }

        foreach (var placed in obstacles.PlacedAnnotations)
        {
            if (rect.OverlapArea(placed) > 0)
            {
                return false;
            }
        }

        foreach (var corridor in obstacles.ArrowCorridors)
        {
            if (IntersectsSegmentCorridor(rect, corridor.X1, corridor.Y1, corridor.X2, corridor.Y2, corridor.HalfWidth))
            {
                return false;
            }
        }

        return true;
    }

    private static double ComputeObstaclePenalty(PixelRect rect, ObstacleContext obstacles)
    {
        var penalty = 0.0;
        foreach (var obs in obstacles.LeafAndAvoidObstacles)
        {
            penalty += rect.OverlapArea(obs) * 2.0;
        }

        foreach (var obs in obstacles.TargetAndHighlightObstacles)
        {
            penalty += rect.OverlapArea(obs) * 4.0;
        }

        foreach (var placed in obstacles.PlacedAnnotations)
        {
            penalty += rect.OverlapArea(placed) * 6.0;
        }

        foreach (var corridor in obstacles.ArrowCorridors)
        {
            if (IntersectsSegmentCorridor(rect, corridor.X1, corridor.Y1, corridor.X2, corridor.Y2, corridor.HalfWidth))
            {
                penalty += 500.0;
            }
        }

        return penalty;
    }

    private static PixelRect PickBestEffortRect(
        IReadOnlyList<PixelRect> candidates,
        PixelRect anchorBase,
        double width,
        double height,
        int canvasWidth,
        int canvasHeight,
        ObstacleContext obstacles
    )
    {
        var clampedW = Math.Min(width, canvasWidth);
        var clampedH = Math.Min(height, canvasHeight);
        PixelRect? best = null;
        var bestScore = double.PositiveInfinity;

        for (var i = 0; i < candidates.Count; i++)
        {
            var sized = new PixelRect(candidates[i].X, candidates[i].Y, clampedW, clampedH);
            var clipPenalty = ComputeClipPenalty(sized, canvasWidth, canvasHeight, StrictEdgeMarginPx);
            var clamped = Clamp(sized, canvasWidth, canvasHeight, StrictEdgeMarginPx);
            var dist = Math.Sqrt(DistanceSqPointToRect(clamped.CenterX, clamped.CenterY, anchorBase));
            var score = (clipPenalty * 10.0) + ComputeObstaclePenalty(clamped, obstacles) + (dist * 0.01);
            if (best is null || score < bestScore)
            {
                bestScore = score;
                best = clamped;
            }
        }

        if (best is { } winner)
        {
            return winner;
        }

        return Clamp(new PixelRect(anchorBase.X, anchorBase.Y, clampedW, clampedH), canvasWidth, canvasHeight, StrictEdgeMarginPx);
    }

    private static AnnotationLayoutException CreateLayoutException(
        int annotationIndex,
        string annotationType,
        string? targetId,
        string? label,
        int canvasWidth,
        int canvasHeight,
        IReadOnlyList<PixelRect> evaluatedCandidates,
        ObstacleContext obstacles
    )
    {
        var blocking = new List<PixelRect>();
        var seen = new HashSet<PixelRect>();
        var allRectObstacles = new List<PixelRect>(
            obstacles.TargetAndHighlightObstacles.Count + obstacles.PlacedAnnotations.Count + obstacles.LeafAndAvoidObstacles.Count
        );
        allRectObstacles.AddRange(obstacles.PlacedAnnotations);
        allRectObstacles.AddRange(obstacles.TargetAndHighlightObstacles);
        allRectObstacles.AddRange(obstacles.LeafAndAvoidObstacles);

        foreach (var obs in allRectObstacles)
        {
            if (blocking.Count >= MaxBlockingObstaclesReported)
            {
                break;
            }

            for (var i = 0; i < evaluatedCandidates.Count; i++)
            {
                if (evaluatedCandidates[i].OverlapArea(obs) > 0)
                {
                    if (seen.Add(obs))
                    {
                        blocking.Add(obs);
                    }

                    break;
                }
            }
        }

        foreach (var corridor in obstacles.ArrowCorridors)
        {
            if (blocking.Count >= MaxBlockingObstaclesReported)
            {
                break;
            }

            for (var i = 0; i < evaluatedCandidates.Count; i++)
            {
                if (IntersectsSegmentCorridor(evaluatedCandidates[i], corridor.X1, corridor.Y1, corridor.X2, corridor.Y2, corridor.HalfWidth))
                {
                    var minX = Math.Min(corridor.X1, corridor.X2) - corridor.HalfWidth;
                    var minY = Math.Min(corridor.Y1, corridor.Y2) - corridor.HalfWidth;
                    var maxX = Math.Max(corridor.X1, corridor.X2) + corridor.HalfWidth;
                    var maxY = Math.Max(corridor.Y1, corridor.Y2) + corridor.HalfWidth;
                    var arrowRect = new PixelRect(minX, minY, Math.Max(1.0, maxX - minX), Math.Max(1.0, maxY - minY));
                    if (seen.Add(arrowRect))
                    {
                        blocking.Add(arrowRect);
                    }

                    break;
                }
            }
        }

        return new AnnotationLayoutException(
            annotationIndex,
            annotationType,
            targetId,
            label,
            new PixelRect(0, 0, canvasWidth, canvasHeight),
            blocking
        );
    }

    private static (ResolvedBadgeLayout Layout, PixelRect OuterFootprint) ToResolvedBadge(
        PixelRect outerFootprint,
        double radius,
        bool isPill,
        double textOffsetX,
        double ringHalfStroke
    )
    {
        var cx = outerFootprint.CenterX;
        var cy = outerFootprint.CenterY;
        var actualW = Math.Max(1.0, outerFootprint.Width - (2.0 * ringHalfStroke));
        var actualH = Math.Max(1.0, outerFootprint.Height - (2.0 * ringHalfStroke));
        var effectiveRadius = Math.Min(radius, Math.Max(1.0, Math.Min(actualW, actualH) / 2.0));
        var bounds = new PixelRect(cx - (actualW / 2.0), cy - (actualH / 2.0), actualW, actualH);
        var textCenterX = Math.Clamp(cx + textOffsetX, bounds.X, bounds.Right);
        return (new ResolvedBadgeLayout(bounds, cx, cy, effectiveRadius) { IsPill = isPill, TextCenterX = textCenterX }, outerFootprint);
    }

    private static (ResolvedCalloutLayout Layout, PixelRect OuterFootprint) ToResolvedCallout(
        (PixelRect Outer, CalloutPlacement Side, double AnchorX, double AnchorY) chosen,
        double halfBorder,
        double tagPointerHeight
    )
    {
        var borderTwice = halfBorder * 2.0;
        var bubble = new PixelRect(
            chosen.Outer.X + halfBorder,
            chosen.Outer.Y + halfBorder,
            Math.Max(1.0, chosen.Outer.Width - borderTwice),
            Math.Max(1.0, chosen.Outer.Height - borderTwice)
        );
        var footprint = ExpandForTagPointer(chosen.Outer, chosen.Side, tagPointerHeight);
        return (new ResolvedCalloutLayout(bubble, chosen.AnchorX, chosen.AnchorY, chosen.Side), footprint);
    }

    private static int CountLeaderCrossings(double x1, double y1, double x2, double y2, IReadOnlyList<PixelRect> placedAnnotations)
    {
        var crossings = 0;
        for (var i = 0; i < placedAnnotations.Count; i++)
        {
            if (SegmentIntersectsRect(x1, y1, x2, y2, placedAnnotations[i]))
            {
                crossings++;
            }
        }

        return crossings;
    }

    private static CalloutPlacement InferSideFromCenter(PixelRect anchorBase, PixelRect candidate)
    {
        var dx = candidate.CenterX - anchorBase.CenterX;
        var dy = candidate.CenterY - anchorBase.CenterY;
        if (Math.Abs(dy) >= Math.Abs(dx))
        {
            return dy <= 0 ? CalloutPlacement.Top : CalloutPlacement.Bottom;
        }

        return dx >= 0 ? CalloutPlacement.Right : CalloutPlacement.Left;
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

    private static PixelRect UnionRect(PixelRect a, PixelRect b)
    {
        var left = Math.Min(a.X, b.X);
        var top = Math.Min(a.Y, b.Y);
        var right = Math.Max(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);
        return new PixelRect(left, top, right - left, bottom - top);
    }

    private static bool SegmentIntersectsRect(double x1, double y1, double x2, double y2, PixelRect rect)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var tMin = 0.0;
        var tMax = 1.0;

        if (!ClipAxis(dx, rect.X - x1, rect.Right - x1, ref tMin, ref tMax))
        {
            return false;
        }

        if (!ClipAxis(dy, rect.Y - y1, rect.Bottom - y1, ref tMin, ref tMax))
        {
            return false;
        }

        return tMin <= tMax;
    }

    private static bool ClipAxis(double delta, double minEdgeOffset, double maxEdgeOffset, ref double tMin, ref double tMax)
    {
        if (Math.Abs(delta) < 1e-12)
        {
            return minEdgeOffset <= 0 && maxEdgeOffset >= 0;
        }

        var t1 = minEdgeOffset / delta;
        var t2 = maxEdgeOffset / delta;
        if (t1 > t2)
        {
            (t1, t2) = (t2, t1);
        }

        tMin = Math.Max(tMin, t1);
        tMax = Math.Min(tMax, t2);
        return tMin <= tMax;
    }

    private static double DistanceSqPointToRect(double px, double py, PixelRect rect)
    {
        var cx = Math.Clamp(px, rect.X, rect.Right);
        var cy = Math.Clamp(py, rect.Y, rect.Bottom);
        return DistanceSq(px, py, cx, cy);
    }

    private static double DistanceSqPointToSegment(double px, double py, double x1, double y1, double x2, double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var lenSq = (dx * dx) + (dy * dy);
        if (lenSq < 1e-12)
        {
            return DistanceSq(px, py, x1, y1);
        }

        var t = Math.Clamp((((px - x1) * dx) + ((py - y1) * dy)) / lenSq, 0.0, 1.0);
        return DistanceSq(px, py, x1 + (t * dx), y1 + (t * dy));
    }

    private static double DistanceSq(double x1, double y1, double x2, double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        return (dx * dx) + (dy * dy);
    }

    private static void ValidatePlaceCalloutArgs(
        PixelRect target,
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
    }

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

    private static double EffectiveMargin(double imageSize, double rectSize, double maxMargin) =>
        Math.Min(maxMargin, Math.Max(0.0, (imageSize - rectSize) / 2.0));

    private static double ComputeClipPenalty(PixelRect rect, int imageWidth, int imageHeight, double maxMargin)
    {
        var marginX = EffectiveMargin(imageWidth, rect.Width, maxMargin);
        var marginY = EffectiveMargin(imageHeight, rect.Height, maxMargin);
        var overflowLeft = Math.Max(0, marginX - rect.X);
        var overflowTop = Math.Max(0, marginY - rect.Y);
        var overflowRight = Math.Max(0, rect.Right - (imageWidth - marginX));
        var overflowBottom = Math.Max(0, rect.Bottom - (imageHeight - marginY));
        return ((overflowLeft + overflowRight) * rect.Height) + ((overflowTop + overflowBottom) * rect.Width);
    }

    private static PixelRect Clamp(PixelRect rect, int imageWidth, int imageHeight, double maxMargin)
    {
        var marginX = EffectiveMargin(imageWidth, rect.Width, maxMargin);
        var marginY = EffectiveMargin(imageHeight, rect.Height, maxMargin);
        var maxX = Math.Max(marginX, imageWidth - marginX - rect.Width);
        var maxY = Math.Max(marginY, imageHeight - marginY - rect.Height);
        var x = Math.Clamp(rect.X, marginX, maxX);
        var y = Math.Clamp(rect.Y, marginY, maxY);
        return new PixelRect(x, y, rect.Width, rect.Height);
    }

    private readonly record struct ArrowCorridor(double X1, double Y1, double X2, double Y2, double HalfWidth);

    private sealed class ObstacleContext
    {
        public List<PixelRect> LeafAndAvoidObstacles { get; } = [];

        public List<PixelRect> TargetAndHighlightObstacles { get; } = [];

        public List<PixelRect> PlacedAnnotations { get; } = [];

        public List<ArrowCorridor> ArrowCorridors { get; } = [];

        public Dictionary<PixelRect, PixelRect> AnchorBasesByTargetRect { get; } = [];
    }
}
