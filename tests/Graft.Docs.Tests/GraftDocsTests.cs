using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Graft.Core;
using Graft.Protocol;
using Graft.Protocol.Framing;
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
    /// - Both SVG outputs include the UTF-8 XML declaration and parse cleanly as XML
    /// - SVG 1.1 decomposes rgba() spotlight fill into fill and fill-opacity attributes
    /// - Expected namespaces, theme accent color, escaped CJK/special label text, and redaction rect are present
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
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", svg11, StringComparison.Ordinal);
        var doc11 = XDocument.Parse(svg11);
        XNamespace svgNs = "http://www.w3.org/2000/svg";
        XNamespace xlinkNs = "http://www.w3.org/1999/xlink";
        Assert.Equal("1.1", doc11.Root?.Attribute("version")?.Value);
        Assert.Equal("settings.png", doc11.Root?.Element(svgNs + "image")?.Attribute(xlinkNs + "href")?.Value);
        Assert.NotNull(doc11.Descendants(svgNs + "mask").SingleOrDefault());
        var spotlightRect = doc11.Descendants(svgNs + "rect").Single(e => e.Attribute("mask")?.Value == "url(#graft-spotlight-mask)");
        Assert.Equal("rgb(15, 23, 42)", spotlightRect.Attribute("fill")?.Value);
        Assert.Equal("0.45", spotlightRect.Attribute("fill-opacity")?.Value);
        Assert.Contains("#E11D48", svg11, StringComparison.Ordinal);
        Assert.Contains(calloutText, doc11.Descendants(svgNs + "text").Select(e => e.Value));
        Assert.Contains(doc11.Descendants(svgNs + "rect"), e => e.Attribute("data-graft-annotation")?.Value == "redact");

        var svg20 = annotated.ToSvg(embedPng: true, SvgVersion.Svg20);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", svg20, StringComparison.Ordinal);
        var doc20 = XDocument.Parse(svg20);
        Assert.Null(doc20.Root?.Attribute("version"));
        var href20 = doc20.Root?.Element(svgNs + "image")?.Attribute("href")?.Value;
        Assert.NotNull(href20);
        Assert.StartsWith("data:image/png;base64,", href20, StringComparison.Ordinal);
    }

    /// <summary>
    /// ToSvg decomposes 8-digit and 4-digit hex spotlight colors into SVG 1.1 fill and fill-opacity attributes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A Screenshot with a highlighted spotlight target
    /// - Theme SpotlightColor values in #RRGGBBAA and #RGBA formats
    ///
    /// Steps:
    /// - Render SVG 1.1 for each hex color format
    ///
    /// Expected:
    /// - Spotlight rect emits a 6-digit hex fill and invariant fill-opacity matching the alpha channel
    /// </remarks>
    [Theory]
    [InlineData("#0F172A80", "#0F172A", "0.502")]
    [InlineData("#0F18", "#00FF11", "0.533")]
    public void ToSvg_HexAlphaSpotlightColors_DecomposeForSvg11(string spotlightColor, string expectedFill, string expectedOpacity)
    {
        var shot = CreateSampleScreenshot();
        var theme = new AnnotationTheme { SpotlightColor = spotlightColor };
        var svg = shot.Annotate(theme).Highlight("save", spotlight: true).ToSvg(embedPng: false, SvgVersion.Svg11);

        XNamespace svgNs = "http://www.w3.org/2000/svg";
        var doc = XDocument.Parse(svg);
        var spotlightRect = doc.Descendants(svgNs + "rect").Single(e => e.Attribute("mask")?.Value == "url(#graft-spotlight-mask)");
        Assert.Equal(expectedFill, spotlightRect.Attribute("fill")?.Value);
        Assert.Equal(expectedOpacity, spotlightRect.Attribute("fill-opacity")?.Value);
    }

    /// <summary>
    /// ToSvg formats viewBox and floating-point attributes using invariant culture regardless of CurrentCulture.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - CurrentCulture temporarily set to sv-SE or de-DE
    /// - Theme with fractional StrokeWidth, CornerRadius, and rgba() SpotlightColor
    ///
    /// Steps:
    /// - Render SVG 1.1 with spotlight, highlight, and callout
    ///
    /// Expected:
    /// - viewBox, stroke-width, rx, and fill-opacity use ASCII periods and never locale commas
    /// </remarks>
    [Theory]
    [InlineData("sv-SE")]
    [InlineData("de-DE")]
    public void ToSvg_UnderNonEnglishCulture_FormatsInvariantAttributes(string cultureName)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var theme = new AnnotationTheme
            {
                StrokeWidth = 2.5,
                CornerRadius = 4.5,
                SpotlightColor = "rgba(15, 23, 42, 0.45)",
            };

            var svg = CreateSampleScreenshot().Annotate(theme).Highlight("save", spotlight: true).ToSvg(embedPng: false, SvgVersion.Svg11);

            XNamespace svgNs = "http://www.w3.org/2000/svg";
            var doc = XDocument.Parse(svg);
            Assert.Equal("0 0 800 600", doc.Root?.Attribute("viewBox")?.Value);
            var spotlightRect = doc.Descendants(svgNs + "rect").Single(e => e.Attribute("mask")?.Value == "url(#graft-spotlight-mask)");
            Assert.Equal("0.45", spotlightRect.Attribute("fill-opacity")?.Value);
            var highlightRect = doc.Descendants(svgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "highlight");
            Assert.Equal("2.5", highlightRect.Attribute("stroke-width")?.Value);
            Assert.Equal("4.5", highlightRect.Attribute("rx")?.Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// Throws <see cref="ArgumentOutOfRangeException"/> when constructing a <see cref="Screenshot"/> with non-positive pixel dimensions under a non-English culture.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid pixelWidth or pixelHeight values (0 or -10) paired with valid logical dimensions and DPI
    /// - CurrentCulture set to sv-SE
    ///
    /// Steps:
    /// - Construct Screenshot with each invalid pixel dimension pair
    ///
    /// Expected:
    /// - Screenshot constructor throws ArgumentOutOfRangeException before ToSvg can be called
    /// </remarks>
    [Theory]
    [InlineData(0, 100)]
    [InlineData(-10, 100)]
    [InlineData(100, 0)]
    [InlineData(100, -10)]
    public void Screenshot_NonPositivePixelDimensions_ThrowsArgumentOutOfRangeException(int pixelWidth, int pixelHeight)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new Screenshot("png", 100, 100, MinimalPng, pixelWidth: pixelWidth, pixelHeight: pixelHeight, dpiX: 96, dpiY: 96)
            );
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// ToSvg normalizes relative Windows image paths and rejects unsafe or unsupported URI schemes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sample Screenshot
    /// - Unsafe URI inputs (javascript, data, vbscript, file, protocol-relative including mixed-slash and UNC forms, drive letter, control char)
    /// - Valid relative Windows path with spaces, #, and ? plus an https URL
    ///
    /// Steps:
    /// - Render linked SVG 1.1 for valid and invalid imagePath values
    ///
    /// Expected:
    /// - Unsafe image paths throw ArgumentException
    /// - Relative Windows path normalizes backslashes and percent-encodes #, ?, and spaces
    /// - HTTPS URL is preserved and embedPng ignores ImagePath
    /// </remarks>
    [Fact]
    public void ToSvg_ImagePath_NormalizesRelativePathsAndRejectsUnsafeSchemes()
    {
        var shot = CreateSampleScreenshot();
        XNamespace svgNs = "http://www.w3.org/2000/svg";
        XNamespace xlinkNs = "http://www.w3.org/1999/xlink";

        string[] unsafePaths =
        [
            "javascript:alert(1)",
            "data:image/svg+xml,<svg/>",
            "vbscript:msgbox(1)",
            "file:///C:/secret.png",
            "//example.com/image.png",
            @"\\evil.com\x.png",
            @"\/evil.com/x.png",
            @"/\evil.com/x.png",
            "///evil.com/x.png",
            @"C:\images\shot.png",
            "images/shot\n.png",
        ];

        foreach (var badPath in unsafePaths)
        {
            Assert.Throws<ArgumentException>(() => shot.Annotate(imagePath: badPath).ToSvg(embedPng: false));
        }

        var normalizedSvg = shot.Annotate(imagePath: @"images\shot #1?.png").ToSvg(embedPng: false, SvgVersion.Svg11);
        var normalizedDoc = XDocument.Parse(normalizedSvg);
        Assert.Equal("images/shot%20%231%3F.png", normalizedDoc.Root?.Element(svgNs + "image")?.Attribute(xlinkNs + "href")?.Value);

        var httpsSvg = shot.Annotate(imagePath: "https://example.com/docs/shot.png").ToSvg(embedPng: false, SvgVersion.Svg20);
        var httpsDoc = XDocument.Parse(httpsSvg);
        Assert.Equal("https://example.com/docs/shot.png", httpsDoc.Root?.Element(svgNs + "image")?.Attribute("href")?.Value);

        var embeddedSvg = shot.Annotate(imagePath: "javascript:alert(1)").ToSvg(embedPng: true, SvgVersion.Svg20);
        var embeddedDoc = XDocument.Parse(embeddedSvg);
        Assert.StartsWith("data:image/png;base64,", embeddedDoc.Root?.Element(svgNs + "image")?.Attribute("href")?.Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// ToSvg strips illegal XML 1.0 control characters from callout text while preserving surrogate-pair emoji.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Callout label containing null, bell, and an emoji surrogate pair
    ///
    /// Steps:
    /// - Render SVG 1.1 and parse with XDocument.Parse
    ///
    /// Expected:
    /// - Output parses without throwing and contains the text without control characters while preserving the emoji
    /// </remarks>
    [Fact]
    public void ToSvg_ControlCharsInCalloutText_StripsIllegalCharsAndPreservesEmoji()
    {
        var shot = CreateSampleScreenshot();

        // Deliberate non-ASCII emoji to confirm valid UTF-16 surrogate pairs survive XML sanitization.
        var svg = shot.Annotate().Callout("save", "Hi\0\u0007 🚀").ToSvg();
        XNamespace svgNs = "http://www.w3.org/2000/svg";
        var doc = XDocument.Parse(svg);
        Assert.Contains("Hi 🚀", doc.Descendants(svgNs + "text").Select(e => e.Value));
    }

    /// <summary>
    /// ToSvg validates numeric and string AnnotationTheme tokens before rendering.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Themes with NaN/negative/infinite dimensions, null/empty required strings, or invalid rgba() alpha
    ///
    /// Steps:
    /// - Call ToSvg with each invalid theme
    ///
    /// Expected:
    /// - ArgumentOutOfRangeException is thrown for invalid numeric tokens and ArgumentException for invalid string/color tokens
    /// </remarks>
    [Fact]
    public void ToSvg_InvalidThemeTokens_Throws()
    {
        var shot = CreateSampleScreenshot();

        Assert.Throws<ArgumentOutOfRangeException>(() => shot.Annotate(new AnnotationTheme { StrokeWidth = double.NaN }).ToSvg());
        Assert.Throws<ArgumentOutOfRangeException>(() => shot.Annotate(new AnnotationTheme { BadgeRadius = -5 }).ToSvg());
        Assert.Throws<ArgumentOutOfRangeException>(() => shot.Annotate(new AnnotationTheme { CornerRadius = double.PositiveInfinity }).ToSvg());
        Assert.Throws<ArgumentException>(() => shot.Annotate(new AnnotationTheme { AccentColor = null! }).ToSvg());
        Assert.Throws<ArgumentException>(() => shot.Annotate(new AnnotationTheme { FontFamily = " " }).ToSvg());
        Assert.Throws<ArgumentException>(() => shot.Annotate(new AnnotationTheme { SpotlightColor = "rgba(15, 23, 42, 2)" }).ToSvg());
        Assert.Throws<ArgumentException>(() => shot.Annotate(new AnnotationTheme { AccentColor = "rgb(255, 0, NaN)" }).ToSvg());
        Assert.Throws<ArgumentException>(() => shot.Annotate(new AnnotationTheme { FontFamily = "Segoe\0UI" }).ToSvg());
    }

    /// <summary>
    /// SaveSvgAsync and SaveSidecarAsync write UTF-8 files without a byte order mark and round-trip via ReadAsync.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Temporary output directory
    /// - AnnotatedScreenshot with DPI, bounds, and callout
    ///
    /// Steps:
    /// - Save SVG and sidecar JSON with SaveSvgAsync
    /// - Inspect raw bytes for absence of a UTF-8 BOM
    /// - Read sidecar back via SidecarJson.ReadAsync
    ///
    /// Expected:
    /// - Neither file starts with UTF-8 BOM bytes (EF BB BF)
    /// - SVG begins with the UTF-8 XML declaration
    /// - Sidecar round-trips version, image metadata, bounds, and annotations
    /// </remarks>
    [Fact]
    public async Task SaveSvgAsyncAndReadAsync_RoundTripUtf8WithoutBom()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"graft-docs-tests-{Guid.NewGuid():N}");
        try
        {
            var svgPath = Path.Combine(tempDir, "out", "dialog.svg");
            var sidecarPath = Path.Combine(tempDir, "out", "dialog.graft.json");
            var annotated = CreateSampleScreenshot()
                .Annotate(imagePath: "dialog.png", background: "white")
                .Highlight("save", spotlight: true)
                .Callout("save", "Save changes")
                .Build();

            await annotated.SaveSvgAsync(svgPath, embedPng: false, sidecarPath: sidecarPath);

            var svgBytes = await File.ReadAllBytesAsync(svgPath);
            var sidecarBytes = await File.ReadAllBytesAsync(sidecarPath);
            Assert.False(svgBytes.Length >= 3 && svgBytes[0] == 0xEF && svgBytes[1] == 0xBB && svgBytes[2] == 0xBF);
            Assert.False(sidecarBytes.Length >= 3 && sidecarBytes[0] == 0xEF && sidecarBytes[1] == 0xBB && sidecarBytes[2] == 0xBF);
            Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", Encoding.UTF8.GetString(svgBytes), StringComparison.Ordinal);

            var readBack = await SidecarJson.ReadAsync(sidecarPath);
            Assert.Equal(1, readBack.V);
            Assert.Equal("dialog.png", readBack.Image.Path);
            Assert.Equal("white", readBack.Image.Background);
            Assert.Equal(2, readBack.Bounds.Count);
            Assert.Equal(2, readBack.Annotations.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// RenderBakedPng and SaveBakedPngAsync delegate rasterization to IAnnotationRenderer and write sidecar output.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Stub IAnnotationRenderer returning fixed bytes and capturing the document passed to it
    /// - Temporary output directory
    ///
    /// Steps:
    /// - Call RenderBakedPng and SaveBakedPngAsync with a sidecarPath
    ///
    /// Expected:
    /// - Returned bytes and written PNG file match the stub output
    /// - Renderer receives the same AnnotatedScreenshot instance
    /// - Sidecar image.path uses the PNG filename
    /// </remarks>
    [Fact]
    public async Task RenderAndSaveBakedPng_DelegateToRenderer()
    {
        var expectedBytes = new byte[] { 1, 2, 3, 4 };
        var renderer = new StubRenderer(expectedBytes);
        var annotated = CreateSampleScreenshot().Annotate(imagePath: "raw.png").Highlight("save").Build();

        var bytes = annotated.RenderBakedPng(renderer);
        Assert.Equal(expectedBytes, bytes);
        Assert.Same(annotated, renderer.LastDocument);

        var tempDir = Path.Combine(Path.GetTempPath(), $"graft-docs-baked-{Guid.NewGuid():N}");
        try
        {
            var pngPath = Path.Combine(tempDir, "baked.png");
            var sidecarPath = Path.Combine(tempDir, "baked.graft.json");
            await annotated.SaveBakedPngAsync(renderer, pngPath, sidecarPath);

            Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(pngPath));
            var sidecar = await SidecarJson.ReadAsync(sidecarPath);
            Assert.Equal("baked.png", sidecar.Image.Path);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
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
    /// CalloutLayoutEngine validates inputs eagerly, stays inside sub-16px images, and never returns CalloutPlacement.Auto on overflow.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid arguments (null lists, non-positive image size, NaN target, NaN font size)
    /// - An 8x8 image and an extreme finite target that overflows score calculation
    ///
    /// Steps:
    /// - Call PlaceCallout and EstimateBubbleSize with invalid inputs
    /// - Call PlaceCallout on an 8x8 image and with extreme coordinates
    ///
    /// Expected:
    /// - Invalid inputs throw ArgumentNullException or ArgumentOutOfRangeException
    /// - On an 8x8 image, the bubble is centered at (3.5, 3.5, 1, 1) within [0, 8] x [0, 8]
    /// - On score overflow, a concrete side is returned instead of CalloutPlacement.Auto
    /// </remarks>
    [Fact]
    public void CalloutLayoutEngine_ValidatesInputsAndHandlesSmallImagesAndOverflow()
    {
        var target = new PixelRect(10, 10, 20, 20);
        Assert.Throws<ArgumentNullException>(() => CalloutLayoutEngine.PlaceCallout(target, "Hi", CalloutPlacement.Auto, 100, 100, null!, []));
        Assert.Throws<ArgumentNullException>(() => CalloutLayoutEngine.PlaceCallout(target, "Hi", CalloutPlacement.Auto, 100, 100, [], null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => CalloutLayoutEngine.PlaceCallout(target, "Hi", CalloutPlacement.Auto, 0, 100, [], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => CalloutLayoutEngine.PlaceCallout(target, "Hi", CalloutPlacement.Auto, 100, -5, [], []));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CalloutLayoutEngine.PlaceCallout(new PixelRect(double.NaN, 0, 10, 10), "Hi", CalloutPlacement.Auto, 100, 100, [], [])
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CalloutLayoutEngine.PlaceCallout(new PixelRect(0, 0, 0, 10), "Hi", CalloutPlacement.Auto, 100, 100, [], [])
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => CalloutLayoutEngine.EstimateBubbleSize("Hi", double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => CalloutLayoutEngine.EstimateBubbleSize("Hi", 0));

        var small = CalloutLayoutEngine.PlaceCallout(new PixelRect(2, 2, 4, 4), "Hi", CalloutPlacement.Auto, 8, 8, [], []);
        Assert.Equal(new PixelRect(3.5, 3.5, 1, 1), small.Bubble);
        Assert.NotEqual(CalloutPlacement.Auto, small.Side);

        var overflow = CalloutLayoutEngine.PlaceCallout(new PixelRect(1e308, 1e308, 1e308, 1e308), "Hi", CalloutPlacement.Auto, 100, 100, [], []);
        Assert.Equal(CalloutPlacement.Top, overflow.Side);
    }

    /// <summary>
    /// AnnotatedScreenshotBuilder allocates unique fallback and automation ids and throws on conflicting explicit ids.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing Id "target-1" for fallback collision testing
    /// - Screenshot containing duplicate AutomationId-only entries
    ///
    /// Steps:
    /// - Add external bounds without an id, with duplicate AutomationId, and with matching/conflicting explicit ids
    ///
    /// Expected:
    /// - Fallback id does not collide with "target-1" and attaches the highlight to the new coordinates
    /// - Duplicate AutomationId-only entries receive distinct ids
    /// - Conflicting explicit ids throw ArgumentException while identical explicit ids are reused
    /// </remarks>
    [Fact]
    public void AnnotatedScreenshotBuilder_IdCollisions_DisambiguateOrThrow()
    {
        var shotWithTarget1 = new Screenshot(
            "png",
            200,
            200,
            MinimalPng,
            pixelWidth: 200,
            pixelHeight: 200,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "target-1",
                    X = 1,
                    Y = 2,
                    Width = 10,
                    Height = 10,
                },
            ]
        );

        var external = new ScreenshotElementBounds
        {
            X = 40,
            Y = 50,
            Width = 30,
            Height = 20,
        };
        var built = shotWithTarget1.Annotate().Highlight(external).Build();
        Assert.Equal(2, built.Bounds.Count);
        var addedTargetId = Assert.Single(built.Annotations).TargetId!;
        Assert.NotEqual("target-1", addedTargetId);
        Assert.Equal(40, built.GetBounds(addedTargetId).X);

        var duplicateAutoShot = new Screenshot(
            "png",
            200,
            200,
            MinimalPng,
            pixelWidth: 200,
            pixelHeight: 200,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    AutomationId = "Item",
                    X = 0,
                    Y = 0,
                    Width = 20,
                    Height = 20,
                },
                new ScreenshotElementBounds
                {
                    AutomationId = "Item",
                    X = 0,
                    Y = 30,
                    Width = 20,
                    Height = 20,
                },
            ]
        );
        var duplicateBuilt = duplicateAutoShot
            .Annotate()
            .Highlight(
                new ScreenshotElementBounds
                {
                    AutomationId = "Item",
                    X = 0,
                    Y = 60,
                    Width = 20,
                    Height = 20,
                }
            )
            .Build();
        Assert.Equal(3, duplicateBuilt.Bounds.Count);
        Assert.Equal(3, duplicateBuilt.Bounds.Select(b => b.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(60, duplicateBuilt.GetBounds(duplicateBuilt.Annotations[0].TargetId!).Y);

        var sameExplicit = new ScreenshotElementBounds
        {
            Id = "target-1",
            X = 1,
            Y = 2,
            Width = 10,
            Height = 10,
        };
        var idempotent = shotWithTarget1.Annotate().Highlight(sameExplicit, id: "target-1").Build();
        Assert.Single(idempotent.Bounds);

        var conflictingExplicit = new ScreenshotElementBounds
        {
            X = 99,
            Y = 99,
            Width = 10,
            Height = 10,
        };
        Assert.Throws<ArgumentException>(() => shotWithTarget1.Annotate().Highlight(conflictingExplicit, id: "target-1"));

        var conflictingShot = new Screenshot(
            "png",
            200,
            200,
            MinimalPng,
            pixelWidth: 200,
            pixelHeight: 200,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "dup",
                    X = 0,
                    Y = 0,
                    Width = 10,
                    Height = 10,
                },
                new ScreenshotElementBounds
                {
                    Id = "dup",
                    X = 10,
                    Y = 10,
                    Width = 10,
                    Height = 10,
                },
            ]
        );
        Assert.Throws<ArgumentException>(() => conflictingShot.Annotate());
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
    }

    /// <summary>
    /// SidecarJson.Deserialize throws InvalidDataException for malformed JSON, missing or invalid version, null required sections, or non-positive image dimensions.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid sidecar JSON payloads covering syntax errors, missing/non-integer/unsupported v, explicit nulls, and non-positive pixel dimensions
    ///
    /// Steps:
    /// - Call SidecarJson.Deserialize for each payload
    ///
    /// Expected:
    /// - InvalidDataException is thrown for every invalid payload
    /// </remarks>
    [Theory]
    [InlineData("""{"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10}}""")]
    [InlineData("""{"v":"1","image":{"path":"a.png","pixelWidth":10,"pixelHeight":10}}""")]
    [InlineData("""{"v":99,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10}}""")]
    [InlineData("""{"v":1,"image":null}""")]
    [InlineData("""{"v":1,"image":{"path":"","pixelWidth":10,"pixelHeight":10}}""")]
    [InlineData("""{"v":1,"image":{"path":"a.png","pixelWidth":0,"pixelHeight":10}}""")]
    [InlineData("""{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":-1}}""")]
    [InlineData("""{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"bounds":null}""")]
    [InlineData("""{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"theme":null}""")]
    [InlineData("""{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":null}""")]
    [InlineData("""{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"bounds":[null]}""")]
    [InlineData("""{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[null]}""")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    public void SidecarJson_InvalidPayloads_ThrowInvalidDataException(string json)
    {
        Assert.Throws<InvalidDataException>(() => SidecarJson.Deserialize(json));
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

    /// <summary>
    /// SessionScreenshotAnnotator.WithDpi accepts null and values in [24.0, 960.0] and rejects invalid values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh SessionScreenshotAnnotator instance
    /// - Valid values (null, 24.0, 144.0, 960.0) and invalid values (23.9, 960.1, 0.0, -96.0, NaN, infinities)
    ///
    /// Steps:
    /// - Call WithDpi with each valid and invalid value
    ///
    /// Expected:
    /// - Valid calls return the configurator instance
    /// - Invalid calls throw ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public void SessionScreenshotAnnotator_WithDpi_ValidatesValues()
    {
        var annotator = new SessionScreenshotAnnotator();

        foreach (var valid in new double?[] { 24.0, 144.0, 960.0, null })
        {
            Assert.Same(annotator, annotator.WithDpi(valid));
        }

        annotator.WithDpi(144.0);
        foreach (var invalid in new[] { 23.9, 960.1, 0.0, -96.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => annotator.WithDpi(invalid));
        }
    }

    /// <summary>
    /// CaptureAnnotatedScreenshotAsync forwards SessionScreenshotAnnotator.WithDpi to the agent screenshot RPC and ignores rejected updates.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Mock named-pipe agent recording incoming screenshot request params
    /// - Connected GraftSession
    ///
    /// Steps:
    /// - Call session.CaptureAnnotatedScreenshotAsync with WithDpi(144.0), then attempt WithDpi(10.0) expecting ArgumentOutOfRangeException
    ///
    /// Expected:
    /// - Agent receives params.dpi equal to 144.0 and returned AnnotatedScreenshot preserves DpiX/DpiY=144.0
    /// - Invalid WithDpi leaves the previously set 144.0 intact
    /// </remarks>
    [Fact]
    public async Task CaptureAnnotatedScreenshotAsync_ForwardsWithDpiToAgent()
    {
        var pipeName = "graft-docs-dpi-" + Guid.NewGuid().ToString("N");
        JsonElement? capturedParams = null;
        var serverTask = Task.Run(async () =>
        {
            await using var server = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await server.WaitForConnectionAsync();
            try
            {
                var handshake = await JsonMessageCodec.ReadRequestAsync(server);
                await JsonMessageCodec.WriteResponseAsync(
                    server,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = handshake.Id,
                        Ok = true,
                    }
                );
                var req = await JsonMessageCodec.ReadRequestAsync(server);
                capturedParams = req.Params?.Clone();
                var meta = new ScreenshotResult
                {
                    Format = "png",
                    Width = 300,
                    Height = 200,
                    PixelWidth = 300,
                    PixelHeight = 200,
                    DpiX = 144.0,
                    DpiY = 144.0,
                    ByteLength = MinimalPng.Length,
                };
                await JsonMessageCodec.WriteResponseAsync(
                    server,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = req.Id,
                        Ok = true,
                        Result = JsonSerializer.SerializeToElement(meta, JsonMessageCodec.Options),
                    }
                );
                await FrameIO.WriteAsync(server, MinimalPng);
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException)
            {
                // Client disconnected.
            }
        });

        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        var sessionCtor = typeof(GraftSession).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(Process), typeof(AgentConnection), typeof(TimelineOptions)],
            modifiers: null
        )!;
        await using var session = (GraftSession)sessionCtor.Invoke([new Process(), connection, null]);
        try
        {
            var annotated = await session.CaptureAnnotatedScreenshotAsync(a =>
            {
                a.WithDpi(144.0);
                Assert.Throws<ArgumentOutOfRangeException>(() => a.WithDpi(10.0));
            });
            Assert.Equal(144.0, annotated.Screenshot.DpiX);
            Assert.Equal(144.0, annotated.Screenshot.DpiY);
        }
        finally
        {
            await session.DisposeAsync();
            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.NotNull(capturedParams);
        Assert.Equal(144.0, capturedParams.Value.GetProperty("dpi").GetDouble());
    }

    /// <summary>
    /// HighlightGeometry.Compute calculates exact draw rectangles, corner radii, draw modes, and outer footprints
    /// for Center, Outside, and Inside placements across normal, thin, and collapsed targets.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Target rectangle (50, 50, 100, 40) with strokeWidth=4 and cornerRadius=6 (and cornerRadius=0)
    /// - Thin target (10, 10, 10, 10) with strokeWidth=4 and offsets 4 (fill) and 5 (skip)
    ///
    /// Steps:
    /// - Call HighlightGeometry.Compute for Center, Outside, and Inside with zero and positive offsets
    /// - Call HighlightGeometry.Compute with invalid strokeWidth, cornerRadius, placement, and offset values
    ///
    /// Expected:
    /// - Center at offset 0 preserves target rect and cornerRadius and expands outer footprint by sw/2
    /// - Outside places inner stroke edge at distance offsetPx outside target and keeps radius 0 when input cornerRadius is 0
    /// - Inside keeps outer footprint equal to target, strokes when interior exceeds sw, fills when interior <= sw, and skips when interior <= 0
    /// - Invalid arguments throw ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public void HighlightGeometry_Compute_MatchesBorderPlacementFormulasAndValidatesInputs()
    {
        var target = new PixelRect(50, 50, 100, 40);

        var centerZero = HighlightGeometry.Compute(target, strokeWidth: 4, cornerRadius: 6, HighlightBorderPlacement.Center, offsetPx: 0);
        Assert.Equal(HighlightDrawMode.Stroke, centerZero.DrawMode);
        Assert.Equal(target, centerZero.DrawRect);
        Assert.Equal(6, centerZero.CornerRadius);
        Assert.Equal(new PixelRect(48, 48, 104, 44), centerZero.OuterFootprint);

        var centerOffset = HighlightGeometry.Compute(target, strokeWidth: 4, cornerRadius: 6, HighlightBorderPlacement.Center, offsetPx: 3);
        Assert.Equal(HighlightDrawMode.Stroke, centerOffset.DrawMode);
        Assert.Equal(new PixelRect(47, 47, 106, 46), centerOffset.DrawRect);
        Assert.Equal(9, centerOffset.CornerRadius);
        Assert.Equal(new PixelRect(45, 45, 110, 50), centerOffset.OuterFootprint);

        var centerSharp = HighlightGeometry.Compute(target, strokeWidth: 4, cornerRadius: 0, HighlightBorderPlacement.Center, offsetPx: 3);
        Assert.Equal(0, centerSharp.CornerRadius);

        var outside = HighlightGeometry.Compute(target, strokeWidth: 4, cornerRadius: 6, HighlightBorderPlacement.Outside, offsetPx: 2);
        Assert.Equal(HighlightDrawMode.Stroke, outside.DrawMode);
        Assert.Equal(new PixelRect(46, 46, 108, 48), outside.DrawRect);
        Assert.Equal(10, outside.CornerRadius);
        Assert.Equal(new PixelRect(44, 44, 112, 52), outside.OuterFootprint);

        var outsideSharp = HighlightGeometry.Compute(target, strokeWidth: 4, cornerRadius: 0, HighlightBorderPlacement.Outside, offsetPx: 2);
        Assert.Equal(0, outsideSharp.CornerRadius);

        var insideNormal = HighlightGeometry.Compute(target, strokeWidth: 4, cornerRadius: 6, HighlightBorderPlacement.Inside, offsetPx: 3);
        Assert.Equal(HighlightDrawMode.Stroke, insideNormal.DrawMode);
        Assert.Equal(new PixelRect(55, 55, 90, 30), insideNormal.DrawRect);
        Assert.Equal(1, insideNormal.CornerRadius);
        Assert.Equal(target, insideNormal.OuterFootprint);

        var smallTarget = new PixelRect(10, 10, 10, 10);
        var insideFill = HighlightGeometry.Compute(smallTarget, strokeWidth: 4, cornerRadius: 6, HighlightBorderPlacement.Inside, offsetPx: 4);
        Assert.Equal(HighlightDrawMode.Fill, insideFill.DrawMode);
        Assert.Equal(new PixelRect(14, 14, 2, 2), insideFill.DrawRect);
        Assert.Equal(2, insideFill.CornerRadius);
        Assert.Equal(smallTarget, insideFill.OuterFootprint);

        var insideSkip = HighlightGeometry.Compute(smallTarget, strokeWidth: 4, cornerRadius: 6, HighlightBorderPlacement.Inside, offsetPx: 5);
        Assert.Equal(HighlightDrawMode.Skip, insideSkip.DrawMode);
        Assert.Equal(smallTarget, insideSkip.OuterFootprint);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HighlightGeometry.Compute(target, strokeWidth: 0, cornerRadius: 6, HighlightBorderPlacement.Center, offsetPx: 0)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HighlightGeometry.Compute(target, strokeWidth: 4, cornerRadius: -1, HighlightBorderPlacement.Center, offsetPx: 0)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HighlightGeometry.Compute(target, strokeWidth: 4, cornerRadius: 6, (HighlightBorderPlacement)99, offsetPx: 0)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HighlightGeometry.Compute(target, strokeWidth: 4, cornerRadius: 6, HighlightBorderPlacement.Outside, offsetPx: -0.5)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HighlightGeometry.Compute(target, strokeWidth: 4, cornerRadius: 6, HighlightBorderPlacement.Outside, offsetPx: double.NaN)
        );
    }

    /// <summary>
    /// ToSvg applies theme defaults and per-annotation HighlightOptions overrides for Center, Outside, and Inside placements
    /// while preserving spotlight cutouts on the target box and byte-compatible default rendering.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sample screenshot with save (600, 500, 140, 44) and token (120, 200, 400, 36) bounds
    /// - Theme with StrokeWidth=4, CornerRadius=6, HighlightBorderPlacement=Outside, HighlightBorderOffsetPx=2
    ///
    /// Steps:
    /// - Render SVG with default theme Center highlight (offset 0) and verify exact target rect attributes
    /// - Render SVG with Outside theme default, per-annotation Inside override, and thin Inside fill fallback
    /// - Verify invalid theme and per-annotation border options throw ArgumentOutOfRangeException
    ///
    /// Expected:
    /// - Default Center highlight emits exact target coordinates (600, 500, 140, 44, rx=6)
    /// - Outside highlight expands rect by d + sw/2 while spotlight mask cutout stays at (600, 500, 140, 44)
    /// - Thin Inside highlight emits a filled rect with stroke="none" and collapsed Inside skips emitting a rect
    /// - Invalid theme or HighlightOptions values throw ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public void ToSvg_HighlightBorderPlacement_RendersCenterOutsideInsideAndSpotlightCutout()
    {
        XNamespace svgNs = "http://www.w3.org/2000/svg";
        var shot = CreateSampleScreenshot();

        var defaultSvg = shot.Annotate().Highlight("save").ToSvg();
        var defaultHighlight = XDocument
            .Parse(defaultSvg)
            .Descendants(svgNs + "rect")
            .Single(e => e.Attribute("data-graft-annotation")?.Value == "highlight");
        Assert.Equal("600", defaultHighlight.Attribute("x")?.Value);
        Assert.Equal("500", defaultHighlight.Attribute("y")?.Value);
        Assert.Equal("140", defaultHighlight.Attribute("width")?.Value);
        Assert.Equal("44", defaultHighlight.Attribute("height")?.Value);
        Assert.Equal("6", defaultHighlight.Attribute("rx")?.Value);
        Assert.Equal("none", defaultHighlight.Attribute("fill")?.Value);

        var theme = new AnnotationTheme
        {
            StrokeWidth = 4,
            CornerRadius = 6,
            HighlightBorderPlacement = HighlightBorderPlacement.Outside,
            HighlightBorderOffsetPx = 2,
        };
        var svg = shot.Annotate(theme)
            .Highlight("save", spotlight: true)
            .Highlight("token", new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Inside, BorderOffsetPx: 1))
            .Highlight(
                AnnotationTarget.FromRect(new ScreenshotRect(10, 10, 8, 8)),
                new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Inside, BorderOffsetPx: 2)
            )
            .Highlight(
                AnnotationTarget.FromRect(new ScreenshotRect(30, 10, 8, 8)),
                new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Inside, BorderOffsetPx: 4)
            )
            .ToSvg();

        var doc = XDocument.Parse(svg);
        var maskCutout = doc.Descendants(svgNs + "mask").Single().Elements(svgNs + "rect").Last();
        Assert.Equal("600", maskCutout.Attribute("x")?.Value);
        Assert.Equal("500", maskCutout.Attribute("y")?.Value);
        Assert.Equal("140", maskCutout.Attribute("width")?.Value);
        Assert.Equal("44", maskCutout.Attribute("height")?.Value);

        var highlights = doc.Descendants(svgNs + "rect").Where(e => e.Attribute("data-graft-annotation")?.Value == "highlight").ToArray();

        // 4th highlight has availW == 0 so it is skipped.
        Assert.Equal(3, highlights.Length);

        // Outside: delta = 2 + 2 = 4 => (596, 496, 148, 52), rx=10.
        Assert.Equal("save", highlights[0].Attribute("data-graft-target")?.Value);
        Assert.Equal("596", highlights[0].Attribute("x")?.Value);
        Assert.Equal("496", highlights[0].Attribute("y")?.Value);
        Assert.Equal("148", highlights[0].Attribute("width")?.Value);
        Assert.Equal("52", highlights[0].Attribute("height")?.Value);
        Assert.Equal("10", highlights[0].Attribute("rx")?.Value);

        // Inside override on token (120, 200, 400, 36), d=1, sw=4 => (123, 203, 394, 30), rx=3.
        Assert.Equal("token", highlights[1].Attribute("data-graft-target")?.Value);
        Assert.Equal("123", highlights[1].Attribute("x")?.Value);
        Assert.Equal("203", highlights[1].Attribute("y")?.Value);
        Assert.Equal("394", highlights[1].Attribute("width")?.Value);
        Assert.Equal("30", highlights[1].Attribute("height")?.Value);
        Assert.Equal("3", highlights[1].Attribute("rx")?.Value);

        // Thin Inside on (10, 10, 8, 8), d=2, sw=4 => availW=4 <= sw => fill (12, 12, 4, 4), rx=4, stroke="none".
        Assert.Equal("10,10,8,8", highlights[2].Attribute("data-graft-target")?.Value);
        Assert.Equal("12", highlights[2].Attribute("x")?.Value);
        Assert.Equal("12", highlights[2].Attribute("y")?.Value);
        Assert.Equal("4", highlights[2].Attribute("width")?.Value);
        Assert.Equal("4", highlights[2].Attribute("height")?.Value);
        Assert.Equal("none", highlights[2].Attribute("stroke")?.Value);
        Assert.Equal(theme.AccentColor, highlights[2].Attribute("fill")?.Value);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            shot.Annotate(new AnnotationTheme { HighlightBorderOffsetPx = -1 }).Highlight("save").ToSvg()
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            shot.Annotate(new AnnotationTheme { HighlightBorderOffsetPx = double.PositiveInfinity }).Highlight("save").ToSvg()
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            shot.Annotate(new AnnotationTheme { HighlightBorderPlacement = (HighlightBorderPlacement)77 }).Highlight("save").ToSvg()
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => shot.Annotate().Highlight("save", new HighlightOptions(BorderOffsetPx: -2)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            shot.Annotate().Highlight("save", new HighlightOptions(BorderPlacement: (HighlightBorderPlacement)77))
        );
    }

    /// <summary>
    /// AnnotatedScreenshot and AnnotatedScreenshotBuilder support single, multi-element union, and explicit pixel rect targets
    /// across all five annotation types without adding synthetic union rows to Bounds.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sample screenshot with save (600, 500, 140, 44) and token (120, 200, 400, 36) bounds on an 800x600 image
    /// - CurrentCulture temporarily set to de-DE to verify invariant data-graft-target formatting
    ///
    /// Steps:
    /// - Build annotations using AnnotationTarget.Union and AnnotationTarget.FromRect for highlight, callout, badge, redact, and arrow
    /// - Call ResolveBounds / ResolveArrowBounds and render SVG
    /// - Exercise invalid targets (missing union member, out-of-bounds rect, overflowing rect, default AnnotationTarget, dual target slots)
    ///
    /// Expected:
    /// - Union of token and save resolves to (120, 200, 620, 344) while Bounds keeps only the 2 original element entries
    /// - SVG data-graft-target emits "token,save" for union and "10,20,80,30" for explicit rect
    /// - Invalid or missing targets fail fast with InvalidOperationException, KeyNotFoundException, ArgumentOutOfRangeException, or ArgumentException
    /// </remarks>
    [Fact]
    public void UnifiedTargeting_UnionAndPixelRects_ResolveEmitSvgAndFailFastOnInvalidInputs()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var shot = CreateSampleScreenshot();
            var rect = new ScreenshotRect(10, 20, 80, 30);

            var annotated = shot.Annotate()
                .Highlight(AnnotationTarget.Union("token", "save"), new HighlightOptions(Spotlight: true))
                .Callout(AnnotationTarget.FromRect(rect), "Region", CalloutPlacement.Bottom)
                .NumberedStep(AnnotationTarget.Union(["token", "save"]), 3)
                .Redact(AnnotationTarget.FromRect(new ScreenshotRect(20, 60, 50, 25)), RedactionMode.Blur)
                .Arrow(AnnotationTarget.Union("token", "save"), AnnotationTarget.FromRect(rect), "Flow")
                .Build();

            // No synthetic union rows added to Bounds.
            Assert.Equal(2, annotated.Bounds.Count);

            var expectedUnion = new PixelRect(120, 200, 620, 344);
            Assert.Equal(expectedUnion, annotated.ResolveBounds(annotated.Annotations[0]));
            Assert.Equal(new PixelRect(10, 20, 80, 30), annotated.ResolveBounds(annotated.Annotations[1]));
            Assert.Equal(expectedUnion, annotated.ResolveBounds(annotated.Annotations[2]));
            Assert.Equal(new PixelRect(20, 60, 50, 25), annotated.ResolveBounds(annotated.Annotations[3]));
            var (arrowFrom, arrowTo) = annotated.ResolveArrowBounds(annotated.Annotations[4]);
            Assert.Equal(expectedUnion, arrowFrom);
            Assert.Equal(new PixelRect(10, 20, 80, 30), arrowTo);
            Assert.Throws<ArgumentException>(() => annotated.ResolveBounds(annotated.Annotations[4]));

            XNamespace svgNs = "http://www.w3.org/2000/svg";
            var svgDoc = XDocument.Parse(annotated.ToSvg());
            var highlightEl = svgDoc.Descendants(svgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "highlight");
            Assert.Equal("token,save", highlightEl.Attribute("data-graft-target")?.Value);
            Assert.Equal("120", highlightEl.Attribute("x")?.Value);
            Assert.Equal("200", highlightEl.Attribute("y")?.Value);
            Assert.Equal("620", highlightEl.Attribute("width")?.Value);
            Assert.Equal("344", highlightEl.Attribute("height")?.Value);

            var calloutEl = svgDoc.Descendants(svgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "callout");
            Assert.Equal("10,20,80,30", calloutEl.Attribute("data-graft-target")?.Value);

            var badgeEl = svgDoc.Descendants(svgNs + "g").Single(e => e.Attribute("data-graft-annotation")?.Value == "badge");
            Assert.Equal("token,save", badgeEl.Attribute("data-graft-target")?.Value);

            var redactEl = svgDoc.Descendants(svgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "redact");
            Assert.Equal("20,60,50,25", redactEl.Attribute("data-graft-target")?.Value);

            // Fail-fast validations.
            Assert.Throws<InvalidOperationException>(() => shot.Annotate().Highlight(AnnotationTarget.Union("save", "missing")));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                shot.Annotate().Highlight(AnnotationTarget.FromRect(new ScreenshotRect(750, 0, 100, 20)))
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                shot.Annotate().Redact(AnnotationTarget.FromRect(new ScreenshotRect(int.MaxValue - 2, 0, 10, 10)))
            );
            Assert.Throws<ArgumentOutOfRangeException>(() => AnnotationTarget.FromRect(new ScreenshotRect(-1, 0, 10, 10)));
            Assert.Throws<ArgumentOutOfRangeException>(() => AnnotationTarget.FromRect(new ScreenshotRect(0, 0, 0, 10)));
            Assert.Throws<ArgumentException>(() => AnnotationTarget.Union());
            Assert.Throws<ArgumentException>(() => shot.Annotate().Highlight(default(AnnotationTarget)));

            var missingMemberDoc = new AnnotatedScreenshot(
                shot,
                annotated.Bounds,
                [new AnnotationSpec { Type = AnnotationSpec.HighlightType, TargetIds = ["save", "missing"] }]
            );
            Assert.Throws<KeyNotFoundException>(() => missingMemberDoc.ResolveBounds(missingMemberDoc.Annotations[0]));

            var dualTargetDoc = new AnnotatedScreenshot(
                shot,
                annotated.Bounds,
                [
                    new AnnotationSpec
                    {
                        Type = AnnotationSpec.HighlightType,
                        TargetId = "save",
                        Rect = rect,
                    },
                ]
            );
            Assert.Throws<ArgumentException>(() => dualTargetDoc.ResolveBounds(dualTargetDoc.Annotations[0]));

            var outOfBoundsSpecDoc = new AnnotatedScreenshot(
                shot,
                annotated.Bounds,
                [new AnnotationSpec { Type = AnnotationSpec.HighlightType, Rect = new ScreenshotRect(0, 580, 10, 30) }]
            );
            Assert.Throws<ArgumentOutOfRangeException>(() => outOfBoundsSpecDoc.ResolveBounds(outOfBoundsSpecDoc.Annotations[0]));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// SidecarJson keeps v:1 default single-target JSON free of new optional fields, round-trips new border/targeting fields,
    /// and rejects invalid highlightBorderPlacement, borderOffsetPx, and rect values on deserialization.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Default single-target annotated screenshot and an extended annotated screenshot with border placement, union targets, and pixel rects
    /// - Malformed sidecar JSON payloads with unknown or numeric border placement, negative offset, and invalid rect dimensions
    ///
    /// Steps:
    /// - Serialize default single-target sidecar JSON and verify absence of all new optional keys
    /// - Serialize and deserialize the extended sidecar JSON
    /// - Call SidecarJson.Deserialize on each invalid payload
    ///
    /// Expected:
    /// - SidecarDocument.CurrentVersion stays 1 and default JSON omits all new optional properties
    /// - Extended JSON emits lowercase "outside" / "inside" and round-trips every additive field
    /// - Invalid payloads throw InvalidDataException
    /// </remarks>
    [Fact]
    public void SidecarJson_AdditiveBorderAndTargetingFields_OmittedByDefaultRoundTripAndRejectInvalidValues()
    {
        Assert.Equal(1, SidecarDocument.CurrentVersion);

        var shot = CreateSampleScreenshot();
        var defaultJson = shot.Annotate().Highlight("save").ToSidecarJson();
        Assert.DoesNotContain("highlightBorderPlacement", defaultJson, StringComparison.Ordinal);
        Assert.DoesNotContain("highlightBorderOffsetPx", defaultJson, StringComparison.Ordinal);
        Assert.DoesNotContain("borderPlacement", defaultJson, StringComparison.Ordinal);
        Assert.DoesNotContain("borderOffsetPx", defaultJson, StringComparison.Ordinal);
        Assert.DoesNotContain("targetIds", defaultJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"rect\"", defaultJson, StringComparison.Ordinal);

        var theme = new AnnotationTheme { HighlightBorderPlacement = HighlightBorderPlacement.Outside, HighlightBorderOffsetPx = 3.5 };
        var extendedJson = shot.Annotate(theme)
            .Highlight(
                AnnotationTarget.Union("token", "save"),
                new HighlightOptions(Spotlight: true, BorderPlacement: HighlightBorderPlacement.Inside, BorderOffsetPx: 2.0)
            )
            .Arrow(AnnotationTarget.FromRect(new ScreenshotRect(10, 20, 40, 30)), AnnotationTarget.Union("save", "token"), "Next")
            .ToSidecarJson();

        Assert.Contains("\"highlightBorderPlacement\": \"outside\"", extendedJson, StringComparison.Ordinal);
        Assert.Contains("\"borderPlacement\": \"inside\"", extendedJson, StringComparison.Ordinal);

        var parsed = SidecarJson.Deserialize(extendedJson);
        Assert.Equal(1, parsed.V);
        Assert.Equal(HighlightBorderPlacement.Outside, parsed.Theme.HighlightBorderPlacement);
        Assert.Equal(3.5, parsed.Theme.HighlightBorderOffsetPx);
        Assert.Equal(["token", "save"], parsed.Annotations[0].TargetIds);
        Assert.Equal("inside", parsed.Annotations[0].BorderPlacement);
        Assert.Equal(2.0, parsed.Annotations[0].BorderOffsetPx);
        Assert.Equal(new ScreenshotRect(10, 20, 40, 30), parsed.Annotations[1].FromRect);
        Assert.Equal(["save", "token"], parsed.Annotations[1].ToTargetIds);

        string[] invalidPayloads =
        [
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"theme":{"highlightBorderPlacement":"outer"}}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"theme":{"highlightBorderPlacement":"Outside"}}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"theme":{"highlightBorderPlacement":1}}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"theme":{"highlightBorderOffsetPx":-1}}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"highlight","targetId":"a","borderPlacement":"outer"}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"highlight","targetId":"a","borderOffsetPx":-0.5}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"highlight","rect":{"x":-1,"y":0,"width":10,"height":10}}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"arrow","fromRect":{"x":0,"y":0,"width":0,"height":10},"toTargetId":"a"}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"arrow","fromTargetId":"a","toRect":{"x":0,"y":0,"width":10,"height":0}}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"callout","targetId":"a","label":"x","borderPlacement":"outside"}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"callout","targetId":"a","label":"x","borderOffsetPx":1.0}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"badge","targetId":"a","step":1,"borderPlacement":"inside"}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"badge","targetId":"a","label":"1-a","borderOffsetPx":0.0}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"arrow","fromTargetId":"a","toTargetId":"b","borderPlacement":"center"}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"arrow","fromTargetId":"a","toTargetId":"b","borderOffsetPx":2.0}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"redact","targetId":"a","borderPlacement":"outside"}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"redact","targetId":"a","borderOffsetPx":1.0}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"highlight","targetId":"a","calloutStyle":"speech"}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"badge","targetId":"a","step":1,"calloutStyle":"tag"}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"arrow","fromTargetId":"a","toTargetId":"b","calloutStyle":"plain"}]}""",
            """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"annotations":[{"type":"redact","targetId":"a","calloutStyle":"leader"}]}""",
        ];

        foreach (var bad in invalidPayloads)
        {
            Assert.Throws<InvalidDataException>(() => SidecarJson.Deserialize(bad));
        }
    }

    /// <summary>
    /// ComputeLayout places badges and callouts strictly without colliding with leaf obstacles, explicit Avoid rects, highlights, redacts, arrow corridors, or each other.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 420x280 screenshot with target bounds ("src", "dst"), leaf UI obstacles flanking the top and right of "dst", and an explicit Avoid rect
    /// - Annotations combining highlight, redact, arrow, two badges, and two callouts under default AnnotationLayoutMode.Strict
    ///
    /// Steps:
    /// - Call CalloutLayoutEngine.ComputeLayout and AnnotatedScreenshot.ToSvg
    /// - Verify every placed badge and callout stays inside canvas bounds and has zero overlap with every obstacle and arrow corridor
    ///
    /// Expected:
    /// - Both badges and both callouts are placed inside [0, 420] x [0, 280]
    /// - Zero overlap with leaf obstacles, explicit Avoid rects, targets, highlight outer footprints, redacts, arrow corridors, and each other
    /// - Rendered SVG parses cleanly and places circles and callout rects at the exact coordinates from ComputeLayout
    /// </remarks>
    [Fact]
    public void ComputeLayout_StrictMode_AvoidsLeafObstaclesAvoidRectsHighlightsArrowsAndPlacedAnnotations()
    {
        var leafTop = new ScreenshotElementBounds
        {
            AutomationId = "LeafTop",
            X = 180,
            Y = 70,
            Width = 140,
            Height = 40,
        };
        var leafRight = new ScreenshotElementBounds
        {
            AutomationId = "LeafRight",
            X = 320,
            Y = 120,
            Width = 90,
            Height = 70,
        };
        var avoidRect = new ScreenshotRect(40, 210, 120, 40);

        var shot = new Screenshot(
            "png",
            420,
            280,
            MinimalPng,
            pixelWidth: 420,
            pixelHeight: 280,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "src",
                    AutomationId = "SrcBox",
                    X = 40,
                    Y = 40,
                    Width = 80,
                    Height = 32,
                },
                new ScreenshotElementBounds
                {
                    Id = "dst",
                    AutomationId = "DstButton",
                    X = 210,
                    Y = 140,
                    Width = 90,
                    Height = 36,
                },
            ],
            obstacles: [leafTop, leafRight]
        );

        var annotated = shot.Annotate()
            .Avoid(avoidRect)
            .Redact("src", RedactionMode.Solid)
            .Highlight("dst")
            .Arrow("src", "dst", "Flow")
            .NumberedStep("src", 1)
            .NumberedStep("dst", 2)
            .Callout("src", "Token", CalloutPlacement.Auto)
            .Callout("dst", "Save item", CalloutPlacement.Auto)
            .Build();

        Assert.Equal(AnnotationLayoutMode.Strict, annotated.LayoutMode);
        var plan = CalloutLayoutEngine.ComputeLayout(annotated);
        Assert.Equal(2, plan.Badges.Count);
        Assert.Equal(2, plan.Callouts.Count);

        var highlightOuter = CalloutLayoutEngine.ComputeHighlightOuterFootprint(new PixelRect(210, 140, 90, 36), annotated.Theme.StrokeWidth);
        PixelRect[] staticObstacles =
        [
            new(leafTop.X, leafTop.Y, leafTop.Width, leafTop.Height),
            new(leafRight.X, leafRight.Y, leafRight.Width, leafRight.Height),
            new(avoidRect.X, avoidRect.Y, avoidRect.Width, avoidRect.Height),
            new(40, 40, 80, 32),
            new(210, 140, 90, 36),
            highlightOuter,
        ];

        var placed = new List<PixelRect>();
        foreach (var badge in plan.Badges.Values)
        {
            Assert.InRange(badge.Bounds.X, 0, 420 - badge.Bounds.Width);
            Assert.InRange(badge.Bounds.Y, 0, 280 - badge.Bounds.Height);
            foreach (var obs in staticObstacles)
            {
                Assert.Equal(0, badge.Bounds.OverlapArea(obs));
            }

            Assert.False(CalloutLayoutEngine.IntersectsSegmentCorridor(badge.Bounds, 80, 56, 255, 158, 3.5));
            foreach (var prev in placed)
            {
                Assert.Equal(0, badge.Bounds.OverlapArea(prev));
            }

            placed.Add(badge.Bounds);
        }

        foreach (var callout in plan.Callouts.Values)
        {
            Assert.InRange(callout.Bubble.X, 0, 420 - callout.Bubble.Width);
            Assert.InRange(callout.Bubble.Y, 0, 280 - callout.Bubble.Height);
            foreach (var obs in staticObstacles)
            {
                Assert.Equal(0, callout.Bubble.OverlapArea(obs));
            }

            Assert.False(CalloutLayoutEngine.IntersectsSegmentCorridor(callout.Bubble, 80, 56, 255, 158, 3.5));
            foreach (var prev in placed)
            {
                Assert.Equal(0, callout.Bubble.OverlapArea(prev));
            }

            placed.Add(callout.Bubble);
        }

        // Verify SVG uses the exact layout computed by CalloutLayoutEngine.ComputeLayout.
        var svg = annotated.ToSvg();
        XNamespace svgNs = "http://www.w3.org/2000/svg";
        var doc = XDocument.Parse(svg);
        var calloutRects = doc.Descendants(svgNs + "rect").Where(e => e.Attribute("data-graft-annotation")?.Value == "callout").ToList();
        Assert.Equal(2, calloutRects.Count);
        var expectedCallouts = plan.Callouts.OrderBy(kv => kv.Key).Select(kv => kv.Value.Bubble).ToList();
        for (var i = 0; i < expectedCallouts.Count; i++)
        {
            var actualX = double.Parse(calloutRects[i].Attribute("x")!.Value, CultureInfo.InvariantCulture);
            var actualY = double.Parse(calloutRects[i].Attribute("y")!.Value, CultureInfo.InvariantCulture);
            Assert.InRange(Math.Abs(actualX - expectedCallouts[i].X), 0, 0.02);
            Assert.InRange(Math.Abs(actualY - expectedCallouts[i].Y), 0, 0.02);
        }
    }

    /// <summary>
    /// ComputeLayout uses exact inflated segment-vs-AABB intersection for arrow corridors rather than a coarse diagonal bounding box.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Diagonal arrow from (20, 20) to (220, 220) with corridor half-width 4px
    /// - One rectangle sitting off-diagonal inside the arrow's AABB at (140, 20, 60, 32) and another crossing the diagonal at (100, 100, 40, 32)
    ///
    /// Steps:
    /// - Call CalloutLayoutEngine.IntersectsSegmentCorridor on both rectangles
    ///
    /// Expected:
    /// - Off-diagonal rectangle returns false (not blocked by a coarse diagonal AABB)
    /// - Diagonal-crossing rectangle returns true
    /// </remarks>
    [Fact]
    public void IntersectsSegmentCorridor_DiagonalArrow_AllowsOffDiagonalAndBlocksShaft()
    {
        var offDiagonal = new PixelRect(140, 20, 60, 32);
        var onShaft = new PixelRect(100, 100, 40, 32);

        Assert.False(CalloutLayoutEngine.IntersectsSegmentCorridor(offDiagonal, 20, 20, 220, 220, 4.0));
        Assert.True(CalloutLayoutEngine.IntersectsSegmentCorridor(onShaft, 20, 20, 220, 220, 4.0));
    }

    /// <summary>
    /// Strict layout mode throws AnnotationLayoutException with diagnostic properties when crowded, leaves no file on SaveSvgAsync, and BestEffort opts out cleanly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 160x100 cramped screenshot with a target near the center and blocking leaf obstacles covering remaining space
    /// - Explicit Top placement that cannot fit without colliding or clipping
    ///
    /// Steps:
    /// - Call ToSvg and SaveSvgAsync under default Strict mode
    /// - Call PlaceCallout 8-argument overload with Strict and BestEffort
    /// - Rebuild with WithLayoutMode(AnnotationLayoutMode.BestEffort) and call ToSvg and ToSidecarJson
    ///
    /// Expected:
    /// - Strict mode throws AnnotationLayoutException populated with AnnotationIndex, AnnotationType, TargetId, Label, CanvasBounds, and BlockingObstacles
    /// - SaveSvgAsync creates neither output file nor parent directory on failure
    /// - BestEffort succeeds and serializes "layoutMode": "bestEffort" in sidecar JSON while Strict omits layoutMode
    /// </remarks>
    [Fact]
    public async Task StrictLayoutFailure_ThrowsAnnotationLayoutExceptionWithDiagnostics_AndBestEffortSucceeds()
    {
        var blocker = new ScreenshotElementBounds
        {
            AutomationId = "FullBlocker",
            X = 0,
            Y = 0,
            Width = 160,
            Height = 100,
        };
        var shot = new Screenshot(
            "png",
            160,
            100,
            MinimalPng,
            pixelWidth: 160,
            pixelHeight: 100,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "btn",
                    AutomationId = "SaveBtn",
                    X = 50,
                    Y = 30,
                    Width = 60,
                    Height = 30,
                },
            ],
            obstacles: [blocker]
        );

        var strictDoc = shot.Annotate().Callout("btn", "Save changes", CalloutPlacement.Top).Build();
        var ex = Assert.Throws<AnnotationLayoutException>(() => strictDoc.ToSvg());
        Assert.Equal(0, ex.AnnotationIndex);
        Assert.Equal(AnnotationSpec.CalloutType, ex.AnnotationType);
        Assert.Equal("btn", ex.TargetId);
        Assert.Equal("Save changes", ex.Label);
        Assert.Equal(new PixelRect(0, 0, 160, 100), ex.CanvasBounds);
        Assert.NotEmpty(ex.BlockingObstacles);
        Assert.Contains("BestEffort", ex.Message, StringComparison.Ordinal);

        // SaveSvgAsync must not write files or create directories when Strict layout fails.
        var tempDir = Path.Combine(Path.GetTempPath(), "graft-strict-fail-" + Guid.NewGuid().ToString("N"));
        var svgPath = Path.Combine(tempDir, "nested", "fail.svg");
        await Assert.ThrowsAsync<AnnotationLayoutException>(() => strictDoc.SaveSvgAsync(svgPath));
        Assert.False(File.Exists(svgPath));
        Assert.False(Directory.Exists(tempDir));

        // 8-arg PlaceCallout overload enforces Strict and permits BestEffort.
        var target = new PixelRect(50, 30, 60, 30);
        PixelRect[] blockingRects = [new PixelRect(0, 0, 160, 100)];
        Assert.Throws<AnnotationLayoutException>(() =>
            CalloutLayoutEngine.PlaceCallout(target, "Save changes", CalloutPlacement.Auto, 160, 100, blockingRects, [], AnnotationLayoutMode.Strict)
        );
        var bestEffortPlacement = CalloutLayoutEngine.PlaceCallout(
            target,
            "Save changes",
            CalloutPlacement.Auto,
            160,
            100,
            blockingRects,
            [],
            AnnotationLayoutMode.BestEffort
        );
        Assert.InRange(bestEffortPlacement.Bubble.X, 0, 160 - bestEffortPlacement.Bubble.Width);

        // BestEffort opt-out renders SVG and records layoutMode in sidecar JSON; Strict omits layoutMode.
        var bestEffortDoc = shot.Annotate()
            .WithLayoutMode(AnnotationLayoutMode.BestEffort)
            .Callout("btn", "Save changes", CalloutPlacement.Top)
            .Build();
        Assert.Equal("svg", XDocument.Parse(bestEffortDoc.ToSvg()).Root?.Name.LocalName);
        var bestEffortSidecarJson = bestEffortDoc.ToSidecarJson();
        Assert.Contains("\"layoutMode\": \"bestEffort\"", bestEffortSidecarJson, StringComparison.Ordinal);
        var parsedBestEffort = SidecarJson.Deserialize(bestEffortSidecarJson);
        Assert.Equal("bestEffort", parsedBestEffort.LayoutMode);

        var strictSidecarJson = strictDoc.ToSidecarJson();
        Assert.DoesNotContain("\"layoutMode\"", strictSidecarJson, StringComparison.Ordinal);

        // Invalid sidecar layoutMode is rejected.
        Assert.Throws<InvalidDataException>(() =>
            SidecarJson.Deserialize("""{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10},"layoutMode":"loose"}""")
        );

        // Badge strict failure also throws AnnotationLayoutException with AnnotationType="badge".
        var badgeDoc = shot.Annotate().NumberedStep("btn", 1).Build();
        var badgeEx = Assert.Throws<AnnotationLayoutException>(() => badgeDoc.ToSvg());
        Assert.Equal(AnnotationSpec.BadgeType, badgeEx.AnnotationType);
        Assert.Equal("btn", badgeEx.TargetId);
        Assert.Equal("1", badgeEx.Label);
    }

    /// <summary>
    /// ComputeLayout terminates promptly with finite in-bounds placements for overflowing integer element bounds.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 320x200 screenshot with targets at (int.MaxValue, 0, int.MaxValue, 40) and (20, int.MaxValue, 80, int.MaxValue)
    /// - Variants with and without a full-canvas blocking obstacle
    ///
    /// Steps:
    /// - Call CalloutLayoutEngine.ComputeLayout with badges and callouts under Strict and BestEffort modes
    /// - Call ComputeLayout on the fully blocked screenshot under Strict and BestEffort modes
    ///
    /// Expected:
    /// - Unblocked Strict and BestEffort runs return finite badge and callout rectangles inside [0, 320] x [0, 200]
    /// - Blocked Strict run throws AnnotationLayoutException without stalling or exhausting memory
    /// - Blocked BestEffort run returns finite rectangles inside [0, 320] x [0, 200]
    /// </remarks>
    [Fact]
    public void ComputeLayout_OverflowingIntBounds_CompletesWithValidFinitePlacements()
    {
        var shot = new Screenshot(
            "png",
            320,
            200,
            MinimalPng,
            pixelWidth: 320,
            pixelHeight: 200,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "overflow-x",
                    X = int.MaxValue,
                    Y = 0,
                    Width = int.MaxValue,
                    Height = 40,
                },
                new ScreenshotElementBounds
                {
                    Id = "overflow-y",
                    X = 20,
                    Y = int.MaxValue,
                    Width = 80,
                    Height = int.MaxValue,
                },
            ]
        );

        foreach (var mode in new[] { AnnotationLayoutMode.Strict, AnnotationLayoutMode.BestEffort })
        {
            var doc = shot.Annotate()
                .WithLayoutMode(mode)
                .NumberedStep("overflow-x", 1)
                .NumberedStep("overflow-y", 2)
                .Callout("overflow-x", "X", CalloutPlacement.Auto)
                .Callout("overflow-x", "XB", CalloutPlacement.Bottom)
                .Callout("overflow-y", "Y", CalloutPlacement.Right)
                .Build();

            var plan = CalloutLayoutEngine.ComputeLayout(doc);
            Assert.Equal(2, plan.Badges.Count);
            Assert.Equal(3, plan.Callouts.Count);
            foreach (var badge in plan.Badges.Values)
            {
                AssertFiniteInBounds(badge.Bounds, 320, 200);
            }

            foreach (var callout in plan.Callouts.Values)
            {
                AssertFiniteInBounds(callout.Bubble, 320, 200);
            }
        }

        var blockedShot = new Screenshot(
            "png",
            320,
            200,
            MinimalPng,
            pixelWidth: 320,
            pixelHeight: 200,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "overflow-x",
                    X = int.MaxValue,
                    Y = 0,
                    Width = int.MaxValue,
                    Height = 40,
                },
            ],
            obstacles:
            [
                new ScreenshotElementBounds
                {
                    AutomationId = "FullBlocker",
                    X = 0,
                    Y = 0,
                    Width = 320,
                    Height = 200,
                },
            ]
        );

        var strictBlocked = blockedShot.Annotate().Callout("overflow-x", "X", CalloutPlacement.Auto).Build();
        Assert.Throws<AnnotationLayoutException>(() => CalloutLayoutEngine.ComputeLayout(strictBlocked));

        var bestEffortBlocked = blockedShot
            .Annotate()
            .WithLayoutMode(AnnotationLayoutMode.BestEffort)
            .Callout("overflow-x", "X", CalloutPlacement.Auto)
            .Build();
        var fallbackPlan = CalloutLayoutEngine.ComputeLayout(bestEffortBlocked);
        AssertFiniteInBounds(Assert.Single(fallbackPlan.Callouts.Values).Bubble, 320, 200);
    }

    /// <summary>
    /// PlaceCallout 8-argument overload terminates promptly for extreme finite coordinates under Strict and BestEffort modes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Extreme finite PixelRect targets spanning 1e308, -1e308, double.MaxValue, and single-axis extreme cases
    /// - All CalloutPlacement values (Auto, Top, Bottom, Left, Right)
    /// - Image size 100x100 with and without a full-canvas obstacle
    ///
    /// Steps:
    /// - Call the 8-argument CalloutLayoutEngine.PlaceCallout overload with Strict and BestEffort modes
    ///
    /// Expected:
    /// - Every call completes without hanging, overflowing into an infinite loop, or exhausting memory
    /// - BestEffort always returns a concrete side and a finite bubble within [0, 100] x [0, 100]
    /// - Strict either returns a finite bubble within [0, 100] x [0, 100] or throws AnnotationLayoutException when blocked or constrained
    /// </remarks>
    [Theory]
    [InlineData(1e308, 1e308, 1e308, 1e308)]
    [InlineData(-1e308, -1e308, 1e308, 1e308)]
    [InlineData(double.MaxValue, double.MaxValue, double.MaxValue, double.MaxValue)]
    [InlineData(1e308, 100, 1e308, 40)]
    [InlineData(100, 1e308, 80, 1e308)]
    public void PlaceCallout_ExtremeFiniteCoordinates_CompletesWithoutHangOrOverflow(double x, double y, double width, double height)
    {
        var target = new PixelRect(x, y, width, height);
        PixelRect[] fullBlocker = [new PixelRect(0, 0, 100, 100)];
        CalloutPlacement[] placements =
        [
            CalloutPlacement.Auto,
            CalloutPlacement.Top,
            CalloutPlacement.Bottom,
            CalloutPlacement.Left,
            CalloutPlacement.Right,
        ];

        foreach (var placement in placements)
        {
            var bestEffort = CalloutLayoutEngine.PlaceCallout(target, "Hi", placement, 100, 100, [], [], AnnotationLayoutMode.BestEffort);
            Assert.NotEqual(CalloutPlacement.Auto, bestEffort.Side);
            AssertFiniteInBounds(bestEffort.Bubble, 100, 100);

            var bestEffortBlocked = CalloutLayoutEngine.PlaceCallout(
                target,
                "Hi",
                placement,
                100,
                100,
                fullBlocker,
                [],
                AnnotationLayoutMode.BestEffort
            );
            Assert.NotEqual(CalloutPlacement.Auto, bestEffortBlocked.Side);
            AssertFiniteInBounds(bestEffortBlocked.Bubble, 100, 100);

            Assert.Throws<AnnotationLayoutException>(() =>
                CalloutLayoutEngine.PlaceCallout(target, "Hi", placement, 100, 100, fullBlocker, [], AnnotationLayoutMode.Strict)
            );

            try
            {
                var strict = CalloutLayoutEngine.PlaceCallout(target, "Hi", placement, 100, 100, [], [], AnnotationLayoutMode.Strict);
                Assert.NotEqual(CalloutPlacement.Auto, strict.Side);
                AssertFiniteInBounds(strict.Bubble, 100, 100);
            }
            catch (AnnotationLayoutException)
            {
                // Valid strict outcome when the requested side cannot fit on the canvas.
            }
        }
    }

    /// <summary>
    /// ComputeLayout under Strict mode avoids Outside and offset Center highlight outer footprints,
    /// multi-target union annotations, explicit pixel rect annotations, and explicit fromRect/toRect arrow endpoints.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 420x280 screenshot with bounds "a" (40, 80, 50, 30), "b" (100, 90, 50, 30), and "outsideHl" (220, 80, 80, 40)
    /// - Theme with StrokeWidth=6 and CornerRadius=4
    /// - Annotations:
    ///   - Highlight on "outsideHl" with Outside placement and BorderOffsetPx=8
    ///   - Callout and badge targeting "outsideHl"
    ///   - Highlight on explicit rect (220, 170, 80, 40) with Center placement and BorderOffsetPx=6
    ///   - Callout targeting the same explicit rect (220, 170, 80, 40)
    ///   - Highlight and badge targeting union ["a", "b"]
    ///   - Arrow from union ["a", "b"] to explicit rect (340, 170, 40, 30)
    ///
    /// Steps:
    /// - Call CalloutLayoutEngine.ComputeLayout under default AnnotationLayoutMode.Strict
    /// - Render SVG and verify every placed badge/callout avoids all highlight outer footprints, union bounds, explicit rects, and arrow corridors
    /// - Build a cramped canvas where only an Outside highlight border expands into the available space and confirm Strict throws AnnotationLayoutException
    ///
    /// Expected:
    /// - ComputeLayout succeeds without crashing on union or explicit-rect annotations
    /// - Callout and badge on "outsideHl" have zero overlap with HighlightGeometry Outside outer footprint
    /// - Callout on explicit rect has zero overlap with offset Center highlight outer footprint
    /// - Badge on union ["a", "b"] has zero overlap with union outer footprint and arrow endpoints
    /// - Cramped Outside highlight triggers AnnotationLayoutException with formatted targetId diagnostics
    /// </remarks>
    [Fact]
    public void ComputeLayout_StrictMode_AvoidsOutsideAndOffsetCenterHighlightsUnionAndExplicitRects()
    {
        var shot = new Screenshot(
            "png",
            420,
            280,
            MinimalPng,
            pixelWidth: 420,
            pixelHeight: 280,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "a",
                    AutomationId = "ItemA",
                    X = 40,
                    Y = 80,
                    Width = 50,
                    Height = 30,
                },
                new ScreenshotElementBounds
                {
                    Id = "b",
                    AutomationId = "ItemB",
                    X = 100,
                    Y = 90,
                    Width = 50,
                    Height = 30,
                },
                new ScreenshotElementBounds
                {
                    Id = "outsideHl",
                    AutomationId = "OutsideTarget",
                    X = 220,
                    Y = 80,
                    Width = 80,
                    Height = 40,
                },
            ]
        );

        var theme = new AnnotationTheme { StrokeWidth = 6, CornerRadius = 4 };
        var explicitRect = new ScreenshotRect(220, 170, 80, 40);
        var arrowToRect = new ScreenshotRect(340, 170, 40, 30);

        var annotated = shot.Annotate(theme)
            .Highlight("outsideHl", new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Outside, BorderOffsetPx: 8))
            .Callout("outsideHl", "Outside", CalloutPlacement.Top)
            .NumberedStep("outsideHl", 1)
            .Highlight(
                AnnotationTarget.FromRect(explicitRect),
                new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Center, BorderOffsetPx: 6)
            )
            .Callout(AnnotationTarget.FromRect(explicitRect), "Rect", CalloutPlacement.Bottom)
            .Highlight(AnnotationTarget.Union("a", "b"), new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Outside, BorderOffsetPx: 4))
            .NumberedStep(AnnotationTarget.Union("a", "b"), 2)
            .Arrow(AnnotationTarget.Union("a", "b"), AnnotationTarget.FromRect(arrowToRect))
            .Build();

        var plan = CalloutLayoutEngine.ComputeLayout(annotated);
        Assert.Equal(2, plan.Callouts.Count);
        Assert.Equal(2, plan.Badges.Count);

        var outsideOuter = CalloutLayoutEngine.ComputeHighlightOuterFootprint(
            new PixelRect(220, 80, 80, 40),
            strokeWidth: 6,
            cornerRadius: 4,
            HighlightBorderPlacement.Outside,
            borderOffsetPx: 8
        );
        var offsetCenterOuter = CalloutLayoutEngine.ComputeHighlightOuterFootprint(
            new PixelRect(220, 170, 80, 40),
            strokeWidth: 6,
            cornerRadius: 4,
            HighlightBorderPlacement.Center,
            borderOffsetPx: 6
        );
        var unionOuter = CalloutLayoutEngine.ComputeHighlightOuterFootprint(
            new PixelRect(40, 80, 110, 40),
            strokeWidth: 6,
            cornerRadius: 4,
            HighlightBorderPlacement.Outside,
            borderOffsetPx: 4
        );
        var arrowToPixelRect = new PixelRect(arrowToRect.X, arrowToRect.Y, arrowToRect.Width, arrowToRect.Height);

        PixelRect[] allProtected = [outsideOuter, offsetCenterOuter, unionOuter, arrowToPixelRect];

        foreach (var callout in plan.Callouts.Values)
        {
            AssertFiniteInBounds(callout.Bubble, 420, 280);
            foreach (var rect in allProtected)
            {
                Assert.Equal(0, callout.Bubble.OverlapArea(rect));
            }
        }

        foreach (var badge in plan.Badges.Values)
        {
            AssertFiniteInBounds(badge.Bounds, 420, 280);
            foreach (var rect in allProtected)
            {
                Assert.Equal(0, badge.Bounds.OverlapArea(rect));
            }
        }

        // Verify the callout anchor on "outsideHl" rests on the Outside highlight border, not the inner target box.
        Assert.Equal(outsideOuter.Y, plan.Callouts[1].AnchorY, precision: 3);

        // Verify SVG renders cleanly from the unified layout plan.
        var svg = annotated.ToSvg();
        Assert.Contains("data-graft-annotation=\"callout\"", svg, StringComparison.Ordinal);

        // Cramped canvas: a callout with Placement=Top fits above (20, 48, 60, 24) with Center/0px border,
        // but fails under Strict when Outside placement + offset pushes the anchor upward leaving < bubble height.
        var crampedShot = new Screenshot(
            "png",
            120,
            100,
            MinimalPng,
            pixelWidth: 120,
            pixelHeight: 100,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "btn",
                    X = 20,
                    Y = 48,
                    Width = 60,
                    Height = 24,
                },
            ]
        );
        var crampedRect = new ScreenshotRect(20, 48, 60, 24);
        var crampedDoc = crampedShot
            .Annotate(new AnnotationTheme { StrokeWidth = 4 })
            .Highlight(
                AnnotationTarget.FromRect(crampedRect),
                new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Outside, BorderOffsetPx: 12)
            )
            .Callout(AnnotationTarget.FromRect(crampedRect), "Top", CalloutPlacement.Top)
            .Build();

        var ex = Assert.Throws<AnnotationLayoutException>(() => CalloutLayoutEngine.ComputeLayout(crampedDoc));
        Assert.Equal("20,48,60,24", ex.TargetId);
    }

    private static void AssertFiniteInBounds(PixelRect rect, int canvasWidth, int canvasHeight)
    {
        Assert.True(double.IsFinite(rect.X), $"Expected finite X, got {rect.X}.");
        Assert.True(double.IsFinite(rect.Y), $"Expected finite Y, got {rect.Y}.");
        Assert.True(double.IsFinite(rect.Width) && rect.Width > 0, $"Expected finite positive Width, got {rect.Width}.");
        Assert.True(double.IsFinite(rect.Height) && rect.Height > 0, $"Expected finite positive Height, got {rect.Height}.");
        Assert.InRange(rect.X, 0, canvasWidth - rect.Width);
        Assert.InRange(rect.Y, 0, canvasHeight - rect.Height);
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

    private sealed class StubRenderer(byte[] bytes) : IAnnotationRenderer
    {
        public AnnotatedScreenshot? LastDocument { get; private set; }

        public byte[] RenderPng(AnnotatedScreenshot document)
        {
            LastDocument = document;
            return bytes;
        }
    }
}
