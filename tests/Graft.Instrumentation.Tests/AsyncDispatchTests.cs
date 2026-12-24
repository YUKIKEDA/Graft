using System.Text.Json;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Tree;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using Graft.TestSupport;

namespace Graft.Instrumentation.Tests;

/// <summary>
/// Verifies that <c>AgentPipeServer</c> awaits async <c>getTree</c>, <c>invoke</c>, and <c>setValue</c>
/// providers while keeping default sync-delegating implementations source-compatible.
/// </summary>
public sealed class AsyncDispatchTests : IDisposable
{
    private readonly string _pipeName = "graft-async-" + Guid.NewGuid().ToString("N");

    public AsyncDispatchTests()
    {
        PipeTestClient.ClearEnvironment();
        Agent.Stop();
        Agent.Reset();
    }

    public void Dispose()
    {
        Agent.Stop();
        Agent.Reset();
        PipeTestClient.ClearEnvironment();
    }

    /// <summary>
    /// AgentPipeServer awaits GetTreeAsync, InvokeAsync, and SetValueAsync without calling sync fallbacks.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent is started with async-overriding tree provider, invoker, and value setter
    ///
    /// Steps:
    /// - Handshake over the named pipe
    /// - Send getTree, invoke, and setValue requests
    ///
    /// Expected:
    /// - All three requests succeed
    /// - Each async method was awaited and received the expected arguments; sync methods were not called
    /// </remarks>
    [Fact]
    public async Task PipeServer_AwaitsAsyncTreeInvokeAndSetValue()
    {
        var treeProvider = new AsyncOnlyTreeProvider();
        var invoker = new AsyncOnlyInvoker();
        var setter = new AsyncOnlyValueSetter();

        Agent.Use(
            new AgentBackend
            {
                TreeProvider = treeProvider,
                ElementInvoker = invoker,
                ElementValueSetter = setter,
            }
        );
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var treeResponse = await PipeTestClient.SendAsync(
            client,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = "1",
                Method = ProtocolMethods.GetTree,
            }
        );
        Assert.True(treeResponse.Ok);
        var treeResult = treeResponse.Result!.Value.Deserialize<GetTreeResult>(JsonMessageCodec.Options);
        Assert.Equal("AsyncRoot", treeResult?.Root.AutomationId);
        Assert.True(treeProvider.AsyncCalled);

        var invokeResponse = await PipeTestClient.SendAsync(
            client,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = "2",
                Method = ProtocolMethods.Invoke,
                Params = JsonMessageCodec.SerializeParams(new ElementTargetParams { AutomationId = "web-btn" }),
            }
        );
        Assert.True(invokeResponse.Ok);
        Assert.Equal("web-btn", invoker.LastSelector?.AutomationId);

        var setValueResponse = await PipeTestClient.SendAsync(
            client,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = "3",
                Method = ProtocolMethods.SetValue,
                Params = JsonMessageCodec.SerializeParams(new SetValueParams { AutomationId = "web-input", Value = "hello" }),
            }
        );
        Assert.True(setValueResponse.Ok);
        Assert.Equal("web-input", setter.LastSelector?.AutomationId);
        Assert.Equal("hello", setter.LastValue);
    }

    /// <summary>
    /// Default interface methods on IUiTreeProvider, IElementInvoker, and IElementValueSetter delegate to sync methods.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sync-only implementations of IUiTreeProvider, IElementInvoker, and IElementValueSetter
    ///
    /// Steps:
    /// - Call GetTreeAsync, InvokeAsync, and SetValueAsync through the interfaces
    ///
    /// Expected:
    /// - Each default async method delegates to its corresponding synchronous method
    /// </remarks>
    [Fact]
    public async Task DefaultAsyncInterfaceMethods_DelegateToSyncImplementations()
    {
        var syncTree = new SyncOnlyTreeProvider();
        var syncInvoker = new SyncOnlyInvoker();
        var syncSetter = new SyncOnlyValueSetter();

        IUiTreeProvider treeIface = syncTree;
        IElementInvoker invokerIface = syncInvoker;
        IElementValueSetter setterIface = syncSetter;

        var result = await treeIface.GetTreeAsync(new GetTreeOptions());
        await invokerIface.InvokeAsync(new ElementSelector { AutomationId = "sync-btn" });
        await setterIface.SetValueAsync(new ElementSelector { AutomationId = "sync-input" }, "abc");

        Assert.Equal("SyncRoot", result.Root.AutomationId);
        Assert.Equal("sync-btn", syncInvoker.LastAutomationId);
        Assert.Equal(("sync-input", "abc"), syncSetter.LastCall);
    }

    /// <summary>
    /// Default extended Drag and DragHuman interface methods delegate plain left element-to-element drags and reject extended options on legacy doubles.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Legacy IElementInvoker implementation (FakeElementInvoker) that does not override extended Drag or DragHuman
    ///
    /// Steps:
    /// - Call IElementInvoker.Drag and DragHuman with plain left element-to-element DragActionOptions.Default
    /// - Call IElementInvoker.Drag and DragHuman with same-element (to=null), right button, modifiers, and explicit FromPoint
    ///
    /// Expected:
    /// - Plain left element-to-element calls delegate to the legacy 2-arg Drag and 5-arg DragHuman methods
    /// - Extended calls throw ElementActionException with GraftErrorCodes.ActionFailed
    /// </remarks>
    [Fact]
    public void DefaultDragInterfaceMethods_DelegatePlainLeftAndRejectExtendedOptions()
    {
        var legacy = new FakeElementInvoker();
        IElementInvoker iface = legacy;
        var from = new ElementSelector { AutomationId = "Src" };
        var to = new ElementSelector { AutomationId = "Dst" };
        var motion = new HumanMouseMotion(DurationMs: 50);

        iface.Drag(from, to, DragActionOptions.Default);
        Assert.Equal("Src", legacy.LastAutomationId);

        iface.DragHuman(from, to, motion, moveDurationMs: 0, holdMs: 30, DragActionOptions.Default);
        Assert.Equal("Src", legacy.LastAutomationId);

        var extendedCases = new (ElementSelector? To, DragActionOptions Options)[]
        {
            (null, DragActionOptions.Default),
            (to, new DragActionOptions(Button: MouseButtons.Right)),
            (to, new DragActionOptions(Modifiers: ["Control"])),
            (to, new DragActionOptions(FromPoint: new DragPointSpec(5, 5, DragPointOrigins.Center))),
            (to, new DragActionOptions(ToPoint: new DragPointSpec(0.5, 0.5, DragPointOrigins.Ratio))),
        };

        foreach (var (dest, opts) in extendedCases)
        {
            var dragEx = Assert.Throws<ElementActionException>(() => iface.Drag(from, dest, opts));
            Assert.Equal(GraftErrorCodes.ActionFailed, dragEx.Code);

            var dragHumanEx = Assert.Throws<ElementActionException>(() => iface.DragHuman(from, dest, motion, 0, 30, opts));
            Assert.Equal(GraftErrorCodes.ActionFailed, dragHumanEx.Code);
        }
    }

    private sealed class AsyncOnlyTreeProvider : IUiTreeProvider
    {
        public bool AsyncCalled { get; private set; }

        public GetTreeResult GetTree(GetTreeOptions options) => throw new InvalidOperationException("Sync GetTree should not be called.");

        public async Task<GetTreeResult> GetTreeAsync(GetTreeOptions options, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            AsyncCalled = true;
            return new GetTreeResult
            {
                Root = new TreeNode
                {
                    RuntimeId = 1,
                    ControlType = "Window",
                    Name = "AsyncWindow",
                    AutomationId = "AsyncRoot",
                    Bounds = new ElementBounds(),
                    Enabled = true,
                    Visible = true,
                    Focused = false,
                    Children = [],
                },
                Truncated = false,
            };
        }
    }

    private sealed class AsyncOnlyInvoker : IElementInvoker
    {
        public ElementSelector? LastSelector { get; private set; }

        public void Invoke(ElementSelector selector) => throw new InvalidOperationException("Sync Invoke should not be called.");

        public async Task InvokeAsync(ElementSelector selector, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            LastSelector = selector;
        }

        public void BeginInvoke(ElementSelector selector) => throw new NotSupportedException();

        public void RightClick(ElementSelector selector) => throw new NotSupportedException();

        public void DoubleClick(ElementSelector selector) => throw new NotSupportedException();

        public void Hover(ElementSelector selector) => throw new NotSupportedException();

        public void Drag(ElementSelector from, ElementSelector to) => throw new NotSupportedException();

        public void ClickAt(ElementSelector selector, double offsetX, double offsetY) => throw new NotSupportedException();

        public void Wheel(ElementSelector selector, int delta) => throw new NotSupportedException();

        public void MoveHuman(ElementSelector selector, HumanMouseMotion motion) => throw new NotSupportedException();

        public void ClickHuman(ElementSelector selector, HumanMouseMotion motion, string button, int pressMs) => throw new NotSupportedException();

        public void DoubleClickHuman(ElementSelector selector, HumanMouseMotion motion, int pressMs, int intervalMs) =>
            throw new NotSupportedException();

        public void DragHuman(ElementSelector from, ElementSelector to, HumanMouseMotion motion, int moveDurationMs, int holdMs) =>
            throw new NotSupportedException();

        public void WheelHuman(ElementSelector selector, int delta, int steps, int intervalMs, int moveDurationMs) =>
            throw new NotSupportedException();
    }

    private sealed class AsyncOnlyValueSetter : IElementValueSetter
    {
        public ElementSelector? LastSelector { get; private set; }

        public string? LastValue { get; private set; }

        public void SetValue(ElementSelector selector, string value) => throw new InvalidOperationException("Sync SetValue should not be called.");

        public async Task SetValueAsync(ElementSelector selector, string value, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            LastSelector = selector;
            LastValue = value;
        }
    }

    private sealed class SyncOnlyTreeProvider : IUiTreeProvider
    {
        public GetTreeResult GetTree(GetTreeOptions options) =>
            new()
            {
                Root = new TreeNode
                {
                    RuntimeId = 1,
                    ControlType = "Window",
                    Name = "SyncWindow",
                    AutomationId = "SyncRoot",
                    Bounds = new ElementBounds(),
                    Enabled = true,
                    Visible = true,
                    Focused = false,
                    Children = [],
                },
                Truncated = false,
            };
    }

    private sealed class SyncOnlyInvoker : IElementInvoker
    {
        public string? LastAutomationId { get; private set; }

        public void Invoke(ElementSelector selector) => LastAutomationId = selector.AutomationId;

        public void BeginInvoke(ElementSelector selector) => throw new NotSupportedException();

        public void RightClick(ElementSelector selector) => throw new NotSupportedException();

        public void DoubleClick(ElementSelector selector) => throw new NotSupportedException();

        public void Hover(ElementSelector selector) => throw new NotSupportedException();

        public void Drag(ElementSelector from, ElementSelector to) => throw new NotSupportedException();

        public void ClickAt(ElementSelector selector, double offsetX, double offsetY) => throw new NotSupportedException();

        public void Wheel(ElementSelector selector, int delta) => throw new NotSupportedException();

        public void MoveHuman(ElementSelector selector, HumanMouseMotion motion) => throw new NotSupportedException();

        public void ClickHuman(ElementSelector selector, HumanMouseMotion motion, string button, int pressMs) => throw new NotSupportedException();

        public void DoubleClickHuman(ElementSelector selector, HumanMouseMotion motion, int pressMs, int intervalMs) =>
            throw new NotSupportedException();

        public void DragHuman(ElementSelector from, ElementSelector to, HumanMouseMotion motion, int moveDurationMs, int holdMs) =>
            throw new NotSupportedException();

        public void WheelHuman(ElementSelector selector, int delta, int steps, int intervalMs, int moveDurationMs) =>
            throw new NotSupportedException();
    }

    private sealed class SyncOnlyValueSetter : IElementValueSetter
    {
        public (string? AutomationId, string Value) LastCall { get; private set; }

        public void SetValue(ElementSelector selector, string value) => LastCall = (selector.AutomationId, value);
    }
}
