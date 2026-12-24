using System.Text.Json.Serialization;

namespace Graft.Core.Scenario;

/// <summary>
/// Declarative visual theme override specification for Scenario JSON <c>screenshot</c> steps and MCP <c>graft_screenshot</c>.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ScreenshotThemeSpec
{
    /// <summary>
    /// Gets the optional accent CSS color.
    /// </summary>
    [JsonPropertyName("accentColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccentColor { get; init; }

    /// <summary>
    /// Gets the optional positive stroke width in pixels.
    /// </summary>
    [JsonPropertyName("strokeWidth")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? StrokeWidth { get; init; }

    /// <summary>
    /// Gets the optional font family name.
    /// </summary>
    [JsonPropertyName("fontFamily")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FontFamily { get; init; }

    /// <summary>
    /// Gets the optional positive badge circle radius in pixels.
    /// </summary>
    [JsonPropertyName("badgeRadius")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? BadgeRadius { get; init; }

    /// <summary>
    /// Gets the optional non-negative corner radius in pixels.
    /// </summary>
    [JsonPropertyName("cornerRadius")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CornerRadius { get; init; }

    /// <summary>
    /// Gets the optional spotlight overlay dim CSS color.
    /// </summary>
    [JsonPropertyName("spotlightColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SpotlightColor { get; init; }

    /// <summary>
    /// Gets the optional badge text CSS color.
    /// </summary>
    [JsonPropertyName("badgeTextColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BadgeTextColor { get; init; }

    /// <summary>
    /// Gets the optional callout background CSS color.
    /// </summary>
    [JsonPropertyName("calloutBackgroundColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CalloutBackgroundColor { get; init; }

    /// <summary>
    /// Gets the optional callout text CSS color.
    /// </summary>
    [JsonPropertyName("calloutTextColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CalloutTextColor { get; init; }

    /// <summary>
    /// Gets the optional solid redaction fill CSS color.
    /// </summary>
    [JsonPropertyName("redactColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RedactColor { get; init; }

    /// <summary>
    /// Gets the optional default highlight interior fill CSS color.
    /// </summary>
    [JsonPropertyName("highlightFillColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HighlightFillColor { get; init; }

    /// <summary>
    /// Gets the optional default callout shape style (<c>leader</c>, <c>speech</c>, <c>tag</c>, or <c>plain</c>).
    /// </summary>
    [JsonPropertyName("calloutStyle")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CalloutStyle { get; init; }

    /// <summary>
    /// Gets the optional default callout border and leader CSS color.
    /// </summary>
    [JsonPropertyName("calloutBorderColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CalloutBorderColor { get; init; }

    /// <summary>
    /// Gets the optional default positive callout font size in pixels.
    /// </summary>
    [JsonPropertyName("calloutFontSize")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CalloutFontSize { get; init; }

    /// <summary>
    /// Gets the optional default callout font weight (<c>normal</c>, <c>bold</c>, or integer <c>100</c>–<c>900</c>).
    /// </summary>
    [JsonPropertyName("calloutFontWeight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(FlexibleFontWeightJsonConverter))]
    public string? CalloutFontWeight { get; init; }

    /// <summary>
    /// Gets the optional default callout internal padding.
    /// </summary>
    [JsonPropertyName("calloutPadding")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ScreenshotPaddingSpec? CalloutPadding { get; init; }

    /// <summary>
    /// Gets the optional default badge background fill CSS color.
    /// </summary>
    [JsonPropertyName("badgeFillColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BadgeFillColor { get; init; }

    /// <summary>
    /// Gets the optional default badge ring border CSS color.
    /// </summary>
    [JsonPropertyName("badgeBorderColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BadgeBorderColor { get; init; }

    /// <summary>
    /// Gets the optional default positive badge font size in pixels.
    /// </summary>
    [JsonPropertyName("badgeFontSize")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? BadgeFontSize { get; init; }

    /// <summary>
    /// Gets the optional default badge font weight (<c>normal</c>, <c>bold</c>, or integer <c>100</c>–<c>900</c>).
    /// </summary>
    [JsonPropertyName("badgeFontWeight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(FlexibleFontWeightJsonConverter))]
    public string? BadgeFontWeight { get; init; }

    /// <summary>
    /// Gets the optional default positive arrow label font size in pixels.
    /// </summary>
    [JsonPropertyName("arrowFontSize")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ArrowFontSize { get; init; }

    /// <summary>
    /// Gets the optional default arrow label font weight (<c>normal</c>, <c>bold</c>, or integer <c>100</c>–<c>900</c>).
    /// </summary>
    [JsonPropertyName("arrowFontWeight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(FlexibleFontWeightJsonConverter))]
    public string? ArrowFontWeight { get; init; }
}
