using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.RegularExpressions;
using Graft.Core.Diagnostics;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class ElementQueryRegexTimeoutTests
{
    /// <summary>
    /// ExpectNameMatchesAsync aborts catastrophic backtracking with action.timeout and a FailureReport.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns a TextBlock named StatusText whose name triggers exponential backtracking against ^(a+)+$
    /// - Session ExpectTimeout is 30 seconds so only Regex.MatchTimeout can stop the poll promptly
    ///
    /// Steps:
    /// - Call ExpectNameMatchesAsync("^(a+)+$") on StatusText
    /// - Measure elapsed time and inspect the thrown GraftException
    ///
    /// Expected:
    /// - Throws GraftException with Code action.timeout and InnerException RegexMatchTimeoutException
    /// - Completes well before the 30-second ExpectTimeout
    /// - FailureReport records step expectNameMatches, timedOut true, expected pattern, and actual name
    /// </remarks>
    [Fact]
    public async Task ExpectNameMatchesAsync_CatastrophicBacktracking_ThrowsActionTimeout()
    {
        var hostileName = new string('a', 32) + "!";
        const string pattern = "^(a+)+$";
        var pipeName = "graft-regex-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, hostileName);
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
        var session = new GraftSession(process, connection)
        {
            WaitOptions = new WaitOptions { ExpectTimeout = TimeSpan.FromSeconds(30), PollInterval = TimeSpan.FromMilliseconds(50) },
        };
        string? screenshotPath = null;
        try
        {
            var sw = Stopwatch.StartNew();
            var ex = await Assert.ThrowsAsync<GraftException>(() => session.GetByAutomationId("StatusText").ExpectNameMatchesAsync(pattern));
            sw.Stop();
            screenshotPath = ex.Report?.ScreenshotPath;

            Assert.Equal(GraftErrorCodes.ActionTimeout, ex.Code);
            Assert.IsType<RegexMatchTimeoutException>(ex.InnerException);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"Expected regex timeout quickly, took {sw.Elapsed}.");
            Assert.NotNull(ex.Report);
            Assert.Equal(FailureSteps.ExpectNameMatches, ex.Report.Step);
            Assert.True(ex.Report.TimedOut);
            Assert.Equal(pattern, ex.Report.Expected);
            Assert.Equal(hostileName, ex.Report.Actual);
        }
        finally
        {
            if (screenshotPath is not null && File.Exists(screenshotPath))
            {
                File.Delete(screenshotPath);
            }

            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task RunFakeAgentAsync(string pipeName, string statusName)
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
                if (request.Method == ProtocolMethods.GetTree)
                {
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
                                        ControlType = "TextBlock",
                                        Name = statusName,
                                        AutomationId = "StatusText",
                                        Bounds = new ElementBounds(),
                                        Children = [],
                                    },
                                ],
                            },
                        }
                    );
                    continue;
                }

                if (request.Method == ProtocolMethods.Screenshot)
                {
                    var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
                    await WriteOkAsync(
                        server,
                        request.Id,
                        new ScreenshotResult
                        {
                            Format = "png",
                            Width = 1,
                            Height = 1,
                            ByteLength = png.Length,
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
