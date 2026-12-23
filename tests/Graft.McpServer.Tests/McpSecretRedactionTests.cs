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
/// Secret redaction tests for MCP text-input tools.
/// </summary>
public sealed class McpSecretRedactionTests
{
    /// <summary>
    /// PasswordBox inputs are automatically redacted in MCP SetValue, SendKeys, and TypeHuman tool outputs while plaintext reaches the agent.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSessionHub populated with a session backed by a fake agent exposing a PasswordBox (PwdBox)
    ///
    /// Steps:
    /// - Call SetValue, SendKeys, and TypeHuman on PwdBox with redact=false
    ///
    /// Expected:
    /// - Each tool response contains "[redacted]" instead of the secret
    /// - The fake agent receives the plaintext secret on all three IPC calls
    /// </remarks>
    [Fact]
    public async Task PasswordBox_Tools_AutoRedactOutputWhileSendingPlaintext()
    {
        const string secret = "mcp-pwd-secret!";
        var pipeName = "graft-mcp-redact-pwd-" + Guid.NewGuid().ToString("N");
        var receivedValues = new List<string>();
        var server = RunFakeAgentAsync(pipeName, receivedValues);

        await using var hub = new GraftSessionHub();
        var session = await CreateSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            var setResult = await tools.SetValue(secret, automationId: "PwdBox");
            var sendResult = await tools.SendKeys(secret, automationId: "PwdBox");
            var typeResult = await tools.TypeHuman(secret, delayMs: 0, automationId: "PwdBox");

            AssertRedacted(setResult, "value", secret);
            AssertRedacted(sendResult, "text", secret);
            AssertRedacted(typeResult, "text", secret);
            Assert.Equal([secret, secret, secret], receivedValues);
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// TextBox inputs redact MCP tool outputs when redact=true and echo plaintext when redact=false.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSessionHub populated with a session backed by a fake agent exposing a TextBox (ApiKeyBox)
    ///
    /// Steps:
    /// - Call SetValue, SendKeys, and TypeHuman with redact=true
    /// - Call SetValue with redact=false
    ///
    /// Expected:
    /// - Calls with redact=true return "[redacted]" and do not echo the secret
    /// - The call with redact=false echoes the non-secret value
    /// </remarks>
    [Fact]
    public async Task TextBox_Tools_HonorExplicitRedactFlag()
    {
        const string secret = "mcp-api-token!";
        const string visible = "visible-text";
        var pipeName = "graft-mcp-redact-optin-" + Guid.NewGuid().ToString("N");
        var receivedValues = new List<string>();
        var server = RunFakeAgentAsync(pipeName, receivedValues);

        await using var hub = new GraftSessionHub();
        var session = await CreateSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            AssertRedacted(await tools.SetValue(secret, automationId: "ApiKeyBox", redact: true), "value", secret);
            AssertRedacted(await tools.SendKeys(secret, automationId: "ApiKeyBox", redact: true), "text", secret);
            AssertRedacted(await tools.TypeHuman(secret, delayMs: 0, automationId: "ApiKeyBox", redact: true), "text", secret);

            var plainResult = await tools.SetValue(visible, automationId: "ApiKeyBox", redact: false);
            Assert.False(plainResult.IsError, GetText(plainResult));
            using var doc = JsonDocument.Parse(GetText(plainResult));
            Assert.Equal(visible, doc.RootElement.GetProperty("value").GetString());

            Assert.Equal([secret, secret, secret, visible], receivedValues);
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static void AssertRedacted(CallToolResult result, string propertyName, string secret)
    {
        Assert.False(result.IsError, GetText(result));
        var text = GetText(result);
        Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(text);
        Assert.Equal(OperationLog.RedactedValue, doc.RootElement.GetProperty(propertyName).GetString());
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
        return (GraftSession)
            Activator.CreateInstance(
                typeof(GraftSession),
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                args: [process, connection, null],
                culture: null
            )!;
    }

    private static async Task RunFakeAgentAsync(string pipeName, List<string> receivedValues)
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
                                            ControlType = "PasswordBox",
                                            Name = "Password",
                                            AutomationId = "PwdBox",
                                            Enabled = true,
                                            Visible = true,
                                            Bounds = new ElementBounds(),
                                            Children = [],
                                        },
                                        new TreeNode
                                        {
                                            ControlType = "TextBox",
                                            Name = "ApiKey",
                                            AutomationId = "ApiKeyBox",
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

                    case ProtocolMethods.SetValue:
                        receivedValues.Add(request.Params!.Value.GetProperty("value").GetString()!);
                        await WriteOkAsync(server, request.Id, new { });
                        break;

                    case ProtocolMethods.SendKeys:
                    case ProtocolMethods.TypeHuman:
                        receivedValues.Add(request.Params!.Value.GetProperty("text").GetString()!);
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
}
