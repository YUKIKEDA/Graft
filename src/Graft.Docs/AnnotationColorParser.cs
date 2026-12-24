using Graft.Core.Scenario;

namespace Graft.Docs;

/// <summary>
/// Parsed CSS color components and SVG 1.1 representation owned by <c>Graft.Docs</c>.
/// </summary>
/// <param name="R">Red channel byte (0–255).</param>
/// <param name="G">Green channel byte (0–255).</param>
/// <param name="B">Blue channel byte (0–255).</param>
/// <param name="A">Alpha channel byte (0–255).</param>
/// <param name="IsNone">Whether the input was <c>none</c> or <c>transparent</c> (unpainted).</param>
/// <param name="SvgColor">SVG 1.1 color attribute value.</param>
/// <param name="SvgOpacity">Optional opacity attribute value in [0, 1) when alpha is translucent.</param>
internal readonly record struct ParsedAnnotationColor(byte R, byte G, byte B, byte A, bool IsNone, string SvgColor, double? SvgOpacity);

/// <summary>
/// Shared CSS color parser used by both <see cref="SvgRenderer"/> and <c>SkiaAnnotationRenderer</c>.
/// </summary>
internal static class AnnotationColorParser
{
    /// <summary>
    /// Parses a CSS color string (<c>transparent</c>, <c>none</c>, <c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c>, <c>#RRGGBBAA</c>, <c>rgb()</c>, or <c>rgba()</c>).
    /// </summary>
    /// <param name="value">Raw CSS color string.</param>
    /// <param name="paramName">Parameter name reported when throwing <see cref="ArgumentException"/>.</param>
    /// <returns>Parsed color components and SVG 1.1 representation.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is null, whitespace, or malformed.</exception>
    public static ParsedAnnotationColor Parse(string? value, string paramName)
    {
        var parsed = CssColorParser.Parse(value, paramName);
        return new ParsedAnnotationColor(parsed.R, parsed.G, parsed.B, parsed.A, parsed.IsNone, parsed.SvgColor, parsed.SvgOpacity);
    }

    /// <summary>
    /// Attempts to parse a CSS color string without throwing.
    /// </summary>
    /// <param name="value">Raw CSS color string.</param>
    /// <param name="parsed">Parsed color on success.</param>
    /// <param name="error">Error description on failure.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(string? value, out ParsedAnnotationColor parsed, out string error)
    {
        if (CssColorParser.TryParse(value, out var raw, out error))
        {
            parsed = new ParsedAnnotationColor(raw.R, raw.G, raw.B, raw.A, raw.IsNone, raw.SvgColor, raw.SvgOpacity);
            return true;
        }

        parsed = default;
        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="value"/> contains an illegal XML 1.0 or ASCII control character.
    /// </summary>
    /// <param name="value">Text to inspect.</param>
    /// <returns><see langword="true"/> if invalid characters exist; otherwise <see langword="false"/>.</returns>
    public static bool ContainsControlOrInvalidXmlChar(string value) => CssColorParser.ContainsControlOrInvalidXmlChar(value);
}
