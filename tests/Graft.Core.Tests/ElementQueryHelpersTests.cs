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

    private static async Task<(GraftSession Session, Task Server)> CreateSessionAsync(TreeNode tree)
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
                    var result = req.Method == ProtocolMethods.GetTree ? new GetTreeResult { Root = tree } : null;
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
