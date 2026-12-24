using System.Globalization;

namespace Graft.Core.Scenario;

/// <summary>
/// Validates and normalizes CSS-style font weights (<c>normal</c>, <c>bold</c>, or integer <c>100</c>–<c>900</c>).
/// </summary>
internal static class FontWeightParser
{
    public const int NormalNumericWeight = 400;
    public const int BoldNumericWeight = 700;
    public const int MinNumericWeight = 100;
    public const int MaxNumericWeight = 900;

    /// <summary>
    /// Attempts to validate and normalize a font weight string to its canonical SVG string and numeric Skia weight.
    /// </summary>
    /// <param name="value">Raw font weight string.</param>
    /// <param name="normalized">Canonical string (<c>normal</c>, <c>bold</c>, or <c>100</c>–<c>900</c>).</param>
    /// <param name="numericWeight">Numeric weight in [100, 900].</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool TryNormalize(string? value, out string normalized, out int numericWeight)
    {
        normalized = string.Empty;
        numericWeight = NormalNumericWeight;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, "normal", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "normal";
            numericWeight = NormalNumericWeight;
            return true;
        }

        if (string.Equals(trimmed, "bold", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "bold";
            numericWeight = BoldNumericWeight;
            return true;
        }

        // Accept strictly canonical 3-digit integer strings in [100, 900] without signs or leading zeros.
        if (
            trimmed.Length == 3
            && char.IsAsciiDigit(trimmed[0])
            && trimmed[0] != '0'
            && char.IsAsciiDigit(trimmed[1])
            && char.IsAsciiDigit(trimmed[2])
        )
        {
            var parsed = ((trimmed[0] - '0') * 100) + ((trimmed[1] - '0') * 10) + (trimmed[2] - '0');
            if (parsed is >= MinNumericWeight and <= MaxNumericWeight)
            {
                normalized = parsed.ToString(CultureInfo.InvariantCulture);
                numericWeight = parsed;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Validates and normalizes <paramref name="value"/>, throwing <see cref="ArgumentException"/> when invalid.
    /// </summary>
    /// <param name="value">Raw font weight string.</param>
    /// <param name="paramName">Parameter name for exception diagnostics.</param>
    /// <returns>Canonical font weight string and numeric weight.</returns>
    public static (string Canonical, int NumericWeight) Parse(string? value, string paramName)
    {
        if (TryNormalize(value, out var normalized, out var numericWeight))
        {
            return (normalized, numericWeight);
        }

        throw new ArgumentException($"Font weight '{value}' must be 'normal', 'bold', or an integer between 100 and 900.", paramName);
    }
}
