using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for <see cref="ElementQuery.WaitForStableAsync"/> validation, disambiguation, and <see cref="WaitOptions"/> pre-action hooks.
/// </summary>
public sealed class ElementQueryWaitForStableTests
{
    /// <summary>
    /// WaitForStableAsync validates frames, sample interval, timeout, and tolerance synchronously before sending IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent that fails if any post-handshake RPC arrives
    ///
    /// Steps:
    /// - Call WaitForStableAsync with invalid stableFrames, negative or overflowing sampleInterval, non-positive or overflowing timeout, or negative/NaN tolerance
    ///
    /// Expected:
    /// - Every call throws ArgumentOutOfRangeException before any getTree or waitForStable RPC is sent
    /// </remarks>
    [Fact]
    public async Task WaitForStableAsync_InvalidArguments_ThrowsArgumentOutOfRangeBeforeIpc()
    {
        var tree = Node("Window", "Sample", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        await using var harness = await FakeAgentHarness.StartAsync(tree, failOnRpc: true);
        var query = harness.Session.GetByAutomationId("SaveBtn");

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.WaitForStableAsync(stableFrames: 1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.WaitForStableAsync(sampleInterval: TimeSpan.FromMilliseconds(-10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.WaitForStableAsync(sampleInterval: TimeSpan.MaxValue));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.WaitForStableAsync(timeout: TimeSpan.Zero));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.WaitForStableAsync(timeout: TimeSpan.FromMilliseconds(-5)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.WaitForStableAsync(timeout: TimeSpan.MaxValue));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.WaitForStableAsync(tolerance: -0.1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.WaitForStableAsync(tolerance: double.NaN));
    }

    /// <summary>
    /// WaitForStableAsync on a filtered relational selector disambiguates to a plain wire query and forwards options and remaining timeout budget.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns two ListBoxItems with distinct row text and identical unnamed Delete buttons
    /// - Fake agent delays getTree by 120ms to consume part of the caller timeout budget
    ///
    /// Steps:
    /// - Call GetByControlType("ListBoxItem").HasText("Eggs").ChildByName("Delete").WaitForStableAsync with timeout=1000ms
    ///
    /// Expected:
    /// - Wire waitForStable params contain name="Delete" and nearAutomationId="Row2" without has/hasText
    /// - checkStability=true, checkOcclusion=true, stableFrames=4, frameIntervalMs=20, tolerance=0.25
    /// - timeoutMs is positive and strictly less than 1000ms
    /// </remarks>
    [Fact]
    public async Task WaitForStableAsync_FilteredSelector_DisambiguatesAndForwardsRemainingBudget()
    {
        var tree = Node(
            "Window",
            "Sample",
            "Main",
            [
                Node("ListBoxItem", string.Empty, "Row1", [Node("TextBlock", "Milk", string.Empty, []), Node("Button", "Delete", string.Empty, [])]),
                Node("ListBoxItem", string.Empty, "Row2", [Node("TextBlock", "Eggs", string.Empty, []), Node("Button", "Delete", string.Empty, [])]),
            ]
        );

        await using var harness = await FakeAgentHarness.StartAsync(tree, getTreeDelayMs: 120);
        await harness
            .Session.GetByControlType("ListBoxItem")
            .HasText("Eggs")
            .ChildByName("Delete")
            .WaitForStableAsync(
                stableFrames: 4,
                sampleInterval: TimeSpan.FromMilliseconds(20),
                checkOcclusion: true,
                tolerance: 0.25,
                timeout: TimeSpan.FromMilliseconds(1000)
            );

        var method = Assert.Single(harness.Methods);
        Assert.Equal(ProtocolMethods.WaitForStable, method);
        var payload = harness.Payloads[0];
        Assert.Equal("Delete", payload.GetProperty("name").GetString());
        Assert.Equal("Row2", payload.GetProperty("nearAutomationId").GetString());
        Assert.False(payload.TryGetProperty("has", out _));
        Assert.False(payload.TryGetProperty("hasText", out _));
        Assert.True(payload.GetProperty("checkStability").GetBoolean());
        Assert.True(payload.GetProperty("checkOcclusion").GetBoolean());
        Assert.Equal(4, payload.GetProperty("stableFrames").GetInt32());
        Assert.Equal(20, payload.GetProperty("frameIntervalMs").GetInt32());
        Assert.Equal(0.25, payload.GetProperty("tolerance").GetDouble());
        var forwardedTimeout = payload.GetProperty("timeoutMs").GetInt32();
        Assert.InRange(forwardedTimeout, 1, 999);
    }

    /// <summary>
    /// WaitOptions with RequireUnoccluded only sends checkStability=false without requiring 2-frame stability before invoke.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Session configured with RequireStable=false, RequireUnoccluded=true, and StableFrames=1
    ///
    /// Steps:
    /// - Call GetByAutomationId("SaveBtn").InvokeAsync()
    ///
    /// Expected:
    /// - Agent receives waitForStable before invoke
    /// - waitForStable sends checkStability=false, checkOcclusion=true, and omits stableFrames
    /// </remarks>
    [Fact]
    public async Task InvokeAsync_RequireUnoccludedOnly_SendsCheckStabilityFalseBeforeInvoke()
    {
        var tree = Node("Window", "Sample", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        await using var harness = await FakeAgentHarness.StartAsync(tree);
        harness.Session.WaitOptions = new WaitOptions
        {
            RequireStable = false,
            RequireUnoccluded = true,
            StableFrames = 1,
            ActionTimeout = TimeSpan.FromSeconds(5),
            PollInterval = TimeSpan.FromMilliseconds(20),
        };

        await harness.Session.GetByAutomationId("SaveBtn").InvokeAsync();

        Assert.Equal([ProtocolMethods.WaitForStable, ProtocolMethods.Invoke], harness.Methods);
        var payload = harness.Payloads[0];
        Assert.False(payload.GetProperty("checkStability").GetBoolean());
        Assert.True(payload.GetProperty("checkOcclusion").GetBoolean());
        Assert.False(payload.TryGetProperty("stableFrames", out _));
    }

    /// <summary>
    /// WaitOptions with RequireStable and RequireUnoccluded shares one timeout budget across target wait and waitForStable.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Session configured with RequireStable=true, ActionTimeout=1000ms
    /// - Fake agent delays getTree by 150ms
    ///
    /// Steps:
    /// - Call GetByAutomationId("SaveBtn").InvokeAsync()
    ///
    /// Expected:
    /// - waitForStable runs before invoke with timeoutMs strictly smaller than 1000ms
    /// </remarks>
    [Fact]
    public async Task InvokeAsync_WaitOptionsStability_SharesTimeoutBudgetAcrossTargetWaitAndWaitForStable()
    {
        var tree = Node("Window", "Sample", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        await using var harness = await FakeAgentHarness.StartAsync(tree, getTreeDelayMs: 150);
        harness.Session.WaitOptions = new WaitOptions
        {
            RequireStable = true,
            RequireUnoccluded = true,
            StableFrames = 3,
            StabilitySampleInterval = TimeSpan.FromMilliseconds(15),
            StabilityTolerance = 0.05,
            ActionTimeout = TimeSpan.FromMilliseconds(1000),
            PollInterval = TimeSpan.FromMilliseconds(20),
        };

        await harness.Session.GetByAutomationId("SaveBtn").InvokeAsync();

        Assert.Equal([ProtocolMethods.WaitForStable, ProtocolMethods.Invoke], harness.Methods);
        var payload = harness.Payloads[0];
        Assert.True(payload.GetProperty("checkStability").GetBoolean());
        Assert.True(payload.GetProperty("checkOcclusion").GetBoolean());
        Assert.Equal(3, payload.GetProperty("stableFrames").GetInt32());
        var forwardedTimeout = payload.GetProperty("timeoutMs").GetInt32();
        Assert.InRange(forwardedTimeout, 1, 999);
    }

    /// <summary>
    /// Invalid WaitOptions stability fields fail synchronously with ArgumentOutOfRangeException before sending IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent that fails if any post-handshake RPC arrives
    ///
    /// Steps:
    /// - Call InvokeAsync with invalid StableFrames, StabilitySampleInterval, StabilityTolerance, and ActionTimeout
    ///
    /// Expected:
    /// - Every call throws ArgumentOutOfRangeException before sending getTree
    /// </remarks>
    [Fact]
    public async Task InvokeAsync_InvalidWaitOptionsStability_ThrowsArgumentOutOfRangeBeforeIpc()
    {
        var tree = Node("Window", "Sample", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        await using var harness = await FakeAgentHarness.StartAsync(tree, failOnRpc: true);

        harness.Session.WaitOptions = new WaitOptions { RequireStable = true, StableFrames = 1 };
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => harness.Session.GetByAutomationId("SaveBtn").InvokeAsync());

        harness.Session.WaitOptions = new WaitOptions { RequireStable = true, StabilitySampleInterval = TimeSpan.MaxValue };
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => harness.Session.GetByAutomationId("SaveBtn").InvokeAsync());

        harness.Session.WaitOptions = new WaitOptions { RequireStable = true, StabilityTolerance = -0.5 };
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => harness.Session.GetByAutomationId("SaveBtn").InvokeAsync());

        harness.Session.WaitOptions = new WaitOptions { RequireStable = true, ActionTimeout = TimeSpan.MaxValue };
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => harness.Session.GetByAutomationId("SaveBtn").InvokeAsync());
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

        public static async Task<FakeAgentHarness> StartAsync(TreeNode root, bool failOnRpc = false, int getTreeDelayMs = 0)
        {
            var pipeName = "graft-stable-" + Guid.NewGuid().ToString("N");
            var methods = new List<string>();
            var payloads = new List<JsonElement>();
            var serverTask = RunServerAsync(pipeName, root, failOnRpc, getTreeDelayMs, methods, payloads);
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
            int getTreeDelayMs,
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
                        if (getTreeDelayMs > 0)
                        {
                            await Task.Delay(getTreeDelayMs);
                        }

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

                    methods.Add(request.Method);
                    payloads.Add(request.Params?.Clone() ?? default);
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
