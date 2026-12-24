using System.Globalization;
using Graft.Docs;
using SkiaSharp;

namespace Graft.Docs.Skia;

/// <summary>
/// Renders <see cref="AnnotatedScreenshot"/> documents into self-contained baked PNG images using SkiaSharp,
/// including destructive pixel-level redaction (<see cref="RedactionMode.Solid"/>, <see cref="RedactionMode.Blur"/>,
/// and <see cref="RedactionMode.Pixelate"/>) and CJK/Unicode font fallback.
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
        SvgRenderer.ValidateTheme(theme);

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
        var redactColor = ParseColor(theme.RedactColor, new SKColor(15, 23, 42, 255), nameof(AnnotationTheme.RedactColor));
        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.RedactType, StringComparison.Ordinal)))
        {
            var bounds = document.ResolveBounds(annotation);
            var rect = ClampRect(bounds, width, height);
            if (rect.IsEmpty)
            {
                continue;
            }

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

        var accent = ParseColor(theme.AccentColor, new SKColor(37, 99, 235, 255), nameof(AnnotationTheme.AccentColor));
        var cornerRadius = theme.CornerRadius ?? 6.0;
        var strokeWidth = (float)Math.Max(1.0, theme.StrokeWidth);

        DrawSpotlightMask(canvas, document, width, height, (float)cornerRadius);
        DrawHighlights(canvas, document, width, height, accent, cornerRadius, theme.StrokeWidth, theme);
        DrawArrows(canvas, document, accent, strokeWidth, theme.FontFamily);
        DrawCallouts(canvas, document, width, height, accent, (float)cornerRadius, strokeWidth, theme);
        DrawBadges(canvas, document, width, height, accent, theme);

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    internal static SKColor ParseColor(string? value, SKColor fallback, string paramName = "color")
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var trimmed = value.Trim();
        if (SvgRenderer.TryParseColorBytes(trimmed, paramName, out var r, out var g, out var b, out var a))
        {
            return new SKColor(r, g, b, a);
        }

        return SKColor.TryParse(trimmed, out var parsed) ? parsed : fallback;
    }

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

    private static void DrawSpotlightMask(SKCanvas canvas, AnnotatedScreenshot document, int width, int height, float cornerRadius)
    {
        var spotlightTargets = document
            .Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal) && a.Spotlight)
            .Select(a => ClampRect(document.ResolveBounds(a), width, height))
            .Where(rect => !rect.IsEmpty)
            .ToList();

        if (spotlightTargets.Count == 0)
        {
            return;
        }

        var dimColor = ParseColor(document.Theme.SpotlightColor, new SKColor(15, 23, 42, 115), nameof(AnnotationTheme.SpotlightColor));
        using var layerPaint = new SKPaint();
        using var dimPaint = new SKPaint { Color = dimColor, Style = SKPaintStyle.Fill };
        canvas.SaveLayer(layerPaint);
        canvas.DrawRect(0, 0, width, height, dimPaint);

        using var clearPaint = new SKPaint { BlendMode = SKBlendMode.Clear, IsAntialias = true };
        foreach (var target in spotlightTargets)
        {
            canvas.DrawRoundRect(new SKRect(target.Left, target.Top, target.Right, target.Bottom), cornerRadius, cornerRadius, clearPaint);
        }

        canvas.Restore();
    }

    private static void DrawHighlights(
        SKCanvas canvas,
        AnnotatedScreenshot document,
        int width,
        int height,
        SKColor accent,
        double cornerRadius,
        double strokeWidth,
        AnnotationTheme theme
    )
    {
        using var shadow = SKImageFilter.CreateDropShadow(0, 2, 4, 4, new SKColor(0, 0, 0, 64));
        using var centerStrokePaint = new SKPaint
        {
            Color = accent,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = (float)strokeWidth,
            IsAntialias = true,
            ImageFilter = shadow,
        };
        using var crispStrokePaint = new SKPaint
        {
            Color = accent,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = (float)strokeWidth,
            IsAntialias = true,
        };
        using var crispFillPaint = new SKPaint
        {
            Color = accent,
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
        };

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal)))
        {
            var target = document.ResolveBounds(annotation);
            var placement = annotation.BorderPlacement ?? theme.HighlightBorderPlacement ?? HighlightBorderPlacement.Center;
            var offsetPx = annotation.BorderOffsetPx ?? theme.HighlightBorderOffsetPx ?? 0.0;
            var geometry = HighlightGeometry.Compute(target, strokeWidth, cornerRadius, placement, offsetPx);
            if (geometry.DrawMode == HighlightDrawMode.Skip)
            {
                continue;
            }

            if (
                geometry.OuterFootprint.Right <= 0.0
                || geometry.OuterFootprint.Bottom <= 0.0
                || geometry.OuterFootprint.X >= width
                || geometry.OuterFootprint.Y >= height
            )
            {
                continue;
            }

            // Clamp only far outside the canvas so extreme int.MaxValue bounds avoid float overflow
            // while normal and Outside strokes clip naturally at the canvas boundary.
            var margin = Math.Max(64.0, strokeWidth + geometry.CornerRadius + 64.0);
            var drawRect = ClampToCanvasMargin(geometry.DrawRect, width, height, margin);
            if (drawRect.Width <= 0f || drawRect.Height <= 0f)
            {
                continue;
            }

            var rx = (float)geometry.CornerRadius;
            if (placement == HighlightBorderPlacement.Center)
            {
                canvas.DrawRoundRect(drawRect, rx, rx, centerStrokePaint);
                continue;
            }

            var targetRect = ClampToCanvasMargin(target, width, height, margin);
            canvas.Save();
            try
            {
                var clipOp = placement == HighlightBorderPlacement.Inside ? SKClipOperation.Intersect : SKClipOperation.Difference;
                if (cornerRadius > 0.0)
                {
                    using var clipRoundRect = new SKRoundRect(targetRect, (float)cornerRadius, (float)cornerRadius);
                    canvas.ClipRoundRect(clipRoundRect, clipOp, antialias: true);
                }
                else
                {
                    canvas.ClipRect(targetRect, clipOp, antialias: false);
                }

                var paint = geometry.DrawMode == HighlightDrawMode.Fill ? crispFillPaint : crispStrokePaint;
                canvas.DrawRoundRect(drawRect, rx, rx, paint);
            }
            finally
            {
                canvas.Restore();
            }
        }
    }

    private static void DrawArrows(SKCanvas canvas, AnnotatedScreenshot document, SKColor accent, float strokeWidth, string fontFamily)
    {
        using var linePaint = new SKPaint
        {
            Color = accent,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = strokeWidth,
            IsAntialias = true,
            StrokeCap = SKStrokeCap.Round,
        };
        using var headPaint = new SKPaint
        {
            Color = accent,
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
        };

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.ArrowType, StringComparison.Ordinal)))
        {
            var (from, to) = document.ResolveArrowBounds(annotation);
            var x1 = (float)from.CenterX;
            var y1 = (float)from.CenterY;
            var x2 = (float)to.CenterX;
            var y2 = (float)to.CenterY;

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

            if (!string.IsNullOrWhiteSpace(annotation.Label))
            {
                DrawTextWithFallback(canvas, annotation.Label, (x1 + x2) / 2f, ((y1 + y2) / 2f) - 6f, 13f, accent, fontFamily, center: true);
            }
        }
    }

    private static void DrawCallouts(
        SKCanvas canvas,
        AnnotatedScreenshot document,
        int width,
        int height,
        SKColor accent,
        float cornerRadius,
        float strokeWidth,
        AnnotationTheme theme
    )
    {
        var obstacles = SvgRenderer.BuildCalloutObstacles(document);
        var placed = new List<PixelRect>();
        var bg = ParseColor(theme.CalloutBackgroundColor, SKColors.White, nameof(AnnotationTheme.CalloutBackgroundColor));
        var fg = ParseColor(theme.CalloutTextColor, new SKColor(15, 23, 42, 255), nameof(AnnotationTheme.CalloutTextColor));

        using var shadow = SKImageFilter.CreateDropShadow(0, 2, 5, 5, new SKColor(0, 0, 0, 72));
        using var fillPaint = new SKPaint
        {
            Color = bg,
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
            ImageFilter = shadow,
        };
        using var borderPaint = new SKPaint
        {
            Color = accent,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = MathF.Max(1.5f, strokeWidth - 1f),
            IsAntialias = true,
        };
        using var leaderPaint = new SKPaint
        {
            Color = accent,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = MathF.Max(1.5f, strokeWidth - 1f),
            IsAntialias = true,
        };

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.CalloutType, StringComparison.Ordinal)))
        {
            var targetRect = document.ResolveBounds(annotation);
            var label = annotation.Label ?? string.Empty;
            var layout = CalloutLayoutEngine.PlaceCallout(
                targetRect,
                label,
                annotation.Placement ?? CalloutPlacement.Auto,
                width,
                height,
                obstacles,
                placed
            );
            placed.Add(layout.Bubble);

            var bubbleRect = new SKRect((float)layout.Bubble.X, (float)layout.Bubble.Y, (float)layout.Bubble.Right, (float)layout.Bubble.Bottom);

            canvas.DrawLine((float)layout.AnchorX, (float)layout.AnchorY, (float)layout.Bubble.CenterX, (float)layout.Bubble.CenterY, leaderPaint);
            canvas.DrawRoundRect(bubbleRect, cornerRadius, cornerRadius, fillPaint);
            canvas.DrawRoundRect(bubbleRect, cornerRadius, cornerRadius, borderPaint);

            DrawTextWithFallback(
                canvas,
                label,
                (float)layout.Bubble.CenterX,
                (float)layout.Bubble.CenterY + 5f,
                14f,
                fg,
                theme.FontFamily,
                center: true
            );
        }
    }

    private static void DrawBadges(SKCanvas canvas, AnnotatedScreenshot document, int width, int height, SKColor accent, AnnotationTheme theme)
    {
        var badgeText = ParseColor(theme.BadgeTextColor, SKColors.White, nameof(AnnotationTheme.BadgeTextColor));
        var radius = (float)Math.Max(8.0, theme.BadgeRadius);

        using var shadow = SKImageFilter.CreateDropShadow(0, 2, 4, 4, new SKColor(0, 0, 0, 80));
        using var fillPaint = new SKPaint
        {
            Color = accent,
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
            ImageFilter = shadow,
        };
        using var ringPaint = new SKPaint
        {
            Color = badgeText,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f,
            IsAntialias = true,
        };

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.BadgeType, StringComparison.Ordinal)))
        {
            var rect = document.ResolveBounds(annotation);
            var cx = Math.Clamp((float)rect.X, radius + 2f, Math.Max(radius + 2f, width - radius - 2f));
            var cy = Math.Clamp((float)rect.Y, radius + 2f, Math.Max(radius + 2f, height - radius - 2f));

            canvas.DrawCircle(cx, cy, radius, fillPaint);
            canvas.DrawCircle(cx, cy, radius, ringPaint);
            var text = (annotation.Step ?? 1).ToString(CultureInfo.InvariantCulture);
            DrawTextWithFallback(canvas, text, cx, cy + (radius * 0.35f), Math.Max(11f, radius * 1.05f), badgeText, theme.FontFamily, center: true);
        }
    }

    private static void DrawTextWithFallback(
        SKCanvas canvas,
        string text,
        float x,
        float baselineY,
        float fontSize,
        SKColor color,
        string fontFamily,
        bool center
    )
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        using var baseTypeface = SKTypeface.FromFamilyName(fontFamily) ?? SKTypeface.Default;
        using var paint = new SKPaint { Color = color, IsAntialias = true };

        var runs = SplitByTypeface(text, baseTypeface);
        var totalWidth = 0f;
        var measured = new List<(string Text, SKFont Font, float Width)>(runs.Count);
        foreach (var (runText, typeface) in runs)
        {
            var font = new SKFont(typeface, fontSize);
            var w = font.MeasureText(runText);
            measured.Add((runText, font, w));
            totalWidth += w;
        }

        try
        {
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
        }
    }

    private static List<(string Text, SKTypeface Typeface)> SplitByTypeface(string text, SKTypeface baseTypeface)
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
                chosen = SKFontManager.Default.MatchCharacter(rune.Value) ?? baseTypeface;
            }

            if (currentTypeface is null)
            {
                currentTypeface = chosen;
            }
            else if (chosen.FamilyName != currentTypeface.FamilyName)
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
