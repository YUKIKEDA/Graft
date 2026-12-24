using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Core.Scenario;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for <see cref="ElementQuery.WaitForTransientAsync"/> and Scenario <c>waitForTransient</c>.
/// </summary>
public sealed class ElementQueryWaitForTransientTests
{
    /// <summary>
    /// WaitForTransientAsync captures the matched node when it appears and returns it after the node vanishes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns no toast on poll 1, a visible ToastBanner with name "Saved successfully" on polls 2 and 3, and removes it on poll 4
    ///
    /// Steps:
    /// - Call GetByAutomationId("ToastBanner").WaitForTransientAsync()
    ///
    /// Expected:
    /// - Returns the captured TreeNode with Name "Saved successfully", AutomationId "ToastBanner", RuntimeId 42, and ControlType "TextBlock"
    /// - Only getTree RPCs are sent
    /// </remarks>
    [Fact]
    public async Task WaitForTransientAsync_AppearThenDisappear_ReturnsCapturedNode()
    {
        var sequence = new[]
        {
            WindowTree(),
            WindowTree(Toast("Saved successfully", visible: true, runtimeId: 42)),
            WindowTree(Toast("Saved successfully", visible: true, runtimeId: 42)),
            WindowTree(),
        };

        await using var harness = await SequenceFakeAgentHarness.StartAsync(sequence);
        var node = await harness.Session.GetByAutomationId("ToastBanner").WaitForTransientAsync();

        Assert.Equal("Saved successfully", node.Name);
        Assert.Equal("ToastBanner", node.AutomationId);
        Assert.Equal(42, node.RuntimeId);
        Assert.Equal("TextBlock", node.ControlType);
        Assert.Equal(4, harness.GetTreeCount);
        Assert.Empty(harness.NonTreeMethods);
    }

    /// <summary>
    /// WaitForTransientAsync handles visibility-toggled toasts that remain in the visual tree.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns ToastBanner with Visible=false on poll 1, Visible=true with name "Export done" on poll 2, and Visible=false on poll 3
    ///
    /// Steps:
    /// - Call GetByAutomationId("ToastBanner").WaitForTransientAsync()
    ///
    /// Expected:
    /// - Skips the initially hidden node, captures "Export done" when visible, and completes once Visible returns to false
    /// </remarks>
    [Fact]
    public async Task WaitForTransientAsync_VisibilityToggle_WaitsForVisibleThenHidden()
    {
        var sequence = new[]
        {
            WindowTree(Toast("Stale", visible: false, runtimeId: 10)),
            WindowTree(Toast("Export done", visible: true, runtimeId: 10)),
            WindowTree(Toast("Export done", visible: false, runtimeId: 10)),
        };

        await using var harness = await SequenceFakeAgentHarness.StartAsync(sequence);
        var node = await harness.Session.GetByAutomationId("ToastBanner").WaitForTransientAsync();

        Assert.Equal("Export done", node.Name);
        Assert.Equal(3, harness.GetTreeCount);
    }

    /// <summary>
    /// WaitForTransientAsync returns immediately after appearance when ExpectDisappear is false.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns no toast on poll 1 and a persistent visible toast on poll 2 onward
    ///
    /// Steps:
    /// - Call WaitForTransientAsync with ExpectDisappear = false
    ///
    /// Expected:
    /// - Returns the captured node after poll 2 without waiting for disappearance
    /// </remarks>
    [Fact]
    public async Task WaitForTransientAsync_ExpectDisappearFalse_ReturnsImmediatelyAfterAppear()
    {
        var sequence = new[] { WindowTree(), WindowTree(Toast("Pinned toast", visible: true, runtimeId: 7)) };

        await using var harness = await SequenceFakeAgentHarness.StartAsync(sequence);
        var node = await harness.Session.GetByAutomationId("ToastBanner").WaitForTransientAsync(new TransientWaitOptions { ExpectDisappear = false });

        Assert.Equal("Pinned toast", node.Name);
        Assert.Equal(2, harness.GetTreeCount);
    }

    /// <summary>
    /// WaitForTransientAsync skips non-matching transient nodes until Predicate matches, then waits until the predicate no longer matches.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns ToastBanner with "Loading..." on poll 1, "Saved!" on poll 2, and "Syncing..." on poll 3
    ///
    /// Steps:
    /// - Call WaitForTransientAsync with Predicate matching Name == "Saved!"
    ///
    /// Expected:
    /// - Skips "Loading...", captures "Saved!", and finishes when "Syncing..." replaces it
    /// </remarks>
    [Fact]
    public async Task WaitForTransientAsync_WithPredicate_SkipsNonMatchingUntilMatchingAppearsAndDisappears()
    {
        var sequence = new[]
        {
            WindowTree(Toast("Loading...", visible: true, runtimeId: 1)),
            WindowTree(Toast("Saved!", visible: true, runtimeId: 2)),
            WindowTree(Toast("Syncing...", visible: true, runtimeId: 3)),
        };

        await using var harness = await SequenceFakeAgentHarness.StartAsync(sequence);
        var node = await harness
            .Session.GetByAutomationId("ToastBanner")
            .WaitForTransientAsync(new TransientWaitOptions { Predicate = n => string.Equals(n.Name, "Saved!", StringComparison.Ordinal) });

        Assert.Equal("Saved!", node.Name);
        Assert.Equal(2, node.RuntimeId);
        Assert.Equal(3, harness.GetTreeCount);
    }

    /// <summary>
    /// WaitForTransientAsync throws action.timeout with appear phase context when the element never appears.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returns a tree without ToastBanner
    ///
    /// Steps:
    /// - Call WaitForTransientAsync with a 120 ms Appear timeout
    ///
    /// Expected:
    /// - Throws GraftException with Code action.timeout, Report.Step waitForTransient, Report.Expected "appear", and Report.TimedOut true
    /// </remarks>
    [Fact]
    public async Task WaitForTransientAsync_AppearTimeout_ThrowsActionTimeoutWithAppearContext()
    {
        await using var harness = await SequenceFakeAgentHarness.StartAsync([WindowTree()]);
        var options = new TransientWaitOptions
        {
            Appear = new WaitOptions { ExpectTimeout = TimeSpan.FromMilliseconds(120), PollInterval = TimeSpan.FromMilliseconds(20) },
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() => harness.Session.GetByAutomationId("ToastBanner").WaitForTransientAsync(options));

        Assert.Equal(GraftErrorCodes.ActionTimeout, ex.Code);
        Assert.Contains("appear", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(ex.Report);
        Assert.Equal(FailureSteps.WaitForTransient, ex.Report.Step);
        Assert.Equal("appear", ex.Report.Expected);
        Assert.True(ex.Report.TimedOut);
    }

    /// <summary>
    /// WaitForTransientAsync throws action.timeout with disappear phase context when the element stays visible.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent always returns a visible ToastBanner
    ///
    /// Steps:
    /// - Call WaitForTransientAsync with a 120 ms Disappear timeout
    ///
    /// Expected:
    /// - Throws GraftException with Code action.timeout, Report.Step waitForTransient, Report.Expected "disappear", and Report.TimedOut true
    /// </remarks>
    [Fact]
    public async Task WaitForTransientAsync_DisappearTimeout_ThrowsActionTimeoutWithDisappearContext()
    {
        await using var harness = await SequenceFakeAgentHarness.StartAsync([WindowTree(Toast("Stuck toast", visible: true, runtimeId: 5))]);
        var options = new TransientWaitOptions
        {
            Disappear = new WaitOptions { ExpectTimeout = TimeSpan.FromMilliseconds(120), PollInterval = TimeSpan.FromMilliseconds(20) },
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() => harness.Session.GetByAutomationId("ToastBanner").WaitForTransientAsync(options));

        Assert.Equal(GraftErrorCodes.ActionTimeout, ex.Code);
        Assert.Contains("disappear", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(ex.Report);
        Assert.Equal(FailureSteps.WaitForTransient, ex.Report.Step);
        Assert.Equal("disappear", ex.Report.Expected);
        Assert.True(ex.Report.TimedOut);
    }

    /// <summary>
    /// ScenarioJson parses valid waitForTransient steps with all optional parameters.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON containing waitForTransient steps with automationId and with target
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - Produces WaitForTransientOperation instances with expected target, timeouts, expectDisappear, expectedName, and expectedNameContains
    /// </remarks>
    [Fact]
    public void ScenarioJson_WaitForTransient_ParsesValidSteps()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                {
                  "action": "waitForTransient",
                  "automationId": "ToastBanner",
                  "appearTimeoutMs": 3000,
                  "disappearTimeoutMs": 4000,
                  "expectDisappear": false,
                  "expectedName": "Saved",
                  "expectedNameContains": "Sav"
                },
                {
                  "action": "waitForTransient",
                  "target": { "controlType": "TextBlock", "name": "Saved" }
                }
              ]
            }
            """;

        var doc = ScenarioJson.Parse(json);
        Assert.Equal(2, doc.Operations.Count);

        var first = Assert.IsType<WaitForTransientOperation>(doc.Operations[0]);
        Assert.Equal("ToastBanner", first.Target.AutomationId);
        Assert.Equal(3000, first.AppearTimeoutMs);
        Assert.Equal(4000, first.DisappearTimeoutMs);
        Assert.False(first.ExpectDisappear);
        Assert.Equal("Saved", first.ExpectedName);
        Assert.Equal("Sav", first.ExpectedNameContains);

        var second = Assert.IsType<WaitForTransientOperation>(doc.Operations[1]);
        Assert.Equal("TextBlock", second.Target.ControlType);
        Assert.Equal("Saved", second.Target.Name);
        Assert.Null(second.AppearTimeoutMs);
        Assert.Null(second.DisappearTimeoutMs);
        Assert.True(second.ExpectDisappear);
        Assert.Null(second.ExpectedName);
        Assert.Null(second.ExpectedNameContains);
    }

    /// <summary>
    /// ScenarioJson rejects invalid waitForTransient parameter values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid waitForTransient step payloads (non-positive timeouts, non-bool expectDisappear, empty expectedNameContains, both automationId and target)
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each invalid payload
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{ "v": 1, "steps": [ { "action": "waitForTransient", "automationId": "Toast", "appearTimeoutMs": 0 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "waitForTransient", "automationId": "Toast", "disappearTimeoutMs": -1 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "waitForTransient", "automationId": "Toast", "expectDisappear": "yes" } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "waitForTransient", "automationId": "Toast", "expectedNameContains": "" } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "waitForTransient", "automationId": "Toast", "target": { "name": "Hi" } } ] }""")]
    public void ScenarioJson_WaitForTransient_InvalidPayload_ThrowsGraftException(string json)
    {
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// ScenarioRunner executes a waitForTransient step with expectedNameContains against a fake agent.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent transitions from "Working..." to "Item saved" to gone
    /// - Scenario contains launch and waitForTransient with expectedNameContains="saved"
    ///
    /// Steps:
    /// - Execute ScenarioRunner.RunAsync with a fake launcher returning the harness session
    ///
    /// Expected:
    /// - Scenario completes without error after polling all 3 tree snapshots
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_WaitForTransient_ExecutesWithNameFilter()
    {
        var sequence = new[]
        {
            WindowTree(Toast("Working...", visible: true, runtimeId: 1)),
            WindowTree(Toast("Item saved", visible: true, runtimeId: 2)),
            WindowTree(),
        };

        var harness = await SequenceFakeAgentHarness.StartAsync(sequence);
        try
        {
            const string json = """
                {
                  "v": 1,
                  "steps": [
                    { "action": "launch", "appPath": "App.exe" },
                    {
                      "action": "waitForTransient",
                      "automationId": "ToastBanner",
                      "appearTimeoutMs": 2000,
                      "disappearTimeoutMs": 2000,
                      "expectedNameContains": "saved"
                    }
                  ]
                }
                """;
            var doc = ScenarioJson.Parse(json);
            await ScenarioRunner.RunAsync(doc, options: null, (_, _) => Task.FromResult(harness.Session));

            Assert.Equal(3, harness.GetTreeCount);
        }
        finally
        {
            await harness.WaitServerAsync();
        }
    }

    private static TreeNode WindowTree(params TreeNode[] children) =>
        new()
        {
            ControlType = "Window",
            Name = "Main",
            AutomationId = "Main",
            Enabled = true,
            Visible = true,
            Bounds = new ElementBounds(),
            Children = children,
        };

    private static TreeNode Toast(string name, bool visible, int runtimeId) =>
        new()
        {
            RuntimeId = runtimeId,
            ControlType = "TextBlock",
            Name = name,
            AutomationId = "ToastBanner",
            Enabled = true,
            Visible = visible,
            Bounds = new ElementBounds(),
            Children = [],
        };

    private sealed class SequenceFakeAgentHarness : IAsyncDisposable
    {
        private readonly Task _serverTask;
        private readonly Counter _getTreeCounter;

        private SequenceFakeAgentHarness(GraftSession session, Task serverTask, Counter getTreeCounter, List<string> nonTreeMethods)
        {
            Session = session;
            _serverTask = serverTask;
            _getTreeCounter = getTreeCounter;
            NonTreeMethods = nonTreeMethods;
        }

        public GraftSession Session { get; }

        public int GetTreeCount => _getTreeCounter.Value;

        public List<string> NonTreeMethods { get; }

        public static async Task<SequenceFakeAgentHarness> StartAsync(IReadOnlyList<TreeNode> sequence)
        {
            var pipeName = "graft-transient-" + Guid.NewGuid().ToString("N");
            var counter = new Counter();
            var nonTreeMethods = new List<string>();
            var serverTask = RunServerAsync(pipeName, sequence, counter, nonTreeMethods);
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
                    PollInterval = TimeSpan.FromMilliseconds(15),
                },
            };
            return new SequenceFakeAgentHarness(session, serverTask, counter, nonTreeMethods);
        }

        public Task WaitServerAsync() => _serverTask.WaitAsync(TimeSpan.FromSeconds(5));

        public async ValueTask DisposeAsync()
        {
            await Session.DisposeAsync();
            await WaitServerAsync();
        }

        private static async Task RunServerAsync(string pipeName, IReadOnlyList<TreeNode> sequence, Counter counter, List<string> nonTreeMethods)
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
                        var index = Math.Min(counter.Increment() - 1, sequence.Count - 1);
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = request.Id,
                                Ok = true,
                                Result = JsonSerializer.SerializeToElement(new GetTreeResult { Root = sequence[index] }, JsonMessageCodec.Options),
                            }
                        );
                        continue;
                    }

                    nonTreeMethods.Add(request.Method);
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

        private sealed class Counter
        {
            private int _value;

            public int Value => Volatile.Read(ref _value);

            public int Increment() => Interlocked.Increment(ref _value);
        }
    }
}
