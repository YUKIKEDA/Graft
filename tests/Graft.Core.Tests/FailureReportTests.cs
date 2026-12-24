using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class FailureReportTests
{
    /// <summary>
    /// FailureReport JSON round-trips the Phase 2 minimum fields.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Report with step expectName, expected/actual, timedOut true, selector automationId
    ///
    /// Steps:
    /// - Serialize then Deserialize via FailureReportJson
    ///
    /// Expected:
    /// - All minimum fields match the original
    /// </remarks>
    [Fact]
    public void Serialize_ThenDeserialize_PreservesMinimumFields()
    {
        var original = new FailureReport
        {
            Step = FailureSteps.ExpectName,
            Expected = "Clicked 1",
            Actual = "Ready",
            TimedOut = true,
            Selector = new FailureReportSelector { AutomationId = "StatusText" },
        };

        var json = FailureReportJson.Serialize(original);
        var decoded = FailureReportJson.Deserialize(json);

        Assert.Equal(FailureSteps.ExpectName, decoded.Step);
        Assert.Equal("Clicked 1", decoded.Expected);
        Assert.Equal("Ready", decoded.Actual);
        Assert.True(decoded.TimedOut);
        Assert.Equal("StatusText", decoded.Selector.AutomationId);
        Assert.Null(decoded.Selector.Name);
    }

    /// <summary>
    /// Null optional fields are omitted from JSON and FromSelector copies criteria.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Report with only step, timedOut false, selector from Selector.ByAutomationId
    ///
    /// Steps:
    /// - Serialize; parse as JsonDocument; FromSelector on a composite Selector
    ///
    /// Expected:
    /// - expected/actual keys absent; FromSelector mirrors AutomationId, Name, and Nth
    /// </remarks>
    [Fact]
    public void Serialize_OmitsNullOptionals_AndFromSelectorCopiesCriteria()
    {
        var report = new FailureReport
        {
            Step = FailureSteps.Invoke,
            TimedOut = false,
            Selector = FailureReportSelector.FromSelector(Selector.ByAutomationId("SampleButton")),
        };

        using var doc = JsonDocument.Parse(FailureReportJson.Serialize(report));
        var root = doc.RootElement;
        Assert.Equal("invoke", root.GetProperty("step").GetString());
        Assert.False(root.GetProperty("timedOut").GetBoolean());
        Assert.False(root.TryGetProperty("expected", out _));
        Assert.False(root.TryGetProperty("actual", out _));
        Assert.Equal("SampleButton", root.GetProperty("selector").GetProperty("automationId").GetString());

        var fromComposite = FailureReportSelector.FromSelector(
            new Selector
            {
                AutomationId = "Box",
                Name = "Hello",
                ControlType = "TextBox",
                Nth = 2,
            }
        );
        Assert.Equal("Box", fromComposite.AutomationId);
        Assert.Equal("Hello", fromComposite.Name);
        Assert.Equal("TextBox", fromComposite.ControlType);
        Assert.Equal(2, fromComposite.Nth);
        Assert.Equal(2, fromComposite.ToSelector().Nth);
    }

    /// <summary>
    /// Nth survives a failure-report JSON round-trip and comes back on the live selector.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Selector with ControlType Button and Nth 2
    ///
    /// Steps:
    /// - FromSelector, serialize the report, deserialize, ToSelector
    ///
    /// Expected:
    /// - JSON selector.nth is 2
    /// - ToSelector().Nth is 2
    /// </remarks>
    [Fact]
    public void Serialize_ThenDeserialize_PreservesNth()
    {
        var report = new FailureReport
        {
            Step = FailureSteps.Invoke,
            TimedOut = true,
            Selector = FailureReportSelector.FromSelector(new Selector { ControlType = "Button", Nth = 2 }),
        };

        using var doc = JsonDocument.Parse(FailureReportJson.Serialize(report));
        Assert.Equal(2, doc.RootElement.GetProperty("selector").GetProperty("nth").GetInt32());

        var decoded = FailureReportJson.Deserialize(FailureReportJson.Serialize(report));
        Assert.Equal(2, decoded.Selector.Nth);
        Assert.Equal(2, decoded.Selector.ToSelector().Nth);
    }

    /// <summary>
    /// RelativeSteps round-trip through FailureReport JSON and are omitted when null.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - FailureReportSelector with RelativeSteps containing child, sibling, and nth entries
    /// - FailureReportSelector with null RelativeSteps
    ///
    /// Steps:
    /// - Serialize both reports and deserialize the report with RelativeSteps
    ///
    /// Expected:
    /// - The report without RelativeSteps omits the relativeSteps JSON key
    /// - The decoded report preserves kind, nested selector, and index values
    /// </remarks>
    [Fact]
    public void Serialize_ThenDeserialize_PreservesRelativeSteps()
    {
        var withoutSteps = new FailureReport
        {
            Step = FailureSteps.Invoke,
            Selector = FailureReportSelector.FromSelector(Selector.ByAutomationId("Root")),
        };
        using (var doc = JsonDocument.Parse(FailureReportJson.Serialize(withoutSteps)))
        {
            Assert.False(doc.RootElement.GetProperty("selector").TryGetProperty("relativeSteps", out _));
        }

        var withSteps = new FailureReport
        {
            Step = FailureSteps.Invoke,
            Selector = new FailureReportSelector
            {
                AutomationId = "Panel",
                RelativeSteps =
                [
                    new FailureReportRelativeStep { Kind = "child", Selector = FailureReportSelector.FromSelector(Selector.ByName("Row")) },
                    new FailureReportRelativeStep
                    {
                        Kind = "sibling",
                        Selector = FailureReportSelector.FromSelector(Selector.ByControlType("Button")),
                    },
                    new FailureReportRelativeStep { Kind = "nth", Index = 2 },
                ],
            },
        };

        var decoded = FailureReportJson.Deserialize(FailureReportJson.Serialize(withSteps));
        Assert.NotNull(decoded.Selector.RelativeSteps);
        Assert.Equal(3, decoded.Selector.RelativeSteps.Count);
        Assert.Equal("child", decoded.Selector.RelativeSteps[0].Kind);
        Assert.Equal("Row", decoded.Selector.RelativeSteps[0].Selector?.Name);
        Assert.Equal("sibling", decoded.Selector.RelativeSteps[1].Kind);
        Assert.Equal("Button", decoded.Selector.RelativeSteps[1].Selector?.ControlType);
        Assert.Equal("nth", decoded.Selector.RelativeSteps[2].Kind);
        Assert.Equal(2, decoded.Selector.RelativeSteps[2].Index);
    }

    /// <summary>
    /// Has, HasText, filter steps, and last steps round-trip through FailureReport JSON and omit nulls.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - FailureReportSelector built from a Selector with Has and HasText
    /// - RelativeSteps containing a filter step (selector + text) and a last step
    ///
    /// Steps:
    /// - Serialize and deserialize via FailureReportJson
    ///
    /// Expected:
    /// - Has, HasText, filter selector/text, and last step survive round-trip
    /// - ToSelector preserves Has and HasText
    /// </remarks>
    [Fact]
    public void Serialize_ThenDeserialize_PreservesFilterAndLastMetadata()
    {
        var source = Selector.ByControlType("ListBoxItem").Filter(has: Selector.ByName("Delete"), hasText: "Milk");
        var report = new FailureReport
        {
            Step = FailureSteps.ExpectCount,
            Selector = new FailureReportSelector
            {
                ControlType = source.ControlType,
                Has = FailureReportSelector.FromSelector(source.Has!),
                HasText = source.HasText,
                RelativeSteps =
                [
                    new FailureReportRelativeStep
                    {
                        Kind = "filter",
                        Selector = FailureReportSelector.FromSelector(Selector.ByAutomationId("Badge")),
                        Text = "Urgent",
                    },
                    new FailureReportRelativeStep { Kind = "last" },
                ],
            },
        };

        var decoded = FailureReportJson.Deserialize(FailureReportJson.Serialize(report));
        Assert.Equal("Delete", decoded.Selector.Has?.Name);
        Assert.Equal("Milk", decoded.Selector.HasText);
        Assert.Equal("Delete", decoded.Selector.ToSelector().Has?.Name);
        Assert.Equal("Milk", decoded.Selector.ToSelector().HasText);
        Assert.NotNull(decoded.Selector.RelativeSteps);
        Assert.Equal("filter", decoded.Selector.RelativeSteps[0].Kind);
        Assert.Equal("Badge", decoded.Selector.RelativeSteps[0].Selector?.AutomationId);
        Assert.Equal("Urgent", decoded.Selector.RelativeSteps[0].Text);
        Assert.Equal("last", decoded.Selector.RelativeSteps[1].Kind);
    }

    /// <summary>
    /// HealingCandidates round-trip through FailureReport JSON.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Report with one healing candidate (score, selector, reason)
    ///
    /// Steps:
    /// - Serialize then Deserialize via FailureReportJson
    ///
    /// Expected:
    /// - healingCandidates preserved (score / automationId / reason)
    /// </remarks>
    [Fact]
    public void Serialize_ThenDeserialize_PreservesHealingCandidates()
    {
        var original = new FailureReport
        {
            Step = FailureSteps.Wait,
            TimedOut = true,
            Selector = new FailureReportSelector { AutomationId = "Gone" },
            HealingCandidates =
            [
                new HealingCandidate
                {
                    Score = 75,
                    Selector = new FailureReportSelector
                    {
                        Name = "Click Me",
                        ControlType = "Button",
                        NearAutomationId = "Main",
                    },
                    Reason = "stableIdentity",
                },
            ],
        };

        var decoded = FailureReportJson.Deserialize(FailureReportJson.Serialize(original));
        Assert.NotNull(decoded.HealingCandidates);
        Assert.Single(decoded.HealingCandidates);
        Assert.Equal(75, decoded.HealingCandidates[0].Score);
        Assert.Equal("Click Me", decoded.HealingCandidates[0].Selector.Name);
        Assert.Equal("Button", decoded.HealingCandidates[0].Selector.ControlType);
        Assert.Equal("Main", decoded.HealingCandidates[0].Selector.NearAutomationId);
        Assert.Equal("stableIdentity", decoded.HealingCandidates[0].Reason);
    }

    /// <summary>
    /// A session window timeout attaches step, recent operations, the tree, and a temp screenshot.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent lists one window titled Sample, returns a getTree root with automationId Main, and a 4-byte screenshot frame
    /// - GraftSession ExpectTimeout is 1 second and PollInterval is 50 milliseconds
    ///
    /// Steps:
    /// - ListWindowsAsync
    /// - WaitForWindowAsync for title Missing
    ///
    /// Expected:
    /// - GraftException action.timeout, step waitForWindow, timedOut true, empty selector
    /// - Recent operations include listWindows, and the tree automationId is Main
    /// - screenshotPath is %TEMP%\graft-fail-&lt;guid&gt;.png and the file exists
    /// </remarks>
    [Fact]
    public async Task WaitForWindow_Timeout_AttachesReport()
    {
        var pipeName = "graft-fail-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName);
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
            WaitOptions = new WaitOptions { ExpectTimeout = TimeSpan.FromSeconds(1), PollInterval = TimeSpan.FromMilliseconds(50) },
        };
        string? screenshotPath = null;
        try
        {
            await session.ListWindowsAsync();
            var ex = await Assert.ThrowsAsync<GraftException>(() => session.WaitForWindowAsync(title: "Missing"));
            screenshotPath = ex.Report?.ScreenshotPath;

            Assert.Equal(GraftErrorCodes.ActionTimeout, ex.Code);
            Assert.Contains("waiting for window (title='Missing')", ex.Message, StringComparison.Ordinal);
            Assert.NotNull(ex.Report);
            Assert.Equal(FailureSteps.WaitForWindow, ex.Report.Step);
            Assert.True(ex.Report.TimedOut);
            Assert.Null(ex.Report.Selector.AutomationId);
            Assert.Null(ex.Report.Selector.Name);
            Assert.Null(ex.Report.Selector.ControlType);
            Assert.Null(ex.Report.Selector.NearAutomationId);
            Assert.Null(ex.Report.Selector.Nth);
            Assert.NotNull(ex.Report.RecentOperations);
            Assert.Contains(ex.Report.RecentOperations, operation => operation.Action == FailureSteps.ListWindows);
            Assert.NotNull(ex.Report.Tree);
            Assert.Equal("Main", ex.Report.Tree.AutomationId);
            Assert.NotNull(screenshotPath);
            Assert.Equal(
                Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
                Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(screenshotPath)!),
                StringComparer.OrdinalIgnoreCase
            );
            var fileName = Path.GetFileName(screenshotPath);
            Assert.StartsWith("graft-fail-", fileName, StringComparison.Ordinal);
            Assert.EndsWith(".png", fileName, StringComparison.Ordinal);
            Assert.True(File.Exists(screenshotPath));
        }
        finally
        {
            if (screenshotPath is not null)
            {
                File.Delete(screenshotPath);
            }

            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// FailureReportFactory preserves the original GraftException when healing candidates throw or diagnostics stall.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent stalls on getTree and screenshot without responding
    /// - proposeHealingCandidates throws InvalidOperationException
    ///
    /// Steps:
    /// - Call FailureReportFactory.CreateAsync with code expect.failed and message "original failure"
    ///
    /// Expected:
    /// - Returns GraftException with code expect.failed, message "original failure", null Tree, null ScreenshotPath, and null HealingCandidates
    /// - Completes near DiagnosticTimeout without hanging indefinitely
    /// </remarks>
    [Fact]
    public async Task CreateAsync_HealingThrowsAndAgentStalls_PreservesOriginalFailureAndTimesOut()
    {
        var pipeName = "graft-fail-guard-" + Guid.NewGuid().ToString("N");
        var releaseServer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = RunStallingAgentAsync(pipeName, releaseServer.Task);
        await using var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        var factory = new FailureReportFactory(connection, new OperationLog(), new TreeBaseline(), timeline: null);
        try
        {
            var sw = Stopwatch.StartNew();
            var ex = await factory.CreateAsync(
                GraftErrorCodes.ExpectFailed,
                "original failure",
                FailureSteps.ExpectName,
                new FailureReportSelector { AutomationId = "StatusText" },
                proposeHealingCandidates: _ => throw new InvalidOperationException("healing failed")
            );
            sw.Stop();

            Assert.Equal(GraftErrorCodes.ExpectFailed, ex.Code);
            Assert.Equal("original failure", ex.Message);
            Assert.NotNull(ex.Report);
            Assert.Null(ex.Report.Tree);
            Assert.Null(ex.Report.ScreenshotPath);
            Assert.Null(ex.Report.HealingCandidates);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), $"Expected bounded diagnostic timeout, took {sw.Elapsed}.");
        }
        finally
        {
            releaseServer.TrySetResult();
            await connection.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// FailureReportJson round-trips a FailureReport containing depth-100 trees directly and under soft-assert Failures.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - FailureReportJson.Options configured with MaxDepth 256
    /// - FailureReport containing a depth-100 TreeNode chain on Tree and inside Failures[0].Tree
    ///
    /// Steps:
    /// - Verify FailureReportJson.Options.MaxDepth is 256 and IsReadOnly is true
    /// - Serialize and deserialize the report via FailureReportJson
    ///
    /// Expected:
    /// - Round-trip succeeds without JsonException
    /// - Decoded Tree and Failures[0].Tree preserve the depth-100 leaf
    /// </remarks>
    [Fact]
    public void Serialize_ThenDeserialize_DeepTreeAtDepth100_RoundTrips()
    {
        Assert.Equal(256, FailureReportJson.Options.MaxDepth);
        Assert.True(FailureReportJson.Options.IsReadOnly);

        var deepTree = BuildDeepTree(depth: 100);
        var original = new FailureReport
        {
            Step = FailureSteps.SoftAssert,
            TimedOut = true,
            Selector = new FailureReportSelector { AutomationId = "Depth100Leaf" },
            Tree = deepTree,
            Failures =
            [
                new FailureReport
                {
                    Step = FailureSteps.ExpectName,
                    Expected = "Ready",
                    Actual = "Busy",
                    TimedOut = true,
                    Selector = new FailureReportSelector { AutomationId = "Depth100Leaf" },
                    Tree = deepTree,
                },
            ],
        };

        var json = FailureReportJson.Serialize(original);
        var decoded = FailureReportJson.Deserialize(json);

        Assert.NotNull(decoded.Tree);
        Assert.Equal((100, "Depth100Leaf"), WalkToDeepestLeaf(decoded.Tree));
        Assert.NotNull(decoded.Failures);
        Assert.Single(decoded.Failures);
        Assert.NotNull(decoded.Failures[0].Tree);
        Assert.Equal((100, "Depth100Leaf"), WalkToDeepestLeaf(decoded.Failures[0].Tree!));
    }

    private static TreeNode BuildDeepTree(int depth)
    {
        var current = new TreeNode
        {
            ControlType = "Button",
            Name = $"Leaf {depth}",
            AutomationId = $"Depth{depth}Leaf",
            Bounds = new ElementBounds(),
            Children = [],
        };

        for (var level = depth - 1; level >= 0; level--)
        {
            current = new TreeNode
            {
                ControlType = level == 0 ? "Window" : "Border",
                Name = $"Level {level}",
                AutomationId = $"Level{level}",
                Bounds = new ElementBounds(),
                Children = [current],
            };
        }

        return current;
    }

    private static (int Depth, string AutomationId) WalkToDeepestLeaf(TreeNode root)
    {
        var depth = 0;
        var current = root;
        while (current.Children.Count > 0)
        {
            current = current.Children[0];
            depth++;
        }

        return (depth, current.AutomationId);
    }

    private static async Task RunStallingAgentAsync(string pipeName, Task release)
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

            await release;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }

    private static async Task RunFakeAgentAsync(string pipeName)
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
                if (request.Method == ProtocolMethods.ListWindows)
                {
                    await WriteOkAsync(
                        server,
                        request.Id,
                        new ListWindowsResult
                        {
                            Windows =
                            [
                                new WindowInfo
                                {
                                    WindowId = 1,
                                    Title = "Sample",
                                    AutomationId = "Main",
                                },
                            ],
                        }
                    );
                    continue;
                }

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
                                Children = [],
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
