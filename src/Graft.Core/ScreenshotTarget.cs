using Graft.Protocol;

namespace Graft.Core;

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
