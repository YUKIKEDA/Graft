using Graft.Core.Scenario;

namespace Graft.Docs;

internal readonly record struct ResolvedHighlightStyle(
    ParsedAnnotationColor BorderColor,
    double StrokeWidth,
    ParsedAnnotationColor FillColor,
    double CornerRadius
);

internal readonly record struct ResolvedCalloutStyle(
    CalloutStyle CalloutStyle,
    ParsedAnnotationColor BorderColor,
    double StrokeWidth,
    ParsedAnnotationColor FillColor,
    ParsedAnnotationColor TextColor,
    double FontSize,
    string FontWeight,
    int NumericFontWeight,
    AnnotationPadding Padding,
    double CornerRadius
);

internal readonly record struct ResolvedBadgeStyle(
    ParsedAnnotationColor FillColor,
    ParsedAnnotationColor BorderColor,
    double StrokeWidth,
    ParsedAnnotationColor TextColor,
    double FontSize,
    string FontWeight,
    int NumericFontWeight,
    AnnotationPadding? Padding
);

internal readonly record struct ResolvedArrowStyle(
    ParsedAnnotationColor BorderColor,
    double StrokeWidth,
    ParsedAnnotationColor TextColor,
    double FontSize,
    string FontWeight,
    int NumericFontWeight
);

internal readonly record struct ResolvedRedactStyle(ParsedAnnotationColor FillColor);

/// <summary>
/// Validates <see cref="AnnotationTheme"/>, <see cref="AnnotationStyle"/>, and <see cref="AnnotationSpec"/>
/// and resolves effective visual tokens with precedence:
/// per-annotation <see cref="AnnotationStyle"/> &gt; annotation-specific <see cref="AnnotationTheme"/> &gt; generic <see cref="AnnotationTheme"/> &gt; defaults.
/// </summary>
internal static class AnnotationStyleResolver
{
    internal const string DefaultSpotlightColor = "rgba(15, 23, 42, 0.45)";
    internal const string DefaultBadgeTextColor = "#FFFFFF";
    internal const string DefaultCalloutBackgroundColor = "#FFFFFF";
    internal const string DefaultCalloutTextColor = "#0F172A";
    internal const string DefaultRedactColor = "#0F172A";
    internal const double DefaultCornerRadius = 6.0;
    internal const double DefaultCalloutFontSize = 14.0;
    internal const double DefaultArrowFontSize = 13.0;
    internal const double DefaultBadgeStrokeWidth = 2.0;

    internal static readonly AnnotationPadding DefaultCalloutPadding = new(8.0, 10.0, 8.0, 10.0);
    internal static readonly AnnotationPadding DefaultTagCalloutPadding = new(4.0, 8.0, 4.0, 8.0);

    public static void ValidateTheme(AnnotationTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        _ = AnnotationColorParser.Parse(theme.AccentColor, nameof(AnnotationTheme.AccentColor));
        ValidateRequiredText(theme.FontFamily, nameof(AnnotationTheme.FontFamily));
        ValidatePositiveFinite(theme.StrokeWidth, nameof(AnnotationTheme.StrokeWidth), "Theme stroke width");
        ValidatePositiveFinite(theme.BadgeRadius, nameof(AnnotationTheme.BadgeRadius), "Theme badge radius");
        ValidateOptionalNonNegativeFinite(theme.CornerRadius, nameof(AnnotationTheme.CornerRadius), "Theme corner radius");

        ValidateOptionalColor(theme.SpotlightColor, nameof(AnnotationTheme.SpotlightColor));
        ValidateOptionalColor(theme.BadgeTextColor, nameof(AnnotationTheme.BadgeTextColor));
        ValidateOptionalColor(theme.CalloutBackgroundColor, nameof(AnnotationTheme.CalloutBackgroundColor));
        ValidateOptionalColor(theme.CalloutTextColor, nameof(AnnotationTheme.CalloutTextColor));
        ValidateOptionalColor(theme.RedactColor, nameof(AnnotationTheme.RedactColor));

        if (theme.HighlightBorderPlacement is { } borderPlacement)
        {
            HighlightGeometry.ValidateBorderPlacement(borderPlacement, nameof(AnnotationTheme.HighlightBorderPlacement));
        }

        if (theme.HighlightBorderOffsetPx is { } borderOffsetPx)
        {
            HighlightGeometry.ValidateBorderOffsetPx(borderOffsetPx, nameof(AnnotationTheme.HighlightBorderOffsetPx));
        }

        ValidateOptionalColor(theme.HighlightFillColor, nameof(AnnotationTheme.HighlightFillColor));

        if (theme.CalloutStyle is { } cs && !Enum.IsDefined(cs))
        {
            throw new ArgumentOutOfRangeException(nameof(AnnotationTheme.CalloutStyle), cs, "Unsupported callout style.");
        }

        ValidateOptionalColor(theme.CalloutBorderColor, nameof(AnnotationTheme.CalloutBorderColor));
        ValidateOptionalPositiveFinite(theme.CalloutFontSize, nameof(AnnotationTheme.CalloutFontSize), "Theme callout font size");
        ValidateOptionalFontWeight(theme.CalloutFontWeight, nameof(AnnotationTheme.CalloutFontWeight));
        ValidateOptionalColor(theme.BadgeFillColor, nameof(AnnotationTheme.BadgeFillColor));
        ValidateOptionalColor(theme.BadgeBorderColor, nameof(AnnotationTheme.BadgeBorderColor));
        ValidateOptionalPositiveFinite(theme.BadgeFontSize, nameof(AnnotationTheme.BadgeFontSize), "Theme badge font size");
        ValidateOptionalFontWeight(theme.BadgeFontWeight, nameof(AnnotationTheme.BadgeFontWeight));
        ValidateOptionalPositiveFinite(theme.ArrowFontSize, nameof(AnnotationTheme.ArrowFontSize), "Theme arrow font size");
        ValidateOptionalFontWeight(theme.ArrowFontWeight, nameof(AnnotationTheme.ArrowFontWeight));
    }

    public static void ValidateStyle(AnnotationStyle? style)
    {
        if (style is null)
        {
            return;
        }

        ValidateOptionalColor(style.BorderColor, nameof(AnnotationStyle.BorderColor));
        ValidateOptionalPositiveFinite(style.StrokeWidth, nameof(AnnotationStyle.StrokeWidth), "Annotation stroke width");
        ValidateOptionalColor(style.FillColor, nameof(AnnotationStyle.FillColor));
        ValidateOptionalColor(style.TextColor, nameof(AnnotationStyle.TextColor));
        ValidateOptionalPositiveFinite(style.FontSize, nameof(AnnotationStyle.FontSize), "Annotation font size");
        ValidateOptionalFontWeight(style.FontWeight, nameof(AnnotationStyle.FontWeight));
        ValidateOptionalNonNegativeFinite(style.CornerRadius, nameof(AnnotationStyle.CornerRadius), "Annotation corner radius");
    }

    public static void ValidateDocumentAnnotations(AnnotatedScreenshot document)
    {
        for (var i = 0; i < document.Annotations.Count; i++)
        {
            var annotation = document.Annotations[i];
            ArgumentNullException.ThrowIfNull(annotation);
            ValidateStyle(annotation.Style);

            if (annotation.CalloutStyle is { } cs && !Enum.IsDefined(cs))
            {
                throw new ArgumentOutOfRangeException(nameof(AnnotationSpec.CalloutStyle), cs, "Unsupported callout style.");
            }

            if (string.Equals(annotation.Type, AnnotationSpec.BadgeType, StringComparison.Ordinal))
            {
                _ = ResolveBadgeText(annotation);
            }
        }
    }

    public static string ResolveBadgeText(AnnotationSpec annotation)
    {
        var hasStep = annotation.Step.HasValue;
        var hasLabel = annotation.Label is not null;

        if (hasStep && hasLabel)
        {
            throw new ArgumentException("Badge annotation must specify either Step or Label, not both.", nameof(annotation));
        }

        if (!hasStep && !hasLabel)
        {
            throw new ArgumentException("Badge annotation requires either Step or Label.", nameof(annotation));
        }

        if (hasStep)
        {
            var step = annotation.Step!.Value;
            if (step <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(AnnotationSpec.Step), step, "Step number must be positive.");
            }

            return step.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        ValidateBadgeLabel(annotation.Label!, nameof(AnnotationSpec.Label));
        return annotation.Label!;
    }

    public static void ValidateBadgeLabel(string label, string paramName)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            throw new ArgumentException("Badge label must not be null or whitespace.", paramName);
        }

        if (AnnotationColorParser.ContainsControlOrInvalidXmlChar(label))
        {
            throw new ArgumentException("Badge label contains an invalid XML control character.", paramName);
        }
    }

    public static ResolvedHighlightStyle ResolveHighlight(AnnotationTheme theme, AnnotationStyle? style)
    {
        var borderColor = AnnotationColorParser.Parse(style?.BorderColor ?? theme.AccentColor, nameof(AnnotationStyle.BorderColor));
        var strokeWidth = style?.StrokeWidth ?? theme.StrokeWidth;
        var fillColor = AnnotationColorParser.Parse(style?.FillColor ?? theme.HighlightFillColor ?? "none", nameof(AnnotationStyle.FillColor));
        var cornerRadius = style?.CornerRadius ?? theme.CornerRadius ?? DefaultCornerRadius;
        return new ResolvedHighlightStyle(borderColor, strokeWidth, fillColor, cornerRadius);
    }

    public static ResolvedCalloutStyle ResolveCallout(AnnotationTheme theme, AnnotationSpec annotation)
    {
        var style = annotation.Style;
        var calloutStyle = annotation.CalloutStyle ?? theme.CalloutStyle ?? CalloutStyle.Leader;
        var borderColor = AnnotationColorParser.Parse(
            style?.BorderColor ?? theme.CalloutBorderColor ?? theme.AccentColor,
            nameof(AnnotationStyle.BorderColor)
        );
        var strokeWidth = style?.StrokeWidth ?? Math.Max(1.5, theme.StrokeWidth - 1.0);
        var fillColor = AnnotationColorParser.Parse(
            style?.FillColor ?? theme.CalloutBackgroundColor ?? DefaultCalloutBackgroundColor,
            nameof(AnnotationStyle.FillColor)
        );
        var textColor = AnnotationColorParser.Parse(
            style?.TextColor ?? theme.CalloutTextColor ?? DefaultCalloutTextColor,
            nameof(AnnotationStyle.TextColor)
        );
        var fontSize = style?.FontSize ?? theme.CalloutFontSize ?? DefaultCalloutFontSize;
        var (fontWeight, numericWeight) = FontWeightParser.Parse(
            style?.FontWeight ?? theme.CalloutFontWeight ?? "normal",
            nameof(AnnotationStyle.FontWeight)
        );
        var defaultPadding = calloutStyle == CalloutStyle.Tag ? DefaultTagCalloutPadding : DefaultCalloutPadding;
        var padding = style?.Padding ?? theme.CalloutPadding ?? defaultPadding;
        var cornerRadius = style?.CornerRadius ?? theme.CornerRadius ?? DefaultCornerRadius;

        return new ResolvedCalloutStyle(
            calloutStyle,
            borderColor,
            strokeWidth,
            fillColor,
            textColor,
            fontSize,
            fontWeight,
            numericWeight,
            padding,
            cornerRadius
        );
    }

    public static ResolvedBadgeStyle ResolveBadge(AnnotationTheme theme, AnnotationStyle? style)
    {
        var fillColor = AnnotationColorParser.Parse(style?.FillColor ?? theme.BadgeFillColor ?? theme.AccentColor, nameof(AnnotationStyle.FillColor));
        var borderColor = AnnotationColorParser.Parse(
            style?.BorderColor ?? theme.BadgeBorderColor ?? theme.BadgeTextColor ?? DefaultBadgeTextColor,
            nameof(AnnotationStyle.BorderColor)
        );
        var strokeWidth = style?.StrokeWidth ?? DefaultBadgeStrokeWidth;
        var textColor = AnnotationColorParser.Parse(
            style?.TextColor ?? theme.BadgeTextColor ?? DefaultBadgeTextColor,
            nameof(AnnotationStyle.TextColor)
        );
        var fontSize = style?.FontSize ?? theme.BadgeFontSize ?? Math.Max(11.0, theme.BadgeRadius * 1.05);
        var (fontWeight, numericWeight) = FontWeightParser.Parse(
            style?.FontWeight ?? theme.BadgeFontWeight ?? "bold",
            nameof(AnnotationStyle.FontWeight)
        );

        return new ResolvedBadgeStyle(fillColor, borderColor, strokeWidth, textColor, fontSize, fontWeight, numericWeight, style?.Padding);
    }

    public static ResolvedArrowStyle ResolveArrow(AnnotationTheme theme, AnnotationStyle? style)
    {
        var borderColor = AnnotationColorParser.Parse(style?.BorderColor ?? theme.AccentColor, nameof(AnnotationStyle.BorderColor));
        var strokeWidth = style?.StrokeWidth ?? theme.StrokeWidth;
        var textColor = AnnotationColorParser.Parse(style?.TextColor ?? style?.BorderColor ?? theme.AccentColor, nameof(AnnotationStyle.TextColor));
        var fontSize = style?.FontSize ?? theme.ArrowFontSize ?? DefaultArrowFontSize;
        var (fontWeight, numericWeight) = FontWeightParser.Parse(
            style?.FontWeight ?? theme.ArrowFontWeight ?? "normal",
            nameof(AnnotationStyle.FontWeight)
        );

        return new ResolvedArrowStyle(borderColor, strokeWidth, textColor, fontSize, fontWeight, numericWeight);
    }

    public static ResolvedRedactStyle ResolveRedact(AnnotationTheme theme, AnnotationStyle? style)
    {
        var fillColor = AnnotationColorParser.Parse(style?.FillColor ?? theme.RedactColor ?? DefaultRedactColor, nameof(AnnotationStyle.FillColor));
        return new ResolvedRedactStyle(fillColor);
    }

    private static void ValidateRequiredText(string? value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"Theme token '{paramName}' must not be null or whitespace.", paramName);
        }

        if (AnnotationColorParser.ContainsControlOrInvalidXmlChar(value))
        {
            throw new ArgumentException($"Theme token '{paramName}' contains an invalid control character.", paramName);
        }
    }

    private static void ValidateOptionalColor(string? value, string paramName)
    {
        if (value is not null)
        {
            _ = AnnotationColorParser.Parse(value, paramName);
        }
    }

    private static void ValidateOptionalFontWeight(string? value, string paramName)
    {
        if (value is not null)
        {
            _ = FontWeightParser.Parse(value, paramName);
        }
    }

    private static void ValidatePositiveFinite(double value, string paramName, string label)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, $"{label} must be finite and positive.");
        }
    }

    private static void ValidateOptionalPositiveFinite(double? value, string paramName, string label)
    {
        if (value is { } v && (!double.IsFinite(v) || v <= 0))
        {
            throw new ArgumentOutOfRangeException(paramName, v, $"{label} must be finite and positive.");
        }
    }

    private static void ValidateOptionalNonNegativeFinite(double? value, string paramName, string label)
    {
        if (value is { } v && (!double.IsFinite(v) || v < 0))
        {
            throw new ArgumentOutOfRangeException(paramName, v, $"{label} must be finite and non-negative.");
        }
    }
}
