using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using Graft.Core;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

/// <summary>
/// Unit tests for <see cref="GraftAtomicTools.ScrollIntoView"/> payload fields.
/// </summary>
public sealed class McpScrollIntoViewTests
{
    /// <summary>
    /// ScrollIntoView emits listAutomationId only when scrolling by list item index.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSessionHub backed by a fake agent exposing an enabled, visible ListBox (ItemsList)
    ///
    /// Steps:
    /// - Call ScrollIntoView with index=null
    /// - Call ScrollIntoView with index=2
    ///
    /// Expected:
    /// - Without index, payload omits listAutomationId and includes automationId and target
    /// - With index, payload includes listAutomationId, index, automationId, and target
    /// </remarks>
    [Fact]
    public async Task ScrollIntoView_ListAutomationId_EmittedOnlyWhenIndexIsSet()
    {
        var pipeName = "graft-mcp-scroll-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName);

        await using var hub = new GraftSessionHub();
        var session = await CreateSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            var elementResult = await tools.ScrollIntoView(automationId: "ItemsList");
            Assert.False(elementResult.IsError, GetText(elementResult));
            using (var doc = JsonDocument.Parse(GetText(elementResult)))
            {
                Assert.False(doc.RootElement.TryGetProperty("listAutomationId", out _));
                Assert.False(doc.RootElement.TryGetProperty("index", out _));
                Assert.Equal("ItemsList", doc.RootElement.GetProperty("automationId").GetString());
                Assert.Equal("ItemsList", doc.RootElement.GetProperty("target").GetProperty("automationId").GetString());
            }

            var itemResult = await tools.ScrollIntoView(automationId: "ItemsList", index: 2);
            Assert.False(itemResult.IsError, GetText(itemResult));
            using (var doc = JsonDocument.Parse(GetText(itemResult)))
            {
                Assert.Equal("ItemsList", doc.RootElement.GetProperty("listAutomationId").GetString());
                Assert.Equal(2, doc.RootElement.GetProperty("index").GetInt32());
                Assert.Equal("Row2", doc.RootElement.GetProperty("automationId").GetString());
                Assert.Equal("ItemsList", doc.RootElement.GetProperty("target").GetProperty("automationId").GetString());
            }
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static string GetText(CallToolResult result) => string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static async Task<GraftSession> CreateSessionAsync(string pipeName)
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
        object[] args = [process, connection, null!];
        var instance = Activator.CreateInstance(
            typeof(GraftSession),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: args,
            culture: null
        );
        return (GraftSession)instance!;
    }

    private static async Task RunFakeAgentAsync(string pipeName)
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
                                    Name = "Sample",
                                    AutomationId = "Main",
                                    Bounds = new ElementBounds(),
                                    Children =
                                    [
                                        new TreeNode
                                        {
                                            ControlType = "ListBox",
                                            Name = "Items",
                                            AutomationId = "ItemsList",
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

                    case ProtocolMethods.ScrollIntoView:
                        var hasIndex = request.Params.HasValue && request.Params.Value.TryGetProperty("index", out _);
                        await WriteOkAsync(
                            server,
                            request.Id,
                            new ElementIdentity { AutomationId = hasIndex ? "Row2" : "ItemsList", RuntimeId = 42 }
                        );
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
}
