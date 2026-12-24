using Graft.Docs;
using SkiaSharp;

namespace Graft.Docs.Skia;

/// <summary>
/// Renders <see cref="AnnotatedScreenshot"/> documents into self-contained baked PNG images using SkiaSharp,
/// including destructive pixel-level redaction (<see cref="RedactionMode.Solid"/>, <see cref="RedactionMode.Blur"/>,
/// and <see cref="RedactionMode.Pixelate"/>), badge pills, callout style variants, rich styling, and CJK/Unicode font fallback.
/// </summary>
public sealed class SkiaAnnotationRenderer : IAnnotationRenderer
{
    private const int MinPixelateBlockSize = 8;
    private const int MaxPixelateBlockSize = 24;

    /// <inheritdoc />
    public byte[] RenderPng(AnnotatedScreenshot document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var theme = document.Theme;
        AnnotationStyleResolver.ValidateTheme(theme);
        AnnotationStyleResolver.ValidateDocumentAnnotations(document);

        var pngBytes = document.Screenshot.PngBytes;
        if (pngBytes is null || pngBytes.Length == 0)
        {
            throw new InvalidDataException("Screenshot PNG bytes must not be empty.");
        }

        using var encodedData = SKData.CreateCopy(pngBytes);
        using var codec = SKCodec.Create(encodedData) ?? throw new InvalidDataException("Failed to decode screenshot PNG bytes.");
        if (codec.EncodedFormat != SKEncodedImageFormat.Png)
        {
            throw new InvalidDataException($"Expected PNG screenshot bytes, got {codec.EncodedFormat}.");
        }

        using var decoded = SKBitmap.Decode(codec) ?? throw new InvalidDataException("Failed to decode screenshot PNG bytes.");
        if (decoded.Width <= 0 || decoded.Height <= 0)
        {
            throw new InvalidDataException("Decoded screenshot PNG dimensions must be positive.");
        }

        var width = decoded.Width;
        var height = decoded.Height;
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);

        using var workingBitmap = new SKBitmap(info);
        using (var copyCanvas = new SKCanvas(workingBitmap))
        {
            copyCanvas.Clear(SKColors.Transparent);
            copyCanvas.DrawBitmap(decoded, 0, 0);
        }

        // Apply redactions destructively directly to workingBitmap pixels before drawing any overlays.
        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.RedactType, StringComparison.Ordinal)))
        {
            var bounds = document.ResolveBounds(annotation);
            var rect = ClampRect(bounds, width, height);
            if (rect.IsEmpty)
            {
                continue;
            }

            var redactStyle = AnnotationStyleResolver.ResolveRedact(theme, annotation.Style);
            var redactColor = ToSkColor(redactStyle.FillColor);
            switch (annotation.Mode ?? RedactionMode.Solid)
            {
                case RedactionMode.Solid:
                    ApplySolidRedaction(workingBitmap, rect, redactColor);
                    break;
                case RedactionMode.Pixelate:
                    ApplyPixelateRedaction(workingBitmap, rect, redactColor);
                    break;
                case RedactionMode.Blur:
                    ApplyBlurRedaction(workingBitmap, rect, redactColor);
                    break;
            }
        }

        using var surface = SKSurface.Create(info) ?? throw new InvalidOperationException("Failed to create Skia surface.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(workingBitmap, 0, 0);

        DrawSpotlightMask(canvas, document, width, height, theme);
        DrawHighlights(canvas, document, width, height, theme);
        DrawArrows(canvas, document, theme);
        DrawCallouts(canvas, document, width, height, theme);
        DrawBadges(canvas, document, width, height, theme);

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static SKColor ToSkColor(ParsedAnnotationColor color) =>
        color.IsNone ? SKColors.Transparent : new SKColor(color.R, color.G, color.B, color.A);

    private static SKRectI ClampRect(PixelRect bounds, int width, int height)
    {
        var left = (int)Math.Clamp(Math.Floor(bounds.X), 0.0, width);
        var top = (int)Math.Clamp(Math.Floor(bounds.Y), 0.0, height);
        var right = (int)Math.Clamp(Math.Ceiling(bounds.Right), 0.0, width);
        var bottom = (int)Math.Clamp(Math.Ceiling(bounds.Bottom), 0.0, height);
        if (right <= left || bottom <= top)
        {
            return SKRectI.Empty;
        }

        return new SKRectI(left, top, right, bottom);
    }

    private static SKRect ClampToCanvasMargin(PixelRect bounds, int width, int height, double margin)
    {
        var left = (float)Math.Clamp(bounds.X, -margin, width + margin);
        var top = (float)Math.Clamp(bounds.Y, -margin, height + margin);
        var right = (float)Math.Clamp(bounds.Right, -margin, width + margin);
        var bottom = (float)Math.Clamp(bounds.Bottom, -margin, height + margin);
        return new SKRect(left, top, right, bottom);
    }

    private static void ApplySolidRedaction(SKBitmap bitmap, SKRectI rect, SKColor color)
    {
        var opaque = new SKColor(color.Red, color.Green, color.Blue, 255);
        for (var y = rect.Top; y < rect.Bottom; y++)
        {
            for (var x = rect.Left; x < rect.Right; x++)
            {
                bitmap.SetPixel(x, y, opaque);
            }
        }
    }

    private static void ApplyPixelateRedaction(SKBitmap bitmap, SKRectI rect, SKColor fallbackSolidColor)
    {
        // Regions narrower than MinPixelateBlockSize cannot form a meaningful mosaic block without preserving single-pixel edges.
        if (rect.Width < MinPixelateBlockSize || rect.Height < MinPixelateBlockSize)
        {
            ApplySolidRedaction(bitmap, rect, fallbackSolidColor);
            return;
        }

        var blockSize = Math.Clamp(Math.Min(rect.Width, rect.Height) / 4, MinPixelateBlockSize, MaxPixelateBlockSize);
        for (var by = rect.Top; by < rect.Bottom; )
        {
            var yEnd = by + blockSize;
            if (rect.Bottom - yEnd < blockSize)
            {
                yEnd = rect.Bottom;
            }

            for (var bx = rect.Left; bx < rect.Right; )
            {
                var xEnd = bx + blockSize;
                if (rect.Right - xEnd < blockSize)
                {
                    xEnd = rect.Right;
                }

                long sumR = 0,
                    sumG = 0,
                    sumB = 0,
                    sumA = 0,
                    count = 0;

                for (var y = by; y < yEnd; y++)
                {
                    for (var x = bx; x < xEnd; x++)
                    {
                        var px = bitmap.GetPixel(x, y);
                        sumR += px.Red;
                        sumG += px.Green;
                        sumB += px.Blue;
                        sumA += px.Alpha;
                        count++;
                    }
                }

                if (count == 0)
                {
                    bx = xEnd;
                    continue;
                }

                var avg = new SKColor((byte)(sumR / count), (byte)(sumG / count), (byte)(sumB / count), (byte)(sumA / count));
                for (var y = by; y < yEnd; y++)
                {
                    for (var x = bx; x < xEnd; x++)
                    {
                        bitmap.SetPixel(x, y, avg);
                    }
                }

                bx = xEnd;
            }

            by = yEnd;
        }
    }

    private static void ApplyBlurRedaction(SKBitmap bitmap, SKRectI rect, SKColor fallbackSolidColor)
    {
        // Downsample first so high-contrast text edges are irreversibly destroyed before Gaussian smoothing.
        var tinyW = Math.Max(1, rect.Width / 8);
        var tinyH = Math.Max(1, rect.Height / 8);
        using var region = new SKBitmap(rect.Width, rect.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var extractCanvas = new SKCanvas(region))
        {
            extractCanvas.DrawBitmap(bitmap, rect, new SKRect(0, 0, rect.Width, rect.Height));
        }

        using var downsampled = region.Resize(new SKImageInfo(tinyW, tinyH, SKColorType.Rgba8888, SKAlphaType.Premul), SKSamplingOptions.Default);
        if (downsampled is null)
        {
            ApplyPixelateRedaction(bitmap, rect, fallbackSolidColor);
            return;
        }

        using var blurredSurface = SKSurface.Create(new SKImageInfo(rect.Width, rect.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (blurredSurface is null)
        {
            ApplyPixelateRedaction(bitmap, rect, fallbackSolidColor);
            return;
        }

        using (var blurFilter = SKImageFilter.CreateBlur(12f, 12f, SKShaderTileMode.Clamp))
        using (var blurPaint = new SKPaint { ImageFilter = blurFilter, IsAntialias = true })
        {
            blurredSurface.Canvas.Clear(SKColors.Transparent);
            blurredSurface.Canvas.DrawBitmap(downsampled, new SKRect(0, 0, rect.Width, rect.Height), blurPaint);
        }

        using var blurredImage = blurredSurface.Snapshot();
        using var blurredBitmap = SKBitmap.FromImage(blurredImage);
        if (blurredBitmap is null)
        {
            ApplyPixelateRedaction(bitmap, rect, fallbackSolidColor);
            return;
        }

        for (var y = 0; y < rect.Height; y++)
        {
            for (var x = 0; x < rect.Width; x++)
            {
                bitmap.SetPixel(rect.Left + x, rect.Top + y, blurredBitmap.GetPixel(x, y));
            }
        }
    }

    private static void DrawSpotlightMask(SKCanvas canvas, AnnotatedScreenshot document, int width, int height, AnnotationTheme theme)
    {
        var spotlightTargets = document
            .Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal) && a.Spotlight)
            .Select(a =>
                (
                    Rect: ClampRect(document.ResolveBounds(a), width, height),
                    CornerRadius: (float)AnnotationStyleResolver.ResolveHighlight(theme, a.Style).CornerRadius
                )
            )
            .Where(item => !item.Rect.IsEmpty)
            .ToList();

        if (spotlightTargets.Count == 0)
        {
            return;
        }

        var dimColor = ToSkColor(
            AnnotationColorParser.Parse(theme.SpotlightColor ?? AnnotationStyleResolver.DefaultSpotlightColor, nameof(AnnotationTheme.SpotlightColor))
        );
        if (dimColor.Alpha == 0)
        {
            return;
        }

        using var layerPaint = new SKPaint();
        using var dimPaint = new SKPaint { Color = dimColor, Style = SKPaintStyle.Fill };
        canvas.SaveLayer(layerPaint);
        canvas.DrawRect(0, 0, width, height, dimPaint);

        using var clearPaint = new SKPaint { BlendMode = SKBlendMode.Clear, IsAntialias = true };
        foreach (var (target, cornerRadius) in spotlightTargets)
        {
            canvas.DrawRoundRect(new SKRect(target.Left, target.Top, target.Right, target.Bottom), cornerRadius, cornerRadius, clearPaint);
        }

        canvas.Restore();
    }

    private static void DrawHighlights(SKCanvas canvas, AnnotatedScreenshot document, int width, int height, AnnotationTheme theme)
    {
        using var shadow = SKImageFilter.CreateDropShadow(0, 2, 4, 4, new SKColor(0, 0, 0, 64));

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal)))
        {
            var target = document.ResolveBounds(annotation);
            var hlStyle = AnnotationStyleResolver.ResolveHighlight(theme, annotation.Style);
            var placement = annotation.BorderPlacement ?? theme.HighlightBorderPlacement ?? HighlightBorderPlacement.Center;
            var offsetPx = annotation.BorderOffsetPx ?? theme.HighlightBorderOffsetPx ?? 0.0;
            var geometry = HighlightGeometry.Compute(target, hlStyle.StrokeWidth, hlStyle.CornerRadius, placement, offsetPx);
            if (geometry.DrawMode == HighlightDrawMode.Skip)
            {
                continue;
            }

            var fillColor = ToSkColor(hlStyle.FillColor);
            var borderColor = ToSkColor(hlStyle.BorderColor);
            var hasVisibleFill = fillColor.Alpha > 0 && target.Right > 0.0 && target.Bottom > 0.0 && target.X < width && target.Y < height;
            var hasVisibleBorder =
                borderColor.Alpha > 0
                && geometry.OuterFootprint.Right > 0.0
                && geometry.OuterFootprint.Bottom > 0.0
                && geometry.OuterFootprint.X < width
                && geometry.OuterFootprint.Y < height;
            if (!hasVisibleFill && !hasVisibleBorder)
            {
                continue;
            }

            // Clamp only far outside the canvas so extreme int.MaxValue bounds avoid float overflow
            // while normal and Outside strokes clip naturally at the canvas boundary.
            var margin = Math.Max(64.0, hlStyle.StrokeWidth + Math.Max(hlStyle.CornerRadius, geometry.CornerRadius) + 64.0);
            var targetRect = ClampToCanvasMargin(target, width, height, margin);

            if (hasVisibleFill && targetRect.Width > 0f && targetRect.Height > 0f)
            {
                var targetRadius = (float)hlStyle.CornerRadius;
                using var fillPaint = new SKPaint
                {
                    Color = fillColor,
                    Style = SKPaintStyle.Fill,
                    IsAntialias = true,
                };
                canvas.DrawRoundRect(targetRect, targetRadius, targetRadius, fillPaint);
            }

            if (!hasVisibleBorder)
            {
                continue;
            }

            var drawRect = ClampToCanvasMargin(geometry.DrawRect, width, height, margin);
            if (drawRect.Width <= 0f || drawRect.Height <= 0f)
            {
                continue;
            }

            var rx = (float)geometry.CornerRadius;
            if (placement == HighlightBorderPlacement.Center)
            {
                using var centerStrokePaint = new SKPaint
                {
                    Color = borderColor,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = (float)hlStyle.StrokeWidth,
                    IsAntialias = true,
                    ImageFilter = shadow,
                };
                canvas.DrawRoundRect(drawRect, rx, rx, centerStrokePaint);
                continue;
            }

            canvas.Save();
            try
            {
                var clipOp = placement == HighlightBorderPlacement.Inside ? SKClipOperation.Intersect : SKClipOperation.Difference;
                if (hlStyle.CornerRadius > 0.0)
                {
                    using var clipRoundRect = new SKRoundRect(targetRect, (float)hlStyle.CornerRadius, (float)hlStyle.CornerRadius);
                    canvas.ClipRoundRect(clipRoundRect, clipOp, antialias: true);
                }
                else
                {
                    canvas.ClipRect(targetRect, clipOp, antialias: false);
                }

                if (geometry.DrawMode == HighlightDrawMode.Fill)
                {
                    using var crispFillPaint = new SKPaint
                    {
                        Color = borderColor,
                        Style = SKPaintStyle.Fill,
                        IsAntialias = true,
                    };
                    canvas.DrawRoundRect(drawRect, rx, rx, crispFillPaint);
                }
                else
                {
                    using var crispStrokePaint = new SKPaint
                    {
                        Color = borderColor,
                        Style = SKPaintStyle.Stroke,
                        StrokeWidth = (float)hlStyle.StrokeWidth,
                        IsAntialias = true,
                    };
                    canvas.DrawRoundRect(drawRect, rx, rx, crispStrokePaint);
                }
            }
            finally
            {
                canvas.Restore();
            }
        }
    }

    private static void DrawArrows(SKCanvas canvas, AnnotatedScreenshot document, AnnotationTheme theme)
    {
        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.ArrowType, StringComparison.Ordinal)))
        {
            var (from, to) = document.ResolveArrowBounds(annotation);
            var x1 = (float)from.CenterX;
            var y1 = (float)from.CenterY;
            var x2 = (float)to.CenterX;
            var y2 = (float)to.CenterY;

            var arrowStyle = AnnotationStyleResolver.ResolveArrow(theme, annotation.Style);
            var borderColor = ToSkColor(arrowStyle.BorderColor);
            var strokeWidth = (float)arrowStyle.StrokeWidth;

            if (borderColor.Alpha > 0)
            {
                using var linePaint = new SKPaint
                {
                    Color = borderColor,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = strokeWidth,
                    IsAntialias = true,
                    StrokeCap = SKStrokeCap.Round,
                };
                using var headPaint = new SKPaint
                {
                    Color = borderColor,
                    Style = SKPaintStyle.Fill,
                    IsAntialias = true,
                };

                canvas.DrawLine(x1, y1, x2, y2, linePaint);

                var angle = MathF.Atan2(y2 - y1, x2 - x1);
                var headLength = MathF.Max(10f, strokeWidth * 3.5f);
                var headWidth = headLength * 0.55f;

                using var path = new SKPath();
                path.MoveTo(x2, y2);
                path.LineTo(
                    x2 - (headLength * MathF.Cos(angle)) + (headWidth * MathF.Sin(angle)),
                    y2 - (headLength * MathF.Sin(angle)) - (headWidth * MathF.Cos(angle))
                );
                path.LineTo(
                    x2 - (headLength * MathF.Cos(angle)) - (headWidth * MathF.Sin(angle)),
                    y2 - (headLength * MathF.Sin(angle)) + (headWidth * MathF.Cos(angle))
                );
                path.Close();
                canvas.DrawPath(path, headPaint);
            }

            if (!string.IsNullOrWhiteSpace(annotation.Label))
            {
                var textColor = ToSkColor(arrowStyle.TextColor);
                if (textColor.Alpha > 0)
                {
                    DrawTextWithFallback(
                        canvas,
                        annotation.Label,
                        (x1 + x2) / 2f,
                        ((y1 + y2) / 2f) - 6f,
                        (float)arrowStyle.FontSize,
                        arrowStyle.NumericFontWeight,
                        textColor,
                        theme.FontFamily,
                        center: true
                    );
                }
            }
        }
    }

    private static void DrawCallouts(SKCanvas canvas, AnnotatedScreenshot document, int width, int height, AnnotationTheme theme)
    {
        var obstacles = SvgRenderer.BuildCalloutObstacles(document);
        var placed = new List<PixelRect>();

        using var shadow = SKImageFilter.CreateDropShadow(0, 2, 5, 5, new SKColor(0, 0, 0, 72));

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.CalloutType, StringComparison.Ordinal)))
        {
            var targetRect = document.ResolveBounds(annotation);
            var label = annotation.Label ?? string.Empty;
            var calloutStyle = AnnotationStyleResolver.ResolveCallout(theme, annotation);
            var layout = CalloutLayoutEngine.PlaceCallout(
                targetRect,
                label,
                annotation.Placement ?? CalloutPlacement.Auto,
                width,
                height,
                obstacles,
                placed,
                calloutStyle.FontSize,
                calloutStyle.Padding,
                calloutStyle.NumericFontWeight,
                calloutStyle.CalloutStyle
            );
            placed.Add(layout.Bubble);

            var fillColor = ToSkColor(calloutStyle.FillColor);
            var borderColor = ToSkColor(calloutStyle.BorderColor);
            var textColor = ToSkColor(calloutStyle.TextColor);
            var strokeWidth = (float)calloutStyle.StrokeWidth;
            var cornerRadius = (float)calloutStyle.CornerRadius;

            using var fillPaint = new SKPaint
            {
                Color = fillColor,
                Style = SKPaintStyle.Fill,
                IsAntialias = true,
                ImageFilter = shadow,
            };
            using var borderPaint = new SKPaint
            {
                Color = borderColor,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = strokeWidth,
                StrokeJoin = SKStrokeJoin.Round,
                IsAntialias = true,
            };

            if (calloutStyle.CalloutStyle == CalloutStyle.Leader && borderColor.Alpha > 0)
            {
                canvas.DrawLine(
                    (float)layout.AnchorX,
                    (float)layout.AnchorY,
                    (float)layout.Bubble.CenterX,
                    (float)layout.Bubble.CenterY,
                    borderPaint
                );
            }

            if (calloutStyle.CalloutStyle is CalloutStyle.Speech or CalloutStyle.Tag)
            {
                var contour = CalloutPathGeometry.BuildContour(layout, calloutStyle.CalloutStyle, calloutStyle.CornerRadius);
                using var path = BuildSkPath(contour);
                if (fillColor.Alpha > 0)
                {
                    canvas.DrawPath(path, fillPaint);
                }

                if (borderColor.Alpha > 0)
                {
                    canvas.DrawPath(path, borderPaint);
                }
            }
            else
            {
                var bubbleRect = new SKRect((float)layout.Bubble.X, (float)layout.Bubble.Y, (float)layout.Bubble.Right, (float)layout.Bubble.Bottom);
                if (fillColor.Alpha > 0)
                {
                    canvas.DrawRoundRect(bubbleRect, cornerRadius, cornerRadius, fillPaint);
                }

                if (borderColor.Alpha > 0)
                {
                    canvas.DrawRoundRect(bubbleRect, cornerRadius, cornerRadius, borderPaint);
                }
            }

            if (textColor.Alpha > 0)
            {
                var textCenterX = Math.Clamp(
                    layout.Bubble.CenterX + ((calloutStyle.Padding.Left - calloutStyle.Padding.Right) / 2.0),
                    layout.Bubble.X,
                    layout.Bubble.Right
                );
                var contentCenterY = Math.Clamp(
                    layout.Bubble.CenterY + ((calloutStyle.Padding.Top - calloutStyle.Padding.Bottom) / 2.0),
                    layout.Bubble.Y,
                    layout.Bubble.Bottom
                );
                var baselineY = contentCenterY + (calloutStyle.FontSize * 0.35);

                DrawTextWithFallback(
                    canvas,
                    label,
                    (float)textCenterX,
                    (float)baselineY,
                    (float)calloutStyle.FontSize,
                    calloutStyle.NumericFontWeight,
                    textColor,
                    theme.FontFamily,
                    center: true
                );
            }
        }
    }

    private static void DrawBadges(SKCanvas canvas, AnnotatedScreenshot document, int width, int height, AnnotationTheme theme)
    {
        using var shadow = SKImageFilter.CreateDropShadow(0, 2, 4, 4, new SKColor(0, 0, 0, 80));

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.BadgeType, StringComparison.Ordinal)))
        {
            var rect = document.ResolveBounds(annotation);
            var text = AnnotationStyleResolver.ResolveBadgeText(annotation);
            var badgeStyle = AnnotationStyleResolver.ResolveBadge(theme, annotation.Style);
            var badgeLayout = BadgeGeometry.Compute(
                rect,
                text,
                theme.BadgeRadius,
                badgeStyle.FontSize,
                badgeStyle.NumericFontWeight,
                badgeStyle.Padding,
                width,
                height
            );

            var fillColor = ToSkColor(badgeStyle.FillColor);
            var borderColor = ToSkColor(badgeStyle.BorderColor);
            var textColor = ToSkColor(badgeStyle.TextColor);
            var radius = (float)badgeLayout.Radius;

            using var fillPaint = new SKPaint
            {
                Color = fillColor,
                Style = SKPaintStyle.Fill,
                IsAntialias = true,
                ImageFilter = shadow,
            };
            using var ringPaint = new SKPaint
            {
                Color = borderColor,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = (float)badgeStyle.StrokeWidth,
                IsAntialias = true,
            };

            if (badgeLayout.IsPill)
            {
                var pillRect = new SKRect(
                    (float)badgeLayout.X,
                    (float)badgeLayout.Y,
                    (float)(badgeLayout.X + badgeLayout.Width),
                    (float)(badgeLayout.Y + badgeLayout.Height)
                );
                if (fillColor.Alpha > 0)
                {
                    canvas.DrawRoundRect(pillRect, radius, radius, fillPaint);
                }

                if (borderColor.Alpha > 0)
                {
                    canvas.DrawRoundRect(pillRect, radius, radius, ringPaint);
                }
            }
            else
            {
                var cx = (float)badgeLayout.CenterX;
                var cy = (float)badgeLayout.CenterY;
                if (fillColor.Alpha > 0)
                {
                    canvas.DrawCircle(cx, cy, radius, fillPaint);
                }

                if (borderColor.Alpha > 0)
                {
                    canvas.DrawCircle(cx, cy, radius, ringPaint);
                }
            }

            if (textColor.Alpha > 0)
            {
                DrawTextWithFallback(
                    canvas,
                    text,
                    (float)badgeLayout.TextCenterX,
                    (float)(badgeLayout.CenterY + (badgeStyle.FontSize * 0.35)),
                    (float)badgeStyle.FontSize,
                    badgeStyle.NumericFontWeight,
                    textColor,
                    theme.FontFamily,
                    center: true
                );
            }
        }
    }

    private static SKPath BuildSkPath(IReadOnlyList<CalloutPathCommand> commands)
    {
        var path = new SKPath();
        for (var i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            switch (cmd.Kind)
            {
                case CalloutPathCommandKind.MoveTo:
                    path.MoveTo((float)cmd.X, (float)cmd.Y);
                    break;
                case CalloutPathCommandKind.LineTo:
                    path.LineTo((float)cmd.X, (float)cmd.Y);
                    break;
                case CalloutPathCommandKind.CornerArcTo:
                    var r = (float)cmd.Radius;
                    path.ArcTo(r, r, 0f, SKPathArcSize.Small, SKPathDirection.Clockwise, (float)cmd.X, (float)cmd.Y);
                    break;
                case CalloutPathCommandKind.Close:
                    path.Close();
                    break;
            }
        }

        return path;
    }

    private static void DrawTextWithFallback(
        SKCanvas canvas,
        string text,
        float x,
        float baselineY,
        float fontSize,
        int numericFontWeight,
        SKColor color,
        string fontFamily,
        bool center
    )
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var fontStyle = new SKFontStyle(numericFontWeight, (int)SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
        var matchedBase = SKTypeface.FromFamilyName(fontFamily, fontStyle);
        var baseTypeface = matchedBase ?? SKTypeface.Default;
        using var paint = new SKPaint { Color = color, IsAntialias = true };

        var runs = SplitByTypeface(text, fontFamily, baseTypeface, fontStyle);
        var totalWidth = 0f;
        var measured = new List<(string Text, SKFont Font, float Width)>(runs.Count);
        try
        {
            foreach (var (runText, typeface) in runs)
            {
                var font = new SKFont(typeface, fontSize);
                var w = font.MeasureText(runText);
                measured.Add((runText, font, w));
                totalWidth += w;
            }

            var cursorX = center ? x - (totalWidth / 2f) : x;
            foreach (var (runText, font, w) in measured)
            {
                canvas.DrawText(runText, cursorX, baselineY, SKTextAlign.Left, font, paint);
                cursorX += w;
            }
        }
        finally
        {
            foreach (var (_, font, _) in measured)
            {
                font.Dispose();
            }

            foreach (var (_, typeface) in runs)
            {
                if (!ReferenceEquals(typeface, baseTypeface))
                {
                    typeface.Dispose();
                }
            }

            matchedBase?.Dispose();
        }
    }

    private static List<(string Text, SKTypeface Typeface)> SplitByTypeface(
        string text,
        string fontFamily,
        SKTypeface baseTypeface,
        SKFontStyle fontStyle
    )
    {
        var runs = new List<(string Text, SKTypeface Typeface)>();
        var currentStart = 0;
        SKTypeface? currentTypeface = null;

        for (var i = 0; i < text.Length; )
        {
            var rune = System.Text.Rune.GetRuneAt(text, i);
            var step = rune.Utf16SequenceLength;
            var glyphId = baseTypeface.GetGlyph(rune.Value);
            SKTypeface chosen;
            if (glyphId != 0)
            {
                chosen = baseTypeface;
            }
            else
            {
                chosen = SKFontManager.Default.MatchCharacter(fontFamily, fontStyle, null, rune.Value) ?? baseTypeface;
            }

            if (currentTypeface is null)
            {
                currentTypeface = chosen;
            }
            else if (chosen.FamilyName != currentTypeface.FamilyName || chosen.FontWeight != currentTypeface.FontWeight)
            {
                runs.Add((text[currentStart..i], currentTypeface));
                currentStart = i;
                currentTypeface = chosen;
            }
            else if (!ReferenceEquals(chosen, baseTypeface) && !ReferenceEquals(chosen, currentTypeface))
            {
                chosen.Dispose();
            }

            i += step;
        }

        if (currentTypeface is not null && currentStart < text.Length)
        {
            runs.Add((text[currentStart..], currentTypeface));
        }

        return runs;
    }
}
