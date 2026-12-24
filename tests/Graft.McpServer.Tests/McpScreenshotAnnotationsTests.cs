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
    /// McpScreenshotAnnotationHelper.Prepare compiles annotations and DocsScenarioAnnotationWriter writes valid SVG, v:1 sidecar JSON, and baked PNGs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for SaveButton
    /// - One highlight and one callout annotation entry
    ///
    /// Steps:
    /// - Prepare annotation options and operation via McpScreenshotAnnotationHelper.Prepare
    /// - Write SVG + sidecar JSON via DocsScenarioAnnotationWriter
    /// - Request bakedPng without a renderer (expect explicit GraftException)
    /// - Request bakedPng with a recording IAnnotationRenderer
    ///
    /// Expected:
    /// - SVG parses cleanly as XML and sidecar JSON reports v:1
    /// - Missing renderer throws GraftException instead of writing an unannotated PNG
    /// - Registered renderer output bytes are written to disk
    /// </remarks>
    [Fact]
    public async Task PrepareAndWriteAsync_HandlesSvgSidecarAndBakedPngRendererRegistration()
    {
        var shot = CreateBoundsScreenshot(("SaveButton", "SaveButton", 260, 160, 100, 36));
        var svgPath = Path.Combine(_root, "doc.svg");
        var sidecarPath = Path.Combine(_root, "doc.graft.json");

        var (options, operation, targetIds) = McpScreenshotAnnotationHelper.Prepare(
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
            background: "transparent",
            ScreenshotOutputFormat.Svg,
            svgPath,
            sidecarPath
        );
        Assert.Equal(4, options.PaddingPx);
        Assert.Equal("transparent", options.Background);
        Assert.NotNull(options.Targets);
        Assert.Single(options.Targets);

        await new DocsScenarioAnnotationWriter().WriteAsync(shot, operation, svgPath, sidecarPath, targetIds, CancellationToken.None);

        var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(svgPath));
        Assert.Equal("svg", svgDoc.Root?.Name.LocalName);
        var sidecar = await SidecarJson.ReadAsync(sidecarPath);
        Assert.Equal(1, sidecar.V);
        Assert.Equal(2, sidecar.Annotations.Count);

        var bakedPath = Path.Combine(_root, "baked.png");
        var bakedOp = operation with { Path = bakedPath, Format = ScreenshotOutputFormat.BakedPng, SidecarPath = null };
        var missingEx = await Assert.ThrowsAsync<GraftException>(() =>
            new DocsScenarioAnnotationWriter().WriteAsync(shot, bakedOp, bakedPath, sidecarPath: null, targetIds, CancellationToken.None)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, missingEx.Code);
        Assert.Contains("IAnnotationRenderer", missingEx.Message, StringComparison.Ordinal);

        var sentinel = new byte[] { 0x89, 0x50, 0x4E, 0x47, 9, 9, 9, 9 };
        var fakeRenderer = new RecordingRenderer(sentinel);
        await new DocsScenarioAnnotationWriter(fakeRenderer).WriteAsync(
            shot,
            bakedOp,
            bakedPath,
            sidecarPath: null,
            targetIds,
            CancellationToken.None
        );
        Assert.True(fakeRenderer.WasCalled);
        Assert.Equal(sentinel, await File.ReadAllBytesAsync(bakedPath));
    }

    /// <summary>
    /// McpScreenshotAnnotationHelper.Prepare preserves MCP error codes and validation priority while delegating annotation validation to Graft.Docs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid paddingPx, background, callout label without selector, missing selector, dual selector, and png with annotations
    ///
    /// Steps:
    /// - Call McpScreenshotAnnotationHelper.Prepare for each invalid request
    /// - Call DocsScenarioAnnotationWriter.WriteAsync for the png-with-annotations request
    ///
    /// Expected:
    /// - paddingPx, background, missing callout label, and png-with-annotations throw GraftException action.failed
    /// - Missing and dual selectors throw GraftException selector.invalid
    /// </remarks>
    [Fact]
    public async Task Prepare_ErrorPriorityAndCodes_MatchExistingMcpContract()
    {
        var outputPath = Path.Combine(_root, "err.svg");

        var negPaddingEx = Assert.Throws<GraftException>(() =>
            McpScreenshotAnnotationHelper.Prepare(null, paddingPx: -1, background: null, ScreenshotOutputFormat.Png, outputPath, null)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, negPaddingEx.Code);
        Assert.Contains("paddingPx", negPaddingEx.Message, StringComparison.Ordinal);

        var badBgEx = Assert.Throws<GraftException>(() =>
            McpScreenshotAnnotationHelper.Prepare(null, paddingPx: null, background: "neon", ScreenshotOutputFormat.Png, outputPath, null)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, badBgEx.Code);
        Assert.Contains("background", badBgEx.Message, StringComparison.Ordinal);

        var missingLabelEx = Assert.Throws<GraftException>(() =>
            McpScreenshotAnnotationHelper.Prepare(
                [new McpScreenshotAnnotation { Type = "callout", Label = string.Empty }],
                paddingPx: null,
                background: null,
                ScreenshotOutputFormat.Svg,
                outputPath,
                null
            )
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, missingLabelEx.Code);
        Assert.Contains("label", missingLabelEx.Message, StringComparison.Ordinal);

        var missingSelectorEx = Assert.Throws<GraftException>(() =>
            McpScreenshotAnnotationHelper.Prepare(
                [new McpScreenshotAnnotation { Type = "highlight" }],
                paddingPx: null,
                background: null,
                ScreenshotOutputFormat.Svg,
                outputPath,
                null
            )
        );
        Assert.Equal(GraftErrorCodes.SelectorInvalid, missingSelectorEx.Code);

        var dualSelectorEx = Assert.Throws<GraftException>(() =>
            McpScreenshotAnnotationHelper.Prepare(
                [
                    new McpScreenshotAnnotation
                    {
                        Type = "highlight",
                        AutomationId = "A",
                        Target = Selector.ByAutomationId("B"),
                    },
                ],
                paddingPx: null,
                background: null,
                ScreenshotOutputFormat.Svg,
                outputPath,
                null
            )
        );
        Assert.Equal(GraftErrorCodes.SelectorInvalid, dualSelectorEx.Code);

        var pngEx = await Assert.ThrowsAsync<GraftException>(() =>
        {
            var (_, op, ids) = McpScreenshotAnnotationHelper.Prepare(
                [new McpScreenshotAnnotation { Type = "redact", AutomationId = "Secret" }],
                paddingPx: null,
                background: null,
                ScreenshotOutputFormat.Png,
                outputPath,
                null
            );
            return new DocsScenarioAnnotationWriter().WriteAsync(
                CreateBoundsScreenshot(("Secret", "Secret", 0, 0, 10, 10)),
                op,
                outputPath,
                null,
                ids,
                CancellationToken.None
            );
        });
        Assert.Equal(GraftErrorCodes.ActionFailed, pngEx.Code);
        Assert.Contains("svg", pngEx.Message, StringComparison.Ordinal);
        Assert.Contains("bakedPng", pngEx.Message, StringComparison.Ordinal);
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
    /// - Call DocsScenarioAnnotationWriter.WriteAsync with matching bounds
    ///
    /// Expected:
    /// - Distinct targets receive ids "target-1", "target-2", and "target-3"
    /// - Annotation 3 reuses "target-1"
    /// - Writing SVG succeeds without throwing ArgumentException
    /// </remarks>
    [Fact]
    public async Task Prepare_TargetIdCollisionWithFallback_AllocatesDistinctIds()
    {
        var svgPath = Path.Combine(_root, "collision.svg");
        var (options, operation, targetIds) = McpScreenshotAnnotationHelper.Prepare(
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
            background: null,
            ScreenshotOutputFormat.Svg,
            svgPath,
            sidecarPath: null
        );

        Assert.NotNull(options.Targets);
        Assert.Equal(["target-1", "target-2", "target-3"], options.Targets.Select(t => t.Id));
        Assert.Equal("target-1", targetIds[0].TargetId);
        Assert.Equal("target-2", targetIds[1].TargetId);
        Assert.Equal("target-3", targetIds[2].TargetId);
        Assert.Equal("target-1", targetIds[3].TargetId);

        var shot = CreateBoundsScreenshot(
            ("target-1", "target-1", 10, 10, 80, 30),
            ("target-2", null, 110, 10, 80, 30),
            ("target-3", "target-1", 210, 10, 80, 30)
        );
        await new DocsScenarioAnnotationWriter().WriteAsync(shot, operation, svgPath, sidecarPath: null, targetIds, CancellationToken.None);
        Assert.Equal("svg", XDocument.Parse(await File.ReadAllTextAsync(svgPath)).Root?.Name.LocalName);
    }

    /// <summary>
    /// DocsScenarioAnnotationWriter writes valid SVG and v:1 sidecar JSON for all five annotation types.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Screenshot containing bounds for "target-1" and "target-2"
    /// - ScreenshotOperation with format svg and highlight, callout, badge, arrow, and redact annotations
    /// - Matching target id map from annotation index to resolved target ids
    ///
    /// Steps:
    /// - Call DocsScenarioAnnotationWriter.WriteAsync without an IAnnotationRenderer
    ///
    /// Expected:
    /// - SVG parses cleanly as XML and sidecar JSON contains v:1, two bounds, and five annotations
    /// </remarks>
    [Fact]
    public async Task DocsScenarioAnnotationWriter_SvgAndSidecar_WritesValidOutputs()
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

        var writer = new DocsScenarioAnnotationWriter();
        await writer.WriteAsync(shot, op, op.Path, op.SidecarPath, targetIds, CancellationToken.None);

        var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(op.Path));
        Assert.Equal("svg", svgDoc.Root?.Name.LocalName);
        var sidecar = await SidecarJson.ReadAsync(op.SidecarPath!);
        Assert.Equal(1, sidecar.V);
        Assert.Equal(2, sidecar.Bounds.Count);
        Assert.Equal(5, sidecar.Annotations.Count);
    }

    /// <summary>
    /// DocsScenarioAnnotationWriter allows bounds-only png sidecar output, rejects annotated png, and handles bakedPng renderer presence.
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
    public async Task DocsScenarioAnnotationWriter_PngAndBakedPngContracts_AreEnforced()
    {
        var shot = CreateBoundsScreenshot(("SaveButton", "SaveButton", 20, 40, 100, 36));
        var writerWithoutRenderer = new DocsScenarioAnnotationWriter();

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
        var writerWithRenderer = new DocsScenarioAnnotationWriter(renderer);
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
