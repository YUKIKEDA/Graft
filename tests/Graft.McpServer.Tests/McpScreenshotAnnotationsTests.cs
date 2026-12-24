using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Docs;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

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

        Selector[] filteredAnnotationTargets =
        [
            new Selector { ControlType = "Button", HasText = "Save" },
            new Selector { ControlType = "Panel", Has = Selector.ByName("Save") },
            new Selector { ControlType = "Panel", Child = Selector.ByName("Save") },
            new Selector { ControlType = "Panel", Descendant = Selector.ByName("Save") },
        ];
        foreach (var filteredTarget in filteredAnnotationTargets)
        {
            var filteredEx = Assert.Throws<GraftException>(() =>
                McpScreenshotAnnotationHelper.Prepare(
                    [new McpScreenshotAnnotation { Type = "highlight", Target = filteredTarget }],
                    paddingPx: null,
                    background: null,
                    ScreenshotOutputFormat.Svg,
                    outputPath,
                    null
                )
            );
            Assert.Equal(GraftErrorCodes.SelectorInvalid, filteredEx.Code);

            var filteredArrowEx = Assert.Throws<GraftException>(() =>
                McpScreenshotAnnotationHelper.Prepare(
                    [
                        new McpScreenshotAnnotation
                        {
                            Type = "arrow",
                            FromAutomationId = "A",
                            To = filteredTarget,
                        },
                    ],
                    paddingPx: null,
                    background: null,
                    ScreenshotOutputFormat.Svg,
                    outputPath,
                    null
                )
            );
            Assert.Equal(GraftErrorCodes.SelectorInvalid, filteredArrowEx.Code);
        }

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
        var (options, operation, targetMap) = McpScreenshotAnnotationHelper.Prepare(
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
        Assert.Equal("target-1", targetMap.Annotations[0].TargetId);
        Assert.Equal("target-2", targetMap.Annotations[1].TargetId);
        Assert.Equal("target-3", targetMap.Annotations[2].TargetId);
        Assert.Equal("target-1", targetMap.Annotations[3].TargetId);

        var shot = CreateBoundsScreenshot(
            ("target-1", "target-1", 10, 10, 80, 30),
            ("target-2", null, 110, 10, 80, 30),
            ("target-3", "target-1", 210, 10, 80, 30)
        );
        await new DocsScenarioAnnotationWriter().WriteAsync(shot, operation, svgPath, sidecarPath: null, targetMap, CancellationToken.None);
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

    /// <summary>
    /// McpScreenshotAnnotationHelper.Prepare forwards valid dpi into ScreenshotCaptureOptions and ScreenshotOperation and rejects invalid dpi with GraftException action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid dpi=144.0 with annotations and invalid dpi values (23.9, 960.1, 0, -96, NaN, infinities)
    ///
    /// Steps:
    /// - Call McpScreenshotAnnotationHelper.Prepare with valid and invalid dpi values
    /// - Canonicalize the resulting ScreenshotOperation through McpPathPolicy.CanonicalizeScenario
    ///
    /// Expected:
    /// - Valid dpi populates both ScreenshotCaptureOptions.Dpi and ScreenshotOperation.Dpi and survives McpPathPolicy.CanonicalizeScenario
    /// - Invalid dpi throws GraftException with code GraftErrorCodes.ActionFailed
    /// </remarks>
    [Fact]
    public void Prepare_ValidatesAndForwardsDpi()
    {
        var svgPath = Path.Combine(_root, "dpi.svg");
        var sidecarPath = Path.Combine(_root, "dpi.graft.json");

        var (validOptions, validOperation, targetMap) = McpScreenshotAnnotationHelper.Prepare(
            [new McpScreenshotAnnotation { Type = "highlight", AutomationId = "SaveButton" }],
            paddingPx: 6,
            background: "white",
            ScreenshotOutputFormat.Svg,
            svgPath,
            sidecarPath,
            dpi: 144.0
        );
        Assert.Equal(144.0, validOptions.Dpi);
        Assert.Equal(144.0, validOperation.Dpi);
        Assert.Equal(6, validOptions.PaddingPx);
        Assert.Equal("white", validOptions.Background);
        Assert.Equal("SaveButton", targetMap.Annotations[0].TargetId);

        var canonical = McpPathPolicy.CanonicalizeScenario(
            new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [validOperation] },
            appPathOverride: null
        );
        Assert.Equal(144.0, Assert.IsType<ScreenshotOperation>(canonical.Operations[0]).Dpi);

        foreach (var badDpi in new[] { 23.9, 960.1, 0.0, -96.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var ex = Assert.Throws<GraftException>(() =>
                McpScreenshotAnnotationHelper.Prepare(
                    annotations: null,
                    paddingPx: null,
                    background: null,
                    ScreenshotOutputFormat.Png,
                    svgPath,
                    sidecarPath: null,
                    dpi: badDpi
                )
            );
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
    }

    /// <summary>
    /// graft_screenshot forwards dpi through McpScreenshotAnnotationHelper and DocsScenarioAnnotationWriter for SVG, sidecar JSON, and bakedPng outputs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Open GraftSessionHub backed by a recording mock agent echoing dpiX/dpiY and requested target bounds
    /// - GraftAtomicTools constructed with a recording IAnnotationRenderer
    ///
    /// Steps:
    /// - Call tools.Screenshot with format="svg", sidecarPath, annotations, paddingPx=4, background="white", and dpi=144.0
    /// - Call tools.Screenshot with format="bakedPng", sidecarPath, annotations, and dpi=192.0
    /// - Call tools.Screenshot with format="svg", annotations, and invalid dpi=10.0
    ///
    /// Expected:
    /// - SVG call sends dpi=144.0 and deduplicated targets, returns dpiX/dpiY=144.0, and writes valid SVG plus sidecar JSON with dpiX/dpiY=144.0
    /// - bakedPng call sends dpi=192.0, invokes IAnnotationRenderer with DpiX/DpiY=192.0, writes baked PNG bytes, and writes sidecar JSON with dpiX/dpiY=192.0
    /// - Invalid dpi call returns IsError=true with action.failed without sending an RPC or creating files
    /// </remarks>
    [Fact]
    public async Task ScreenshotTool_AnnotatedSvgSidecarAndBakedPng_ForwardsDpiThroughDocsWriter()
    {
        var svgPath = Path.Combine(_root, "mcp-doc.svg");
        var svgSidecar = Path.Combine(_root, "mcp-doc.graft.json");
        var bakedPath = Path.Combine(_root, "mcp-baked.png");
        var bakedSidecar = Path.Combine(_root, "mcp-baked.graft.json");
        var rejectedPath = Path.Combine(_root, "mcp-rejected.svg");

        var capturedParams = new List<JsonElement?>();
        await using var hub = new GraftSessionHub();
        var pipeName = "graft-mcp-annot-dpi-" + Guid.NewGuid().ToString("N");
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

                while (true)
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
                        Width = 400,
                        Height = 240,
                        PixelWidth = 400,
                        PixelHeight = 240,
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

        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        var sessionCtor = typeof(GraftSession).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(Process), typeof(AgentConnection), typeof(TimelineOptions)],
            modifiers: null
        )!;
        hub.SetSession((GraftSession)sessionCtor.Invoke([new Process(), connection, null]));

        var sentinel = new byte[] { 0x89, 0x50, 0x4E, 0x47, 4, 3, 2, 1 };
        var fakeRenderer = new RecordingRenderer(sentinel);

        try
        {
            var tools = new GraftAtomicTools(hub, fakeRenderer);

            var svgResult = await tools.Screenshot(
                path: svgPath,
                paddingPx: 4,
                background: "white",
                format: ScreenshotOutputFormat.Svg,
                sidecarPath: svgSidecar,
                annotations:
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
                        Target = Selector.ByName("Submit"),
                        Label = "Submit",
                        Placement = "top",
                    },
                ],
                dpi: 144.0,
                layoutMode: ScreenshotLayoutModes.BestEffort
            );
            Assert.False(svgResult.IsError ?? false);
            var svgPayloadText = string.Join("\n", svgResult.Content.OfType<TextContentBlock>().Select(b => b.Text));
            using (var doc = JsonDocument.Parse(svgPayloadText))
            {
                Assert.Equal(ScreenshotOutputFormat.Svg, doc.RootElement.GetProperty("format").GetString());
                Assert.Equal(144.0, doc.RootElement.GetProperty("dpiX").GetDouble());
                Assert.Equal(144.0, doc.RootElement.GetProperty("dpiY").GetDouble());
            }

            var bakedResult = await tools.Screenshot(
                path: bakedPath,
                format: ScreenshotOutputFormat.BakedPng,
                sidecarPath: bakedSidecar,
                annotations: [new McpScreenshotAnnotation { Type = "highlight", AutomationId = "SaveButton" }],
                dpi: 192.0
            );
            Assert.False(bakedResult.IsError ?? false);
            var bakedPayloadText = string.Join("\n", bakedResult.Content.OfType<TextContentBlock>().Select(b => b.Text));
            using (var doc = JsonDocument.Parse(bakedPayloadText))
            {
                Assert.Equal(ScreenshotOutputFormat.BakedPng, doc.RootElement.GetProperty("format").GetString());
                Assert.Equal(192.0, doc.RootElement.GetProperty("dpiX").GetDouble());
                Assert.Equal(192.0, doc.RootElement.GetProperty("dpiY").GetDouble());
            }

            var badResult = await tools.Screenshot(
                path: rejectedPath,
                format: ScreenshotOutputFormat.Svg,
                annotations: [new McpScreenshotAnnotation { Type = "highlight", AutomationId = "SaveButton" }],
                dpi: 10.0
            );
            Assert.True(badResult.IsError);
            var badText = string.Join("\n", badResult.Content.OfType<TextContentBlock>().Select(b => b.Text));
            Assert.Contains(GraftErrorCodes.ActionFailed, badText, StringComparison.Ordinal);
            Assert.False(File.Exists(rejectedPath));

            Assert.Equal(2, capturedParams.Count);
            Assert.Equal(144.0, capturedParams[0]!.Value.GetProperty("dpi").GetDouble());
            Assert.Equal(4, capturedParams[0]!.Value.GetProperty("paddingPx").GetInt32());
            Assert.Equal("white", capturedParams[0]!.Value.GetProperty("background").GetString());
            Assert.Equal(
                ["SaveButton", "target-1"],
                capturedParams[0]!.Value.GetProperty("targets").EnumerateArray().Select(t => t.GetProperty("id").GetString()!)
            );
            Assert.Equal(192.0, capturedParams[1]!.Value.GetProperty("dpi").GetDouble());
            Assert.Equal(
                ["SaveButton"],
                capturedParams[1]!.Value.GetProperty("targets").EnumerateArray().Select(t => t.GetProperty("id").GetString()!)
            );

            Assert.Equal("svg", XDocument.Parse(await File.ReadAllTextAsync(svgPath)).Root?.Name.LocalName);
            var parsedSvgSidecar = await SidecarJson.ReadAsync(svgSidecar);
            Assert.Equal(1, parsedSvgSidecar.V);
            Assert.Equal(144.0, parsedSvgSidecar.Image.DpiX);
            Assert.Equal(144.0, parsedSvgSidecar.Image.DpiY);
            Assert.Equal("white", parsedSvgSidecar.Image.Background);
            Assert.Equal(2, parsedSvgSidecar.Bounds.Count);
            Assert.Equal(2, parsedSvgSidecar.Annotations.Count);

            Assert.True(fakeRenderer.WasCalled);
            Assert.NotNull(fakeRenderer.LastDocument);
            Assert.Equal(192.0, fakeRenderer.LastDocument.Screenshot.DpiX);
            Assert.Equal(192.0, fakeRenderer.LastDocument.Screenshot.DpiY);
            Assert.Equal(sentinel, await File.ReadAllBytesAsync(bakedPath));
            var parsedBakedSidecar = await SidecarJson.ReadAsync(bakedSidecar);
            Assert.Equal(1, parsedBakedSidecar.V);
            Assert.Equal("mcp-baked.png", parsedBakedSidecar.Image.Path);
            Assert.Equal(192.0, parsedBakedSidecar.Image.DpiX);
            Assert.Equal(192.0, parsedBakedSidecar.Image.DpiY);
            Assert.Single(parsedBakedSidecar.Annotations);
        }
        finally
        {
            await hub.DisposeAsync();
            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// Graft.Core, Graft.Docs, and Graft.McpServer keep zero SkiaSharp assembly references.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Loaded Graft.Core, Graft.Docs, and Graft.McpServer assemblies
    ///
    /// Steps:
    /// - Inspect Assembly.GetReferencedAssemblies on each assembly
    ///
    /// Expected:
    /// - None of the three assemblies references SkiaSharp
    /// </remarks>
    [Fact]
    public void CoreDocsAndMcpServer_HaveZeroSkiaSharpDependencies()
    {
        foreach (var assembly in new[] { typeof(ScreenshotRect).Assembly, typeof(AnnotatedScreenshot).Assembly, typeof(GraftAtomicTools).Assembly })
        {
            Assert.DoesNotContain(
                assembly.GetReferencedAssemblies(),
                r => r.Name is not null && r.Name.Contains("SkiaSharp", StringComparison.OrdinalIgnoreCase)
            );
        }
    }

    /// <summary>
    /// McpScreenshotAnnotationHelper.Prepare handles union targets, explicit pixel rects, mixed arrow sides,
    /// and highlight borderPlacement/borderOffsetPx, and rejects mutual-exclusion, wire-filter, and bounds violations.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid MCP annotations serialized/deserialized through JSON with targets, rect, fromTargets, toRect, borderPlacement, and borderOffsetPx
    /// - Invalid MCP annotations covering mutual exclusion, empty targets, filtered selector in targets, invalid borderPlacement/offset, and out-of-bounds rect
    ///
    /// Steps:
    /// - Deserialize valid MCP annotations, call McpScreenshotAnnotationHelper.Prepare, and write SVG + sidecar via DocsScenarioAnnotationWriter
    /// - Call Prepare and WriteAsync on each invalid input
    ///
    /// Expected:
    /// - Valid annotations deduplicate targets, emit expanded Outside highlight SVG, and round-trip sidecar fields
    /// - Invalid inputs throw GraftException with SelectorInvalid or ActionFailed without writing files
    /// </remarks>
    [Fact]
    public async Task PrepareAndWriteAsync_UnionTargetsRectsAndBorderPlacement_WorksAndValidates()
    {
        const string annotationsJson = """
            [
              {
                "type": "highlight",
                "targets": [{ "automationId": "A" }, { "name": "B" }],
                "spotlight": true,
                "borderPlacement": "outside",
                "borderOffsetPx": 4
              },
              {
                "type": "redact",
                "rect": { "x": 10, "y": 20, "width": 50, "height": 30 },
                "mode": "Solid"
              },
              {
                "type": "arrow",
                "fromTargets": [{ "automationId": "A" }, { "name": "B" }],
                "toRect": { "x": 200, "y": 100, "width": 60, "height": 30 },
                "label": "Next"
              }
            ]
            """;

        var parsedAnnotations = JsonSerializer.Deserialize<McpScreenshotAnnotation[]>(
            annotationsJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        )!;
        var svgPath = Path.Combine(_root, "mcp-unified.svg");
        var sidecarPath = Path.Combine(_root, "mcp-unified.graft.json");

        var (options, operation, targetMap) = McpScreenshotAnnotationHelper.Prepare(
            parsedAnnotations,
            paddingPx: null,
            background: "white",
            ScreenshotOutputFormat.Svg,
            svgPath,
            sidecarPath
        );

        Assert.NotNull(options.Targets);
        Assert.Equal(["A", "target-1"], options.Targets.Select(t => t.Id));
        Assert.Equal(["A", "target-1"], targetMap.Annotations[0].TargetIds);
        Assert.Equal(["A", "target-1"], targetMap.Annotations[2].FromIds);

        var shot = CreateBoundsScreenshot(("A", "A", 10, 20, 80, 30), ("target-1", null, 110, 40, 70, 40));
        await new DocsScenarioAnnotationWriter().WriteAsync(shot, operation, svgPath, sidecarPath, targetMap, CancellationToken.None);

        XNamespace svgNs = "http://www.w3.org/2000/svg";
        var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(svgPath));
        var highlight = svgDoc.Descendants(svgNs + "rect").Single(e => e.Attribute("data-graft-annotation")?.Value == "highlight");
        Assert.Equal("A,target-1", highlight.Attribute("data-graft-target")?.Value);
        var sidecar = await SidecarJson.ReadAsync(sidecarPath);
        Assert.Equal("outside", sidecar.Annotations[0].BorderPlacement);
        Assert.Equal(4.0, sidecar.Annotations[0].BorderOffsetPx);
        Assert.Equal(["A", "target-1"], sidecar.Annotations[0].TargetIds);
        Assert.Equal(new ScreenshotRect(10, 20, 50, 30), sidecar.Annotations[1].Rect);
        Assert.Equal(new ScreenshotRect(200, 100, 60, 30), sidecar.Annotations[2].ToRect);

        // Mutual exclusion & selector validation.
        var errPath = Path.Combine(_root, "mcp-err.svg");
        (McpScreenshotAnnotation Annotation, string ExpectedCode)[] invalidCases =
        [
            (
                new McpScreenshotAnnotation
                {
                    Type = "highlight",
                    AutomationId = "A",
                    Rect = new ScreenshotRect(0, 0, 10, 10),
                },
                GraftErrorCodes.SelectorInvalid
            ),
            (new McpScreenshotAnnotation { Type = "highlight", Targets = [] }, GraftErrorCodes.SelectorInvalid),
            (
                new McpScreenshotAnnotation
                {
                    Type = "arrow",
                    FromAutomationId = "A",
                    FromRect = new ScreenshotRect(0, 0, 10, 10),
                    ToAutomationId = "B",
                },
                GraftErrorCodes.SelectorInvalid
            ),
            (
                new McpScreenshotAnnotation { Type = "highlight", Targets = [Selector.ByAutomationId("A").Filter(hasText: "X")] },
                GraftErrorCodes.SelectorInvalid
            ),
            (
                new McpScreenshotAnnotation
                {
                    Type = "highlight",
                    AutomationId = "A",
                    BorderPlacement = "outer",
                },
                GraftErrorCodes.ActionFailed
            ),
            (
                new McpScreenshotAnnotation
                {
                    Type = "highlight",
                    AutomationId = "A",
                    BorderOffsetPx = -1,
                },
                GraftErrorCodes.ActionFailed
            ),
            (new McpScreenshotAnnotation { Type = "highlight", Rect = new ScreenshotRect(-1, 0, 10, 10) }, GraftErrorCodes.ActionFailed),
        ];

        foreach (var (badAnnotation, expectedCode) in invalidCases)
        {
            var ex = Assert.Throws<GraftException>(() =>
                McpScreenshotAnnotationHelper.Prepare([badAnnotation], null, null, ScreenshotOutputFormat.Svg, errPath, null)
            );
            Assert.Equal(expectedCode, ex.Code);
        }

        // Capture-space out-of-bounds rect fails fast in writer without creating files.
        var (_, oobOp, oobMap) = McpScreenshotAnnotationHelper.Prepare(
            [new McpScreenshotAnnotation { Type = "highlight", Rect = new ScreenshotRect(350, 0, 100, 20) }],
            null,
            null,
            ScreenshotOutputFormat.Svg,
            errPath,
            null
        );
        var oobEx = await Assert.ThrowsAsync<GraftException>(() =>
            new DocsScenarioAnnotationWriter().WriteAsync(shot, oobOp, errPath, null, oobMap, CancellationToken.None)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, oobEx.Code);
        Assert.False(File.Exists(errPath));
    }

    /// <summary>
    /// McpScreenshotAnnotationHelper.Prepare validates layoutMode, autoObstacles, and avoid, and McpPathPolicy.CanonicalizeScenario preserves all three.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid layoutMode="bestEffort", autoObstacles=false, and selector + rect McpScreenshotAvoid entries
    /// - Invalid layoutMode and malformed avoid entries (null, empty, mixed selector+rect, negative rect/nth)
    ///
    /// Steps:
    /// - Call McpScreenshotAnnotationHelper.Prepare with valid and invalid inputs
    /// - Pass the resulting ScreenshotOperation through McpPathPolicy.CanonicalizeScenario
    ///
    /// Expected:
    /// - Valid inputs populate ScreenshotOperation.LayoutMode, AutoObstacles, Avoid, and register avoid selectors on ScreenshotCaptureOptions.Targets
    /// - McpPathPolicy.CanonicalizeScenario preserves LayoutMode, AutoObstacles, and Avoid
    /// - Invalid inputs throw GraftException with code action.failed
    /// </remarks>
    [Fact]
    public void PrepareAndCanonicalize_LayoutModeAutoObstaclesAndAvoid_ValidatesAndPreserves()
    {
        var svgPath = Path.Combine(_root, "layout-opts.svg");
        var (opts, op, _) = McpScreenshotAnnotationHelper.Prepare(
            [
                new McpScreenshotAnnotation
                {
                    Type = "callout",
                    AutomationId = "SaveBtn",
                    Label = "Save",
                },
            ],
            paddingPx: null,
            background: null,
            ScreenshotOutputFormat.Svg,
            svgPath,
            sidecarPath: null,
            dpi: null,
            layoutMode: ScreenshotLayoutModes.BestEffort,
            autoObstacles: false,
            avoid:
            [
                new McpScreenshotAvoid { AutomationId = "HeaderBanner" },
                new McpScreenshotAvoid
                {
                    X = 10,
                    Y = 20,
                    Width = 80,
                    Height = 30,
                },
            ]
        );

        Assert.False(opts.IncludeObstacles);
        Assert.NotNull(opts.Targets);
        Assert.Equal(["SaveBtn", "HeaderBanner"], opts.Targets.Select(t => t.Id));
        Assert.Equal(ScreenshotLayoutModes.BestEffort, op.LayoutMode);
        Assert.False(op.AutoObstacles);
        Assert.NotNull(op.Avoid);
        Assert.Equal(2, op.Avoid.Count);

        var canonical = McpPathPolicy.CanonicalizeScenario(
            new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [op] },
            appPathOverride: null
        );
        var canonicalOp = Assert.IsType<ScreenshotOperation>(canonical.Operations[0]);
        Assert.Equal(ScreenshotLayoutModes.BestEffort, canonicalOp.LayoutMode);
        Assert.False(canonicalOp.AutoObstacles);
        Assert.Equal(op.Avoid, canonicalOp.Avoid);

        Assert.Throws<GraftException>(() =>
            McpScreenshotAnnotationHelper.Prepare(null, null, null, ScreenshotOutputFormat.Png, svgPath, null, layoutMode: "loose")
        );
        Assert.Throws<GraftException>(() =>
            McpScreenshotAnnotationHelper.Prepare(null, null, null, ScreenshotOutputFormat.Png, svgPath, null, layoutMode: " ")
        );

        McpScreenshotAvoid?[] badAvoidEntries =
        [
            null,
            new McpScreenshotAvoid(),
            new McpScreenshotAvoid
            {
                AutomationId = "A",
                X = 0,
                Y = 0,
                Width = 10,
                Height = 10,
            },
            new McpScreenshotAvoid
            {
                X = -1,
                Y = 0,
                Width = 10,
                Height = 10,
            },
            new McpScreenshotAvoid
            {
                X = 0,
                Y = 0,
                Width = 0,
                Height = 10,
            },
            new McpScreenshotAvoid
            {
                X = 0,
                Y = 0,
                Width = 10,
            },
            new McpScreenshotAvoid { Nth = -1, AutomationId = "A" },
            new McpScreenshotAvoid { Nth = 0 },
        ];
        foreach (var bad in badAvoidEntries)
        {
            var ex = Assert.Throws<GraftException>(() =>
                McpScreenshotAnnotationHelper.Prepare(null, null, null, ScreenshotOutputFormat.Png, svgPath, null, avoid: [bad!])
            );
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
    }

    /// <summary>
    /// McpScreenshotAnnotationHelper.Prepare accepts theme overrides, string badge labels, calloutStyle variants, and per-annotation styles, and rejects invalid values with action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON-deserialized ScreenshotThemeSpec and McpScreenshotAnnotation entries exercising shorthand padding, numeric fontWeight, badge label "7-1", and speech calloutStyle
    /// - Invalid badge, calloutStyle, theme, and style inputs
    ///
    /// Steps:
    /// - Deserialize MCP DTOs via System.Text.Json and call McpScreenshotAnnotationHelper.Prepare
    /// - Write SVG and sidecar JSON via DocsScenarioAnnotationWriter
    /// - Call Prepare with each invalid input
    ///
    /// Expected:
    /// - Valid inputs render a pill badge, speech callout path, and custom theme/style in SVG and sidecar JSON
    /// - Every invalid input throws GraftException with code action.failed
    /// </remarks>
    [Fact]
    public async Task PrepareAndWriteAsync_ThemeBadgeLabelCalloutVariantsAndStyle_SucceedsAndValidates()
    {
        var svgPath = Path.Combine(_root, "mcp-styled.svg");
        var sidecarPath = Path.Combine(_root, "mcp-styled.graft.json");

        var theme = JsonSerializer.Deserialize<ScreenshotThemeSpec>(
            """
            {
              "accentColor": "#0EA5E9",
              "calloutStyle": "speech",
              "calloutFontWeight": 600,
              "calloutPadding": 10
            }
            """
        );
        var annotations = JsonSerializer.Deserialize<McpScreenshotAnnotation[]>(
            """
            [
              {
                "type": "badge",
                "automationId": "SaveButton",
                "label": "7-1",
                "style": { "fillColor": "#7C3AED", "fontWeight": 800, "padding": { "left": 12, "right": 12 } }
              },
              {
                "type": "callout",
                "automationId": "SaveButton",
                "label": "Save",
                "placement": "top",
                "calloutStyle": "tag",
                "style": { "borderColor": "#DC2626", "fontSize": 15 }
              }
            ]
            """
        );

        var (_, op, targetIds) = McpScreenshotAnnotationHelper.Prepare(
            annotations,
            paddingPx: null,
            background: "white",
            ScreenshotOutputFormat.Svg,
            svgPath,
            sidecarPath,
            dpi: null,
            theme: theme
        );

        var shot = CreateBoundsScreenshot(("SaveButton", "SaveButton", 180, 120, 100, 36));
        await new DocsScenarioAnnotationWriter().WriteAsync(shot, op, svgPath, sidecarPath, targetIds, CancellationToken.None);

        XNamespace svgNs = "http://www.w3.org/2000/svg";
        var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(svgPath));
        var badgeGroup = svgDoc.Descendants(svgNs + "g").Single(g => g.Attribute("data-graft-annotation")?.Value == "badge");
        Assert.NotNull(badgeGroup.Element(svgNs + "rect"));
        Assert.Equal("7-1", badgeGroup.Element(svgNs + "text")?.Value);
        var tagPath = svgDoc.Descendants(svgNs + "path").Single(e => e.Attribute("data-graft-annotation")?.Value == "callout");
        Assert.Equal("tag", tagPath.Attribute("data-graft-callout-style")?.Value);

        var sidecar = await SidecarJson.ReadAsync(sidecarPath);
        Assert.Equal(CalloutStyle.Speech, sidecar.Theme.CalloutStyle);
        Assert.Equal("600", sidecar.Theme.CalloutFontWeight);
        Assert.Equal(AnnotationPadding.Uniform(10), sidecar.Theme.CalloutPadding);
        Assert.Equal("7-1", sidecar.Annotations[0].Label);
        Assert.Equal("800", sidecar.Annotations[0].Style?.FontWeight);
        Assert.Equal("tag", sidecar.Annotations[1].CalloutStyle);

        // Invalid badge step+label, neither, invalid calloutStyle, calloutStyle on highlight, invalid color/weight/padding.
        (McpScreenshotAnnotation[]? Annotations, ScreenshotThemeSpec? Theme)[] invalidCases =
        [
            (
                [
                    new McpScreenshotAnnotation
                    {
                        Type = "badge",
                        AutomationId = "SaveButton",
                        Step = 1,
                        Label = "1-a",
                    },
                ],
                null
            ),
            ([new McpScreenshotAnnotation { Type = "badge", AutomationId = "SaveButton" }], null),
            (
                [
                    new McpScreenshotAnnotation
                    {
                        Type = "badge",
                        AutomationId = "SaveButton",
                        Label = "7\0-1",
                    },
                ],
                null
            ),
            (
                [
                    new McpScreenshotAnnotation
                    {
                        Type = "callout",
                        AutomationId = "SaveButton",
                        Label = "Hi",
                        CalloutStyle = "bubble",
                    },
                ],
                null
            ),
            (
                [
                    new McpScreenshotAnnotation
                    {
                        Type = "highlight",
                        AutomationId = "SaveButton",
                        CalloutStyle = "speech",
                    },
                ],
                null
            ),
            (
                [
                    new McpScreenshotAnnotation
                    {
                        Type = "highlight",
                        AutomationId = "SaveButton",
                        Style = new ScreenshotAnnotationStyleSpec { BorderColor = "red" },
                    },
                ],
                null
            ),
            (
                [
                    new McpScreenshotAnnotation
                    {
                        Type = "callout",
                        AutomationId = "SaveButton",
                        Label = "Hi",
                        Style = new ScreenshotAnnotationStyleSpec { FontWeight = "999" },
                    },
                ],
                null
            ),
            (
                [
                    new McpScreenshotAnnotation
                    {
                        Type = "callout",
                        AutomationId = "SaveButton",
                        Label = "Hi",
                        Style = new ScreenshotAnnotationStyleSpec { Padding = new ScreenshotPaddingSpec(-1, 0, 0, 0) },
                    },
                ],
                null
            ),
            (null, new ScreenshotThemeSpec { AccentColor = "not-a-color" }),
            (null, new ScreenshotThemeSpec { CalloutStyle = "invalid" }),
        ];

        foreach (var (badAnnotations, badTheme) in invalidCases)
        {
            var ex = Assert.Throws<GraftException>(() =>
                McpScreenshotAnnotationHelper.Prepare(
                    badAnnotations,
                    paddingPx: null,
                    background: null,
                    ScreenshotOutputFormat.Svg,
                    svgPath,
                    sidecarPath: null,
                    dpi: null,
                    theme: badTheme
                )
            );
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
    }

    /// <summary>
    /// graft_screenshot sends includeObstacles=true by default for callouts, fails with action.failed when strict layout collides, and succeeds under bestEffort.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Open GraftSessionHub backed by a mock agent returning a full-canvas obstacle whenever includeObstacles is requested
    ///
    /// Steps:
    /// - Call tools.Screenshot with format="svg" and a callout under default Strict mode
    /// - Call tools.Screenshot with the same callout and layoutMode="bestEffort"
    ///
    /// Expected:
    /// - Wire request carries includeObstacles=true
    /// - Strict mode returns IsError=true with action.failed and writes no file
    /// - BestEffort mode succeeds and writes a valid SVG file
    /// </remarks>
    [Fact]
    public async Task ScreenshotTool_StrictCollisionReturnsActionFailed_AndBestEffortSucceeds()
    {
        var strictPath = Path.Combine(_root, "mcp-strict-fail.svg");
        var bestEffortPath = Path.Combine(_root, "mcp-best-effort.svg");
        var receivedIncludeObstacles = new List<bool?>();

        await using var hub = new GraftSessionHub();
        var pipeName = "graft-mcp-strict-" + Guid.NewGuid().ToString("N");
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

                while (true)
                {
                    var req = await JsonMessageCodec.ReadRequestAsync(server);
                    bool? includeFlag = null;
                    if (req.Params is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("includeObstacles", out var inc))
                    {
                        includeFlag = inc.GetBoolean();
                    }

                    receivedIncludeObstacles.Add(includeFlag);
                    var meta = new ScreenshotResult
                    {
                        Format = "png",
                        Width = 160,
                        Height = 100,
                        PixelWidth = 160,
                        PixelHeight = 100,
                        ByteLength = MinimalPng.Length,
                        Bounds =
                        [
                            new ScreenshotElementBounds
                            {
                                Id = "SaveBtn",
                                AutomationId = "SaveBtn",
                                X = 50,
                                Y = 30,
                                Width = 60,
                                Height = 30,
                            },
                        ],
                        Obstacles =
                            includeFlag == true
                                ?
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
                                : null,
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

        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        var sessionCtor = typeof(GraftSession).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(Process), typeof(AgentConnection), typeof(TimelineOptions)],
            modifiers: null
        )!;
        hub.SetSession((GraftSession)sessionCtor.Invoke([new Process(), connection, null]));

        try
        {
            var tools = new GraftAtomicTools(hub);
            McpScreenshotAnnotation[] callout =
            [
                new McpScreenshotAnnotation
                {
                    Type = "callout",
                    AutomationId = "SaveBtn",
                    Label = "Save changes",
                },
            ];

            var strictResult = await tools.Screenshot(path: strictPath, format: ScreenshotOutputFormat.Svg, annotations: callout);
            Assert.True(strictResult.IsError);
            var strictText = string.Join("\n", strictResult.Content.OfType<TextContentBlock>().Select(b => b.Text));
            Assert.Contains(GraftErrorCodes.ActionFailed, strictText, StringComparison.Ordinal);
            Assert.False(File.Exists(strictPath));

            var bestEffortResult = await tools.Screenshot(
                path: bestEffortPath,
                format: ScreenshotOutputFormat.Svg,
                annotations: callout,
                layoutMode: ScreenshotLayoutModes.BestEffort
            );
            Assert.False(bestEffortResult.IsError ?? false);
            Assert.Equal("svg", XDocument.Parse(await File.ReadAllTextAsync(bestEffortPath)).Root?.Name.LocalName);
            Assert.Equal([true, true], receivedIncludeObstacles);
        }
        finally
        {
            await hub.DisposeAsync();
            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// graft_screenshot forwards theme, badge label, calloutStyle, and style overrides end-to-end and rejects invalid theme before capture.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Open GraftSessionHub backed by a mock named-pipe agent echoing requested bounds
    ///
    /// Steps:
    /// - Call tools.Screenshot with format="svg", sidecarPath, theme, string badge "7-1", and speech callout
    /// - Call tools.Screenshot with an invalid theme color
    ///
    /// Expected:
    /// - Valid call succeeds and writes SVG containing a pill badge and speech path plus sidecar JSON containing theme and styles
    /// - Invalid theme call returns IsError=true with action.failed without sending an RPC or writing files
    /// </remarks>
    [Fact]
    public async Task ScreenshotTool_ThemeBadgeLabelAndCalloutStyle_ForwardsEndToEnd()
    {
        var svgPath = Path.Combine(_root, "mcp-theme-e2e.svg");
        var sidecarPath = Path.Combine(_root, "mcp-theme-e2e.graft.json");
        var rejectedPath = Path.Combine(_root, "mcp-theme-rejected.svg");
        var rpcCount = 0;

        await using var hub = new GraftSessionHub();
        var pipeName = "graft-mcp-theme-e2e-" + Guid.NewGuid().ToString("N");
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

                while (true)
                {
                    var req = await JsonMessageCodec.ReadRequestAsync(server);
                    rpcCount++;
                    var meta = new ScreenshotResult
                    {
                        Format = "png",
                        Width = 400,
                        Height = 240,
                        PixelWidth = 400,
                        PixelHeight = 240,
                        ByteLength = MinimalPng.Length,
                        Bounds =
                        [
                            new ScreenshotElementBounds
                            {
                                Id = "SaveButton",
                                AutomationId = "SaveButton",
                                X = 150,
                                Y = 120,
                                Width = 100,
                                Height = 36,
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
                    await FrameIO.WriteAsync(server, MinimalPng);
                }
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
        hub.SetSession((GraftSession)sessionCtor.Invoke([new Process(), connection, null]));

        try
        {
            var tools = new GraftAtomicTools(hub);
            var okResult = await tools.Screenshot(
                path: svgPath,
                format: ScreenshotOutputFormat.Svg,
                sidecarPath: sidecarPath,
                annotations:
                [
                    new McpScreenshotAnnotation
                    {
                        Type = "badge",
                        AutomationId = "SaveButton",
                        Label = "7-1",
                    },
                    new McpScreenshotAnnotation
                    {
                        Type = "callout",
                        AutomationId = "SaveButton",
                        Label = "Save",
                        Placement = "top",
                        CalloutStyle = "speech",
                        Style = new ScreenshotAnnotationStyleSpec { BorderColor = "#16A34A", FontWeight = "bold" },
                    },
                ],
                theme: new ScreenshotThemeSpec { AccentColor = "#0EA5E9", CalloutStyle = "plain" }
            );
            Assert.False(okResult.IsError ?? false);

            var badResult = await tools.Screenshot(
                path: rejectedPath,
                format: ScreenshotOutputFormat.Svg,
                annotations: [new McpScreenshotAnnotation { Type = "highlight", AutomationId = "SaveButton" }],
                theme: new ScreenshotThemeSpec { AccentColor = "not-a-color" }
            );
            Assert.True(badResult.IsError);
            var badText = string.Join("\n", badResult.Content.OfType<TextContentBlock>().Select(b => b.Text));
            Assert.Contains(GraftErrorCodes.ActionFailed, badText, StringComparison.Ordinal);
            Assert.False(File.Exists(rejectedPath));
            Assert.Equal(1, rpcCount);

            XNamespace svgNs = "http://www.w3.org/2000/svg";
            var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(svgPath));
            Assert.Single(svgDoc.Descendants(svgNs + "path"), e => e.Attribute("data-graft-callout-style")?.Value == "speech");
            var sidecar = await SidecarJson.ReadAsync(sidecarPath);
            Assert.Equal("#0EA5E9", sidecar.Theme.AccentColor);
            Assert.Equal("7-1", sidecar.Annotations[0].Label);
            Assert.Equal("speech", sidecar.Annotations[1].CalloutStyle);
        }
        finally
        {
            await hub.DisposeAsync();
            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// Graft.McpServer has zero SkiaSharp assembly dependencies.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Loaded Graft.McpServer assembly
    ///
    /// Steps:
    /// - Inspect Assembly.GetReferencedAssemblies on typeof(GraftAtomicTools).Assembly
    ///
    /// Expected:
    /// - No referenced assembly name contains SkiaSharp
    /// </remarks>
    [Fact]
    public void GraftMcpServer_HasNoSkiaSharpDependency()
    {
        var refs = typeof(GraftAtomicTools).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(refs, r => r.Name is not null && r.Name.Contains("SkiaSharp", StringComparison.OrdinalIgnoreCase));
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

        public AnnotatedScreenshot? LastDocument { get; private set; }

        public byte[] RenderPng(AnnotatedScreenshot document)
        {
            WasCalled = true;
            LastDocument = document;
            return _bytes;
        }
    }
}
