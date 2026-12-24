using System.Xml.Linq;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Docs;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Messages;
using Microsoft.Extensions.DependencyInjection;

namespace Graft.McpServer.Tests;

[Collection(McpUiCollection.Name)]
public sealed class McpScreenshotAnnotationsTests : IDisposable
{
    private static readonly byte[] MinimalPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "graft-mcp-shot-" + Guid.NewGuid().ToString("N"));

    public McpScreenshotAnnotationsTests()
    {
        Directory.CreateDirectory(_root);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, _root);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, null);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// McpPathPolicy rejects sidecarPath outside allowed roots for both direct tool calls and Scenario canonicalization.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS restricted to temp root
    ///
    /// Steps:
    /// - Call McpPathPolicy.EnsureAllowed on a traversal path with label "sidecarPath"
    /// - Call McpPathPolicy.CanonicalizeScenario with a valid screenshot path and a traversal sidecarPath
    ///
    /// Expected:
    /// - Both throw GraftException action.failed referencing sidecarPath
    /// </remarks>
    [Fact]
    public void SidecarPath_OutsideAllowedRoots_IsRejectedByMcpPathPolicy()
    {
        var escaped = Path.Combine(_root, "..", "escape.graft.json");
        var ex = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureAllowed(escaped, "sidecarPath"));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("sidecarPath", ex.Message, StringComparison.Ordinal);

        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new ScreenshotOperation(Path.Combine(_root, "ok.png"), SidecarPath: escaped)],
        };
        var scenarioEx = Assert.Throws<GraftException>(() => McpPathPolicy.CanonicalizeScenario(scenario, appPathOverride: null));
        Assert.Equal(GraftErrorCodes.ActionFailed, scenarioEx.Code);
        Assert.Contains("screenshot.sidecarPath", scenarioEx.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// McpScreenshotAnnotationHelper writes valid SVG overlays, v:1 sidecar JSON, and invokes a registered IAnnotationRenderer for bakedPng.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for SaveButton
    /// - One highlight and one callout annotation entry
    ///
    /// Steps:
    /// - Prepare annotation options and write SVG + sidecar JSON
    /// - Request bakedPng without a renderer (expect explicit GraftException)
    /// - Request bakedPng with a recording IAnnotationRenderer
    ///
    /// Expected:
    /// - SVG parses cleanly as XML and sidecar JSON reports v:1
    /// - Missing renderer throws GraftException instead of writing an unannotated PNG
    /// - Registered renderer output bytes are written to disk
    /// </remarks>
    [Fact]
    public async Task WriteOutputsAsync_HandlesSvgSidecarAndBakedPngRendererRegistration()
    {
        var shot = new Screenshot(
            "png",
            400,
            240,
            MinimalPng,
            pixelWidth: 400,
            pixelHeight: 240,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "SaveButton",
                    AutomationId = "SaveButton",
                    X = 260,
                    Y = 160,
                    Width = 100,
                    Height = 36,
                },
            ]
        );

        var (options, compiled) = McpScreenshotAnnotationHelper.Prepare(
            [
                new McpScreenshotAnnotation
                {
                    Type = "highlight",
                    AutomationId = "SaveButton",
                    Spotlight = true,
                },
                new McpScreenshotAnnotation
                {
                    Type = "callout",
                    AutomationId = "SaveButton",
                    Label = "Save",
                    Placement = "top",
                },
            ],
            paddingPx: 4,
            background: "transparent"
        );
        Assert.Equal(4, options.PaddingPx);
        Assert.Equal("transparent", options.Background);
        Assert.NotNull(options.Targets);
        Assert.Single(options.Targets);

        var svgPath = Path.Combine(_root, "doc.svg");
        var sidecarPath = Path.Combine(_root, "doc.graft.json");
        await McpScreenshotAnnotationHelper.WriteOutputsAsync(
            shot,
            svgPath,
            ScreenshotOutputFormat.Svg,
            sidecarPath,
            options.Background,
            compiled,
            renderer: null,
            CancellationToken.None
        );

        var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(svgPath));
        Assert.Equal("svg", svgDoc.Root?.Name.LocalName);
        var sidecar = await SidecarJson.ReadAsync(sidecarPath);
        Assert.Equal(1, sidecar.V);
        Assert.Equal(2, sidecar.Annotations.Count);

        var bakedPath = Path.Combine(_root, "baked.png");
        var missingEx = await Assert.ThrowsAsync<GraftException>(() =>
            McpScreenshotAnnotationHelper.WriteOutputsAsync(
                shot,
                bakedPath,
                ScreenshotOutputFormat.BakedPng,
                sidecarPath: null,
                options.Background,
                compiled,
                renderer: null,
                CancellationToken.None
            )
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, missingEx.Code);
        Assert.Contains("IAnnotationRenderer", missingEx.Message, StringComparison.Ordinal);

        var sentinel = new byte[] { 0x89, 0x50, 0x4E, 0x47, 9, 9, 9, 9 };
        var fakeRenderer = new RecordingRenderer(sentinel);
        await McpScreenshotAnnotationHelper.WriteOutputsAsync(
            shot,
            bakedPath,
            ScreenshotOutputFormat.BakedPng,
            sidecarPath: null,
            options.Background,
            compiled,
            fakeRenderer,
            CancellationToken.None
        );
        Assert.True(fakeRenderer.WasCalled);
        Assert.Equal(sentinel, await File.ReadAllBytesAsync(bakedPath));
    }

    /// <summary>
    /// EnsureAnnotationsSupportedForFormat rejects non-empty annotations for png while allowing svg, bakedPng, and unannotated png.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Format strings png, svg, and bakedPng paired with hasAnnotations true or false
    ///
    /// Steps:
    /// - Call McpScreenshotAnnotationHelper.EnsureAnnotationsSupportedForFormat for each case
    ///
    /// Expected:
    /// - Only png with hasAnnotations=true throws GraftException with code action.failed naming svg and bakedPng
    /// </remarks>
    [Fact]
    public void EnsureAnnotationsSupportedForFormat_ValidatesFormatAndAnnotations()
    {
        var ex = Assert.Throws<GraftException>(() =>
            McpScreenshotAnnotationHelper.EnsureAnnotationsSupportedForFormat(ScreenshotOutputFormat.Png, hasAnnotations: true)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("svg", ex.Message, StringComparison.Ordinal);
        Assert.Contains("bakedPng", ex.Message, StringComparison.Ordinal);

        McpScreenshotAnnotationHelper.EnsureAnnotationsSupportedForFormat(ScreenshotOutputFormat.Png, hasAnnotations: false);
        McpScreenshotAnnotationHelper.EnsureAnnotationsSupportedForFormat(ScreenshotOutputFormat.Svg, hasAnnotations: true);
        McpScreenshotAnnotationHelper.EnsureAnnotationsSupportedForFormat(ScreenshotOutputFormat.BakedPng, hasAnnotations: true);
    }

    /// <summary>
    /// WriteOutputsAsync rejects non-empty annotations for format png without writing PNG or sidecar files.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for ApiTokenBox
    /// - One redact annotation entry
    /// - Format set to png, with and without sidecarPath
    ///
    /// Steps:
    /// - Call McpScreenshotAnnotationHelper.WriteOutputsAsync
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed and writes neither the PNG nor the sidecar file
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteOutputsAsync_PngWithAnnotations_ThrowsWithoutWritingFiles(bool withSidecar)
    {
        var shot = CreateBoundsScreenshot(("ApiTokenBox", "ApiTokenBox", 10, 20, 120, 30));
        var (_, compiled) = McpScreenshotAnnotationHelper.Prepare(
            [
                new McpScreenshotAnnotation
                {
                    Type = "redact",
                    AutomationId = "ApiTokenBox",
                    Mode = "Solid",
                },
            ],
            paddingPx: null,
            background: null
        );

        var pngPath = Path.Combine(_root, withSidecar ? "rejected-sidecar.png" : "rejected.png");
        var sidecarPath = withSidecar ? Path.Combine(_root, "rejected.graft.json") : null;

        var ex = await Assert.ThrowsAsync<GraftException>(() =>
            McpScreenshotAnnotationHelper.WriteOutputsAsync(
                shot,
                pngPath,
                ScreenshotOutputFormat.Png,
                sidecarPath,
                background: null,
                compiled,
                renderer: null,
                CancellationToken.None
            )
        );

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
    /// WriteOutputsAsync allows bounds-only sidecarPath when format is png and annotations are empty.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for SaveButton
    /// - Empty annotations list and a sidecarPath
    ///
    /// Steps:
    /// - Call McpScreenshotAnnotationHelper.WriteOutputsAsync with format png
    ///
    /// Expected:
    /// - Writes raw PNG bytes and a v:1 sidecar JSON with one bound and zero annotations
    /// </remarks>
    [Fact]
    public async Task WriteOutputsAsync_PngWithBoundsOnlySidecar_WritesPngAndSidecar()
    {
        var shot = CreateBoundsScreenshot(("SaveButton", "SaveButton", 20, 40, 100, 36));
        var pngPath = Path.Combine(_root, "bounds.png");
        var sidecarPath = Path.Combine(_root, "bounds.graft.json");

        await McpScreenshotAnnotationHelper.WriteOutputsAsync(
            shot,
            pngPath,
            ScreenshotOutputFormat.Png,
            sidecarPath,
            background: null,
            [],
            renderer: null,
            CancellationToken.None
        );

        Assert.Equal(MinimalPng, await File.ReadAllBytesAsync(pngPath));
        var sidecar = await SidecarJson.ReadAsync(sidecarPath);
        Assert.Equal(1, sidecar.V);
        Assert.Single(sidecar.Bounds);
        Assert.Empty(sidecar.Annotations);
    }

    /// <summary>
    /// Prepare avoids target id collisions when an automation id equals a fallback target-N identifier.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Annotation 0 uses automationId "target-1"
    /// - Annotation 1 uses target { name = "Save" } without automationId
    /// - Annotation 2 uses target { automationId = "target-1", nth = 1 }
    /// - Annotation 3 repeats annotation 0
    ///
    /// Steps:
    /// - Call McpScreenshotAnnotationHelper.Prepare
    /// - Call McpScreenshotAnnotationHelper.BuildAnnotated with matching bounds
    ///
    /// Expected:
    /// - Distinct targets receive ids "target-1", "target-2", and "target-3"
    /// - Annotation 3 reuses "target-1"
    /// - BuildAnnotated succeeds without throwing ArgumentException
    /// </remarks>
    [Fact]
    public void Prepare_TargetIdCollisionWithFallback_AllocatesDistinctIds()
    {
        var (options, compiled) = McpScreenshotAnnotationHelper.Prepare(
            [
                new McpScreenshotAnnotation { Type = "highlight", AutomationId = "target-1" },
                new McpScreenshotAnnotation
                {
                    Type = "callout",
                    Target = new Selector { Name = "Save" },
                    Label = "Save",
                },
                new McpScreenshotAnnotation
                {
                    Type = "badge",
                    Target = new Selector { AutomationId = "target-1", Nth = 1 },
                    Step = 2,
                },
                new McpScreenshotAnnotation { Type = "redact", AutomationId = "target-1" },
            ],
            paddingPx: null,
            background: null
        );

        Assert.NotNull(options.Targets);
        Assert.Equal(["target-1", "target-2", "target-3"], options.Targets.Select(t => t.Id));
        Assert.Equal("target-1", compiled[0].TargetId);
        Assert.Equal("target-2", compiled[1].TargetId);
        Assert.Equal("target-3", compiled[2].TargetId);
        Assert.Equal("target-1", compiled[3].TargetId);

        var shot = CreateBoundsScreenshot(
            ("target-1", "target-1", 10, 10, 80, 30),
            ("target-2", null, 110, 10, 80, 30),
            ("target-3", "target-1", 210, 10, 80, 30)
        );
        var annotated = McpScreenshotAnnotationHelper.BuildAnnotated(shot, "doc.svg", background: null, compiled);
        Assert.Equal(3, annotated.Bounds.Count);
        Assert.Equal(4, annotated.Annotations.Count);
    }

    /// <summary>
    /// McpScenarioAnnotationWriter writes valid SVG and v:1 sidecar JSON for all five annotation types.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for "target-1" and "target-2"
    /// - ScreenshotOperation with format svg and highlight, callout, badge, arrow, and redact annotations
    /// - Matching target id map from annotation index to resolved target ids
    ///
    /// Steps:
    /// - Call McpScenarioAnnotationWriter.WriteAsync without an IAnnotationRenderer
    ///
    /// Expected:
    /// - SVG parses cleanly as XML and sidecar JSON contains v:1, two bounds, and five annotations
    /// </remarks>
    [Fact]
    public async Task ScenarioAnnotationWriter_SvgAndSidecar_WritesValidOutputs()
    {
        var shot = CreateBoundsScreenshot(("target-1", "target-1", 10, 10, 90, 30), ("target-2", null, 140, 10, 100, 36));
        var op = new ScreenshotOperation(
            Path.Combine(_root, "scenario.svg"),
            Format: ScreenshotOutputFormat.Svg,
            SidecarPath: Path.Combine(_root, "scenario.graft.json"),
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

        var writer = new McpScenarioAnnotationWriter();
        await writer.WriteAsync(shot, op, op.Path, op.SidecarPath, targetIds, CancellationToken.None);

        var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(op.Path));
        Assert.Equal("svg", svgDoc.Root?.Name.LocalName);
        var sidecar = await SidecarJson.ReadAsync(op.SidecarPath!);
        Assert.Equal(1, sidecar.V);
        Assert.Equal(2, sidecar.Bounds.Count);
        Assert.Equal(5, sidecar.Annotations.Count);
    }

    /// <summary>
    /// McpScenarioAnnotationWriter allows bounds-only png sidecar output, rejects annotated png, and handles bakedPng renderer presence.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for SaveButton
    ///
    /// Steps:
    /// - Call WriteAsync for png with empty annotations and sidecarPath
    /// - Call WriteAsync for png with a redact annotation
    /// - Call WriteAsync for bakedPng without a renderer and with a RecordingRenderer
    ///
    /// Expected:
    /// - Bounds-only png writes PNG and sidecar JSON
    /// - Annotated png throws GraftException without writing files
    /// - Missing bakedPng renderer throws GraftException naming IAnnotationRenderer
    /// - Registered renderer writes its output bytes
    /// </remarks>
    [Fact]
    public async Task ScenarioAnnotationWriter_PngAndBakedPngContracts_AreEnforced()
    {
        var shot = CreateBoundsScreenshot(("SaveButton", "SaveButton", 20, 40, 100, 36));
        var writerWithoutRenderer = new McpScenarioAnnotationWriter();

        var boundsPng = Path.Combine(_root, "scen-bounds.png");
        var boundsSidecar = Path.Combine(_root, "scen-bounds.graft.json");
        await writerWithoutRenderer.WriteAsync(
            shot,
            new ScreenshotOperation(boundsPng, Format: ScreenshotOutputFormat.Png, SidecarPath: boundsSidecar),
            boundsPng,
            boundsSidecar,
            new Dictionary<int, (string?, string?, string?)>(),
            CancellationToken.None
        );
        Assert.Equal(MinimalPng, await File.ReadAllBytesAsync(boundsPng));
        Assert.Empty((await SidecarJson.ReadAsync(boundsSidecar)).Annotations);

        var rejectedPng = Path.Combine(_root, "scen-rejected.png");
        var annotatedMap = new Dictionary<int, (string?, string?, string?)> { [0] = ("SaveButton", null, null) };
        var pngEx = await Assert.ThrowsAsync<GraftException>(() =>
            writerWithoutRenderer.WriteAsync(
                shot,
                new ScreenshotOperation(
                    rejectedPng,
                    Format: ScreenshotOutputFormat.Png,
                    Annotations: [new ScreenshotAnnotationSpec("redact", Target: Selector.ByAutomationId("SaveButton"))]
                ),
                rejectedPng,
                sidecarPath: null,
                annotatedMap,
                CancellationToken.None
            )
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, pngEx.Code);
        Assert.False(File.Exists(rejectedPng));

        var bakedPath = Path.Combine(_root, "scen-baked.png");
        var bakedOp = new ScreenshotOperation(
            bakedPath,
            Format: ScreenshotOutputFormat.BakedPng,
            Annotations: [new ScreenshotAnnotationSpec("highlight", Target: Selector.ByAutomationId("SaveButton"))]
        );
        var missingEx = await Assert.ThrowsAsync<GraftException>(() =>
            writerWithoutRenderer.WriteAsync(shot, bakedOp, bakedPath, sidecarPath: null, annotatedMap, CancellationToken.None)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, missingEx.Code);
        Assert.Contains("IAnnotationRenderer", missingEx.Message, StringComparison.Ordinal);

        var sentinel = new byte[] { 0x89, 0x50, 0x4E, 0x47, 7, 7, 7, 7 };
        var renderer = new RecordingRenderer(sentinel);
        var writerWithRenderer = new McpScenarioAnnotationWriter(renderer);
        await writerWithRenderer.WriteAsync(shot, bakedOp, bakedPath, sidecarPath: null, annotatedMap, CancellationToken.None);
        Assert.True(renderer.WasCalled);
        Assert.Equal(sentinel, await File.ReadAllBytesAsync(bakedPath));
    }

    /// <summary>
    /// GraftRunScenarioTool and GraftAtomicTools activate via DI both with and without IAnnotationRenderer registered.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ServiceCollection registering GraftSessionHub, GraftAtomicTools, and GraftRunScenarioTool
    ///
    /// Steps:
    /// - Build a provider without IAnnotationRenderer and resolve both tools
    /// - Build a second provider with a stub IAnnotationRenderer and resolve both tools
    ///
    /// Expected:
    /// - Both service providers resolve GraftRunScenarioTool and GraftAtomicTools without error
    /// </remarks>
    [Fact]
    public async Task GraftRunScenarioTool_DiActivation_SucceedsWithAndWithoutRenderer()
    {
        var servicesWithoutRenderer = new ServiceCollection();
        servicesWithoutRenderer.AddSingleton<GraftSessionHub>();
        servicesWithoutRenderer.AddSingleton<GraftAtomicTools>();
        servicesWithoutRenderer.AddSingleton<GraftRunScenarioTool>();
        await using (var provider = servicesWithoutRenderer.BuildServiceProvider())
        {
            Assert.NotNull(provider.GetRequiredService<GraftAtomicTools>());
            Assert.NotNull(provider.GetRequiredService<GraftRunScenarioTool>());
        }

        var servicesWithRenderer = new ServiceCollection();
        servicesWithRenderer.AddSingleton<GraftSessionHub>();
        servicesWithRenderer.AddSingleton<IAnnotationRenderer>(new RecordingRenderer(MinimalPng));
        servicesWithRenderer.AddSingleton<GraftAtomicTools>();
        servicesWithRenderer.AddSingleton<GraftRunScenarioTool>();
        await using (var provider = servicesWithRenderer.BuildServiceProvider())
        {
            Assert.NotNull(provider.GetRequiredService<GraftAtomicTools>());
            Assert.NotNull(provider.GetRequiredService<GraftRunScenarioTool>());
        }
    }

    /// <summary>
    /// McpScreenshotAnnotationHelper.Prepare forwards valid dpi and rejects invalid dpi with GraftException action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid dpi=144.0 and invalid dpi values (23.9, 960.1, 0, -96, NaN, infinities)
    ///
    /// Steps:
    /// - Call McpScreenshotAnnotationHelper.Prepare with valid and invalid dpi values
    ///
    /// Expected:
    /// - Valid dpi populates ScreenshotCaptureOptions.Dpi
    /// - Invalid dpi throws GraftException with code GraftErrorCodes.ActionFailed
    /// </remarks>
    [Fact]
    public void Prepare_ValidatesAndForwardsDpi()
    {
        var (valid, _) = McpScreenshotAnnotationHelper.Prepare(annotations: null, paddingPx: null, background: null, dpi: 144.0);
        Assert.Equal(144.0, valid.Dpi);

        foreach (var badDpi in new[] { 23.9, 960.1, 0.0, -96.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var ex = Assert.Throws<GraftException>(() =>
                McpScreenshotAnnotationHelper.Prepare(annotations: null, paddingPx: null, background: null, dpi: badDpi)
            );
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

    private sealed class RecordingRenderer : IAnnotationRenderer
    {
        private readonly byte[] _bytes;

        public RecordingRenderer(byte[] bytes) => _bytes = bytes;

        public bool WasCalled { get; private set; }

        public byte[] RenderPng(AnnotatedScreenshot document)
        {
            WasCalled = true;
            return _bytes;
        }
    }
}
