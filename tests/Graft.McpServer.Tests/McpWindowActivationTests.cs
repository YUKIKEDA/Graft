using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using Graft.Core;
using Graft.Core.Diagnostics;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

/// <summary>
/// Non-UI unit tests for <c>graft_activate_window</c>.
/// </summary>
public sealed class McpWindowActivationTests
{
    /// <summary>
    /// ActivateWindow sends activateWindow with omitted or explicit windowId and propagates window.notFound errors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake named-pipe agent handling handshake and activateWindow, returning window.notFound for windowId=99
    /// - GraftSessionHub populated with a session connected to the fake agent
    ///
    /// Steps:
    /// - Call tools.ActivateWindow() with omitted windowId
    /// - Call tools.ActivateWindow(windowId: 2)
    /// - Call tools.ActivateWindow(windowId: 99)
    ///
    /// Expected:
    /// - Omitted call returns ok=true with no windowId field and sends empty params
    /// - Explicit call returns ok=true with windowId=2 and sends {"windowId":2}
    /// - Unknown windowId returns IsError=true, ok=false, code=window.notFound, and report.step=activateWindow
    /// </remarks>
    [Fact]
    public async Task ActivateWindow_OmittedExplicitAndNotFound_ReturnsExpectedToolResults()
    {
        var pipeName = "graft-mcp-activate-" + Guid.NewGuid().ToString("N");
        var received = new List<(string Method, JsonElement? Params)>();
        var server = RunFakeAgentAsync(pipeName, received, failWindowId: 99);

        await using var hub = new GraftSessionHub();
        var session = await CreateFakeSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            var omittedResult = await tools.ActivateWindow();
            Assert.False(omittedResult.IsError, GetText(omittedResult));
            using (var doc = JsonDocument.Parse(GetText(omittedResult)))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.False(doc.RootElement.TryGetProperty("windowId", out _));
            }

            var explicitResult = await tools.ActivateWindow(windowId: 2);
            Assert.False(explicitResult.IsError, GetText(explicitResult));
            using (var doc = JsonDocument.Parse(GetText(explicitResult)))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(2, doc.RootElement.GetProperty("windowId").GetInt32());
            }

            var notFoundResult = await tools.ActivateWindow(windowId: 99);
            Assert.True(notFoundResult.IsError);
            using (var doc = JsonDocument.Parse(GetText(notFoundResult)))
            {
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(GraftErrorCodes.WindowNotFound, doc.RootElement.GetProperty("code").GetString());
                Assert.Equal(FailureSteps.ActivateWindow, doc.RootElement.GetProperty("report").GetProperty("step").GetString());
            }
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        var activateCalls = received.Where(r => r.Method == ProtocolMethods.ActivateWindow).ToList();
        Assert.Equal(3, activateCalls.Count);
        Assert.False(activateCalls[0].Params!.Value.TryGetProperty("windowId", out _));
        Assert.Equal(2, activateCalls[1].Params!.Value.GetProperty("windowId").GetInt32());
        Assert.Equal(99, activateCalls[2].Params!.Value.GetProperty("windowId").GetInt32());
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

    private static async Task RunFakeAgentAsync(string pipeName, List<(string Method, JsonElement? Params)> received, int failWindowId)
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
                received.Add((request.Method, request.Params?.Clone()));

                if (
                    request.Method == ProtocolMethods.ActivateWindow
                    && request.Params is { ValueKind: JsonValueKind.Object } p
                    && p.TryGetProperty("windowId", out var idEl)
                    && idEl.TryGetInt32(out var idVal)
                    && idVal == failWindowId
                )
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = false,
                            Error = new ErrorObject { Code = GraftErrorCodes.WindowNotFound, Message = $"Window id {failWindowId} was not found." },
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
                        Ok = true,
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
