using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: capture a window or element screenshot (optionally annotated with sidecar output) to a file path.
/// </summary>
/// <param name="Path">Destination output path (PNG or SVG depending on <paramref name="Format"/>).</param>
/// <param name="Target">Optional element to clip; window when omitted.</param>
/// <param name="PaddingPx">Optional non-negative pixel padding around an element clip.</param>
/// <param name="Background">Optional background mode (<c>transparent</c>, <c>theme</c>, or <c>white</c>).</param>
/// <param name="Format">Optional output format (<c>png</c>, <c>svg</c>, or <c>bakedPng</c>).</param>
/// <param name="SidecarPath">Optional path for the versioned (<c>v: 1</c>) sidecar JSON file.</param>
/// <param name="Annotations">Optional declarative annotations to render.</param>
/// <param name="Dpi">Optional fixed capture DPI override (<c>24.0</c>–<c>960.0</c>), applied to both axes.</param>
public sealed record ScreenshotOperation(
    string Path,
    Selector? Target = null,
    int? PaddingPx = null,
    string? Background = null,
    string? Format = null,
    string? SidecarPath = null,
    IReadOnlyList<ScreenshotAnnotationSpec>? Annotations = null,
    double? Dpi = null
) : TimedScenarioOperation(ScenarioActions.Screenshot)
{
    /// <summary>
    /// Gets the optional annotation auto-layout mode (<c>strict</c> or <c>bestEffort</c>).
    /// </summary>
    public string? LayoutMode { get; init; }

    /// <summary>
    /// Gets whether to automatically capture visible leaf UI obstacles during screenshot capture.
    /// Defaults to <see langword="true"/> when <see cref="Annotations"/> contains a <c>callout</c> or <c>badge</c>, and <see langword="false"/> otherwise.
    /// </summary>
    public bool? AutoObstacles { get; init; }

    /// <summary>
    /// Gets optional explicit element selectors or pixel-space rectangles to avoid during annotation auto-layout.
    /// </summary>
    public IReadOnlyList<ScreenshotAvoidSpec>? Avoid { get; init; }

    /// <summary>
    /// Gets optional visual theme overrides for SVG, baked PNG, and sidecar outputs.
    /// </summary>
    public ScreenshotThemeSpec? Theme { get; init; }

    /// <summary>
    /// Gets the optional post-capture crop specification.
    /// </summary>
    public ScreenshotCropSpec? Crop { get; init; }

    /// <summary>
    /// Gets the optional outer canvas padding applied around the screenshot after cropping.
    /// </summary>
    public CanvasPadding? CanvasPadding { get; init; }

    /// <summary>
    /// Gets the optional CSS color string used for outer canvas padding (defaults to <c>"transparent"</c>).
    /// </summary>
    public string? CanvasBackground { get; init; }
}
