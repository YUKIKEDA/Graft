using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Scenario;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for window resize, move, and state scenario parsing and RPC wiring.
/// </summary>
public sealed class WindowGeometryTests
{
    /// <summary>
    /// ScenarioJson parses resizeWindow, moveWindow, and setWindowState steps with optional windowId.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid v=1 scenario JSON containing resizeWindow, moveWindow, and setWindowState steps
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - Compiled operations preserve dimensions, coordinates, state, and optional windowId
    /// </remarks>
    [Fact]
    public void ScenarioJson_ParsesWindowGeometryOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "resizeWindow", "width": 800, "height": 600 },
                { "action": "moveWindow", "windowId": 2, "left": -10, "top": 25.5 },
                { "action": "setWindowState", "windowId": 2, "state": "maximized" }
              ]
            }
            """;

        var doc = ScenarioJson.Parse(json);

        Assert.Collection(
            doc.Operations,
            op =>
            {
                var resize = Assert.IsType<ResizeWindowOperation>(op);
                Assert.Equal(800, resize.Width);
                Assert.Equal(600, resize.Height);
                Assert.Null(resize.WindowId);
            },
            op =>
            {
                var move = Assert.IsType<MoveWindowOperation>(op);
                Assert.Equal(2, move.WindowId);
                Assert.Equal(-10, move.Left);
                Assert.Equal(25.5, move.Top);
            },
            op =>
            {
                var state = Assert.IsType<SetWindowStateOperation>(op);
                Assert.Equal(2, state.WindowId);
                Assert.Equal("maximized", state.State);
            }
        );
    }

    /// <summary>
    /// ScenarioJson rejects non-positive resize dimensions and invalid window state strings.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid scenario JSON payloads for resizeWindow and setWindowState
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{ "v": 1, "steps": [ { "action": "resizeWindow", "width": 0, "height": 600 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "resizeWindow", "width": 800, "height": -5 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "setWindowState", "state": "fullscreen" } ] }""")]
    public void ScenarioJson_InvalidWindowGeometry_ThrowsGraftException(string json)
    {
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// GraftSession forwards resizeWindow, moveWindow, and setWindowState RPCs and validates arguments before IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by an in-memory named-pipe fake agent recording received methods and params
    ///
    /// Steps:
    /// - Call ResizeWindowAsync, MoveWindowAsync, and SetWindowStateAsync with valid arguments
    /// - Call ResizeWindowAsync and SetWindowStateAsync with invalid arguments
    ///
    /// Expected:
    /// - Valid calls send resizeWindow, moveWindow, and setWindowState with expected fields
    /// - Invalid calls throw ArgumentOutOfRangeException or ArgumentException without extra RPCs
    /// </remarks>
    [Fact]
    public async Task GraftSession_WindowGeometry_SendsExpectedRpcsAndValidatesBeforeIpc()
    {
        var pipeName = "graft-win-geom-" + Guid.NewGuid().ToString("N");
        var received = new List<(string Method, JsonElement? Params)>();
        var server = RunRecordingAgentAsync(pipeName, received);
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        using var process = Process.Start(
            new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                CreateNoWindow = true,
                UseShellExecute = false,
            }
        )!;
        await using var session = new GraftSession(process, connection);
        try
        {
            await session.ResizeWindowAsync(1024, 768);
            await session.MoveWindowAsync(40, 20, windowId: 3);
            await session.SetWindowStateAsync(WindowStates.Minimized, windowId: 3);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.ResizeWindowAsync(0, 500));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.ResizeWindowAsync(500, double.NaN));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.MoveWindowAsync(double.PositiveInfinity, 0));
            await Assert.ThrowsAsync<ArgumentException>(() => session.SetWindowStateAsync("fullscreen"));
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(3, received.Count);
        Assert.Equal(ProtocolMethods.ResizeWindow, received[0].Method);
        Assert.Equal(1024, received[0].Params!.Value.GetProperty("width").GetDouble());
        Assert.Equal(768, received[0].Params!.Value.GetProperty("height").GetDouble());

        Assert.Equal(ProtocolMethods.MoveWindow, received[1].Method);
        Assert.Equal(3, received[1].Params!.Value.GetProperty("windowId").GetInt32());
        Assert.Equal(40, received[1].Params!.Value.GetProperty("left").GetDouble());
        Assert.Equal(20, received[1].Params!.Value.GetProperty("top").GetDouble());

        Assert.Equal(ProtocolMethods.SetWindowState, received[2].Method);
        Assert.Equal(3, received[2].Params!.Value.GetProperty("windowId").GetInt32());
        Assert.Equal("minimized", received[2].Params!.Value.GetProperty("state").GetString());
    }

    private static async Task RunRecordingAgentAsync(string pipeName, List<(string Method, JsonElement? Params)> received)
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
