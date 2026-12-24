using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Docs;
using Graft.Protocol.Messages;
using SkiaSharp;

namespace Graft.Docs.Skia.Tests;

/// <summary>
/// Unit tests verifying <see cref="SkiaAnnotationRenderer"/> renders baked PNGs identically in post-crop, post-padding coordinates.
/// </summary>
public sealed class GraftDocsSkiaCropAndPaddingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "graft-skia-crop-" + Guid.NewGuid().ToString("N"));

    public GraftDocsSkiaCropAndPaddingTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// RenderPng preserves outer canvas background color/transparency and renders redactions and highlights at exact post-crop, post-padding pixel coordinates.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 200x140 PNG with alternating black/white stripes inside secret (60,40,40,30) and a blue block at save (110,50,40,24)
    /// - Theory cases covering transparent and opaque white (#FFFFFF) canvasBackground
    ///
    /// Steps:
    /// - Build AnnotatedScreenshot with explicit crop (50, 30, 110, 70), asymmetric CanvasPadding(top=12, right=20, bottom=8, left=16), Solid redaction on secret, and bright red highlight on save
    /// - Render via SkiaAnnotationRenderer.RenderPng and decode with SKBitmap.Decode
    ///
    /// Expected:
    /// - Baked PNG dimensions equal 146x90 (110+16+20 by 70+12+8)
    /// - Corner padding pixel is transparent (alpha=0) or opaque white (255,255,255,255) matching canvasBackground
    /// - Redacted target at shifted coordinates (26..66, 22..52) is solidly overwritten with #0F172A
    /// - Highlight border appears on the shifted save edge at (76, 32)
    /// </remarks>
    [Theory]
    [InlineData("transparent", 0, 0, 0, 0)]
    [InlineData("#FFFFFF", 255, 255, 255, 255)]
    public void RenderPng_CroppedAndPadded_MatchesShiftedCoordinatesAndCanvasBackground(
        string canvasBackground,
        byte expectedR,
        byte expectedG,
        byte expectedB,
        byte expectedA
    )
    {
        var shot = CreateSourceScreenshot();
        var theme = new AnnotationTheme { AccentColor = "#FF0000", StrokeWidth = 4 };
        var annotated = shot.Annotate(theme)
            .Redact("secret", RedactionMode.Solid)
            .Highlight("save")
            .WithCrop(new ScreenshotRect(50, 30, 110, 70))
            .WithCanvasPadding(new CanvasPadding(top: 12, right: 20, bottom: 8, left: 16), canvasBackground)
            .Build();

        var renderer = new SkiaAnnotationRenderer();
        var baked = renderer.RenderPng(annotated);
        using var decoded = SKBitmap.Decode(baked);
        Assert.NotNull(decoded);

        Assert.Equal(146, decoded.Width);
        Assert.Equal(90, decoded.Height);

        var outerCorner = decoded.GetPixel(2, 2);
        Assert.Equal(new SKColor(expectedR, expectedG, expectedB, expectedA), outerCorner);

        // secret (60,40,40,30) shifts by (-50 + 16, -30 + 12) = (-34, -18) -> (26, 22, 40, 30)
        Assert.Equal(new SKColor(15, 23, 42, 255), decoded.GetPixel(40, 35));

        // save (110,50,40,24) shifts by (-34, -18) -> (76, 32, 40, 24)
        var highlightPixel = decoded.GetPixel(96, 32);
        Assert.True(highlightPixel.Red > 200 && highlightPixel.Blue < 50, $"Expected red highlight stroke at shifted edge, got {highlightPixel}.");
    }

    /// <summary>
    /// DocsScenarioAnnotationWriter with SkiaAnnotationRenderer writes matching baked PNG dimensions and v:1 sidecar JSON when using annotation auto-crop and canvas padding.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 200x140 PNG with bounds for save
    /// - DocsScenarioAnnotationWriter constructed with SkiaAnnotationRenderer
    ///
    /// Steps:
    /// - Write format="bakedPng" with crop.mode="annotations" (paddingPx=10), uniform canvasPadding=15, canvasBackground="#F1F5F9", and sidecarPath
    ///
    /// Expected:
    /// - Decoded baked PNG dimensions equal sidecar.Image.PixelWidth x sidecar.Image.PixelHeight (90x74)
    /// - Outer border pixel matches #F1F5F9 and sidecar records crop, canvasPadding, and canvasBackground
    /// </remarks>
    [Fact]
    public async Task DocsWriterWithSkia_BakedPngWithAutoCropAndPadding_AlignsDiskPngAndSidecar()
    {
        var shot = CreateSourceScreenshot();
        var bakedPath = Path.Combine(_root, "auto-baked.png");
        var sidecarPath = Path.Combine(_root, "auto-baked.graft.json");
        var op = new ScreenshotOperation(
            bakedPath,
            Format: ScreenshotOutputFormat.BakedPng,
            SidecarPath: sidecarPath,
            Annotations: [new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("save"))]
        )
        {
            Crop = ScreenshotCropSpec.FromAnnotations(paddingPx: 10),
            CanvasPadding = CanvasPadding.Uniform(15),
            CanvasBackground = "#F1F5F9",
        };
        var targetMap = new ScenarioScreenshotTargetMap(new Dictionary<int, ScenarioAnnotationTargets> { [0] = new("save") });

        var writer = new DocsScenarioAnnotationWriter(new SkiaAnnotationRenderer());
        await writer.WriteAsync(shot, op, bakedPath, sidecarPath, targetMap, CancellationToken.None);

        using var decoded = SKBitmap.Decode(await File.ReadAllBytesAsync(bakedPath));
        Assert.NotNull(decoded);
        var sidecar = await SidecarJson.ReadAsync(sidecarPath);

        // save (110,50,40,24) +10 => crop (100,40,60,44); +15 all sides => 90x74
        Assert.Equal(90, decoded.Width);
        Assert.Equal(74, decoded.Height);
        Assert.Equal(90, sidecar.Image.PixelWidth);
        Assert.Equal(74, sidecar.Image.PixelHeight);
        Assert.Equal(new ScreenshotRect(100, 40, 60, 44), sidecar.Image.Crop);
        Assert.Equal(CanvasPadding.Uniform(15), sidecar.Image.CanvasPadding);
        Assert.Equal("#F1F5F9", sidecar.Image.CanvasBackground);
        Assert.Equal(new SKColor(0xF1, 0xF5, 0xF9, 255), decoded.GetPixel(2, 2));
    }

    private static Screenshot CreateSourceScreenshot()
    {
        using var bitmap = new SKBitmap(200, 140, SKColorType.Rgba8888, SKAlphaType.Premul);
        bitmap.Erase(new SKColor(230, 235, 240, 255));

        // High-contrast vertical stripes inside secret (60,40,40,30)
        for (var y = 40; y < 70; y++)
        {
            for (var x = 60; x < 100; x++)
            {
                bitmap.SetPixel(x, y, x % 2 == 0 ? SKColors.Black : SKColors.White);
            }
        }

        // Solid blue rectangle for save (110,50,40,24)
        for (var y = 50; y < 74; y++)
        {
            for (var x = 110; x < 150; x++)
            {
                bitmap.SetPixel(x, y, new SKColor(30, 80, 200, 255));
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return new Screenshot(
            "png",
            200,
            140,
            encoded.ToArray(),
            pixelWidth: 200,
            pixelHeight: 140,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "secret",
                    AutomationId = "secret",
                    X = 60,
                    Y = 40,
                    Width = 40,
                    Height = 30,
                },
                new ScreenshotElementBounds
                {
                    Id = "save",
                    AutomationId = "save",
                    X = 110,
                    Y = 50,
                    Width = 40,
                    Height = 24,
                },
            ]
        );
    }
}
