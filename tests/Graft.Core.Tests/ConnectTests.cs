using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Tree;
using Graft.Protocol;
using Graft.Protocol.Messages;
using Graft.TestSupport;

namespace Graft.Core.Tests;

public sealed class ConnectTests : IDisposable
{
    private const string Token = "secret";

    private readonly string _pipeName = "graft-core-" + Guid.NewGuid().ToString("N");

    public ConnectTests()
    {
        ClearGraftEnvironment();
        Agent.Stop();
        Agent.Reset();
    }

    public void Dispose()
    {
        Agent.Stop();
        Agent.Reset();
        ClearGraftEnvironment();
    }

    /// <summary>
    /// ConnectAsync handshakes and getTree returns the fake tree root.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started with FakeTreeProvider
    ///
    /// Steps:
    /// - Application.ConnectAsync then GetTreeAsync
    ///
    /// Expected:
    /// - Root AutomationId is SampleButton
    /// </remarks>
    [Fact]
    public async Task Connect_ThenGetTree_ReturnsFakeRoot()
    {
        Agent.Use(new AgentBackend { TreeProvider = new FakeTreeProvider() });
        StartAgent();

        await using var connection = await Application.ConnectAsync(_pipeName, Token, TimeSpan.FromSeconds(5));
        var tree = await connection.GetTreeAsync();

        Assert.Equal("SampleButton", tree.Root.AutomationId);
        Assert.Equal("Click Me", tree.Root.Name);
    }

    /// <summary>
    /// ConnectAsync with a wrong token throws handshake.rejected.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started with token "secret"
    ///
    /// Steps:
    /// - ConnectAsync with token "wrong"
    ///
    /// Expected:
    /// - GraftException with handshake.rejected
    /// </remarks>
    [Fact]
    public async Task Connect_WithWrongToken_ThrowsHandshakeRejected()
    {
        StartAgent();

        var ex = await Assert.ThrowsAsync<GraftException>(() => Application.ConnectAsync(_pipeName, "wrong", TimeSpan.FromSeconds(5)));
        Assert.Equal(GraftErrorCodes.HandshakeRejected, ex.Code);
    }

    /// <summary>
    /// invoke after Connect dispatches to the registered invoker.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake IElementInvoker registered; Agent started
    ///
    /// Steps:
    /// - ConnectAsync then InvokeAsync(SampleButton)
    ///
    /// Expected:
    /// - Fake received automationId SampleButton
    /// </remarks>
    [Fact]
    public async Task Connect_ThenInvoke_CallsFakeInvoker()
    {
        var fake = new FakeElementInvoker();
        Agent.Use(new AgentBackend { ElementInvoker = fake });
        StartAgent();

        await using var connection = await Application.ConnectAsync(_pipeName, Token, TimeSpan.FromSeconds(5));
        await connection.InvokeAsync("SampleButton");

        Assert.Equal("SampleButton", fake.LastAutomationId);
    }

    /// <summary>
    /// setValue after Connect dispatches to the registered value setter.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake IElementValueSetter registered; Agent started
    ///
    /// Steps:
    /// - ConnectAsync then SetValueAsync(SampleTextBox, hello)
    ///
    /// Expected:
    /// - Fake received automationId SampleTextBox and value hello
    /// </remarks>
    [Fact]
    public async Task Connect_ThenSetValue_CallsFakeValueSetter()
    {
        var fake = new FakeElementValueSetter();
        Agent.Use(new AgentBackend { ElementValueSetter = fake });
        StartAgent();

        await using var connection = await Application.ConnectAsync(_pipeName, Token, TimeSpan.FromSeconds(5));
        await connection.SetValueAsync("SampleTextBox", "hello");

        Assert.Equal("SampleTextBox", fake.LastAutomationId);
        Assert.Equal("hello", fake.LastValue);
    }

    /// <summary>
    /// Concurrent RPCs on one connection are serialized and each receives its own response.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started with a tree provider and a fake invoker
    ///
    /// Steps:
    /// - Fire 40 getTree / invoke calls concurrently on a single AgentConnection without awaiting in between
    ///
    /// Expected:
    /// - Every call completes without a protocol error
    /// - Every getTree returns the fake root; the invoker saw every automation id
    /// </remarks>
    [Fact]
    public async Task ConcurrentCalls_OnOneConnection_DoNotCorruptFrames()
    {
        var invoker = new RecordingElementInvoker();
        Agent.Use(new AgentBackend { TreeProvider = new FakeTreeProvider(), ElementInvoker = invoker });
        StartAgent();

        await using var connection = await Application.ConnectAsync(_pipeName, Token, TimeSpan.FromSeconds(5));

        var trees = Enumerable.Range(0, 20).Select(_ => connection.GetTreeAsync()).ToArray();
        var invokes = Enumerable.Range(0, 20).Select(i => connection.InvokeAsync("Button" + i)).ToArray();
        var results = await Task.WhenAll(trees).WaitAsync(TimeSpan.FromSeconds(30));
        await Task.WhenAll(invokes).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.All(results, tree => Assert.Equal("SampleButton", tree.Root.AutomationId));
        Assert.Equal(Enumerable.Range(0, 20).Select(i => "Button" + i).Order(), invoker.Seen.Order());
    }

    /// <summary>
    /// Default GetTreeAsync requests depth 50 and 4000 nodes, and explicit depth 100 round-trips cleanly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording IUiTreeProvider returning a chain matching options.MaxDepth
    /// - Agent started on a test pipe
    ///
    /// Steps:
    /// - Check AgentConnection.DefaultTreeDepth and DefaultTreeMaxNodes
    /// - Call GetTreeAsync() with defaults, then GetTreeAsync(100, 4000)
    ///
    /// Expected:
    /// - Default constants are 50 and 4000
    /// - Default GetTreeAsync sends (50, 4000) and returns the depth-50 leaf
    /// - Explicit depth 100 round-trips without JsonException and returns the depth-100 leaf
    /// </remarks>
    [Fact]
    public async Task Connect_ThenGetTree_UsesDefault50And4000AndRoundTripsDepth100()
    {
        Assert.Equal(50, AgentConnection.DefaultTreeDepth);
        Assert.Equal(4000, AgentConnection.DefaultTreeMaxNodes);

        var provider = new RecordingDeepTreeProvider();
        Agent.Use(new AgentBackend { TreeProvider = provider });
        StartAgent();

        await using var connection = await Application.ConnectAsync(_pipeName, Token, TimeSpan.FromSeconds(5));

        var defaultTree = await connection.GetTreeAsync();
        Assert.NotNull(provider.LastOptions);
        Assert.Equal(50, provider.LastOptions.MaxDepth);
        Assert.Equal(4000, provider.LastOptions.MaxNodes);
        Assert.Equal((50, "Depth50Leaf"), WalkToDeepestLeaf(defaultTree.Root));

        var deepTree = await connection.GetTreeAsync(depth: 100, maxNodes: 4000);
        Assert.Equal(100, provider.LastOptions.MaxDepth);
        Assert.Equal(4000, provider.LastOptions.MaxNodes);
        Assert.Equal((100, "Depth100Leaf"), WalkToDeepestLeaf(deepTree.Root));
    }

    private void StartAgent()
    {
        Environment.SetEnvironmentVariable(GraftEnvironment.Enable, "1");
        Environment.SetEnvironmentVariable(GraftEnvironment.PipeName, _pipeName);
        Environment.SetEnvironmentVariable(GraftEnvironment.ConnectToken, Token);
        Agent.Start();
    }

    private static void ClearGraftEnvironment()
    {
        Environment.SetEnvironmentVariable(GraftEnvironment.Enable, null);
        Environment.SetEnvironmentVariable(GraftEnvironment.PipeName, null);
        Environment.SetEnvironmentVariable(GraftEnvironment.ConnectToken, null);
    }

    private sealed class RecordingElementInvoker : IElementInvoker
    {
        private readonly System.Collections.Concurrent.ConcurrentBag<string> _seen = new();

        public IEnumerable<string> Seen => _seen;

        public void Invoke(ElementSelector selector) => _seen.Add(selector.AutomationId ?? string.Empty);

        public void BeginInvoke(ElementSelector selector) => Invoke(selector);

        public void RightClick(ElementSelector selector) => Invoke(selector);

        public void DoubleClick(ElementSelector selector) => Invoke(selector);

        public void Hover(ElementSelector selector) => Invoke(selector);

        public void Drag(ElementSelector from, ElementSelector to) => Invoke(from);

        public void ClickAt(ElementSelector selector, double offsetX, double offsetY) => Invoke(selector);

        public void Wheel(ElementSelector selector, int delta) => Invoke(selector);

        public void MoveHuman(ElementSelector selector, HumanMouseMotion motion) => Invoke(selector);

        public void ClickHuman(ElementSelector selector, HumanMouseMotion motion, string button, int pressMs) => Invoke(selector);

        public void DoubleClickHuman(ElementSelector selector, HumanMouseMotion motion, int pressMs, int intervalMs) => Invoke(selector);

        public void DragHuman(ElementSelector from, ElementSelector to, HumanMouseMotion motion, int moveDurationMs, int holdMs) => Invoke(from);

        public void WheelHuman(ElementSelector selector, int delta, int steps, int intervalMs, int moveDurationMs) => Invoke(selector);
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

    private sealed class RecordingDeepTreeProvider : IUiTreeProvider
    {
        public GetTreeOptions? LastOptions { get; private set; }

        public GetTreeResult GetTree(GetTreeOptions options)
        {
            LastOptions = options;
            var current = new TreeNode
            {
                ControlType = "Button",
                Name = $"Leaf {options.MaxDepth}",
                AutomationId = $"Depth{options.MaxDepth}Leaf",
                Bounds = new ElementBounds(),
                Children = [],
            };

            for (var level = options.MaxDepth - 1; level >= 0; level--)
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

            return new GetTreeResult { Root = current, Truncated = false };
        }
    }
}
