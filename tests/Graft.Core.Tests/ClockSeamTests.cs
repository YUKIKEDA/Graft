using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Scenario;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for deterministic clock seam scenario parsing and Core RPC wiring.
/// </summary>
public sealed class ClockSeamTests
{
    /// <summary>
    /// ScenarioJson parses setFixedTime and advanceTime and rejects invalid timestamps or negative deltas.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid v=1 scenario JSON with setFixedTime and advanceTime
    /// - Invalid payloads with unparseable utcTime and negative deltaMs
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse on each payload
    ///
    /// Expected:
    /// - Valid payload produces SetFixedTimeOperation (UTC) and AdvanceTimeOperation
    /// - Invalid payloads throw GraftException (action.failed)
    /// </remarks>
    [Fact]
    public void ScenarioJson_ParsesClockActions_AndRejectsInvalid()
    {
        const string validJson = """
            {
              "v": 1,
              "steps": [
                { "action": "setFixedTime", "utcTime": "2026-06-01T12:00:00Z" },
                { "action": "advanceTime", "deltaMs": 1500 }
              ]
            }
            """;

        var doc = ScenarioJson.Parse(validJson);
        Assert.Collection(
            doc.Operations,
            op =>
            {
                var set = Assert.IsType<SetFixedTimeOperation>(op);
                Assert.Equal(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero), set.UtcTime);
            },
            op =>
            {
                var advance = Assert.IsType<AdvanceTimeOperation>(op);
                Assert.Equal(1500, advance.DeltaMs);
            }
        );

        var badTime = Assert.Throws<GraftException>(() =>
            ScenarioJson.Parse("""{ "v": 1, "steps": [ { "action": "setFixedTime", "utcTime": "nope" } ] }""")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, badTime.Code);

        var negative = Assert.Throws<GraftException>(() =>
            ScenarioJson.Parse("""{ "v": 1, "steps": [ { "action": "advanceTime", "deltaMs": -5 } ] }""")
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, negative.Code);
    }

    /// <summary>
    /// GraftSession forwards setFixedTime, advanceTime, and resetClock RPCs and rejects negative deltas before IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by an in-memory recording pipe server
    ///
    /// Steps:
    /// - Call SetFixedTimeAsync, AdvanceTimeAsync, and ResetClockAsync with valid values
    /// - Call AdvanceTimeAsync with a negative TimeSpan
    ///
    /// Expected:
    /// - Valid calls transmit setFixedTime, advanceTime, and resetClock
    /// - Negative delta throws ArgumentOutOfRangeException without issuing an RPC
    /// </remarks>
    [Fact]
    public async Task GraftSession_ClockMethods_SendExpectedRpcs_AndRejectNegativeDelta()
    {
        var pipeName = "graft-clock-core-" + Guid.NewGuid().ToString("N");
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
            await session.SetFixedTimeAsync(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
            await session.AdvanceTimeAsync(TimeSpan.FromMilliseconds(250));
            await session.ResetClockAsync();
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.AdvanceTimeAsync(TimeSpan.FromMilliseconds(-1)));
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(3, received.Count);
        Assert.Equal(ProtocolMethods.SetFixedTime, received[0].Method);
        Assert.Contains("2026-06-01T12:00:00", received[0].Params!.Value.GetProperty("utcTime").GetString(), StringComparison.Ordinal);
        Assert.Equal(ProtocolMethods.AdvanceTime, received[1].Method);
        Assert.Equal(250, received[1].Params!.Value.GetProperty("deltaMs").GetDouble());
        Assert.Equal(ProtocolMethods.ResetClock, received[2].Method);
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
