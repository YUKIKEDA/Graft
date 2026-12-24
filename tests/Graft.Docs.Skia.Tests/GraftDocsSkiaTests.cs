using System.Globalization;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Docs;
using Graft.Protocol.Messages;
using SkiaSharp;

namespace Graft.Docs.Skia.Tests;

public sealed class GraftDocsSkiaTests
{
    /// <summary>
    /// RenderPng outputs a valid PNG with exact dimensions and destructively overwrites redacted pixels for Solid, Blur, and Pixelate modes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 320x200 synthetic PNG containing alternating high-contrast black and white vertical 1px stripes inside the secret box
    ///
    /// Steps:
    /// - Render separate baked PNGs for RedactionMode.Solid, RedactionMode.Pixelate, and RedactionMode.Blur
    /// - Decode each output PNG and inspect pixel values inside and outside the redacted region
    ///
    /// Expected:
    /// - Output PNG dimensions remain 320x200
    /// - Solid redaction produces a single uniform opaque color with zero stripe contrast
    /// - Pixelate and Blur redactions eliminate the original alternating black/white 1px stripe pattern
    /// - Pixels outside the redacted region remain unchanged
    /// </remarks>
    [Theory]
    [InlineData(RedactionMode.Solid)]
    [InlineData(RedactionMode.Pixelate)]
    [InlineData(RedactionMode.Blur)]
    public void RenderPng_RedactionModes_IrreversiblyOverwriteSecretPixels(RedactionMode mode)
    {
        var shot = CreateStripedSecretScreenshot();
        var renderer = new SkiaAnnotationRenderer();

        var annotated = shot.Annotate().Redact("secret", mode).Build();
        var bakedBytes = renderer.RenderPng(annotated);

        using var decoded = SKBitmap.Decode(bakedBytes);
        Assert.NotNull(decoded);
        Assert.Equal(320, decoded.Width);
        Assert.Equal(200, decoded.Height);

        // Inside the redacted stripe region, adjacent 1px pixels must no longer alternate 0 vs 255.
        var maxAdjacentDelta = 0;
        for (var x = 40; x < 160; x++)
        {
            var p1 = decoded.GetPixel(x, 60);
            var p2 = decoded.GetPixel(x + 1, 60);
            maxAdjacentDelta = Math.Max(maxAdjacentDelta, Math.Abs(p1.Red - p2.Red));
        }

        if (mode == RedactionMode.Solid)
        {
            Assert.Equal(0, maxAdjacentDelta);
            Assert.Equal(255, decoded.GetPixel(80, 60).Alpha);
        }
        else
        {
            Assert.True(maxAdjacentDelta < 180, $"Expected redacted stripe contrast to collapse for {mode}, got delta={maxAdjacentDelta}.");
        }

        // Background outside the redacted region stays solid light gray (#F1F5F9).
        var outside = decoded.GetPixel(10, 10);
        Assert.Equal(241, outside.Red);
        Assert.Equal(245, outside.Green);
        Assert.Equal(249, outside.Blue);
    }

    /// <summary>
    /// RenderPng draws spotlight highlights, arrows, numbered badges, and CJK callout text using custom theme tokens.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 320x200 screenshot with save and next bounds
    /// - Custom AnnotationTheme with bright red accent (#FF0000)
    ///
    /// Steps:
    /// - Render baked PNG with highlight (spotlight), arrow, numbered step badge, and Japanese callout text
    /// - Save baked PNG and sidecar JSON to a temp directory
    ///
    /// Expected:
    /// - Output PNG dimensions match input 320x200
    /// - Highlight border contains accent-colored pixels
    /// - Both PNG and v:1 sidecar JSON files are written to disk
    /// </remarks>
    [Fact]
    public async Task RenderPng_WithThemeAndCjkCallout_WritesBakedPngAndSidecar()
    {
        var shot = CreateStripedSecretScreenshot();
        var theme = new AnnotationTheme { AccentColor = "#FF0000", StrokeWidth = 4 };
        var renderer = new SkiaAnnotationRenderer();

        // Deliberate non-ASCII Japanese label to exercise CJK glyph fallback in SkiaSharp.
        const string cjkLabel = "保存して次へ";

        var annotated = shot.Annotate(theme, imagePath: "baked.png")
            .Highlight("save", spotlight: true)
            .NumberedStep("save", 1)
            .Arrow("secret", "save", "Flow")
            .Callout("save", cjkLabel, CalloutPlacement.Top)
            .Build();

        var dir = Path.Combine(Path.GetTempPath(), "graft-docs-skia-tests", Guid.NewGuid().ToString("N"));
        var pngPath = Path.Combine(dir, "baked.png");
        var sidecarPath = Path.Combine(dir, "baked.graft.json");

        try
        {
            await annotated.SaveBakedPngAsync(renderer, pngPath, sidecarPath);
            Assert.True(File.Exists(pngPath));
            Assert.True(File.Exists(sidecarPath));

            using var decoded = SKBitmap.Decode(await File.ReadAllBytesAsync(pngPath));
            Assert.NotNull(decoded);
            Assert.Equal(320, decoded.Width);
            Assert.Equal(200, decoded.Height);

            var borderPixel = decoded.GetPixel(240, 140);
            Assert.True(borderPixel.Red > 200 && borderPixel.Blue < 50, $"Expected red accent border, got {borderPixel}.");

            var sidecar = await SidecarJson.ReadAsync(sidecarPath);
            Assert.Equal(1, sidecar.V);
            Assert.Equal("baked.png", sidecar.Image.Path);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// RenderPng clamps overflowing rectangle bounds using 64-bit arithmetic for redactions, highlights, and spotlight masks, and skips empty bounds.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 320x200 PNG containing a solid red rectangle at (100, 50, 220, 40)
    /// - Target bounds with Width=int.MaxValue, Height=40, plus empty and out-of-bounds targets
    ///
    /// Steps:
    /// - Render baked PNG with Solid redaction on the overflowing target
    /// - Render baked PNG with Highlight (spotlight) on the overflowing target and empty/offscreen targets
    ///
    /// Expected:
    /// - Redacted pixels at (120, 70) and (319, 89) are overwritten with opaque redaction color (#0F172A)
    /// - Background pixel (10, 10) remains unchanged
    /// - Overflowing spotlight highlight renders without throwing and keeps (120, 70) bright red inside the cutout while dimming (10, 10)
    /// </remarks>
    [Fact]
    public void RenderPng_OverflowingAndEmptyBounds_ClampsWith64BitArithmetic()
    {
        var pngBytes = CreateSolidRectPng(320, 200, new SKRectI(100, 50, 320, 90), new SKColor(255, 0, 0, 255));
        var boundsShot = new Screenshot(
            "png",
            320,
            200,
            pngBytes,
            pixelWidth: 320,
            pixelHeight: 200,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "overflow",
                    X = 100,
                    Y = 50,
                    Width = int.MaxValue,
                    Height = 40,
                },
                new ScreenshotElementBounds
                {
                    Id = "empty",
                    X = 10,
                    Y = 10,
                    Width = 0,
                    Height = 20,
                },
                new ScreenshotElementBounds
                {
                    Id = "outside",
                    X = -50,
                    Y = -50,
                    Width = 20,
                    Height = 20,
                },
                new ScreenshotElementBounds
                {
                    Id = "far",
                    X = int.MaxValue,
                    Y = 0,
                    Width = int.MaxValue,
                    Height = 40,
                },
            ]
        );
        var renderer = new SkiaAnnotationRenderer();

        var redacted = boundsShot
            .Annotate()
            .Redact("overflow", RedactionMode.Solid)
            .Redact("empty", RedactionMode.Solid)
            .Redact("outside", RedactionMode.Solid)
            .Redact("far", RedactionMode.Solid)
            .Build();
        using var redactedBitmap = SKBitmap.Decode(renderer.RenderPng(redacted));
        Assert.NotNull(redactedBitmap);
        Assert.Equal(new SKColor(15, 23, 42, 255), redactedBitmap.GetPixel(120, 70));
        Assert.Equal(new SKColor(15, 23, 42, 255), redactedBitmap.GetPixel(319, 89));
        Assert.Equal(new SKColor(241, 245, 249, 255), redactedBitmap.GetPixel(10, 10));

        var highlighted = boundsShot
            .Annotate()
            .Highlight("overflow", spotlight: true)
            .Highlight("empty", spotlight: true)
            .Highlight("outside", spotlight: true)
            .Highlight("far", spotlight: true)
            .Build();
        using var highlightedBitmap = SKBitmap.Decode(renderer.RenderPng(highlighted));
        Assert.NotNull(highlightedBitmap);
        Assert.Equal(new SKColor(255, 0, 0, 255), highlightedBitmap.GetPixel(120, 70));
        Assert.True(highlightedBitmap.GetPixel(10, 10).Red < 200, "Expected spotlight mask to dim pixels outside the clamped cutout.");
    }

    /// <summary>
    /// RenderPng pixelate redaction merges trailing slivers into adjacent blocks and falls back to solid fill for sub-minimum regions.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 200x120 PNG containing alternating black/white pixels inside the target box and a bright magenta sentinel at the bottom-right corner
    /// - Theory cases covering 9x9 (blockSize 8), 141x41 (blockSize 10), 1x1, and 5x20 targets
    ///
    /// Steps:
    /// - Apply RedactionMode.Pixelate to the target rectangle
    /// - Inspect the bottom-right corner pixel of the target
    ///
    /// Expected:
    /// - The 9x9 and 141x41 trailing corner pixels are averaged into the adjacent block and no longer equal magenta
    /// - The 1x1 and 5x20 targets fall back to opaque solid redaction color (#0F172A)
    /// </remarks>
    [Theory]
    [InlineData(40, 40, 9, 9, false)]
    [InlineData(20, 20, 141, 41, false)]
    [InlineData(40, 40, 1, 1, true)]
    [InlineData(40, 40, 5, 20, true)]
    public void RenderPng_PixelateTrailingSliversAndSmallRegions_RedactsCornerPixels(int x, int y, int width, int height, bool expectSolidFallback)
    {
        var magenta = new SKColor(255, 0, 255, 255);
        var cornerX = x + width - 1;
        var cornerY = y + height - 1;
        using var bitmap = new SKBitmap(200, 120, SKColorType.Rgba8888, SKAlphaType.Premul);
        bitmap.Erase(new SKColor(241, 245, 249, 255));
        for (var py = y; py < y + height; py++)
        {
            for (var px = x; px < x + width; px++)
            {
                bitmap.SetPixel(px, py, ((px + py) % 2 == 0) ? SKColors.Black : SKColors.White);
            }
        }

        bitmap.SetPixel(cornerX, cornerY, magenta);

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        var shot = new Screenshot(
            "png",
            200,
            120,
            encoded.ToArray(),
            pixelWidth: 200,
            pixelHeight: 120,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "target",
                    X = x,
                    Y = y,
                    Width = width,
                    Height = height,
                },
            ]
        );

        var renderer = new SkiaAnnotationRenderer();
        var annotated = shot.Annotate().Redact("target", RedactionMode.Pixelate).Build();
        using var decoded = SKBitmap.Decode(renderer.RenderPng(annotated));
        Assert.NotNull(decoded);

        var cornerPixel = decoded.GetPixel(cornerX, cornerY);
        Assert.NotEqual(magenta, cornerPixel);
        if (expectSolidFallback)
        {
            Assert.Equal(new SKColor(15, 23, 42, 255), cornerPixel);
        }
    }

    /// <summary>
    /// RenderPng throws InvalidDataException for empty, garbage, truncated PNG, and non-PNG image bytes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty byte array, arbitrary garbage bytes, a 20-byte truncated PNG prefix, and a valid JPEG payload
    ///
    /// Steps:
    /// - Call RenderPng with each malformed or non-PNG byte array
    ///
    /// Expected:
    /// - InvalidDataException is thrown in every case instead of ArgumentNullException or silent non-PNG decoding
    /// </remarks>
    [Theory]
    [InlineData("empty")]
    [InlineData("garbage")]
    [InlineData("truncated-png")]
    [InlineData("jpeg")]
    public void RenderPng_MalformedOrNonPngBytes_ThrowsInvalidDataException(string kind)
    {
        var validPng = CreateStripedSecretScreenshot().PngBytes;
        byte[] payload;
        if (kind == "empty")
        {
            payload = [];
        }
        else if (kind == "garbage")
        {
            payload = [1, 2, 3, 4, 5];
        }
        else if (kind == "truncated-png")
        {
            payload = validPng[..20];
        }
        else
        {
            using var bitmap = new SKBitmap(8, 8, SKColorType.Rgba8888, SKAlphaType.Premul);
            bitmap.Erase(SKColors.Red);
            using var image = SKImage.FromBitmap(bitmap);
            using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            payload = jpeg.ToArray();
        }

        var shot = new Screenshot("png", 8, 8, payload, pixelWidth: 8, pixelHeight: 8, dpiX: 96, dpiY: 96);
        var renderer = new SkiaAnnotationRenderer();
        Assert.Throws<InvalidDataException>(() => renderer.RenderPng(shot.Annotate().Build()));
    }

    /// <summary>
    /// RenderPng interprets CSS #RGBA and #RRGGBBAA hex values in R,G,B,A order and parses float and percentage rgb/rgba values invariantly under sv-SE culture.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - CurrentCulture temporarily set to sv-SE
    /// - Pure white 64x64 screenshot with a spotlight highlight target
    /// - Theory cases covering CSS hex (#RGB, #RGBA, #RRGGBB, #RRGGBBAA) and float/percentage rgb()/rgba() SpotlightColor tokens
    ///
    /// Steps:
    /// - Render the baked PNG with each SpotlightColor token
    /// - Sample a dimmed pixel outside the spotlight cutout at (4, 4)
    ///
    /// Expected:
    /// - Blended RGB pixel matches the CSS R,G,B,A interpretation over white within +/-1 per channel with alpha 255
    /// - #FF000080 and #F008 blend as semi-transparent red rather than opaque navy or dark blue
    /// </remarks>
    [Theory]
    [InlineData("#FF000080", 255, 127, 127)]
    [InlineData("#F008", 255, 119, 119)]
    [InlineData("#F00", 255, 0, 0)]
    [InlineData("#FF0000", 255, 0, 0)]
    [InlineData("rgba(255.0, 0.0, 0.0, 0.5)", 255, 127, 127)]
    [InlineData("rgba(100%, 0%, 0%, 0.5)", 255, 127, 127)]
    [InlineData("rgb(100%, 50%, 0%)", 255, 128, 0)]
    [InlineData("rgb(255.0, 0.0, 0.0)", 255, 0, 0)]
    public void RenderPng_CssHexAndFunctionalSpotlightColorsUnderSvSe_RendersInvariantly(
        string spotlightColor,
        byte expectedR,
        byte expectedG,
        byte expectedB
    )
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            var pngBytes = CreateSolidRectPng(64, 64, new SKRectI(0, 0, 64, 64), SKColors.White);
            var whiteShot = new Screenshot(
                "png",
                64,
                64,
                pngBytes,
                pixelWidth: 64,
                pixelHeight: 64,
                dpiX: 96,
                dpiY: 96,
                bounds:
                [
                    new ScreenshotElementBounds
                    {
                        Id = "box",
                        X = 24,
                        Y = 24,
                        Width = 16,
                        Height = 16,
                    },
                ]
            );
            var theme = new AnnotationTheme { SpotlightColor = spotlightColor };
            var renderer = new SkiaAnnotationRenderer();
            using var decoded = SKBitmap.Decode(renderer.RenderPng(whiteShot.Annotate(theme).Highlight("box", spotlight: true).Build()));
            Assert.NotNull(decoded);
            var dimmed = decoded.GetPixel(4, 4);
            Assert.Equal(255, dimmed.Alpha);
            Assert.InRange(dimmed.Red, Math.Max(0, expectedR - 1), Math.Min(255, expectedR + 1));
            Assert.InRange(dimmed.Green, Math.Max(0, expectedG - 1), Math.Min(255, expectedG + 1));
            Assert.InRange(dimmed.Blue, Math.Max(0, expectedB - 1), Math.Min(255, expectedB + 1));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// RenderPng rejects invalid rgba()/rgb() channels and invalid AnnotationTheme tokens under sv-SE culture.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - CurrentCulture temporarily set to sv-SE
    /// - Themes with NaN/Infinity/out-of-range rgb()/rgba() values, NaN numeric dimensions, negative CornerRadius, and null/empty FontFamily
    ///
    /// Steps:
    /// - Call RenderPng with each invalid theme
    ///
    /// Expected:
    /// - Invalid color and string tokens throw ArgumentException
    /// - Invalid numeric tokens throw ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public void RenderPng_InvalidThemeAndColorTokensUnderSvSe_Throws()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            var shot = CreateStripedSecretScreenshot();
            var renderer = new SkiaAnnotationRenderer();

            Assert.Throws<ArgumentException>(() =>
                renderer.RenderPng(shot.Annotate(new AnnotationTheme { SpotlightColor = "rgba(255, 0, 0, NaN)" }).Build())
            );
            Assert.Throws<ArgumentException>(() =>
                renderer.RenderPng(shot.Annotate(new AnnotationTheme { SpotlightColor = "rgba(255, 0, 0, Infinity)" }).Build())
            );
            Assert.Throws<ArgumentException>(() =>
                renderer.RenderPng(shot.Annotate(new AnnotationTheme { SpotlightColor = "rgba(255, 0, 0, 2)" }).Build())
            );
            Assert.Throws<ArgumentException>(() =>
                renderer.RenderPng(shot.Annotate(new AnnotationTheme { AccentColor = "rgb(255, 0, NaN)" }).Build())
            );
            Assert.Throws<ArgumentException>(() =>
                renderer.RenderPng(shot.Annotate(new AnnotationTheme { AccentColor = "rgba(300, 0, 0, 0.5)" }).Build())
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                renderer.RenderPng(shot.Annotate(new AnnotationTheme { StrokeWidth = double.NaN }).Build())
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                renderer.RenderPng(shot.Annotate(new AnnotationTheme { BadgeRadius = double.NaN }).Build())
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                renderer.RenderPng(shot.Annotate(new AnnotationTheme { CornerRadius = double.NaN }).Build())
            );
            Assert.Throws<ArgumentOutOfRangeException>(() => renderer.RenderPng(shot.Annotate(new AnnotationTheme { CornerRadius = -1 }).Build()));
            Assert.Throws<ArgumentException>(() => renderer.RenderPng(shot.Annotate(new AnnotationTheme { FontFamily = null! }).Build()));
            Assert.Throws<ArgumentException>(() => renderer.RenderPng(shot.Annotate(new AnnotationTheme { FontFamily = string.Empty }).Build()));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// DocsScenarioAnnotationWriter with SkiaAnnotationRenderer bakes redactions and highlights into a PNG and writes sidecar JSON.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 320x200 striped screenshot with "secret" and "save" bounds
    /// - ScreenshotOperation requesting format bakedPng with Solid redaction and spotlight highlight
    ///
    /// Steps:
    /// - Invoke DocsScenarioAnnotationWriter(new SkiaAnnotationRenderer()).WriteAsync with sidecarPath
    /// - Decode the output PNG and read back the sidecar JSON
    ///
    /// Expected:
    /// - Output PNG overwrites secret stripes to a single opaque color
    /// - Pixels outside the redacted region remain dimmed by the spotlight mask
    /// - Sidecar JSON reports v:1 and two annotations
    /// </remarks>
    [Fact]
    public async Task DocsScenarioAnnotationWriter_BakedPngWithSkiaRenderer_WritesBakedPngAndSidecar()
    {
        var shot = CreateStripedSecretScreenshot();
        var dir = Path.Combine(Path.GetTempPath(), "graft-docs-skia-writer", Guid.NewGuid().ToString("N"));
        var pngPath = Path.Combine(dir, "baked.png");
        var sidecarPath = Path.Combine(dir, "baked.graft.json");

        try
        {
            var op = new ScreenshotOperation(
                pngPath,
                Format: ScreenshotOutputFormat.BakedPng,
                SidecarPath: sidecarPath,
                Annotations:
                [
                    new ScreenshotAnnotationSpec("redact", Target: Selector.ByAutomationId("SecretBox"), Mode: "Solid"),
                    new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("SaveButton"), Spotlight: true),
                ]
            );
            var targetIds = new Dictionary<int, (string? TargetId, string? FromId, string? ToId)>
            {
                [0] = ("secret", null, null),
                [1] = ("save", null, null),
            };

            IScenarioAnnotationWriter writer = new DocsScenarioAnnotationWriter(new SkiaAnnotationRenderer());
            await writer.WriteAsync(shot, op, pngPath, sidecarPath, targetIds, CancellationToken.None);

            using var decoded = SKBitmap.Decode(await File.ReadAllBytesAsync(pngPath));
            Assert.NotNull(decoded);
            Assert.Equal(320, decoded.Width);
            Assert.Equal(200, decoded.Height);

            var secretPixel = decoded.GetPixel(80, 60);
            Assert.Equal(decoded.GetPixel(81, 60), secretPixel);
            Assert.Equal(255, secretPixel.Alpha);
            Assert.True(decoded.GetPixel(10, 10).Red < 200, "Expected spotlight mask to dim pixels outside the highlight cutout.");

            var sidecar = await SidecarJson.ReadAsync(sidecarPath);
            Assert.Equal(1, sidecar.V);
            Assert.Equal("baked.png", sidecar.Image.Path);
            Assert.Equal(2, sidecar.Annotations.Count);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// RenderPng draws Inside highlight strokes strictly inside the target box, fills thin interiors, and skips collapsed interiors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 200x140 PNG with light-gray background (#F1F5F9) and three solid green (#00CC00) target boxes:
    ///   normal (40, 30, 80, 50), thin (140, 30, 10, 10), and collapsed (160, 30, 8, 8)
    /// - Theme with pure red accent (#FF0000), strokeWidth=4, cornerRadius=0
    ///
    /// Steps:
    /// - Render baked PNG with Inside placement: offset=4 on normal box, offset=3 on thin box (availW=4 <= sw -> fill), offset=4 on collapsed box (availW=0 -> skip)
    /// - Inspect pixels outside, in the inset gap, on the stroke, and in the center interior
    ///
    /// Expected:
    /// - Pixels immediately outside every target remain light gray (#F1F5F9) with zero spill
    /// - Normal box has untouched green in the 4px inset gap (42, 55), red stroke at (46, 55), and untouched green center (80, 55)
    /// - Thin box fills its interior at (145, 35) with red while leaving outside (139, 35) untouched
    /// - Collapsed box stays untouched green at (164, 34)
    /// </remarks>
    [Fact]
    public void RenderPng_InsideHighlightPlacement_StaysStrictlyInsideFillsThinAndSkipsCollapsed()
    {
        var bg = new SKColor(241, 245, 249, 255);
        var green = new SKColor(0, 204, 0, 255);
        using var bitmap = new SKBitmap(200, 140, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(bg);
            using var greenPaint = new SKPaint { Color = green };
            canvas.DrawRect(40, 30, 80, 50, greenPaint);
            canvas.DrawRect(140, 30, 10, 10, greenPaint);
            canvas.DrawRect(160, 30, 8, 8, greenPaint);
        }

        using var img = SKImage.FromBitmap(bitmap);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        var shot = new Screenshot(
            "png",
            200,
            140,
            data.ToArray(),
            pixelWidth: 200,
            pixelHeight: 140,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "normal",
                    X = 40,
                    Y = 30,
                    Width = 80,
                    Height = 50,
                },
                new ScreenshotElementBounds
                {
                    Id = "thin",
                    X = 140,
                    Y = 30,
                    Width = 10,
                    Height = 10,
                },
                new ScreenshotElementBounds
                {
                    Id = "collapsed",
                    X = 160,
                    Y = 30,
                    Width = 8,
                    Height = 8,
                },
            ]
        );

        var theme = new AnnotationTheme
        {
            AccentColor = "#FF0000",
            StrokeWidth = 4,
            CornerRadius = 0,
        };
        var annotated = shot.Annotate(theme)
            .Highlight("normal", new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Inside, BorderOffsetPx: 4))
            .Highlight("thin", new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Inside, BorderOffsetPx: 3))
            .Highlight("collapsed", new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Inside, BorderOffsetPx: 4))
            .Build();

        using var decoded = SKBitmap.Decode(new SkiaAnnotationRenderer().RenderPng(annotated));
        Assert.NotNull(decoded);

        // Zero pixels spill outside any target edge.
        Assert.Equal(bg, decoded.GetPixel(39, 55));
        Assert.Equal(bg, decoded.GetPixel(120, 55));
        Assert.Equal(bg, decoded.GetPixel(80, 29));
        Assert.Equal(bg, decoded.GetPixel(80, 80));

        // Normal box: inset gap [40..44) untouched green, stroke [44..48) red, center (80, 55) untouched green.
        Assert.Equal(green, decoded.GetPixel(41, 55));
        Assert.Equal(new SKColor(255, 0, 0, 255), decoded.GetPixel(46, 55));
        Assert.Equal(new SKColor(255, 0, 0, 255), decoded.GetPixel(114, 55));
        Assert.Equal(green, decoded.GetPixel(80, 55));

        // Thin box (availW=4 <= sw=4): filled red inside [143..147), untouched green in inset, untouched bg outside.
        Assert.Equal(bg, decoded.GetPixel(139, 35));
        Assert.Equal(green, decoded.GetPixel(141, 35));
        Assert.Equal(new SKColor(255, 0, 0, 255), decoded.GetPixel(145, 35));

        // Collapsed box (availW=0): skipped, target interior remains untouched green.
        Assert.Equal(green, decoded.GetPixel(164, 34));
    }

    /// <summary>
    /// RenderPng draws Outside highlight strokes at the requested offset without covering any target pixels,
    /// keeps Outside strokes bright over spotlight dimming, and matches SvgRenderer geometry within 1 px even near canvas edges.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 220x140 PNG with solid green (#00CC00) targets at (60, 40, 80, 40) and near-edge (2, 2, 40, 24)
    /// - Theme with pure red accent (#FF0000), strokeWidth=4, cornerRadius=0
    ///
    /// Steps:
    /// - Render baked PNG and SVG with Outside placement (offset=4, spotlight=true) on center target and Outside (offset=4) on near-edge target
    /// - Inspect every pixel inside the center target, the 4px gap, the 4px stroke band, the dimmed outer background, and the edge-clipped stroke
    ///
    /// Expected:
    /// - Every pixel inside [60..140) x [40..80) equals untouched green (zero target pixels covered)
    /// - Gap pixels at (58, 60) are dimmed background (not red), stroke pixels at (54, 60) and (145, 60) are bright red on top of dim overlay
    /// - Near-edge target clips top/left naturally while drawing right/bottom stroke at exact HighlightGeometry / SVG positions within 1 px
    /// </remarks>
    [Fact]
    public void RenderPng_OutsideHighlightPlacementAndEdgeClipping_LeavesTargetUncoveredAndMatchesSvg()
    {
        var bg = new SKColor(241, 245, 249, 255);
        var green = new SKColor(0, 204, 0, 255);
        using var bitmap = new SKBitmap(220, 140, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(bg);
            using var greenPaint = new SKPaint { Color = green };
            canvas.DrawRect(60, 40, 80, 40, greenPaint);
            canvas.DrawRect(2, 2, 40, 24, greenPaint);
        }

        using var img = SKImage.FromBitmap(bitmap);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        var shot = new Screenshot(
            "png",
            220,
            140,
            data.ToArray(),
            pixelWidth: 220,
            pixelHeight: 140,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "center",
                    X = 60,
                    Y = 40,
                    Width = 80,
                    Height = 40,
                },
                new ScreenshotElementBounds
                {
                    Id = "edge",
                    X = 2,
                    Y = 2,
                    Width = 40,
                    Height = 24,
                },
            ]
        );

        var theme = new AnnotationTheme
        {
            AccentColor = "#FF0000",
            StrokeWidth = 4,
            CornerRadius = 0,
        };
        var annotated = shot.Annotate(theme)
            .Highlight("center", new HighlightOptions(Spotlight: true, BorderPlacement: HighlightBorderPlacement.Outside, BorderOffsetPx: 4))
            .Highlight("edge", new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Outside, BorderOffsetPx: 4))
            .Build();

        var svg = annotated.ToSvg();
        Assert.Contains("x=\"54\"", svg, StringComparison.Ordinal);
        Assert.Contains("y=\"34\"", svg, StringComparison.Ordinal);
        Assert.Contains("x=\"-4\"", svg, StringComparison.Ordinal);

        using var decoded = SKBitmap.Decode(new SkiaAnnotationRenderer().RenderPng(annotated));
        Assert.NotNull(decoded);

        // Every pixel inside the center target [60..140) x [40..80) stays 100% untouched green.
        for (var y = 40; y < 80; y++)
        {
            for (var x = 60; x < 140; x++)
            {
                Assert.Equal(green, decoded.GetPixel(x, y));
            }
        }

        // 4px gap [56..60) is dimmed background, not red.
        var gapPixel = decoded.GetPixel(58, 60);
        Assert.True(gapPixel.Red < 200, $"Expected dimmed gap pixel, got {gapPixel}.");

        // Outside stroke [52..56) and [144..148) is bright red on top of spotlight dim overlay.
        Assert.Equal(new SKColor(255, 0, 0, 255), decoded.GetPixel(54, 60));
        Assert.Equal(new SKColor(255, 0, 0, 255), decoded.GetPixel(146, 60));
        Assert.Equal(new SKColor(255, 0, 0, 255), decoded.GetPixel(100, 34));
        Assert.Equal(new SKColor(255, 0, 0, 255), decoded.GetPixel(100, 86));

        // Near-edge target (2, 2, 40, 24) with Outside d=4, sw=4 => right stroke spans [46..50), bottom stroke [30..34).
        Assert.Equal(new SKColor(255, 0, 0, 255), decoded.GetPixel(48, 15));
        Assert.Equal(new SKColor(255, 0, 0, 255), decoded.GetPixel(20, 32));
    }

    /// <summary>
    /// RenderPng supports multi-element union targets and explicit pixel rects across redact, highlight, callout, badge, and arrow annotations.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 320x200 striped screenshot with "secret" (40, 40, 140, 40) and "save" (200, 140, 90, 36) bounds
    ///
    /// Steps:
    /// - Render baked PNG with an explicit rect Solid redaction at (10, 10, 20, 20),
    ///   a multi-target union Solid redaction covering ["secret", "save"],
    ///   an Outside highlight on explicit rect (10, 100, 40, 30), a union badge, a rect callout, and a mixed arrow (union -> rect)
    /// - Inspect pixels inside the explicit rect, in the gap spanned by the union redaction, and outside all annotations
    ///
    /// Expected:
    /// - Explicit rect redaction overwrites (15, 15) with opaque redaction color (#0F172A)
    /// - Union redaction overwrites the bridge pixel (185, 100) between "secret" and "save" with opaque #0F172A
    /// - Explicit rect Outside highlight draws red stroke at (8, 115) while leaving rect interior (20, 115) untouched
    /// </remarks>
    [Fact]
    public void RenderPng_UnionAndExplicitRectTargets_RendersAllAnnotationTypes()
    {
        var shot = CreateStripedSecretScreenshot();
        var theme = new AnnotationTheme
        {
            AccentColor = "#FF0000",
            StrokeWidth = 4,
            CornerRadius = 0,
        };
        var annotated = shot.Annotate(theme)
            .WithLayoutMode(AnnotationLayoutMode.BestEffort)
            .Redact(AnnotationTarget.FromRect(new ScreenshotRect(10, 10, 20, 20)), RedactionMode.Solid)
            .Redact(AnnotationTarget.Union("secret", "save"), RedactionMode.Solid)
            .Highlight(
                AnnotationTarget.FromRect(new ScreenshotRect(10, 100, 40, 30)),
                new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Outside, BorderOffsetPx: 0)
            )
            .NumberedStep(AnnotationTarget.Union("secret", "save"), 1)
            .Callout(AnnotationTarget.FromRect(new ScreenshotRect(10, 100, 40, 30)), "Area", CalloutPlacement.Bottom)
            .Arrow(AnnotationTarget.Union("secret", "save"), AnnotationTarget.FromRect(new ScreenshotRect(10, 10, 20, 20)), "Link")
            .Build();

        using var decoded = SKBitmap.Decode(new SkiaAnnotationRenderer().RenderPng(annotated));
        Assert.NotNull(decoded);

        var redactColor = new SKColor(15, 23, 42, 255);
        Assert.Equal(redactColor, decoded.GetPixel(15, 15));

        // Union of (40, 40, 140, 40) and (200, 140, 90, 36) is (40, 40, 250, 136), covering the gap at (185, 100).
        Assert.Equal(redactColor, decoded.GetPixel(185, 100));

        // Outside highlight on (10, 100, 40, 30) with sw=4, d=0 draws left border on [6..10) and leaves interior (20, 115) untouched.
        Assert.Equal(new SKColor(255, 0, 0, 255), decoded.GetPixel(8, 115));
        Assert.Equal(new SKColor(241, 245, 249, 255), decoded.GetPixel(20, 115));
    }

    /// <summary>
    /// SkiaAnnotationRenderer enforces strict auto-layout, throws AnnotationLayoutException on collision, maps to GraftException via DocsScenarioAnnotationWriter, and succeeds with BestEffort.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 160x100 PNG screenshot with a leaf obstacle covering the entire canvas
    /// - SkiaAnnotationRenderer and DocsScenarioAnnotationWriter(SkiaAnnotationRenderer)
    ///
    /// Steps:
    /// - Call RenderPng under default Strict mode expecting AnnotationLayoutException
    /// - Call DocsScenarioAnnotationWriter.WriteAsync for bakedPng under Strict mode expecting GraftException(action.failed) with no file created
    /// - Call RenderPng under BestEffort mode
    ///
    /// Expected:
    /// - Strict RenderPng throws AnnotationLayoutException with target and blocking obstacle diagnostics
    /// - DocsScenarioAnnotationWriter maps it to GraftException(action.failed) wrapping AnnotationLayoutException and creates no file
    /// - BestEffort RenderPng succeeds and returns a valid 160x100 PNG
    /// </remarks>
    [Fact]
    public async Task RenderPng_StrictCollisionThrowsAndMapsToActionFailed_BestEffortSucceeds()
    {
        var pngBytes = CreateSolidRectPng(160, 100, new SKRectI(0, 0, 160, 100), SKColors.White);
        var shot = new Screenshot(
            "png",
            160,
            100,
            pngBytes,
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
            obstacles:
            [
                new ScreenshotElementBounds
                {
                    AutomationId = "Blocker",
                    X = 0,
                    Y = 0,
                    Width = 160,
                    Height = 100,
                },
            ]
        );

        var renderer = new SkiaAnnotationRenderer();
        var strictDoc = shot.Annotate().Callout("btn", "Save changes", CalloutPlacement.Auto).Build();
        var layoutEx = Assert.Throws<AnnotationLayoutException>(() => renderer.RenderPng(strictDoc));
        Assert.Equal("btn", layoutEx.TargetId);
        Assert.NotEmpty(layoutEx.BlockingObstacles);

        var dir = Path.Combine(Path.GetTempPath(), "graft-docs-skia-strict", Guid.NewGuid().ToString("N"));
        var pngPath = Path.Combine(dir, "fail.png");
        try
        {
            var writer = new DocsScenarioAnnotationWriter(renderer);
            var op = new ScreenshotOperation(
                pngPath,
                Format: ScreenshotOutputFormat.BakedPng,
                Annotations: [new ScreenshotAnnotationSpec("callout", Target: Selector.ByAutomationId("SaveBtn"), Label: "Save changes")]
            );
            var map = new Dictionary<int, (string? TargetId, string? FromId, string? ToId)> { [0] = ("btn", null, null) };
            var graftEx = await Assert.ThrowsAsync<GraftException>(() => writer.WriteAsync(shot, op, pngPath, null, map, CancellationToken.None));
            Assert.Equal(Graft.Protocol.GraftErrorCodes.ActionFailed, graftEx.Code);
            Assert.IsType<AnnotationLayoutException>(graftEx.InnerException);
            Assert.False(File.Exists(pngPath));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        var bestEffortDoc = shot.Annotate()
            .WithLayoutMode(AnnotationLayoutMode.BestEffort)
            .Callout("btn", "Save changes", CalloutPlacement.Auto)
            .Build();
        using var decoded = SKBitmap.Decode(renderer.RenderPng(bestEffortDoc));
        Assert.NotNull(decoded);
        Assert.Equal(160, decoded.Width);
        Assert.Equal(100, decoded.Height);
    }

    private static byte[] CreateSolidRectPng(int width, int height, SKRectI rect, SKColor fill)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(241, 245, 249, 255));
            using var paint = new SKPaint { Color = fill };
            canvas.DrawRect(rect, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static Screenshot CreateStripedSecretScreenshot()
    {
        using var bitmap = new SKBitmap(320, 200, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(241, 245, 249, 255));
            using var black = new SKPaint { Color = SKColors.Black };
            using var white = new SKPaint { Color = SKColors.White };
            for (var x = 40; x < 180; x++)
            {
                canvas.DrawRect(x, 40, 1, 40, x % 2 == 0 ? black : white);
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new Screenshot(
            "png",
            320,
            200,
            data.ToArray(),
            pixelWidth: 320,
            pixelHeight: 200,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "secret",
                    AutomationId = "SecretBox",
                    X = 40,
                    Y = 40,
                    Width = 140,
                    Height = 40,
                },
                new ScreenshotElementBounds
                {
                    Id = "save",
                    AutomationId = "SaveButton",
                    X = 200,
                    Y = 140,
                    Width = 90,
                    Height = 36,
                },
            ]
        );
    }
}
