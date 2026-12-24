namespace Graft.Protocol.Messages;

/// <summary>
/// Wire constants and validation helpers for the optional <c>screenshot</c> <c>dpi</c> parameter.
/// </summary>
public static class ScreenshotDpi
{
    /// <summary>
    /// Standard WPF logical DPI (one device-independent pixel is 1/96 inch).
    /// </summary>
    public const double DefaultDpi = 96.0;

    /// <summary>
    /// Minimum allowed capture DPI override.
    /// </summary>
    public const double MinDpi = 24.0;

    /// <summary>
    /// Maximum allowed capture DPI override.
    /// </summary>
    public const double MaxDpi = 960.0;

    /// <summary>
    /// Checks whether an optional capture DPI value is <see langword="null"/> or finite within [<see cref="MinDpi"/>, <see cref="MaxDpi"/>].
    /// </summary>
    /// <param name="dpi">Optional DPI override value.</param>
    /// <returns><see langword="true"/> when <paramref name="dpi"/> is <see langword="null"/> or within the supported range; otherwise <see langword="false"/>.</returns>
    public static bool IsValid(double? dpi) => dpi is not double value || (double.IsFinite(value) && value >= MinDpi && value <= MaxDpi);
}
