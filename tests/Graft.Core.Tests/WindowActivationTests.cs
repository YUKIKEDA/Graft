using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Core.Scenario;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for <c>activateWindow</c> across <see cref="AgentConnection"/>, <see cref="GraftSession"/>,
/// <see cref="ScenarioJson"/>, and <see cref="ScenarioRunner"/>.
/// </summary>
public sealed class WindowActivationTests
{
    /// <summary>
    /// ScenarioJson parses activateWindow steps with omitted and explicit windowId and optional description.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid v=1 scenario JSON containing two activateWindow steps (omitted windowId and explicit windowId)
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - First operation has null WindowId
    /// - Second operation has WindowId 2 and preserves Description
    /// </remarks>
    [Fact]
    public void ScenarioJson_ParsesActivateWindowOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "activateWindow" },
                { "action": "activateWindow", "windowId": 2, "description": "Focus secondary window" }
              ]
            }
            """;

        var doc = ScenarioJson.Parse(json);

        Assert.Collection(
            doc.Operations,
            op =>
            {
                var activate = Assert.IsType<ActivateWindowOperation>(op);
                Assert.Null(activate.WindowId);
                Assert.Null(activate.Description);
            },
            op =>
            {
                var activate = Assert.IsType<ActivateWindowOperation>(op);
                Assert.Equal(2, activate.WindowId);
                Assert.Equal("Focus secondary window", activate.Description);
            }
        );
    }

    /// <summary>
    /// ScenarioJson rejects invalid windowId types on activateWindow with GraftException (action.failed).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - InlineData covering string, floating-point, boolean, and null windowId values
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{ "v": 1, "steps": [ { "action": "activateWindow", "windowId": "2" } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "activateWindow", "windowId": 1.5 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "activateWindow", "windowId": true } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "activateWindow", "windowId": null } ] }""")]
    public void ScenarioJson_InvalidActivateWindowId_ThrowsGraftException(string json)
    {
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// AgentConnection and GraftSession forward activateWindow with omitted and explicit windowId and wrap errors with FailureSteps.ActivateWindow.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by an in-memory named-pipe fake agent recording requests and returning window.notFound for windowId=99
    ///
    /// Steps:
    /// - Call AgentConnection.ActivateWindowAsync() and ActivateWindowAsync(windowId: 2)
    /// - Call GraftSession.ActivateWindowAsync(), ActivateWindowAsync(windowId: 3), and ActivateWindowAsync(windowId: 99)
    ///
    /// Expected:
    /// - Omitted windowId sends empty JSON object params
    /// - Explicit windowId sends {"windowId": N}
    /// - Failure on windowId=99 throws GraftException with code window.notFound and attaches Report with Step == FailureSteps.ActivateWindow
    /// - Previous successful activateWindow calls appear in Report.RecentOperations
    /// </remarks>
    [Fact]
    public async Task AgentConnectionAndSession_ActivateWindow_SendsRpcsAndWrapsErrors()
    {
        var pipeName = "graft-act-win-" + Guid.NewGuid().ToString("N");
        var received = new List<(string Method, JsonElement? Params)>();
        var server = RunFakeAgentAsync(pipeName, received, failWindowId: 99);
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        using var process = StartPlaceholderProcess();
        await using var session = new GraftSession(process, connection);
        try
        {
            await connection.ActivateWindowAsync();
            await connection.ActivateWindowAsync(windowId: 2);
            await session.ActivateWindowAsync();
            await session.ActivateWindowAsync(windowId: 3);

            var ex = await Assert.ThrowsAsync<GraftException>(() => session.ActivateWindowAsync(windowId: 99));
            Assert.Equal(GraftErrorCodes.WindowNotFound, ex.Code);
            Assert.NotNull(ex.Report);
            Assert.Equal(FailureSteps.ActivateWindow, ex.Report.Step);
            Assert.NotNull(ex.Report.RecentOperations);
            Assert.Contains(ex.Report.RecentOperations, op => op.Action == FailureSteps.ActivateWindow && op.Detail is null);
            Assert.Contains(ex.Report.RecentOperations, op => op.Action == FailureSteps.ActivateWindow && op.Detail == "windowId=3");
            if (ex.Report.ScreenshotPath is { } path && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        var activateCalls = received.Where(r => r.Method == ProtocolMethods.ActivateWindow).ToList();
        Assert.Equal(5, activateCalls.Count);
        Assert.False(activateCalls[0].Params!.Value.TryGetProperty("windowId", out _));
        Assert.Equal(2, activateCalls[1].Params!.Value.GetProperty("windowId").GetInt32());
        Assert.False(activateCalls[2].Params!.Value.TryGetProperty("windowId", out _));
        Assert.Equal(3, activateCalls[3].Params!.Value.GetProperty("windowId").GetInt32());
        Assert.Equal(99, activateCalls[4].Params!.Value.GetProperty("windowId").GetInt32());
    }

    /// <summary>
    /// ScenarioRunner executes activateWindow steps with omitted and explicit windowId values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON with launch followed by two activateWindow steps (omitted and windowId=4)
    /// - In-memory named-pipe fake agent wired through ScenarioRunner's internal launcher seam
    ///
    /// Steps:
    /// - Parse the scenario and call ScenarioRunner.RunAsync with a fake launcher returning a session backed by the pipe
    ///
    /// Expected:
    /// - Fake agent receives two activateWindow RPCs: first without windowId, second with windowId=4
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_ExecutesActivateWindowSteps()
    {
        var pipeName = "graft-run-act-" + Guid.NewGuid().ToString("N");
        var received = new List<(string Method, JsonElement? Params)>();
        var server = RunFakeAgentAsync(pipeName, received);

        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.exe" },
                { "action": "activateWindow" },
                { "action": "activateWindow", "windowId": 4 }
              ]
            }
            """;
        var doc = ScenarioJson.Parse(json);

        try
        {
            await ScenarioRunner.RunAsync(
                doc,
                options: null,
                async (_, ct) =>
                {
                    var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5), ct);
                    return new GraftSession(StartPlaceholderProcess(), connection);
                }
            );
        }
        finally
        {
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(2, received.Count);
        Assert.All(received, call => Assert.Equal(ProtocolMethods.ActivateWindow, call.Method));
        Assert.False(received[0].Params!.Value.TryGetProperty("windowId", out _));
        Assert.Equal(4, received[1].Params!.Value.GetProperty("windowId").GetInt32());
    }

    private static Process StartPlaceholderProcess() =>
        Process.Start(
            new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                CreateNoWindow = true,
                UseShellExecute = false,
            }
        ) ?? throw new InvalidOperationException("Failed to start the placeholder process.");

    private static async Task RunFakeAgentAsync(string pipeName, List<(string Method, JsonElement? Params)> received, int? failWindowId = null)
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
                    && failWindowId is int badId
                    && request.Params is { ValueKind: JsonValueKind.Object } p
                    && p.TryGetProperty("windowId", out var idEl)
                    && idEl.TryGetInt32(out var idVal)
                    && idVal == badId
                )
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = false,
                            Error = new ErrorObject { Code = GraftErrorCodes.WindowNotFound, Message = $"Window id {badId} was not found." },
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
}
