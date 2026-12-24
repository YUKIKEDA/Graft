using System.Text.Json.Serialization;

namespace Graft.Core.Scenario;

/// <summary>
/// Per-annotation visual style override specification for Scenario JSON and MCP screenshot annotations.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ScreenshotAnnotationStyleSpec
{
    /// <summary>
    /// Gets the optional border, leader, arrow, or badge ring CSS color override.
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
    /// Gets the optional interior fill CSS color override.
    /// </summary>
    [JsonPropertyName("fillColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FillColor { get; init; }

    /// <summary>
    /// Gets the optional label text CSS color override.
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
    [JsonConverter(typeof(FlexibleFontWeightJsonConverter))]
    public string? FontWeight { get; init; }

    /// <summary>
    /// Gets the optional internal padding override for callout boxes and badge pills.
    /// </summary>
    [JsonPropertyName("padding")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ScreenshotPaddingSpec? Padding { get; init; }

    /// <summary>
    /// Gets the optional non-negative corner radius override in pixels.
    /// </summary>
    [JsonPropertyName("cornerRadius")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CornerRadius { get; init; }
}
