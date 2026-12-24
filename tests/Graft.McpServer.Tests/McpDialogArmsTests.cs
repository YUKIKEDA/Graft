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
/// Non-UI unit tests for <c>graft_get_dialog_arms</c>.
/// </summary>
public sealed class McpDialogArmsTests
{
    /// <summary>
    /// GetDialogArms returns openFile, saveFile, openFolder, messageBox, and pendingCount and propagates RPC errors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake named-pipe agent serving configurable PendingDialogArmsResult payloads
    /// - GraftSessionHub populated with a session connected to the fake agent
    ///
    /// Steps:
    /// - Call tools.GetDialogArms() when openFile, openFolder, and messageBox are pending
    /// - Clear all arms and call tools.GetDialogArms() again
    /// - Trigger a getDialogArms RPC error and call tools.GetDialogArms()
    ///
    /// Expected:
    /// - First call returns ok=true with openFile=true, saveFile=false, openFolder=true, messageBox=true, pendingCount=3
    /// - Second call returns ok=true with all four booleans false and pendingCount=0
    /// - Third call returns IsError=true, ok=false, code=action.failed, and report.step=getDialogArms
    /// </remarks>
    [Fact]
    public async Task GetDialogArms_ReturnsPendingFlagsAndCount_AndPropagatesErrors()
    {
        var pipeName = "graft-mcp-arms-" + Guid.NewGuid().ToString("N");
        var state = new FakeDialogArmState
        {
            Result = new PendingDialogArmsResult
            {
                OpenFile = true,
                SaveFile = false,
                OpenFolder = true,
                MessageBox = true,
            },
        };
        var server = RunFakeAgentAsync(pipeName, state);

        await using var hub = new GraftSessionHub();
        var session = await CreateFakeSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            var pendingResult = await tools.GetDialogArms();
            Assert.False(pendingResult.IsError, GetText(pendingResult));
            using (var doc = JsonDocument.Parse(GetText(pendingResult)))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.True(doc.RootElement.GetProperty("openFile").GetBoolean());
                Assert.False(doc.RootElement.GetProperty("saveFile").GetBoolean());
                Assert.True(doc.RootElement.GetProperty("openFolder").GetBoolean());
                Assert.True(doc.RootElement.GetProperty("messageBox").GetBoolean());
                Assert.Equal(3, doc.RootElement.GetProperty("pendingCount").GetInt32());
            }

            state.Result = new PendingDialogArmsResult();
            var emptyResult = await tools.GetDialogArms();
            Assert.False(emptyResult.IsError, GetText(emptyResult));
            using (var doc = JsonDocument.Parse(GetText(emptyResult)))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.False(doc.RootElement.GetProperty("openFile").GetBoolean());
                Assert.False(doc.RootElement.GetProperty("saveFile").GetBoolean());
                Assert.False(doc.RootElement.GetProperty("openFolder").GetBoolean());
                Assert.False(doc.RootElement.GetProperty("messageBox").GetBoolean());
                Assert.Equal(0, doc.RootElement.GetProperty("pendingCount").GetInt32());
            }

            state.FailRpc = true;
            var errorResult = await tools.GetDialogArms();
            Assert.True(errorResult.IsError);
            using (var doc = JsonDocument.Parse(GetText(errorResult)))
            {
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
                Assert.Equal(FailureSteps.GetDialogArms, doc.RootElement.GetProperty("report").GetProperty("step").GetString());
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

    private static async Task RunFakeAgentAsync(string pipeName, FakeDialogArmState state)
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
                if (request.Method == ProtocolMethods.GetDialogArms)
                {
                    if (state.FailRpc)
                    {
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = request.Id,
                                Ok = false,
                                Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = "Simulated getDialogArms failure." },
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
                            Result = JsonSerializer.SerializeToElement(state.Result, JsonMessageCodec.Options),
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

    private sealed class FakeDialogArmState
    {
        public PendingDialogArmsResult Result { get; set; } = new();

        public bool FailRpc { get; set; }
    }
}
