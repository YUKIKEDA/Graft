using System.Globalization;
using System.Xml.Linq;

namespace Graft.Docs;

/// <summary>
/// Generates standalone SVG 1.1 or 2.0 overlay documents from an <see cref="AnnotatedScreenshot"/>.
/// </summary>
internal static class SvgRenderer
{
    private static readonly XNamespace SvgNs = "http://www.w3.org/2000/svg";
    private static readonly XNamespace XLinkNs = "http://www.w3.org/1999/xlink";

    public static string Render(AnnotatedScreenshot document, bool embedPng, SvgVersion version)
    {
        var width = document.Screenshot.PixelWidth;
        var height = document.Screenshot.PixelHeight;
        var theme = document.Theme;
        var cornerRadius = theme.CornerRadius ?? 6.0;
        var strokeWidth = theme.StrokeWidth;

        var root = new XElement(
            SvgNs + "svg",
            new XAttribute("xmlns", SvgNs.NamespaceName),
            new XAttribute("width", width),
            new XAttribute("height", height),
            new XAttribute("viewBox", $"0 0 {width} {height}")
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
                    new XElement(SvgNs + "path", new XAttribute("d", "M0,0 L0,6 L9,3 z"), new XAttribute("fill", theme.AccentColor))
                )
            );
        }

        var spotlightTargets = document
            .Annotations.Where(a =>
                string.Equals(a.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal) && a.Spotlight && a.TargetId is not null
            )
            .Select(a => document.GetBounds(a.TargetId!))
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
                        new XAttribute("x", rect.X),
                        new XAttribute("y", rect.Y),
                        new XAttribute("width", rect.Width),
                        new XAttribute("height", rect.Height),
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

        var imageHref = embedPng ? $"data:image/png;base64,{Convert.ToBase64String(document.Screenshot.PngBytes)}" : document.ImagePath;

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
            root.Add(
                new XElement(
                    SvgNs + "rect",
                    new XAttribute("x", 0),
                    new XAttribute("y", 0),
                    new XAttribute("width", width),
                    new XAttribute("height", height),
                    new XAttribute("fill", theme.SpotlightColor ?? "rgba(15, 23, 42, 0.45)"),
                    new XAttribute("mask", "url(#graft-spotlight-mask)")
                )
            );
        }

        // Redactions render before overlays so they always occlude the target box.
        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.RedactType, StringComparison.Ordinal)))
        {
            var rect = document.GetBounds(annotation.TargetId!);
            root.Add(
                new XElement(
                    SvgNs + "rect",
                    new XAttribute("data-graft-annotation", "redact"),
                    new XAttribute("data-graft-target", annotation.TargetId!),
                    new XAttribute("data-graft-mode", (annotation.Mode ?? RedactionMode.Solid).ToString()),
                    new XAttribute("x", rect.X),
                    new XAttribute("y", rect.Y),
                    new XAttribute("width", rect.Width),
                    new XAttribute("height", rect.Height),
                    new XAttribute("fill", theme.RedactColor ?? "#0F172A")
                )
            );
        }

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal)))
        {
            var rect = document.GetBounds(annotation.TargetId!);
            root.Add(
                new XElement(
                    SvgNs + "rect",
                    new XAttribute("data-graft-annotation", "highlight"),
                    new XAttribute("data-graft-target", annotation.TargetId!),
                    new XAttribute("x", rect.X),
                    new XAttribute("y", rect.Y),
                    new XAttribute("width", rect.Width),
                    new XAttribute("height", rect.Height),
                    new XAttribute("rx", Format(cornerRadius)),
                    new XAttribute("ry", Format(cornerRadius)),
                    new XAttribute("fill", "none"),
                    new XAttribute("stroke", theme.AccentColor),
                    new XAttribute("stroke-width", Format(strokeWidth))
                )
            );
        }

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.ArrowType, StringComparison.Ordinal)))
        {
            var from = document.GetBounds(annotation.FromTargetId!);
            var to = document.GetBounds(annotation.ToTargetId!);
            var x1 = from.X + (from.Width / 2.0);
            var y1 = from.Y + (from.Height / 2.0);
            var x2 = to.X + (to.Width / 2.0);
            var y2 = to.Y + (to.Height / 2.0);
            root.Add(
                new XElement(
                    SvgNs + "line",
                    new XAttribute("data-graft-annotation", "arrow"),
                    new XAttribute("x1", Format(x1)),
                    new XAttribute("y1", Format(y1)),
                    new XAttribute("x2", Format(x2)),
                    new XAttribute("y2", Format(y2)),
                    new XAttribute("stroke", theme.AccentColor),
                    new XAttribute("stroke-width", Format(strokeWidth)),
                    new XAttribute("marker-end", "url(#graft-arrow-head)")
                )
            );

            if (!string.IsNullOrWhiteSpace(annotation.Label))
            {
                root.Add(
                    new XElement(
                        SvgNs + "text",
                        new XAttribute("x", Format((x1 + x2) / 2.0)),
                        new XAttribute("y", Format(((y1 + y2) / 2.0) - 6.0)),
                        new XAttribute("text-anchor", "middle"),
                        new XAttribute("font-family", theme.FontFamily),
                        new XAttribute("font-size", "13"),
                        new XAttribute("fill", theme.AccentColor),
                        annotation.Label
                    )
                );
            }
        }

        var obstacles = document.Bounds.Select(b => new PixelRect(b.X, b.Y, b.Width, b.Height)).ToList();
        var placedBubbles = new List<PixelRect>();

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.CalloutType, StringComparison.Ordinal)))
        {
            var b = document.GetBounds(annotation.TargetId!);
            var layout = CalloutLayoutEngine.PlaceCallout(
                new PixelRect(b.X, b.Y, b.Width, b.Height),
                annotation.Label ?? string.Empty,
                annotation.Placement ?? CalloutPlacement.Auto,
                width,
                height,
                obstacles,
                placedBubbles
            );
            placedBubbles.Add(layout.Bubble);

            var bubbleCenterX = layout.Bubble.CenterX;
            var bubbleCenterY = layout.Bubble.CenterY;

            root.Add(
                new XElement(
                    SvgNs + "line",
                    new XAttribute("data-graft-annotation", "callout-leader"),
                    new XAttribute("x1", Format(layout.AnchorX)),
                    new XAttribute("y1", Format(layout.AnchorY)),
                    new XAttribute("x2", Format(bubbleCenterX)),
                    new XAttribute("y2", Format(bubbleCenterY)),
                    new XAttribute("stroke", theme.AccentColor),
                    new XAttribute("stroke-width", Format(Math.Max(1.5, strokeWidth - 1.0)))
                )
            );
            root.Add(
                new XElement(
                    SvgNs + "rect",
                    new XAttribute("data-graft-annotation", "callout"),
                    new XAttribute("data-graft-target", annotation.TargetId!),
                    new XAttribute("x", Format(layout.Bubble.X)),
                    new XAttribute("y", Format(layout.Bubble.Y)),
                    new XAttribute("width", Format(layout.Bubble.Width)),
                    new XAttribute("height", Format(layout.Bubble.Height)),
                    new XAttribute("rx", Format(cornerRadius)),
                    new XAttribute("ry", Format(cornerRadius)),
                    new XAttribute("fill", theme.CalloutBackgroundColor ?? "#FFFFFF"),
                    new XAttribute("stroke", theme.AccentColor),
                    new XAttribute("stroke-width", Format(Math.Max(1.5, strokeWidth - 1.0)))
                )
            );
            root.Add(
                new XElement(
                    SvgNs + "text",
                    new XAttribute("x", Format(bubbleCenterX)),
                    new XAttribute("y", Format(bubbleCenterY + 5.0)),
                    new XAttribute("text-anchor", "middle"),
                    new XAttribute("font-family", theme.FontFamily),
                    new XAttribute("font-size", "14"),
                    new XAttribute("fill", theme.CalloutTextColor ?? "#0F172A"),
                    annotation.Label ?? string.Empty
                )
            );
        }

        foreach (var annotation in document.Annotations.Where(a => string.Equals(a.Type, AnnotationSpec.BadgeType, StringComparison.Ordinal)))
        {
            var rect = document.GetBounds(annotation.TargetId!);
            var radius = theme.BadgeRadius;
            var cx = Math.Clamp(rect.X, radius + 2, Math.Max(radius + 2, width - radius - 2));
            var cy = Math.Clamp(rect.Y, radius + 2, Math.Max(radius + 2, height - radius - 2));
            root.Add(
                new XElement(
                    SvgNs + "g",
                    new XAttribute("data-graft-annotation", "badge"),
                    new XAttribute("data-graft-target", annotation.TargetId!),
                    new XElement(
                        SvgNs + "circle",
                        new XAttribute("cx", Format(cx)),
                        new XAttribute("cy", Format(cy)),
                        new XAttribute("r", Format(radius)),
                        new XAttribute("fill", theme.AccentColor),
                        new XAttribute("stroke", theme.BadgeTextColor ?? "#FFFFFF"),
                        new XAttribute("stroke-width", "2")
                    ),
                    new XElement(
                        SvgNs + "text",
                        new XAttribute("x", Format(cx)),
                        new XAttribute("y", Format(cy + 5.0)),
                        new XAttribute("text-anchor", "middle"),
                        new XAttribute("font-family", theme.FontFamily),
                        new XAttribute("font-size", Format(Math.Max(11.0, radius * 1.05))),
                        new XAttribute("font-weight", "bold"),
                        new XAttribute("fill", theme.BadgeTextColor ?? "#FFFFFF"),
                        (annotation.Step ?? 1).ToString(CultureInfo.InvariantCulture)
                    )
                )
            );
        }

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        return doc.ToString();
    }

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
