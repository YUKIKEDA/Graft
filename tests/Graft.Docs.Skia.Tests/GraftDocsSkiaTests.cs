using Graft.Core;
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
