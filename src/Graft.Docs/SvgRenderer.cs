using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Graft.Docs;

/// <summary>
/// Generates standalone SVG 1.1 or 2.0 overlay documents from an <see cref="AnnotatedScreenshot"/>.
/// </summary>
internal static class SvgRenderer
{
    private const string DefaultSpotlightColor = "rgba(15, 23, 42, 0.45)";
    private const string DefaultBadgeTextColor = "#FFFFFF";
    private const string DefaultCalloutBackgroundColor = "#FFFFFF";
    private const string DefaultCalloutTextColor = "#0F172A";
    private const string DefaultRedactColor = "#0F172A";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly XNamespace SvgNs = "http://www.w3.org/2000/svg";
    private static readonly XNamespace XLinkNs = "http://www.w3.org/1999/xlink";
    private static readonly Regex RgbaRegex = new(
        @"^\s*rgba\(\s*([^,]+?)\s*,\s*([^,]+?)\s*,\s*([^,]+?)\s*,\s*([^)]+?)\s*\)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    private static readonly Regex RgbRegex = new(
        @"^\s*rgb\(\s*([^,]+?)\s*,\s*([^,]+?)\s*,\s*([^)]+?)\s*\)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    public static string Render(AnnotatedScreenshot document, bool embedPng, SvgVersion version)
    {
        ArgumentNullException.ThrowIfNull(document);

        var width = document.Screenshot.PixelWidth;
        var height = document.Screenshot.PixelHeight;
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(document), width, "Screenshot pixel width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(document), height, "Screenshot pixel height must be positive.");
        }

        var theme = document.Theme;
        ValidateTheme(theme);

        var cornerRadius = theme.CornerRadius ?? 6.0;
        var strokeWidth = theme.StrokeWidth;
        var spotlightColor = theme.SpotlightColor ?? DefaultSpotlightColor;
        var badgeTextColor = theme.BadgeTextColor ?? DefaultBadgeTextColor;
        var calloutBackgroundColor = theme.CalloutBackgroundColor ?? DefaultCalloutBackgroundColor;
        var calloutTextColor = theme.CalloutTextColor ?? DefaultCalloutTextColor;
        var redactColor = theme.RedactColor ?? DefaultRedactColor;

        var root = new XElement(
            SvgNs + "svg",
            new XAttribute("xmlns", SvgNs.NamespaceName),
            new XAttribute("width", width),
            new XAttribute("height", height),
            new XAttribute("viewBox", string.Create(CultureInfo.InvariantCulture, $"0 0 {width} {height}"))
        );

        if (version == SvgVersion.Svg11)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + "xlink", XLinkNs.NamespaceName));
            root.Add(new XAttribute("version", "1.1"));
        }

        var defs = new XElement(SvgNs + "defs");
        var hasArrow = document.Annotations.Any(a => string.Equals(a.Type, AnnotationSpec.ArrowType, StringComparison.Ordinal));
        if (hasArrow)
        {
            var arrowPath = new XElement(SvgNs + "path", new XAttribute("d", "M0,0 L0,6 L9,3 z"));
            ApplyColor(arrowPath, "fill", "fill-opacity", theme.AccentColor, nameof(AnnotationTheme.AccentColor));

            defs.Add(
                new XElement(
                    SvgNs + "marker",
                    new XAttribute("id", "graft-arrow-head"),
                    new XAttribute("markerWidth", "10"),
                    new XAttribute("markerHeight", "10"),
                    new XAttribute("refX", "8"),
                    new XAttribute("refY", "3"),
                    new XAttribute("orient", "auto"),
                    new XAttribute("markerUnits", "strokeWidth"),
                    arrowPath
                )
            );
        }

        var spotlightTargets = document
            .Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal) && a.Spotlight)
            .Select(document.ResolveBounds)
            .ToList();

        if (spotlightTargets.Count > 0)
        {
            var mask = new XElement(
                SvgNs + "mask",
                new XAttribute("id", "graft-spotlight-mask"),
                new XElement(
                    SvgNs + "rect",
                    new XAttribute("x", 0),
                    new XAttribute("y", 0),
                    new XAttribute("width", width),
                    new XAttribute("height", height),
                    new XAttribute("fill", "#FFFFFF")
                )
            );
            foreach (var rect in spotlightTargets)
            {
                mask.Add(
                    new XElement(
                        SvgNs + "rect",
                        new XAttribute("x", Format(rect.X)),
                        new XAttribute("y", Format(rect.Y)),
                        new XAttribute("width", Format(rect.Width)),
                        new XAttribute("height", Format(rect.Height)),
                        new XAttribute("rx", Format(cornerRadius)),
                        new XAttribute("ry", Format(cornerRadius)),
                        new XAttribute("fill", "#000000")
                    )
                );
            }

            defs.Add(mask);
        }

        if (defs.HasElements)
        {
            root.Add(defs);
        }

        var imageHref = embedPng
            ? $"data:image/png;base64,{Convert.ToBase64String(document.Screenshot.PngBytes)}"
            : NormalizeImageHref(document.ImagePath);

        var imageElement = new XElement(
            SvgNs + "image",
            new XAttribute("x", 0),
            new XAttribute("y", 0),
            new XAttribute("width", width),
            new XAttribute("height", height),
            version == SvgVersion.Svg11 ? new XAttribute(XLinkNs + "href", imageHref) : new XAttribute("href", imageHref)
        );
        root.Add(imageElement);

        if (spotlightTargets.Count > 0)
        {
            var spotlightRect = new XElement(
                SvgNs + "rect",
                new XAttribute("x", 0),
                new XAttribute("y", 0),
                new XAttribute("width", width),
                new XAttribute("height", height),
                new XAttribute("mask", "url(#graft-spotlight-mask)")
            );
            ApplyColor(spotlightRect, "fill", "fill-opacity", spotlightColor, nameof(AnnotationTheme.SpotlightColor));
            root.Add(spotlightRect);
        }

        // Redactions render before overlays so they always occlude the target box.
        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.RedactType, StringComparison.Ordinal)))
        {
            var rect = document.ResolveBounds(annotation);
            var redactRect = new XElement(
                SvgNs + "rect",
                new XAttribute("data-graft-annotation", "redact"),
                new XAttribute("data-graft-target", FormatTargetAttribute(annotation)),
                new XAttribute("data-graft-mode", (annotation.Mode ?? RedactionMode.Solid).ToString()),
                new XAttribute("x", Format(rect.X)),
                new XAttribute("y", Format(rect.Y)),
                new XAttribute("width", Format(rect.Width)),
                new XAttribute("height", Format(rect.Height))
            );
            ApplyColor(redactRect, "fill", "fill-opacity", redactColor, nameof(AnnotationTheme.RedactColor));
            root.Add(redactRect);
        }

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal)))
        {
            var rect = document.ResolveBounds(annotation);
            var placement = annotation.BorderPlacement ?? theme.HighlightBorderPlacement ?? HighlightBorderPlacement.Center;
            var offsetPx = annotation.BorderOffsetPx ?? theme.HighlightBorderOffsetPx ?? 0.0;
            var geometry = HighlightGeometry.Compute(rect, strokeWidth, cornerRadius, placement, offsetPx);
            if (geometry.DrawMode == HighlightDrawMode.Skip)
            {
                continue;
            }

            var highlightRect = new XElement(
                SvgNs + "rect",
                new XAttribute("data-graft-annotation", "highlight"),
                new XAttribute("data-graft-target", FormatTargetAttribute(annotation)),
                new XAttribute("x", Format(geometry.DrawRect.X)),
                new XAttribute("y", Format(geometry.DrawRect.Y)),
                new XAttribute("width", Format(geometry.DrawRect.Width)),
                new XAttribute("height", Format(geometry.DrawRect.Height)),
                new XAttribute("rx", Format(geometry.CornerRadius)),
                new XAttribute("ry", Format(geometry.CornerRadius))
            );
            if (geometry.DrawMode == HighlightDrawMode.Fill)
            {
                ApplyColor(highlightRect, "fill", "fill-opacity", theme.AccentColor, nameof(AnnotationTheme.AccentColor));
                highlightRect.Add(new XAttribute("stroke", "none"));
            }
            else
            {
                highlightRect.Add(new XAttribute("fill", "none"));
                highlightRect.Add(new XAttribute("stroke-width", Format(strokeWidth)));
                ApplyColor(highlightRect, "stroke", "stroke-opacity", theme.AccentColor, nameof(AnnotationTheme.AccentColor));
            }

            root.Add(highlightRect);
        }

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.ArrowType, StringComparison.Ordinal)))
        {
            var (from, to) = document.ResolveArrowBounds(annotation);
            var x1 = from.CenterX;
            var y1 = from.CenterY;
            var x2 = to.CenterX;
            var y2 = to.CenterY;
            var arrowLine = new XElement(
                SvgNs + "line",
                new XAttribute("data-graft-annotation", "arrow"),
                new XAttribute("x1", Format(x1)),
                new XAttribute("y1", Format(y1)),
                new XAttribute("x2", Format(x2)),
                new XAttribute("y2", Format(y2)),
                new XAttribute("stroke-width", Format(strokeWidth)),
                new XAttribute("marker-end", "url(#graft-arrow-head)")
            );
            ApplyColor(arrowLine, "stroke", "stroke-opacity", theme.AccentColor, nameof(AnnotationTheme.AccentColor));
            root.Add(arrowLine);

            if (!string.IsNullOrWhiteSpace(annotation.Label))
            {
                var arrowText = new XElement(
                    SvgNs + "text",
                    new XAttribute("x", Format((x1 + x2) / 2.0)),
                    new XAttribute("y", Format(((y1 + y2) / 2.0) - 6.0)),
                    new XAttribute("text-anchor", "middle"),
                    new XAttribute("font-family", theme.FontFamily),
                    new XAttribute("font-size", "13"),
                    SanitizeXmlText(annotation.Label)
                );
                ApplyColor(arrowText, "fill", "fill-opacity", theme.AccentColor, nameof(AnnotationTheme.AccentColor));
                root.Add(arrowText);
            }
        }

        var obstacles = BuildCalloutObstacles(document);
        var placedBubbles = new List<PixelRect>();

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.CalloutType, StringComparison.Ordinal)))
        {
            var targetRect = document.ResolveBounds(annotation);
            var sanitizedLabel = SanitizeXmlText(annotation.Label ?? string.Empty);
            var layout = CalloutLayoutEngine.PlaceCallout(
                targetRect,
                sanitizedLabel,
                annotation.Placement ?? CalloutPlacement.Auto,
                width,
                height,
                obstacles,
                placedBubbles
            );
            placedBubbles.Add(layout.Bubble);

            var bubbleCenterX = layout.Bubble.CenterX;
            var bubbleCenterY = layout.Bubble.CenterY;

            var leader = new XElement(
                SvgNs + "line",
                new XAttribute("data-graft-annotation", "callout-leader"),
                new XAttribute("x1", Format(layout.AnchorX)),
                new XAttribute("y1", Format(layout.AnchorY)),
                new XAttribute("x2", Format(bubbleCenterX)),
                new XAttribute("y2", Format(bubbleCenterY)),
                new XAttribute("stroke-width", Format(Math.Max(1.5, strokeWidth - 1.0)))
            );
            ApplyColor(leader, "stroke", "stroke-opacity", theme.AccentColor, nameof(AnnotationTheme.AccentColor));
            root.Add(leader);

            var calloutRect = new XElement(
                SvgNs + "rect",
                new XAttribute("data-graft-annotation", "callout"),
                new XAttribute("data-graft-target", FormatTargetAttribute(annotation)),
                new XAttribute("x", Format(layout.Bubble.X)),
                new XAttribute("y", Format(layout.Bubble.Y)),
                new XAttribute("width", Format(layout.Bubble.Width)),
                new XAttribute("height", Format(layout.Bubble.Height)),
                new XAttribute("rx", Format(cornerRadius)),
                new XAttribute("ry", Format(cornerRadius)),
                new XAttribute("stroke-width", Format(Math.Max(1.5, strokeWidth - 1.0)))
            );
            ApplyColor(calloutRect, "fill", "fill-opacity", calloutBackgroundColor, nameof(AnnotationTheme.CalloutBackgroundColor));
            ApplyColor(calloutRect, "stroke", "stroke-opacity", theme.AccentColor, nameof(AnnotationTheme.AccentColor));
            root.Add(calloutRect);

            var calloutText = new XElement(
                SvgNs + "text",
                new XAttribute("x", Format(bubbleCenterX)),
                new XAttribute("y", Format(bubbleCenterY + 5.0)),
                new XAttribute("text-anchor", "middle"),
                new XAttribute("font-family", theme.FontFamily),
                new XAttribute("font-size", "14"),
                sanitizedLabel
            );
            ApplyColor(calloutText, "fill", "fill-opacity", calloutTextColor, nameof(AnnotationTheme.CalloutTextColor));
            root.Add(calloutText);
        }

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.BadgeType, StringComparison.Ordinal)))
        {
            var rect = document.ResolveBounds(annotation);
            var radius = theme.BadgeRadius;
            var cx = Math.Clamp(rect.X, radius + 2, Math.Max(radius + 2, width - radius - 2));
            var cy = Math.Clamp(rect.Y, radius + 2, Math.Max(radius + 2, height - radius - 2));
            var circle = new XElement(
                SvgNs + "circle",
                new XAttribute("cx", Format(cx)),
                new XAttribute("cy", Format(cy)),
                new XAttribute("r", Format(radius)),
                new XAttribute("stroke-width", "2")
            );
            ApplyColor(circle, "fill", "fill-opacity", theme.AccentColor, nameof(AnnotationTheme.AccentColor));
            ApplyColor(circle, "stroke", "stroke-opacity", badgeTextColor, nameof(AnnotationTheme.BadgeTextColor));

            var badgeText = new XElement(
                SvgNs + "text",
                new XAttribute("x", Format(cx)),
                new XAttribute("y", Format(cy + 5.0)),
                new XAttribute("text-anchor", "middle"),
                new XAttribute("font-family", theme.FontFamily),
                new XAttribute("font-size", Format(Math.Max(11.0, radius * 1.05))),
                new XAttribute("font-weight", "bold"),
                (annotation.Step ?? 1).ToString(CultureInfo.InvariantCulture)
            );
            ApplyColor(badgeText, "fill", "fill-opacity", badgeTextColor, nameof(AnnotationTheme.BadgeTextColor));

            root.Add(
                new XElement(
                    SvgNs + "g",
                    new XAttribute("data-graft-annotation", "badge"),
                    new XAttribute("data-graft-target", FormatTargetAttribute(annotation)),
                    circle,
                    badgeText
                )
            );
        }

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        return SerializeUtf8(doc);
    }

    internal static void ValidateTheme(AnnotationTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        ValidateRequiredThemeText(theme.AccentColor, nameof(AnnotationTheme.AccentColor));
        ValidateRequiredThemeText(theme.FontFamily, nameof(AnnotationTheme.FontFamily));

        if (!double.IsFinite(theme.StrokeWidth) || theme.StrokeWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AnnotationTheme.StrokeWidth),
                theme.StrokeWidth,
                "Theme stroke width must be finite and positive."
            );
        }

        if (!double.IsFinite(theme.BadgeRadius) || theme.BadgeRadius <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AnnotationTheme.BadgeRadius),
                theme.BadgeRadius,
                "Theme badge radius must be finite and positive."
            );
        }

        if (theme.CornerRadius is { } cornerRadius && (!double.IsFinite(cornerRadius) || cornerRadius < 0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(AnnotationTheme.CornerRadius),
                cornerRadius,
                "Theme corner radius must be finite and non-negative."
            );
        }

        if (theme.HighlightBorderPlacement is { } borderPlacement)
        {
            HighlightGeometry.ValidateBorderPlacement(borderPlacement, nameof(AnnotationTheme.HighlightBorderPlacement));
        }

        if (theme.HighlightBorderOffsetPx is { } borderOffsetPx)
        {
            HighlightGeometry.ValidateBorderOffsetPx(borderOffsetPx, nameof(AnnotationTheme.HighlightBorderOffsetPx));
        }

        _ = SplitColorAndOpacity(theme.AccentColor, nameof(AnnotationTheme.AccentColor));
        ValidateOptionalThemeColor(theme.SpotlightColor, nameof(AnnotationTheme.SpotlightColor));
        ValidateOptionalThemeColor(theme.BadgeTextColor, nameof(AnnotationTheme.BadgeTextColor));
        ValidateOptionalThemeColor(theme.CalloutBackgroundColor, nameof(AnnotationTheme.CalloutBackgroundColor));
        ValidateOptionalThemeColor(theme.CalloutTextColor, nameof(AnnotationTheme.CalloutTextColor));
        ValidateOptionalThemeColor(theme.RedactColor, nameof(AnnotationTheme.RedactColor));
    }

    internal static List<PixelRect> BuildCalloutObstacles(AnnotatedScreenshot document)
    {
        var obstacles = document.Bounds.Select(b => new PixelRect(b.X, b.Y, b.Width, b.Height)).ToList();
        var seen = new HashSet<PixelRect>(obstacles);
        foreach (var annotation in document.Annotations)
        {
            if (annotation.Rect is { } rect)
            {
                var pixelRect = new PixelRect(rect.X, rect.Y, rect.Width, rect.Height);
                if (seen.Add(pixelRect))
                {
                    obstacles.Add(pixelRect);
                }
            }

            if (annotation.FromRect is { } fromRect)
            {
                var pixelRect = new PixelRect(fromRect.X, fromRect.Y, fromRect.Width, fromRect.Height);
                if (seen.Add(pixelRect))
                {
                    obstacles.Add(pixelRect);
                }
            }

            if (annotation.ToRect is { } toRect)
            {
                var pixelRect = new PixelRect(toRect.X, toRect.Y, toRect.Width, toRect.Height);
                if (seen.Add(pixelRect))
                {
                    obstacles.Add(pixelRect);
                }
            }
        }

        return obstacles;
    }

    internal static bool TryParseColorBytes(string value, string paramName, out byte r, out byte g, out byte b, out byte a)
    {
        r = 0;
        g = 0;
        b = 0;
        a = 255;

        var trimmed = value.Trim();
        if (trimmed.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase))
        {
            var match = RgbaRegex.Match(trimmed);
            if (!match.Success)
            {
                throw new ArgumentException($"Theme color '{value}' is not a valid rgba() value.", paramName);
            }

            r = ParseRgbChannelByte(match.Groups[1].Value, paramName, value);
            g = ParseRgbChannelByte(match.Groups[2].Value, paramName, value);
            b = ParseRgbChannelByte(match.Groups[3].Value, paramName, value);
            var alpha = ParseAlpha(match.Groups[4].Value, paramName, value);
            a = (byte)Math.Clamp(Math.Round(alpha * 255.0), 0, 255);
            return true;
        }

        if (trimmed.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase))
        {
            var match = RgbRegex.Match(trimmed);
            if (!match.Success)
            {
                throw new ArgumentException($"Theme color '{value}' is not a valid rgb() value.", paramName);
            }

            r = ParseRgbChannelByte(match.Groups[1].Value, paramName, value);
            g = ParseRgbChannelByte(match.Groups[2].Value, paramName, value);
            b = ParseRgbChannelByte(match.Groups[3].Value, paramName, value);
            a = 255;
            return true;
        }

        if (trimmed.StartsWith('#'))
        {
            var hex = trimmed.AsSpan(1);
            if (hex.Length == 3 && IsHex(hex))
            {
                r = (byte)(Uri.FromHex(hex[0]) * 17);
                g = (byte)(Uri.FromHex(hex[1]) * 17);
                b = (byte)(Uri.FromHex(hex[2]) * 17);
                a = 255;
                return true;
            }

            if (hex.Length == 4 && IsHex(hex))
            {
                r = (byte)(Uri.FromHex(hex[0]) * 17);
                g = (byte)(Uri.FromHex(hex[1]) * 17);
                b = (byte)(Uri.FromHex(hex[2]) * 17);
                a = (byte)(Uri.FromHex(hex[3]) * 17);
                return true;
            }

            if (hex.Length == 6 && IsHex(hex))
            {
                r = byte.Parse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                g = byte.Parse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                b = byte.Parse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                a = 255;
                return true;
            }

            if (hex.Length == 8 && IsHex(hex))
            {
                r = byte.Parse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                g = byte.Parse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                b = byte.Parse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                a = byte.Parse(hex[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                return true;
            }
        }

        return false;
    }

    private static string FormatTargetAttribute(AnnotationSpec annotation)
    {
        if (annotation.TargetId is not null)
        {
            return SanitizeXmlText(annotation.TargetId);
        }

        if (annotation.TargetIds is { Count: > 0 } targetIds)
        {
            return SanitizeXmlText(string.Join(",", targetIds));
        }

        if (annotation.Rect is { } rect)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{rect.X},{rect.Y},{rect.Width},{rect.Height}");
        }

        throw new ArgumentException("Annotation target must specify targetId, targetIds, or rect.", nameof(annotation));
    }

    private static string SerializeUtf8(XDocument doc)
    {
        using var stream = new MemoryStream();
        using (
            var writer = XmlWriter.Create(
                stream,
                new XmlWriterSettings
                {
                    Encoding = Utf8NoBom,
                    Indent = true,
                    OmitXmlDeclaration = false,
                }
            )
        )
        {
            doc.Save(writer);
        }

        return Utf8NoBom.GetString(stream.ToArray());
    }

    private static void ValidateRequiredThemeText(string? value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"Theme token '{paramName}' must not be null or whitespace.", paramName);
        }

        if (ContainsControlOrInvalidXmlChar(value))
        {
            throw new ArgumentException($"Theme token '{paramName}' contains an invalid control character.", paramName);
        }
    }

    private static void ValidateOptionalThemeColor(string? value, string paramName)
    {
        if (value is null)
        {
            return;
        }

        ValidateRequiredThemeText(value, paramName);
        _ = SplitColorAndOpacity(value, paramName);
    }

    private static void ApplyColor(XElement element, string colorAttribute, string opacityAttribute, string value, string paramName)
    {
        var (color, opacity) = SplitColorAndOpacity(value, paramName);
        element.SetAttributeValue(colorAttribute, color);
        if (opacity is { } alpha && alpha < 1.0)
        {
            element.SetAttributeValue(opacityAttribute, alpha.ToString("0.###", CultureInfo.InvariantCulture));
        }
    }

    private static (string Color, double? Opacity) SplitColorAndOpacity(string value, string paramName)
    {
        var trimmed = value.Trim();

        if (trimmed.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase))
        {
            var match = RgbaRegex.Match(trimmed);
            if (!match.Success)
            {
                throw new ArgumentException($"Theme color '{value}' is not a valid rgba() value.", paramName);
            }

            var r = ParseRgbChannel(match.Groups[1].Value, paramName, value);
            var g = ParseRgbChannel(match.Groups[2].Value, paramName, value);
            var b = ParseRgbChannel(match.Groups[3].Value, paramName, value);
            var alpha = ParseAlpha(match.Groups[4].Value, paramName, value);
            return ($"rgb({r}, {g}, {b})", alpha < 1.0 ? alpha : null);
        }

        if (trimmed.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase))
        {
            var match = RgbRegex.Match(trimmed);
            if (!match.Success)
            {
                throw new ArgumentException($"Theme color '{value}' is not a valid rgb() value.", paramName);
            }

            var r = ParseRgbChannel(match.Groups[1].Value, paramName, value);
            var g = ParseRgbChannel(match.Groups[2].Value, paramName, value);
            var b = ParseRgbChannel(match.Groups[3].Value, paramName, value);
            return ($"rgb({r}, {g}, {b})", null);
        }

        if (trimmed.StartsWith('#'))
        {
            var hex = trimmed.AsSpan(1);
            if (hex.Length == 8 && IsHex(hex))
            {
                var alpha = byte.Parse(hex[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
                return ($"#{hex[..6]}", alpha < 1.0 ? alpha : null);
            }

            if (hex.Length == 4 && IsHex(hex))
            {
                var expanded = $"#{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}";
                var alphaHex = $"{hex[3]}{hex[3]}";
                var alpha = byte.Parse(alphaHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
                return (expanded, alpha < 1.0 ? alpha : null);
            }
        }

        return (trimmed, null);
    }

    private static byte ParseRgbChannelByte(string token, string paramName, string originalColor)
    {
        var (value, isPercent) = ParseRgbChannelValue(token, paramName, originalColor);
        var scaled = isPercent ? value * 255.0 / 100.0 : value;
        return (byte)Math.Clamp(Math.Round(scaled), 0, 255);
    }

    private static string ParseRgbChannel(string token, string paramName, string originalColor)
    {
        var (value, isPercent) = ParseRgbChannelValue(token, paramName, originalColor);
        var formatted = value.ToString("0.###", CultureInfo.InvariantCulture);
        return isPercent ? $"{formatted}%" : formatted;
    }

    private static (double Value, bool IsPercent) ParseRgbChannelValue(string token, string paramName, string originalColor)
    {
        var trimmed = token.Trim();
        if (trimmed.EndsWith('%'))
        {
            var numberSpan = trimmed.AsSpan(0, trimmed.Length - 1);
            if (
                !double.TryParse(numberSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct)
                || !double.IsFinite(pct)
                || pct < 0
                || pct > 100
            )
            {
                throw new ArgumentException($"Theme color '{originalColor}' has an invalid channel value '{trimmed}'.", paramName);
            }

            return (pct, true);
        }

        if (
            !double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var channel)
            || !double.IsFinite(channel)
            || channel < 0
            || channel > 255
        )
        {
            throw new ArgumentException($"Theme color '{originalColor}' has an invalid channel value '{trimmed}'.", paramName);
        }

        return (channel, false);
    }

    private static double ParseAlpha(string token, string paramName, string originalColor)
    {
        var trimmed = token.Trim();
        if (
            !double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var alpha)
            || !double.IsFinite(alpha)
            || alpha < 0
            || alpha > 1
        )
        {
            throw new ArgumentException($"Theme color '{originalColor}' has an invalid alpha value '{trimmed}'.", paramName);
        }

        return alpha;
    }

    private static bool IsHex(ReadOnlySpan<char> span)
    {
        foreach (var ch in span)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static string NormalizeImageHref(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            throw new ArgumentException("Image path must not be null or whitespace.", nameof(imagePath));
        }

        if (ContainsControlOrInvalidXmlChar(imagePath))
        {
            throw new ArgumentException("Image path contains an invalid control character.", nameof(imagePath));
        }

        var trimmed = imagePath.Trim();
        var normalized = trimmed.Replace('\\', '/');
        if (normalized.StartsWith("//", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Protocol-relative image path is not allowed: '{trimmed}'.", nameof(imagePath));
        }

        // Per RFC 3986 section 3.1, ':' denotes a scheme only before the first '/', '?', or '#'.
        var firstSeparator = normalized.IndexOfAny(['/', '?', '#']);
        var colonIndex = normalized.IndexOf(':');
        if (colonIndex > 0 && (firstSeparator < 0 || colonIndex < firstSeparator))
        {
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                return uri.AbsoluteUri;
            }

            throw new ArgumentException($"Image path uses an unsupported or unsafe URI scheme: '{trimmed}'.", nameof(imagePath));
        }

        var segments = normalized.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            segments[i] = Uri.EscapeDataString(segments[i]);
        }

        return string.Join('/', segments);
    }

    private static bool ContainsControlOrInvalidXmlChar(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (char.IsSurrogatePair(value, i))
            {
                i++;
                continue;
            }

            if (ch < 0x20 || ch == 0x7F || !XmlConvert.IsXmlChar(ch))
            {
                return true;
            }
        }

        return false;
    }

    private static string SanitizeXmlText(string value)
    {
        if (value.Length == 0)
        {
            return value;
        }

        StringBuilder? builder = null;
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsSurrogatePair(value, i))
            {
                if (builder is not null)
                {
                    builder.Append(value[i]);
                    builder.Append(value[i + 1]);
                }

                i++;
                continue;
            }

            var ch = value[i];
            if (XmlConvert.IsXmlChar(ch))
            {
                builder?.Append(ch);
            }
            else
            {
                builder ??= new StringBuilder(value, 0, i, value.Length);
            }
        }

        return builder is null ? value : builder.ToString();
    }

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
