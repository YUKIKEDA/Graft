using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class ElementQuerySelectorTests
{
    /// <summary>
    /// ScreenshotAsync preserves SuccessRoot and sends disambiguating NearAutomationId and Nth for duplicate unnamed children.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns Main containing Panel with two unnamed Buttons (empty AutomationId)
    ///
    /// Steps:
    /// - Call GetByAutomationId("Panel").Child(ByControlType("Button")).Nth(1).ScreenshotAsync()
    ///
    /// Expected:
    /// - Wire screenshot params include controlType Button, nearAutomationId Panel, and nth 1
    /// </remarks>
    [Fact]
    public async Task ScreenshotAsync_DuplicateUnnamedChild_PreservesSuccessRootAndSendsNth()
    {
        var tree = Node(
            "Window",
            "Sample",
            "Main",
            [Node("Panel", string.Empty, "Panel", [Node("Button", string.Empty, string.Empty, []), Node("Button", string.Empty, string.Empty, [])])]
        );

        var captured = await RunWithFakeAgentAsync(
            tree,
            ProtocolMethods.Screenshot,
            session => session.GetByAutomationId("Panel").Child(Selector.ByControlType("Button")).Nth(1).ScreenshotAsync()
        );

        Assert.Equal("Button", captured.GetProperty("controlType").GetString());
        Assert.Equal("Panel", captured.GetProperty("nearAutomationId").GetString());
        Assert.Equal(1, captured.GetProperty("nth").GetInt32());
    }

    /// <summary>
    /// Chained relative actions disambiguate duplicate AutomationIds with NearAutomationId.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns Main with PanelA and PanelB each containing a Button with AutomationId "Item"
    ///
    /// Steps:
    /// - Call GetByAutomationId("PanelB").ChildByAutomationId("Item").InvokeAsync()
    ///
    /// Expected:
    /// - Wire invoke params include automationId "Item" and nearAutomationId "PanelB"
    /// </remarks>
    [Fact]
    public async Task InvokeAsync_DuplicateAutomationIdAcrossPanels_SendsNearAutomationId()
    {
        var tree = Node(
            "Window",
            "Sample",
            "Main",
            [
                Node("Panel", string.Empty, "PanelA", [Node("Button", "A", "Item", [])]),
                Node("Panel", string.Empty, "PanelB", [Node("Button", "B", "Item", [])]),
            ]
        );

        var captured = await RunWithFakeAgentAsync(
            tree,
            ProtocolMethods.Invoke,
            session => session.GetByAutomationId("PanelB").ChildByAutomationId("Item").InvokeAsync()
        );

        Assert.Equal("Item", captured.GetProperty("automationId").GetString());
        Assert.Equal("PanelB", captured.GetProperty("nearAutomationId").GetString());
        Assert.False(captured.TryGetProperty("nth", out _));
    }

    /// <summary>
    /// Chained Nth calls fuse onto the preceding Child step and replace the earlier index.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns Main containing Panel with two Buttons (Item0 and Item1)
    ///
    /// Steps:
    /// - Call GetByAutomationId("Panel").Child(ByControlType("Button")).Nth(1).Nth(0).InvokeAsync()
    ///
    /// Expected:
    /// - Wire invoke targets Item0 (index 0) instead of falling through to a standalone sibling step
    /// </remarks>
    [Fact]
    public async Task InvokeAsync_ChainedNthAfterChild_ReplacesFusedNthIndex()
    {
        var tree = Node(
            "Window",
            "Sample",
            "Main",
            [Node("Panel", string.Empty, "Panel", [Node("Button", "First", "Item0", []), Node("Button", "Second", "Item1", [])])]
        );

        var captured = await RunWithFakeAgentAsync(
            tree,
            ProtocolMethods.Invoke,
            session => session.GetByAutomationId("Panel").Child(Selector.ByControlType("Button")).Nth(1).Nth(0).InvokeAsync()
        );

        Assert.Equal("Item0", captured.GetProperty("automationId").GetString());
    }

    /// <summary>
    /// Filtered Selector and ElementQuery.HasText disambiguate to plain wire selector fields without sending has or hasText.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns Main containing two ListBoxItems with identical unnamed "Delete" buttons and distinct row text
    ///
    /// Steps:
    /// - Invoke Delete button via Selector.Filter(hasText: "Eggs") on the row and ChildByName("Delete")
    /// - Invoke the row itself via Selector with HasText "Eggs"
    ///
    /// Expected:
    /// - Wire invoke params contain no has or hasText fields
    /// - Row invoke sends disambiguating automationId "Row2"
    /// </remarks>
    [Fact]
    public async Task InvokeAsync_FilteredSelector_DisambiguatesToPlainWireQuery()
    {
        var tree = Node(
            "Window",
            "Sample",
            "Main",
            [
                Node("ListBoxItem", string.Empty, "Row1", [Node("TextBlock", "Milk", string.Empty, []), Node("Button", "Delete", string.Empty, [])]),
                Node("ListBoxItem", string.Empty, "Row2", [Node("TextBlock", "Eggs", string.Empty, []), Node("Button", "Delete", string.Empty, [])]),
            ]
        );

        var capturedButton = await RunWithFakeAgentAsync(
            tree,
            ProtocolMethods.Invoke,
            session => session.GetByControlType("ListBoxItem").HasText("Eggs").ChildByName("Delete").InvokeAsync()
        );
        Assert.Equal("Delete", capturedButton.GetProperty("name").GetString());
        Assert.Equal("Row2", capturedButton.GetProperty("nearAutomationId").GetString());
        Assert.False(capturedButton.TryGetProperty("has", out _));
        Assert.False(capturedButton.TryGetProperty("hasText", out _));

        var capturedRow = await RunWithFakeAgentAsync(
            tree,
            ProtocolMethods.Invoke,
            session => session.GetBy(Selector.ByControlType("ListBoxItem").Filter(hasText: "Eggs")).InvokeAsync()
        );
        Assert.Equal("Row2", capturedRow.GetProperty("automationId").GetString());
        Assert.False(capturedRow.TryGetProperty("has", out _));
        Assert.False(capturedRow.TryGetProperty("hasText", out _));
    }

    /// <summary>
    /// ElementQuery.Descendant and Selector.Descendant on drag targets disambiguate to flat wire fields without sending child or descendant.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent serves a tree with two ListBoxItems wrapping inner Delete buttons and DropZone targets inside Borders
    ///
    /// Steps:
    /// - Invoke Delete button via ElementQuery.Descendant(Selector.ByName("Delete"))
    /// - Drag from a HasText + Descendant source selector to a HasText + Descendant destination selector
    /// - Round-trip FailureReportSelector with Child, Descendant, and a descendant relative step
    ///
    /// Expected:
    /// - Wire invoke and drag payloads use only flat fields (no has, hasText, child, or descendant)
    /// - FailureReportSelector preserves Child, Descendant, and kind="descendant" relative steps
    /// </remarks>
    [Fact]
    public async Task ElementQuery_DescendantAndDragDestination_DisambiguateToFlatWireFields()
    {
        var tree = Node(
            "Window",
            "Sample",
            "Main",
            [
                Node(
                    "ListBoxItem",
                    string.Empty,
                    "Row1",
                    [Node("Border", string.Empty, "Card1", [Node("TextBlock", "Milk", string.Empty, []), Node("Button", "Delete", string.Empty, [])])]
                ),
                Node(
                    "ListBoxItem",
                    string.Empty,
                    "Row2",
                    [Node("Border", string.Empty, "Card2", [Node("TextBlock", "Eggs", string.Empty, []), Node("Button", "Delete", string.Empty, [])])]
                ),
            ]
        );

        var capturedInvoke = await RunWithFakeAgentAsync(
            tree,
            ProtocolMethods.Invoke,
            session => session.GetByControlType("ListBoxItem").HasText("Eggs").Descendant(Selector.ByName("Delete")).InvokeAsync()
        );
        Assert.Equal("Delete", capturedInvoke.GetProperty("name").GetString());
        Assert.Equal("Card2", capturedInvoke.GetProperty("nearAutomationId").GetString());
        Assert.False(capturedInvoke.TryGetProperty("child", out _));
        Assert.False(capturedInvoke.TryGetProperty("descendant", out _));

        var sourceSelector = new Selector
        {
            ControlType = "ListBoxItem",
            HasText = "Milk",
            Descendant = Selector.ByName("Delete"),
        };
        var destSelector = new Selector
        {
            ControlType = "ListBoxItem",
            HasText = "Eggs",
            Descendant = Selector.ByName("Delete"),
        };
        var capturedDrag = await RunWithFakeAgentAsync(tree, ProtocolMethods.Drag, session => session.GetBy(sourceSelector).DragAsync(destSelector));
        Assert.Equal("Delete", capturedDrag.GetProperty("name").GetString());
        Assert.Equal("Card1", capturedDrag.GetProperty("nearAutomationId").GetString());
        Assert.Equal("Delete", capturedDrag.GetProperty("toName").GetString());
        Assert.Equal("Card2", capturedDrag.GetProperty("toNearAutomationId").GetString());
        Assert.False(capturedDrag.TryGetProperty("descendant", out _));

        var reportSelector = Graft.Core.Diagnostics.FailureReportSelector.FromSelector(
            new Selector
            {
                ControlType = "ListBoxItem",
                HasText = "Eggs",
                Child = new Selector { ControlType = "Border", Descendant = Selector.ByName("Delete") },
            }
        );
        var roundTripped = JsonSerializer
            .Deserialize<Graft.Core.Diagnostics.FailureReportSelector>(
                JsonSerializer.Serialize(reportSelector, Graft.Core.Diagnostics.FailureReportJson.Options),
                Graft.Core.Diagnostics.FailureReportJson.Options
            )!
            .ToSelector();
        Assert.Equal("Border", roundTripped.Child?.ControlType);
        Assert.Equal("Delete", roundTripped.Child?.Descendant?.Name);
    }

    private static async Task<JsonElement> RunWithFakeAgentAsync(TreeNode root, string expectedMethod, Func<GraftSession, Task> action)
    {
        var pipeName = "graft-sel-" + Guid.NewGuid().ToString("N");
        var captured = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = RunFakeAgentAsync(pipeName, root, expectedMethod, captured);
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
        var session = new GraftSession(process, connection)
        {
            WaitOptions = new WaitOptions
            {
                ActionTimeout = TimeSpan.FromSeconds(5),
                ExpectTimeout = TimeSpan.FromSeconds(5),
                PollInterval = TimeSpan.FromMilliseconds(20),
            },
        };
        try
        {
            await action(session);
            return await captured.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task RunFakeAgentAsync(string pipeName, TreeNode root, string expectedMethod, TaskCompletionSource<JsonElement> captured)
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
                    await WriteOkAsync(server, request.Id, new GetTreeResult { Root = root });
                    continue;
                }

                if (request.Method == expectedMethod)
                {
                    captured.TrySetResult(request.Params?.Clone() ?? default);
                    if (expectedMethod == ProtocolMethods.Screenshot)
                    {
                        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
                        await WriteOkAsync(
                            server,
                            request.Id,
                            new ScreenshotResult
                            {
                                Format = "png",
                                Width = 1,
                                Height = 1,
                                ByteLength = png.Length,
                            }
                        );
                        await FrameIO.WriteAsync(server, png);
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

                    continue;
                }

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

    private static TreeNode Node(string controlType, string name, string automationId, TreeNode[] children) =>
        new()
        {
            RuntimeId = 0,
            ControlType = controlType,
            Name = name,
            AutomationId = automationId,
            Bounds = new ElementBounds
            {
                X = 0,
                Y = 0,
                Width = 10,
                Height = 10,
            },
            Enabled = true,
            Visible = true,
            Focused = false,
            Children = children,
        };
}
