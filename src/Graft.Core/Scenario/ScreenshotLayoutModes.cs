namespace Graft.Core.Scenario;

/// <summary>
/// Scenario JSON and MCP string constants for annotation auto-layout modes.
/// </summary>
public static class ScreenshotLayoutModes
{
    /// <summary>
    /// Fail-fast strict collision-free layout mode (default).
    /// </summary>
    public const string Strict = "strict";

    /// <summary>
    /// Best-effort minimum-penalty fallback layout mode.
    /// </summary>
    public const string BestEffort = "bestEffort";

    /// <summary>
    /// Validates and normalizes a layout mode string.
    /// </summary>
    /// <param name="value">Raw layout mode value, or <see langword="null"/> when omitted.</param>
    /// <param name="normalized">Normalized constant (<see cref="Strict"/> or <see cref="BestEffort"/>), or <see langword="null"/> when omitted.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is omitted or valid; otherwise <see langword="false"/>.</returns>
    public static bool TryNormalize(string? value, out string? normalized)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            normalized = null;
            return true;
        }

        if (string.Equals(value, Strict, StringComparison.Ordinal))
        {
            normalized = Strict;
            return true;
        }

        if (string.Equals(value, BestEffort, StringComparison.Ordinal))
        {
            normalized = BestEffort;
            return true;
        }

        normalized = null;
        return false;
    }
}
