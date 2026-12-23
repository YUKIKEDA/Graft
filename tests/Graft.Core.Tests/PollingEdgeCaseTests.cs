using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class PollingEdgeCaseTests
{
    /// <summary>
    /// WaitForWindowAsync keeps polling when switchWindow returns window.notFound once due to a window-close race.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent lists a matching window twice (windowId 1 then windowId 2)
    /// - First switchWindow returns window.notFound; second succeeds
    ///
    /// Steps:
    /// - Call WaitForWindowAsync(title: "Dialog", switchTo: true)
    ///
    /// Expected:
    /// - Retries after window.notFound and returns the second window descriptor
    /// </remarks>
    [Fact]
    public async Task WaitForWindowAsync_WhenSwitchReturnsWindowNotFoundOnce_ContinuesPollingAndSucceeds()
    {
        var listCalls = 0;
        var switchCalls = 0;
        var (session, server) = await CreateSessionAsync(request =>
        {
            if (request.Method == ProtocolMethods.ListWindows)
            {
                listCalls++;
                var id = listCalls == 1 ? 1 : 2;
                return OkResponse(
                    request.Id,
                    new ListWindowsResult
                    {
                        Windows =
                        [
                            new WindowInfo
                            {
                                WindowId = id,
                                Title = "Dialog",
                                AutomationId = "Dlg",
                            },
                        ],
                    }
                );
            }

            if (request.Method == ProtocolMethods.SwitchWindow)
            {
                switchCalls++;
                if (switchCalls == 1)
                {
                    return ErrorResponse(request.Id, GraftErrorCodes.WindowNotFound, "Window closed.");
                }

                return OkResponse(request.Id);
            }

            return ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}");
        });

        try
        {
            var matched = await session.WaitForWindowAsync(title: "Dialog", switchTo: true);
            Assert.Equal(2, matched.WindowId);
            Assert.Equal(2, switchCalls);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// InvokeOpeningWindowAsync keeps polling when switchWindow returns window.notFound once for a transient window.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent has Main with button OpenBtn
    /// - First listWindows returns Main; subsequent calls return Main plus a newborn window (id 10 then id 11)
    /// - First switchWindow returns window.notFound; second succeeds
    ///
    /// Steps:
    /// - Call GetByAutomationId("OpenBtn").InvokeOpeningWindowAsync(waitForNewWindow: true)
    ///
    /// Expected:
    /// - Retries after window.notFound and returns window 11
    /// </remarks>
    [Fact]
    public async Task InvokeOpeningWindowAsync_WhenSwitchReturnsWindowNotFoundOnce_ContinuesPollingAndSucceeds()
    {
        var listCalls = 0;
        var switchCalls = 0;
        var tree = Node("Window", "Main", "Main", [Node("Button", "Open", "OpenBtn", [])]);

        var (session, server) = await CreateSessionAsync(request =>
        {
            if (request.Method == ProtocolMethods.GetTree)
            {
                return OkResponse(request.Id, new GetTreeResult { Root = tree });
            }

            if (request.Method == ProtocolMethods.InvokeOpeningWindow)
            {
                return OkResponse(request.Id);
            }

            if (request.Method == ProtocolMethods.ListWindows)
            {
                listCalls++;
                if (listCalls == 1)
                {
                    return OkResponse(
                        request.Id,
                        new ListWindowsResult
                        {
                            Windows =
                            [
                                new WindowInfo
                                {
                                    WindowId = 1,
                                    Title = "Main",
                                    AutomationId = "Main",
                                },
                            ],
                        }
                    );
                }

                var newbornId = listCalls == 2 ? 10 : 11;
                return OkResponse(
                    request.Id,
                    new ListWindowsResult
                    {
                        Windows =
                        [
                            new WindowInfo
                            {
                                WindowId = 1,
                                Title = "Main",
                                AutomationId = "Main",
                            },
                            new WindowInfo
                            {
                                WindowId = newbornId,
                                Title = "Child",
                                AutomationId = "Child",
                            },
                        ],
                    }
                );
            }

            if (request.Method == ProtocolMethods.SwitchWindow)
            {
                switchCalls++;
                if (switchCalls == 1)
                {
                    return ErrorResponse(request.Id, GraftErrorCodes.WindowNotFound, "Window closed.");
                }

                return OkResponse(request.Id);
            }

            return ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}");
        });

        try
        {
            var opened = await session.GetByAutomationId("OpenBtn").InvokeOpeningWindowAsync(waitForNewWindow: true);
            Assert.NotNull(opened);
            Assert.Equal(11, opened.WindowId);
            Assert.Equal(2, switchCalls);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ExpectGoneAsync keeps polling on ElementAmbiguous and attaches a FailureReport if ambiguity persists until timeout.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent always returns a tree with two visible Buttons matching AutomationId "Dup"
    /// - ExpectTimeout is 150ms
    ///
    /// Steps:
    /// - Call GetByAutomationId("Dup").ExpectGoneAsync()
    ///
    /// Expected:
    /// - Throws GraftException with code action.timeout, non-null Report, step expectGone, and actual mentioning ambiguous
    /// </remarks>
    [Fact]
    public async Task ExpectGoneAsync_WhenAmbiguousUntilTimeout_ThrowsActionTimeoutWithFailureReport()
    {
        var tree = Node("Window", "Main", "Main", [Node("Button", "A", "Dup", []), Node("Button", "B", "Dup", [])]);

        var (session, server) = await CreateSessionAsync(request =>
        {
            if (request.Method == ProtocolMethods.GetTree)
            {
                return OkResponse(request.Id, new GetTreeResult { Root = tree });
            }

            return ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}");
        });

        try
        {
            var ex = await Assert.ThrowsAsync<GraftException>(() => session.GetByAutomationId("Dup").ExpectGoneAsync());
            Assert.Equal(GraftErrorCodes.ActionTimeout, ex.Code);
            Assert.NotNull(ex.Report);
            Assert.Equal(FailureSteps.ExpectGone, ex.Report.Step);
            Assert.True(ex.Report.TimedOut);
            Assert.NotNull(ex.Report.Actual);
            Assert.Contains("Multiple elements", ex.Report.Actual, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ExpectCellTextAsync refreshes the DataGrid host target when getCellText returns element.notFound.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - First getTree returns DataGrid "GridV1"; second getTree returns DataGrid "GridV2"
    /// - getCellText for "GridV1" returns element.notFound; getCellText for "GridV2" returns "Ready"
    ///
    /// Steps:
    /// - Call GetByAutomationId("Host").Child(ByControlType("DataGrid")).ExpectCellTextAsync(0, 0, "Ready")
    ///
    /// Expected:
    /// - Refreshes host after element.notFound and completes cleanly once GridV2 reports "Ready"
    /// </remarks>
    [Fact]
    public async Task ExpectCellTextAsync_WhenHostBecomesStale_RefreshesTargetAndSucceeds()
    {
        var treeCalls = 0;
        var cellCalls = new List<string?>();

        var (session, server) = await CreateSessionAsync(request =>
        {
            if (request.Method == ProtocolMethods.GetTree)
            {
                treeCalls++;
                var gridId = treeCalls == 1 ? "GridV1" : "GridV2";
                var tree = Node("Window", "Main", "Main", [Node("Panel", "Host", "Host", [Node("DataGrid", "Items", gridId, [])])]);
                return OkResponse(request.Id, new GetTreeResult { Root = tree });
            }

            if (request.Method == ProtocolMethods.GetCellText)
            {
                var id = request.Params?.GetProperty("automationId").GetString();
                cellCalls.Add(id);
                if (id == "GridV1")
                {
                    return ErrorResponse(request.Id, GraftErrorCodes.ElementNotFound, "Grid re-rendered.");
                }

                return OkResponse(request.Id, new CellTextResult { Text = "Ready" });
            }

            return ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}");
        });

        try
        {
            await session.GetByAutomationId("Host").Child(Selector.ByControlType("DataGrid")).ExpectCellTextAsync(0, 0, "Ready");
            Assert.Equal(2, treeCalls);
            Assert.Equal(["GridV1", "GridV2"], cellCalls);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// Failure reports emitted from chained ElementQuery calls include relativeSteps.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns a tree with Panel containing no matching child "Missing"
    ///
    /// Steps:
    /// - Call GetByAutomationId("Panel").ChildByName("Missing").InvokeAsync()
    ///
    /// Expected:
    /// - Throws GraftException whose Report.Selector has AutomationId "Panel" and a child step with Name "Missing"
    /// </remarks>
    [Fact]
    public async Task InvokeAsync_WithMissingRelativeChild_IncludesRelativeStepsInFailureReport()
    {
        var tree = Node("Window", "Main", "Main", [Node("Panel", string.Empty, "Panel", [])]);
        var (session, server) = await CreateSessionAsync(request =>
        {
            if (request.Method == ProtocolMethods.GetTree)
            {
                return OkResponse(request.Id, new GetTreeResult { Root = tree });
            }

            return ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}");
        });

        try
        {
            var ex = await Assert.ThrowsAsync<GraftException>(() => session.GetByAutomationId("Panel").ChildByName("Missing").InvokeAsync());
            Assert.NotNull(ex.Report);
            Assert.Equal("Panel", ex.Report.Selector.AutomationId);
            Assert.NotNull(ex.Report.Selector.RelativeSteps);
            var step = Assert.Single(ex.Report.Selector.RelativeSteps);
            Assert.Equal("child", step.Kind);
            Assert.Equal("Missing", step.Selector?.Name);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// WaitForWindowAsync, WaitForWindowClosedAsync, and ElementQuery.WaitForAsync execute at least one poll with a minimal positive timeout.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent lists a matching window "Now" for WaitForWindowAsync, no matching window for WaitForWindowClosedAsync, and a matching Button "NowBtn" for getTree
    /// - WaitOptions.ExpectTimeout is TimeSpan.FromTicks(1), which bypasses WaitOptions.PositiveOrDefault fallback to 10s
    ///
    /// Steps:
    /// - Call WaitForWindowAsync(title: "Now", switchTo: false)
    /// - Call WaitForWindowClosedAsync(title: "Gone")
    /// - Call GetByAutomationId("NowBtn").WaitForAsync()
    ///
    /// Expected:
    /// - All three succeed on the initial poll instead of exiting before polling
    /// </remarks>
    [Fact]
    public async Task WindowWaits_WithMinimalPositiveTimeout_PerformAtLeastOnePoll()
    {
        var (session, server) = await CreateSessionAsync(request =>
        {
            if (request.Method == ProtocolMethods.ListWindows)
            {
                return OkResponse(
                    request.Id,
                    new ListWindowsResult
                    {
                        Windows =
                        [
                            new WindowInfo
                            {
                                WindowId = 7,
                                Title = "Now",
                                AutomationId = "Now",
                            },
                        ],
                    }
                );
            }

            if (request.Method == ProtocolMethods.GetTree)
            {
                return OkResponse(
                    request.Id,
                    new GetTreeResult
                    {
                        Root = new TreeNode
                        {
                            ControlType = "Window",
                            Name = "Now",
                            AutomationId = "Now",
                            Bounds = new ElementBounds(),
                            Children =
                            [
                                new TreeNode
                                {
                                    ControlType = "Button",
                                    Name = "NowBtn",
                                    AutomationId = "NowBtn",
                                    Bounds = new ElementBounds(),
                                    Children = [],
                                },
                            ],
                        },
                    }
                );
            }

            return ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}");
        });

        session.WaitOptions = new WaitOptions { ExpectTimeout = TimeSpan.FromTicks(1), PollInterval = TimeSpan.FromMilliseconds(20) };
        try
        {
            var found = await session.WaitForWindowAsync(title: "Now", switchTo: false);
            Assert.Equal(7, found.WindowId);
            await session.WaitForWindowClosedAsync(title: "Gone");
            var button = await session.GetByAutomationId("NowBtn").WaitForAsync();
            Assert.Equal("NowBtn", button.AutomationId);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// GraftSession.DisposeAsync still disposes the connection when timeline finalization throws.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Session configured with TimelineRetention.Always whose OutputDirectory is an existing file (causing finalization to throw)
    /// - One frame captured so FinalizeArtifactsAsync attempts to write into OutputDirectory
    ///
    /// Steps:
    /// - Call session.DisposeAsync()
    ///
    /// Expected:
    /// - Throws IOException from timeline finalization
    /// - Connection is already disposed afterwards (sending fails with ObjectDisposedException)
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_WhenTimelineFinalizeThrows_StillDisposesConnection()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"graft-timeline-dir-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var pipeName = "graft-disp-" + Guid.NewGuid().ToString("N");
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var server = Task.Run(async () =>
        {
            await using var pipe = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await pipe.WaitForConnectionAsync();
            try
            {
                var handshake = await JsonMessageCodec.ReadRequestAsync(pipe);
                await JsonMessageCodec.WriteResponseAsync(
                    pipe,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = handshake.Id,
                        Ok = true,
                    }
                );
                while (true)
                {
                    var req = await JsonMessageCodec.ReadRequestAsync(pipe);
                    if (req.Method == ProtocolMethods.Screenshot)
                    {
                        await JsonMessageCodec.WriteResponseAsync(
                            pipe,
                            OkResponse(
                                req.Id,
                                new ScreenshotResult
                                {
                                    Format = "png",
                                    Width = 1,
                                    Height = 1,
                                    ByteLength = png.Length,
                                }
                            )
                        );
                        await FrameIO.WriteAsync(pipe, png);
                        continue;
                    }

                    await JsonMessageCodec.WriteResponseAsync(pipe, ErrorResponse(req.Id, GraftErrorCodes.ActionFailed, $"Unexpected {req.Method}"));
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // Client disconnected.
            }
        });

        try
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
                ) ?? throw new InvalidOperationException("Failed to start placeholder process.");

            var session = new GraftSession(
                process,
                connection,
                new TimelineOptions { OutputDirectory = tempDir, Retention = TimelineRetention.Always }
            );

            _ = await session.ScreenshotAsync();
            Directory.Delete(tempDir, recursive: true);
            await File.WriteAllTextAsync(tempDir, "blocker");

            await Assert.ThrowsAnyAsync<IOException>(() => session.DisposeAsync().AsTask());
            await Assert.ThrowsAsync<ObjectDisposedException>(() => connection.ListWindowsAsync());
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            if (File.Exists(tempDir))
            {
                File.Delete(tempDir);
            }
            else if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static async Task<(GraftSession Session, Task Server)> CreateSessionAsync(Func<RequestMessage, ResponseMessage> handler)
    {
        var pipeName = "graft-poll-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, handler);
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
            ) ?? throw new InvalidOperationException("Failed to start placeholder process.");

        var session = new GraftSession(process, connection)
        {
            WaitOptions = new WaitOptions
            {
                ActionTimeout = TimeSpan.FromMilliseconds(200),
                ExpectTimeout = TimeSpan.FromMilliseconds(200),
                PollInterval = TimeSpan.FromMilliseconds(20),
            },
        };

        return (session, server);
    }

    private static async Task RunFakeAgentAsync(string pipeName, Func<RequestMessage, ResponseMessage> handler)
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
                var response = handler(request);
                await JsonMessageCodec.WriteResponseAsync(server, response);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }

    private static ResponseMessage OkResponse(string id) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = true,
        };

    private static ResponseMessage OkResponse<T>(string id, T result) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = true,
            Result = JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
        };

    private static ResponseMessage ErrorResponse(string id, string code, string message) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = false,
            Error = new ErrorObject { Code = code, Message = message },
        };

    private static TreeNode Node(string controlType, string name, string automationId, TreeNode[] children) =>
        new()
        {
            ControlType = controlType,
            Name = name,
            AutomationId = automationId,
            Bounds = new ElementBounds(),
            Enabled = true,
            Visible = true,
            Children = children,
        };
}
