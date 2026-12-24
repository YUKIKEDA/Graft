using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class SecretRedactionTests
{
    private static readonly byte[] MinimalPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// PasswordBox targets automatically redact values from OperationLog, OperationTimeline, and FailureReport while still sending plaintext over IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent serves a tree containing a PasswordBox (PwdBox) and records received wire payloads
    /// - Timeline capture writes to a temporary output directory with Always retention
    ///
    /// Steps:
    /// - Call SetValueAsync, SendKeysAsync, and TypeHumanAsync on PwdBox without passing redact=true
    /// - Force a failure on SetValueAsync to inspect FailureReport.Expected and RecentOperations
    /// - Finalize the timeline and read timeline.json and index.html
    ///
    /// Expected:
    /// - Wire payloads contain the plaintext secret
    /// - FailureReport.Expected, RecentOperations, timeline.json, and index.html contain "[redacted]" and never contain the plaintext secret
    /// </remarks>
    [Fact]
    public async Task PasswordBox_TextInputs_AutoRedactEverywhereWhileSendingPlaintext()
    {
        const string secret = "s3cr3t-passw0rd-auto!";
        var timelineDir = Path.Combine(Path.GetTempPath(), "graft-redact-auto-" + Guid.NewGuid().ToString("N"));
        var pipeName = "graft-redact-auto-" + Guid.NewGuid().ToString("N");
        var receivedValues = new List<string>();
        var failNextSetValue = false;
        var server = RunFakeAgentAsync(pipeName, receivedValues, () => failNextSetValue);

        try
        {
            await using var session = await CreateSessionAsync(pipeName, timelineDir);
            var pwd = session.GetByAutomationId("PwdBox");

            await pwd.SetValueAsync(secret);
            await pwd.SendKeysAsync(secret);
            await pwd.TypeHumanAsync(secret, TimeSpan.Zero);

            failNextSetValue = true;
            var ex = await Assert.ThrowsAsync<GraftException>(() => pwd.SetValueAsync(secret));
            Assert.NotNull(ex.Report);
            Assert.Equal(OperationLog.RedactedValue, ex.Report.Expected);
            Assert.Null(ex.Report.Tree);
            Assert.Null(ex.Report.TreeDiff);
            Assert.Null(ex.Report.HealingCandidates);
            Assert.Null(ex.Report.ScreenshotPath);
            Assert.NotNull(ex.Report.RecentOperations);
            Assert.Equal(3, ex.Report.RecentOperations.Count);
            Assert.All(
                ex.Report.RecentOperations,
                entry =>
                {
                    Assert.NotNull(entry.Detail);
                    Assert.Contains(OperationLog.RedactedValue, entry.Detail, StringComparison.Ordinal);
                    Assert.DoesNotContain(secret, entry.Detail, StringComparison.Ordinal);
                }
            );
            if (ex.Report.ScreenshotPath is { } shotPath && File.Exists(shotPath))
            {
                File.Delete(shotPath);
            }

            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal([secret, secret, secret, secret], receivedValues);

            var timelineJson = await File.ReadAllTextAsync(Path.Combine(timelineDir, "timeline.json"));
            var indexHtml = await File.ReadAllTextAsync(Path.Combine(timelineDir, "index.html"));
            Assert.Contains(OperationLog.RedactedValue, timelineJson, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, timelineJson, StringComparison.Ordinal);
            Assert.Contains(OperationLog.RedactedValue, indexHtml, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, indexHtml, StringComparison.Ordinal);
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
    /// Plain TextBox inputs honor the explicit redact flag across OperationLog, OperationTimeline, and FailureReport.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent serves a tree containing a TextBox (ApiKeyBox)
    /// - Timeline capture writes to a temporary output directory with Always retention
    ///
    /// Steps:
    /// - Call SetValueAsync, SendKeysAsync, and TypeHumanAsync with redact=true and a secret value
    /// - Force a failure with redact=true to inspect FailureReport.Expected and RecentOperations
    /// - Call SetValueAsync with redact=false and a non-secret marker
    ///
    /// Expected:
    /// - The secret never appears in FailureReport.Expected, RecentOperations, timeline.json, or index.html
    /// - The non-secret marker is preserved when redact=false
    /// </remarks>
    [Fact]
    public async Task TextBox_ExplicitRedact_MasksSecretAndPreservesNonSecret()
    {
        const string secret = "api-key-987654321!";
        const string visible = "public-label";
        var timelineDir = Path.Combine(Path.GetTempPath(), "graft-redact-optin-" + Guid.NewGuid().ToString("N"));
        var pipeName = "graft-redact-optin-" + Guid.NewGuid().ToString("N");
        var receivedValues = new List<string>();
        var failNextSetValue = false;
        var server = RunFakeAgentAsync(pipeName, receivedValues, () => failNextSetValue);

        try
        {
            await using var session = await CreateSessionAsync(pipeName, timelineDir);
            var box = session.GetByAutomationId("ApiKeyBox");

            await box.SetValueAsync(secret, redact: true);
            await box.SendKeysAsync(secret, redact: true);
            await box.TypeHumanAsync(secret, TimeSpan.Zero, redact: true);
            await box.SetValueAsync(visible, redact: false);

            failNextSetValue = true;
            var ex = await Assert.ThrowsAsync<GraftException>(() => box.SetValueAsync(secret, redact: true));
            Assert.NotNull(ex.Report);
            Assert.Equal(OperationLog.RedactedValue, ex.Report.Expected);
            Assert.Null(ex.Report.Tree);
            Assert.Null(ex.Report.TreeDiff);
            Assert.Null(ex.Report.HealingCandidates);
            Assert.Null(ex.Report.ScreenshotPath);
            Assert.NotNull(ex.Report.RecentOperations);
            Assert.Contains(ex.Report.RecentOperations, e => e.Detail == $"ApiKeyBox={visible}");
            Assert.DoesNotContain(ex.Report.RecentOperations, e => e.Detail?.Contains(secret, StringComparison.Ordinal) == true);
            if (ex.Report.ScreenshotPath is { } shotPath && File.Exists(shotPath))
            {
                File.Delete(shotPath);
            }

            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal([secret, secret, secret, visible, secret], receivedValues);

            var timelineJson = await File.ReadAllTextAsync(Path.Combine(timelineDir, "timeline.json"));
            var indexHtml = await File.ReadAllTextAsync(Path.Combine(timelineDir, "index.html"));
            Assert.Contains(visible, timelineJson, StringComparison.Ordinal);
            Assert.Contains(OperationLog.RedactedValue, timelineJson, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, timelineJson, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, indexHtml, StringComparison.Ordinal);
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
    /// Echoed secrets in agent error messages are scrubbed and innerException is omitted for both PasswordBox auto-redaction and explicit redact=true.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent exposes PasswordBox (PwdBox) and TextBox (ApiKeyBox) and echoes the submitted value in its setValue error message
    ///
    /// Steps:
    /// - Call SetValueAsync on PwdBox with redact=false and on ApiKeyBox with redact=true
    /// - Call SetValueWithRedactionInfoAsync on PwdBox (redact=false), ApiKeyBox (redact=true), and ApiKeyBox (redact=false) when succeeding
    ///
    /// Expected:
    /// - Failing calls scrub the secret from GraftException.Message, set InnerException to null, and mask FailureReport.Expected
    /// - SetValueWithRedactionInfoAsync returns true, true, and false respectively
    /// </remarks>
    [Fact]
    public async Task TextInput_AgentErrorEchoingSecret_ScrubsMessageAndOmitsInnerException()
    {
        const string pwdSecret = "pwd-echoed-secret-111!";
        const string boxSecret = "sk-echoed-secret-222!";
        var timelineDir = Path.Combine(Path.GetTempPath(), "graft-redact-err-" + Guid.NewGuid().ToString("N"));
        var pipeName = "graft-redact-err-" + Guid.NewGuid().ToString("N");
        var receivedValues = new List<string>();
        var failNext = false;
        var server = RunFakeAgentAsync(pipeName, receivedValues, () => failNext, echoValueInError: true);

        try
        {
            await using var session = await CreateSessionAsync(pipeName, timelineDir);
            var pwd = session.GetByAutomationId("PwdBox");
            var box = session.GetByAutomationId("ApiKeyBox");

            Assert.True(await pwd.SetValueWithRedactionInfoAsync(pwdSecret, redact: false));
            Assert.True(await box.SetValueWithRedactionInfoAsync(boxSecret, redact: true));
            Assert.False(await box.SetValueWithRedactionInfoAsync("public", redact: false));

            failNext = true;
            var pwdEx = await Assert.ThrowsAsync<GraftException>(() => pwd.SetValueAsync(pwdSecret));
            Assert.DoesNotContain(pwdSecret, pwdEx.Message, StringComparison.Ordinal);
            Assert.Contains(OperationLog.RedactedValue, pwdEx.Message, StringComparison.Ordinal);
            Assert.Null(pwdEx.InnerException);
            Assert.Equal(OperationLog.RedactedValue, pwdEx.Report?.Expected);
            Assert.Null(pwdEx.Report?.Tree);
            Assert.Null(pwdEx.Report?.TreeDiff);
            Assert.Null(pwdEx.Report?.HealingCandidates);
            Assert.Null(pwdEx.Report?.ScreenshotPath);
            DeleteFailureScreenshot(pwdEx);

            var boxEx = await Assert.ThrowsAsync<GraftException>(() => box.SetValueAsync(boxSecret, redact: true));
            Assert.DoesNotContain(boxSecret, boxEx.Message, StringComparison.Ordinal);
            Assert.Contains(OperationLog.RedactedValue, boxEx.Message, StringComparison.Ordinal);
            Assert.Null(boxEx.InnerException);
            Assert.Equal(OperationLog.RedactedValue, boxEx.Report?.Expected);
            Assert.Null(boxEx.Report?.Tree);
            Assert.Null(boxEx.Report?.TreeDiff);
            Assert.Null(boxEx.Report?.HealingCandidates);
            Assert.Null(boxEx.Report?.ScreenshotPath);
            DeleteFailureScreenshot(boxEx);

            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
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
    /// SetCellValueAsync with redact=true masks cell values in OperationLog, OperationTimeline, FailureReport, and echoed agent error messages.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent exposes DataGrid (SecretGrid) and records setCellValue wire payloads
    /// - Timeline capture writes to a temporary directory with Always retention
    ///
    /// Steps:
    /// - Call SetCellValueAsync by column index and columnKey with redact=true and secret value
    /// - Call SetCellValueAsync with redact=false and a visible marker
    /// - Force a setCellValue failure echoing the secret value with redact=true
    ///
    /// Expected:
    /// - Wire payloads carry plaintext
    /// - FailureReport.Expected, RecentOperations, timeline.json, index.html, and GraftException.Message never contain the secret
    /// - Visible marker is preserved and InnerException is null on the redacted error
    /// </remarks>
    [Fact]
    public async Task SetCellValue_ExplicitRedact_MasksLogsTimelineFailureAndEchoedError()
    {
        const string secret = "cell-secret-token-777!";
        const string visible = "public-cell";
        var timelineDir = Path.Combine(Path.GetTempPath(), "graft-redact-cell-" + Guid.NewGuid().ToString("N"));
        var pipeName = "graft-redact-cell-" + Guid.NewGuid().ToString("N");
        var receivedValues = new List<string>();
        var failNext = false;
        var server = RunFakeAgentAsync(pipeName, receivedValues, () => failNext, echoValueInError: true);

        try
        {
            await using var session = await CreateSessionAsync(pipeName, timelineDir);
            var grid = session.GetByAutomationId("SecretGrid");

            await grid.SetCellValueAsync(0, 1, secret, redact: true);
            await grid.SetCellValueAsync(0, "Token", secret, redact: true);
            await grid.SetCellValueAsync(0, 1, visible, redact: false);

            failNext = true;
            var ex = await Assert.ThrowsAsync<GraftException>(() => grid.SetCellValueAsync(0, "Token", secret, redact: true));
            Assert.DoesNotContain(secret, ex.Message, StringComparison.Ordinal);
            Assert.Contains(OperationLog.RedactedValue, ex.Message, StringComparison.Ordinal);
            Assert.Null(ex.InnerException);
            Assert.NotNull(ex.Report);
            Assert.Equal(OperationLog.RedactedValue, ex.Report.Expected);
            Assert.Null(ex.Report.Tree);
            Assert.Null(ex.Report.TreeDiff);
            Assert.Null(ex.Report.HealingCandidates);
            Assert.Null(ex.Report.ScreenshotPath);
            Assert.NotNull(ex.Report.RecentOperations);
            Assert.Contains(ex.Report.RecentOperations, e => e.Detail == $"SecretGrid[0,1]={visible}");
            Assert.DoesNotContain(ex.Report.RecentOperations, e => e.Detail?.Contains(secret, StringComparison.Ordinal) == true);
            DeleteFailureScreenshot(ex);

            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal([secret, secret, visible, secret], receivedValues);

            var timelineJson = await File.ReadAllTextAsync(Path.Combine(timelineDir, "timeline.json"));
            var indexHtml = await File.ReadAllTextAsync(Path.Combine(timelineDir, "index.html"));
            Assert.Contains(visible, timelineJson, StringComparison.Ordinal);
            Assert.Contains(OperationLog.RedactedValue, timelineJson, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, timelineJson, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, indexHtml, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(timelineDir))
            {
                Directory.Delete(timelineDir, recursive: true);
            }
        }
    }

    private static void DeleteFailureScreenshot(GraftException ex)
    {
        if (ex.Report?.ScreenshotPath is { } shotPath && File.Exists(shotPath))
        {
            File.Delete(shotPath);
        }
    }

    private static async Task<GraftSession> CreateSessionAsync(string pipeName, string timelineDir)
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
        return new GraftSession(process, connection, new TimelineOptions { OutputDirectory = timelineDir, Retention = TimelineRetention.Always });
    }

    private static async Task RunFakeAgentAsync(
        string pipeName,
        List<string> receivedValues,
        Func<bool> failNextSetValue,
        bool echoValueInError = false
    )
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
                        if (failNextSetValue())
                        {
                            var errorMessage = echoValueInError ? $"Simulated failure (got '{value}')." : "Simulated setValue failure.";
                            await JsonMessageCodec.WriteResponseAsync(
                                server,
                                new ResponseMessage
                                {
                                    V = ProtocolVersion.Current,
                                    Id = request.Id,
                                    Ok = false,
                                    Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = errorMessage },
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
                        receivedValues.Add(request.Params!.Value.GetProperty("text").GetString()!);
                        await WriteOkAsync(server, request.Id, new { });
                        break;

                    case ProtocolMethods.Paste:
                        var pasteText = request.Params!.Value.GetProperty("text").GetString()!;
                        receivedValues.Add(pasteText);
                        if (failNextSetValue())
                        {
                            var errorMessage = echoValueInError ? $"Simulated failure (got '{pasteText}')." : "Simulated paste failure.";
                            await JsonMessageCodec.WriteResponseAsync(
                                server,
                                new ResponseMessage
                                {
                                    V = ProtocolVersion.Current,
                                    Id = request.Id,
                                    Ok = false,
                                    Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = errorMessage },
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
