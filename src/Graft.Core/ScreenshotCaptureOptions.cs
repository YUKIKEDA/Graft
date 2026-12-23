using Graft.Protocol;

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
}

/// <summary>
/// A target element selector paired with an optional caller-assigned identifier for screenshot bounds reporting.
/// </summary>
public sealed class ScreenshotTarget
{
    /// <summary>
    /// Gets the optional caller-assigned identifier echoed in <see cref="Graft.Protocol.Messages.ScreenshotElementBounds.Id"/>.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the element selector resolved atomically during screenshot capture.
    /// </summary>
    public required SelectorQuery Selector { get; init; }
}
