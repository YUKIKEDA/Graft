using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Graft.Docs;

/// <summary>
/// Generates standalone SVG 1.1 or 2.0 overlay documents from an <see cref="AnnotatedScreenshot"/>.
/// </summary>
internal static class SvgRenderer
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly XNamespace SvgNs = "http://www.w3.org/2000/svg";
    private static readonly XNamespace XLinkNs = "http://www.w3.org/1999/xlink";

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
        AnnotationStyleResolver.ValidateDocumentAnnotations(document);

        var accentColor = AnnotationColorParser.Parse(theme.AccentColor, nameof(AnnotationTheme.AccentColor));
        var spotlightColor = AnnotationColorParser.Parse(
            theme.SpotlightColor ?? AnnotationStyleResolver.DefaultSpotlightColor,
            nameof(AnnotationTheme.SpotlightColor)
        );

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
        var arrows = document
            .Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.ArrowType, StringComparison.Ordinal))
            .Select(a => (Annotation: a, Style: AnnotationStyleResolver.ResolveArrow(theme, a.Style)))
            .ToList();

        var markerIdsByColorKey = new Dictionary<(string Color, double? Opacity), string>();
        var customMarkerIndex = 1;
        foreach (var (_, arrowStyle) in arrows)
        {
            var key = (arrowStyle.BorderColor.SvgColor, arrowStyle.BorderColor.SvgOpacity);
            if (markerIdsByColorKey.ContainsKey(key))
            {
                continue;
            }

            var isDefaultAccent = key.SvgColor == accentColor.SvgColor && key.SvgOpacity == accentColor.SvgOpacity;
            var markerId = isDefaultAccent ? "graft-arrow-head" : $"graft-arrow-head-{customMarkerIndex++}";
            markerIdsByColorKey[key] = markerId;

            var arrowPath = new XElement(SvgNs + "path", new XAttribute("d", "M0,0 L0,6 L9,3 z"));
            ApplyParsedColor(arrowPath, "fill", "fill-opacity", arrowStyle.BorderColor);

            defs.Add(
                new XElement(
                    SvgNs + "marker",
                    new XAttribute("id", markerId),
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
            .Select(a => (Bounds: document.ResolveBounds(a), Style: AnnotationStyleResolver.ResolveHighlight(theme, a.Style)))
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
            foreach (var (rect, hlStyle) in spotlightTargets)
            {
                mask.Add(
                    new XElement(
                        SvgNs + "rect",
                        new XAttribute("x", Format(rect.X)),
                        new XAttribute("y", Format(rect.Y)),
                        new XAttribute("width", Format(rect.Width)),
                        new XAttribute("height", Format(rect.Height)),
                        new XAttribute("rx", Format(hlStyle.CornerRadius)),
                        new XAttribute("ry", Format(hlStyle.CornerRadius)),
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
            ApplyParsedColor(spotlightRect, "fill", "fill-opacity", spotlightColor);
            root.Add(spotlightRect);
        }

        // Redactions render before overlays so they always occlude the target box.
        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.RedactType, StringComparison.Ordinal)))
        {
            var rect = document.ResolveBounds(annotation);
            var redactStyle = AnnotationStyleResolver.ResolveRedact(theme, annotation.Style);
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
            ApplyParsedColor(redactRect, "fill", "fill-opacity", redactStyle.FillColor);
            root.Add(redactRect);
        }

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal)))
        {
            var rect = document.ResolveBounds(annotation);
            var hlStyle = AnnotationStyleResolver.ResolveHighlight(theme, annotation.Style);
            var placement = annotation.BorderPlacement ?? theme.HighlightBorderPlacement ?? HighlightBorderPlacement.Center;
            var offsetPx = annotation.BorderOffsetPx ?? theme.HighlightBorderOffsetPx ?? 0.0;
            var geometry = HighlightGeometry.Compute(rect, hlStyle.StrokeWidth, hlStyle.CornerRadius, placement, offsetPx);
            if (geometry.DrawMode == HighlightDrawMode.Skip)
            {
                continue;
            }

            var targetAttr = FormatTargetAttribute(annotation);
            var separateFill =
                !hlStyle.FillColor.IsNone
                && (geometry.DrawMode == HighlightDrawMode.Fill || placement != HighlightBorderPlacement.Center || offsetPx > 0.0);

            if (separateFill)
            {
                var fillRect = new XElement(
                    SvgNs + "rect",
                    new XAttribute("data-graft-annotation", "highlight-fill"),
                    new XAttribute("data-graft-target", targetAttr),
                    new XAttribute("x", Format(rect.X)),
                    new XAttribute("y", Format(rect.Y)),
                    new XAttribute("width", Format(rect.Width)),
                    new XAttribute("height", Format(rect.Height)),
                    new XAttribute("rx", Format(hlStyle.CornerRadius)),
                    new XAttribute("ry", Format(hlStyle.CornerRadius)),
                    new XAttribute("stroke", "none")
                );
                ApplyParsedColor(fillRect, "fill", "fill-opacity", hlStyle.FillColor);
                root.Add(fillRect);
            }

            var highlightRect = new XElement(
                SvgNs + "rect",
                new XAttribute("data-graft-annotation", "highlight"),
                new XAttribute("data-graft-target", targetAttr),
                new XAttribute("x", Format(geometry.DrawRect.X)),
                new XAttribute("y", Format(geometry.DrawRect.Y)),
                new XAttribute("width", Format(geometry.DrawRect.Width)),
                new XAttribute("height", Format(geometry.DrawRect.Height)),
                new XAttribute("rx", Format(geometry.CornerRadius)),
                new XAttribute("ry", Format(geometry.CornerRadius))
            );
            if (geometry.DrawMode == HighlightDrawMode.Fill)
            {
                ApplyParsedColor(highlightRect, "fill", "fill-opacity", hlStyle.BorderColor);
                highlightRect.Add(new XAttribute("stroke", "none"));
            }
            else
            {
                if (separateFill)
                {
                    highlightRect.Add(new XAttribute("fill", "none"));
                }
                else
                {
                    ApplyParsedColor(highlightRect, "fill", "fill-opacity", hlStyle.FillColor);
                }

                highlightRect.Add(new XAttribute("stroke-width", Format(hlStyle.StrokeWidth)));
                ApplyParsedColor(highlightRect, "stroke", "stroke-opacity", hlStyle.BorderColor);
            }

            root.Add(highlightRect);
        }

        foreach (var (annotation, arrowStyle) in arrows)
        {
            var (from, to) = document.ResolveArrowBounds(annotation);
            var x1 = from.CenterX;
            var y1 = from.CenterY;
            var x2 = to.CenterX;
            var y2 = to.CenterY;
            var markerId = markerIdsByColorKey[(arrowStyle.BorderColor.SvgColor, arrowStyle.BorderColor.SvgOpacity)];
            var arrowLine = new XElement(
                SvgNs + "line",
                new XAttribute("data-graft-annotation", "arrow"),
                new XAttribute("x1", Format(x1)),
                new XAttribute("y1", Format(y1)),
                new XAttribute("x2", Format(x2)),
                new XAttribute("y2", Format(y2)),
                new XAttribute("stroke-width", Format(arrowStyle.StrokeWidth)),
                new XAttribute("marker-end", $"url(#{markerId})")
            );
            ApplyParsedColor(arrowLine, "stroke", "stroke-opacity", arrowStyle.BorderColor);
            root.Add(arrowLine);

            if (!string.IsNullOrWhiteSpace(annotation.Label))
            {
                var arrowText = new XElement(
                    SvgNs + "text",
                    new XAttribute("x", Format((x1 + x2) / 2.0)),
                    new XAttribute("y", Format(((y1 + y2) / 2.0) - 6.0)),
                    new XAttribute("text-anchor", "middle"),
                    new XAttribute("font-family", theme.FontFamily),
                    new XAttribute("font-size", Format(arrowStyle.FontSize)),
                    new XAttribute("font-weight", arrowStyle.FontWeight),
                    SanitizeXmlText(annotation.Label)
                );
                ApplyParsedColor(arrowText, "fill", "fill-opacity", arrowStyle.TextColor);
                root.Add(arrowText);
            }
        }

        var obstacles = BuildCalloutObstacles(document);
        var placedBubbles = new List<PixelRect>();

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.CalloutType, StringComparison.Ordinal)))
        {
            var targetRect = document.ResolveBounds(annotation);
            var sanitizedLabel = SanitizeXmlText(annotation.Label ?? string.Empty);
            var calloutStyle = AnnotationStyleResolver.ResolveCallout(theme, annotation);
            var layout = CalloutLayoutEngine.PlaceCallout(
                targetRect,
                sanitizedLabel,
                annotation.Placement ?? CalloutPlacement.Auto,
                width,
                height,
                obstacles,
                placedBubbles,
                calloutStyle.FontSize,
                calloutStyle.Padding,
                calloutStyle.NumericFontWeight,
                calloutStyle.CalloutStyle
            );
            placedBubbles.Add(layout.Bubble);

            var styleName = calloutStyle.CalloutStyle.ToString().ToLowerInvariant();
            if (calloutStyle.CalloutStyle == CalloutStyle.Leader)
            {
                var leader = new XElement(
                    SvgNs + "line",
                    new XAttribute("data-graft-annotation", "callout-leader"),
                    new XAttribute("x1", Format(layout.AnchorX)),
                    new XAttribute("y1", Format(layout.AnchorY)),
                    new XAttribute("x2", Format(layout.Bubble.CenterX)),
                    new XAttribute("y2", Format(layout.Bubble.CenterY)),
                    new XAttribute("stroke-width", Format(calloutStyle.StrokeWidth))
                );
                ApplyParsedColor(leader, "stroke", "stroke-opacity", calloutStyle.BorderColor);
                root.Add(leader);
            }

            if (calloutStyle.CalloutStyle is CalloutStyle.Speech or CalloutStyle.Tag)
            {
                var contour = CalloutPathGeometry.BuildContour(layout, calloutStyle.CalloutStyle, calloutStyle.CornerRadius);
                var calloutPath = new XElement(
                    SvgNs + "path",
                    new XAttribute("data-graft-annotation", "callout"),
                    new XAttribute("data-graft-target", FormatTargetAttribute(annotation)),
                    new XAttribute("data-graft-callout-style", styleName),
                    new XAttribute("d", CalloutPathGeometry.ToSvgPathData(contour)),
                    new XAttribute("stroke-width", Format(calloutStyle.StrokeWidth)),
                    new XAttribute("stroke-linejoin", "round")
                );
                ApplyParsedColor(calloutPath, "fill", "fill-opacity", calloutStyle.FillColor);
                ApplyParsedColor(calloutPath, "stroke", "stroke-opacity", calloutStyle.BorderColor);
                root.Add(calloutPath);
            }
            else
            {
                var calloutRect = new XElement(
                    SvgNs + "rect",
                    new XAttribute("data-graft-annotation", "callout"),
                    new XAttribute("data-graft-target", FormatTargetAttribute(annotation)),
                    new XAttribute("data-graft-callout-style", styleName),
                    new XAttribute("x", Format(layout.Bubble.X)),
                    new XAttribute("y", Format(layout.Bubble.Y)),
                    new XAttribute("width", Format(layout.Bubble.Width)),
                    new XAttribute("height", Format(layout.Bubble.Height)),
                    new XAttribute("rx", Format(calloutStyle.CornerRadius)),
                    new XAttribute("ry", Format(calloutStyle.CornerRadius)),
                    new XAttribute("stroke-width", Format(calloutStyle.StrokeWidth))
                );
                ApplyParsedColor(calloutRect, "fill", "fill-opacity", calloutStyle.FillColor);
                ApplyParsedColor(calloutRect, "stroke", "stroke-opacity", calloutStyle.BorderColor);
                root.Add(calloutRect);
            }

            var textCenterX = Math.Clamp(
                layout.Bubble.CenterX + ((calloutStyle.Padding.Left - calloutStyle.Padding.Right) / 2.0),
                layout.Bubble.X,
                layout.Bubble.Right
            );
            var contentCenterY = Math.Clamp(
                layout.Bubble.CenterY + ((calloutStyle.Padding.Top - calloutStyle.Padding.Bottom) / 2.0),
                layout.Bubble.Y,
                layout.Bubble.Bottom
            );
            var baselineY = contentCenterY + (calloutStyle.FontSize * 0.35);

            var calloutText = new XElement(
                SvgNs + "text",
                new XAttribute("x", Format(textCenterX)),
                new XAttribute("y", Format(baselineY)),
                new XAttribute("text-anchor", "middle"),
                new XAttribute("font-family", theme.FontFamily),
                new XAttribute("font-size", Format(calloutStyle.FontSize)),
                new XAttribute("font-weight", calloutStyle.FontWeight),
                sanitizedLabel
            );
            ApplyParsedColor(calloutText, "fill", "fill-opacity", calloutStyle.TextColor);
            root.Add(calloutText);
        }

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.BadgeType, StringComparison.Ordinal)))
        {
            var rect = document.ResolveBounds(annotation);
            var badgeTextValue = AnnotationStyleResolver.ResolveBadgeText(annotation);
            var badgeStyle = AnnotationStyleResolver.ResolveBadge(theme, annotation.Style);
            var badgeLayout = BadgeGeometry.Compute(
                rect,
                badgeTextValue,
                theme.BadgeRadius,
                badgeStyle.FontSize,
                badgeStyle.NumericFontWeight,
                badgeStyle.Padding,
                width,
                height
            );

            XElement shape;
            if (badgeLayout.IsPill)
            {
                shape = new XElement(
                    SvgNs + "rect",
                    new XAttribute("x", Format(badgeLayout.X)),
                    new XAttribute("y", Format(badgeLayout.Y)),
                    new XAttribute("width", Format(badgeLayout.Width)),
                    new XAttribute("height", Format(badgeLayout.Height)),
                    new XAttribute("rx", Format(badgeLayout.Radius)),
                    new XAttribute("ry", Format(badgeLayout.Radius)),
                    new XAttribute("stroke-width", Format(badgeStyle.StrokeWidth))
                );
            }
            else
            {
                shape = new XElement(
                    SvgNs + "circle",
                    new XAttribute("cx", Format(badgeLayout.CenterX)),
                    new XAttribute("cy", Format(badgeLayout.CenterY)),
                    new XAttribute("r", Format(badgeLayout.Radius)),
                    new XAttribute("stroke-width", Format(badgeStyle.StrokeWidth))
                );
            }

            ApplyParsedColor(shape, "fill", "fill-opacity", badgeStyle.FillColor);
            ApplyParsedColor(shape, "stroke", "stroke-opacity", badgeStyle.BorderColor);

            var badgeText = new XElement(
                SvgNs + "text",
                new XAttribute("x", Format(badgeLayout.TextCenterX)),
                new XAttribute("y", Format(badgeLayout.CenterY + (badgeStyle.FontSize * 0.35))),
                new XAttribute("text-anchor", "middle"),
                new XAttribute("font-family", theme.FontFamily),
                new XAttribute("font-size", Format(badgeStyle.FontSize)),
                new XAttribute("font-weight", badgeStyle.FontWeight),
                SanitizeXmlText(badgeTextValue)
            );
            ApplyParsedColor(badgeText, "fill", "fill-opacity", badgeStyle.TextColor);

            root.Add(
                new XElement(
                    SvgNs + "g",
                    new XAttribute("data-graft-annotation", "badge"),
                    new XAttribute("data-graft-target", FormatTargetAttribute(annotation)),
                    shape,
                    badgeText
                )
            );
        }

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        return SerializeUtf8(doc);
    }

    internal static void ValidateTheme(AnnotationTheme theme) => AnnotationStyleResolver.ValidateTheme(theme);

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

    private static void ApplyParsedColor(XElement element, string colorAttribute, string opacityAttribute, ParsedAnnotationColor color)
    {
        element.SetAttributeValue(colorAttribute, color.SvgColor);
        if (color.SvgOpacity is { } alpha && alpha < 1.0)
        {
            element.SetAttributeValue(opacityAttribute, alpha.ToString("0.###", CultureInfo.InvariantCulture));
        }
    }

    private static string NormalizeImageHref(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            throw new ArgumentException("Image path must not be null or whitespace.", nameof(imagePath));
        }

        if (AnnotationColorParser.ContainsControlOrInvalidXmlChar(imagePath))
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
