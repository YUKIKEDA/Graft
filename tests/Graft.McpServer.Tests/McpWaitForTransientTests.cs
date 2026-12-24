using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using Graft.Core;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using Graft.TestSupport;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

/// <summary>
/// Unit tests for the <c>graft_wait_for_transient</c> MCP tool.
/// </summary>
public sealed class McpWaitForTransientTests
{
    /// <summary>
    /// Verifies that graft_wait_for_transient is registered by the MCP server without launching a WPF app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll is built next to the test output
    ///
    /// Steps:
    /// - Connect via StdioClientTransport and call ListToolsAsync
    ///
    /// Expected:
    /// - Tool list contains graft_wait_for_transient
    /// </remarks>
    [Fact]
    public async Task ListTools_IncludesWaitForTransient()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        Assert.True(File.Exists(serverDll), $"Missing server assembly: {serverDll}");

        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    [McpPathPolicy.AllowedRootsEnvironmentVariable] = SampleWpfAppLocator.ResolveRepoRoot(),
                },
            }
        );

        await using var client = await McpClient.CreateAsync(transport);
        var tools = await client.ListToolsAsync();

        Assert.Contains(tools, t => t.Name == "graft_wait_for_transient");
    }

    /// <summary>
    /// WaitForTransient returns captured node metadata and disappeared=true after the transient element vanishes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns no toast on poll 1, visible ToastBanner "Saved successfully" (RuntimeId=77) on poll 2, and removes it on poll 3
    ///
    /// Steps:
    /// - Call GraftAtomicTools.WaitForTransient with automationId="ToastBanner" and expectedNameContains="Saved"
    ///
    /// Expected:
    /// - CallToolResult IsError is false, ok=true, name="Saved successfully", automationId="ToastBanner", runtimeId=77, controlType="TextBlock", disappeared=true
    /// </remarks>
    [Fact]
    public async Task WaitForTransient_AppearAndDisappear_ReturnsNodeMetadata()
    {
        var sequence = new[] { WindowTree(), WindowTree(Toast("Saved successfully", visible: true, runtimeId: 77)), WindowTree() };

        var pipeName = "graft-mcp-transient-" + Guid.NewGuid().ToString("N");
        var server = RunSequenceFakeAgentAsync(pipeName, sequence);

        await using var hub = new GraftSessionHub();
        var session = await CreateFakeSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            var result = await tools.WaitForTransient(
                automationId: "ToastBanner",
                appearTimeoutMs: 2000,
                disappearTimeoutMs: 2000,
                expectDisappear: true,
                expectedNameContains: "Saved"
            );

            Assert.False(result.IsError, GetText(result));
            using var doc = JsonDocument.Parse(GetText(result));
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("Saved successfully", doc.RootElement.GetProperty("name").GetString());
            Assert.Equal("ToastBanner", doc.RootElement.GetProperty("automationId").GetString());
            Assert.Equal(77, doc.RootElement.GetProperty("runtimeId").GetInt32());
            Assert.Equal("TextBlock", doc.RootElement.GetProperty("controlType").GetString());
            Assert.True(doc.RootElement.GetProperty("disappeared").GetBoolean());
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// WaitForTransient with expectDisappear=false returns disappeared=false without waiting for disappearance.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent always returns a visible ToastBanner with name "Ready"
    ///
    /// Steps:
    /// - Call GraftAtomicTools.WaitForTransient with expectDisappear=false and expectedName="Ready"
    ///
    /// Expected:
    /// - CallToolResult IsError is false with name="Ready" and disappeared=false
    /// </remarks>
    [Fact]
    public async Task WaitForTransient_ExpectDisappearFalse_ReturnsDisappearedFalse()
    {
        var sequence = new[] { WindowTree(Toast("Ready", visible: true, runtimeId: 12)) };

        var pipeName = "graft-mcp-transient-nodisappear-" + Guid.NewGuid().ToString("N");
        var server = RunSequenceFakeAgentAsync(pipeName, sequence);

        await using var hub = new GraftSessionHub();
        var session = await CreateFakeSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            var result = await tools.WaitForTransient(automationId: "ToastBanner", expectDisappear: false, expectedName: "Ready");

            Assert.False(result.IsError, GetText(result));
            using var doc = JsonDocument.Parse(GetText(result));
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("Ready", doc.RootElement.GetProperty("name").GetString());
            Assert.False(doc.RootElement.GetProperty("disappeared").GetBoolean());
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// WaitForTransient rejects invalid timeouts, empty expectedNameContains, and missing selector.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Open fake session registered in GraftSessionHub
    ///
    /// Steps:
    /// - Call WaitForTransient with appearTimeoutMs=0, disappearTimeoutMs=-1, expectedNameContains="", and neither automationId nor target
    ///
    /// Expected:
    /// - Each call returns IsError true with ok=false
    /// </remarks>
    [Fact]
    public async Task WaitForTransient_InvalidParameters_ReturnsStructuredError()
    {
        var pipeName = "graft-mcp-transient-invalid-" + Guid.NewGuid().ToString("N");
        var server = RunSequenceFakeAgentAsync(pipeName, [WindowTree()]);

        await using var hub = new GraftSessionHub();
        var session = await CreateFakeSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            var results = new[]
            {
                await tools.WaitForTransient(automationId: "ToastBanner", appearTimeoutMs: 0),
                await tools.WaitForTransient(automationId: "ToastBanner", disappearTimeoutMs: -1),
                await tools.WaitForTransient(automationId: "ToastBanner", expectedNameContains: string.Empty),
                await tools.WaitForTransient(),
            };

            foreach (var result in results)
            {
                Assert.True(result.IsError, GetText(result));
                using var doc = JsonDocument.Parse(GetText(result));
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            }
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static TreeNode WindowTree(params TreeNode[] children) =>
        new()
        {
            ControlType = "Window",
            Name = "Main",
            AutomationId = "Main",
            Enabled = true,
            Visible = true,
            Bounds = new ElementBounds(),
            Children = children,
        };

    private static TreeNode Toast(string name, bool visible, int runtimeId) =>
        new()
        {
            RuntimeId = runtimeId,
            ControlType = "TextBlock",
            Name = name,
            AutomationId = "ToastBanner",
            Enabled = true,
            Visible = visible,
            Bounds = new ElementBounds(),
            Children = [],
        };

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
        var session = (GraftSession)instance!;
        session.WaitOptions = new WaitOptions
        {
            ActionTimeout = TimeSpan.FromSeconds(5),
            ExpectTimeout = TimeSpan.FromSeconds(5),
            PollInterval = TimeSpan.FromMilliseconds(15),
        };
        return session;
    }

    private static async Task RunSequenceFakeAgentAsync(string pipeName, IReadOnlyList<TreeNode> sequence)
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

            var index = 0;
            while (true)
            {
                var request = await JsonMessageCodec.ReadRequestAsync(server);
                if (request.Method == ProtocolMethods.GetTree)
                {
                    var tree = sequence[Math.Min(index++, sequence.Count - 1)];
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(new GetTreeResult { Root = tree }, JsonMessageCodec.Options),
                        }
                    );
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

    private static string GetText(CallToolResult result) => string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));
}
