using System.Text.Json.Serialization;

namespace Graft.Docs;

/// <summary>
/// Nullable per-annotation visual style overrides layered on top of <see cref="AnnotationTheme"/>.
/// </summary>
public sealed record AnnotationStyle
{
    /// <summary>
    /// Gets the optional border, callout leader, arrow, or badge ring CSS color override.
    /// </summary>
    [JsonPropertyName("borderColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BorderColor { get; init; }

    /// <summary>
    /// Gets the optional positive stroke width override in pixels.
    /// </summary>
    [JsonPropertyName("strokeWidth")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? StrokeWidth { get; init; }

    /// <summary>
    /// Gets the optional interior fill CSS color override (including translucent <c>rgba()</c>, <c>#RRGGBBAA</c>, <c>transparent</c>, or <c>none</c>).
    /// </summary>
    [JsonPropertyName("fillColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FillColor { get; init; }

    /// <summary>
    /// Gets the optional text foreground CSS color override for callout, badge, and arrow labels.
    /// </summary>
    [JsonPropertyName("textColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TextColor { get; init; }

    /// <summary>
    /// Gets the optional positive font size override in pixels.
    /// </summary>
    [JsonPropertyName("fontSize")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? FontSize { get; init; }

    /// <summary>
    /// Gets the optional font weight override (<c>normal</c>, <c>bold</c>, or integer <c>100</c>–<c>900</c>).
    /// </summary>
    [JsonPropertyName("fontWeight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(AnnotationFontWeightJsonConverter))]
    public string? FontWeight { get; init; }

    /// <summary>
    /// Gets the optional internal padding override for callout boxes and badge pills.
    /// </summary>
    [JsonPropertyName("padding")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnnotationPadding? Padding { get; init; }

    /// <summary>
    /// Gets the optional non-negative corner radius override in pixels for highlights and callouts.
    /// </summary>
    [JsonPropertyName("cornerRadius")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CornerRadius { get; init; }
}
