using System.Text.Json.Serialization;

namespace Graft.Docs;

/// <summary>
/// Customizable visual tokens used by SVG and baked PNG annotation renderers.
/// </summary>
public sealed class AnnotationTheme
{
    /// <summary>
    /// Gets the default Graft documentation theme.
    /// </summary>
    public static AnnotationTheme Default { get; } = new();

    /// <summary>
    /// Gets or sets the accent color (CSS hex or color string) used for highlights, badges, and arrows.
    /// </summary>
    [JsonPropertyName("accentColor")]
    public string AccentColor { get; init; } = "#2563EB";

    /// <summary>
    /// Gets or sets the stroke width in pixels for highlights and arrows.
    /// </summary>
    [JsonPropertyName("strokeWidth")]
    public double StrokeWidth { get; init; } = 3.0;

    /// <summary>
    /// Gets or sets the font family used for callout labels and badge numerals.
    /// </summary>
    [JsonPropertyName("fontFamily")]
    public string FontFamily { get; init; } = "Segoe UI";

    /// <summary>
    /// Gets or sets the circle radius in pixels for numbered step badges.
    /// </summary>
    [JsonPropertyName("badgeRadius")]
    public double BadgeRadius { get; init; } = 14.0;

    /// <summary>
    /// Gets or sets the corner radius in pixels for rounded highlight rectangles and callout bubbles.
    /// </summary>
    [JsonPropertyName("cornerRadius")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CornerRadius { get; init; } = 6.0;

    /// <summary>
    /// Gets or sets the overlay dim color used when spotlight mode is enabled.
    /// </summary>
    [JsonPropertyName("spotlightColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SpotlightColor { get; init; } = "rgba(15, 23, 42, 0.45)";

    /// <summary>
    /// Gets or sets the badge numeral foreground color.
    /// </summary>
    [JsonPropertyName("badgeTextColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BadgeTextColor { get; init; } = "#FFFFFF";

    /// <summary>
    /// Gets or sets the callout bubble background fill color.
    /// </summary>
    [JsonPropertyName("calloutBackgroundColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CalloutBackgroundColor { get; init; } = "#FFFFFF";

    /// <summary>
    /// Gets or sets the callout bubble text color.
    /// </summary>
    [JsonPropertyName("calloutTextColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CalloutTextColor { get; init; } = "#0F172A";

    /// <summary>
    /// Gets or sets the solid redaction fill color.
    /// </summary>
    [JsonPropertyName("redactColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RedactColor { get; init; } = "#0F172A";
}
