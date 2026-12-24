using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class ElementQueryHelpersTests
{
    /// <summary>
    /// GetTextAsync and GetValueAsync read Name and Value from a chained ElementQuery.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent tree has Panel containing TextBox "Input" with Name="Label" and Value="Hello"
    ///
    /// Steps:
    /// - Call GetByAutomationId("Panel").ChildByAutomationId("Input").GetTextAsync() and GetValueAsync()
    ///
    /// Expected:
    /// - GetTextAsync returns "Label" and GetValueAsync returns "Hello"
    /// </remarks>
    [Fact]
    public async Task GetTextAndGetValue_ChainedQuery_ReturnNameAndValue()
    {
        var tree = Node("Window", "Main", "Main", [Node("Panel", "P", "Panel", [Node("TextBox", "Label", "Input", value: "Hello")])]);
        var (session, server) = await CreateSessionAsync(tree);
        try
        {
            var query = session.GetByAutomationId("Panel").ChildByAutomationId("Input");
            Assert.Equal("Label", await query.GetTextAsync());
            Assert.Equal("Hello", await query.GetValueAsync());
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// CountAsync counts matching nodes for unscoped, child-scoped, nth, and missing queries.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent tree has Panel with three Buttons and one TextBlock
    ///
    /// Steps:
    /// - Call CountAsync for ControlType("Button"), Panel.Child(ControlType("Button")), Nth(1), and missing id
    ///
    /// Expected:
    /// - Returns 3, 3, 1, and 0 respectively
    /// </remarks>
    [Fact]
    public async Task CountAsync_ReturnsExpectedMatchCounts()
    {
        var tree = Node(
            "Window",
            "Main",
            "Main",
            [
                Node(
                    "Panel",
                    "P",
                    "Panel",
                    children: [Node("Button", "A", "B1"), Node("Button", "B", "B2"), Node("Button", "C", "B3"), Node("TextBlock", "T", "T1")]
                ),
            ]
        );
        var (session, server) = await CreateSessionAsync(tree);
        try
        {
            Assert.Equal(3, await session.GetByControlType("Button").CountAsync());
            Assert.Equal(3, await session.GetByAutomationId("Panel").Child(Selector.ByControlType("Button")).CountAsync());
            Assert.Equal(1, await session.GetByAutomationId("Panel").Child(Selector.ByControlType("Button")).Nth(1).CountAsync());
            Assert.Equal(0, await session.GetByAutomationId("Panel").Child(Selector.ByControlType("Button")).Nth(9).CountAsync());
            Assert.Equal(0, await session.GetByAutomationId("DoesNotExist").CountAsync());
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// IsVisibleAsync and IsEnabledAsync report element flags and return false when missing.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent tree has VisibleEnabled, Hidden, Disabled, and no Missing node
    ///
    /// Steps:
    /// - Call IsVisibleAsync and IsEnabledAsync on each query
    ///
    /// Expected:
    /// - Flags match the tree nodes and Missing returns false for both without throwing
    /// </remarks>
    [Fact]
    public async Task IsVisibleAndIsEnabled_ReturnFlagsOrFalseWhenMissing()
    {
        var tree = Node(
            "Window",
            "Main",
            "Main",
            [
                Node("Button", "Ok", "Ok", enabled: true, visible: true),
                Node("Button", "Hidden", "Hidden", enabled: true, visible: false),
                Node("Button", "Disabled", "Disabled", enabled: false, visible: true),
            ]
        );
        var (session, server) = await CreateSessionAsync(tree);
        try
        {
            Assert.True(await session.GetByAutomationId("Ok").IsVisibleAsync());
            Assert.True(await session.GetByAutomationId("Ok").IsEnabledAsync());
            Assert.False(await session.GetByAutomationId("Hidden").IsVisibleAsync());
            Assert.False(await session.GetByAutomationId("Disabled").IsEnabledAsync());
            Assert.False(await session.GetByAutomationId("Missing").IsVisibleAsync());
            Assert.False(await session.GetByAutomationId("Missing").IsEnabledAsync());
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// GetAllAsync, GetAllNamesAsync, GetAllValuesAsync, Filter, Has, HasText, First, Last, and Nth operate on matching collections.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent tree has three ListBoxItems with child TextBlocks and a Delete button in two rows
    ///
    /// Steps:
    /// - Query GetAllAsync, GetAllNamesAsync, GetAllValuesAsync on ListBoxItem rows
    /// - Narrow with Has, HasText, First, Last, and Nth after Filter
    ///
    /// Expected:
    /// - Collection reads return all matching entries in tree order
    /// - Relational filters and First/Last/Nth resolve the expected row and child button
    /// </remarks>
    [Fact]
    public async Task CollectionAndFilterHelpers_ReturnExpectedMatches()
    {
        var tree = Node(
            "Window",
            "Main",
            "Main",
            [
                Node(
                    "ListBox",
                    string.Empty,
                    "TodoList",
                    [
                        Node(
                            "ListBoxItem",
                            "Row1",
                            "R1",
                            value: "open",
                            children: [Node("TextBlock", "Buy milk", "T1"), Node("Button", "Delete", "Del1")]
                        ),
                        Node("ListBoxItem", "Row2", "R2", value: "done", children: [Node("TextBlock", "Walk dog", "T2")]),
                        Node(
                            "ListBoxItem",
                            "Row3",
                            "R3",
                            value: "open",
                            children: [Node("TextBlock", "Buy bread", "T3"), Node("Button", "Delete", "Del3")]
                        ),
                    ]
                ),
            ]
        );
        var (session, server) = await CreateSessionAsync(tree);
        try
        {
            var rows = session.GetByControlType("ListBoxItem");
            Assert.Equal(3, (await rows.GetAllAsync()).Count);
            Assert.Equal(["Row1", "Row2", "Row3"], await rows.GetAllNamesAsync());
            Assert.Equal(["open", "done", "open"], await rows.GetAllValuesAsync());

            var deleteInMilk = rows.HasText("Buy milk").ChildByName("Delete");
            Assert.Equal("Delete", await deleteInMilk.GetTextAsync());

            var buyRows = rows.Has(Selector.ByName("Delete")).HasText("Buy");
            Assert.Equal(2, await buyRows.CountAsync());
            Assert.Equal("Row1", await buyRows.First().GetTextAsync());
            Assert.Equal("Row3", await buyRows.Last().GetTextAsync());
            Assert.Equal("Row3", await buyRows.Nth(1).GetTextAsync());
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ExpectCountAsync polls until matching count equals the expected count.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns 1 item on the first two getTree calls and 2 items afterwards
    ///
    /// Steps:
    /// - Call ExpectCountAsync(2)
    ///
    /// Expected:
    /// - Completes without throwing once the tree updates to 2 matching items
    /// </remarks>
    [Fact]
    public async Task ExpectCountAsync_PollsUntilCountMatches()
    {
        var oneItem = Node("Window", "Main", "Main", [Node("ListBoxItem", "A", "A")]);
        var twoItems = Node("Window", "Main", "Main", [Node("ListBoxItem", "A", "A"), Node("ListBoxItem", "B", "B")]);
        var calls = 0;
        var (session, server) = await CreateSessionAsync(() => Interlocked.Increment(ref calls) <= 2 ? oneItem : twoItems);
        try
        {
            await session
                .GetByControlType("ListBoxItem")
                .ExpectCountAsync(2, new WaitOptions { ExpectTimeout = TimeSpan.FromSeconds(2), PollInterval = TimeSpan.FromMilliseconds(15) });
            Assert.True(calls >= 3);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ExpectCountAsync throws expect.failed with expected and actual counts in FailureReport when timeout expires.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns 2 ListBoxItem nodes
    ///
    /// Steps:
    /// - Call ExpectCountAsync(5) with a short WaitOptions timeout
    /// - Also call ExpectCountAsync(-1)
    ///
    /// Expected:
    /// - ExpectCountAsync(5) throws GraftException with code expect.failed, step expectCount, expected "5", and actual "2"
    /// - ExpectCountAsync(-1) throws ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public async Task ExpectCountAsync_MismatchAtTimeout_ThrowsExpectFailedWithReport()
    {
        var tree = Node("Window", "Main", "Main", [Node("ListBoxItem", "A", "A"), Node("ListBoxItem", "B", "B")]);
        var (session, server) = await CreateSessionAsync(tree);
        try
        {
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.GetByControlType("ListBoxItem").ExpectCountAsync(-1));

            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                session
                    .GetByControlType("ListBoxItem")
                    .ExpectCountAsync(
                        5,
                        new WaitOptions { ExpectTimeout = TimeSpan.FromMilliseconds(80), PollInterval = TimeSpan.FromMilliseconds(20) }
                    )
            );

            Assert.Equal(GraftErrorCodes.ExpectFailed, ex.Code);
            Assert.NotNull(ex.Report);
            Assert.Equal(Graft.Core.Diagnostics.FailureSteps.ExpectCount, ex.Report.Step);
            Assert.Equal("5", ex.Report.Expected);
            Assert.Equal("2", ex.Report.Actual);
            Assert.True(ex.Report.TimedOut);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// Multi-parent Child queries slice aggregated matches for First, Nth, Last, and preserve explicit inner Nth.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent tree has three ListBoxItems where items 1 and 3 contain one Button each and item 2 contains two Buttons
    ///
    /// Steps:
    /// - Query Child(Button) with First, Nth(1), Last, chained Nth(1).Nth(0), and Child(Button[Nth=1]).First()
    ///
    /// Expected:
    /// - First returns count 1 ("B1"), Nth(1) returns "B2a", Last returns "B3", chained Nth(1).Nth(0) returns "B1", and explicit inner Nth=1 returns "B2b"
    /// </remarks>
    [Fact]
    public async Task MultiParent_Child_FirstNthLast_SliceAggregatedMatches()
    {
        var tree = Node(
            "Window",
            "Main",
            "Main",
            [
                Node("ListBoxItem", "R1", "R1", [Node("Button", "B1", "B1")]),
                Node("ListBoxItem", "R2", "R2", [Node("Button", "B2a", "B2a"), Node("Button", "B2b", "B2b")]),
                Node("ListBoxItem", "R3", "R3", [Node("Button", "B3", "B3")]),
            ]
        );
        var (session, server) = await CreateSessionAsync(tree);
        try
        {
            var buttons = session.GetByControlType("ListBoxItem").Child(Selector.ByControlType("Button"));
            Assert.Equal(4, await buttons.CountAsync());
            Assert.Equal(1, await buttons.First().CountAsync());
            Assert.Equal("B1", await buttons.First().GetTextAsync());
            Assert.Equal("B2a", await buttons.Nth(1).GetTextAsync());
            Assert.Equal("B3", await buttons.Last().GetTextAsync());
            Assert.Equal("B1", await buttons.Nth(1).Nth(0).GetTextAsync());

            var secondPerParent = session.GetByControlType("ListBoxItem").Child(new Selector { ControlType = "Button", Nth = 1 });
            Assert.Equal("B2b", await secondPerParent.First().GetTextAsync());
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// Multi-parent Sibling queries slice aggregated matches for First, Nth, Last, and preserve explicit inner Nth.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent tree has two Panels: P1 with CheckBox C1 and Button B1, and P2 with CheckBox C2 and Buttons B2a and B2b
    ///
    /// Steps:
    /// - Query CheckBox.Sibling(Button) with CountAsync, First, Nth(1), Last, chained Nth(1).Nth(0), and Sibling(Button[Nth=1]).First()
    ///
    /// Expected:
    /// - CountAsync returns 3, First returns "B1", Nth(1) returns "B2a", Last returns "B2b", chained Nth(1).Nth(0) returns "B1", and explicit inner Nth=1 returns "B2b"
    /// </remarks>
    [Fact]
    public async Task MultiParent_Sibling_FirstNthLast_SliceAggregatedMatches()
    {
        var tree = Node(
            "Window",
            "Main",
            "Main",
            [
                Node("Panel", "P1", "P1", [Node("CheckBox", "C1", "C1"), Node("Button", "B1", "B1")]),
                Node("Panel", "P2", "P2", [Node("CheckBox", "C2", "C2"), Node("Button", "B2a", "B2a"), Node("Button", "B2b", "B2b")]),
            ]
        );
        var (session, server) = await CreateSessionAsync(tree);
        try
        {
            var buttons = session.GetByControlType("CheckBox").Sibling(Selector.ByControlType("Button"));
            Assert.Equal(3, await buttons.CountAsync());
            Assert.Equal(1, await buttons.First().CountAsync());
            Assert.Equal("B1", await buttons.First().GetTextAsync());
            Assert.Equal("B2a", await buttons.Nth(1).GetTextAsync());
            Assert.Equal("B2b", await buttons.Last().GetTextAsync());
            Assert.Equal("B1", await buttons.Nth(1).Nth(0).GetTextAsync());

            var secondPerParent = session.GetByControlType("CheckBox").Sibling(new Selector { ControlType = "Button", Nth = 1 });
            Assert.Equal("B2b", await secondPerParent.First().GetTextAsync());
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// SiblingStep deduplicates matches across multiple source nodes sharing a parent and preserves visual-tree order.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Panel with CheckBox C1, Button FirstBtn, CheckBox C2, Button SecondBtn
    /// - Second Panel with CheckBox C3, CheckBox C4, and one Button SubmitBtn
    ///
    /// Steps:
    /// - Query CheckBox siblings of type Button in each Panel
    ///
    /// Expected:
    /// - Multi-button panel returns ["FirstBtn", "SecondBtn"] with CountAsync == 2
    /// - Single-button panel returns CountAsync == 1 and GetTextAsync == "SubmitBtn" without element.ambiguous
    /// </remarks>
    [Fact]
    public async Task SiblingStep_MultiNodeSameParent_DeduplicatesAndPreservesTreeOrder()
    {
        var tree = Node(
            "Window",
            "Main",
            "Main",
            [
                Node(
                    "Panel",
                    "P1",
                    "P1",
                    [
                        Node("CheckBox", "C1", "C1"),
                        Node("Button", "FirstBtn", "Btn1"),
                        Node("CheckBox", "C2", "C2"),
                        Node("Button", "SecondBtn", "Btn2"),
                    ]
                ),
                Node("Panel", "P2", "P2", [Node("CheckBox", "C3", "C3"), Node("CheckBox", "C4", "C4"), Node("Button", "SubmitBtn", "Submit")]),
            ]
        );
        var (session, server) = await CreateSessionAsync(tree);
        try
        {
            var twoBtns = session.GetByAutomationId("P1").Child(Selector.ByControlType("CheckBox")).Sibling(Selector.ByControlType("Button"));
            Assert.Equal(2, await twoBtns.CountAsync());
            Assert.Equal(["FirstBtn", "SecondBtn"], await twoBtns.GetAllNamesAsync());

            var oneBtn = session.GetByAutomationId("P2").Child(Selector.ByControlType("CheckBox")).Sibling(Selector.ByControlType("Button"));
            Assert.Equal(1, await oneBtn.CountAsync());
            Assert.Equal("SubmitBtn", await oneBtn.GetTextAsync());
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ExpectGoneAsync, IsVisibleAsync, and IsEnabledAsync do not auto-heal absent composite selectors, and ExpectGoneAsync handles multiple hidden or visible matches.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tree contains SaveBtn (visible, enabled), two hidden Banner nodes, and two visible Toast nodes
    ///
    /// Steps:
    /// - Query missing composite selector { AutomationId = "MissingBtn", ControlType = "Button" } with IsVisibleAsync, IsEnabledAsync, and ExpectGoneAsync
    /// - Query hidden Banner nodes and visible Toast nodes with ExpectGoneAsync
    ///
    /// Expected:
    /// - MissingBtn returns false for IsVisibleAsync/IsEnabledAsync and succeeds in ExpectGoneAsync
    /// - All-hidden Banner nodes succeed in ExpectGoneAsync
    /// - Multiple visible Toast nodes time out with "Multiple elements matched selector (2 visible)."
    /// </remarks>
    [Fact]
    public async Task ExpectGoneIsVisibleIsEnabled_AbsentAndMultipleMatches_DoNotAutoHeal()
    {
        var tree = Node(
            "Window",
            "Main",
            "Main",
            [
                Node("Button", "Save", "SaveBtn", enabled: true, visible: true),
                Node("TextBlock", "H1", "Banner", visible: false),
                Node("TextBlock", "H2", "Banner", visible: false),
                Node("TextBlock", "V1", "Toast", visible: true),
                Node("TextBlock", "V2", "Toast", visible: true),
            ]
        );
        var (session, server) = await CreateSessionAsync(tree);
        try
        {
            var missing = session.GetBy(new Selector { AutomationId = "MissingBtn", ControlType = "Button" });
            Assert.False(await missing.IsVisibleAsync());
            Assert.False(await missing.IsEnabledAsync());
            await missing.ExpectGoneAsync();

            await session.GetByAutomationId("Banner").ExpectGoneAsync();

            var ex = await Assert.ThrowsAsync<GraftException>(() => session.GetByAutomationId("Toast").ExpectGoneAsync());
            Assert.Equal(GraftErrorCodes.ActionTimeout, ex.Code);
            Assert.Contains("Multiple elements matched selector (2 visible).", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// DragAsync and DragHumanAsync validate destination selectors upfront and disambiguate filtered destinations before IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent serves a tree with SourceBtn and two ListBoxItems where only RowDone contains TextBlock "Done" and Badge
    /// - Fake agent records drag and dragHuman wire params
    ///
    /// Steps:
    /// - Call DragAsync and DragHumanAsync with filtered destination selectors
    /// - Call DragAsync with an empty Selector and DragHumanAsync with negative Nth
    ///
    /// Expected:
    /// - Filtered destinations resolve to RowDone in wire toAutomationId
    /// - Invalid destinations throw GraftException with selector.invalid before any RPC
    /// </remarks>
    [Fact]
    public async Task DragAndDragHuman_FilteredDestination_DisambiguatesAndValidatesUpfront()
    {
        var tree = Node(
            "Window",
            "Main",
            "Main",
            [
                Node("Button", "DragMe", "SourceBtn"),
                Node("ListBoxItem", "Open", "RowOpen", [Node("TextBlock", "Open", "T1")]),
                Node("ListBoxItem", "Done", "RowDone", [Node("TextBlock", "Done", "T2"), Node("Border", "DoneBadge", "Badge")]),
            ]
        );
        var received = new List<(string Method, JsonElement? Params)>();
        var (session, server) = await CreateCustomSessionAsync(req =>
        {
            received.Add((req.Method, req.Params?.Clone()));
            if (req.Method == ProtocolMethods.GetTree)
            {
                return JsonSerializer.SerializeToElement(new GetTreeResult { Root = tree }, JsonMessageCodec.Options);
            }

            return req.Method is ProtocolMethods.Drag or ProtocolMethods.DragHuman ? JsonSerializer.SerializeToElement(new { }) : null;
        });
        try
        {
            await Assert.ThrowsAsync<GraftException>(() => session.GetByAutomationId("SourceBtn").DragAsync(new Selector()));
            var badNthEx = await Assert.ThrowsAsync<GraftException>(() =>
                session.GetByAutomationId("SourceBtn").DragHumanAsync(new Selector { ControlType = "Button", Nth = -1 }, 10)
            );
            Assert.Equal(GraftErrorCodes.SelectorInvalid, badNthEx.Code);
            Assert.Empty(received);

            await session.GetByAutomationId("SourceBtn").DragAsync(Selector.ByControlType("ListBoxItem").Filter(hasText: "Done"));
            await session
                .GetByAutomationId("SourceBtn")
                .DragHumanAsync(Selector.ByControlType("ListBoxItem").Filter(has: Selector.ByName("DoneBadge")), 10);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        var dragCall = Assert.Single(received, r => r.Method == ProtocolMethods.Drag);
        Assert.Equal("RowDone", dragCall.Params!.Value.GetProperty("toAutomationId").GetString());
        var dragHumanCall = Assert.Single(received, r => r.Method == ProtocolMethods.DragHuman);
        Assert.Equal("RowDone", dragHumanCall.Params!.Value.GetProperty("toAutomationId").GetString());
    }

    /// <summary>
    /// ElementQuery extended DragAsync, DragHumanAsync, and middle-button ClickHumanAsync overloads send expected wire payloads and reject invalid options before IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent serving Canvas and Target elements and recording drag, dragHuman, and clickHuman RPC payloads
    ///
    /// Steps:
    /// - Call ElementQuery.DragAsync and DragHumanAsync with invalid DragOptions before any RPC
    /// - Call same-element DragAsync(DragOptions), element-to-element DragAsync(string, DragOptions), same-element DragHumanAsync(int, DragOptions), element-to-element DragHumanAsync(Selector, int, DragOptions), and ClickHumanAsync with middle button
    ///
    /// Expected:
    /// - Invalid calls throw ArgumentException / ArgumentOutOfRangeException before sending getTree
    /// - Valid calls send matching same-element (no toAutomationId), button, modifiers, origin, and offset fields
    /// </remarks>
    [Fact]
    public async Task ElementQuery_ExtendedDragAndMiddleClickHuman_ValidateUpfrontAndSendWireFields()
    {
        var tree = Node("Window", "Main", "Main", [Node("Border", "Canvas", "Canvas"), Node("Border", "Target", "Target")]);
        var received = new List<(string Method, JsonElement? Params)>();
        var (session, server) = await CreateCustomSessionAsync(req =>
        {
            received.Add((req.Method, req.Params?.Clone()));
            if (req.Method == ProtocolMethods.GetTree)
            {
                return JsonSerializer.SerializeToElement(new GetTreeResult { Root = tree }, JsonMessageCodec.Options);
            }

            return req.Method is ProtocolMethods.Drag or ProtocolMethods.DragHuman or ProtocolMethods.ClickHuman
                ? JsonSerializer.SerializeToElement(new { })
                : null;
        });
        try
        {
            var canvas = session.GetByAutomationId("Canvas");
            await Assert.ThrowsAsync<ArgumentNullException>(() => canvas.DragAsync((DragOptions)null!));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => canvas.DragAsync(new DragOptions { Button = "xbutton1" }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => canvas.ClickHumanAsync(50, "xbutton1"));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                canvas.DragHumanAsync(50, new DragOptions { Origin = DragPointOrigins.Ratio, FromOffsetX = 0.2 })
            );
            Assert.Empty(received);

            await canvas.DragAsync(DragOptions.ByRatio(0.1, 0.5, 0.9, 0.5, MouseButtons.Middle, ["Ctrl"]));
            await canvas.DragAsync("Target", DragOptions.ByTopLeft(5, 10, 20, 30, MouseButtons.Right));
            await canvas.DragHumanAsync(
                100,
                DragOptions.ByCenterOffset(-10, 0, 10, 0, MouseButtons.Right, ["Shift"]),
                moveDurationMs: 20,
                holdMs: 15
            );
            await canvas.DragHumanAsync(Selector.ByAutomationId("Target"), 150, DragOptions.ByRatio(0.2, 0.2, 0.8, 0.8));
            await canvas.ClickHumanAsync(40, MouseButtons.Middle);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        var drags = received.Where(r => r.Method == ProtocolMethods.Drag).ToArray();
        Assert.Equal(2, drags.Length);
        Assert.False(drags[0].Params!.Value.TryGetProperty("toAutomationId", out _));
        Assert.Equal(MouseButtons.Middle, drags[0].Params!.Value.GetProperty("button").GetString());
        Assert.Equal(["Control"], drags[0].Params!.Value.GetProperty("modifiers").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(DragPointOrigins.Ratio, drags[0].Params!.Value.GetProperty("origin").GetString());
        Assert.Equal("Target", drags[1].Params!.Value.GetProperty("toAutomationId").GetString());
        Assert.Equal(DragPointOrigins.TopLeft, drags[1].Params!.Value.GetProperty("origin").GetString());

        var humanDrags = received.Where(r => r.Method == ProtocolMethods.DragHuman).ToArray();
        Assert.Equal(2, humanDrags.Length);
        Assert.False(humanDrags[0].Params!.Value.TryGetProperty("toAutomationId", out _));
        Assert.Equal(MouseButtons.Right, humanDrags[0].Params!.Value.GetProperty("button").GetString());
        Assert.Equal("Target", humanDrags[1].Params!.Value.GetProperty("toAutomationId").GetString());
        Assert.Equal(DragPointOrigins.Ratio, humanDrags[1].Params!.Value.GetProperty("origin").GetString());

        var clickHuman = Assert.Single(received, r => r.Method == ProtocolMethods.ClickHuman);
        Assert.Equal(MouseButtons.Middle, clickHuman.Params!.Value.GetProperty("button").GetString());
    }

    /// <summary>
    /// TreeSelector rejects negative relative Nth with selector.invalid, preserves ancestors for Has filters, and ApplyRelativeSteps validates Child/Sibling upfront.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tree with OuterPanel containing Group containing Item containing Badge
    /// - Connected session backed by that tree
    ///
    /// Steps:
    /// - Call ResolveChild, ResolveChildren, ResolveSibling, ResolveSiblings with negative Nth
    /// - Query Child with nested Has using NearAutomationId = "OuterPanel"
    /// - Call ExpectCountAsync(0) on a missing base query chained with an invalid Child or Sibling step
    ///
    /// Expected:
    /// - Negative Nth throws GraftException(selector.invalid)
    /// - Nested Has with NearAutomationId = "OuterPanel" matches Item
    /// - Invalid relative steps throw GraftException(selector.invalid) even when the base query matches nothing
    /// </remarks>
    [Fact]
    public async Task TreeSelectorAndRelativeSteps_ValidationAndAncestors_BehaveConsistently()
    {
        var item = Node("ListBoxItem", "Row", "Row1", [Node("Border", "Badge", "B1")]);
        var group = Node("Group", "G", "Group1", [item]);
        var outer = Node("Panel", "Outer", "OuterPanel", [group]);
        var tree = Node("Window", "Main", "Main", [outer]);

        Assert.Equal(
            GraftErrorCodes.SelectorInvalid,
            Assert.Throws<GraftException>(() => TreeSelector.ResolveChild(group, new Selector { ControlType = "ListBoxItem", Nth = -1 })).Code
        );
        Assert.Equal(
            GraftErrorCodes.SelectorInvalid,
            Assert.Throws<GraftException>(() => TreeSelector.ResolveChildren(tree, group, Selector.ByControlType("ListBoxItem"), -1)).Code
        );
        Assert.Equal(
            GraftErrorCodes.SelectorInvalid,
            Assert.Throws<GraftException>(() => TreeSelector.ResolveSibling(tree, item, new Selector { ControlType = "Button", Nth = -1 })).Code
        );
        Assert.Equal(
            GraftErrorCodes.SelectorInvalid,
            Assert.Throws<GraftException>(() => TreeSelector.ResolveSiblings(tree, item, Selector.ByControlType("Button"), -1)).Code
        );

        var (session, server) = await CreateSessionAsync(tree);
        try
        {
            var matched = session
                .GetByAutomationId("Group1")
                .Child(
                    new Selector
                    {
                        ControlType = "ListBoxItem",
                        Has = new Selector { ControlType = "Border", NearAutomationId = "OuterPanel" },
                    }
                );
            Assert.Equal(1, await matched.CountAsync());

            var invalidChild = await Assert.ThrowsAsync<GraftException>(() =>
                session.GetByAutomationId("Missing").Child(new Selector { ControlType = "Button", Has = new Selector() }).ExpectCountAsync(0)
            );
            Assert.Equal(GraftErrorCodes.SelectorInvalid, invalidChild.Code);

            var invalidSibling = await Assert.ThrowsAsync<GraftException>(() =>
                session.GetByAutomationId("Missing").Sibling(new Selector { ControlType = "Button", Nth = -1 }).ExpectCountAsync(0)
            );
            Assert.Equal(GraftErrorCodes.SelectorInvalid, invalidSibling.Code);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// TreeSelector accepts an empty Selector with an explicit non-negative nth and throws selector.invalid for missing criteria or negative indexes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tree with Panel P1 containing Buttons B1, B2, and B3
    ///
    /// Steps:
    /// - Call ResolveChild, ResolveSibling, ResolveChildren, and ResolveSiblings with new Selector() and explicit non-negative nth
    /// - Call ResolveChild and ResolveSibling with new Selector() and no nth, negative nth, and negative Selector.Nth alongside valid nth
    ///
    /// Expected:
    /// - Explicit non-negative nth returns B1/B2 for ResolveChild, B2/B3 for ResolveSibling, [B2] for ResolveChildren, and [B3] for ResolveSiblings
    /// - Missing criteria without nth, negative nth, and negative Selector.Nth throw GraftException with selector.invalid
    /// </remarks>
    [Fact]
    public void ResolveChildAndResolveSibling_EmptySelectorWithExplicitNth_ResolveAndValidateNegativeNth()
    {
        var b1 = Node("Button", "B1", "B1");
        var b2 = Node("Button", "B2", "B2");
        var b3 = Node("Button", "B3", "B3");
        var panel = Node("Panel", "P1", "P1", [b1, b2, b3]);
        var tree = Node("Window", "Main", "Main", [panel]);

        Assert.Same(b1, TreeSelector.ResolveChild(panel, new Selector(), nth: 0));
        Assert.Same(b2, TreeSelector.ResolveChild(panel, new Selector(), nth: 1));
        Assert.Same(b2, TreeSelector.ResolveSibling(tree, b1, new Selector(), nth: 0));
        Assert.Same(b3, TreeSelector.ResolveSibling(tree, b1, new Selector(), nth: 1));
        Assert.Same(b2, Assert.Single(TreeSelector.ResolveChildren(tree, panel, new Selector(), nth: 1)));
        Assert.Same(b3, Assert.Single(TreeSelector.ResolveSiblings(tree, b1, new Selector(), nth: 1)));

        Assert.Equal(GraftErrorCodes.SelectorInvalid, Assert.Throws<GraftException>(() => TreeSelector.ResolveChild(panel, new Selector())).Code);
        Assert.Equal(
            GraftErrorCodes.SelectorInvalid,
            Assert.Throws<GraftException>(() => TreeSelector.ResolveSibling(tree, b1, new Selector())).Code
        );
        Assert.Equal(
            GraftErrorCodes.SelectorInvalid,
            Assert.Throws<GraftException>(() => TreeSelector.ResolveChild(panel, new Selector(), nth: -1)).Code
        );
        Assert.Equal(
            GraftErrorCodes.SelectorInvalid,
            Assert.Throws<GraftException>(() => TreeSelector.ResolveSibling(tree, b1, new Selector(), nth: -1)).Code
        );
        Assert.Equal(
            GraftErrorCodes.SelectorInvalid,
            Assert.Throws<GraftException>(() => TreeSelector.ResolveChild(panel, new Selector { Nth = -1 }, nth: 0)).Code
        );
    }

    /// <summary>
    /// SelectManyAsync rejects negative indexes upfront, and Selector.Filter rejects overwriting an already-set Has or HasText axis.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent that counts requests and returns action.failed
    /// - Selector instances with Has or HasText already populated
    ///
    /// Steps:
    /// - Call ElementQuery.SelectManyAsync([0, -1])
    /// - Chain Selector.Filter with duplicate hasText or duplicate has
    ///
    /// Expected:
    /// - SelectManyAsync throws ArgumentOutOfRangeException before any RPC
    /// - Duplicate Selector.Filter axis throws ArgumentException
    /// </remarks>
    [Fact]
    public async Task SelectManyAndSelectorFilter_InvalidInputs_ThrowUpfront()
    {
        var calls = 0;
        var (session, server) = await CreateCustomSessionAsync(_ =>
        {
            calls++;
            return null;
        });
        try
        {
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.GetByAutomationId("List").SelectManyAsync([0, -1]));
            Assert.Equal(0, calls);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Throws<ArgumentException>(() => Selector.ByControlType("ListBoxItem").Filter(hasText: "Buy").Filter(hasText: "Milk"));
        Assert.Throws<ArgumentException>(() =>
            Selector.ByControlType("ListBoxItem").Filter(has: Selector.ByName("A")).Filter(has: Selector.ByName("B"))
        );
    }

    /// <summary>
    /// ExpectCellTextAsync clears the cached poll-1 tree snapshot on subsequent cached-host polls so FailureReport fetches a fresh tree.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns tree v1 (window Name "MainV1") on getTree call 1 and tree v2 (window Name "MainV2") on subsequent getTree calls
    /// - getCellText always returns "old" until ExpectTimeout elapses
    ///
    /// Steps:
    /// - Call ExpectCellTextAsync(0, 0, "new")
    ///
    /// Expected:
    /// - Throws GraftException(expect.failed) whose FailureReport.Tree reflects the fresh v2 tree rather than poll-1 v1
    /// </remarks>
    [Fact]
    public async Task ExpectCellTextAsync_CachedHostPoll_RefreshesFailureReportTree()
    {
        var treeCalls = 0;
        var cellCalls = 0;
        var treeV1 = Node("Window", "MainV1", "Main", [Node("DataGrid", "Grid", "Grid", [Node("TextBlock", "OldMarker", "Marker")])]);
        var treeV2 = Node("Window", "MainV2", "Main", [Node("DataGrid", "Grid", "Grid", [Node("TextBlock", "FreshMarker", "Marker")])]);
        var (session, server) = await CreateCustomSessionAsync(req =>
        {
            if (req.Method == ProtocolMethods.GetTree)
            {
                var count = Interlocked.Increment(ref treeCalls);
                return JsonSerializer.SerializeToElement(new GetTreeResult { Root = count == 1 ? treeV1 : treeV2 }, JsonMessageCodec.Options);
            }

            if (req.Method == ProtocolMethods.GetCellText)
            {
                Interlocked.Increment(ref cellCalls);
                return JsonSerializer.SerializeToElement(new CellTextResult { Text = "old" }, JsonMessageCodec.Options);
            }

            return null;
        });
        try
        {
            var ex = await Assert.ThrowsAsync<GraftException>(() => session.GetByAutomationId("Grid").ExpectCellTextAsync(0, 0, "new"));
            Assert.Equal(GraftErrorCodes.ExpectFailed, ex.Code);
            Assert.True(cellCalls >= 2);
            Assert.True(treeCalls >= 2);
            Assert.NotNull(ex.Report);
            Assert.NotNull(ex.Report.Tree);
            Assert.Equal("MainV2", ex.Report.Tree.Name);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// InvokeOpeningWindowAsync wraps ListWindowsAsync failures with a FailureReport on both the initial and polling calls.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returning action.failed on the first listWindows call (initial)
    /// - Fake agent returning one window on the first listWindows call and action.failed on the second (polling)
    ///
    /// Steps:
    /// - Call InvokeOpeningWindowAsync(waitForNewWindow: true) against both agents
    ///
    /// Expected:
    /// - Both throw GraftException with non-null Report and Step == FailureSteps.InvokeOpeningWindow
    /// </remarks>
    [Fact]
    public async Task InvokeOpeningWindowAsync_ListWindowsFailure_AttachesFailureReport()
    {
        var (initialSession, initialServer) = await CreateCustomSessionAsync(req =>
        {
            if (req.Method == ProtocolMethods.GetTree)
            {
                return JsonSerializer.SerializeToElement(
                    new GetTreeResult { Root = Node("Window", "Main", "Main", [Node("Button", "Open", "OpenBtn")]) },
                    JsonMessageCodec.Options
                );
            }

            return null;
        });
        try
        {
            var ex = await Assert.ThrowsAsync<GraftException>(() => initialSession.GetByAutomationId("OpenBtn").InvokeOpeningWindowAsync());
            Assert.NotNull(ex.Report);
            Assert.Equal(Graft.Core.Diagnostics.FailureSteps.InvokeOpeningWindow, ex.Report!.Step);
        }
        finally
        {
            await initialSession.DisposeAsync();
            await initialServer.WaitAsync(TimeSpan.FromSeconds(5));
        }

        var listCalls = 0;
        var (pollSession, pollServer) = await CreateCustomSessionAsync(req =>
        {
            if (req.Method == ProtocolMethods.GetTree)
            {
                return JsonSerializer.SerializeToElement(
                    new GetTreeResult { Root = Node("Window", "Main", "Main", [Node("Button", "Open", "OpenBtn")]) },
                    JsonMessageCodec.Options
                );
            }

            if (req.Method == ProtocolMethods.InvokeOpeningWindow)
            {
                return JsonSerializer.SerializeToElement(new { });
            }

            if (req.Method == ProtocolMethods.ListWindows && Interlocked.Increment(ref listCalls) == 1)
            {
                return JsonSerializer.SerializeToElement(
                    new ListWindowsResult
                    {
                        Windows =
                        [
                            new WindowInfo
                            {
                                WindowId = 1,
                                Title = "Main",
                                AutomationId = "Main",
                            },
                        ],
                    },
                    JsonMessageCodec.Options
                );
            }

            return null;
        });
        try
        {
            var ex = await Assert.ThrowsAsync<GraftException>(() => pollSession.GetByAutomationId("OpenBtn").InvokeOpeningWindowAsync());
            Assert.Equal(2, listCalls);
            Assert.NotNull(ex.Report);
            Assert.Equal(Graft.Core.Diagnostics.FailureSteps.InvokeOpeningWindow, ex.Report!.Step);
        }
        finally
        {
            await pollSession.DisposeAsync();
            await pollServer.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static Task<(GraftSession Session, Task Server)> CreateSessionAsync(TreeNode tree) => CreateSessionAsync(() => tree);

    private static Task<(GraftSession Session, Task Server)> CreateSessionAsync(Func<TreeNode> treeProvider) =>
        CreateCustomSessionAsync(req =>
            req.Method == ProtocolMethods.GetTree
                ? JsonSerializer.SerializeToElement(new GetTreeResult { Root = treeProvider() }, JsonMessageCodec.Options)
                : null
        );

    private static async Task<(GraftSession Session, Task Server)> CreateCustomSessionAsync(Func<RequestMessage, JsonElement?> handler)
    {
        var pipeName = "graft-helpers-" + Guid.NewGuid().ToString("N");
        var server = Task.Run(async () =>
        {
            await using var pipe = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await pipe.WaitForConnectionAsync();
            try
            {
                var handshake = await JsonMessageCodec.ReadRequestAsync(pipe);
                await JsonMessageCodec.WriteResponseAsync(
                    pipe,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = handshake.Id,
                        Ok = true,
                    }
                );
                while (true)
                {
                    var req = await JsonMessageCodec.ReadRequestAsync(pipe);
                    var result = handler(req);
                    var response = result is { } element
                        ? new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = req.Id,
                            Ok = true,
                            Result = element,
                        }
                        : new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = req.Id,
                            Ok = false,
                            Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = $"Simulated failure for {req.Method}." },
                        };
                    await JsonMessageCodec.WriteResponseAsync(pipe, response);
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // Client disconnected.
            }
        });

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
            ) ?? throw new InvalidOperationException("Failed to start placeholder process.");
        var session = new GraftSession(process, connection)
        {
            WaitOptions = new WaitOptions
            {
                ActionTimeout = TimeSpan.FromMilliseconds(200),
                ExpectTimeout = TimeSpan.FromMilliseconds(200),
                PollInterval = TimeSpan.FromMilliseconds(20),
            },
        };
        return (session, server);
    }

    private static TreeNode Node(
        string controlType,
        string name,
        string automationId,
        TreeNode[]? children = null,
        string? value = null,
        bool enabled = true,
        bool visible = true
    ) =>
        new()
        {
            ControlType = controlType,
            Name = name,
            AutomationId = automationId,
            Value = value,
            Bounds = new ElementBounds(),
            Enabled = enabled,
            Visible = visible,
            Children = children ?? [],
        };
}
