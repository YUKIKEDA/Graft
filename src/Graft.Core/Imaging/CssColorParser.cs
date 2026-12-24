using System.Globalization;

namespace Graft.Core.Imaging;

/// <summary>
/// Pure-managed CSS color parser supporting <c>transparent</c>, <c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c>, <c>#RRGGBBAA</c>,
/// <c>rgb(...)</c>, and <c>rgba(...)</c>.
/// </summary>
internal static class CssColorParser
{
    internal const string DefaultCanvasBackground = "transparent";

    private const NumberStyles ChannelNumberStyles = NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent | NumberStyles.AllowLeadingSign;

    internal static (byte R, byte G, byte B, byte A) ParseCanvasBackground(string? value, string paramName = "canvasBackground")
    {
        if (value is null)
        {
            return (0, 0, 0, 0);
        }

        if (!TryParseRgba(value, out var r, out var g, out var b, out var a))
        {
            throw new ArgumentException(
                $"Canvas background color '{value}' is invalid. Expected 'transparent', #RGB, #RGBA, #RRGGBB, #RRGGBBAA, rgb(...), or rgba(...).",
                paramName
            );
        }

        return (r, g, b, a);
    }

    internal static bool TryParseRgba(string? value, out byte r, out byte g, out byte b, out byte a)
    {
        r = 0;
        g = 0;
        b = 0;
        a = 0;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch < 0x20 || ch == 0x7F)
            {
                return false;
            }
        }

        var trimmed = value.AsSpan().Trim();
        if (trimmed.Equals("transparent", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (trimmed[0] == '#')
        {
            return TryParseHex(trimmed[1..], out r, out g, out b, out a);
        }

        if (trimmed.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase) && trimmed[^1] == ')')
        {
            return TryParseFunctionalRgba(trimmed[5..^1], expectAlpha: true, out r, out g, out b, out a);
        }

        if (trimmed.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && trimmed[^1] == ')')
        {
            return TryParseFunctionalRgba(trimmed[4..^1], expectAlpha: false, out r, out g, out b, out a);
        }

        return false;
    }

    private static bool TryParseHex(ReadOnlySpan<char> hex, out byte r, out byte g, out byte b, out byte a)
    {
        r = 0;
        g = 0;
        b = 0;
        a = 255;

        if (hex.Length is not (3 or 4 or 6 or 8))
        {
            return false;
        }

        foreach (var ch in hex)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        switch (hex.Length)
        {
            case 3:
                r = (byte)(Uri.FromHex(hex[0]) * 17);
                g = (byte)(Uri.FromHex(hex[1]) * 17);
                b = (byte)(Uri.FromHex(hex[2]) * 17);
                a = 255;
                return true;

            case 4:
                r = (byte)(Uri.FromHex(hex[0]) * 17);
                g = (byte)(Uri.FromHex(hex[1]) * 17);
                b = (byte)(Uri.FromHex(hex[2]) * 17);
                a = (byte)(Uri.FromHex(hex[3]) * 17);
                return true;

            case 6:
                r = byte.Parse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                g = byte.Parse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                b = byte.Parse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                a = 255;
                return true;

            case 8:
                r = byte.Parse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                g = byte.Parse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                b = byte.Parse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                a = byte.Parse(hex[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                return true;

            default:
                return false;
        }
    }

    private static bool TryParseFunctionalRgba(ReadOnlySpan<char> inner, bool expectAlpha, out byte r, out byte g, out byte b, out byte a)
    {
        r = 0;
        g = 0;
        b = 0;
        a = 255;

        var expectedParts = expectAlpha ? 4 : 3;
        Span<Range> ranges = stackalloc Range[5];
        var count = inner.Split(ranges, ',');
        if (count != expectedParts)
        {
            return false;
        }

        if (
            !TryParseRgbChannel(inner[ranges[0]], out r)
            || !TryParseRgbChannel(inner[ranges[1]], out g)
            || !TryParseRgbChannel(inner[ranges[2]], out b)
        )
        {
            return false;
        }

        if (!expectAlpha)
        {
            return true;
        }

        var alphaToken = inner[ranges[3]].Trim();
        if (
            alphaToken.IsEmpty
            || !double.TryParse(alphaToken, ChannelNumberStyles, CultureInfo.InvariantCulture, out var alpha)
            || !double.IsFinite(alpha)
            || alpha < 0.0
            || alpha > 1.0
        )
        {
            return false;
        }

        a = (byte)Math.Clamp(Math.Round(alpha * 255.0), 0.0, 255.0);
        return true;
    }

    private static bool TryParseRgbChannel(ReadOnlySpan<char> token, out byte channel)
    {
        channel = 0;
        var trimmed = token.Trim();
        if (trimmed.IsEmpty)
        {
            return false;
        }

        if (trimmed[^1] == '%')
        {
            var numberSpan = trimmed[..^1];
            if (
                numberSpan.IsEmpty
                || !double.TryParse(numberSpan, ChannelNumberStyles, CultureInfo.InvariantCulture, out var pct)
                || !double.IsFinite(pct)
                || pct < 0.0
                || pct > 100.0
            )
            {
                return false;
            }

            channel = (byte)Math.Clamp(Math.Round(pct * 255.0 / 100.0), 0.0, 255.0);
            return true;
        }

        if (
            !double.TryParse(trimmed, ChannelNumberStyles, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value)
            || value < 0.0
            || value > 255.0
        )
        {
            return false;
        }

        channel = (byte)Math.Clamp(Math.Round(value), 0.0, 255.0);
        return true;
    }
}
