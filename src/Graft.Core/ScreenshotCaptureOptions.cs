namespace Graft.Core;

/// <summary>
/// Options for documentation-grade screenshot capture, including atomic pixel-space element bounds, padding crop, and background fill.
/// </summary>
public sealed class ScreenshotCaptureOptions
{
    /// <summary>
    /// Gets the optional list of target selectors to measure in the same UI dispatcher frame as the screenshot render.
    /// </summary>
    public IReadOnlyList<ScreenshotTarget>? Targets { get; init; }

    /// <summary>
    /// Gets the optional non-negative padding in pixels around an element clip, clamped to the rendered bitmap bounds. Ignored for window captures.
    /// </summary>
    public int? PaddingPx { get; init; }

    /// <summary>
    /// Gets the optional background mode (<c>transparent</c>, <c>theme</c>, or <c>white</c>).
    /// </summary>
    public string? Background { get; init; }

    /// <summary>
    /// Gets the optional fixed capture DPI override (<c>24.0</c>–<c>960.0</c>), applied to both axes.
    /// </summary>
    public double? Dpi { get; init; }

    /// <summary>
    /// Gets a value indicating whether to collect visible leaf UI element bounds in the same UI dispatcher frame as the screenshot render.
    /// </summary>
    public bool IncludeObstacles { get; init; }
}
