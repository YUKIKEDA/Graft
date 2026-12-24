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

    /// <summary>
    /// Direct AgentConnection methods reject non-finite offsets and negative indexes or cell coordinates before IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent that throws if any post-handshake RPC arrives
    ///
    /// Steps:
    /// - Call ClickAtAsync, ScrollIntoViewAsync, SelectAsync, SelectManyAsync, GetCellTextAsync, SetCellValueAsync, and SelectCellAsync on AgentConnection with invalid arguments
    ///
    /// Expected:
    /// - Every call throws ArgumentOutOfRangeException without triggering IPC
    /// </remarks>
    [Fact]
    public async Task AgentConnection_InvalidOffsetsAndIndexes_ThrowArgumentOutOfRangeBeforeIpc()
    {
        var pipeName = "graft-conn-invalid-" + Guid.NewGuid().ToString("N");
        var server = RunEmptyTreeAgentAsync(pipeName, failOnRpc: true);
        await using var session = await CreateSessionAsync(pipeName, TimeSpan.FromSeconds(2));
        try
        {
            var conn = session.Connection;
            var target = new SelectorQuery { AutomationId = "Grid" };
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.ClickAtAsync(target, double.NaN, 0));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.ClickAtAsync(target, 0, double.PositiveInfinity));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.ScrollIntoViewAsync(target, -1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.SelectAsync(target, -1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.SelectManyAsync(target, [0, -2]));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.GetCellTextAsync(target, -1, 0));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.GetCellTextAsync(target, 0, -1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.SetCellValueAsync(target, -1, 0, "v"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.SetCellValueAsync(target, 0, -1, "v"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.SelectCellAsync(target, -1, 0));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.SelectCellAsync(target, 0, -1));
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ScreenshotCaptureOptions validation rejects invalid padding, background, and target entries before polling or IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent that throws if any post-handshake RPC arrives
    /// - Invalid ScreenshotCaptureOptions covering negative padding, bad background, null target, null selector, empty selector, and negative Nth
    ///
    /// Steps:
    /// - Call AgentConnection.ScreenshotAsync, GraftSession.ScreenshotAsync, and ElementQuery.ScreenshotAsync with each invalid options instance
    ///
    /// Expected:
    /// - Negative PaddingPx and Nth throw ArgumentOutOfRangeException; other invalid fields throw ArgumentException
    /// - No RPC is sent
    /// </remarks>
    [Fact]
    public async Task ScreenshotAsync_InvalidCaptureOptions_ThrowsBeforePollingOrIpc()
    {
        var pipeName = "graft-shot-invalid-" + Guid.NewGuid().ToString("N");
        var server = RunEmptyTreeAgentAsync(pipeName, failOnRpc: true);
        await using var session = await CreateSessionAsync(pipeName, TimeSpan.FromSeconds(2));
        try
        {
            var conn = session.Connection;
            var query = session.GetByAutomationId("Missing");

            var badPadding = new ScreenshotCaptureOptions { PaddingPx = -1 };
            var badNth = new ScreenshotCaptureOptions
            {
                Targets =
                [
                    new ScreenshotTarget
                    {
                        Selector = new SelectorQuery { AutomationId = "A", Nth = -1 },
                    },
                ],
            };
            var badBackground = new ScreenshotCaptureOptions { Background = "magenta" };
            var nullTarget = new ScreenshotCaptureOptions { Targets = [null!] };
            var nullSelector = new ScreenshotCaptureOptions { Targets = [new ScreenshotTarget { Selector = null! }] };
            var emptySelector = new ScreenshotCaptureOptions { Targets = [new ScreenshotTarget { Selector = new SelectorQuery() }] };

            foreach (var options in new[] { badPadding, badNth })
            {
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.ScreenshotAsync(null, options));
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.ScreenshotAsync(options));
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ScreenshotAsync(options));
            }

            foreach (var badDpi in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 23.9, 960.1, 0.0, -96.0 })
            {
                var badDpiOptions = new ScreenshotCaptureOptions { Dpi = badDpi };
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.ScreenshotAsync(null, badDpiOptions));
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.ScreenshotAsync(badDpiOptions));
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ScreenshotAsync(badDpiOptions));
            }

            foreach (var options in new[] { badBackground, nullTarget, nullSelector, emptySelector })
            {
                await Assert.ThrowsAsync<ArgumentException>(() => conn.ScreenshotAsync(null, options));
                await Assert.ThrowsAsync<ArgumentException>(() => session.ScreenshotAsync(options));
                await Assert.ThrowsAsync<ArgumentException>(() => query.ScreenshotAsync(options));
            }
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// GraftSession.ResizeWindowAsync and MoveWindowAsync format fractional DIP values with InvariantCulture under de-DE.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - CurrentThread.CurrentCulture and CurrentUICulture set to de-DE
    /// - Fake agent accepts resizeWindow and moveWindow and returns an empty tree so WaitForAsync produces a FailureReport
    ///
    /// Steps:
    /// - Call ResizeWindowAsync(800.5, 600.25) and MoveWindowAsync(10.5, 25.5)
    /// - Trigger WaitForAsync failure to inspect RecentOperations
    ///
    /// Expected:
    /// - RecentOperations record "width=800.5, height=600.25" and "left=10.5, top=25.5"
    /// </remarks>
    [Fact]
    public async Task WindowGeometryDetails_UnderGermanCulture_UseInvariantDecimalSeparator()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        var german = CultureInfo.GetCultureInfo("de-DE");
        CultureInfo.CurrentCulture = german;
        CultureInfo.CurrentUICulture = german;

        var pipeName = "graft-win-culture-" + Guid.NewGuid().ToString("N");
        var server = RunEmptyTreeAgentAsync(pipeName, allowWindowGeometry: true);
        await using var session = await CreateSessionAsync(pipeName, TimeSpan.FromMilliseconds(100));
        try
        {
            await session.ResizeWindowAsync(800.5, 600.25);
            await session.MoveWindowAsync(10.5, 25.5);

            var waitEx = await Assert.ThrowsAsync<GraftException>(() => session.GetByAutomationId("Missing").WaitForAsync());
            Assert.NotNull(waitEx.Report);
            Assert.NotNull(waitEx.Report.RecentOperations);
            Assert.Contains(
                waitEx.Report.RecentOperations,
                op => op.Action == FailureSteps.ResizeWindow && op.Detail == "width=800.5, height=600.25"
            );
            Assert.Contains(waitEx.Report.RecentOperations, op => op.Action == FailureSteps.MoveWindow && op.Detail == "left=10.5, top=25.5");
            if (waitEx.Report.ScreenshotPath is { } path && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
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

    private static async Task RunEmptyTreeAgentAsync(string pipeName, bool failOnRpc = false, bool allowWindowGeometry = false)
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

                if (allowWindowGeometry && request.Method is ProtocolMethods.ResizeWindow or ProtocolMethods.MoveWindow)
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                        }
                    );
                    continue;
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
