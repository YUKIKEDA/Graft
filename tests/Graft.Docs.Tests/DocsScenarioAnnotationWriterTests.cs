using System.Xml.Linq;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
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
        );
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

        public byte[] RenderPng(AnnotatedScreenshot document)
        {
            WasCalled = true;
            return bytes;
        }
    }
}
