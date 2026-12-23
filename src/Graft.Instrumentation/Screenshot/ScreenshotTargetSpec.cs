using Graft.Instrumentation.Elements;

namespace Graft.Instrumentation.Screenshot;

#if GRAFT_TEST

/// <summary>
/// A target selector requested for atomic pixel-space measurement during screenshot capture.
/// </summary>
public sealed class ScreenshotTargetSpec
{
    /// <summary>
    /// Gets an optional caller-assigned identifier echoed in the returned bounds.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the selector resolved in the same UI dispatcher frame as the capture render.
    /// </summary>
    public required ElementSelector Selector { get; init; }
}

#endif
