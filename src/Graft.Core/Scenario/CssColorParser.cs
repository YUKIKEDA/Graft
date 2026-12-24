using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;

namespace Graft.Core.Scenario;

/// <summary>
/// Parsed CSS color components plus SVG 1.1 compatible color and opacity representation.
/// </summary>
/// <param name="R">Red channel byte (0–255).</param>
/// <param name="G">Green channel byte (0–255).</param>
/// <param name="B">Blue channel byte (0–255).</param>
/// <param name="A">Alpha channel byte (0–255).</param>
/// <param name="IsNone">Whether the input was <c>none</c> or <c>transparent</c> (unpainted).</param>
/// <param name="SvgColor">SVG 1.1 color attribute value (e.g. <c>#2563EB</c>, <c>rgb(15, 23, 42)</c>, or <c>none</c>).</param>
/// <param name="SvgOpacity">Optional opacity attribute value in [0, 1) when alpha is translucent.</param>
internal readonly record struct ParsedCssColor(byte R, byte G, byte B, byte A, bool IsNone, string SvgColor, double? SvgOpacity);

/// <summary>
/// Unified CSS color parser and XML text control-character checker shared across <c>Graft.Core</c>, <c>Graft.Docs</c>, and <c>Graft.Docs.Skia</c>.
/// </summary>
internal static class CssColorParser
{
    private static readonly Regex RgbaRegex = new(
        @"^\s*rgba\(\s*([^,]+?)\s*,\s*([^,]+?)\s*,\s*([^,]+?)\s*,\s*([^)]+?)\s*\)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    private static readonly Regex RgbRegex = new(
        @"^\s*rgb\(\s*([^,]+?)\s*,\s*([^,]+?)\s*,\s*([^)]+?)\s*\)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    /// <summary>
    /// Parses a CSS color string (<c>transparent</c>, <c>none</c>, <c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c>, <c>#RRGGBBAA</c>, <c>rgb()</c>, or <c>rgba()</c>).
    /// </summary>
    /// <param name="value">Raw CSS color string.</param>
    /// <param name="paramName">Parameter name reported when throwing <see cref="ArgumentException"/>.</param>
    /// <returns>Parsed color components and SVG representation.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is null, whitespace, contains control characters, or is not a supported CSS color.</exception>
    public static ParsedCssColor Parse(string? value, string paramName)
    {
        if (TryParse(value, out var parsed, out var error))
        {
            return parsed;
        }

        throw new ArgumentException(error, paramName);
    }

    /// <summary>
    /// Attempts to parse a CSS color string into <see cref="ParsedCssColor"/>.
    /// </summary>
    /// <param name="value">Raw CSS color string.</param>
    /// <param name="parsed">Parsed color on success.</param>
    /// <param name="error">Validation error message on failure.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(string? value, out ParsedCssColor parsed, out string error)
    {
        parsed = default;

        if (string.IsNullOrWhiteSpace(value))
        {
            error = "Color value must not be null or whitespace.";
            return false;
        }

        if (ContainsControlOrInvalidXmlChar(value))
        {
            error = "Color value contains an invalid control character.";
            return false;
        }

        var trimmed = value.Trim();

        if (
            string.Equals(trimmed, "none", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "transparent", StringComparison.OrdinalIgnoreCase)
        )
        {
            parsed = new ParsedCssColor(0, 0, 0, 0, IsNone: true, SvgColor: "none", SvgOpacity: null);
            error = string.Empty;
            return true;
        }

        if (trimmed.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase))
        {
            var match = RgbaRegex.Match(trimmed);
            if (!match.Success)
            {
                error = $"Color '{value}' is not a valid rgba() value.";
                return false;
            }

            if (
                !TryParseRgbChannel(match.Groups[1].Value, value, out var rByte, out var rFmt, out error)
                || !TryParseRgbChannel(match.Groups[2].Value, value, out var gByte, out var gFmt, out error)
                || !TryParseRgbChannel(match.Groups[3].Value, value, out var bByte, out var bFmt, out error)
                || !TryParseAlpha(match.Groups[4].Value, value, out var alpha, out error)
            )
            {
                return false;
            }

            var aByte = (byte)Math.Clamp(Math.Round(alpha * 255.0), 0, 255);
            parsed = new ParsedCssColor(rByte, gByte, bByte, aByte, IsNone: false, $"rgb({rFmt}, {gFmt}, {bFmt})", alpha < 1.0 ? alpha : null);
            error = string.Empty;
            return true;
        }

        if (trimmed.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase))
        {
            var match = RgbRegex.Match(trimmed);
            if (!match.Success)
            {
                error = $"Color '{value}' is not a valid rgb() value.";
                return false;
            }

            if (
                !TryParseRgbChannel(match.Groups[1].Value, value, out var rByte, out var rFmt, out error)
                || !TryParseRgbChannel(match.Groups[2].Value, value, out var gByte, out var gFmt, out error)
                || !TryParseRgbChannel(match.Groups[3].Value, value, out var bByte, out var bFmt, out error)
            )
            {
                return false;
            }

            parsed = new ParsedCssColor(rByte, gByte, bByte, 255, IsNone: false, $"rgb({rFmt}, {gFmt}, {bFmt})", null);
            error = string.Empty;
            return true;
        }

        if (trimmed.StartsWith('#'))
        {
            var hex = trimmed.AsSpan(1);
            if (hex.Length == 3 && IsHex(hex))
            {
                var r = (byte)(Uri.FromHex(hex[0]) * 17);
                var g = (byte)(Uri.FromHex(hex[1]) * 17);
                var b = (byte)(Uri.FromHex(hex[2]) * 17);
                parsed = new ParsedCssColor(r, g, b, 255, IsNone: false, trimmed, null);
                error = string.Empty;
                return true;
            }

            if (hex.Length == 4 && IsHex(hex))
            {
                var r = (byte)(Uri.FromHex(hex[0]) * 17);
                var g = (byte)(Uri.FromHex(hex[1]) * 17);
                var b = (byte)(Uri.FromHex(hex[2]) * 17);
                var a = (byte)(Uri.FromHex(hex[3]) * 17);
                var expanded = $"#{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}";
                var opacity = a < 255 ? a / 255.0 : (double?)null;
                parsed = new ParsedCssColor(r, g, b, a, IsNone: false, expanded, opacity);
                error = string.Empty;
                return true;
            }

            if (hex.Length == 6 && IsHex(hex))
            {
                var r = byte.Parse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                var g = byte.Parse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                var b = byte.Parse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                parsed = new ParsedCssColor(r, g, b, 255, IsNone: false, trimmed, null);
                error = string.Empty;
                return true;
            }

            if (hex.Length == 8 && IsHex(hex))
            {
                var r = byte.Parse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                var g = byte.Parse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                var b = byte.Parse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                var a = byte.Parse(hex[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                var opacity = a < 255 ? a / 255.0 : (double?)null;
                parsed = new ParsedCssColor(r, g, b, a, IsNone: false, $"#{hex[..6]}", opacity);
                error = string.Empty;
                return true;
            }
        }

        error = $"Color '{value}' is not a supported CSS color (expected transparent, none, #RGB, #RGBA, #RRGGBB, #RRGGBBAA, rgb(), or rgba()).";
        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="value"/> contains an ASCII control character or an invalid XML 1.0 character.
    /// </summary>
    /// <param name="value">Text to inspect.</param>
    /// <returns><see langword="true"/> if an illegal character is present; otherwise <see langword="false"/>.</returns>
    public static bool ContainsControlOrInvalidXmlChar(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (char.IsSurrogatePair(value, i))
            {
                i++;
                continue;
            }

            if (ch < 0x20 || ch == 0x7F || !XmlConvert.IsXmlChar(ch))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParseRgbChannel(string token, string originalColor, out byte channelByte, out string formatted, out string error)
    {
        channelByte = 0;
        formatted = string.Empty;
        var trimmed = token.Trim();
        if (trimmed.EndsWith('%'))
        {
            var numberSpan = trimmed.AsSpan(0, trimmed.Length - 1);
            if (
                !double.TryParse(numberSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct)
                || !double.IsFinite(pct)
                || pct < 0
                || pct > 100
            )
            {
                error = $"Color '{originalColor}' has an invalid channel value '{trimmed}'.";
                return false;
            }

            channelByte = (byte)Math.Clamp(Math.Round(pct * 255.0 / 100.0), 0, 255);
            formatted = $"{pct.ToString("0.###", CultureInfo.InvariantCulture)}%";
            error = string.Empty;
            return true;
        }

        if (
            !double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var channel)
            || !double.IsFinite(channel)
            || channel < 0
            || channel > 255
        )
        {
            error = $"Color '{originalColor}' has an invalid channel value '{trimmed}'.";
            return false;
        }

        channelByte = (byte)Math.Clamp(Math.Round(channel), 0, 255);
        formatted = channel.ToString("0.###", CultureInfo.InvariantCulture);
        error = string.Empty;
        return true;
    }

    private static bool TryParseAlpha(string token, string originalColor, out double alpha, out string error)
    {
        var trimmed = token.Trim();
        if (
            !double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out alpha)
            || !double.IsFinite(alpha)
            || alpha < 0
            || alpha > 1
        )
        {
            error = $"Color '{originalColor}' has an invalid alpha value '{trimmed}'.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool IsHex(ReadOnlySpan<char> span)
    {
        foreach (var ch in span)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}
