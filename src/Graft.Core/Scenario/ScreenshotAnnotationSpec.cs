using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Parsed declarative annotation entry inside a Scenario <c>screenshot</c> step.
/// </summary>
/// <param name="Type">Annotation type (<c>highlight</c>, <c>callout</c>, <c>badge</c>, <c>arrow</c>, or <c>redact</c>).</param>
/// <param name="Target">Primary target selector for non-arrow annotations.</param>
/// <param name="From">Source selector for <c>arrow</c>.</param>
/// <param name="To">Destination selector for <c>arrow</c>.</param>
/// <param name="Label">Optional label text for <c>callout</c> or <c>arrow</c>.</param>
/// <param name="Placement">Optional placement for <c>callout</c> (<c>auto</c>, <c>top</c>, <c>bottom</c>, <c>left</c>, or <c>right</c>).</param>
/// <param name="Step">Optional positive step number for <c>badge</c>.</param>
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
);
