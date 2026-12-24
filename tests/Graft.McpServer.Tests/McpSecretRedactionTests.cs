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

    /// <summary>
    /// graft_paste is registered with the expected MCP tool name and honors mandatory PasswordBox redaction and explicit redact/restoreClipboard options.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSessionHub populated with a session backed by a fake agent exposing PwdBox (PasswordBox) and ApiKeyBox (TextBox)
    ///
    /// Steps:
    /// - Verify the McpServerTool attribute name on GraftAtomicTools.Paste is "graft_paste"
    /// - Call Paste on PwdBox with redact=false
    /// - Call Paste on ApiKeyBox with redact=true
    /// - Call Paste on ApiKeyBox with redact=false and restoreClipboard=false
    ///
    /// Expected:
    /// - PasswordBox and redact=true outputs mask the text with "[redacted]"
    /// - Non-redacted output echoes the text and restoreClipboard=false
    /// - Wire payloads receive plaintext for all three calls
    /// </remarks>
    [Fact]
    public async Task PasteTool_RegistrationInvocationAndRedaction_BehaveAsDesigned()
    {
        var method = typeof(GraftAtomicTools).GetMethod(nameof(GraftAtomicTools.Paste));
        Assert.NotNull(method);
        var attr = method.GetCustomAttribute<ModelContextProtocol.Server.McpServerToolAttribute>();
        Assert.NotNull(attr);
        Assert.Equal("graft_paste", attr.Name);

        const string pwdSecret = "mcp-paste-pwd!";
        const string boxSecret = "mcp-paste-token!";
        const string visible = "mcp-paste-visible";
        var pipeName = "graft-mcp-paste-" + Guid.NewGuid().ToString("N");
        var receivedValues = new List<string>();
        var server = RunFakeAgentAsync(pipeName, receivedValues);

        await using var hub = new GraftSessionHub();
        var session = await CreateSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            AssertRedacted(await tools.Paste(pwdSecret, automationId: "PwdBox"), "text", pwdSecret);
            AssertRedacted(await tools.Paste(boxSecret, automationId: "ApiKeyBox", redact: true), "text", boxSecret);

            var plainResult = await tools.Paste(visible, automationId: "ApiKeyBox", restoreClipboard: false, redact: false);
            Assert.False(plainResult.IsError, GetText(plainResult));
            using var doc = JsonDocument.Parse(GetText(plainResult));
            Assert.Equal(visible, doc.RootElement.GetProperty("text").GetString());
            Assert.False(doc.RootElement.GetProperty("restoreClipboard").GetBoolean());

            Assert.Equal([pwdSecret, boxSecret, visible], receivedValues);
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// graft_set_cell_value masks its response when redact=true and echoes plaintext when redact=false while sending plaintext over IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSessionHub backed by a fake agent exposing DataGrid (SecretGrid)
    ///
    /// Steps:
    /// - Call SetCellValue with redact=true and a secret value
    /// - Call SetCellValue with redact=false and a visible marker
    ///
    /// Expected:
    /// - Redacted call outputs "[redacted]" without the secret
    /// - Non-redacted call echoes the visible marker
    /// - Wire payloads contain plaintext for both calls
    /// </remarks>
    [Fact]
    public async Task SetCellValue_HonorsExplicitRedactFlag()
    {
        const string secret = "mcp-cell-secret!";
        const string visible = "visible-cell";
        var pipeName = "graft-mcp-redact-cell-" + Guid.NewGuid().ToString("N");
        var receivedValues = new List<string>();
        var server = RunFakeAgentAsync(pipeName, receivedValues);

        await using var hub = new GraftSessionHub();
        var session = await CreateSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            AssertRedacted(await tools.SetCellValue(secret, row: 0, automationId: "SecretGrid", column: 0, redact: true), "value", secret);

            var plainResult = await tools.SetCellValue(visible, row: 0, automationId: "SecretGrid", column: 0, redact: false);
            Assert.False(plainResult.IsError, GetText(plainResult));
            using var doc = JsonDocument.Parse(GetText(plainResult));
            Assert.Equal(visible, doc.RootElement.GetProperty("value").GetString());

            Assert.Equal([secret, visible], receivedValues);
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// MCP error payloads scrub plaintext secrets echoed by agent validation errors when redact=true or targeting a PasswordBox.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSessionHub backed by a fake agent that fails setValue and setCellValue with an error echoing the submitted value
    ///
    /// Steps:
    /// - Call SetValue on ApiKeyBox with redact=true, SetValue on PwdBox with redact=false, and SetCellValue on SecretGrid with redact=true
    ///
    /// Expected:
    /// - Each call returns IsError=true with "[redacted]" in the error message and never leaks the plaintext secret
    /// </remarks>
    [Fact]
    public async Task ErrorPath_AgentEchoesSecret_ScrubsMcpErrorOutput()
    {
        const string apiSecret = "sk-top-secret-9999";
        const string pwdSecret = "sk-pwd-error-8888";
        const string cellSecret = "sk-cell-error-7777";
        var pipeName = "graft-mcp-redact-err-" + Guid.NewGuid().ToString("N");
        var receivedValues = new List<string>();
        var server = RunFakeAgentAsync(pipeName, receivedValues, failWithEchoedValue: true);

        await using var hub = new GraftSessionHub();
        var session = await CreateSessionAsync(pipeName);
        hub.SetSession(session);
        var tools = new GraftAtomicTools(hub);

        try
        {
            var apiError = await tools.SetValue(apiSecret, automationId: "ApiKeyBox", redact: true);
            var pwdError = await tools.SetValue(pwdSecret, automationId: "PwdBox", redact: false);
            var cellError = await tools.SetCellValue(cellSecret, row: 0, automationId: "SecretGrid", column: 0, redact: true);

            AssertErrorRedacted(apiError, apiSecret);
            AssertErrorRedacted(pwdError, pwdSecret);
            AssertErrorRedacted(cellError, cellSecret);
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// GraftAtomicTools.ScrubReport strips tree, diff, healing candidates, screenshot paths, and app diagnostics while scrubbing nested failures and recent operations.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - FailureReport containing a nested FailureReport, Tree, TreeDiff, HealingCandidates, ScreenshotPath, AppDiagnostics, and RecentOperations embedding a secret
    ///
    /// Steps:
    /// - Call GraftAtomicTools.ScrubReport with the secret value
    ///
    /// Expected:
    /// - Tree, TreeDiff, HealingCandidates, ScreenshotPath, and AppDiagnostics are null on both outer and nested reports
    /// - Expected, Actual, and RecentOperations.Detail replace the secret with "[redacted]"
    /// </remarks>
    [Fact]
    public void ScrubReport_StripsDiagnosticsAndScrubsNestedFailures()
    {
        const string secret = "nested-secret-4242";
        var nested = new FailureReport
        {
            Step = FailureSteps.SetValue,
            Expected = $"val={secret}",
            Actual = $"act={secret}",
            Selector = new FailureReportSelector { AutomationId = "Box" },
            RecentOperations = [new OperationLogEntry { Action = FailureSteps.SetValue, Detail = $"Box={secret}" }],
            Tree = new TreeNode
            {
                ControlType = "TextBox",
                Name = secret,
                AutomationId = "Box",
                Bounds = new ElementBounds(),
                Children = [],
            },
            ScreenshotPath = @"C:\temp\secret.png",
            AppDiagnostics =
            [
                new AppDiagnosticEntry
                {
                    Timestamp = DateTimeOffset.UtcNow,
                    Category = AppDiagnosticCategories.Binding,
                    Message = $"Binding failed for {secret}",
                },
            ],
        };
        var outer = new FailureReport
        {
            Step = FailureSteps.SetValue,
            Selector = new FailureReportSelector { AutomationId = "Box" },
            Tree = nested.Tree,
            TreeDiff = new TreeDiff
            {
                Added = [],
                Removed = [],
                Changed = [],
            },
            HealingCandidates =
            [
                new HealingCandidate
                {
                    Score = 1,
                    Selector = nested.Selector,
                    Reason = "relaxed",
                },
            ],
            ScreenshotPath = @"C:\temp\outer.png",
            AppDiagnostics = nested.AppDiagnostics,
            Failures = [nested],
        };

        var scrubbed = GraftAtomicTools.ScrubReport(outer, secret)!;
        Assert.Null(scrubbed.Tree);
        Assert.Null(scrubbed.TreeDiff);
        Assert.Null(scrubbed.HealingCandidates);
        Assert.Null(scrubbed.ScreenshotPath);
        Assert.Null(scrubbed.AppDiagnostics);
        var child = Assert.Single(scrubbed.Failures!);
        Assert.Null(child.Tree);
        Assert.Null(child.ScreenshotPath);
        Assert.Null(child.AppDiagnostics);
        Assert.Equal($"val={OperationLog.RedactedValue}", child.Expected);
        Assert.Equal($"act={OperationLog.RedactedValue}", child.Actual);
        Assert.Equal($"Box={OperationLog.RedactedValue}", Assert.Single(child.RecentOperations!).Detail);
    }

    /// <summary>
    /// GraftAtomicTools.ScrubReport preserves StepPath and StepDescription on both outer and nested reports.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Outer and nested FailureReport objects with StepPath and StepDescription alongside sensitive Expected/Actual text
    ///
    /// Steps:
    /// - Call GraftAtomicTools.ScrubReport with the secret value
    ///
    /// Expected:
    /// - StepPath and StepDescription are preserved verbatim on outer and nested reports while secrets in Expected/Actual are redacted
    /// </remarks>
    [Fact]
    public void ScrubReport_PreservesStepPathAndStepDescription()
    {
        const string secret = "step-secret-999";
        var nested = new FailureReport
        {
            Step = FailureSteps.SetValue,
            StepPath = ["Outer", "Inner"],
            StepDescription = "Enters credentials",
            Expected = $"val={secret}",
            Actual = $"act={secret}",
            Selector = new FailureReportSelector { AutomationId = "Box" },
        };
        var outer = new FailureReport
        {
            Step = FailureSteps.SoftAssert,
            StepPath = ["Outer"],
            StepDescription = "Completes login flow",
            Selector = new FailureReportSelector(),
            Failures = [nested],
        };

        var scrubbed = GraftAtomicTools.ScrubReport(outer, secret)!;
        Assert.Equal(["Outer"], scrubbed.StepPath);
        Assert.Equal("Completes login flow", scrubbed.StepDescription);

        var child = Assert.Single(scrubbed.Failures!);
        Assert.Equal(["Outer", "Inner"], child.StepPath);
        Assert.Equal("Enters credentials", child.StepDescription);
        Assert.Equal($"val={OperationLog.RedactedValue}", child.Expected);
        Assert.Equal($"act={OperationLog.RedactedValue}", child.Actual);
    }

    private static void AssertErrorRedacted(CallToolResult result, string secret)
    {
        Assert.True(result.IsError);
        var text = GetText(result);
        Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        Assert.Contains(OperationLog.RedactedValue, text, StringComparison.Ordinal);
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
        var instance = Activator.CreateInstance(
            typeof(GraftSession),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: [process, connection, null],
            culture: null
        );
        return (GraftSession)instance!;
    }

    private static async Task RunFakeAgentAsync(string pipeName, List<string> receivedValues, bool failWithEchoedValue = false)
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
                                        new TreeNode
                                        {
                                            ControlType = "DataGrid",
                                            Name = "SecretGrid",
                                            AutomationId = "SecretGrid",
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
                    case ProtocolMethods.SetCellValue:
                        var value = request.Params!.Value.GetProperty("value").GetString()!;
                        receivedValues.Add(value);
                        if (failWithEchoedValue)
                        {
                            await JsonMessageCodec.WriteResponseAsync(
                                server,
                                new ResponseMessage
                                {
                                    V = ProtocolVersion.Current,
                                    Id = request.Id,
                                    Ok = false,
                                    Error = new ErrorObject
                                    {
                                        Code = GraftErrorCodes.ActionFailed,
                                        Message = $"requires an invariant-culture number (got '{value}')",
                                    },
                                }
                            );
                        }
                        else
                        {
                            await WriteOkAsync(server, request.Id, new { });
                        }

                        break;

                    case ProtocolMethods.SendKeys:
                    case ProtocolMethods.TypeHuman:
                    case ProtocolMethods.Paste:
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
