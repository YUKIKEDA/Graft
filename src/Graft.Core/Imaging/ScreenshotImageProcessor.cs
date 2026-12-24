using Graft.Protocol.Messages;

namespace Graft.Core.Imaging;

/// <summary>
/// Pure-managed RGBA32 screenshot cropping and outer canvas padding processor built on <see cref="PngCodec"/>.
/// </summary>
internal static class ScreenshotImageProcessor
{
    /// <summary>
    /// Validates an explicit pixel-space crop rectangle against captured PNG dimensions.
    /// </summary>
    /// <param name="rect">Crop rectangle in captured PNG pixel coordinates.</param>
    /// <param name="capturedWidth">Captured PNG width in pixels.</param>
    /// <param name="capturedHeight">Captured PNG height in pixels.</param>
    /// <param name="paramName">Parameter name reported on validation failure.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rect"/> has invalid size or extends outside captured bounds.</exception>
    internal static void ValidateCropRect(ScreenshotRect rect, int capturedWidth, int capturedHeight, string paramName = "crop")
    {
        ScreenshotCropSpec.ValidateRectDimensions(rect, paramName);
        if ((long)rect.X + rect.Width > capturedWidth || (long)rect.Y + rect.Height > capturedHeight)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                rect,
                $"Crop rectangle ({rect.X}, {rect.Y}, {rect.Width}x{rect.Height}) exceeds captured screenshot dimensions ({capturedWidth}x{capturedHeight})."
            );
        }
    }

    /// <summary>
    /// Resolves a union bounding box expanded by <paramref name="paddingPx"/> and clamped to captured image dimensions.
    /// </summary>
    /// <param name="rects">Non-empty sequence of bounding boxes in captured PNG pixel coordinates.</param>
    /// <param name="paddingPx">Non-negative pixel padding expanded on all four sides before clamping.</param>
    /// <param name="capturedWidth">Captured PNG width in pixels.</param>
    /// <param name="capturedHeight">Captured PNG height in pixels.</param>
    /// <param name="paramName">Parameter name reported on validation failure.</param>
    /// <returns>The clamped positive crop rectangle.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="paddingPx"/> is negative or the clamped rectangle is empty.</exception>
    internal static ScreenshotRect ResolveClampedUnion(
        IEnumerable<(int X, int Y, int Width, int Height)> rects,
        int paddingPx,
        int capturedWidth,
        int capturedHeight,
        string paramName = "crop"
    )
    {
        if (paddingPx < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(paddingPx), paddingPx, "Crop paddingPx must be non-negative.");
        }

        var hasAny = false;
        var minX = long.MaxValue;
        var minY = long.MaxValue;
        var maxRight = long.MinValue;
        var maxBottom = long.MinValue;

        foreach (var (x, y, width, height) in rects)
        {
            hasAny = true;
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxRight = Math.Max(maxRight, (long)x + width);
            maxBottom = Math.Max(maxBottom, (long)y + height);
        }

        if (!hasAny)
        {
            throw new InvalidOperationException("Crop union requires at least one bounding box.");
        }

        var left = Math.Clamp(minX - paddingPx, 0L, capturedWidth);
        var top = Math.Clamp(minY - paddingPx, 0L, capturedHeight);
        var right = Math.Clamp(maxRight + paddingPx, 0L, capturedWidth);
        var bottom = Math.Clamp(maxBottom + paddingPx, 0L, capturedHeight);

        if (right <= left || bottom <= top)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                $"Resolved crop rectangle is empty after clamping to captured screenshot dimensions ({capturedWidth}x{capturedHeight})."
            );
        }

        return new ScreenshotRect((int)left, (int)top, (int)(right - left), (int)(bottom - top));
    }

    /// <summary>
    /// Shifts and clamps a pixel-space rectangle after optional cropping and outer canvas padding.
    /// </summary>
    /// <param name="x">Original left coordinate.</param>
    /// <param name="y">Original top coordinate.</param>
    /// <param name="width">Original width.</param>
    /// <param name="height">Original height.</param>
    /// <param name="crop">Resolved crop rectangle, or <see langword="null"/> when uncropped.</param>
    /// <param name="padding">Outer canvas padding.</param>
    /// <param name="shifted">Transformed coordinates when intersecting or uncropped.</param>
    /// <returns><see langword="true"/> when the rectangle remains visible; <see langword="false"/> when it has zero intersection with <paramref name="crop"/>.</returns>
    internal static bool TryTransformBounds(
        int x,
        int y,
        int width,
        int height,
        ScreenshotRect? crop,
        CanvasPadding padding,
        out (int X, int Y, int Width, int Height) shifted
    )
    {
        if (crop is { } cropRect)
        {
            var cropRight = (long)cropRect.X + cropRect.Width;
            var cropBottom = (long)cropRect.Y + cropRect.Height;
            var left = Math.Max((long)x, cropRect.X);
            var top = Math.Max((long)y, cropRect.Y);
            var right = Math.Min((long)x + width, cropRight);
            var bottom = Math.Min((long)y + height, cropBottom);

            if (right <= left || bottom <= top)
            {
                shifted = default;
                return false;
            }

            shifted = (
                checked((int)(left - cropRect.X + padding.Left)),
                checked((int)(top - cropRect.Y + padding.Top)),
                checked((int)(right - left)),
                checked((int)(bottom - top))
            );
            return true;
        }

        shifted = (checked(x + padding.Left), checked(y + padding.Top), width, height);
        return true;
    }

    /// <summary>
    /// Transforms a captured <see cref="Screenshot"/> according to a <see cref="ScreenshotCropSpec"/> (rect or targets)
    /// and outer <see cref="CanvasPadding"/> for plain-PNG scenario execution.
    /// </summary>
    /// <param name="screenshot">Captured screenshot.</param>
    /// <param name="cropSpec">Optional crop specification (rect or targets; annotation auto-crop requires annotations).</param>
    /// <param name="cropTargetIds">Resolved target identifiers when <paramref name="cropSpec"/> uses <see cref="ScreenshotCropKind.Targets"/>.</param>
    /// <param name="canvasPadding">Optional outer canvas padding.</param>
    /// <param name="canvasBackground">Optional CSS background color for outer canvas padding.</param>
    /// <returns>The original <paramref name="screenshot"/> on the no-op fast path, or a transformed <see cref="Screenshot"/>.</returns>
    internal static Screenshot ApplyPlainTransform(
        Screenshot screenshot,
        ScreenshotCropSpec? cropSpec,
        IReadOnlyList<string>? cropTargetIds,
        CanvasPadding? canvasPadding,
        string? canvasBackground
    )
    {
        ArgumentNullException.ThrowIfNull(screenshot);
        var padding = canvasPadding ?? CanvasPadding.Zero;
        _ = CssColorParser.ParseCanvasBackground(canvasBackground, nameof(canvasBackground));

        ScreenshotRect? resolvedCrop = null;
        if (cropSpec is not null)
        {
            switch (cropSpec.Kind)
            {
                case ScreenshotCropKind.Rect:
                    resolvedCrop = cropSpec.Rect!.Value;
                    ValidateCropRect(resolvedCrop.Value, screenshot.PixelWidth, screenshot.PixelHeight, nameof(cropSpec));
                    break;

                case ScreenshotCropKind.Targets:
                    if (cropTargetIds is not { Count: > 0 })
                    {
                        throw new InvalidOperationException("Crop targets are missing resolved target identifiers.");
                    }

                    var targetRects = new List<(int X, int Y, int Width, int Height)>(cropTargetIds.Count);
                    foreach (var targetId in cropTargetIds)
                    {
                        var found = FindBounds(screenshot.Bounds, targetId);
                        if (found is null)
                        {
                            throw new InvalidOperationException($"Crop target '{targetId}' is not present in the captured screenshot bounds.");
                        }

                        targetRects.Add((found.X, found.Y, found.Width, found.Height));
                    }

                    resolvedCrop = ResolveClampedUnion(
                        targetRects,
                        cropSpec.PaddingPx,
                        screenshot.PixelWidth,
                        screenshot.PixelHeight,
                        nameof(cropSpec)
                    );
                    break;

                case ScreenshotCropKind.Annotations:
                    throw new InvalidOperationException("Annotation auto-crop requires at least one annotation.");

                default:
                    throw new ArgumentOutOfRangeException(nameof(cropSpec), cropSpec.Kind, "Unsupported crop kind.");
            }
        }

        if (resolvedCrop is null && padding.IsZero)
        {
            return screenshot;
        }

        var shiftedBounds = new List<ScreenshotElementBounds>(screenshot.Bounds.Count);
        foreach (var entry in screenshot.Bounds)
        {
            if (TryTransformBounds(entry.X, entry.Y, entry.Width, entry.Height, resolvedCrop, padding, out var shifted))
            {
                shiftedBounds.Add(
                    new ScreenshotElementBounds
                    {
                        Id = entry.Id,
                        AutomationId = entry.AutomationId,
                        X = shifted.X,
                        Y = shifted.Y,
                        Width = shifted.Width,
                        Height = shifted.Height,
                    }
                );
            }
        }

        return TransformPixels(screenshot, resolvedCrop, padding, canvasBackground, shiftedBounds);
    }

    /// <summary>
    /// Decodes, crops, pads, composites onto <paramref name="canvasBackground"/>, and re-encodes <paramref name="screenshot"/> using <see cref="PngCodec"/>.
    /// </summary>
    /// <param name="screenshot">Captured screenshot.</param>
    /// <param name="resolvedCrop">Validated crop rectangle, or <see langword="null"/> to keep full captured bounds.</param>
    /// <param name="padding">Outer canvas padding.</param>
    /// <param name="canvasBackground">Optional CSS background color (defaults to <c>"transparent"</c>).</param>
    /// <param name="shiftedBounds">Already-shifted element bounds matching the transformed coordinate space.</param>
    /// <returns>Transformed <see cref="Screenshot"/> (or <paramref name="screenshot"/> unchanged on the no-op fast path).</returns>
    internal static Screenshot TransformPixels(
        Screenshot screenshot,
        ScreenshotRect? resolvedCrop,
        CanvasPadding padding,
        string? canvasBackground,
        IReadOnlyList<ScreenshotElementBounds> shiftedBounds
    )
    {
        ArgumentNullException.ThrowIfNull(screenshot);
        ArgumentNullException.ThrowIfNull(shiftedBounds);

        var (bgR, bgG, bgB, bgA) = CssColorParser.ParseCanvasBackground(canvasBackground, nameof(canvasBackground));

        if (resolvedCrop is null && padding.IsZero)
        {
            return screenshot;
        }

        var cropRect = resolvedCrop ?? new ScreenshotRect(0, 0, screenshot.PixelWidth, screenshot.PixelHeight);
        ValidateCropRect(cropRect, screenshot.PixelWidth, screenshot.PixelHeight, nameof(resolvedCrop));

        var outWLong = (long)cropRect.Width + padding.Left + padding.Right;
        var outHLong = (long)cropRect.Height + padding.Top + padding.Bottom;
        if (outWLong <= 0 || outHLong <= 0 || outWLong > PngCodec.MaxDimension || outHLong > PngCodec.MaxDimension)
        {
            throw new ArgumentOutOfRangeException(
                nameof(padding),
                $"Transformed screenshot dimensions {outWLong}x{outHLong} exceed the maximum allowed dimension of {PngCodec.MaxDimension} px."
            );
        }

        var totalPixels = outWLong * outHLong;
        if (totalPixels > PngCodec.MaxTotalPixels)
        {
            throw new ArgumentOutOfRangeException(
                nameof(padding),
                $"Transformed screenshot total pixel count {totalPixels} exceeds the maximum allowed {PngCodec.MaxTotalPixels} pixels."
            );
        }

        var decoded = PngCodec.Decode(screenshot.PngBytes);
        if (decoded.Width != screenshot.PixelWidth || decoded.Height != screenshot.PixelHeight)
        {
            throw new InvalidDataException(
                $"Decoded PNG dimensions ({decoded.Width}x{decoded.Height}) do not match screenshot metadata ({screenshot.PixelWidth}x{screenshot.PixelHeight})."
            );
        }

        var outW = (int)outWLong;
        var outH = (int)outHLong;
        var outStride = checked(outW * 4);
        var outPixels = new byte[checked(outH * outStride)];

        if (bgR != 0 || bgG != 0 || bgB != 0 || bgA != 0)
        {
            FillSolidRgba(outPixels, outW, outH, bgR, bgG, bgB, bgA);
        }

        var srcPixels = decoded.Pixels;
        var srcStride = checked(decoded.Width * 4);
        var copyRowBytes = checked(cropRect.Width * 4);

        if (bgA == 0)
        {
            for (var row = 0; row < cropRect.Height; row++)
            {
                var srcOffset = ((cropRect.Y + row) * srcStride) + (cropRect.X * 4);
                var dstOffset = ((padding.Top + row) * outStride) + (padding.Left * 4);
                Buffer.BlockCopy(srcPixels, srcOffset, outPixels, dstOffset, copyRowBytes);
            }
        }
        else
        {
            var da = bgA / 255.0;
            for (var row = 0; row < cropRect.Height; row++)
            {
                var srcRowStart = ((cropRect.Y + row) * srcStride) + (cropRect.X * 4);
                var dstRowStart = ((padding.Top + row) * outStride) + (padding.Left * 4);
                for (var col = 0; col < cropRect.Width; col++)
                {
                    var s = srcRowStart + (col * 4);
                    var d = dstRowStart + (col * 4);
                    var srcA = srcPixels[s + 3];
                    if (srcA == 255)
                    {
                        outPixels[d] = srcPixels[s];
                        outPixels[d + 1] = srcPixels[s + 1];
                        outPixels[d + 2] = srcPixels[s + 2];
                        outPixels[d + 3] = 255;
                    }
                    else if (srcA > 0)
                    {
                        var sa = srcA / 255.0;
                        var invSa = 1.0 - sa;
                        var dstWeight = da * invSa;
                        var outAlpha = sa + dstWeight;
                        outPixels[d] = ClampByte(((srcPixels[s] * sa) + (bgR * dstWeight)) / outAlpha);
                        outPixels[d + 1] = ClampByte(((srcPixels[s + 1] * sa) + (bgG * dstWeight)) / outAlpha);
                        outPixels[d + 2] = ClampByte(((srcPixels[s + 2] * sa) + (bgB * dstWeight)) / outAlpha);
                        outPixels[d + 3] = ClampByte(outAlpha * 255.0);
                    }
                }
            }
        }

        List<ScreenshotElementBounds>? shiftedObstacles = null;
        if (screenshot.Obstacles.Count > 0)
        {
            shiftedObstacles = new List<ScreenshotElementBounds>(screenshot.Obstacles.Count);
            foreach (var obstacle in screenshot.Obstacles)
            {
                if (TryTransformBounds(obstacle.X, obstacle.Y, obstacle.Width, obstacle.Height, resolvedCrop, padding, out var shifted))
                {
                    shiftedObstacles.Add(
                        new ScreenshotElementBounds
                        {
                            Id = obstacle.Id,
                            AutomationId = obstacle.AutomationId,
                            X = shifted.X,
                            Y = shifted.Y,
                            Width = shifted.Width,
                            Height = shifted.Height,
                        }
                    );
                }
            }
        }

        var encodedPng = PngCodec.EncodeRgba(outW, outH, outPixels);
        return new Screenshot(
            screenshot.Format,
            outW,
            outH,
            encodedPng,
            pixelWidth: outW,
            pixelHeight: outH,
            dpiX: screenshot.DpiX,
            dpiY: screenshot.DpiY,
            bounds: shiftedBounds,
            obstacles: shiftedObstacles
        );
    }

    private static void FillSolidRgba(byte[] buffer, int width, int height, byte r, byte g, byte b, byte a)
    {
        var stride = width * 4;
        for (var x = 0; x < width; x++)
        {
            var offset = x * 4;
            buffer[offset] = r;
            buffer[offset + 1] = g;
            buffer[offset + 2] = b;
            buffer[offset + 3] = a;
        }

        for (var y = 1; y < height; y++)
        {
            Buffer.BlockCopy(buffer, 0, buffer, y * stride, stride);
        }
    }

    private static byte ClampByte(double value) => (byte)Math.Clamp(Math.Round(value), 0.0, 255.0);

    private static ScreenshotElementBounds? FindBounds(IReadOnlyList<ScreenshotElementBounds> bounds, string targetId)
    {
        for (var i = 0; i < bounds.Count; i++)
        {
            if (string.Equals(bounds[i].Id, targetId, StringComparison.Ordinal))
            {
                return bounds[i];
            }
        }

        for (var i = 0; i < bounds.Count; i++)
        {
            if (string.Equals(bounds[i].AutomationId, targetId, StringComparison.Ordinal))
            {
                return bounds[i];
            }
        }

        return null;
    }
}
