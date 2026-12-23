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

    private static Task<(GraftSession Session, Task Server)> CreateSessionAsync(TreeNode tree) => CreateSessionAsync(() => tree);

    private static async Task<(GraftSession Session, Task Server)> CreateSessionAsync(Func<TreeNode> treeProvider)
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
                    var result = req.Method == ProtocolMethods.GetTree ? new GetTreeResult { Root = treeProvider() } : null;
                    await JsonMessageCodec.WriteResponseAsync(
                        pipe,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = req.Id,
                            Ok = result is not null,
                            Result = result is null ? null : JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
                        }
                    );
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
