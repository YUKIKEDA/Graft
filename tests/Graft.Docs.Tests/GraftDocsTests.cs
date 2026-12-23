using System.Xml.Linq;
using Graft.Core;
using Graft.Protocol.Messages;

namespace Graft.Docs.Tests;

public sealed class GraftDocsTests
{
    private static readonly byte[] MinimalPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];

    /// <summary>
    /// Fluent builder generates valid SVG 1.1 and SVG 2.0 overlays with spotlight masks, badges, arrows, callouts, and redaction boxes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A Screenshot with atomic pixel-space bounds for save and token elements
    /// - Custom AnnotationTheme tokens
    ///
    /// Steps:
    /// - Build an AnnotatedScreenshot using fluent extension methods
    /// - Render both linked SVG 1.1 and embedded SVG 2.0 strings
    /// - Parse both outputs with XDocument.Parse
    ///
    /// Expected:
    /// - Both SVG outputs parse cleanly as XML with expected namespaces, theme accent color, escaped CJK/special label text, and redaction rect
    /// </remarks>
    [Fact]
    public void FluentBuilder_ProducesValidSvg11AndSvg20Overlays()
    {
        var shot = CreateSampleScreenshot();
        var theme = new AnnotationTheme
        {
            AccentColor = "#E11D48",
            StrokeWidth = 4,
            FontFamily = "Noto Sans JP",
            BadgeRadius = 16,
        };

        // Deliberate non-ASCII Japanese label to confirm XML encoding preserves Unicode text.
        const string calloutText = "保存ボタン <Save & Close>";

        var annotated = shot.Annotate(theme, imagePath: "settings.png", background: "transparent")
            .Redact("token", RedactionMode.Pixelate)
            .Highlight("save", spotlight: true)
            .NumberedStep("save", 1)
            .Arrow("token", "save", "Next")
            .Callout("save", calloutText, CalloutPlacement.Auto)
            .Build();

        var svg11 = annotated.ToSvg(embedPng: false, SvgVersion.Svg11);
        var doc11 = XDocument.Parse(svg11);
        XNamespace svgNs = "http://www.w3.org/2000/svg";
        XNamespace xlinkNs = "http://www.w3.org/1999/xlink";
        Assert.Equal("1.1", doc11.Root?.Attribute("version")?.Value);
        Assert.Equal("settings.png", doc11.Root?.Element(svgNs + "image")?.Attribute(xlinkNs + "href")?.Value);
        Assert.NotNull(doc11.Descendants(svgNs + "mask").SingleOrDefault());
        Assert.Contains("#E11D48", svg11, StringComparison.Ordinal);
        Assert.Contains(calloutText, doc11.Descendants(svgNs + "text").Select(e => e.Value));
        Assert.Contains(doc11.Descendants(svgNs + "rect"), e => e.Attribute("data-graft-annotation")?.Value == "redact");

        var svg20 = annotated.ToSvg(embedPng: true, SvgVersion.Svg20);
        var doc20 = XDocument.Parse(svg20);
        Assert.Null(doc20.Root?.Attribute("version"));
        var href20 = doc20.Root?.Element(svgNs + "image")?.Attribute("href")?.Value;
        Assert.NotNull(href20);
        Assert.StartsWith("data:image/png;base64,", href20, StringComparison.Ordinal);
    }

    /// <summary>
    /// CalloutLayoutEngine avoids overlapping sibling obstacle elements and stays inside image margins.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Target box near the top edge with an obstacle directly below it
    /// - Image size 400x240
    ///
    /// Steps:
    /// - Call PlaceCallout with CalloutPlacement.Auto
    ///
    /// Expected:
    /// - Bubble does not clip outside [8, imageWidth-8] x [8, imageHeight-8]
    /// - Chosen side avoids overlapping the obstacle below the target
    /// </remarks>
    [Fact]
    public void CalloutLayoutEngine_AutoPlacement_AvoidsObstaclesAndClipping()
    {
        var target = new PixelRect(120, 12, 80, 36);
        var obstacleBelow = new PixelRect(100, 56, 120, 80);

        var layout = CalloutLayoutEngine.PlaceCallout(
            target,
            "Save changes",
            CalloutPlacement.Auto,
            imageWidth: 400,
            imageHeight: 240,
            obstacles: [target, obstacleBelow],
            existingBubbles: []
        );

        Assert.InRange(layout.Bubble.X, 8, 400 - 8 - layout.Bubble.Width);
        Assert.InRange(layout.Bubble.Y, 8, 240 - 8 - layout.Bubble.Height);
        Assert.Equal(0, layout.Bubble.OverlapArea(obstacleBelow));
        Assert.True(layout.Side is CalloutPlacement.Right or CalloutPlacement.Left);
    }

    /// <summary>
    /// SidecarJson round-trips v:1 metadata, bounds, theme tokens, and annotations with frozen options.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - An AnnotatedScreenshot built with DPI, bounds, theme, and multiple annotations
    ///
    /// Steps:
    /// - Serialize via ToSidecarJson and deserialize via SidecarJson.Deserialize
    /// - Attempt to mutate SidecarJson.Options.WriteIndented
    ///
    /// Expected:
    /// - Version is 1 and all metadata, bounds, theme, and annotation entries round-trip accurately
    /// - SidecarJson.Options is read-only and throws InvalidOperationException on mutation
    /// - Unsupported schema version throws InvalidDataException
    /// </remarks>
    [Fact]
    public void SidecarJson_RoundTripsVersion1DocumentAndOptionsAreFrozen()
    {
        Assert.True(SidecarJson.Options.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => SidecarJson.Options.WriteIndented = false);

        var shot = CreateSampleScreenshot();
        var json = shot.Annotate(imagePath: "dialog.png", background: "transparent")
            .Redact("token", RedactionMode.Pixelate)
            .Highlight("save")
            .NumberedStep("save", 1)
            .Callout("save", "Save changes", CalloutPlacement.Top)
            .ToSidecarJson();

        var parsed = SidecarJson.Deserialize(json);
        Assert.Equal(1, parsed.V);
        Assert.Equal("dialog.png", parsed.Image.Path);
        Assert.Equal(800, parsed.Image.PixelWidth);
        Assert.Equal(600, parsed.Image.PixelHeight);
        Assert.Equal(144, parsed.Image.DpiX);
        Assert.Equal(144, parsed.Image.DpiY);
        Assert.Equal("transparent", parsed.Image.Background);
        Assert.Equal(2, parsed.Bounds.Count);
        Assert.Equal(4, parsed.Annotations.Count);
        Assert.Equal("Pixelate", parsed.Annotations[0].Mode);
        Assert.Equal("top", parsed.Annotations[3].Placement);

        Assert.Throws<InvalidDataException>(() => SidecarJson.Deserialize("""{"v":99,"image":{"path":"a.png","pixelWidth":1,"pixelHeight":1}}"""));
    }

    /// <summary>
    /// Graft.Docs has zero native or SkiaSharp assembly dependencies.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Loaded Graft.Docs assembly
    ///
    /// Steps:
    /// - Inspect Assembly.GetReferencedAssemblies on typeof(AnnotatedScreenshot).Assembly
    ///
    /// Expected:
    /// - No referenced assembly name contains SkiaSharp
    /// </remarks>
    [Fact]
    public void GraftDocs_HasNoSkiaSharpDependency()
    {
        var refs = typeof(AnnotatedScreenshot).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(refs, r => r.Name is not null && r.Name.Contains("SkiaSharp", StringComparison.OrdinalIgnoreCase));
    }

    private static Screenshot CreateSampleScreenshot() =>
        new(
            "png",
            800,
            600,
            MinimalPng,
            pixelWidth: 800,
            pixelHeight: 600,
            dpiX: 144,
            dpiY: 144,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "save",
                    AutomationId = "SaveButton",
                    X = 600,
                    Y = 500,
                    Width = 140,
                    Height = 44,
                },
                new ScreenshotElementBounds
                {
                    Id = "token",
                    AutomationId = "ApiTokenBox",
                    X = 120,
                    Y = 200,
                    Width = 400,
                    Height = 36,
                },
            ]
        );
}
