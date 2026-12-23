using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for <see cref="ElementQuery.HighlightAsync"/>, <see cref="GraftSession.ClearHighlightAsync"/>, and <see cref="TimelineOptions.AutoHighlight"/>.
/// </summary>
public sealed class ElementQueryHighlightTests
{
    /// <summary>
    /// HighlightAsync rejects negative durationMs synchronously before sending any IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent that fails if any post-handshake RPC arrives
    ///
    /// Steps:
    /// - Call HighlightAsync with durationMs=-1
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException before sending getTree or highlight
    /// </remarks>
    [Fact]
    public async Task HighlightAsync_NegativeDuration_ThrowsArgumentOutOfRangeBeforeIpc()
    {
        var tree = Node("Window", "Sample", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        await using var harness = await FakeAgentHarness.StartAsync(tree, failOnRpc: true);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => harness.Session.GetByAutomationId("SaveBtn").HighlightAsync(durationMs: -1));
    }

    /// <summary>
    /// HighlightAsync forwards selector, durationMs, label, and color to the highlight RPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session with SaveBtn in the fake tree
    ///
    /// Steps:
    /// - Call GetByAutomationId("SaveBtn").HighlightAsync(durationMs: 250, label: "Step 1", color: "#00FF00")
    ///
    /// Expected:
    /// - Fake agent receives highlight with matching automationId, durationMs, label, and color
    /// </remarks>
    [Fact]
    public async Task HighlightAsync_ValidParameters_ForwardsHighlightRpc()
    {
        var tree = Node("Window", "Sample", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        await using var harness = await FakeAgentHarness.StartAsync(tree);

        await harness.Session.GetByAutomationId("SaveBtn").HighlightAsync(durationMs: 250, label: "Step 1", color: "#00FF00");

        var method = Assert.Single(harness.Methods);
        Assert.Equal(ProtocolMethods.Highlight, method);
        var payload = harness.Payloads[0];
        Assert.Equal("SaveBtn", payload.GetProperty("automationId").GetString());
        Assert.Equal(250, payload.GetProperty("durationMs").GetInt32());
        Assert.Equal("Step 1", payload.GetProperty("label").GetString());
        Assert.Equal("#00FF00", payload.GetProperty("color").GetString());
    }

    /// <summary>
    /// ClearHighlightAsync sends the clearHighlight RPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session
    ///
    /// Steps:
    /// - Call session.ClearHighlightAsync()
    ///
    /// Expected:
    /// - Fake agent receives clearHighlight
    /// </remarks>
    [Fact]
    public async Task ClearHighlightAsync_WhenCalled_SendsClearHighlightRpc()
    {
        var tree = Node("Window", "Sample", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        await using var harness = await FakeAgentHarness.StartAsync(tree);

        await harness.Session.ClearHighlightAsync();

        Assert.Equal([ProtocolMethods.ClearHighlight], harness.Methods);
    }

    /// <summary>
    /// AutoHighlight sends highlight before invoke with TimelineOptions.HighlightDurationMs and the action step name.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Session constructed with AutoHighlight=true and HighlightDurationMs=450
    ///
    /// Steps:
    /// - Call GetByAutomationId("SaveBtn").InvokeAsync()
    ///
    /// Expected:
    /// - Fake agent receives highlight followed by invoke
    /// - highlight carries durationMs=450 and label=FailureSteps.Invoke
    /// </remarks>
    [Fact]
    public async Task InvokeAsync_WithAutoHighlightEnabled_SendsHighlightBeforeInvoke()
    {
        var tree = Node("Window", "Sample", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        var timeline = new TimelineOptions
        {
            OutputDirectory = Path.Combine(Path.GetTempPath(), "graft-hl-" + Guid.NewGuid().ToString("N")),
            Retention = TimelineRetention.OnFailure,
            AutoHighlight = true,
            HighlightDurationMs = 450,
        };
        await using var harness = await FakeAgentHarness.StartAsync(tree, timeline: timeline);

        await harness.Session.GetByAutomationId("SaveBtn").InvokeAsync();

        Assert.Equal([ProtocolMethods.Highlight, ProtocolMethods.Invoke], harness.Methods);
        var payload = harness.Payloads[0];
        Assert.Equal("SaveBtn", payload.GetProperty("automationId").GetString());
        Assert.Equal(450, payload.GetProperty("durationMs").GetInt32());
        Assert.Equal(FailureSteps.Invoke, payload.GetProperty("label").GetString());
    }

    /// <summary>
    /// AutoHighlight failures do not abort the target action.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Session constructed with AutoHighlight=true
    /// - Fake agent returns action.failed for highlight RPCs
    ///
    /// Steps:
    /// - Call GetByAutomationId("SaveBtn").InvokeAsync()
    ///
    /// Expected:
    /// - InvokeAsync still sends invoke and completes without throwing
    /// </remarks>
    [Fact]
    public async Task InvokeAsync_WhenAutoHighlightFails_StillRunsAction()
    {
        var tree = Node("Window", "Sample", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        var timeline = new TimelineOptions
        {
            OutputDirectory = Path.Combine(Path.GetTempPath(), "graft-hl-" + Guid.NewGuid().ToString("N")),
            Retention = TimelineRetention.OnFailure,
            AutoHighlight = true,
            HighlightDurationMs = 300,
        };
        await using var harness = await FakeAgentHarness.StartAsync(tree, failHighlight: true, timeline: timeline);

        await harness.Session.GetByAutomationId("SaveBtn").InvokeAsync();

        Assert.Equal([ProtocolMethods.Highlight, ProtocolMethods.Invoke], harness.Methods);
    }

    /// <summary>
    /// AutoHighlight disabled skips highlight RPC before invoke.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Session constructed with AutoHighlight=false
    ///
    /// Steps:
    /// - Call GetByAutomationId("SaveBtn").InvokeAsync()
    ///
    /// Expected:
    /// - Fake agent receives only invoke
    /// </remarks>
    [Fact]
    public async Task InvokeAsync_WithAutoHighlightDisabled_DoesNotSendHighlight()
    {
        var tree = Node("Window", "Sample", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        var timeline = new TimelineOptions
        {
            OutputDirectory = Path.Combine(Path.GetTempPath(), "graft-hl-" + Guid.NewGuid().ToString("N")),
            Retention = TimelineRetention.OnFailure,
            AutoHighlight = false,
            HighlightDurationMs = 300,
        };
        await using var harness = await FakeAgentHarness.StartAsync(tree, timeline: timeline);

        await harness.Session.GetByAutomationId("SaveBtn").InvokeAsync();

        Assert.Equal([ProtocolMethods.Invoke], harness.Methods);
    }

    /// <summary>
    /// Application.LaunchAsync and GraftSession reject negative TimelineOptions.HighlightDurationMs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - TimelineOptions with HighlightDurationMs=-1
    ///
    /// Steps:
    /// - Call Application.LaunchAsync with negative HighlightDurationMs
    /// - Construct GraftSession directly with negative HighlightDurationMs
    ///
    /// Expected:
    /// - Both throw ArgumentOutOfRangeException before launching or highlighting
    /// </remarks>
    [Fact]
    public async Task NegativeHighlightDurationMs_ThrowsArgumentOutOfRangeException()
    {
        var timeline = new TimelineOptions
        {
            OutputDirectory = Path.Combine(Path.GetTempPath(), "graft-hl-" + Guid.NewGuid().ToString("N")),
            AutoHighlight = true,
            HighlightDurationMs = -1,
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Application.LaunchAsync(new LaunchOptions { AppPath = "missing.exe", Timeline = timeline })
        );

        var tree = Node("Window", "Sample", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        await using var harness = await FakeAgentHarness.StartAsync(tree, failOnRpc: true);
        using var process = Process.GetCurrentProcess();
        Assert.Throws<ArgumentOutOfRangeException>(() => new GraftSession(process, harness.Session.Connection, timeline));
    }

    private static TreeNode Node(string controlType, string name, string automationId, TreeNode[] children) =>
        new()
        {
            ControlType = controlType,
            Name = name,
            AutomationId = automationId,
            Enabled = true,
            Visible = true,
            Bounds = new ElementBounds(),
            Children = children,
        };

    private sealed class FakeAgentHarness : IAsyncDisposable
    {
        private readonly Task _serverTask;

        private FakeAgentHarness(GraftSession session, Task serverTask, List<string> methods, List<JsonElement> payloads)
        {
            Session = session;
            _serverTask = serverTask;
            Methods = methods;
            Payloads = payloads;
        }

        public GraftSession Session { get; }

        public List<string> Methods { get; }

        public List<JsonElement> Payloads { get; }

        public static async Task<FakeAgentHarness> StartAsync(
            TreeNode root,
            bool failOnRpc = false,
            bool failHighlight = false,
            TimelineOptions? timeline = null
        )
        {
            var pipeName = "graft-hl-" + Guid.NewGuid().ToString("N");
            var methods = new List<string>();
            var payloads = new List<JsonElement>();
            var serverTask = RunServerAsync(pipeName, root, failOnRpc, failHighlight, methods, payloads);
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
            var session = new GraftSession(process, connection, timeline)
            {
                WaitOptions = new WaitOptions
                {
                    ActionTimeout = TimeSpan.FromSeconds(5),
                    ExpectTimeout = TimeSpan.FromSeconds(5),
                    PollInterval = TimeSpan.FromMilliseconds(20),
                },
            };
            return new FakeAgentHarness(session, serverTask, methods, payloads);
        }

        public async ValueTask DisposeAsync()
        {
            await Session.DisposeAsync();
            await _serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }

        private static async Task RunServerAsync(
            string pipeName,
            TreeNode root,
            bool failOnRpc,
            bool failHighlight,
            List<string> methods,
            List<JsonElement> payloads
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
                    if (failOnRpc)
                    {
                        throw new InvalidOperationException($"Unexpected RPC '{request.Method}' before validation.");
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
                                Result = JsonSerializer.SerializeToElement(new GetTreeResult { Root = root }, JsonMessageCodec.Options),
                            }
                        );
                        continue;
                    }

                    if (request.Method == ProtocolMethods.Screenshot)
                    {
                        // OperationTimeline captures a screenshot after each action; return a minimal binary follow-up frame.
                        byte[] pngBytes = [0x89, 0x50, 0x4E, 0x47];
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = request.Id,
                                Ok = true,
                                Result = JsonSerializer.SerializeToElement(
                                    new ScreenshotResult
                                    {
                                        Format = "png",
                                        Width = 1,
                                        Height = 1,
                                        ByteLength = pngBytes.Length,
                                    },
                                    JsonMessageCodec.Options
                                ),
                            }
                        );
                        await FrameIO.WriteAsync(server, pngBytes);
                        continue;
                    }

                    methods.Add(request.Method);
                    payloads.Add(request.Params?.Clone() ?? default);
                    if (failHighlight && request.Method == ProtocolMethods.Highlight)
                    {
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = request.Id,
                                Ok = false,
                                Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = "No adorner layer." },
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
}
