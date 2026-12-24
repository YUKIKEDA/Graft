namespace Graft.Core.Imaging;

/// <summary>
/// Pure-managed RGBA pixel comparison and diff-image generator.
/// </summary>
internal static class ScreenshotComparer
{
    internal readonly record struct ComparisonOutcome(
        bool Matched,
        int DiffPixelCount,
        int TotalPixelCount,
        double DiffPixelRatio,
        byte[]? DiffPngBytes
    );

    internal static ComparisonOutcome Compare(PngCodec.RgbaImage baseline, PngCodec.RgbaImage actual, ScreenshotExpectOptions options)
    {
        if (baseline.Width != actual.Width || baseline.Height != actual.Height)
        {
            throw new InvalidOperationException("Compare requires equal image dimensions.");
        }

        var width = actual.Width;
        var height = actual.Height;
        var totalPixels = checked(width * height);
        var tolerance = options.ChannelTolerance;
        var mask = BuildMask(width, height, options.MaskRegions);

        var baselinePixels = baseline.Pixels;
        var actualPixels = actual.Pixels;
        var diffPixelCount = 0;

        for (var i = 0; i < totalPixels; i++)
        {
            if (mask is not null && mask[i])
            {
                continue;
            }

            var p = i * 4;
            if (
                Math.Abs(actualPixels[p] - baselinePixels[p]) > tolerance
                || Math.Abs(actualPixels[p + 1] - baselinePixels[p + 1]) > tolerance
                || Math.Abs(actualPixels[p + 2] - baselinePixels[p + 2]) > tolerance
                || Math.Abs(actualPixels[p + 3] - baselinePixels[p + 3]) > tolerance
            )
            {
                diffPixelCount++;
            }
        }

        var diffRatio = totalPixels == 0 ? 0.0 : (double)diffPixelCount / totalPixels;
        var matched = IsWithinThresholds(diffPixelCount, diffRatio, options);
        if (matched)
        {
            return new ComparisonOutcome(Matched: true, diffPixelCount, totalPixels, diffRatio, DiffPngBytes: null);
        }

        var diffRgba = RenderDiffImage(baselinePixels, actualPixels, totalPixels, tolerance, mask);
        var diffPng = PngCodec.EncodeRgba(width, height, diffRgba);
        return new ComparisonOutcome(Matched: false, diffPixelCount, totalPixels, diffRatio, diffPng);
    }

    private static bool IsWithinThresholds(int diffPixelCount, double diffRatio, ScreenshotExpectOptions options)
    {
        if (options.MaxDiffPixels is { } maxPixels)
        {
            if (diffPixelCount > maxPixels)
            {
                return false;
            }

            if (options.HasExplicitMaxDiffPixelRatio && diffRatio > options.MaxDiffPixelRatio)
            {
                return false;
            }

            return true;
        }

        return diffRatio <= options.MaxDiffPixelRatio;
    }

    private static bool[]? BuildMask(int width, int height, IReadOnlyList<ScreenshotMaskRegion>? regions)
    {
        if (regions is null || regions.Count == 0)
        {
            return null;
        }

        var mask = new bool[checked(width * height)];
        foreach (var region in regions)
        {
            var x0 = Math.Clamp(region.X, 0, width);
            var y0 = Math.Clamp(region.Y, 0, height);
            var x1 = (int)Math.Min((long)region.X + region.Width, width);
            var y1 = (int)Math.Min((long)region.Y + region.Height, height);
            if (x1 <= x0 || y1 <= y0)
            {
                continue;
            }

            for (var y = y0; y < y1; y++)
            {
                var rowOffset = y * width;
                Array.Fill(mask, true, rowOffset + x0, x1 - x0);
            }
        }

        return mask;
    }

    private static byte[] RenderDiffImage(byte[] baselinePixels, byte[] actualPixels, int totalPixels, int tolerance, bool[]? mask)
    {
        var diff = new byte[totalPixels * 4];
        for (var i = 0; i < totalPixels; i++)
        {
            var p = i * 4;
            if (mask is not null && mask[i])
            {
                // Neutral gray for masked regions excluded from comparison.
                diff[p] = 128;
                diff[p + 1] = 128;
                diff[p + 2] = 128;
                diff[p + 3] = 255;
                continue;
            }

            var differs =
                Math.Abs(actualPixels[p] - baselinePixels[p]) > tolerance
                || Math.Abs(actualPixels[p + 1] - baselinePixels[p + 1]) > tolerance
                || Math.Abs(actualPixels[p + 2] - baselinePixels[p + 2]) > tolerance
                || Math.Abs(actualPixels[p + 3] - baselinePixels[p + 3]) > tolerance;

            if (differs)
            {
                // Highlight mismatched pixels in bright magenta.
                diff[p] = 255;
                diff[p + 1] = 0;
                diff[p + 2] = 255;
                diff[p + 3] = 255;
            }
            else
            {
                // Dim matched pixels from the actual image for visual context.
                diff[p] = (byte)(actualPixels[p] / 3);
                diff[p + 1] = (byte)(actualPixels[p + 1] / 3);
                diff[p + 2] = (byte)(actualPixels[p + 2] / 3);
                diff[p + 3] = 255;
            }
        }

        return diff;
    }
}
