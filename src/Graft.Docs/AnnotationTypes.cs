using System.Text.Json.Serialization;
using Graft.Core;

namespace Graft.Docs;

/// <summary>
/// Target SVG specification version emitted by <see cref="AnnotatedScreenshot.ToSvg"/>.
/// </summary>
public enum SvgVersion
{
    /// <summary>
    /// SVG 1.1 (uses <c>xlink:href</c> on <c>&lt;image&gt;</c> elements for maximum compatibility).
    /// </summary>
    Svg11,

    /// <summary>
    /// SVG 2.0 (uses <c>href</c> on <c>&lt;image&gt;</c> elements without the XLink namespace).
    /// </summary>
    Svg20,
}

/// <summary>
/// Preferred placement of a callout bubble relative to its target bounding box.
/// </summary>
public enum CalloutPlacement
{
    /// <summary>
    /// Selects the side that minimizes element overlap and avoids clipping outside the image.
    /// </summary>
    Auto,

    /// <summary>
    /// Places the callout above the target rectangle.
    /// </summary>
    Top,

    /// <summary>
    /// Places the callout below the target rectangle.
    /// </summary>
    Bottom,

    /// <summary>
    /// Places the callout to the left of the target rectangle.
    /// </summary>
    Left,

    /// <summary>
    /// Places the callout to the right of the target rectangle.
    /// </summary>
    Right,
}

/// <summary>
/// Visual shape variant rendered for a <c>callout</c> annotation.
/// </summary>
[JsonConverter(typeof(CalloutStyleJsonConverter))]
public enum CalloutStyle
{
    /// <summary>
    /// Rounded rectangle bubble connected to the target anchor by a straight leader line (default).
    /// </summary>
    Leader,

    /// <summary>
    /// Single continuous speech-bubble contour combining the rounded rectangle body and a triangular tail pointing to the target anchor.
    /// </summary>
    Speech,

    /// <summary>
    /// Compact label box with a short directional pointer triangle attached directly to the target-facing edge as one closed path.
    /// </summary>
    Tag,

    /// <summary>
    /// Styled rounded rectangle box with no leader line and no directional tail.
    /// </summary>
    Plain,
}

/// <summary>
/// Redaction rendering mode for sensitive regions.
/// </summary>
/// <remarks>
/// SVG overlays can only mask regions visually. Use <c>Graft.Docs.Skia</c> baked PNG output whenever
/// underlying pixels must be permanently overwritten.
/// </remarks>
public enum RedactionMode
{
    /// <summary>
    /// Covers the target rectangle with a solid opaque color.
    /// </summary>
    Solid,

    /// <summary>
    /// Applies a heavy Gaussian blur to the underlying pixels (baked PNG renderers).
    /// </summary>
    Blur,

    /// <summary>
    /// Replaces the underlying region with coarse mosaic blocks (baked PNG renderers).
    /// </summary>
    Pixelate,
}

/// <summary>
/// Placement of a highlight stroke relative to its target bounding box.
/// </summary>
[JsonConverter(typeof(HighlightBorderPlacementJsonConverter))]
public enum HighlightBorderPlacement
{
    /// <summary>
    /// Centers the highlight stroke on the target rectangle edge (default).
    /// </summary>
    Center,

    /// <summary>
    /// Draws the highlight stroke strictly inside the target rectangle so no pixels spill outside.
    /// </summary>
    Inside,

    /// <summary>
    /// Draws the highlight stroke strictly outside the target rectangle so target pixels remain uncovered.
    /// </summary>
    Outside,
}

/// <summary>
/// Immutable specification for a single annotation layered on top of a screenshot.
/// </summary>
public sealed class AnnotationSpec
{
    /// <summary>
    /// Type constant for a highlight rectangle.
    /// </summary>
    public const string HighlightType = "highlight";

    /// <summary>
    /// Type constant for a callout text bubble.
    /// </summary>
    public const string CalloutType = "callout";

    /// <summary>
    /// Type constant for a numbered step badge.
    /// </summary>
    public const string BadgeType = "badge";

    /// <summary>
    /// Type constant for an arrow connecting two targets.
    /// </summary>
    public const string ArrowType = "arrow";

    /// <summary>
    /// Type constant for a redacted sensitive region.
    /// </summary>
    public const string RedactType = "redact";

    /// <summary>
    /// Gets the annotation type (<c>highlight</c>, <c>callout</c>, <c>badge</c>, <c>arrow</c>, or <c>redact</c>).
    /// </summary>
    public required string Type { get; init; }

    /// <summary>
    /// Gets the primary target id for <c>highlight</c>, <c>callout</c>, <c>badge</c>, and <c>redact</c>.
    /// </summary>
    public string? TargetId { get; init; }

    /// <summary>
    /// Gets the multi-target union ids for <c>highlight</c>, <c>callout</c>, <c>badge</c>, and <c>redact</c>.
    /// </summary>
    public IReadOnlyList<string>? TargetIds { get; init; }

    /// <summary>
    /// Gets the explicit pixel-space target rectangle for <c>highlight</c>, <c>callout</c>, <c>badge</c>, and <c>redact</c>.
    /// </summary>
    public ScreenshotRect? Rect { get; init; }

    /// <summary>
    /// Gets the source target id for <c>arrow</c>.
    /// </summary>
    public string? FromTargetId { get; init; }

    /// <summary>
    /// Gets the multi-target union source ids for <c>arrow</c>.
    /// </summary>
    public IReadOnlyList<string>? FromTargetIds { get; init; }

    /// <summary>
    /// Gets the explicit pixel-space source rectangle for <c>arrow</c>.
    /// </summary>
    public ScreenshotRect? FromRect { get; init; }

    /// <summary>
    /// Gets the destination target id for <c>arrow</c>.
    /// </summary>
    public string? ToTargetId { get; init; }

    /// <summary>
    /// Gets the multi-target union destination ids for <c>arrow</c>.
    /// </summary>
    public IReadOnlyList<string>? ToTargetIds { get; init; }

    /// <summary>
    /// Gets the explicit pixel-space destination rectangle for <c>arrow</c>.
    /// </summary>
    public ScreenshotRect? ToRect { get; init; }

    /// <summary>
    /// Gets the optional text label for <c>callout</c>, <c>badge</c> (mutually exclusive with <see cref="Step"/>), or <c>arrow</c>.
    /// </summary>
    public string? Label { get; init; }

    /// <summary>
    /// Gets the placement preference for <c>callout</c>.
    /// </summary>
    public CalloutPlacement? Placement { get; init; }

    /// <summary>
    /// Gets the optional shape variant for <c>callout</c>.
    /// </summary>
    public CalloutStyle? CalloutStyle { get; init; }

    /// <summary>
    /// Gets the positive step numeral for <c>badge</c> (mutually exclusive with <see cref="Label"/>).
    /// </summary>
    public int? Step { get; init; }

    /// <summary>
    /// Gets a value indicating whether <c>highlight</c> dims the surrounding image.
    /// </summary>
    public bool Spotlight { get; init; }

    /// <summary>
    /// Gets the optional border placement override for <c>highlight</c>.
    /// </summary>
    public HighlightBorderPlacement? BorderPlacement { get; init; }

    /// <summary>
    /// Gets the optional finite non-negative border offset in pixels for <c>highlight</c>.
    /// </summary>
    public double? BorderOffsetPx { get; init; }

    /// <summary>
    /// Gets the redaction mode for <c>redact</c>.
    /// </summary>
    public RedactionMode? Mode { get; init; }

    /// <summary>
    /// Gets optional per-annotation visual style overrides layered on top of <see cref="AnnotationTheme"/>.
    /// </summary>
    public AnnotationStyle? Style { get; init; }
}
