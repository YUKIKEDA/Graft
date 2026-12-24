using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Xml.Linq;
using Graft.Core;
using Graft.Core.Imaging;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Docs.Tests;

/// <summary>
/// Unit tests for pure-managed screenshot cropping, outer canvas padding, coordinate shifting,
/// sidecar JSON metadata, fluent annotators, and <see cref="DocsScenarioAnnotationWriter"/>.
/// </summary>
public sealed class ScreenshotCropAndCanvasPaddingDocsTests : IDisposable
{
    private static readonly byte[] MinimalStubPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "graft-docs-crop-" + Guid.NewGuid().ToString("N"));

    public ScreenshotCropAndCanvasPaddingDocsTests()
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
    /// Graft.Docs has zero SkiaSharp assembly references.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Loaded Graft.Docs assembly
    ///
    /// Steps:
    /// - Inspect Assembly.GetReferencedAssemblies on Graft.Docs
    ///
    /// Expected:
    /// - No referenced assembly name contains SkiaSharp
    /// </remarks>
    [Fact]
    public void GraftDocsAssembly_DoesNotReferenceSkiaSharp()
    {
        var referenced = typeof(AnnotatedScreenshot).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(referenced, name => name.Name?.Contains("SkiaSharp", StringComparison.OrdinalIgnoreCase) == true);
    }

    /// <summary>
    /// AnnotatedScreenshotBuilder applies explicit crop and asymmetric canvas padding consistently across PNG, SVG, and sidecar JSON.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 120x80 real RGBA PNG with distinct pixels at target regions and bounds for save, partial, and outside elements
    ///
    /// Steps:
    /// - Build an AnnotatedScreenshot with WithCrop(20, 10, 60, 40), WithCanvasPadding(top=15, right=25, bottom=5, left=10, "#F8FAFC"), and a highlight on save
    /// - Inspect transformed Screenshot pixels, embedded SVG viewBox/image/highlight coordinates, and round-tripped SidecarDocument
    ///
    /// Expected:
    /// - Final dimensions are 95x60 (60+10+25 by 40+15+5) in Screenshot, decoded PNG, embedded SVG PNG, SVG viewBox, and sidecar image
    /// - Highlight rect in SVG and save bound in sidecar are both shifted by (-20 + 10, -10 + 15) = (-10, +5)
    /// - Partial bound clamps to [10, 70] x [15, 55] and unreferenced outside bound is dropped
    /// - Outer canvas pixels equal #F8FAFC and sidecar records crop, canvasPadding, and canvasBackground
    /// </remarks>
    [Fact]
    public void Builder_ExplicitCropAndCanvasPadding_AlignsPngSvgAndSidecarCoordinates()
    {
        var shot = CreateRealScreenshot(
            120,
            80,
            bounds: [("save", "SaveButton", 30, 20, 25, 15), ("partial", null, 10, 15, 20, 10), ("outside", null, 95, 60, 15, 10)],
            markerPixel: (30, 20, 220, 40, 80, 255)
        );

        var annotated = shot.Annotate(imagePath: "cropped.png")
            .Highlight("save")
            .WithCrop(new ScreenshotRect(20, 10, 60, 40))
            .WithCanvasPadding(new CanvasPadding(top: 15, right: 25, bottom: 5, left: 10), "#F8FAFC")
            .Build();

        // Dimensions: width = 60 + 10 + 25 = 95, height = 40 + 15 + 5 = 60
        Assert.Equal(95, annotated.Screenshot.PixelWidth);
        Assert.Equal(60, annotated.Screenshot.PixelHeight);
        Assert.Equal(new ScreenshotRect(20, 10, 60, 40), annotated.Crop);
        Assert.Equal(new CanvasPadding(15, 25, 5, 10), annotated.CanvasPadding);
        Assert.Equal("#F8FAFC", annotated.CanvasBackground);

        // Verify real PNG pixels
        var decoded = PngCodec.Decode(annotated.Screenshot.PngBytes);
        Assert.Equal(95, decoded.Width);
        Assert.Equal(60, decoded.Height);
        Assert.Equal((0xF8, 0xFA, 0xFC, 255), GetPixel(decoded, 0, 0));
        Assert.Equal((0xF8, 0xFA, 0xFC, 255), GetPixel(decoded, 94, 59));

        // Source (30, 20) shifts by (-20 + 10, -10 + 15) = (-10, +5) -> (20, 25).
        Assert.Equal((220, 40, 80, 255), GetPixel(decoded, 20, 25));

        // Verify shifted bounds (outside dropped, partial clamped)
        Assert.Equal(2, annotated.Bounds.Count);
        var saveBound = annotated.GetBounds("save");
        Assert.Equal((20, 25, 25, 15), (saveBound.X, saveBound.Y, saveBound.Width, saveBound.Height));
        var partialBound = annotated.GetBounds("partial");
        Assert.Equal((10, 20, 10, 10), (partialBound.X, partialBound.Y, partialBound.Width, partialBound.Height));

        // Verify SVG viewBox, embedded PNG bytes, and highlight rect coordinates
        var svg = annotated.ToSvg(embedPng: true, SvgVersion.Svg20);
        XNamespace svgNs = "http://www.w3.org/2000/svg";
        var doc = XDocument.Parse(svg);
        Assert.Equal("95", doc.Root?.Attribute("width")?.Value);
        Assert.Equal("60", doc.Root?.Attribute("height")?.Value);
        Assert.Equal("0 0 95 60", doc.Root?.Attribute("viewBox")?.Value);
        var highlight = doc.Descendants(svgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "highlight");
        Assert.Equal("20", highlight.Attribute("x")?.Value);
        Assert.Equal("25", highlight.Attribute("y")?.Value);
        Assert.Equal("25", highlight.Attribute("width")?.Value);
        Assert.Equal("15", highlight.Attribute("height")?.Value);

        var href = doc.Root?.Element(svgNs + "image")?.Attribute("href")?.Value;
        Assert.NotNull(href);
        const string prefix = "data:image/png;base64,";
        Assert.StartsWith(prefix, href, StringComparison.Ordinal);
        var embeddedPng = PngCodec.Decode(Convert.FromBase64String(href[prefix.Length..]));
        Assert.Equal((95, 60), (embeddedPng.Width, embeddedPng.Height));
        Assert.Equal((220, 40, 80, 255), GetPixel(embeddedPng, 20, 25));

        // Verify Sidecar JSON round-trip
        var sidecarJson = annotated.ToSidecarJson();
        var roundTripped = SidecarJson.Deserialize(sidecarJson);
        Assert.Equal(1, roundTripped.V);
        Assert.Equal(95, roundTripped.Image.PixelWidth);
        Assert.Equal(60, roundTripped.Image.PixelHeight);
        Assert.Equal(new ScreenshotRect(20, 10, 60, 40), roundTripped.Image.Crop);
        Assert.Equal(new CanvasPadding(15, 25, 5, 10), roundTripped.Image.CanvasPadding);
        Assert.Equal("#F8FAFC", roundTripped.Image.CanvasBackground);
        var sidecarSave = Assert.Single(roundTripped.Bounds, b => b.Id == "save");
        Assert.Equal((20, 25, 25, 15), (sidecarSave.X, sidecarSave.Y, sidecarSave.Width, sidecarSave.Height));
    }

    /// <summary>
    /// WithCropTargets computes the clamped union of target bounds expanded by paddingPx.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 100x80 real RGBA PNG with bounds A (5, 10, 20, 15) and B (50, 40, 30, 20)
    ///
    /// Steps:
    /// - Build with WithCropTargets(["A", "B"], paddingPx: 12) and uniform WithCanvasPadding(6)
    ///
    /// Expected:
    /// - Union (5, 10, 75, 50) expanded by 12 clamps left to 0 and top to 0, yielding crop (0, 0, 92, 72)
    /// - Output dimensions are 104x84 and canvasBackground defaults to "transparent" in sidecar
    /// - Both target bounds shift cleanly by (6, 6)
    /// </remarks>
    [Fact]
    public void Builder_WithCropTargets_ComputesClampedUnionWithPadding()
    {
        var shot = CreateRealScreenshot(100, 80, [("A", "A", 5, 10, 20, 15), ("B", "B", 50, 40, 30, 20)]);

        var annotated = shot.Annotate().Highlight("A").WithCropTargets(["A", "B"], paddingPx: 12).WithCanvasPadding(6).Build();

        Assert.Equal(new ScreenshotRect(0, 0, 92, 72), annotated.Crop);
        Assert.Equal(104, annotated.Screenshot.PixelWidth);
        Assert.Equal(84, annotated.Screenshot.PixelHeight);
        Assert.Equal("transparent", annotated.CanvasBackground);
        Assert.Equal(
            (11, 16, 20, 15),
            (annotated.GetBounds("A").X, annotated.GetBounds("A").Y, annotated.GetBounds("A").Width, annotated.GetBounds("A").Height)
        );
        Assert.Equal(
            (56, 46, 30, 20),
            (annotated.GetBounds("B").X, annotated.GetBounds("B").Y, annotated.GetBounds("B").Width, annotated.GetBounds("B").Height)
        );

        var decoded = PngCodec.Decode(annotated.Screenshot.PngBytes);
        Assert.Equal((0, 0, 0, 0), GetPixel(decoded, 0, 0));
    }

    /// <summary>
    /// WithCropToAnnotations encloses all annotations including both endpoints of an arrow and excludes unreferenced outside bounds.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 200x150 real RGBA PNG with bounds start, end, and unreferenced
    ///
    /// Steps:
    /// - Call WithCropToAnnotations(paddingPx: 5) before adding an Arrow("start", "end") and Highlight("end")
    /// - Build the annotated screenshot
    ///
    /// Expected:
    /// - Crop rect encloses start (20,30,20,10) and end (100,80,30,20) expanded by 5 -> (15, 25, 120, 80)
    /// - Unreferenced bound (170, 130, 20, 10) is dropped
    /// </remarks>
    [Fact]
    public void Builder_WithCropToAnnotations_EnclosesArrowEndpointsAndDropsOutsideBounds()
    {
        var shot = CreateRealScreenshot(
            200,
            150,
            [("start", null, 20, 30, 20, 10), ("end", null, 100, 80, 30, 20), ("unreferenced", null, 170, 130, 20, 10)]
        );

        var annotated = shot.Annotate().WithCropToAnnotations(paddingPx: 5).Arrow("start", "end", "Flow").Highlight("end").Build();

        Assert.Equal(new ScreenshotRect(15, 25, 120, 80), annotated.Crop);
        Assert.Equal(120, annotated.Screenshot.PixelWidth);
        Assert.Equal(80, annotated.Screenshot.PixelHeight);
        Assert.Equal(2, annotated.Bounds.Count);
        Assert.Throws<KeyNotFoundException>(() => annotated.GetBounds("unreferenced"));
        Assert.Equal((5, 5), (annotated.GetBounds("start").X, annotated.GetBounds("start").Y));
        Assert.Equal((85, 55), (annotated.GetBounds("end").X, annotated.GetBounds("end").Y));
    }

    /// <summary>
    /// AnnotatedScreenshotBuilder fails fast on zero-intersection annotation targets, empty annotation auto-crop, zero-padding no-op, and invalid colors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 100x80 screenshot with stub PNG bytes and a bound outside (0,0,40,40)
    ///
    /// Steps:
    /// - Test uncropped + zero padding preserves stub bytes and omits crop/canvasPadding/canvasBackground from sidecar JSON
    /// - Test annotation target completely outside crop rect throws ArgumentOutOfRangeException
    /// - Test WithCropToAnnotations with no annotations throws InvalidOperationException
    /// - Test invalid canvasBackground throws ArgumentException even when padding is 0
    ///
    /// Expected:
    /// - Each validation failure throws the documented exception type and no-op fast path skips PNG decoding
    /// </remarks>
    [Fact]
    public void Builder_ErrorConditionsAndNoOpSidecarOmission_FollowContract()
    {
        var stubShot = new Screenshot(
            "png",
            100,
            80,
            MinimalStubPng,
            100,
            80,
            96,
            96,
            [
                new ScreenshotElementBounds
                {
                    Id = "far",
                    X = 60,
                    Y = 50,
                    Width = 20,
                    Height = 20,
                },
            ]
        );

        var noOp = stubShot.Annotate().WithCanvasPadding(0, "#FFFFFF").Highlight("far").Build();
        Assert.Equal(MinimalStubPng, noOp.Screenshot.PngBytes);
        Assert.Null(noOp.Crop);
        Assert.Null(noOp.CanvasPadding);
        Assert.Null(noOp.CanvasBackground);
        var json = noOp.ToSidecarJson();
        Assert.DoesNotContain("\"crop\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"canvasPadding\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"canvasBackground\"", json, StringComparison.Ordinal);

        Assert.Throws<ArgumentOutOfRangeException>(() => stubShot.Annotate().Highlight("far").WithCrop(0, 0, 40, 40).Build());
        Assert.Throws<InvalidOperationException>(() => stubShot.Annotate().WithCropToAnnotations().Build());
        Assert.Throws<ArgumentException>(() => stubShot.Annotate().WithCanvasPadding(0, "not-a-color"));
    }

    /// <summary>
    /// SidecarJson.Deserialize rejects malformed image.crop, negative image.canvasPadding, and invalid image.canvasBackground with InvalidDataException.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sidecar JSON payloads with invalid crop width, negative crop x, negative canvasPadding side, and invalid canvasBackground
    ///
    /// Steps:
    /// - Call SidecarJson.Deserialize for each invalid JSON string
    ///
    /// Expected:
    /// - Every call throws InvalidDataException
    /// </remarks>
    [Theory]
    [InlineData(
        """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10,"crop":{"x":0,"y":0,"width":0,"height":5}},"bounds":[],"theme":{},"annotations":[]}"""
    )]
    [InlineData(
        """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10,"crop":{"x":-1,"y":0,"width":5,"height":5}},"bounds":[],"theme":{},"annotations":[]}"""
    )]
    [InlineData(
        """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10,"canvasPadding":{"top":-1,"right":0,"bottom":0,"left":0}},"bounds":[],"theme":{},"annotations":[]}"""
    )]
    [InlineData(
        """{"v":1,"image":{"path":"a.png","pixelWidth":10,"pixelHeight":10,"canvasBackground":"invalid"},"bounds":[],"theme":{},"annotations":[]}"""
    )]
    public void SidecarJson_InvalidCropOrCanvasMetadata_ThrowsInvalidDataException(string json)
    {
        Assert.Throws<InvalidDataException>(() => SidecarJson.Deserialize(json));
    }

    /// <summary>
    /// CaptureAnnotatedScreenshotAsync deduplicates crop.targets with annotation targets in one RPC and applies crop and outer canvas padding.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - In-memory mock agent returning a real 100x80 PNG and matching target bounds
    /// - SessionScreenshotAnnotator configured with WithCropTargets (including a selector shared with Highlight) and WithCanvasPadding
    ///
    /// Steps:
    /// - Call CaptureAnnotatedScreenshotAsync with WithCropToAnnotations and no annotations (expect fail fast before IPC)
    /// - Call CaptureAnnotatedScreenshotAsync with WithCropTargets + Highlight + WithCanvasPadding
    ///
    /// Expected:
    /// - Empty auto-crop fails with InvalidOperationException without calling the agent
    /// - Agent receives deduplicated targets ["SaveButton", "CancelButton"]
    /// - Returned AnnotatedScreenshot has cropped+padded dimensions and shifted bounds
    /// </remarks>
    [Fact]
    public async Task CaptureAnnotatedScreenshotAsync_DeduplicatesCropTargetsAndTransformsOutput()
    {
        var pipeName = "graft-docs-crop-session-" + Guid.NewGuid().ToString("N");
        var sourcePng = CreateRealScreenshot(100, 80, []).PngBytes;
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
                Width = 100,
                Height = 80,
                PixelWidth = 100,
                PixelHeight = 80,
                ByteLength = sourcePng.Length,
                Bounds =
                [
                    new ScreenshotElementBounds
                    {
                        Id = "SaveButton",
                        AutomationId = "SaveButton",
                        X = 10,
                        Y = 15,
                        Width = 30,
                        Height = 20,
                    },
                    new ScreenshotElementBounds
                    {
                        Id = "CancelButton",
                        AutomationId = "CancelButton",
                        X = 50,
                        Y = 25,
                        Width = 30,
                        Height = 20,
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

        await using var connection = await AgentConnection.ConnectAsync(pipeName, "test-token", TimeSpan.FromSeconds(5));
        using var process = new Process();
        var session = new GraftSession(process, connection);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.CaptureAnnotatedScreenshotAsync(a => a.WithCropToAnnotations(paddingPx: 4))
        );

        var annotated = await session.CaptureAnnotatedScreenshotAsync(a =>
            a.WithCropTargets(["SaveButton", "CancelButton"], paddingPx: 5).Highlight("SaveButton").WithCanvasPadding(10, "#FFFFFF")
        );

        await agentTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["SaveButton", "CancelButton"], receivedTargets);

        // Union: (10, 15, 70, 30); +5 => crop (5, 10, 80, 40); +10 all sides => 100x60.
        Assert.Equal(new ScreenshotRect(5, 10, 80, 40), annotated.Crop);
        Assert.Equal(100, annotated.Screenshot.PixelWidth);
        Assert.Equal(60, annotated.Screenshot.PixelHeight);
        Assert.Equal((15, 15), (annotated.GetBounds("SaveButton").X, annotated.GetBounds("SaveButton").Y));
    }

    /// <summary>
    /// DocsScenarioAnnotationWriter applies crop and outer canvas padding consistently for png, svg, and bakedPng and maps failures to action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 100x80 real RGBA PNG with bounds for SaveButton
    /// - Recording IAnnotationRenderer for bakedPng verification
    ///
    /// Steps:
    /// - Write plain format="png" with explicit crop, canvasPadding, and sidecarPath
    /// - Write format="svg" with crop.mode="annotations" and canvasPadding
    /// - Write format="bakedPng" with crop and canvasPadding using recording renderer
    /// - Attempt out-of-bounds crop expecting GraftException(action.failed) with no output file written
    ///
    /// Expected:
    /// - All three formats transform image dimensions, PNG bytes, and sidecar coordinates identically
    /// - Invalid crop throws GraftException with code action.failed without leaving partial files
    /// </remarks>
    [Fact]
    public async Task DocsScenarioAnnotationWriter_CropAndCanvasPadding_WorksForPngSvgAndBakedPng()
    {
        var shot = CreateRealScreenshot(100, 80, [("SaveButton", "SaveButton", 20, 20, 30, 20)]);
        var writer = new DocsScenarioAnnotationWriter();

        // 1. Plain PNG + sidecar with explicit crop + padding
        var pngPath = Path.Combine(_root, "cropped.png");
        var pngSidecar = Path.Combine(_root, "cropped.graft.json");
        var pngOp = new ScreenshotOperation(pngPath, Format: ScreenshotOutputFormat.Png, SidecarPath: pngSidecar)
        {
            Crop = ScreenshotCropSpec.FromRect(10, 10, 50, 40),
            CanvasPadding = CanvasPadding.Uniform(5),
            CanvasBackground = "#123456",
        };
        var transformedPngShot = await writer.WriteAndTransformAsync(
            shot,
            pngOp,
            pngPath,
            pngSidecar,
            new ScenarioScreenshotTargetMap(),
            CancellationToken.None
        );
        Assert.Equal((60, 50), (transformedPngShot.PixelWidth, transformedPngShot.PixelHeight));
        var diskPng = PngCodec.Decode(await File.ReadAllBytesAsync(pngPath));
        Assert.Equal((60, 50), (diskPng.Width, diskPng.Height));
        Assert.Equal((0x12, 0x34, 0x56, 255), GetPixel(diskPng, 0, 0));
        var parsedPngSidecar = await SidecarJson.ReadAsync(pngSidecar);
        Assert.Equal((60, 50), (parsedPngSidecar.Image.PixelWidth, parsedPngSidecar.Image.PixelHeight));
        Assert.Equal(new ScreenshotRect(10, 10, 50, 40), parsedPngSidecar.Image.Crop);
        Assert.Equal(CanvasPadding.Uniform(5), parsedPngSidecar.Image.CanvasPadding);
        Assert.Equal("#123456", parsedPngSidecar.Image.CanvasBackground);
        Assert.Equal((15, 15), (parsedPngSidecar.Bounds[0].X, parsedPngSidecar.Bounds[0].Y));

        // 2. SVG with annotation auto-crop + padding
        var svgPath = Path.Combine(_root, "auto.svg");
        var svgSidecar = Path.Combine(_root, "auto.graft.json");
        var svgOp = new ScreenshotOperation(
            svgPath,
            Format: ScreenshotOutputFormat.Svg,
            SidecarPath: svgSidecar,
            Annotations: [new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("SaveButton"))]
        )
        {
            Crop = ScreenshotCropSpec.FromAnnotations(paddingPx: 4),
            CanvasPadding = new CanvasPadding(2, 4, 6, 8),
        };
        var targetMap = new ScenarioScreenshotTargetMap(new Dictionary<int, ScenarioAnnotationTargets> { [0] = new("SaveButton") });
        var transformedSvgShot = await writer.WriteAndTransformAsync(shot, svgOp, svgPath, svgSidecar, targetMap, CancellationToken.None);

        // SaveButton (20,20,30,20) +4 => crop (16,16,38,28); +padding(2,4,6,8) => 50x36.
        Assert.Equal((50, 36), (transformedSvgShot.PixelWidth, transformedSvgShot.PixelHeight));
        var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(svgPath));
        Assert.Equal("0 0 50 36", svgDoc.Root?.Attribute("viewBox")?.Value);
        var parsedSvgSidecar = await SidecarJson.ReadAsync(svgSidecar);
        Assert.Equal(new ScreenshotRect(16, 16, 38, 28), parsedSvgSidecar.Image.Crop);
        Assert.Equal((12, 6), (parsedSvgSidecar.Bounds[0].X, parsedSvgSidecar.Bounds[0].Y));

        // 3. bakedPng passes transformed AnnotatedScreenshot to renderer
        var bakedPath = Path.Combine(_root, "baked.png");
        var renderer = new RecordingRenderer();
        var bakedWriter = new DocsScenarioAnnotationWriter(renderer);
        var bakedOp = svgOp with { Path = bakedPath, Format = ScreenshotOutputFormat.BakedPng, SidecarPath = null };
        await bakedWriter.WriteAsync(shot, bakedOp, bakedPath, null, targetMap, CancellationToken.None);
        Assert.NotNull(renderer.LastDocument);
        Assert.Equal((50, 36), (renderer.LastDocument.Screenshot.PixelWidth, renderer.LastDocument.Screenshot.PixelHeight));
        Assert.Equal((12, 6), (renderer.LastDocument.GetBounds("SaveButton").X, renderer.LastDocument.GetBounds("SaveButton").Y));

        // 4. Out-of-bounds crop throws GraftException(action.failed) without writing files
        var badPath = Path.Combine(_root, "bad.png");
        var badOp = new ScreenshotOperation(badPath, Format: ScreenshotOutputFormat.Png) { Crop = ScreenshotCropSpec.FromRect(90, 0, 20, 20) };
        var ex = await Assert.ThrowsAsync<GraftException>(() =>
            writer.WriteAsync(shot, badOp, badPath, null, new ScenarioScreenshotTargetMap(), CancellationToken.None)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.False(File.Exists(badPath));
    }

    /// <summary>
    /// WithCropToAnnotations encloses multi-target unions, explicit pixel rects, arrow fromRect/toRect,
    /// and Outside or offset Center highlight stroke footprints using resolved stroke widths.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 240x180 real RGBA PNG with bounds a, b, outsideHl, and offsetCenterHl
    ///
    /// Steps:
    /// - Auto-crop a Highlight on AnnotationTarget.Union("a", "b") combined with an explicit Callout rect and arrow fromRect/toRect
    /// - Auto-crop a Highlight with BorderPlacement.Outside and explicit Style.StrokeWidth = 2 and BorderOffsetPx = 4
    /// - Auto-crop a Highlight with BorderPlacement.Center, BorderOffsetPx = 5, and theme StrokeWidth = 3
    /// - Auto-crop a Highlight with BorderPlacement.Center and BorderOffsetPx = 0 to confirm target bounds stay unexpanded
    /// - Auto-crop a Highlight on a multi-target union with BorderPlacement.Outside
    ///
    /// Expected:
    /// - Each crop rectangle matches the exact expected enclosing rectangle including outer stroke footprints
    /// - Explicit pixel rects inside the resulting AnnotatedScreenshot and sidecar are shifted into the cropped space
    /// </remarks>
    [Fact]
    public void Builder_WithCropToAnnotations_IncludesMultiTargetsExplicitRectsAndHighlightFootprints()
    {
        var shot = CreateRealScreenshot(
            240,
            180,
            [
                ("a", "a", 20, 30, 20, 10),
                ("b", "b", 80, 70, 30, 20),
                ("outsideHl", "outsideHl", 50, 40, 40, 30),
                ("offsetCenterHl", "offsetCenterHl", 50, 40, 40, 30),
                ("centerZeroHl", "centerZeroHl", 50, 40, 40, 30),
            ]
        );

        // 1. Union + explicit Callout rect + arrow fromRect/toRect
        var mixed = shot.Annotate()
            .WithCropToAnnotations(paddingPx: 5)
            .Highlight(AnnotationTarget.Union("a", "b"))
            .Callout(AnnotationTarget.FromRect(new ScreenshotRect(120, 20, 30, 15)), "Note")
            .Arrow(AnnotationTarget.FromRect(new ScreenshotRect(15, 100, 10, 10)), AnnotationTarget.FromRect(new ScreenshotRect(140, 120, 20, 10)))
            .Build();

        // Raw bounds: x in [15, 160], y in [20, 130]; +5 padding => (10, 15, 155, 120).
        Assert.Equal(new ScreenshotRect(10, 15, 155, 120), mixed.Crop);
        Assert.Equal(new ScreenshotRect(110, 5, 30, 15), mixed.Annotations[1].Rect);
        Assert.Equal(new ScreenshotRect(5, 85, 10, 10), mixed.Annotations[2].FromRect);
        Assert.Equal(new ScreenshotRect(130, 105, 20, 10), mixed.Annotations[2].ToRect);

        // 2. Outside highlight: offset 4 + strokeWidth 2 = 6 expansion on all sides.
        var outside = shot.Annotate()
            .WithCropToAnnotations(paddingPx: 2)
            .Highlight(
                "outsideHl",
                new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Outside, BorderOffsetPx: 4),
                new AnnotationStyle { StrokeWidth = 2 }
            )
            .Build();

        // Footprint: (44, 34, 52, 42); +2 => (42, 32, 56, 46).
        Assert.Equal(new ScreenshotRect(42, 32, 56, 46), outside.Crop);
        Assert.Equal((8, 8), (outside.GetBounds("outsideHl").X, outside.GetBounds("outsideHl").Y));

        // 3. Offset Center highlight: offset 5 + halfStroke 1.5 = 6.5 -> floor/ceil (43, 33, 54, 44).
        var offsetCenter = shot.Annotate(theme: new AnnotationTheme { StrokeWidth = 3 })
            .WithCropToAnnotations(paddingPx: 0)
            .Highlight("offsetCenterHl", new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Center, BorderOffsetPx: 5))
            .Build();

        Assert.Equal(new ScreenshotRect(43, 33, 54, 44), offsetCenter.Crop);

        // 4. Center with offset 0 keeps exact target bounds (no stroke expansion).
        var centerZero = shot.Annotate(theme: new AnnotationTheme { StrokeWidth = 6 })
            .WithCropToAnnotations(paddingPx: 4)
            .Highlight("centerZeroHl", new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Center, BorderOffsetPx: 0))
            .Build();

        Assert.Equal(new ScreenshotRect(46, 36, 48, 38), centerZero.Crop);

        // 5. Multi-target union with Outside highlight expands around the union box.
        var unionOutside = shot.Annotate(
                theme: new AnnotationTheme
                {
                    HighlightBorderPlacement = HighlightBorderPlacement.Outside,
                    HighlightBorderOffsetPx = 3,
                    StrokeWidth = 2,
                }
            )
            .WithCropToAnnotations(paddingPx: 0)
            .Highlight(AnnotationTarget.Union("a", "b"))
            .Build();

        // Union (20, 30, 90, 60); expand by 3 + 2 = 5 => (15, 25, 100, 70).
        Assert.Equal(new ScreenshotRect(15, 25, 100, 70), unionOutside.Crop);
    }

    /// <summary>
    /// Explicit pixel rect annotations shift by (-cropX + padLeft, -cropY + padTop) across highlight, callout,
    /// badge, redact, and arrow sides, remain idempotent across repeated Build calls, and fail fast when outside crop.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 120x80 real RGBA PNG with bounds inside and outside the crop rectangle
    ///
    /// Steps:
    /// - Configure WithCrop(20, 10, 60, 40) and WithCanvasPadding(top=15, right=25, bottom=5, left=10, "#FFFFFF")
    /// - Add explicit-rect highlight, callout, badge, redact, and arrow (fromRect/toRect) annotations with BestEffort layout for the compact 95x60 canvas
    /// - Call Build() twice and inspect Annotations, SVG coordinates, and round-tripped sidecar JSON
    /// - Test Build() with an explicit rect outside the crop and a multi-target union having one member outside the crop
    ///
    /// Expected:
    /// - Every explicit pixel rect shifts by (-10, +5) consistently in Annotations, SVG, and sidecar JSON
    /// - Partial explicit rect clamps to the cropped interior before adding canvas padding
    /// - Calling Build() twice yields identical shifted coordinates (no double shifting)
    /// - Zero-intersection explicit rect or union member throws ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public void Builder_ExplicitRectAnnotations_ShiftWithCropAndCanvasPaddingAndFailOutsideCrop()
    {
        var shot = CreateRealScreenshot(120, 80, [("inside", "inside", 30, 20, 20, 10), ("outside", "outside", 95, 60, 15, 10)]);

        var builder = shot.Annotate()
            .WithLayoutMode(AnnotationLayoutMode.BestEffort)
            .WithCrop(new ScreenshotRect(20, 10, 60, 40))
            .WithCanvasPadding(new CanvasPadding(top: 15, right: 25, bottom: 5, left: 10), "#FFFFFF")
            .Highlight(AnnotationTarget.FromRect(new ScreenshotRect(30, 20, 25, 15)))
            .Callout(AnnotationTarget.FromRect(new ScreenshotRect(40, 25, 20, 10)), "Tip")
            .Badge(AnnotationTarget.FromRect(new ScreenshotRect(10, 15, 20, 10)), "1-a")
            .Redact(AnnotationTarget.FromRect(new ScreenshotRect(50, 30, 15, 12)))
            .Arrow(AnnotationTarget.FromRect(new ScreenshotRect(25, 15, 10, 10)), AnnotationTarget.FromRect(new ScreenshotRect(60, 35, 12, 10)));

        var first = builder.Build();
        var second = builder.Build();

        // Shift = (-20 + 10, -10 + 15) = (-10, +5).
        Assert.Equal(new ScreenshotRect(20, 25, 25, 15), first.Annotations[0].Rect);
        Assert.Equal(new ScreenshotRect(30, 30, 20, 10), first.Annotations[1].Rect);

        // Partial badge rect (10, 15, 20, 10) clamps to crop x=20 => (10, 20, 10, 10).
        Assert.Equal(new ScreenshotRect(10, 20, 10, 10), first.Annotations[2].Rect);
        Assert.Equal(new ScreenshotRect(40, 35, 15, 12), first.Annotations[3].Rect);
        Assert.Equal(new ScreenshotRect(15, 20, 10, 10), first.Annotations[4].FromRect);
        Assert.Equal(new ScreenshotRect(50, 40, 12, 10), first.Annotations[4].ToRect);

        // Repeated Build() must be idempotent.
        Assert.Equal(first.Annotations[0].Rect, second.Annotations[0].Rect);
        Assert.Equal(first.Annotations[4].FromRect, second.Annotations[4].FromRect);
        Assert.Equal(first.Annotations[4].ToRect, second.Annotations[4].ToRect);

        // Verify SVG highlight and redact rects use shifted coordinates.
        XNamespace svgNs = "http://www.w3.org/2000/svg";
        var doc = XDocument.Parse(first.ToSvg(embedPng: false, SvgVersion.Svg20));
        var hl = doc.Descendants(svgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "highlight");
        Assert.Equal(
            ("20", "25", "25", "15"),
            (hl.Attribute("x")?.Value, hl.Attribute("y")?.Value, hl.Attribute("width")?.Value, hl.Attribute("height")?.Value)
        );
        var redact = doc.Descendants(svgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "redact");
        Assert.Equal(
            ("40", "35", "15", "12"),
            (redact.Attribute("x")?.Value, redact.Attribute("y")?.Value, redact.Attribute("width")?.Value, redact.Attribute("height")?.Value)
        );

        // Verify sidecar JSON emits shifted explicit rects.
        var roundTripped = SidecarJson.Deserialize(first.ToSidecarJson());
        Assert.Equal(new ScreenshotRect(20, 25, 25, 15), roundTripped.Annotations[0].Rect);
        Assert.Equal(new ScreenshotRect(15, 20, 10, 10), roundTripped.Annotations[4].FromRect);
        Assert.Equal(new ScreenshotRect(50, 40, 12, 10), roundTripped.Annotations[4].ToRect);

        // Zero-intersection explicit rects and union members fail fast.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            shot.Annotate().WithCrop(20, 10, 60, 40).Highlight(AnnotationTarget.FromRect(new ScreenshotRect(90, 55, 10, 10))).Build()
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            shot.Annotate()
                .WithCrop(20, 10, 60, 40)
                .Arrow(AnnotationTarget.FromRect(new ScreenshotRect(30, 20, 10, 10)), AnnotationTarget.FromRect(new ScreenshotRect(90, 55, 10, 10)))
                .Build()
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            shot.Annotate().WithCrop(20, 10, 60, 40).Highlight(AnnotationTarget.Union("inside", "outside")).Build()
        );
    }

    /// <summary>
    /// AnnotatedScreenshotBuilder preserves LayoutMode and transforms both leaf Screenshot.Obstacles and explicit AvoidObstacles across crop and canvas padding.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 120x80 real RGBA PNG with target "save", leaf obstacles (inside, partial, outside), and explicit Avoid rects (inside, outside)
    ///
    /// Steps:
    /// - Build without crop/padding using AnnotationLayoutMode.BestEffort
    /// - Build with WithCrop(20, 10, 60, 40), WithCanvasPadding(top=15, right=25, bottom=5, left=10), and AnnotationLayoutMode.BestEffort
    ///
    /// Expected:
    /// - No-op build preserves LayoutMode and AvoidObstacles unchanged
    /// - Cropped/padded build preserves LayoutMode, shifts intersecting leaf and avoid obstacles by (-20 + 10, -10 + 15) = (-10, +5), clamps partial obstacles, and drops outside obstacles
    /// </remarks>
    [Fact]
    public void Builder_CropAndCanvasPadding_TransformsLeafAndAvoidObstaclesAndPreservesLayoutMode()
    {
        var pixels = new byte[120 * 80 * 4];
        var png = PngCodec.EncodeRgba(120, 80, pixels);
        var shot = new Screenshot(
            "png",
            120,
            80,
            png,
            pixelWidth: 120,
            pixelHeight: 80,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "save",
                    AutomationId = "SaveButton",
                    X = 30,
                    Y = 20,
                    Width = 25,
                    Height = 15,
                },
            ],
            obstacles:
            [
                new ScreenshotElementBounds
                {
                    AutomationId = "LeafInside",
                    X = 40,
                    Y = 25,
                    Width = 10,
                    Height = 8,
                },
                new ScreenshotElementBounds
                {
                    AutomationId = "LeafPartial",
                    X = 10,
                    Y = 15,
                    Width = 20,
                    Height = 10,
                },
                new ScreenshotElementBounds
                {
                    AutomationId = "LeafOutside",
                    X = 95,
                    Y = 60,
                    Width = 15,
                    Height = 10,
                },
            ]
        );

        var noop = shot.Annotate().WithLayoutMode(AnnotationLayoutMode.BestEffort).Avoid(new ScreenshotRect(35, 18, 12, 6)).Build();
        Assert.Equal(AnnotationLayoutMode.BestEffort, noop.LayoutMode);
        Assert.Equal([new PixelRect(35, 18, 12, 6)], noop.AvoidObstacles);

        var transformed = shot.Annotate()
            .WithLayoutMode(AnnotationLayoutMode.BestEffort)
            .Avoid(new ScreenshotRect(35, 18, 12, 6))
            .Avoid(new ScreenshotRect(90, 60, 10, 10))
            .Highlight("save")
            .WithCrop(new ScreenshotRect(20, 10, 60, 40))
            .WithCanvasPadding(new CanvasPadding(top: 15, right: 25, bottom: 5, left: 10))
            .Build();

        Assert.Equal(AnnotationLayoutMode.BestEffort, transformed.LayoutMode);
        Assert.Equal(2, transformed.Screenshot.Obstacles.Count);
        var obs0 = transformed.Screenshot.Obstacles[0];
        var obs1 = transformed.Screenshot.Obstacles[1];
        Assert.Equal((30, 30, 10, 8), (obs0.X, obs0.Y, obs0.Width, obs0.Height));
        Assert.Equal((10, 20, 10, 10), (obs1.X, obs1.Y, obs1.Width, obs1.Height));
        Assert.Equal([new PixelRect(25, 23, 12, 6)], transformed.AvoidObstacles);
    }

    private static Screenshot CreateRealScreenshot(
        int width,
        int height,
        (string Id, string? AutomationId, int X, int Y, int Width, int Height)[] bounds,
        (int X, int Y, byte R, byte G, byte B, byte A)? markerPixel = null
    )
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            pixels[i * 4] = 240;
            pixels[(i * 4) + 1] = 242;
            pixels[(i * 4) + 2] = 245;
            pixels[(i * 4) + 3] = 255;
        }

        if (markerPixel is { } m)
        {
            var offset = ((m.Y * width) + m.X) * 4;
            pixels[offset] = m.R;
            pixels[offset + 1] = m.G;
            pixels[offset + 2] = m.B;
            pixels[offset + 3] = m.A;
        }

        var png = PngCodec.EncodeRgba(width, height, pixels);
        return new Screenshot(
            "png",
            width,
            height,
            png,
            pixelWidth: width,
            pixelHeight: height,
            dpiX: 96,
            dpiY: 96,
            bounds: bounds
                .Select(b => new ScreenshotElementBounds
                {
                    Id = b.Id,
                    AutomationId = b.AutomationId,
                    X = b.X,
                    Y = b.Y,
                    Width = b.Width,
                    Height = b.Height,
                })
                .ToArray()
        );
    }

    private static (byte R, byte G, byte B, byte A) GetPixel(PngCodec.RgbaImage image, int x, int y)
    {
        var offset = ((y * image.Width) + x) * 4;
        return (image.Pixels[offset], image.Pixels[offset + 1], image.Pixels[offset + 2], image.Pixels[offset + 3]);
    }

    private sealed class RecordingRenderer : IAnnotationRenderer
    {
        public AnnotatedScreenshot? LastDocument { get; private set; }

        public byte[] RenderPng(AnnotatedScreenshot document)
        {
            LastDocument = document;
            return document.Screenshot.PngBytes;
        }
    }
}
