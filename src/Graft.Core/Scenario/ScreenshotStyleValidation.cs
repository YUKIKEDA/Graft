using Graft.Core.Imaging;
using Graft.Protocol;

namespace Graft.Core.Scenario;

/// <summary>
/// Shared validation helpers for Scenario JSON and MCP screenshot themes, annotation styles, callout styles, and badge labels.
/// </summary>
internal static class ScreenshotStyleValidation
{
    public static readonly HashSet<string> AllowedCalloutStyles = new(StringComparer.Ordinal) { "leader", "speech", "tag", "plain" };

    public static void ValidateTheme(ScreenshotThemeSpec? theme, string context)
    {
        if (theme is null)
        {
            return;
        }

        ValidateOptionalColor(theme.AccentColor, $"{context}.accentColor");
        ValidateOptionalPositiveDouble(theme.StrokeWidth, $"{context}.strokeWidth");
        ValidateOptionalNonEmptyXmlText(theme.FontFamily, $"{context}.fontFamily");
        ValidateOptionalPositiveDouble(theme.BadgeRadius, $"{context}.badgeRadius");
        ValidateOptionalNonNegativeDouble(theme.CornerRadius, $"{context}.cornerRadius");
        ValidateOptionalColor(theme.SpotlightColor, $"{context}.spotlightColor");
        ValidateOptionalColor(theme.BadgeTextColor, $"{context}.badgeTextColor");
        ValidateOptionalColor(theme.CalloutBackgroundColor, $"{context}.calloutBackgroundColor");
        ValidateOptionalColor(theme.CalloutTextColor, $"{context}.calloutTextColor");
        ValidateOptionalColor(theme.RedactColor, $"{context}.redactColor");
        ValidateOptionalColor(theme.HighlightFillColor, $"{context}.highlightFillColor");
        ValidateOptionalCalloutStyle(theme.CalloutStyle, $"{context}.calloutStyle");
        ValidateOptionalColor(theme.CalloutBorderColor, $"{context}.calloutBorderColor");
        ValidateOptionalPositiveDouble(theme.CalloutFontSize, $"{context}.calloutFontSize");
        ValidateOptionalFontWeight(theme.CalloutFontWeight, $"{context}.calloutFontWeight");
        ValidateOptionalPadding(theme.CalloutPadding, $"{context}.calloutPadding");
        ValidateOptionalColor(theme.BadgeFillColor, $"{context}.badgeFillColor");
        ValidateOptionalColor(theme.BadgeBorderColor, $"{context}.badgeBorderColor");
        ValidateOptionalPositiveDouble(theme.BadgeFontSize, $"{context}.badgeFontSize");
        ValidateOptionalFontWeight(theme.BadgeFontWeight, $"{context}.badgeFontWeight");
        ValidateOptionalPositiveDouble(theme.ArrowFontSize, $"{context}.arrowFontSize");
        ValidateOptionalFontWeight(theme.ArrowFontWeight, $"{context}.arrowFontWeight");
    }

    public static void ValidateStyle(ScreenshotAnnotationStyleSpec? style, string context)
    {
        if (style is null)
        {
            return;
        }

        ValidateOptionalColor(style.BorderColor, $"{context}.borderColor");
        ValidateOptionalPositiveDouble(style.StrokeWidth, $"{context}.strokeWidth");
        ValidateOptionalColor(style.FillColor, $"{context}.fillColor");
        ValidateOptionalColor(style.TextColor, $"{context}.textColor");
        ValidateOptionalPositiveDouble(style.FontSize, $"{context}.fontSize");
        ValidateOptionalFontWeight(style.FontWeight, $"{context}.fontWeight");
        ValidateOptionalPadding(style.Padding, $"{context}.padding");
        ValidateOptionalNonNegativeDouble(style.CornerRadius, $"{context}.cornerRadius");
    }

    public static void ValidateOptionalCalloutStyle(string? calloutStyle, string fieldContext)
    {
        if (calloutStyle is null)
        {
            return;
        }

        if (!AllowedCalloutStyles.Contains(calloutStyle))
        {
            throw Invalid($"{fieldContext} must be 'leader', 'speech', 'tag', or 'plain'.");
        }
    }

    public static void ValidateOptionalBorderPlacement(string? borderPlacement, string fieldContext)
    {
        if (borderPlacement is not null && borderPlacement is not ("center" or "inside" or "outside"))
        {
            throw Invalid($"{fieldContext} must be 'center', 'inside', or 'outside'.");
        }
    }

    public static void ValidateOptionalBorderOffsetPx(double? borderOffsetPx, string fieldContext)
    {
        if (borderOffsetPx is { } offset && (!double.IsFinite(offset) || offset < 0.0))
        {
            throw Invalid($"{fieldContext} must be a finite non-negative number.");
        }
    }

    public static void ValidateBadgeStepOrLabel(int? step, string? label, string context)
    {
        var hasStep = step.HasValue;
        var hasLabel = label is not null;

        if (hasStep && hasLabel)
        {
            throw Invalid($"{context} must specify either 'step' or 'label', not both.");
        }

        if (!hasStep && !hasLabel)
        {
            throw Invalid($"{context} requires either 'step' (positive integer) or 'label' (non-empty string).");
        }

        if (hasStep && step!.Value <= 0)
        {
            throw Invalid($"{context}.step must be a positive integer.");
        }

        if (hasLabel)
        {
            if (string.IsNullOrWhiteSpace(label))
            {
                throw Invalid($"{context}.label must be a non-empty string.");
            }

            if (CssColorParser.ContainsControlOrInvalidXmlChar(label))
            {
                throw Invalid($"{context}.label contains an invalid XML control character.");
            }
        }
    }

    public static void ValidateOptionalPadding(ScreenshotPaddingSpec? padding, string fieldContext)
    {
        if (padding is not { } p)
        {
            return;
        }

        ValidatePaddingSide(p.Top, $"{fieldContext}.top");
        ValidatePaddingSide(p.Right, $"{fieldContext}.right");
        ValidatePaddingSide(p.Bottom, $"{fieldContext}.bottom");
        ValidatePaddingSide(p.Left, $"{fieldContext}.left");
    }

    public static string? NormalizeOptionalFontWeight(string? fontWeight, string fieldContext)
    {
        if (fontWeight is null)
        {
            return null;
        }

        if (!FontWeightParser.TryNormalize(fontWeight, out var normalized, out _))
        {
            throw Invalid($"{fieldContext} must be 'normal', 'bold', or an integer between 100 and 900.");
        }

        return normalized;
    }

    private static void ValidateOptionalColor(string? color, string fieldContext)
    {
        if (color is null)
        {
            return;
        }

        if (!CssColorParser.TryParse(color, out _, out var error))
        {
            throw Invalid($"{fieldContext}: {error}");
        }
    }

    private static void ValidateOptionalNonEmptyXmlText(string? text, string fieldContext)
    {
        if (text is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            throw Invalid($"{fieldContext} must be a non-empty string.");
        }

        if (CssColorParser.ContainsControlOrInvalidXmlChar(text))
        {
            throw Invalid($"{fieldContext} contains an invalid XML control character.");
        }
    }

    private static void ValidateOptionalPositiveDouble(double? value, string fieldContext)
    {
        if (value is { } v && (!double.IsFinite(v) || v <= 0))
        {
            throw Invalid($"{fieldContext} must be a finite positive number.");
        }
    }

    private static void ValidateOptionalNonNegativeDouble(double? value, string fieldContext)
    {
        if (value is { } v && (!double.IsFinite(v) || v < 0))
        {
            throw Invalid($"{fieldContext} must be a finite non-negative number.");
        }
    }

    private static void ValidateOptionalFontWeight(string? fontWeight, string fieldContext) =>
        _ = NormalizeOptionalFontWeight(fontWeight, fieldContext);

    private static void ValidatePaddingSide(double value, string fieldContext)
    {
        if (!double.IsFinite(value) || value < 0)
        {
            throw Invalid($"{fieldContext} must be a finite non-negative number.");
        }
    }

    private static GraftException Invalid(string message) => new(GraftErrorCodes.ActionFailed, message);
}
