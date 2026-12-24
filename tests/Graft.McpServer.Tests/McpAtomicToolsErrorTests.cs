using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

/// <summary>
/// Error-mapping tests for <see cref="GraftAtomicTools"/>.
/// </summary>
public sealed class McpAtomicToolsErrorTests
{
    /// <summary>
    /// InvokeGuardedAsync maps ArgumentException and ArgumentNullException to structured error payloads.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Delegates throwing ArgumentException and ArgumentNullException
    ///
    /// Steps:
    /// - Pass each delegate to GraftAtomicTools.InvokeGuardedAsync
    ///
    /// Expected:
    /// - Both return IsError true with ok=false, code=action.failed, and the exception message
    /// </remarks>
    [Fact]
    public async Task InvokeGuardedAsync_ArgumentExceptions_ReturnsStructuredError()
    {
        var argResult = await GraftAtomicTools.InvokeGuardedAsync(() =>
            Task.FromException<CallToolResult>(new ArgumentException("At least one of title or automationId must be provided."))
        );

        Assert.True(argResult.IsError);
        using (var doc = JsonDocument.Parse(GetText(argResult)))
        {
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
            Assert.Contains("title or automationId", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
        }

        var nullArgResult = await GraftAtomicTools.InvokeGuardedAsync(() => Task.FromException<CallToolResult>(new ArgumentNullException("indexes")));

        Assert.True(nullArgResult.IsError);
        using (var doc = JsonDocument.Parse(GetText(nullArgResult)))
        {
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
            Assert.Contains("indexes", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// InvokeGuardedAsync preserves GraftException error codes and messages.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Delegate throwing GraftException with selector.invalid
    ///
    /// Steps:
    /// - Pass the delegate to GraftAtomicTools.InvokeGuardedAsync
    ///
    /// Expected:
    /// - Returns IsError true with ok=false, code=selector.invalid, and the exception message
    /// </remarks>
    [Fact]
    public async Task InvokeGuardedAsync_GraftException_PreservesCodeAndMessage()
    {
        var result = await GraftAtomicTools.InvokeGuardedAsync(() =>
            Task.FromException<CallToolResult>(new GraftException(GraftErrorCodes.SelectorInvalid, "bad selector"))
        );

        Assert.True(result.IsError);
        using var doc = JsonDocument.Parse(GetText(result));
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(GraftErrorCodes.SelectorInvalid, doc.RootElement.GetProperty("code").GetString());
        Assert.Equal("bad selector", doc.RootElement.GetProperty("message").GetString());
    }

    /// <summary>
    /// ResolveLaunchTimeout accepts null or finite positive durations and rejects invalid values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid cases: null (default), 12.5 seconds
    /// - Invalid cases: 0, -5, NaN, PositiveInfinity, NegativeInfinity, double.MaxValue
    ///
    /// Steps:
    /// - Call GraftAtomicTools.ResolveLaunchTimeout for valid and invalid values
    ///
    /// Expected:
    /// - Null returns LaunchOptions.DefaultTimeout and 12.5 returns 12.5s
    /// - Each invalid value throws ArgumentOutOfRangeException
    /// </remarks>
    [Theory]
    [InlineData(0d)]
    [InlineData(-5d)]
    [InlineData(1e-10)]
    [InlineData(4_294_967.295)]
    [InlineData(5_000_000d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.MaxValue)]
    public void ResolveLaunchTimeout_InvalidValues_ThrowsArgumentOutOfRangeException(double seconds)
    {
        Assert.Equal(LaunchOptions.DefaultTimeout, GraftAtomicTools.ResolveLaunchTimeout(null));
        Assert.Equal(TimeSpan.FromSeconds(12.5), GraftAtomicTools.ResolveLaunchTimeout(12.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveLaunchTimeout(seconds));
    }

    /// <summary>
    /// ResolveShutdownTimeout accepts null, zero, and finite non-negative durations up to MaxLaunchTimeout, and rejects invalid values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid cases: null (default 5s), 0, 2.5, and 4294967.294 seconds
    /// - Invalid cases: -0.1, -5, 4294967.295, 5000000, NaN, PositiveInfinity, NegativeInfinity, double.MaxValue
    ///
    /// Steps:
    /// - Call GraftAtomicTools.ResolveShutdownTimeout for valid and invalid values
    ///
    /// Expected:
    /// - Valid values return LaunchOptions.DefaultShutdownTimeout, TimeSpan.Zero, 2.5s, and MaxLaunchTimeout
    /// - Each invalid value throws ArgumentOutOfRangeException
    /// </remarks>
    [Theory]
    [InlineData(-0.1)]
    [InlineData(-5d)]
    [InlineData(4_294_967.295)]
    [InlineData(5_000_000d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.MaxValue)]
    public void ResolveShutdownTimeout_ValidAndInvalidValues_EnforcesBounds(double seconds)
    {
        Assert.Equal(LaunchOptions.DefaultShutdownTimeout, GraftAtomicTools.ResolveShutdownTimeout(null));
        Assert.Equal(TimeSpan.Zero, GraftAtomicTools.ResolveShutdownTimeout(0));
        Assert.Equal(TimeSpan.FromSeconds(2.5), GraftAtomicTools.ResolveShutdownTimeout(2.5));
        Assert.Equal(GraftAtomicTools.MaxLaunchTimeout, GraftAtomicTools.ResolveShutdownTimeout(4_294_967.294));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveShutdownTimeout(seconds));
    }

    /// <summary>
    /// graft_launch returns a structured action.failed error when shutdownTimeoutSeconds is negative or out of range.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftSessionHub with no active session
    /// - appPath under Environment.CurrentDirectory (default allowed root)
    ///
    /// Steps:
    /// - Call tools.Launch with shutdownTimeoutSeconds = -1 and shutdownTimeoutSeconds = 5_000_000
    ///
    /// Expected:
    /// - Both return IsError true with ok=false and code=action.failed
    /// </remarks>
    [Theory]
    [InlineData(-1d)]
    [InlineData(5_000_000d)]
    public async Task Launch_InvalidShutdownTimeout_ReturnsActionFailedError(double shutdownTimeoutSeconds)
    {
        await using var hub = new GraftSessionHub();
        var tools = new GraftAtomicTools(hub);
        var appPath = Path.Combine(Environment.CurrentDirectory, "missing.exe");

        var result = await tools.Launch(appPath, gracefulShutdown: true, shutdownTimeoutSeconds: shutdownTimeoutSeconds);

        Assert.True(result.IsError);
        using var doc = JsonDocument.Parse(GetText(result));
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
        Assert.Contains("shutdownTimeoutSeconds", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// ResolveGetTreeLimits applies defaults and enforces hard depth and maxNodes ceilings.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Server ceilings MaxGetTreeDepth=50 and MaxGetTreeMaxNodes=4000
    ///
    /// Steps:
    /// - Call ResolveGetTreeLimits with null/null and valid custom limits
    /// - Call ResolveGetTreeLimits with out-of-range depth (-1, 51) and maxNodes (0, -1, 4001)
    ///
    /// Expected:
    /// - Null/null returns (50, 4000) and custom values pass through
    /// - Out-of-range arguments throw ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public void ResolveGetTreeLimits_ValidAndOutOfRange_EnforcesCeilings()
    {
        Assert.Equal(50, GraftAtomicTools.MaxGetTreeDepth);
        Assert.Equal(4000, GraftAtomicTools.MaxGetTreeMaxNodes);
        Assert.Equal((50, 4000), GraftAtomicTools.ResolveGetTreeLimits(null, null));
        Assert.Equal((0, 1), GraftAtomicTools.ResolveGetTreeLimits(0, 1));
        Assert.Equal((10, 500), GraftAtomicTools.ResolveGetTreeLimits(10, 500));
        Assert.Equal((50, 4000), GraftAtomicTools.ResolveGetTreeLimits(50, 4000));

        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveGetTreeLimits(-1, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveGetTreeLimits(GraftAtomicTools.MaxGetTreeDepth + 1, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveGetTreeLimits(10, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveGetTreeLimits(10, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraftAtomicTools.ResolveGetTreeLimits(10, GraftAtomicTools.MaxGetTreeMaxNodes + 1));
    }

    /// <summary>
    /// graft_get_tree parameter descriptions match the 50-depth and 4000-node MCP ceilings.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftAtomicTools.GetTree method metadata
    ///
    /// Steps:
    /// - Inspect DescriptionAttribute on the depth and maxNodes parameters
    ///
    /// Expected:
    /// - depth description cites 50 (not 25) and maxNodes description cites 4000 (not 2000)
    /// </remarks>
    [Fact]
    public void GetTree_ParameterDescriptions_MatchDefaultCeilings()
    {
        var method = typeof(GraftAtomicTools).GetMethod(nameof(GraftAtomicTools.GetTree));
        Assert.NotNull(method);

        var depthDesc = method.GetParameters().Single(p => p.Name == "depth").GetCustomAttribute<DescriptionAttribute>()?.Description;
        var maxNodesDesc = method.GetParameters().Single(p => p.Name == "maxNodes").GetCustomAttribute<DescriptionAttribute>()?.Description;

        Assert.NotNull(depthDesc);
        Assert.Contains("50", depthDesc, StringComparison.Ordinal);
        Assert.DoesNotContain("25", depthDesc, StringComparison.Ordinal);

        Assert.NotNull(maxNodesDesc);
        Assert.Contains("4000", maxNodesDesc, StringComparison.Ordinal);
        Assert.DoesNotContain("2000", maxNodesDesc, StringComparison.Ordinal);
    }

    /// <summary>
    /// ToolResults.Ok and ToolResults.Error serialize depth-100 trees and failure reports without hitting the default 64 JSON depth cap.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 101-node TreeNode chain (depth 0 to depth 100, exceeding .NET default JSON MaxDepth of 64)
    /// - A FailureReport carrying that deep tree on Tree and inside soft-assert Failures[0].Tree
    ///
    /// Steps:
    /// - Call ToolResults.Ok with the serialized TreeNode
    /// - Call ToolResults.Error with the FailureReport
    /// - Parse both JSON texts with JsonDocumentOptions { MaxDepth = 256 }
    ///
    /// Expected:
    /// - Both calls succeed without JsonException
    /// - Both outputs preserve the depth-100 leaf AutomationId
    /// - Error payload omits null optional report fields such as expected
    /// </remarks>
    [Fact]
    public void ToolResults_DeepTreeAndFailureReport_SerializeAtDepth100()
    {
        var deepTree = BuildDeepTree(depth: 100);
        var okResult = ToolResults.Ok(new JsonObject { ["root"] = JsonSerializer.SerializeToNode(deepTree, JsonMessageCodec.Options) });
        Assert.False(okResult.IsError);

        var docOptions = new JsonDocumentOptions { MaxDepth = 256 };
        using (var okDoc = JsonDocument.Parse(GetText(okResult), docOptions))
        {
            Assert.True(okDoc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal((100, "Depth100Leaf"), WalkJsonTreeToDeepestLeaf(okDoc.RootElement.GetProperty("root")));
        }

        var report = new Graft.Core.Diagnostics.FailureReport
        {
            Step = Graft.Core.Diagnostics.FailureSteps.SoftAssert,
            TimedOut = true,
            Selector = new Graft.Core.Diagnostics.FailureReportSelector { AutomationId = "Depth100Leaf" },
            Tree = deepTree,
            Failures =
            [
                new Graft.Core.Diagnostics.FailureReport
                {
                    Step = Graft.Core.Diagnostics.FailureSteps.ExpectName,
                    TimedOut = true,
                    Selector = new Graft.Core.Diagnostics.FailureReportSelector { AutomationId = "Depth100Leaf" },
                    Tree = deepTree,
                },
            ],
        };

        var errorResult = ToolResults.Error(GraftErrorCodes.ExpectFailed, "deep tree failure", report);
        Assert.True(errorResult.IsError);

        using var errorDoc = JsonDocument.Parse(GetText(errorResult), docOptions);
        Assert.False(errorDoc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(GraftErrorCodes.ExpectFailed, errorDoc.RootElement.GetProperty("code").GetString());
        var reportElement = errorDoc.RootElement.GetProperty("report");
        Assert.False(reportElement.TryGetProperty("expected", out _));
        Assert.Equal((100, "Depth100Leaf"), WalkJsonTreeToDeepestLeaf(reportElement.GetProperty("tree")));
        Assert.Equal((100, "Depth100Leaf"), WalkJsonTreeToDeepestLeaf(reportElement.GetProperty("failures")[0].GetProperty("tree")));
    }

    /// <summary>
    /// graft_get_tree requests depth 50 and 4000 nodes by default and returns a depth-50 tree cleanly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake named-pipe agent recording requested getTree params and returning a depth-50 TreeNode chain
    ///
    /// Steps:
    /// - Call GraftAtomicTools.GetTree with omitted depth and maxNodes
    ///
    /// Expected:
    /// - Agent receives depth=50 and maxNodes=4000
    /// - Call returns IsError=false with depth=50, maxNodes=4000, and the depth-50 leaf node
    /// </remarks>
    [Fact]
    public async Task GetTree_WithDefaultLimits_Requests50And4000AndReturnsDepth50Tree()
    {
        var pipeName = "graft-mcp-deeptree-" + Guid.NewGuid().ToString("N");
        int? seenDepth = null;
        int? seenMaxNodes = null;
        var server = RunDeepTreeFakeAgentAsync(
            pipeName,
            (d, m) =>
            {
                seenDepth = d;
                seenMaxNodes = m;
            }
        );

        await using var hub = new GraftSessionHub();
        var session = await CreateFakeSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            var result = await tools.GetTree();
            Assert.False(result.IsError, GetText(result));
            Assert.Equal(50, seenDepth);
            Assert.Equal(4000, seenMaxNodes);

            using var doc = JsonDocument.Parse(GetText(result), new JsonDocumentOptions { MaxDepth = 256 });
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal(50, doc.RootElement.GetProperty("depth").GetInt32());
            Assert.Equal(4000, doc.RootElement.GetProperty("maxNodes").GetInt32());
            Assert.Equal((50, "Depth50Leaf"), WalkJsonTreeToDeepestLeaf(doc.RootElement.GetProperty("root")));
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// graft_drag, graft_drag_human, and graft_click_human support same-element ratio/topLeft drag, middle/right buttons, modifiers, and expected error codes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake named-pipe agent serving Canvas and Target elements and recording drag, dragHuman, and clickHuman wire requests
    ///
    /// Steps:
    /// - Invoke Drag (same-element ratio + middle + Ctrl/Shift), DragHuman (same-element topLeft + right + Alt), and ClickHuman (middle button)
    /// - Invoke Drag and DragHuman with invalid button, out-of-range ratio, invalid clickHuman button, and dual toAutomationId + to
    ///
    /// Expected:
    /// - Valid calls succeed and transmit expected wire payloads without toAutomationId on same-element drags
    /// - Invalid drag/clickHuman options return IsError=true with action.failed; dual destination returns selector.invalid
    /// </remarks>
    [Fact]
    public async Task ExtendedDragAndMiddleClickHuman_ToolsValidateAndForwardWirePayloads()
    {
        var pipeName = "graft-mcp-extdrag-" + Guid.NewGuid().ToString("N");
        var recorded = new List<(string Method, JsonElement? Params)>();
        var server = RunExtendedDragFakeAgentAsync(pipeName, recorded);

        await using var hub = new GraftSessionHub();
        var session = await CreateFakeSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            var sameDrag = await tools.Drag(
                automationId: "Canvas",
                button: MouseButtons.Middle,
                modifiers: ["Ctrl", "Shift"],
                origin: DragPointOrigins.Ratio,
                fromOffsetX: 0.1,
                fromOffsetY: 0.2,
                toOffsetX: 0.9,
                toOffsetY: 0.8
            );
            Assert.False(sameDrag.IsError, GetText(sameDrag));
            using (var doc = JsonDocument.Parse(GetText(sameDrag)))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(MouseButtons.Middle, doc.RootElement.GetProperty("button").GetString());
                Assert.Equal(DragPointOrigins.Ratio, doc.RootElement.GetProperty("origin").GetString());
                Assert.False(doc.RootElement.TryGetProperty("toAutomationId", out _));
            }

            var sameHuman = await tools.DragHuman(
                durationMs: 120,
                automationId: "Canvas",
                button: MouseButtons.Right,
                modifiers: ["alt"],
                origin: DragPointOrigins.TopLeft,
                fromOffsetX: 10,
                fromOffsetY: 20,
                toOffsetX: 100,
                toOffsetY: 80
            );
            Assert.False(sameHuman.IsError, GetText(sameHuman));

            var middleClick = await tools.ClickHuman(durationMs: 40, automationId: "Canvas", button: MouseButtons.Middle);
            Assert.False(middleClick.IsError, GetText(middleClick));

            var badButton = await tools.Drag(automationId: "Canvas", button: "xbutton1");
            Assert.True(badButton.IsError);
            using (var doc = JsonDocument.Parse(GetText(badButton)))
            {
                Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
            }

            var badRatio = await tools.DragHuman(
                durationMs: 50,
                automationId: "Canvas",
                origin: DragPointOrigins.Ratio,
                fromOffsetX: 1.2,
                fromOffsetY: 0.5
            );
            Assert.True(badRatio.IsError);
            using (var doc = JsonDocument.Parse(GetText(badRatio)))
            {
                Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
            }

            var badClickButton = await tools.ClickHuman(durationMs: 40, automationId: "Canvas", button: "xbutton1");
            Assert.True(badClickButton.IsError);
            using (var doc = JsonDocument.Parse(GetText(badClickButton)))
            {
                Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
            }

            var dualDest = await tools.Drag(
                automationId: "Canvas",
                toAutomationId: "Target",
                to: Graft.Core.Selectors.Selector.ByAutomationId("Target")
            );
            Assert.True(dualDest.IsError);
            using (var doc = JsonDocument.Parse(GetText(dualDest)))
            {
                Assert.Equal(GraftErrorCodes.SelectorInvalid, doc.RootElement.GetProperty("code").GetString());
            }
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        var dragWire = Assert.Single(recorded, r => r.Method == ProtocolMethods.Drag);
        Assert.False(dragWire.Params!.Value.TryGetProperty("toAutomationId", out _));
        Assert.Equal(MouseButtons.Middle, dragWire.Params!.Value.GetProperty("button").GetString());
        Assert.Equal(["Control", "Shift"], dragWire.Params!.Value.GetProperty("modifiers").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(DragPointOrigins.Ratio, dragWire.Params!.Value.GetProperty("origin").GetString());

        var dragHumanWire = Assert.Single(recorded, r => r.Method == ProtocolMethods.DragHuman);
        Assert.False(dragHumanWire.Params!.Value.TryGetProperty("toAutomationId", out _));
        Assert.Equal(MouseButtons.Right, dragHumanWire.Params!.Value.GetProperty("button").GetString());
        Assert.Equal(["Alt"], dragHumanWire.Params!.Value.GetProperty("modifiers").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(DragPointOrigins.TopLeft, dragHumanWire.Params!.Value.GetProperty("origin").GetString());

        var clickWire = Assert.Single(recorded, r => r.Method == ProtocolMethods.ClickHuman);
        Assert.Equal(MouseButtons.Middle, clickWire.Params!.Value.GetProperty("button").GetString());
    }

    /// <summary>
    /// GraftAtomicTools rejects a null GraftSessionHub in its constructor.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Null hub reference
    ///
    /// Steps:
    /// - Construct GraftAtomicTools with null
    ///
    /// Expected:
    /// - Throws ArgumentNullException
    /// </remarks>
    [Fact]
    public void Constructor_NullHub_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new GraftAtomicTools(null!));
    }

    /// <summary>
    /// InvokeGuardedAsync converts operational I/O, Win32, unauthorized-access, and non-hub ObjectDisposedException errors into action.failed payloads.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Delegates throwing Win32Exception, IOException, UnauthorizedAccessException, and session ObjectDisposedException
    ///
    /// Steps:
    /// - Call InvokeGuardedAsync for each exception with an active hub and a disposed hub (for non-hub ObjectDisposedException)
    ///
    /// Expected:
    /// - Each returns IsError true with ok=false and code=action.failed
    /// </remarks>
    [Fact]
    public async Task InvokeGuardedAsync_OperationalExceptions_ReturnsStructuredError()
    {
        var disposedHub = new GraftSessionHub();
        await disposedHub.DisposeAsync();

        Exception[] cases =
        [
            new Win32Exception("not executable"),
            new IOException("file locked"),
            new UnauthorizedAccessException("access denied"),
            new ObjectDisposedException("GraftSession", "session disposed"),
        ];

        foreach (var ex in cases)
        {
            var result = await GraftAtomicTools.InvokeGuardedAsync(() => Task.FromException<CallToolResult>(ex), disposedHub);
            Assert.True(result.IsError);
            using var doc = JsonDocument.Parse(GetText(result));
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
            Assert.Contains(ex.Message, doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// InvokeGuardedAsync rethrows OperationCanceledException and ObjectDisposedException originating from a disposed GraftSessionHub.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A disposed GraftSessionHub instance
    ///
    /// Steps:
    /// - Call InvokeGuardedAsync with delegates throwing OperationCanceledException and ObjectDisposedException from hub.SetSession(null)
    ///
    /// Expected:
    /// - Both exceptions propagate instead of being wrapped into ToolResults.Error
    /// </remarks>
    [Fact]
    public async Task InvokeGuardedAsync_CancellationAndHubDisposed_Rethrows()
    {
        var hub = new GraftSessionHub();
        await hub.DisposeAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            GraftAtomicTools.InvokeGuardedAsync(() => Task.FromException<CallToolResult>(new OperationCanceledException()), hub)
        );
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            GraftAtomicTools.InvokeGuardedAsync(
                () =>
                {
                    hub.SetSession(null);
                    return Task.FromResult(ToolResults.Ok(new JsonObject()));
                },
                hub
            )
        );
    }

    /// <summary>
    /// All four DataGrid column tools use the column index branch when column is set alongside an empty or whitespace columnKey.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent serves a DataGrid (Grid) and handles getCellText, setCellValue, and selectCell by column index
    ///
    /// Steps:
    /// - Call GetCellText, SetCellValue, SelectCell, and ExpectCellText with column=0 and blank columnKey values ("" and "   ")
    ///
    /// Expected:
    /// - Each call succeeds without ArgumentException, emits "column": 0, and omits "columnKey"
    /// </remarks>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DataGridTools_ColumnWithBlankColumnKey_UsesColumnIndex(string blankColumnKey)
    {
        var pipeName = "graft-mcp-dg-xor-" + Guid.NewGuid().ToString("N");
        var server = RunDataGridFakeAgentAsync(pipeName);

        await using var hub = new GraftSessionHub();
        var session = await CreateFakeSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            var results = new[]
            {
                await tools.GetCellText(row: 0, automationId: "Grid", column: 0, columnKey: blankColumnKey),
                await tools.SetCellValue("ok", row: 0, automationId: "Grid", column: 0, columnKey: blankColumnKey),
                await tools.SelectCell(row: 0, automationId: "Grid", column: 0, columnKey: blankColumnKey),
                await tools.ExpectCellText("cell-0", row: 0, automationId: "Grid", column: 0, columnKey: blankColumnKey),
            };

            foreach (var result in results)
            {
                Assert.False(result.IsError, GetText(result));
                using var doc = JsonDocument.Parse(GetText(result));
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(0, doc.RootElement.GetProperty("column").GetInt32());
                Assert.False(doc.RootElement.TryGetProperty("columnKey", out _));
            }
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task<GraftSession> CreateFakeSessionAsync(string pipeName)
    {
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        var process =
            Process.Start(
                new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                }
            ) ?? throw new InvalidOperationException("Failed to start the placeholder process.");
        var instance = Activator.CreateInstance(
            typeof(GraftSession),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: [process, connection, null],
            culture: null
        );
        return (GraftSession)instance!;
    }

    private static async Task RunDataGridFakeAgentAsync(string pipeName)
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
                var request = await JsonMessageCodec.ReadRequestAsync(server);
                switch (request.Method)
                {
                    case ProtocolMethods.GetTree:
                        await WriteOkAsync(
                            server,
                            request.Id,
                            new GetTreeResult
                            {
                                Root = new TreeNode
                                {
                                    ControlType = "Window",
                                    Name = "Main",
                                    AutomationId = "Main",
                                    Bounds = new ElementBounds(),
                                    Children =
                                    [
                                        new TreeNode
                                        {
                                            ControlType = "DataGrid",
                                            Name = "Grid",
                                            AutomationId = "Grid",
                                            Enabled = true,
                                            Visible = true,
                                            Bounds = new ElementBounds(),
                                            Children = [],
                                        },
                                    ],
                                },
                            }
                        );
                        break;

                    case ProtocolMethods.GetCellText:
                        await WriteOkAsync(server, request.Id, new CellTextResult { Text = "cell-0" });
                        break;

                    case ProtocolMethods.SetCellValue:
                    case ProtocolMethods.SelectCell:
                        await WriteOkAsync(server, request.Id, new { });
                        break;

                    default:
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = request.Id,
                                Ok = false,
                                Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = $"Unexpected method '{request.Method}'." },
                            }
                        );
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }

    private static Task WriteOkAsync<T>(Stream stream, string id, T result) =>
        JsonMessageCodec.WriteResponseAsync(
            stream,
            new ResponseMessage
            {
                V = ProtocolVersion.Current,
                Id = id,
                Ok = true,
                Result = JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
            }
        );

    private static string GetText(CallToolResult result) => string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static TreeNode BuildDeepTree(int depth)
    {
        var current = new TreeNode
        {
            ControlType = "Button",
            Name = $"Leaf {depth}",
            AutomationId = $"Depth{depth}Leaf",
            Bounds = new ElementBounds(),
            Children = [],
        };

        for (var level = depth - 1; level >= 0; level--)
        {
            current = new TreeNode
            {
                ControlType = level == 0 ? "Window" : "Border",
                Name = $"Level {level}",
                AutomationId = $"Level{level}",
                Bounds = new ElementBounds(),
                Children = [current],
            };
        }

        return current;
    }

    private static (int Depth, string AutomationId) WalkJsonTreeToDeepestLeaf(JsonElement root)
    {
        var depth = 0;
        var current = root;
        while (current.TryGetProperty("children", out var children) && children.GetArrayLength() > 0)
        {
            current = children[0];
            depth++;
        }

        return (depth, current.GetProperty("automationId").GetString()!);
    }

    private static async Task RunDeepTreeFakeAgentAsync(string pipeName, Action<int?, int?> onGetTree)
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
                var request = await JsonMessageCodec.ReadRequestAsync(server);
                if (request.Method == ProtocolMethods.GetTree)
                {
                    var p = request.Params?.Deserialize<GetTreeParams>(JsonMessageCodec.Options);
                    onGetTree(p?.Depth, p?.MaxNodes);
                    var depth = p?.Depth ?? 50;
                    await WriteOkAsync(server, request.Id, new GetTreeResult { Root = BuildDeepTree(depth), Truncated = false });
                }
                else
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = false,
                            Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = $"Unexpected method '{request.Method}'." },
                        }
                    );
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return;
        }
    }

    private static async Task RunExtendedDragFakeAgentAsync(string pipeName, List<(string Method, JsonElement? Params)> recorded)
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

            var tree = new GetTreeResult
            {
                Root = new TreeNode
                {
                    ControlType = "Window",
                    Name = "Main",
                    AutomationId = "Main",
                    Enabled = true,
                    Visible = true,
                    Bounds = new ElementBounds(),
                    Children =
                    [
                        new TreeNode
                        {
                            ControlType = "Border",
                            Name = "Canvas",
                            AutomationId = "Canvas",
                            Enabled = true,
                            Visible = true,
                            Bounds = new ElementBounds(),
                            Children = [],
                        },
                        new TreeNode
                        {
                            ControlType = "Border",
                            Name = "Target",
                            AutomationId = "Target",
                            Enabled = true,
                            Visible = true,
                            Bounds = new ElementBounds(),
                            Children = [],
                        },
                    ],
                },
            };

            while (true)
            {
                var request = await JsonMessageCodec.ReadRequestAsync(server);
                recorded.Add((request.Method, request.Params?.Clone()));
                if (request.Method == ProtocolMethods.GetTree)
                {
                    await WriteOkAsync(server, request.Id, tree);
                }
                else
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                        }
                    );
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return;
        }
    }
}
