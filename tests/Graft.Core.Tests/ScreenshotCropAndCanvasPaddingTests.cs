using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Imaging;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for pure-managed screenshot cropping, outer canvas padding, CSS color parsing,
/// Scenario JSON parsing, and plain-PNG ScenarioRunner execution.
/// </summary>
public sealed class ScreenshotCropAndCanvasPaddingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "graft-core-crop-" + Guid.NewGuid().ToString("N"));

    public ScreenshotCropAndCanvasPaddingTests()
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
    /// Graft.Core has zero SkiaSharp assembly references.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Loaded Graft.Core assembly
    ///
    /// Steps:
    /// - Inspect Assembly.GetReferencedAssemblies on Graft.Core
    ///
    /// Expected:
    /// - No referenced assembly name contains SkiaSharp
    /// </remarks>
    [Fact]
    public void GraftCoreAssembly_DoesNotReferenceSkiaSharp()
    {
        var referenced = typeof(Screenshot).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(referenced, name => name.Name?.Contains("SkiaSharp", StringComparison.OrdinalIgnoreCase) == true);
    }

    /// <summary>
    /// CanvasPadding enforces non-negative sides on constructors, Uniform, and with-expressions and reports IsZero accurately.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid zero, uniform, and asymmetric CanvasPadding values
    /// - Negative side values for each of the four sides and Uniform
    ///
    /// Steps:
    /// - Construct and deconstruct valid CanvasPadding instances
    /// - Attempt negative values via constructor, Uniform, and init-setter with-expressions
    ///
    /// Expected:
    /// - Zero reports IsZero=true, non-zero instances report IsZero=false, and Deconstruct returns (Top, Right, Bottom, Left)
    /// - Every negative value throws ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public void CanvasPadding_ValidatesSidesAndReportsIsZero()
    {
        Assert.True(CanvasPadding.Zero.IsZero);
        Assert.Equal((0, 0, 0, 0), (CanvasPadding.Zero.Top, CanvasPadding.Zero.Right, CanvasPadding.Zero.Bottom, CanvasPadding.Zero.Left));

        var uniform = CanvasPadding.Uniform(12);
        Assert.False(uniform.IsZero);
        Assert.Equal(new CanvasPadding(12, 12, 12, 12), uniform);

        var asymmetric = new CanvasPadding(1, 2, 3, 4);
        var (top, right, bottom, left) = asymmetric;
        Assert.Equal((1, 2, 3, 4), (top, right, bottom, left));

        Assert.Throws<ArgumentOutOfRangeException>(() => CanvasPadding.Uniform(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CanvasPadding(-1, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CanvasPadding(0, -1, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CanvasPadding(0, 0, -1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CanvasPadding(0, 0, 0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => CanvasPadding.Zero with { Top = -2 });
        Assert.Throws<ArgumentOutOfRangeException>(() => CanvasPadding.Zero with { Right = -2 });
        Assert.Throws<ArgumentOutOfRangeException>(() => CanvasPadding.Zero with { Bottom = -2 });
        Assert.Throws<ArgumentOutOfRangeException>(() => CanvasPadding.Zero with { Left = -2 });
    }

    /// <summary>
    /// ScreenshotCropSpec factory methods enforce mode invariants, validate selectors, and preserve structural equality.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid and invalid arguments for FromRect, FromTargets, and FromAnnotations
    ///
    /// Steps:
    /// - Construct valid specs for all three modes and check equality and defensive list copying
    /// - Call each factory with invalid rectangles, empty/null/filtered targets, and negative paddingPx
    ///
    /// Expected:
    /// - Valid specs expose matching Kind, Rect, Targets, and PaddingPx and compare equal by value
    /// - Invalid inputs throw ArgumentOutOfRangeException, ArgumentNullException, or ArgumentException
    /// </remarks>
    [Fact]
    public void ScreenshotCropSpec_FactoriesValidateAndCompareByValue()
    {
        var rectSpec = ScreenshotCropSpec.FromRect(10, 20, 30, 40);
        Assert.Equal(ScreenshotCropKind.Rect, rectSpec.Kind);
        Assert.Equal(new ScreenshotRect(10, 20, 30, 40), rectSpec.Rect);
        Assert.Null(rectSpec.Targets);
        Assert.Equal(0, rectSpec.PaddingPx);
        Assert.Equal(ScreenshotCropSpec.FromRect(new ScreenshotRect(10, 20, 30, 40)), rectSpec);

        var sourceTargets = new List<Selector> { Selector.ByAutomationId("A"), Selector.ByName("Save") };
        var targetsSpec = ScreenshotCropSpec.FromTargets(sourceTargets, paddingPx: 8);
        sourceTargets.Clear();
        Assert.Equal(ScreenshotCropKind.Targets, targetsSpec.Kind);
        Assert.Null(targetsSpec.Rect);
        Assert.Equal(8, targetsSpec.PaddingPx);
        Assert.Equal(2, targetsSpec.Targets!.Count);
        Assert.Equal(ScreenshotCropSpec.FromTargets([Selector.ByAutomationId("A"), Selector.ByName("Save")], paddingPx: 8), targetsSpec);

        var autoSpec = ScreenshotCropSpec.FromAnnotations(paddingPx: 12);
        Assert.Equal(ScreenshotCropKind.Annotations, autoSpec.Kind);
        Assert.Null(autoSpec.Rect);
        Assert.Null(autoSpec.Targets);
        Assert.Equal(12, autoSpec.PaddingPx);
        Assert.Equal(ScreenshotCropSpec.FromAnnotations(12), autoSpec);

        Assert.Throws<ArgumentOutOfRangeException>(() => ScreenshotCropSpec.FromRect(-1, 0, 10, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScreenshotCropSpec.FromRect(0, -1, 10, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScreenshotCropSpec.FromRect(0, 0, 0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScreenshotCropSpec.FromRect(0, 0, 10, 0));
        Assert.Throws<ArgumentNullException>(() => ScreenshotCropSpec.FromTargets(null!));
        Assert.Throws<ArgumentException>(() => ScreenshotCropSpec.FromTargets([]));
        Assert.Throws<ArgumentException>(() => ScreenshotCropSpec.FromTargets([null!]));
        Assert.Throws<ArgumentException>(() => ScreenshotCropSpec.FromTargets([new Selector()]));
        Assert.Throws<ArgumentException>(() => ScreenshotCropSpec.FromTargets([Selector.ByAutomationId("Item").Filter(hasText: "Save")]));
        Assert.Throws<ArgumentException>(() => ScreenshotCropSpec.FromTargets([Selector.ByControlType("Row").Filter(has: Selector.ByName("Edit"))]));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScreenshotCropSpec.FromTargets([Selector.ByAutomationId("A")], paddingPx: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScreenshotCropSpec.FromAnnotations(paddingPx: -1));
    }

    /// <summary>
    /// CssColorParser parses supported CSS colors into exact RGBA bytes and rejects unsupported or malformed inputs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid CSS color strings covering transparent, #RGB, #RGBA, #RRGGBB, #RRGGBBAA, rgb(), and rgba()
    /// - Invalid color strings covering named colors, bad hex lengths, out-of-range channels/alpha, and control characters
    ///
    /// Steps:
    /// - Call CssColorParser.TryParseRgba on each valid and invalid input
    ///
    /// Expected:
    /// - Every valid input succeeds with exact expected RGBA byte values
    /// - Every invalid input returns false
    /// </remarks>
    [Theory]
    [InlineData("transparent", 0, 0, 0, 0)]
    [InlineData("  TRANSPARENT ", 0, 0, 0, 0)]
    [InlineData("#F0A", 255, 0, 170, 255)]
    [InlineData("#F0A8", 255, 0, 170, 136)]
    [InlineData("#112233", 0x11, 0x22, 0x33, 255)]
    [InlineData("#11223380", 0x11, 0x22, 0x33, 0x80)]
    [InlineData("rgb(10, 20, 30)", 10, 20, 30, 255)]
    [InlineData("rgb(100%, 50%, 0%)", 255, 128, 0, 255)]
    [InlineData("rgba(10, 20, 30, 0.5)", 10, 20, 30, 128)]
    [InlineData("rgba(255, 0, 128, 0)", 255, 0, 128, 0)]
    [InlineData("rgba(255, 0, 128, 1)", 255, 0, 128, 255)]
    public void CssColorParser_ValidColors_ReturnExpectedRgba(string color, byte er, byte eg, byte eb, byte ea)
    {
        Assert.True(CssColorParser.TryParseRgba(color, out var r, out var g, out var b, out var a));
        Assert.Equal((er, eg, eb, ea), (r, g, b, a));
    }

    /// <summary>
    /// CssColorParser rejects malformed, out-of-range, empty, and unsupported CSS color strings.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid color inputs including empty/whitespace, unsupported color names, invalid hex, out-of-range RGB/alpha, and control characters
    ///
    /// Steps:
    /// - Call CssColorParser.TryParseRgba for each invalid string
    ///
    /// Expected:
    /// - Every invalid string returns false
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("white")]
    [InlineData("none")]
    [InlineData("#12")]
    [InlineData("#12345")]
    [InlineData("#1234567")]
    [InlineData("#GGGGGG")]
    [InlineData("rgb(256, 0, 0)")]
    [InlineData("rgb(-1, 0, 0)")]
    [InlineData("rgb(101%, 0%, 0%)")]
    [InlineData("rgb(10, 20)")]
    [InlineData("rgb(10, 20, 30, 1)")]
    [InlineData("rgba(10, 20, 30, 1.1)")]
    [InlineData("rgba(10, 20, 30, -0.1)")]
    [InlineData("rgba(10, 20, 30, NaN)")]
    [InlineData("rgba(10, 20, 30)")]
    [InlineData("#FFFFFF\0")]
    [InlineData("rgb(10, 20, 30) extra")]
    public void CssColorParser_InvalidColors_ReturnFalse(string? color)
    {
        Assert.False(CssColorParser.TryParseRgba(color, out _, out _, out _, out _));
    }

    /// <summary>
    /// ScreenshotImageProcessor skips PNG decode and re-encode on the no-op fast path while still rejecting invalid canvasBackground values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot carrying non-decodable sentinel stub bytes
    ///
    /// Steps:
    /// - Call ApplyPlainTransform with null crop and null/Zero canvasPadding
    /// - Call ApplyPlainTransform with null crop, Zero canvasPadding, and an invalid canvasBackground string
    ///
    /// Expected:
    /// - No-op fast path returns the original Screenshot instance with untouched sentinel bytes
    /// - Invalid canvasBackground still throws ArgumentException on the no-op path
    /// </remarks>
    [Fact]
    public void ScreenshotImageProcessor_NoOpFastPath_PreservesOriginalBytesAndValidatesBackground()
    {
        var sentinel = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };
        var shot = new Screenshot("png", 100, 80, sentinel, 100, 80, 96, 96);

        var unchangedNull = ScreenshotImageProcessor.ApplyPlainTransform(shot, null, null, null, null);
        Assert.Same(shot, unchangedNull);
        Assert.Equal(sentinel, unchangedNull.PngBytes);

        var unchangedZero = ScreenshotImageProcessor.ApplyPlainTransform(shot, null, null, CanvasPadding.Zero, "#FFFFFF");
        Assert.Same(shot, unchangedZero);
        Assert.Equal(sentinel, unchangedZero.PngBytes);

        Assert.Throws<ArgumentException>(() => ScreenshotImageProcessor.ApplyPlainTransform(shot, null, null, CanvasPadding.Zero, "not-a-color"));
    }

    /// <summary>
    /// ScreenshotImageProcessor crops exact pixels, applies asymmetric outer canvas padding, composites via Porter-Duff source-over, and shifts bounds.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 6x4 RGBA PNG with distinct pixel colors including opaque, transparent (alpha=0), and semi-transparent (alpha=128) source pixels
    /// - Bounds covering an inside element, a partially overlapping element, and an outside element
    ///
    /// Steps:
    /// - Transform with explicit crop (1, 1, 4, 2), asymmetric padding (top=2, right=3, bottom=1, left=4), and transparent background
    /// - Transform the same screenshot with opaque white (#FFFFFF) and semi-transparent blue (rgba(0, 0, 255, 0.5)) canvas backgrounds
    /// - Decode every output PNG via PngCodec.Decode and verify exact pixel RGBA and shifted bounds
    ///
    /// Expected:
    /// - Output PNG dimensions are 11x5 (4+4+3 by 2+2+1)
    /// - Transparent background preserves semi-transparent source pixels verbatim and leaves outer borders (0,0,0,0)
    /// - Opaque white and semi-transparent blue backgrounds composite semi-transparent source pixels using exact Porter-Duff source-over math
    /// - Inside bound shifts by (-cropX + padLeft, -cropY + padTop), partial bound clamps to cropped region, and outside bound is dropped
    /// </remarks>
    [Fact]
    public void ScreenshotImageProcessor_CropPadAndSourceOverComposite_MatchesExactPixelsAndBounds()
    {
        const int width = 6;
        const int height = 4;
        var pixels = new byte[width * height * 4];

        // Fill with marker color (10, 20, 30, 255) everywhere first.
        for (var i = 0; i < width * height; i++)
        {
            pixels[i * 4] = 10;
            pixels[(i * 4) + 1] = 20;
            pixels[(i * 4) + 2] = 30;
            pixels[(i * 4) + 3] = 255;
        }

        // Inside crop (1,1,4,2):
        // (1,1) opaque red, (2,1) semi-transparent red (a=128), (3,1) fully transparent, (4,2) opaque green
        SetPixel(pixels, width, 1, 1, 255, 0, 0, 255);
        SetPixel(pixels, width, 2, 1, 255, 0, 0, 128);
        SetPixel(pixels, width, 3, 1, 99, 88, 77, 0);
        SetPixel(pixels, width, 4, 2, 0, 200, 0, 255);

        var png = PngCodec.EncodeRgba(width, height, pixels);
        var shot = new Screenshot(
            "png",
            width,
            height,
            png,
            pixelWidth: width,
            pixelHeight: height,
            dpiX: 144,
            dpiY: 144,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "inside",
                    X = 2,
                    Y = 1,
                    Width = 2,
                    Height = 2,
                },
                new ScreenshotElementBounds
                {
                    Id = "partial",
                    X = 0,
                    Y = 1,
                    Width = 3,
                    Height = 2,
                },
                new ScreenshotElementBounds
                {
                    Id = "outside",
                    X = 5,
                    Y = 0,
                    Width = 1,
                    Height = 1,
                },
            ]
        );

        var crop = ScreenshotCropSpec.FromRect(1, 1, 4, 2);
        var padding = new CanvasPadding(top: 2, right: 3, bottom: 1, left: 4);

        // 1. Default transparent canvas background
        var transparentShot = ScreenshotImageProcessor.ApplyPlainTransform(shot, crop, null, padding, null);
        Assert.Equal(11, transparentShot.PixelWidth);
        Assert.Equal(5, transparentShot.PixelHeight);
        Assert.Equal(11, transparentShot.Width);
        Assert.Equal(5, transparentShot.Height);
        Assert.Equal(144, transparentShot.DpiX);
        Assert.Equal(144, transparentShot.DpiY);

        var decodedTransparent = PngCodec.Decode(transparentShot.PngBytes);
        Assert.Equal((0, 0, 0, 0), GetPixel(decodedTransparent, 0, 0));
        Assert.Equal((0, 0, 0, 0), GetPixel(decodedTransparent, 10, 4));
        Assert.Equal((255, 0, 0, 255), GetPixel(decodedTransparent, 4, 2)); // (1,1) -> (4,2)
        Assert.Equal((255, 0, 0, 128), GetPixel(decodedTransparent, 5, 2)); // (2,1) verbatim copy
        Assert.Equal((99, 88, 77, 0), GetPixel(decodedTransparent, 6, 2)); // (3,1) verbatim copy
        Assert.Equal((0, 200, 0, 255), GetPixel(decodedTransparent, 7, 3)); // (4,2) -> (7,3)

        Assert.Equal(2, transparentShot.Bounds.Count);
        var insideBound = Assert.Single(transparentShot.Bounds, b => b.Id == "inside");
        Assert.Equal((5, 2, 2, 2), (insideBound.X, insideBound.Y, insideBound.Width, insideBound.Height));
        var partialBound = Assert.Single(transparentShot.Bounds, b => b.Id == "partial");
        Assert.Equal((4, 2, 2, 2), (partialBound.X, partialBound.Y, partialBound.Width, partialBound.Height));

        // 2. Opaque white canvas background (#FFFFFF)
        var whiteShot = ScreenshotImageProcessor.ApplyPlainTransform(shot, crop, null, padding, "#FFFFFF");
        var decodedWhite = PngCodec.Decode(whiteShot.PngBytes);
        Assert.Equal((255, 255, 255, 255), GetPixel(decodedWhite, 0, 0));
        Assert.Equal((255, 0, 0, 255), GetPixel(decodedWhite, 4, 2)); // opaque source overwrites
        Assert.Equal((255, 127, 127, 255), GetPixel(decodedWhite, 5, 2)); // source-over (255,0,0,128) over white
        Assert.Equal((255, 255, 255, 255), GetPixel(decodedWhite, 6, 2)); // transparent source reveals white

        // 3. Semi-transparent blue canvas background rgba(0, 0, 255, 0.5) => (0, 0, 255, 128)
        var semiBlueShot = ScreenshotImageProcessor.ApplyPlainTransform(shot, crop, null, padding, "rgba(0, 0, 255, 0.5)");
        var decodedSemiBlue = PngCodec.Decode(semiBlueShot.PngBytes);
        Assert.Equal((0, 0, 255, 128), GetPixel(decodedSemiBlue, 0, 0));
        Assert.Equal((255, 0, 0, 255), GetPixel(decodedSemiBlue, 4, 2));
        Assert.Equal((170, 0, 85, 192), GetPixel(decodedSemiBlue, 5, 2)); // exact Porter-Duff source-over
        Assert.Equal((0, 0, 255, 128), GetPixel(decodedSemiBlue, 6, 2));
    }

    /// <summary>
    /// ScreenshotImageProcessor rejects output dimensions exceeding 16,384 px, total pixels exceeding 67,108,864, and out-of-bounds crop rectangles without allocating oversized buffers.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A valid 10x10 RGBA PNG screenshot
    /// - Padding configurations overflowing MaxDimension (16,384) and MaxTotalPixels (67,108,864)
    /// - Out-of-bounds crop rectangles including int.MaxValue overflow
    ///
    /// Steps:
    /// - Call ApplyPlainTransform for each invalid configuration
    ///
    /// Expected:
    /// - Every invalid call throws ArgumentOutOfRangeException fast
    /// </remarks>
    [Fact]
    public void ScreenshotImageProcessor_ExceedingSafetyCapsOrCropBounds_ThrowsArgumentOutOfRangeException()
    {
        var png = PngCodec.EncodeRgba(10, 10, new byte[10 * 10 * 4]);
        var shot = new Screenshot("png", 10, 10, png, 10, 10, 96, 96);

        // Exceeds MaxDimension on width (10 + 16375 = 16385).
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotImageProcessor.ApplyPlainTransform(shot, null, null, new CanvasPadding(0, 16_375, 0, 0), null)
        );

        // Exceeds MaxDimension on height (10 + 16375 = 16385).
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotImageProcessor.ApplyPlainTransform(shot, null, null, new CanvasPadding(16_375, 0, 0, 0), null)
        );

        // Each side <= 16,384, but 10,010 * 7,010 = 70,170,100 > 67,108,864 (256 MiB RGBA cap).
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotImageProcessor.ApplyPlainTransform(shot, null, null, new CanvasPadding(0, 10_000, 7_000, 0), null)
        );

        // Extreme int.MaxValue overflow guard.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotImageProcessor.ApplyPlainTransform(shot, null, null, new CanvasPadding(0, int.MaxValue, 0, int.MaxValue), null)
        );

        // Out-of-bounds explicit crop rect.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotImageProcessor.ApplyPlainTransform(shot, ScreenshotCropSpec.FromRect(5, 0, 6, 10), null, null, null)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotImageProcessor.ApplyPlainTransform(shot, ScreenshotCropSpec.FromRect(5, 0, int.MaxValue, 10), null, null, null)
        );
    }

    /// <summary>
    /// ScenarioJson parses all three crop modes, uniform and object canvasPadding, and canvasBackground on screenshot steps.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid v:1 Scenario JSON containing four screenshot steps covering explicit rect crop, target union crop, annotation auto-crop, uniform padding, and 4-side padding
    ///
    /// Steps:
    /// - Parse the scenario with ScenarioJson.Parse
    ///
    /// Expected:
    /// - All ScreenshotOperation properties (Crop, CanvasPadding, CanvasBackground) compile to exact expected values
    /// - Plain png steps with rect or targets crop and canvasPadding succeed without annotations
    /// </remarks>
    [Fact]
    public void ScenarioJson_ValidCropAndCanvasPadding_ParsesAllModes()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                {
                  "action": "screenshot",
                  "path": "out/rect.png",
                  "crop": { "x": 10, "y": 20, "width": 100, "height": 50 },
                  "canvasPadding": 16,
                  "canvasBackground": "#FFFFFF"
                },
                {
                  "action": "screenshot",
                  "path": "out/targets.png",
                  "format": "png",
                  "crop": {
                    "targets": [
                      { "automationId": "SaveButton" },
                      { "name": "Cancel", "controlType": "Button" }
                    ],
                    "paddingPx": 8
                  },
                  "canvasPadding": { "top": 12, "left": 24 },
                  "canvasBackground": "rgba(15, 23, 42, 0.5)"
                },
                {
                  "action": "screenshot",
                  "path": "out/auto.svg",
                  "format": "svg",
                  "crop": { "mode": "annotations", "paddingPx": 20 },
                  "canvasPadding": { "top": 4, "right": 8, "bottom": 12, "left": 16 },
                  "canvasBackground": "transparent",
                  "annotations": [
                    { "type": "highlight", "automationId": "SaveButton" }
                  ]
                }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        Assert.Equal(3, scenario.Operations.Count);

        var rectOp = Assert.IsType<ScreenshotOperation>(scenario.Operations[0]);
        Assert.Equal(ScreenshotCropSpec.FromRect(10, 20, 100, 50), rectOp.Crop);
        Assert.Equal(CanvasPadding.Uniform(16), rectOp.CanvasPadding);
        Assert.Equal("#FFFFFF", rectOp.CanvasBackground);

        var targetsOp = Assert.IsType<ScreenshotOperation>(scenario.Operations[1]);
        Assert.Equal(ScreenshotCropKind.Targets, targetsOp.Crop?.Kind);
        Assert.Equal(2, targetsOp.Crop?.Targets?.Count);
        Assert.Equal(8, targetsOp.Crop?.PaddingPx);
        Assert.Equal(new CanvasPadding(12, 0, 0, 24), targetsOp.CanvasPadding);
        Assert.Equal("rgba(15, 23, 42, 0.5)", targetsOp.CanvasBackground);

        var autoOp = Assert.IsType<ScreenshotOperation>(scenario.Operations[2]);
        Assert.Equal(ScreenshotCropSpec.FromAnnotations(20), autoOp.Crop);
        Assert.Equal(new CanvasPadding(4, 8, 12, 16), autoOp.CanvasPadding);
        Assert.Equal("transparent", autoOp.CanvasBackground);
    }

    /// <summary>
    /// ScenarioJson rejects invalid crop modes, negative padding, unknown properties, empty annotation auto-crop, and malformed canvasBackground colors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid Scenario JSON payloads covering every crop, canvasPadding, and canvasBackground validation rule
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each invalid JSON string
    ///
    /// Expected:
    /// - Every invalid payload throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "crop": {} } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "crop": { "x": -1, "y": 0, "width": 10, "height": 10 } } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "crop": { "x": 0, "y": 0, "width": 0, "height": 10 } } ] }""")]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "crop": { "x": 0, "y": 0, "width": 10, "height": 10, "paddingPx": 4 } } ] }"""
    )]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "crop": { "targets": [] } } ] }""")]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "crop": { "targets": [ { "automationId": "A" } ], "paddingPx": -1 } } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "crop": { "targets": [ { "automationId": "A", "hasText": "X" } ] } } ] }"""
    )]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "crop": { "mode": "other" } } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "crop": { "mode": "annotations" } } ] }""")]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.svg", "format": "svg", "crop": { "mode": "annotations" }, "annotations": [] } ] }"""
    )]
    [InlineData(
        """{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "crop": { "x": 0, "y": 0, "width": 10, "height": 10, "mode": "annotations" } } ] }"""
    )]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "canvasPadding": -4 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "canvasPadding": 1.5 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "canvasPadding": { "top": -1 } } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "canvasPadding": { "extra": 4 } } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "canvasBackground": "neon" } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "screenshot", "path": "a.png", "canvasBackground": "" } ] }""")]
    public void ScenarioJson_InvalidCropOrCanvasPadding_ThrowsActionFailed(string json)
    {
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// ScenarioRunner executes a plain PNG screenshot step with element-union crop and outer canvas padding without requiring an IScenarioAnnotationWriter.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON with launch and a plain format="png" screenshot step requesting crop.targets (two elements + paddingPx=1) and canvasPadding + canvasBackground
    /// - Mock named-pipe agent returning a real 12x10 RGBA PNG and bounds for the requested crop targets
    /// - ScenarioRunOptions with AnnotationWriter=null
    ///
    /// Steps:
    /// - Run ScenarioRunner.RunAsync
    /// - Decode the saved PNG via PngCodec.Decode
    ///
    /// Expected:
    /// - Agent receives both crop targets in a single RPC
    /// - Saved PNG dimensions equal union(6x4) + 2*paddingPx(1) = 8x6, plus canvasPadding(top=2, right=3, bottom=1, left=4) = 15x9
    /// - Outer border pixels equal #102030 and cropped interior pixels match source pixels
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_PlainPngWithTargetUnionCropAndCanvasPadding_SucceedsWithoutAnnotationWriter()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.exe" },
                {
                  "action": "screenshot",
                  "path": "out/plain.png",
                  "crop": {
                    "targets": [
                      { "automationId": "BoxA" },
                      { "automationId": "BoxB" }
                    ],
                    "paddingPx": 1
                  },
                  "canvasPadding": { "top": 2, "right": 3, "bottom": 1, "left": 4 },
                  "canvasBackground": "#102030"
                }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var pipeName = "graft-core-crop-runner-" + Guid.NewGuid().ToString("N");
        var sourcePixels = new byte[12 * 10 * 4];
        for (var i = 0; i < 12 * 10; i++)
        {
            sourcePixels[i * 4] = 200;
            sourcePixels[(i * 4) + 1] = 210;
            sourcePixels[(i * 4) + 2] = 220;
            sourcePixels[(i * 4) + 3] = 255;
        }

        SetPixel(sourcePixels, 12, 3, 2, 250, 50, 60, 255); // Top-left of BoxA (3,2,2,2)
        SetPixel(sourcePixels, 12, 8, 5, 60, 250, 70, 255); // Bottom-right of BoxB (7,4,2,2) -> (8,5)
        var sourcePng = PngCodec.EncodeRgba(12, 10, sourcePixels);
        List<string> receivedTargets = [];

        var agentTask = Task.Run(async () =>
        {
            await using var server = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await server.WaitForConnectionAsync();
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
            if (req.Params is { } p && p.TryGetProperty("targets", out var tEl))
            {
                foreach (var entry in tEl.EnumerateArray())
                {
                    receivedTargets.Add(entry.GetProperty("id").GetString()!);
                }
            }

            var meta = new ScreenshotResult
            {
                Format = "png",
                Width = 12,
                Height = 10,
                PixelWidth = 12,
                PixelHeight = 10,
                ByteLength = sourcePng.Length,
                Bounds =
                [
                    new ScreenshotElementBounds
                    {
                        Id = "BoxA",
                        AutomationId = "BoxA",
                        X = 3,
                        Y = 2,
                        Width = 2,
                        Height = 2,
                    },
                    new ScreenshotElementBounds
                    {
                        Id = "BoxB",
                        AutomationId = "BoxB",
                        X = 7,
                        Y = 4,
                        Width = 2,
                        Height = 2,
                    },
                ],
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
            await FrameIO.WriteAsync(server, sourcePng);
        });

        await ScenarioRunner.RunAsync(
            scenario,
            new ScenarioRunOptions { WorkingDirectory = _root, AnnotationWriter = null },
            async (_, ct) =>
            {
                var connection = await AgentConnection.ConnectAsync(pipeName, "test-token", TimeSpan.FromSeconds(5), ct);
                return new GraftSession(new Process(), connection);
            }
        );

        await agentTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["BoxA", "BoxB"], receivedTargets);
        var savedBytes = await File.ReadAllBytesAsync(Path.Combine(_root, "out", "plain.png"));
        var decoded = PngCodec.Decode(savedBytes);

        // Union of (3,2,2,2) and (7,4,2,2) is (3,2,6,4); +paddingPx=1 => crop (2,1,8,6); +padding(2,3,1,4) => 15x9
        Assert.Equal(15, decoded.Width);
        Assert.Equal(9, decoded.Height);
        Assert.Equal((0x10, 0x20, 0x30, 255), GetPixel(decoded, 0, 0));
        Assert.Equal((0x10, 0x20, 0x30, 255), GetPixel(decoded, 14, 8));

        Assert.Equal((250, 50, 60, 255), GetPixel(decoded, 5, 3));
        Assert.Equal((60, 250, 70, 255), GetPixel(decoded, 10, 6));
    }

    /// <summary>
    /// ScenarioRunner rejects programmatic ScreenshotOperation with empty annotation auto-crop or invalid canvasBackground before launch.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Programmatic ScenarioDocuments containing invalid crop auto-mode without annotations and invalid canvasBackground
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync with a launcher delegate that asserts it is never invoked
    ///
    /// Expected:
    /// - Both throw GraftException with code action.failed before launching the app
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_ProgrammaticInvalidCropOrBackground_ThrowsBeforeLaunch()
    {
        var docs = new[]
        {
            new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                Operations =
                [
                    new LaunchOperation("App.exe"),
                    new ScreenshotOperation("out.svg", Format: ScreenshotOutputFormat.Svg) { Crop = ScreenshotCropSpec.FromAnnotations() },
                ],
            },
            new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                Operations = [new LaunchOperation("App.exe"), new ScreenshotOperation("out.png") { CanvasBackground = "invalid-color" }],
            },
        };

        foreach (var doc in docs)
        {
            var launched = false;
            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                ScenarioRunner.RunAsync(
                    doc,
                    options: null,
                    (_, _) =>
                    {
                        launched = true;
                        throw new InvalidOperationException("Launcher must not run.");
                    }
                )
            );
            Assert.False(launched);
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
    }

    private static void SetPixel(byte[] rgba, int width, int x, int y, byte r, byte g, byte b, byte a)
    {
        var offset = ((y * width) + x) * 4;
        rgba[offset] = r;
        rgba[offset + 1] = g;
        rgba[offset + 2] = b;
        rgba[offset + 3] = a;
    }

    private static (byte R, byte G, byte B, byte A) GetPixel(PngCodec.RgbaImage image, int x, int y)
    {
        var offset = ((y * image.Width) + x) * 4;
        return (image.Pixels[offset], image.Pixels[offset + 1], image.Pixels[offset + 2], image.Pixels[offset + 3]);
    }
}
