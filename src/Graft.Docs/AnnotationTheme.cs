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
    /// Gets the accent color (CSS hex or color string) used for highlights, badges, and arrows.
    /// </summary>
    [JsonPropertyName("accentColor")]
    public string AccentColor { get; init; } = "#2563EB";

    /// <summary>
    /// Gets the stroke width in pixels for highlights and arrows.
    /// </summary>
    [JsonPropertyName("strokeWidth")]
    public double StrokeWidth { get; init; } = 3.0;

    /// <summary>
    /// Gets the font family used for callout labels and badge numerals.
    /// </summary>
    [JsonPropertyName("fontFamily")]
    public string FontFamily { get; init; } = "Segoe UI";

    /// <summary>
    /// Gets the circle radius in pixels for numbered step badges.
    /// </summary>
    [JsonPropertyName("badgeRadius")]
    public double BadgeRadius { get; init; } = 14.0;

    /// <summary>
    /// Gets the corner radius in pixels for rounded highlight rectangles and callout bubbles.
    /// </summary>
    [JsonPropertyName("cornerRadius")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CornerRadius { get; init; } = 6.0;

    /// <summary>
    /// Gets the overlay dim color used when spotlight mode is enabled.
    /// </summary>
    [JsonPropertyName("spotlightColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SpotlightColor { get; init; } = "rgba(15, 23, 42, 0.45)";

    /// <summary>
    /// Gets the badge numeral foreground color.
    /// </summary>
    [JsonPropertyName("badgeTextColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BadgeTextColor { get; init; } = "#FFFFFF";

    /// <summary>
    /// Gets the callout bubble background fill color.
    /// </summary>
    [JsonPropertyName("calloutBackgroundColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CalloutBackgroundColor { get; init; } = "#FFFFFF";

    /// <summary>
    /// Gets the callout bubble text color.
    /// </summary>
    [JsonPropertyName("calloutTextColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CalloutTextColor { get; init; } = "#0F172A";

    /// <summary>
    /// Gets the solid redaction fill color.
    /// </summary>
    [JsonPropertyName("redactColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RedactColor { get; init; } = "#0F172A";

    /// <summary>
    /// Gets the default highlight border placement (<see langword="null"/> resolves to <see cref="Graft.Docs.HighlightBorderPlacement.Center"/>).
    /// </summary>
    [JsonPropertyName("highlightBorderPlacement")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HighlightBorderPlacement? HighlightBorderPlacement { get; init; }

    /// <summary>
    /// Gets the default highlight border offset in pixels (<see langword="null"/> resolves to <c>0.0</c>).
    /// </summary>
    [JsonPropertyName("highlightBorderOffsetPx")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? HighlightBorderOffsetPx { get; init; }

    /// <summary>
    /// Gets the optional default highlight interior fill color (defaults to no fill when <see langword="null"/>).
    /// </summary>
    [JsonPropertyName("highlightFillColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HighlightFillColor { get; init; }

    /// <summary>
    /// Gets the optional default callout shape variant (defaults to <see cref="Graft.Docs.CalloutStyle.Leader"/> when <see langword="null"/>).
    /// </summary>
    [JsonPropertyName("calloutStyle")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CalloutStyle? CalloutStyle { get; init; }

    /// <summary>
    /// Gets the optional default callout border and leader color (falls back to <see cref="AccentColor"/> when <see langword="null"/>).
    /// </summary>
    [JsonPropertyName("calloutBorderColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CalloutBorderColor { get; init; }

    /// <summary>
    /// Gets the optional default callout label font size in pixels (defaults to <c>14.0</c> when <see langword="null"/>).
    /// </summary>
    [JsonPropertyName("calloutFontSize")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CalloutFontSize { get; init; }

    /// <summary>
    /// Gets the optional default callout label font weight (<c>normal</c>, <c>bold</c>, or integer <c>100</c>–<c>900</c>; defaults to <c>normal</c>).
    /// </summary>
    [JsonPropertyName("calloutFontWeight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(AnnotationFontWeightJsonConverter))]
    public string? CalloutFontWeight { get; init; }

    /// <summary>
    /// Gets the optional default internal padding for callout boxes (defaults to <c>(8, 10, 8, 10)</c>, or <c>(4, 8, 4, 8)</c> for <see cref="Graft.Docs.CalloutStyle.Tag"/>).
    /// </summary>
    [JsonPropertyName("calloutPadding")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnnotationPadding? CalloutPadding { get; init; }

    /// <summary>
    /// Gets the optional default badge background fill color (falls back to <see cref="AccentColor"/> when <see langword="null"/>).
    /// </summary>
    [JsonPropertyName("badgeFillColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BadgeFillColor { get; init; }

    /// <summary>
    /// Gets the optional default badge ring border color (falls back to <see cref="BadgeTextColor"/> when <see langword="null"/>).
    /// </summary>
    [JsonPropertyName("badgeBorderColor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BadgeBorderColor { get; init; }

    /// <summary>
    /// Gets the optional default badge label font size in pixels (defaults to <c>Math.Max(11.0, BadgeRadius * 1.05)</c> when <see langword="null"/>).
    /// </summary>
    [JsonPropertyName("badgeFontSize")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? BadgeFontSize { get; init; }

    /// <summary>
    /// Gets the optional default badge label font weight (<c>normal</c>, <c>bold</c>, or integer <c>100</c>–<c>900</c>; defaults to <c>bold</c>).
    /// </summary>
    [JsonPropertyName("badgeFontWeight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(AnnotationFontWeightJsonConverter))]
    public string? BadgeFontWeight { get; init; }

    /// <summary>
    /// Gets the optional default arrow label font size in pixels (defaults to <c>13.0</c> when <see langword="null"/>).
    /// </summary>
    [JsonPropertyName("arrowFontSize")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ArrowFontSize { get; init; }

    /// <summary>
    /// Gets the optional default arrow label font weight (<c>normal</c>, <c>bold</c>, or integer <c>100</c>–<c>900</c>; defaults to <c>normal</c>).
    /// </summary>
    [JsonPropertyName("arrowFontWeight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(AnnotationFontWeightJsonConverter))]
    public string? ArrowFontWeight { get; init; }
}
