using System.Globalization;
using System.Text;

namespace Graft.Docs;

/// <summary>
/// Pure-managed text advance width and text element count helpers shared between SVG and Skia renderers.
/// </summary>
internal static class AnnotationTextMetrics
{
    internal const double LatinAdvanceFactor = 0.58;
    internal const double WideCjkAdvanceFactor = 1.05;
    internal const double NonAsciiNarrowAdvanceFactor = 0.68;
    internal const double BoldWidthMultiplier = 1.06;

    /// <summary>
    /// Counts Unicode text elements (grapheme clusters) in <paramref name="text"/>.
    /// </summary>
    /// <param name="text">Text string.</param>
    /// <returns>Number of text elements.</returns>
    public static int CountTextElements(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        return new StringInfo(text).LengthInTextElements;
    }

    /// <summary>
    /// Estimates horizontal advance width in pixels for <paramref name="text"/> at <paramref name="fontSize"/> and <paramref name="numericFontWeight"/>.
    /// </summary>
    /// <param name="text">Text string.</param>
    /// <param name="fontSize">Font size in pixels (finite and positive).</param>
    /// <param name="numericFontWeight">Numeric CSS font weight in [100, 900].</param>
    /// <returns>Estimated horizontal width in pixels.</returns>
    public static double EstimateTextWidth(string? text, double fontSize, int numericFontWeight = 400)
    {
        if (!double.IsFinite(fontSize) || fontSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fontSize), fontSize, "Font size must be finite and positive.");
        }

        if (string.IsNullOrEmpty(text))
        {
            return 0.0;
        }

        var units = 0.0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsWideGlyph(rune))
            {
                units += WideCjkAdvanceFactor;
            }
            else if (rune.Value > 0x00FF)
            {
                units += NonAsciiNarrowAdvanceFactor;
            }
            else
            {
                units += LatinAdvanceFactor;
            }
        }

        var weightFactor = numericFontWeight >= 600 ? BoldWidthMultiplier : 1.0;
        return units * fontSize * weightFactor;
    }

    private static bool IsWideGlyph(Rune rune)
    {
        var v = rune.Value;
        return v
            is (>= 0x1100 and <= 0x115F)
                or (>= 0x2E80 and <= 0x303E)
                or (>= 0x3040 and <= 0x33FF)
                or (>= 0x3400 and <= 0x4DBF)
                or (>= 0x4E00 and <= 0x9FFF)
                or (>= 0xA960 and <= 0xA97F)
                or (>= 0xAC00 and <= 0xD7A3)
                or (>= 0xF900 and <= 0xFAFF)
                or (>= 0xFE10 and <= 0xFE6F)
                or (>= 0xFF01 and <= 0xFF60)
                or (>= 0xFFE0 and <= 0xFFE6)
                or (>= 0x1F000 and <= 0x1FAFF)
                or (>= 0x20000 and <= 0x3FFFF);
    }
}
