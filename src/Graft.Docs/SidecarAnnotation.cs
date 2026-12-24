using System.Text.Json.Serialization;
using Graft.Core;

namespace Graft.Docs;

/// <summary>
/// Serialized annotation entry inside <see cref="SidecarDocument.Annotations"/>.
/// </summary>
public sealed class SidecarAnnotation
{
    /// <summary>
    /// Gets the annotation type (<c>highlight</c>, <c>callout</c>, <c>badge</c>, <c>arrow</c>, or <c>redact</c>).
    /// </summary>
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    /// <summary>
    /// Gets the primary target id when applicable.
    /// </summary>
    [JsonPropertyName("targetId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TargetId { get; init; }

    /// <summary>
    /// Gets the multi-target union ids when applicable.
    /// </summary>
    [JsonPropertyName("targetIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? TargetIds { get; init; }

    /// <summary>
    /// Gets the explicit pixel-space target rectangle when applicable.
    /// </summary>
    [JsonPropertyName("rect")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ScreenshotRect? Rect { get; init; }

    /// <summary>
    /// Gets the source target id for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("fromTargetId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FromTargetId { get; init; }

    /// <summary>
    /// Gets the multi-target union source ids for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("fromTargetIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? FromTargetIds { get; init; }

    /// <summary>
    /// Gets the explicit pixel-space source rectangle for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("fromRect")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ScreenshotRect? FromRect { get; init; }

    /// <summary>
    /// Gets the destination target id for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("toTargetId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToTargetId { get; init; }

    /// <summary>
    /// Gets the multi-target union destination ids for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("toTargetIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? ToTargetIds { get; init; }

    /// <summary>
    /// Gets the explicit pixel-space destination rectangle for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("toRect")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ScreenshotRect? ToRect { get; init; }

    /// <summary>
    /// Gets the optional text label for <c>callout</c>, <c>badge</c> (mutually exclusive with <see cref="Step"/>), or <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("label")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; init; }

    /// <summary>
    /// Gets the placement string for <c>callout</c> (<c>auto</c>, <c>top</c>, <c>bottom</c>, <c>left</c>, or <c>right</c>).
    /// </summary>
    [JsonPropertyName("placement")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placement { get; init; }

    /// <summary>
    /// Gets the optional callout shape style string (<c>leader</c>, <c>speech</c>, <c>tag</c>, or <c>plain</c>).
    /// </summary>
    [JsonPropertyName("calloutStyle")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CalloutStyle { get; init; }

    /// <summary>
    /// Gets the positive step numeral for <c>badge</c> (mutually exclusive with <see cref="Label"/>).
    /// </summary>
    [JsonPropertyName("step")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Step { get; init; }

    /// <summary>
    /// Gets whether spotlight dimming is enabled for <c>highlight</c>.
    /// </summary>
    [JsonPropertyName("spotlight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Spotlight { get; init; }

    /// <summary>
    /// Gets the border placement string for <c>highlight</c> (<c>center</c>, <c>inside</c>, or <c>outside</c>).
    /// </summary>
    [JsonPropertyName("borderPlacement")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BorderPlacement { get; init; }

    /// <summary>
    /// Gets the finite non-negative border offset in pixels for <c>highlight</c>.
    /// </summary>
    [JsonPropertyName("borderOffsetPx")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? BorderOffsetPx { get; init; }

    /// <summary>
    /// Gets the redaction mode (<c>Solid</c>, <c>Blur</c>, or <c>Pixelate</c>).
    /// </summary>
    [JsonPropertyName("mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Mode { get; init; }

    /// <summary>
    /// Gets optional per-annotation visual style overrides.
    /// </summary>
    [JsonPropertyName("style")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnnotationStyle? Style { get; init; }
}
