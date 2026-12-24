using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Parsed declarative annotation entry inside a Scenario <c>screenshot</c> step.
/// </summary>
/// <param name="Type">Annotation type (<c>highlight</c>, <c>callout</c>, <c>badge</c>, <c>arrow</c>, or <c>redact</c>).</param>
/// <param name="Target">Primary target selector for non-arrow annotations.</param>
/// <param name="From">Source selector for <c>arrow</c>.</param>
/// <param name="To">Destination selector for <c>arrow</c>.</param>
/// <param name="Label">Optional label text for <c>callout</c>, <c>badge</c> (mutually exclusive with <paramref name="Step"/>), or <c>arrow</c>.</param>
/// <param name="Placement">Optional placement for <c>callout</c> (<c>auto</c>, <c>top</c>, <c>bottom</c>, <c>left</c>, or <c>right</c>).</param>
/// <param name="Step">Optional positive step number for <c>badge</c> (mutually exclusive with <paramref name="Label"/>).</param>
/// <param name="Spotlight">Whether <c>highlight</c> dims the surrounding image.</param>
/// <param name="Mode">Optional redaction mode for <c>redact</c> (<c>Solid</c>, <c>Blur</c>, or <c>Pixelate</c>).</param>
public sealed record ScreenshotAnnotationSpec(
    string Type,
    Selector? Target = null,
    Selector? From = null,
    Selector? To = null,
    string? Label = null,
    string? Placement = null,
    int? Step = null,
    bool Spotlight = false,
    string? Mode = null
)
{
    /// <summary>
    /// Gets the multi-element union selectors for non-arrow annotations.
    /// </summary>
    public IReadOnlyList<Selector>? Targets { get; init; }

    /// <summary>
    /// Gets the explicit pixel-space rectangle for non-arrow annotations.
    /// </summary>
    public ScreenshotRect? Rect { get; init; }

    /// <summary>
    /// Gets the multi-element union source selectors for <c>arrow</c>.
    /// </summary>
    public IReadOnlyList<Selector>? FromTargets { get; init; }

    /// <summary>
    /// Gets the explicit pixel-space source rectangle for <c>arrow</c>.
    /// </summary>
    public ScreenshotRect? FromRect { get; init; }

    /// <summary>
    /// Gets the multi-element union destination selectors for <c>arrow</c>.
    /// </summary>
    public IReadOnlyList<Selector>? ToTargets { get; init; }

    /// <summary>
    /// Gets the explicit pixel-space destination rectangle for <c>arrow</c>.
    /// </summary>
    public ScreenshotRect? ToRect { get; init; }

    /// <summary>
    /// Gets the optional border placement override for <c>highlight</c> (<c>center</c>, <c>inside</c>, or <c>outside</c>).
    /// </summary>
    public string? BorderPlacement { get; init; }

    /// <summary>
    /// Gets the optional non-negative border offset in pixels for <c>highlight</c>.
    /// </summary>
    public double? BorderOffsetPx { get; init; }

    /// <summary>
    /// Gets the optional callout shape style (<c>leader</c>, <c>speech</c>, <c>tag</c>, or <c>plain</c>) for <c>callout</c>.
    /// </summary>
    public string? CalloutStyle { get; init; }

    /// <summary>
    /// Gets optional per-annotation visual style overrides.
    /// </summary>
    public ScreenshotAnnotationStyleSpec? Style { get; init; }
}
