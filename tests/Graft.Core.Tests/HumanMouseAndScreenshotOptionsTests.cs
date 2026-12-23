using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for human-paced mouse RPCs and valid ScreenshotCaptureOptions handling.
/// </summary>
public sealed class HumanMouseAndScreenshotOptionsTests
{
    /// <summary>
    /// AgentConnection sends expected RPCs and parameters for all five human-mouse methods and string selector overloads.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected AgentConnection backed by an in-memory named-pipe agent recording every request method and params payload
    ///
    /// Steps:
    /// - Invoke MoveHumanAsync, ClickHumanAsync, DoubleClickHumanAsync, DragHumanAsync, and WheelHumanAsync via SelectorQuery and string automationId overloads
    ///
    /// Expected:
    /// - All 10 RPCs arrive with matching method names, targets, timing fields, easing, button, curvature, and offsets
    /// </remarks>
    [Fact]
    public async Task AgentConnection_HumanMouseMethodsAndOverloads_SendExpectedRpcs()
    {
        var pipeName = "graft-hm-" + Guid.NewGuid().ToString("N");
        var received = new List<(string Method, JsonElement? Params)>();
        var server = RunAgentAsync(pipeName, received, png: null);
        await using var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        try
        {
            var opts = new HumanMouseOptions
            {
                Steps = 6,
                Easing = MouseEasings.Linear,
                Curvature = 0.25,
                OffsetX = 4,
                OffsetY = -2,
            };
            var target = new SelectorQuery { AutomationId = "Src" };
            var dest = new SelectorQuery { AutomationId = "Dst" };

            await connection.MoveHumanAsync(target, 120, opts);
            await connection.ClickHumanAsync(target, 80, MouseButtons.Right, pressMs: 30, opts);
            await connection.DoubleClickHumanAsync(target, 90, pressMs: 25, intervalMs: 45, opts);
            await connection.DragHumanAsync(target, dest, 150, moveDurationMs: 40, holdMs: 20, opts);
            await connection.WheelHumanAsync(target, -240, steps: 3, intervalMs: 15, moveDurationMs: 10);

            await connection.MoveHumanAsync("Src", 100);
            await connection.ClickHumanAsync("Src", 70);
            await connection.DoubleClickHumanAsync("Src", 60);
            await connection.DragHumanAsync("Src", "Dst", 110);
            await connection.WheelHumanAsync("Src", 120, steps: 2, intervalMs: 10);
        }
        finally
        {
            await connection.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(
            [
                ProtocolMethods.MoveHuman,
                ProtocolMethods.ClickHuman,
                ProtocolMethods.DoubleClickHuman,
                ProtocolMethods.DragHuman,
                ProtocolMethods.WheelHuman,
                ProtocolMethods.MoveHuman,
                ProtocolMethods.ClickHuman,
                ProtocolMethods.DoubleClickHuman,
                ProtocolMethods.DragHuman,
                ProtocolMethods.WheelHuman,
            ],
            received.Select(entry => entry.Method)
        );

        var moveParams = received[0].Params!.Value;
        Assert.Equal("Src", moveParams.GetProperty("automationId").GetString());
        Assert.Equal(120, moveParams.GetProperty("durationMs").GetInt32());
        Assert.Equal(6, moveParams.GetProperty("steps").GetInt32());
        Assert.Equal(MouseEasings.Linear, moveParams.GetProperty("easing").GetString());
        Assert.Equal(0.25, moveParams.GetProperty("curvature").GetDouble());
        Assert.Equal(4, moveParams.GetProperty("offsetX").GetDouble());
        Assert.Equal(-2, moveParams.GetProperty("offsetY").GetDouble());

        var clickParams = received[1].Params!.Value;
        Assert.Equal(MouseButtons.Right, clickParams.GetProperty("button").GetString());
        Assert.Equal(30, clickParams.GetProperty("pressMs").GetInt32());

        var dblParams = received[2].Params!.Value;
        Assert.Equal(25, dblParams.GetProperty("pressMs").GetInt32());
        Assert.Equal(45, dblParams.GetProperty("intervalMs").GetInt32());

        var dragParams = received[3].Params!.Value;
        Assert.Equal("Dst", dragParams.GetProperty("toAutomationId").GetString());
        Assert.Equal(40, dragParams.GetProperty("moveDurationMs").GetInt32());
        Assert.Equal(20, dragParams.GetProperty("holdMs").GetInt32());

        var wheelParams = received[4].Params!.Value;
        Assert.Equal(-240, wheelParams.GetProperty("delta").GetInt32());
        Assert.Equal(3, wheelParams.GetProperty("steps").GetInt32());
        Assert.Equal(15, wheelParams.GetProperty("intervalMs").GetInt32());
        Assert.Equal(10, wheelParams.GetProperty("moveDurationMs").GetInt32());
    }

    /// <summary>
    /// ValidateHumanMouseOptions and AgentConnection human-mouse methods reject invalid options before IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected AgentConnection recording any received RPCs
    /// - Invalid HumanMouseOptions (steps <= 0, unknown easing, non-finite curvature/offsets) and invalid durations/buttons
    ///
    /// Steps:
    /// - Call ValidateHumanMouseOptions and each human-mouse method with invalid inputs
    ///
    /// Expected:
    /// - Every invalid call throws ArgumentOutOfRangeException and sends zero RPCs
    /// </remarks>
    [Fact]
    public async Task AgentConnection_InvalidHumanMouseOptions_ThrowBeforeIpc()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentConnection.ValidateHumanMouseOptions(new HumanMouseOptions { Steps = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentConnection.ValidateHumanMouseOptions(new HumanMouseOptions { Easing = "bounce" }));
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentConnection.ValidateHumanMouseOptions(new HumanMouseOptions { Curvature = double.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AgentConnection.ValidateHumanMouseOptions(new HumanMouseOptions { OffsetX = double.PositiveInfinity })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AgentConnection.ValidateHumanMouseOptions(new HumanMouseOptions { OffsetY = double.NegativeInfinity })
        );

        var pipeName = "graft-hm-invalid-" + Guid.NewGuid().ToString("N");
        var received = new List<(string Method, JsonElement? Params)>();
        var server = RunAgentAsync(pipeName, received, png: null);
        await using var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        try
        {
            var target = new SelectorQuery { AutomationId = "A" };
            var dest = new SelectorQuery { AutomationId = "B" };
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.MoveHumanAsync(target, -1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.ClickHumanAsync(target, 10, button: "middle"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.ClickHumanAsync(target, 10, pressMs: -1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.DoubleClickHumanAsync(target, 10, intervalMs: -1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.DragHumanAsync(target, dest, 10, moveDurationMs: -1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.DragHumanAsync(target, dest, 10, holdMs: -1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.WheelHumanAsync(target, 120, steps: 0, intervalMs: 10));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.WheelHumanAsync(target, 120, steps: 2, intervalMs: -1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                connection.WheelHumanAsync(target, 120, steps: 2, intervalMs: 10, moveDurationMs: -1)
            );
        }
        finally
        {
            await connection.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Empty(received);
    }

    /// <summary>
    /// AgentConnection.ScreenshotAsync and GraftSession.ScreenshotAsync send valid ScreenshotCaptureOptions and return atomic bounds metadata.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by an agent replying to screenshot with DPI, pixel dimensions, bounds metadata, and a PNG binary frame
    ///
    /// Steps:
    /// - Call AgentConnection.ScreenshotAsync(target, options) and GraftSession.ScreenshotAsync(options)
    ///
    /// Expected:
    /// - Both requests send paddingPx, normalized background, and target selector entries
    /// - Returned Screenshot preserves PixelWidth, PixelHeight, DpiX, DpiY, and Bounds
    /// </remarks>
    [Fact]
    public async Task ScreenshotAsync_ValidCaptureOptions_SendsOptionsAndPreservesMetadata()
    {
        var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3, 4 };
        var pipeName = "graft-shot-opts-" + Guid.NewGuid().ToString("N");
        var received = new List<(string Method, JsonElement? Params)>();
        var server = RunAgentAsync(pipeName, received, png);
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
            var options = new ScreenshotCaptureOptions
            {
                PaddingPx = 8,
                Background = ScreenshotBackground.White,
                Targets =
                [
                    new ScreenshotTarget
                    {
                        Id = "save",
                        Selector = new SelectorQuery { AutomationId = "SaveBtn" },
                    },
                ],
            };

            var (meta, bytes) = await connection.ScreenshotAsync(new SelectorQuery { AutomationId = "Panel" }, options);
            Assert.Equal(png, bytes);
            Assert.Equal(144, meta.DpiX);
            Assert.Single(meta.Bounds!);

            var shot = await session.ScreenshotAsync(options);
            Assert.Equal(200, shot.PixelWidth);
            Assert.Equal(100, shot.PixelHeight);
            Assert.Equal(144, shot.DpiX);
            Assert.Equal(144, shot.DpiY);
            Assert.Equal("save", Assert.Single(shot.Bounds).Id);
            Assert.Equal(png, shot.PngBytes);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(2, received.Count);
        foreach (var (method, paramElement) in received)
        {
            Assert.Equal(ProtocolMethods.Screenshot, method);
            var p = paramElement!.Value;
            Assert.Equal(8, p.GetProperty("paddingPx").GetInt32());
            Assert.Equal("white", p.GetProperty("background").GetString());
            var targets = p.GetProperty("targets");
            Assert.Equal(1, targets.GetArrayLength());
            Assert.Equal("save", targets[0].GetProperty("id").GetString());
            Assert.Equal("SaveBtn", targets[0].GetProperty("automationId").GetString());
        }
    }

    private static async Task RunAgentAsync(string pipeName, List<(string Method, JsonElement? Params)> received, byte[]? png)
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
                if (request.Method == ProtocolMethods.Screenshot && png is not null)
                {
                    var result = new ScreenshotResult
                    {
                        Format = "png",
                        Width = 100,
                        Height = 50,
                        PixelWidth = 200,
                        PixelHeight = 100,
                        DpiX = 144,
                        DpiY = 144,
                        ByteLength = png.Length,
                        Bounds =
                        [
                            new ScreenshotElementBounds
                            {
                                Id = "save",
                                AutomationId = "SaveBtn",
                                X = 10,
                                Y = 12,
                                Width = 40,
                                Height = 20,
                            },
                        ],
                    };
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
                        }
                    );
                    await FrameIO.WriteAsync(server, png);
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
