namespace Graft.Protocol.Messages;

/// <summary>
/// Wire constants and validation helpers for the optional <c>screenshot</c> <c>background</c> parameter.
/// </summary>
public static class ScreenshotBackground
{
    /// <summary>
    /// Leaves uncovered pixels alpha-clear.
    /// </summary>
    public const string Transparent = "transparent";

    /// <summary>
    /// Fills uncovered pixels with the target window's resolved background brush when available.
    /// </summary>
    public const string Theme = "theme";

    /// <summary>
    /// Fills uncovered pixels with solid white.
    /// </summary>
    public const string White = "white";

    /// <summary>
    /// Normalizes <paramref name="value"/> to its canonical lowercase wire constant when valid.
    /// </summary>
    /// <param name="value">Optional raw background value.</param>
    /// <param name="normalized">Canonical lowercase value when valid, or <see langword="null"/> when unset.</param>
    /// <returns><see langword="true"/> if <paramref name="value"/> is empty or a supported mode; otherwise <see langword="false"/>.</returns>
    public static bool TryNormalize(string? value, out string? normalized)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            normalized = null;
            return true;
        }

        if (string.Equals(value, Transparent, StringComparison.OrdinalIgnoreCase))
        {
            normalized = Transparent;
            return true;
        }

        if (string.Equals(value, Theme, StringComparison.OrdinalIgnoreCase))
        {
            normalized = Theme;
            return true;
        }

        if (string.Equals(value, White, StringComparison.OrdinalIgnoreCase))
        {
            normalized = White;
            return true;
        }

        normalized = null;
        return false;
    }
}
