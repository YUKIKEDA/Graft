using System.Xml.Linq;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Docs;
using Graft.McpServer.Security;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Messages;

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
