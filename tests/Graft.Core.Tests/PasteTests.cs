using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Core.Scenario;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class PasteTests
{
    private static readonly byte[] MinimalPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// PasteAsync redacts PasswordBox targets automatically and honors PasteOptions.Redact on TextBox across logs, timelines, and failure reports.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent serves a PasswordBox (PwdBox) and a TextBox (ApiKeyBox) and records received paste payloads
    /// - Timeline capture writes to a temporary output directory with Always retention
    ///
    /// Steps:
    /// - Call PasteAsync on PwdBox without Redact=true
    /// - Call PasteAsync on ApiKeyBox with Redact=true and RestoreClipboard=false
    /// - Call PasteAsync on ApiKeyBox with Redact=false and a visible marker
    /// - Force a failure on PwdBox that echoes the pasted secret in the agent error message
    ///
    /// Expected:
    /// - Plaintext reaches the agent on every call with the expected restoreClipboard flag
    /// - FailureReport.Expected, exception message, RecentOperations, timeline.json, and index.html mask the secret and keep the non-secret marker
    /// </remarks>
    [Fact]
    public async Task PasteAsync_PasswordBoxAndExplicitRedact_MasksSecretEverywhere()
    {
        const string pwdSecret = "paste-pwd-secret-1!";
        const string boxSecret = "paste-box-secret-2!";
        const string visible = "paste-visible-text";
        var timelineDir = Path.Combine(Path.GetTempPath(), "graft-paste-redact-" + Guid.NewGuid().ToString("N"));
        var pipeName = "graft-paste-redact-" + Guid.NewGuid().ToString("N");
        var received = new List<(string Text, bool RestoreClipboard)>();
        var failNext = false;
        var server = RunFakeAgentAsync(pipeName, received, () => failNext);

        try
        {
            await using var session = await CreateSessionAsync(pipeName, timelineDir);
            var pwd = session.GetByAutomationId("PwdBox");
            var box = session.GetByAutomationId("ApiKeyBox");

            await pwd.PasteAsync(pwdSecret);
            await box.PasteAsync(boxSecret, new PasteOptions { RestoreClipboard = false, Redact = true });
            await box.PasteAsync(visible, new PasteOptions { RestoreClipboard = true, Redact = false });

            failNext = true;
            var ex = await Assert.ThrowsAsync<GraftException>(() => pwd.PasteAsync(pwdSecret));
            Assert.NotNull(ex.Report);
            Assert.Equal(FailureSteps.Paste, ex.Report.Step);
            Assert.Equal(OperationLog.RedactedValue, ex.Report.Expected);
            Assert.DoesNotContain(pwdSecret, ex.Message, StringComparison.Ordinal);
            Assert.NotNull(ex.Report.RecentOperations);
            Assert.Contains(ex.Report.RecentOperations, e => e.Detail == $"ApiKeyBox={visible}");
            Assert.DoesNotContain(ex.Report.RecentOperations, e => e.Detail?.Contains(pwdSecret, StringComparison.Ordinal) == true);
            Assert.DoesNotContain(ex.Report.RecentOperations, e => e.Detail?.Contains(boxSecret, StringComparison.Ordinal) == true);

            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal([(pwdSecret, true), (boxSecret, false), (visible, true), (pwdSecret, true)], received);

            var timelineJson = await File.ReadAllTextAsync(Path.Combine(timelineDir, "timeline.json"));
            var indexHtml = await File.ReadAllTextAsync(Path.Combine(timelineDir, "index.html"));
            Assert.Contains(visible, timelineJson, StringComparison.Ordinal);
            Assert.Contains(OperationLog.RedactedValue, timelineJson, StringComparison.Ordinal);
            Assert.DoesNotContain(pwdSecret, timelineJson, StringComparison.Ordinal);
            Assert.DoesNotContain(boxSecret, timelineJson, StringComparison.Ordinal);
            Assert.DoesNotContain(pwdSecret, indexHtml, StringComparison.Ordinal);
            Assert.DoesNotContain(boxSecret, indexHtml, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(timelineDir))
            {
                Directory.Delete(timelineDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// ScenarioJson parses paste steps with defaults, explicit options, target selector, and rejects invalid payloads.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid and invalid Scenario JSON documents containing paste steps
    ///
    /// Steps:
    /// - Parse paste with default restoreClipboard/redact and explicit restoreClipboard=false, redact=true
    /// - Parse paste with missing text and non-boolean restoreClipboard
    ///
    /// Expected:
    /// - Defaults compile to RestoreClipboard=true, Redact=false
    /// - Explicit options compile verbatim
    /// - Invalid payloads throw GraftException with action.failed
    /// </remarks>
    [Fact]
    public void ScenarioJson_Paste_ParsesAndValidatesOptions()
    {
        const string validJson = """
            {
              "v": 1,
              "steps": [
                { "action": "paste", "automationId": "Box", "text": "hello" },
                { "action": "paste", "target": { "name": "Secret", "controlType": "PasswordBox" }, "text": "pw", "restoreClipboard": false, "redact": true }
              ]
            }
            """;

        var doc = ScenarioJson.Parse(validJson);
        Assert.Equal(2, doc.Operations.Count);

        var op1 = Assert.IsType<PasteOperation>(doc.Operations[0]);
        Assert.Equal("Box", op1.Target.AutomationId);
        Assert.Equal("hello", op1.Text);
        Assert.True(op1.RestoreClipboard);
        Assert.False(op1.Redact);

        var op2 = Assert.IsType<PasteOperation>(doc.Operations[1]);
        Assert.Equal("Secret", op2.Target.Name);
        Assert.Equal("PasswordBox", op2.Target.ControlType);
        Assert.Equal("pw", op2.Text);
        Assert.False(op2.RestoreClipboard);
        Assert.True(op2.Redact);

        var missingText = Assert.Throws<GraftException>(() =>
            ScenarioJson.Parse("""{ "v": 1, "steps": [ { "action": "paste", "automationId": "Box" } ] }""")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, missingText.Code);

        var badRestore = Assert.Throws<GraftException>(() =>
            ScenarioJson.Parse("""{ "v": 1, "steps": [ { "action": "paste", "automationId": "Box", "text": "x", "restoreClipboard": "yes" } ] }""")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, badRestore.Code);
    }

    /// <summary>
    /// ScenarioRunner executes a paste step and forwards text and restoreClipboard over the wire.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent serves ApiKeyBox and records paste requests
    /// - Scenario contains launch followed by paste with restoreClipboard=false
    ///
    /// Steps:
    /// - Run ScenarioRunner.RunAsync with a fake launcher backed by the fake agent
    ///
    /// Expected:
    /// - The fake agent receives the paste request with matching text and restoreClipboard=false
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_PasteStep_SendsWireRequest()
    {
        var pipeName = "graft-paste-scenario-" + Guid.NewGuid().ToString("N");
        var received = new List<(string Text, bool RestoreClipboard)>();
        var server = RunFakeAgentAsync(pipeName, received, () => false);

        var scenario = ScenarioJson.Parse(
            """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "Dummy.exe" },
                { "action": "paste", "automationId": "ApiKeyBox", "text": "from-scenario", "restoreClipboard": false }
              ]
            }
            """
        );

        await ScenarioRunner.RunAsync(scenario, options: null, (_, ct) => CreateSessionAsync(pipeName, timelineDir: null, ct));
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([("from-scenario", false)], received);
    }

    private static async Task<GraftSession> CreateSessionAsync(string pipeName, string? timelineDir, CancellationToken cancellationToken = default)
    {
        var connection = await AgentConnection.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5), cancellationToken);
        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c ping -n 2 127.0.0.1 >nul",
                CreateNoWindow = true,
                UseShellExecute = false,
            },
        };
        process.Start();
        var timeline = timelineDir is null ? null : new TimelineOptions { OutputDirectory = timelineDir, Retention = TimelineRetention.Always };
        return new GraftSession(process, connection, timeline);
    }

    private static async Task RunFakeAgentAsync(string pipeName, List<(string Text, bool RestoreClipboard)> received, Func<bool> failNext)
    {
        using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await server.WaitForConnectionAsync();

        var handshake = await JsonMessageCodec.ReadRequestAsync(server);
        await WriteOkAsync(server, handshake.Id, new { });

        try
        {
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

                    case ProtocolMethods.Paste:
                        var text = request.Params!.Value.GetProperty("text").GetString()!;
                        var restore = request.Params!.Value.GetProperty("restoreClipboard").GetBoolean();
                        received.Add((text, restore));
                        if (failNext())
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
                                        Message = $"Simulated paste failure (got '{text}').",
                                    },
                                }
                            );
                        }
                        else
                        {
                            await WriteOkAsync(server, request.Id, new { });
                        }

                        break;

                    case ProtocolMethods.Screenshot:
                        await WriteOkAsync(
                            server,
                            request.Id,
                            new ScreenshotResult
                            {
                                Format = "png",
                                Width = 1,
                                Height = 1,
                                ByteLength = MinimalPng.Length,
                            }
                        );
                        await FrameIO.WriteAsync(server, MinimalPng);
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
