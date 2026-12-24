using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Xml.Linq;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Docs.Tests;

public sealed class DocsScenarioAnnotationWriterTests : IDisposable
{
    private static readonly byte[] MinimalPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "graft-docs-writer-" + Guid.NewGuid().ToString("N"));

    public DocsScenarioAnnotationWriterTests()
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
    /// WriteAsync produces valid SVG and v:1 sidecar JSON for all five annotation types without an IAnnotationRenderer.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for "target-1" and "target-2"
    /// - ScreenshotOperation with format svg, background white, sidecarPath, and redact/highlight/callout/badge/arrow entries
    ///
    /// Steps:
    /// - Call DocsScenarioAnnotationWriter.WriteAsync with no renderer
    ///
    /// Expected:
    /// - Output SVG parses as XML with embedded PNG data URI
    /// - Sidecar JSON has v:1, image.background "white", image.path set to the SVG filename, two bounds, and five annotations
    /// </remarks>
    [Fact]
    public async Task WriteAsync_SvgAndSidecar_WritesValidOutputsForAllFiveAnnotationTypes()
    {
        var shot = CreateBoundsScreenshot(("target-1", "target-1", 10, 10, 90, 30), ("target-2", null, 140, 10, 100, 36));
        var svgPath = Path.Combine(_root, "scenario.svg");
        var sidecarPath = Path.Combine(_root, "scenario.graft.json");
        var op = new ScreenshotOperation(
            svgPath,
            Background: "white",
            Format: ScreenshotOutputFormat.Svg,
            SidecarPath: sidecarPath,
            Annotations:
            [
                new ScreenshotAnnotationSpec("redact", Target: Selector.ByAutomationId("target-1"), Mode: "Solid"),
                new ScreenshotAnnotationSpec("highlight", Target: Selector.ByName("Save"), Spotlight: true),
                new ScreenshotAnnotationSpec("callout", Target: Selector.ByName("Save"), Label: "Save changes", Placement: "top"),
                new ScreenshotAnnotationSpec("badge", Target: Selector.ByName("Save"), Step: 1),
                new ScreenshotAnnotationSpec("arrow", From: Selector.ByAutomationId("target-1"), To: Selector.ByName("Save"), Label: "Next"),
            ]
        )
        {
            LayoutMode = ScreenshotLayoutModes.BestEffort,
        };
        var targetIds = new Dictionary<int, (string? TargetId, string? FromId, string? ToId)>
        {
            [0] = ("target-1", null, null),
            [1] = ("target-2", null, null),
            [2] = ("target-2", null, null),
            [3] = ("target-2", null, null),
            [4] = (null, "target-1", "target-2"),
        };

        IScenarioAnnotationWriter writer = new DocsScenarioAnnotationWriter();
        await writer.WriteAsync(shot, op, svgPath, sidecarPath, targetIds, CancellationToken.None);

        var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(svgPath));
        Assert.Equal("svg", svgDoc.Root?.Name.LocalName);
        var sidecar = await SidecarJson.ReadAsync(sidecarPath);
        Assert.Equal(1, sidecar.V);
        Assert.Equal("scenario.svg", sidecar.Image.Path);
        Assert.Equal("white", sidecar.Image.Background);
        Assert.Equal(2, sidecar.Bounds.Count);
        Assert.Equal(5, sidecar.Annotations.Count);
    }

    /// <summary>
    /// WriteAsync allows bounds-only sidecar output when format is png (or omitted) and annotations are empty.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for SaveButton
    /// - ScreenshotOperation with format null or "png", empty annotations, and a sidecarPath
    ///
    /// Steps:
    /// - Call WriteAsync without an IAnnotationRenderer
    ///
    /// Expected:
    /// - Raw PNG bytes and a v:1 sidecar JSON with one bound and zero annotations are written
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("png")]
    public async Task WriteAsync_PngWithBoundsOnlySidecar_WritesPngAndSidecar(string? format)
    {
        var shot = CreateBoundsScreenshot(("SaveButton", "SaveButton", 20, 40, 100, 36));
        var suffix = format ?? "omitted";
        var pngPath = Path.Combine(_root, $"bounds-{suffix}.png");
        var sidecarPath = Path.Combine(_root, $"bounds-{suffix}.graft.json");
        var op = new ScreenshotOperation(pngPath, Format: format, SidecarPath: sidecarPath);

        var writer = new DocsScenarioAnnotationWriter();
        await writer.WriteAsync(shot, op, pngPath, sidecarPath, new Dictionary<int, (string?, string?, string?)>(), CancellationToken.None);

        Assert.Equal(MinimalPng, await File.ReadAllBytesAsync(pngPath));
        var sidecar = await SidecarJson.ReadAsync(sidecarPath);
        Assert.Equal(1, sidecar.V);
        Assert.Single(sidecar.Bounds);
        Assert.Empty(sidecar.Annotations);
    }

    /// <summary>
    /// WriteAsync rejects non-empty annotations for png or omitted format without writing output files.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for ApiTokenBox
    /// - Theory cases covering omitted, "png", and "PNG" formats with and without sidecarPath
    ///
    /// Steps:
    /// - Call WriteAsync with a redact annotation
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed naming svg and bakedPng
    /// - Neither outputPath nor sidecarPath is created
    /// </remarks>
    [Theory]
    [InlineData(null, false)]
    [InlineData("png", false)]
    [InlineData("PNG", true)]
    public async Task WriteAsync_PngOrOmittedFormatWithAnnotations_ThrowsWithoutWritingFiles(string? format, bool withSidecar)
    {
        var shot = CreateBoundsScreenshot(("ApiTokenBox", "ApiTokenBox", 10, 20, 120, 30));
        var pngPath = Path.Combine(_root, $"rejected-{format ?? "null"}-{withSidecar}.png");
        var sidecarPath = withSidecar ? Path.Combine(_root, $"rejected-{format ?? "null"}.graft.json") : null;
        var op = new ScreenshotOperation(
            pngPath,
            Format: format,
            SidecarPath: sidecarPath,
            Annotations: [new ScreenshotAnnotationSpec("redact", Target: Selector.ByAutomationId("ApiTokenBox"))]
        );
        var map = new Dictionary<int, (string?, string?, string?)> { [0] = ("ApiTokenBox", null, null) };

        var writer = new DocsScenarioAnnotationWriter();
        var ex = await Assert.ThrowsAsync<GraftException>(() => writer.WriteAsync(shot, op, pngPath, sidecarPath, map, CancellationToken.None));

        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("svg", ex.Message, StringComparison.Ordinal);
        Assert.Contains("bakedPng", ex.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(pngPath));
        if (sidecarPath is not null)
        {
            Assert.False(File.Exists(sidecarPath));
        }
    }

    /// <summary>
    /// WriteAsync throws GraftException when bakedPng has no renderer and writes renderer output when supplied.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for SaveButton
    /// - ScreenshotOperation with format bakedPng and one highlight annotation
    ///
    /// Steps:
    /// - Call WriteAsync on a writer created with no renderer
    /// - Call WriteAsync on a writer created with a stub IAnnotationRenderer and sidecarPath
    ///
    /// Expected:
    /// - Missing renderer throws GraftException action.failed naming IAnnotationRenderer without creating the file
    /// - Supplied renderer output bytes and v:1 sidecar JSON are written to disk
    /// </remarks>
    [Fact]
    public async Task WriteAsync_BakedPng_EnforcesRendererAndWritesOutput()
    {
        var shot = CreateBoundsScreenshot(("SaveButton", "SaveButton", 20, 40, 100, 36));
        var bakedPath = Path.Combine(_root, "baked.png");
        var sidecarPath = Path.Combine(_root, "baked.graft.json");
        var op = new ScreenshotOperation(
            bakedPath,
            Format: ScreenshotOutputFormat.BakedPng,
            SidecarPath: sidecarPath,
            Annotations: [new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("SaveButton"))]
        );
        var map = new Dictionary<int, (string?, string?, string?)> { [0] = ("SaveButton", null, null) };

        var writerWithoutRenderer = new DocsScenarioAnnotationWriter();
        var missingEx = await Assert.ThrowsAsync<GraftException>(() =>
            writerWithoutRenderer.WriteAsync(shot, op, bakedPath, sidecarPath, map, CancellationToken.None)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, missingEx.Code);
        Assert.Contains("IAnnotationRenderer", missingEx.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(bakedPath));
        Assert.False(File.Exists(sidecarPath));

        var sentinel = new byte[] { 0x89, 0x50, 0x4E, 0x47, 7, 7, 7, 7 };
        var renderer = new StubRenderer(sentinel);
        var writerWithRenderer = new DocsScenarioAnnotationWriter(renderer);
        await writerWithRenderer.WriteAsync(shot, op, bakedPath, sidecarPath, map, CancellationToken.None);

        Assert.True(renderer.WasCalled);
        Assert.Equal(sentinel, await File.ReadAllBytesAsync(bakedPath));
        var sidecar = await SidecarJson.ReadAsync(sidecarPath);
        Assert.Equal(1, sidecar.V);
        Assert.Equal("baked.png", sidecar.Image.Path);
    }

    /// <summary>
    /// WriteAsync rejects unsupported formats, missing or invalid annotation fields, and missing resolved target ids.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for SaveButton
    /// - Invalid ScreenshotOperation / targetIds combinations covering format, type, label, placement, step, mode, and target ids
    ///
    /// Steps:
    /// - Call WriteAsync for each invalid case
    ///
    /// Expected:
    /// - Every case throws GraftException with code action.failed
    /// </remarks>
    [Fact]
    public async Task WriteAsync_InvalidFormatOrAnnotations_ThrowsActionFailed()
    {
        var shot = CreateBoundsScreenshot(("SaveButton", "SaveButton", 20, 40, 100, 36));
        var outputPath = Path.Combine(_root, "invalid.svg");
        var writer = new DocsScenarioAnnotationWriter();
        var emptyMap = new Dictionary<int, (string?, string?, string?)>();
        var singleMap = new Dictionary<int, (string?, string?, string?)> { [0] = ("SaveButton", null, null) };
        var arrowMissingToMap = new Dictionary<int, (string?, string?, string?)> { [0] = (null, "SaveButton", null) };
        var arrowMissingFromMap = new Dictionary<int, (string?, string?, string?)> { [0] = (null, null, "SaveButton") };
        var missingTargetMap = new Dictionary<int, (string?, string?, string?)> { [0] = (null, null, null) };

        (ScreenshotOperation Op, IReadOnlyDictionary<int, (string?, string?, string?)> Map)[] cases =
        [
            (new ScreenshotOperation(outputPath, Format: "webp"), emptyMap),
            (new ScreenshotOperation(outputPath, Format: "svg", Annotations: [null!]), singleMap),
            (new ScreenshotOperation(outputPath, Format: "svg", Annotations: [new ScreenshotAnnotationSpec(string.Empty)]), singleMap),
            (new ScreenshotOperation(outputPath, Format: "svg", Annotations: [new ScreenshotAnnotationSpec("stamp")]), singleMap),
            (new ScreenshotOperation(outputPath, Format: "svg", Annotations: [new ScreenshotAnnotationSpec("highlight")]), emptyMap),
            (new ScreenshotOperation(outputPath, Format: "svg", Annotations: [new ScreenshotAnnotationSpec("highlight")]), missingTargetMap),
            (new ScreenshotOperation(outputPath, Format: "svg", Annotations: [new ScreenshotAnnotationSpec("callout")]), singleMap),
            (
                new ScreenshotOperation(
                    outputPath,
                    Format: "svg",
                    Annotations: [new ScreenshotAnnotationSpec("callout", Label: "Save", Placement: "diagonal")]
                ),
                singleMap
            ),
            (new ScreenshotOperation(outputPath, Format: "svg", Annotations: [new ScreenshotAnnotationSpec("badge", Step: null)]), singleMap),
            (new ScreenshotOperation(outputPath, Format: "svg", Annotations: [new ScreenshotAnnotationSpec("badge", Step: 0)]), singleMap),
            (new ScreenshotOperation(outputPath, Format: "svg", Annotations: [new ScreenshotAnnotationSpec("arrow")]), arrowMissingFromMap),
            (new ScreenshotOperation(outputPath, Format: "svg", Annotations: [new ScreenshotAnnotationSpec("arrow")]), arrowMissingToMap),
            (new ScreenshotOperation(outputPath, Format: "svg", Annotations: [new ScreenshotAnnotationSpec("redact", Mode: "Mosaic")]), singleMap),
        ];

        foreach (var (op, map) in cases)
        {
            var ex = await Assert.ThrowsAsync<GraftException>(() => writer.WriteAsync(shot, op, outputPath, null, map, CancellationToken.None));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
    }

    /// <summary>
    /// ScenarioRunner with DocsScenarioAnnotationWriter forwards dpi and targets over the wire and preserves DPI in SVG, sidecar, and bakedPng outputs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON containing annotated svg (dpi=144.0) and bakedPng (dpi=192.0) screenshot steps with sidecar paths
    /// - In-memory named-pipe mock agent recording screenshot RPC params and echoing dpiX/dpiY and matching bounds
    /// - DocsScenarioAnnotationWriter configured with a recording IAnnotationRenderer
    ///
    /// Steps:
    /// - Parse the scenario JSON with ScenarioJson.Parse
    /// - Execute ScenarioRunner.RunAsync with DocsScenarioAnnotationWriter
    ///
    /// Expected:
    /// - Agent receives dpi=144.0 with deduplicated targets ["target-1", "target-2"] for svg and dpi=192.0 with ["target-1"] for bakedPng
    /// - SVG parses as XML and its v:1 sidecar records dpiX=144.0, dpiY=144.0, two bounds, and two annotations
    /// - IAnnotationRenderer receives an AnnotatedScreenshot with DpiX=192.0 and DpiY=192.0, baked PNG bytes are written, and baked sidecar records dpiX=192.0 and dpiY=192.0
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_WithDocsWriter_ForwardsDpiForSvgSidecarAndBakedPng()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.exe" },
                {
                  "action": "screenshot",
                  "path": "out/doc.svg",
                  "paddingPx": 4,
                  "background": "white",
                  "format": "svg",
                  "sidecarPath": "out/doc.graft.json",
                  "dpi": 144.0,
                  "layoutMode": "bestEffort",
                  "annotations": [
                    { "type": "redact", "automationId": "target-1", "mode": "Solid" },
                    { "type": "callout", "target": { "name": "Save" }, "label": "Save changes", "placement": "top" }
                  ]
                },
                {
                  "action": "screenshot",
                  "path": "out/baked.png",
                  "format": "bakedPng",
                  "sidecarPath": "out/baked.graft.json",
                  "dpi": 192.0,
                  "annotations": [
                    { "type": "highlight", "automationId": "target-1", "spotlight": true }
                  ]
                }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var pipeName = "graft-docs-writer-dpi-" + Guid.NewGuid().ToString("N");
        var capturedParams = new List<JsonElement?>();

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

                for (var i = 0; i < 2; i++)
                {
                    var req = await JsonMessageCodec.ReadRequestAsync(server);
                    capturedParams.Add(req.Params?.Clone());

                    double? echoDpi = null;
                    var bounds = new List<ScreenshotElementBounds>();
                    if (req.Params is { ValueKind: JsonValueKind.Object } paramsEl)
                    {
                        if (paramsEl.TryGetProperty("dpi", out var dpiEl) && dpiEl.TryGetDouble(out var parsedDpi))
                        {
                            echoDpi = parsedDpi;
                        }

                        if (paramsEl.TryGetProperty("targets", out var targetsEl))
                        {
                            var x = 10;
                            foreach (var target in targetsEl.EnumerateArray())
                            {
                                var id = target.GetProperty("id").GetString()!;
                                bounds.Add(
                                    new ScreenshotElementBounds
                                    {
                                        Id = id,
                                        X = x,
                                        Y = 20,
                                        Width = 80,
                                        Height = 30,
                                    }
                                );
                                x += 100;
                            }
                        }
                    }

                    var meta = new ScreenshotResult
                    {
                        Format = "png",
                        Width = 300,
                        Height = 120,
                        PixelWidth = 300,
                        PixelHeight = 120,
                        DpiX = echoDpi,
                        DpiY = echoDpi,
                        ByteLength = MinimalPng.Length,
                        Bounds = bounds,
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
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException)
            {
                // Client disconnected.
            }
        });

        var sentinel = new byte[] { 0x89, 0x50, 0x4E, 0x47, 5, 6, 7, 8 };
        var renderer = new StubRenderer(sentinel);
        var writer = new DocsScenarioAnnotationWriter(renderer);

        await ScenarioRunner.RunAsync(
            scenario,
            new ScenarioRunOptions { WorkingDirectory = _root, AnnotationWriter = writer },
            async (_, ct) =>
            {
                var connection = await AgentConnection.ConnectAsync(pipeName, "test-token", TimeSpan.FromSeconds(5), ct);
                return new GraftSession(new Process(), connection);
            }
        );

        await agentTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, capturedParams.Count);
        Assert.Equal(144.0, capturedParams[0]!.Value.GetProperty("dpi").GetDouble());
        Assert.Equal(4, capturedParams[0]!.Value.GetProperty("paddingPx").GetInt32());
        Assert.Equal("white", capturedParams[0]!.Value.GetProperty("background").GetString());
        Assert.Equal(
            ["target-1", "target-2"],
            capturedParams[0]!.Value.GetProperty("targets").EnumerateArray().Select(t => t.GetProperty("id").GetString()!)
        );

        Assert.Equal(192.0, capturedParams[1]!.Value.GetProperty("dpi").GetDouble());
        Assert.Equal(["target-1"], capturedParams[1]!.Value.GetProperty("targets").EnumerateArray().Select(t => t.GetProperty("id").GetString()!));

        var svgPath = Path.Combine(_root, "out", "doc.svg");
        var svgSidecarPath = Path.Combine(_root, "out", "doc.graft.json");
        Assert.Equal("svg", XDocument.Parse(await File.ReadAllTextAsync(svgPath)).Root?.Name.LocalName);
        var svgSidecar = await SidecarJson.ReadAsync(svgSidecarPath);
        Assert.Equal(1, svgSidecar.V);
        Assert.Equal(144.0, svgSidecar.Image.DpiX);
        Assert.Equal(144.0, svgSidecar.Image.DpiY);
        Assert.Equal("white", svgSidecar.Image.Background);
        Assert.Equal(2, svgSidecar.Bounds.Count);
        Assert.Equal(2, svgSidecar.Annotations.Count);

        var bakedPath = Path.Combine(_root, "out", "baked.png");
        var bakedSidecarPath = Path.Combine(_root, "out", "baked.graft.json");
        Assert.True(renderer.WasCalled);
        Assert.NotNull(renderer.LastDocument);
        Assert.Equal(192.0, renderer.LastDocument.Screenshot.DpiX);
        Assert.Equal(192.0, renderer.LastDocument.Screenshot.DpiY);
        Assert.Equal(sentinel, await File.ReadAllBytesAsync(bakedPath));
        var bakedSidecar = await SidecarJson.ReadAsync(bakedSidecarPath);
        Assert.Equal(1, bakedSidecar.V);
        Assert.Equal("baked.png", bakedSidecar.Image.Path);
        Assert.Equal(192.0, bakedSidecar.Image.DpiX);
        Assert.Equal(192.0, bakedSidecar.Image.DpiY);
        Assert.Single(bakedSidecar.Annotations);
    }

    /// <summary>
    /// WriteAsync with ScenarioScreenshotTargetMap writes SVG and v:1 sidecar JSON for union targets, pixel rects,
    /// mixed arrow endpoints, and highlight border placement/offset overrides.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 400x240 screenshot containing bounds for A (10, 20, 80, 30) and B (120, 40, 90, 40)
    /// - ScreenshotOperation with highlight (targets union + outside border + 4px offset), redact (explicit rect), and arrow (fromTargets -> toRect)
    ///
    /// Steps:
    /// - Build capture options and ScenarioScreenshotTargetMap via ScenarioRunner.BuildScreenshotCaptureOptions
    /// - Invoke DocsScenarioAnnotationWriter.WriteAsync with the targetMap overload
    ///
    /// Expected:
    /// - Output SVG contains expanded Outside highlight rect for union (10, 20, 200, 60) with data-graft-target="A,B"
    /// - Sidecar JSON preserves v:1, targetIds, borderPlacement="outside", borderOffsetPx=4, rect, fromTargetIds, and toRect
    /// </remarks>
    [Fact]
    public async Task WriteAsync_TargetMapWithUnionTargetsRectsAndBorderPlacement_WritesSvgAndSidecar()
    {
        var shot = CreateBoundsScreenshot(("A", "A", 10, 20, 80, 30), ("B", "B", 120, 40, 90, 40));
        var svgPath = Path.Combine(_root, "unified.svg");
        var sidecarPath = Path.Combine(_root, "unified.graft.json");
        var op = new ScreenshotOperation(
            svgPath,
            Format: ScreenshotOutputFormat.Svg,
            SidecarPath: sidecarPath,
            Annotations:
            [
                new ScreenshotAnnotationSpec("highlight", Spotlight: true)
                {
                    Targets = [Selector.ByAutomationId("A"), Selector.ByAutomationId("B")],
                    BorderPlacement = "outside",
                    BorderOffsetPx = 4,
                },
                new ScreenshotAnnotationSpec("redact", Mode: "Solid") { Rect = new ScreenshotRect(250, 100, 100, 40) },
                new ScreenshotAnnotationSpec("arrow", Label: "Next")
                {
                    FromTargets = [Selector.ByAutomationId("A"), Selector.ByAutomationId("B")],
                    ToRect = new ScreenshotRect(250, 100, 100, 40),
                },
            ]
        );
        var (_, targetMap) = ScenarioRunner.BuildScreenshotCaptureOptions(op);

        IScenarioAnnotationWriter writer = new DocsScenarioAnnotationWriter();
        await writer.WriteAsync(shot, op, svgPath, sidecarPath, targetMap, CancellationToken.None);

        XNamespace svgNs = "http://www.w3.org/2000/svg";
        var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(svgPath));
        var highlight = svgDoc.Descendants(svgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "highlight");
        Assert.Equal("A,B", highlight.Attribute("data-graft-target")?.Value);

        // Union is (10, 20, 200, 60); Outside with default sw=3, d=4 => delta=5.5 => (4.5, 14.5, 211, 71).
        Assert.Equal("4.5", highlight.Attribute("x")?.Value);
        Assert.Equal("14.5", highlight.Attribute("y")?.Value);
        Assert.Equal("211", highlight.Attribute("width")?.Value);
        Assert.Equal("71", highlight.Attribute("height")?.Value);

        var sidecar = await SidecarJson.ReadAsync(sidecarPath);
        Assert.Equal(1, sidecar.V);
        Assert.Equal(["A", "B"], sidecar.Annotations[0].TargetIds);
        Assert.Equal("outside", sidecar.Annotations[0].BorderPlacement);
        Assert.Equal(4.0, sidecar.Annotations[0].BorderOffsetPx);
        Assert.Equal(new ScreenshotRect(250, 100, 100, 40), sidecar.Annotations[1].Rect);
        Assert.Equal(["A", "B"], sidecar.Annotations[2].FromTargetIds);
        Assert.Equal(new ScreenshotRect(250, 100, 100, 40), sidecar.Annotations[2].ToRect);
    }

    /// <summary>
    /// WriteAsync fails fast with GraftException action.failed without writing files when rects exceed screenshot bounds,
    /// union members are missing, targeting slots conflict, or borderPlacement/borderOffsetPx are invalid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 400x240 screenshot containing bounds for only "A"
    /// - Invalid operations covering out-of-bounds rect, missing union member, dual targets, empty union, invalid borderPlacement, negative offset, and borderPlacement on callout
    ///
    /// Steps:
    /// - Invoke DocsScenarioAnnotationWriter.WriteAsync for each invalid case
    ///
    /// Expected:
    /// - Every case throws GraftException with code action.failed and creates no output file
    /// </remarks>
    [Fact]
    public async Task WriteAsync_InvalidRectMissingUnionMemberOrBorderOptions_ThrowsActionFailedWithoutWritingFiles()
    {
        var shot = CreateBoundsScreenshot(("A", "A", 10, 20, 80, 30));
        var writer = new DocsScenarioAnnotationWriter();

        (ScreenshotOperation Op, ScenarioScreenshotTargetMap Map)[] cases =
        [
            (
                new ScreenshotOperation(
                    Path.Combine(_root, "oob-rect.svg"),
                    Format: ScreenshotOutputFormat.Svg,
                    Annotations: [new ScreenshotAnnotationSpec("highlight") { Rect = new ScreenshotRect(350, 0, 100, 20) }]
                ),
                new ScenarioScreenshotTargetMap(new Dictionary<int, ScenarioAnnotationTargets> { [0] = ScenarioAnnotationTargets.Empty })
            ),
            (
                new ScreenshotOperation(
                    Path.Combine(_root, "missing-union.svg"),
                    Format: ScreenshotOutputFormat.Svg,
                    Annotations:
                    [
                        new ScreenshotAnnotationSpec("highlight") { Targets = [Selector.ByAutomationId("A"), Selector.ByAutomationId("Missing")] },
                    ]
                ),
                new ScenarioScreenshotTargetMap(new Dictionary<int, ScenarioAnnotationTargets> { [0] = new() { TargetIds = ["A", "Missing"] } })
            ),
            (
                new ScreenshotOperation(
                    Path.Combine(_root, "dual-target.svg"),
                    Format: ScreenshotOutputFormat.Svg,
                    Annotations:
                    [
                        new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("A")) { Rect = new ScreenshotRect(0, 0, 20, 20) },
                    ]
                ),
                new ScenarioScreenshotTargetMap(new Dictionary<int, ScenarioAnnotationTargets> { [0] = new() { TargetId = "A" } })
            ),
            (
                new ScreenshotOperation(
                    Path.Combine(_root, "empty-union.svg"),
                    Format: ScreenshotOutputFormat.Svg,
                    Annotations: [new ScreenshotAnnotationSpec("highlight") { Targets = [] }]
                ),
                new ScenarioScreenshotTargetMap(new Dictionary<int, ScenarioAnnotationTargets> { [0] = new() { TargetIds = [] } })
            ),
            (
                new ScreenshotOperation(
                    Path.Combine(_root, "bad-placement.svg"),
                    Format: ScreenshotOutputFormat.Svg,
                    Annotations: [new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("A")) { BorderPlacement = "outer" }]
                ),
                new ScenarioScreenshotTargetMap(new Dictionary<int, ScenarioAnnotationTargets> { [0] = new() { TargetId = "A" } })
            ),
            (
                new ScreenshotOperation(
                    Path.Combine(_root, "neg-offset.svg"),
                    Format: ScreenshotOutputFormat.Svg,
                    Annotations: [new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("A")) { BorderOffsetPx = -1 }]
                ),
                new ScenarioScreenshotTargetMap(new Dictionary<int, ScenarioAnnotationTargets> { [0] = new() { TargetId = "A" } })
            ),
            (
                new ScreenshotOperation(
                    Path.Combine(_root, "callout-border.svg"),
                    Format: ScreenshotOutputFormat.Svg,
                    Annotations:
                    [
                        new ScreenshotAnnotationSpec("callout", Target: Selector.ByAutomationId("A"), Label: "Hi") { BorderPlacement = "outside" },
                    ]
                ),
                new ScenarioScreenshotTargetMap(new Dictionary<int, ScenarioAnnotationTargets> { [0] = new() { TargetId = "A" } })
            ),
        ];

        foreach (var (op, map) in cases)
        {
            var ex = await Assert.ThrowsAsync<GraftException>(() => writer.WriteAsync(shot, op, op.Path, null, map, CancellationToken.None));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            Assert.False(File.Exists(op.Path));
        }
    }

    /// <summary>
    /// DocsScenarioAnnotationWriter maps strict AnnotationLayoutException to GraftException(action.failed) without creating output files, and honors avoid and bestEffort.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 400x240 screenshot with target-2 at (140, 10, 100, 36) where explicit placement="top" cannot fit under Strict mode
    /// - Screenshot with an explicit Avoid target and rect that leaves space on the bottom
    ///
    /// Steps:
    /// - Call WriteAsync under default Strict mode expecting GraftException(action.failed) with inner AnnotationLayoutException
    /// - Call WriteAsync with invalid layoutMode expecting GraftException(action.failed)
    /// - Call WriteAsync with explicit avoid selector/rect and placement="auto" under Strict mode
    ///
    /// Expected:
    /// - Strict failure throws GraftException(action.failed) wrapping AnnotationLayoutException and writes neither SVG nor sidecar
    /// - Invalid layoutMode throws GraftException(action.failed)
    /// - Explicit avoid selector and rect keep the placed callout disjoint from both avoided regions
    /// </remarks>
    [Fact]
    public async Task WriteAsync_StrictCollisionMapsToActionFailed_AndRespectsAvoidObstacles()
    {
        var shot = CreateBoundsScreenshot(("target-1", "Banner", 140, 56, 120, 60), ("target-2", "SaveButton", 140, 10, 100, 36));
        var failSvg = Path.Combine(_root, "strict-fail.svg");
        var failSidecar = Path.Combine(_root, "strict-fail.graft.json");
        var writer = new DocsScenarioAnnotationWriter();

        var crampedOp = new ScreenshotOperation(
            failSvg,
            Format: ScreenshotOutputFormat.Svg,
            SidecarPath: failSidecar,
            Annotations:
            [
                new ScreenshotAnnotationSpec("callout", Target: Selector.ByAutomationId("SaveButton"), Label: "Save changes", Placement: "top"),
            ]
        );
        var map = new Dictionary<int, (string? TargetId, string? FromId, string? ToId)> { [0] = ("target-2", null, null) };

        var ex = await Assert.ThrowsAsync<GraftException>(() =>
            writer.WriteAsync(shot, crampedOp, failSvg, failSidecar, map, CancellationToken.None)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.IsType<AnnotationLayoutException>(ex.InnerException);
        Assert.False(File.Exists(failSvg));
        Assert.False(File.Exists(failSidecar));

        var badModeOp = crampedOp with { LayoutMode = "loose" };
        var badModeEx = await Assert.ThrowsAsync<GraftException>(() =>
            writer.WriteAsync(shot, badModeOp, failSvg, null, map, CancellationToken.None)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, badModeEx.Code);

        var okSvg = Path.Combine(_root, "avoid-ok.svg");
        var avoidOp = new ScreenshotOperation(
            okSvg,
            Format: ScreenshotOutputFormat.Svg,
            Annotations: [new ScreenshotAnnotationSpec("callout", Target: Selector.ByAutomationId("SaveButton"), Label: "Save", Placement: "auto")]
        )
        {
            Avoid =
            [
                ScreenshotAvoidSpec.FromTarget(Selector.ByAutomationId("Banner")),
                ScreenshotAvoidSpec.FromRect(new ScreenshotRect(245, 0, 155, 100)),
            ],
        };
        await writer.WriteAsync(shot, avoidOp, okSvg, sidecarPath: null, map, CancellationToken.None);
        var doc = XDocument.Parse(await File.ReadAllTextAsync(okSvg));
        XNamespace svgNs = "http://www.w3.org/2000/svg";
        var calloutEl = doc.Descendants(svgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "callout");
        var placed = new PixelRect(
            double.Parse(calloutEl.Attribute("x")!.Value, System.Globalization.CultureInfo.InvariantCulture),
            double.Parse(calloutEl.Attribute("y")!.Value, System.Globalization.CultureInfo.InvariantCulture),
            double.Parse(calloutEl.Attribute("width")!.Value, System.Globalization.CultureInfo.InvariantCulture),
            double.Parse(calloutEl.Attribute("height")!.Value, System.Globalization.CultureInfo.InvariantCulture)
        );
        Assert.Equal(0, placed.OverlapArea(new PixelRect(140, 56, 120, 60)));
        Assert.Equal(0, placed.OverlapArea(new PixelRect(245, 0, 155, 100)));
    }

    private static Screenshot CreateBoundsScreenshot(params (string Id, string? AutomationId, int X, int Y, int Width, int Height)[] bounds) =>
        new(
            "png",
            400,
            240,
            MinimalPng,
            pixelWidth: 400,
            pixelHeight: 240,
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

    private sealed class StubRenderer(byte[] bytes) : IAnnotationRenderer
    {
        public bool WasCalled { get; private set; }

        public AnnotatedScreenshot? LastDocument { get; private set; }

        public byte[] RenderPng(AnnotatedScreenshot document)
        {
            WasCalled = true;
            LastDocument = document;
            return bytes;
        }
    }
}
