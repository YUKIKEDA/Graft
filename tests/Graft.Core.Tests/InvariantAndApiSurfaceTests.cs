using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Core.Scenario;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class InvariantAndApiSurfaceTests
{
    /// <summary>
    /// Shared static JsonSerializerOptions in Graft.Core are frozen via MakeReadOnly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - FailureReportJson.Options and ScenarioJson.Options static instances
    ///
    /// Steps:
    /// - Verify IsReadOnly and attempt to mutate WriteIndented on each instance
    ///
    /// Expected:
    /// - Both options report IsReadOnly true and throw InvalidOperationException on mutation
    /// </remarks>
    [Fact]
    public void SharedJsonSerializerOptions_AreReadOnly_ThrowOnMutation()
    {
        Assert.True(FailureReportJson.Options.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => FailureReportJson.Options.WriteIndented = true);

        Assert.True(ScenarioJson.Options.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => ScenarioJson.Options.WriteIndented = true);
    }

    /// <summary>
    /// Screenshot defensively copies input and returned PNG byte arrays.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Byte array containing PNG header bytes
    ///
    /// Steps:
    /// - Construct Screenshot, mutate original array, read PngBytes and mutate returned array, then read PngBytes again
    ///
    /// Expected:
    /// - Subsequent PngBytes reads still equal the original bytes
    /// </remarks>
    [Fact]
    public void Screenshot_PngBytes_IsDefensivelyCopied()
    {
        var original = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 };
        var expected = original.ToArray();
        var shot = new Screenshot("png", 2, 2, original);

        original[4] = 99;
        var firstRead = shot.PngBytes;
        firstRead[5] = 88;

        Assert.Equal(expected, shot.PngBytes);
    }

    /// <summary>
    /// Timeout messages format fractional seconds using InvariantCulture even under de-DE culture.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - CurrentThread.CurrentCulture and CurrentUICulture set to de-DE (comma decimal separator)
    /// - Fake agent returns an empty tree so WaitForAsync times out after 0.15s
    /// - AgentConnection.ConnectAsync targets an unused pipe name with 0.15s timeout
    ///
    /// Steps:
    /// - Await WaitForAsync and ConnectAsync and inspect the thrown GraftException messages
    ///
    /// Expected:
    /// - Both messages use "0.15s" (dot separator) and not "0,15s"
    /// </remarks>
    [Fact]
    public async Task TimeoutMessages_UnderGermanCulture_UseInvariantDecimalSeparator()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        var german = CultureInfo.GetCultureInfo("de-DE");
        CultureInfo.CurrentCulture = german;
        CultureInfo.CurrentUICulture = german;

        try
        {
            var connectEx = await Assert.ThrowsAsync<GraftException>(() =>
                Application.ConnectAsync("graft-missing-" + Guid.NewGuid().ToString("N"), "secret", TimeSpan.FromMilliseconds(150))
            );
            Assert.Equal(GraftErrorCodes.ActionTimeout, connectEx.Code);
            Assert.Contains("0.15s", connectEx.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("0,15s", connectEx.Message, StringComparison.Ordinal);

            var pipeName = "graft-culture-" + Guid.NewGuid().ToString("N");
            var server = RunEmptyTreeAgentAsync(pipeName);
            await using var session = await CreateSessionAsync(pipeName, TimeSpan.FromMilliseconds(150));
            try
            {
                var waitEx = await Assert.ThrowsAsync<GraftException>(() => session.GetByAutomationId("Missing").WaitForAsync());
                Assert.Equal(GraftErrorCodes.ActionTimeout, waitEx.Code);
                Assert.Contains("0.15s", waitEx.Message, StringComparison.Ordinal);
                Assert.DoesNotContain("0,15s", waitEx.Message, StringComparison.Ordinal);
                if (waitEx.Report?.ScreenshotPath is { } path && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            finally
            {
                await session.DisposeAsync();
                await server.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    /// <summary>
    /// ClickAtAsync rejects non-finite offsets immediately with ArgumentOutOfRangeException before IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent that fails if any post-handshake RPC arrives
    /// - InlineData covering NaN, PositiveInfinity, and NegativeInfinity for offsetX and offsetY
    ///
    /// Steps:
    /// - Call ClickAtAsync(offsetX, offsetY)
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException before sending any RPC
    /// </remarks>
    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.NaN)]
    [InlineData(double.PositiveInfinity, 0)]
    [InlineData(0, double.NegativeInfinity)]
    public async Task ClickAtAsync_NonFiniteOffsets_ThrowsArgumentOutOfRangeBeforeIpc(double offsetX, double offsetY)
    {
        var pipeName = "graft-invalid-offset-" + Guid.NewGuid().ToString("N");
        var server = RunEmptyTreeAgentAsync(pipeName, failOnRpc: true);
        await using var session = await CreateSessionAsync(pipeName, TimeSpan.FromSeconds(2));
        try
        {
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.GetByAutomationId("Target").ClickAtAsync(offsetX, offsetY));
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// Public ElementQuery index/row/column entry points reject negative values before IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent that throws if any post-handshake RPC arrives
    ///
    /// Steps:
    /// - Call ScrollIntoViewAsync, SelectAsync, GetCellTextAsync, SetCellValueAsync, SelectCellAsync, and ExpectCellTextAsync with negative arguments
    ///
    /// Expected:
    /// - Every call throws ArgumentOutOfRangeException without triggering IPC
    /// </remarks>
    [Fact]
    public async Task ElementQuery_NegativeIndexes_ThrowArgumentOutOfRangeBeforeIpc()
    {
        var pipeName = "graft-invalid-index-" + Guid.NewGuid().ToString("N");
        var server = RunEmptyTreeAgentAsync(pipeName, failOnRpc: true);
        await using var session = await CreateSessionAsync(pipeName, TimeSpan.FromSeconds(2));
        try
        {
            var query = session.GetByAutomationId("Grid");
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ScrollIntoViewAsync(-1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.SelectAsync(-1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.GetCellTextAsync(-1, 0));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.GetCellTextAsync(0, -1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.GetCellTextAsync(-1, "Col"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.SetCellValueAsync(-1, 0, "v"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.SetCellValueAsync(0, -1, "v"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.SetCellValueAsync(-1, "Col", "v"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.SelectCellAsync(-1, 0));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.SelectCellAsync(0, -1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.SelectCellAsync(-1, "Col"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ExpectCellTextAsync(-1, 0, "v"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ExpectCellTextAsync(0, -1, "v"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ExpectCellTextAsync(-1, "Col", "v"));
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task<GraftSession> CreateSessionAsync(string pipeName, TimeSpan timeout)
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
        return new GraftSession(process, connection)
        {
            WaitOptions = new WaitOptions
            {
                ExpectTimeout = timeout,
                ActionTimeout = timeout,
                PollInterval = TimeSpan.FromMilliseconds(25),
            },
        };
    }

    private static async Task RunEmptyTreeAgentAsync(string pipeName, bool failOnRpc = false)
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
                if (failOnRpc)
                {
                    throw new InvalidOperationException($"Unexpected RPC '{request.Method}' before argument validation.");
                }

                if (request.Method == ProtocolMethods.GetTree)
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(
                                new GetTreeResult
                                {
                                    Root = new TreeNode
                                    {
                                        ControlType = "Window",
                                        Name = "Sample",
                                        AutomationId = "Main",
                                        Bounds = new ElementBounds(),
                                        Children = [],
                                    },
                                },
                                JsonMessageCodec.Options
                            ),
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
}
