using System.Text.Json;
using Graft.Instrumentation;
using Graft.Instrumentation.Tree;
using Graft.Protocol;
using Graft.Protocol.Messages;
using Graft.TestSupport;

namespace Graft.Instrumentation.Tests;

public sealed class InvokeDispatchTests : IDisposable
{
    private readonly string _pipeName = "graft-inv-" + Guid.NewGuid().ToString("N");

    public InvokeDispatchTests()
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
    /// invoke without a registered invoker returns action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started; ElementInvoker is null
    ///
    /// Steps:
    /// - Handshake then invoke
    ///
    /// Expected:
    /// - ok=false with action.failed
    /// </remarks>
    [Fact]
    public async Task Invoke_WithoutInvoker_ReturnsActionFailed()
    {
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, TargetRequest(ProtocolMethods.Invoke, "SampleButton", "2"));
        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// invoke dispatches to the registered invoker with the selector automationId.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake IElementInvoker registered
    ///
    /// Steps:
    /// - Handshake then invoke SampleButton
    ///
    /// Expected:
    /// - ok=true and fake invoker received automationId SampleButton
    /// </remarks>
    [Fact]
    public async Task Invoke_WithFakeInvoker_CallsInvoke()
    {
        var fake = new FakeElementInvoker();
        Agent.Use(new AgentBackend { ElementInvoker = fake });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, TargetRequest(ProtocolMethods.Invoke, "SampleButton", "2"));
        Assert.True(response.Ok, response.Error?.Message);
        Assert.Equal("SampleButton", fake.LastAutomationId);
    }

    /// <summary>
    /// invoke with a name and no automation id reaches the invoker.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake IElementInvoker registered
    ///
    /// Steps:
    /// - Handshake then invoke with params name Save
    ///
    /// Expected:
    /// - ok=true and the fake invoker received name Save
    /// </remarks>
    [Fact]
    public async Task Invoke_WithName_CallsInvoke()
    {
        var fake = new FakeElementInvoker();
        Agent.Use(new AgentBackend { ElementInvoker = fake });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(
            client,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = "9",
                Method = ProtocolMethods.Invoke,
                Params = JsonSerializer.SerializeToElement(new { name = "Save" }),
            }
        );
        Assert.True(response.Ok, response.Error?.Message);
        Assert.Equal("Save", fake.LastName);
        Assert.True(string.IsNullOrEmpty(fake.LastAutomationId));
    }

    /// <summary>
    /// rightClick dispatches to the registered invoker.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake IElementInvoker registered
    ///
    /// Steps:
    /// - Handshake then rightClick
    ///
    /// Expected:
    /// - ok=true and fake received automationId
    /// </remarks>
    [Fact]
    public async Task RightClick_WithFakeInvoker_CallsRightClick()
    {
        var fake = new FakeElementInvoker();
        Agent.Use(new AgentBackend { ElementInvoker = fake });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, TargetRequest(ProtocolMethods.RightClick, "ContextMenuTarget", "3"));
        Assert.True(response.Ok, response.Error?.Message);
        Assert.Equal("ContextMenuTarget", fake.LastAutomationId);
    }

    /// <summary>
    /// invoke maps ElementResolveException codes onto the wire error.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake invoker throws element.notFound
    ///
    /// Steps:
    /// - Handshake then invoke
    ///
    /// Expected:
    /// - ok=false with element.notFound
    /// </remarks>
    [Fact]
    public async Task Invoke_WhenResolverFails_ReturnsElementNotFound()
    {
        Agent.Use(new AgentBackend { ElementInvoker = new FakeElementInvoker(throwCode: GraftErrorCodes.ElementNotFound) });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, TargetRequest(ProtocolMethods.Invoke, "Missing", "2"));
        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ElementNotFound, response.Error?.Code);
    }

    /// <summary>
    /// drag and dragHuman dispatch same-element targets, button, normalized modifiers, and DragPointSpec values to IElementInvoker.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording IElementInvoker overriding extended Drag and DragHuman is registered
    ///
    /// Steps:
    /// - Handshake, send same-element ratio drag with middle button and ["Ctrl", "Shift"], then send element-to-element topLeft dragHuman with right button and ["Alt"]
    ///
    /// Expected:
    /// - Both responses succeed with ok=true
    /// - Invoker receives null To for same-element drag, non-null To for element-to-element drag, normalized modifiers, and exact DragPointSpec coordinates
    /// </remarks>
    [Fact]
    public async Task DragAndDragHuman_ExtendedOptions_DispatchToRecordingInvoker()
    {
        var invoker = new ExtendedDragRecordingInvoker();
        Agent.Use(new AgentBackend { ElementInvoker = invoker });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var dragResp = await PipeTestClient.SendAsync(
            client,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = "2",
                Method = ProtocolMethods.Drag,
                Params = JsonSerializer.SerializeToElement(
                    new
                    {
                        automationId = "Canvas",
                        button = MouseButtons.Middle,
                        modifiers = new[] { "Ctrl", "Shift" },
                        origin = DragPointOrigins.Ratio,
                        fromOffsetX = 0.1,
                        fromOffsetY = 0.2,
                        toOffsetX = 0.9,
                        toOffsetY = 0.8,
                    }
                ),
            }
        );
        Assert.True(dragResp.Ok, dragResp.Error?.Message);
        Assert.Equal("Canvas", invoker.LastDragFrom?.AutomationId);
        Assert.Null(invoker.LastDragTo);
        Assert.Equal(MouseButtons.Middle, invoker.LastDragOptions?.Button);
        Assert.Equal(["Control", "Shift"], invoker.LastDragOptions?.Modifiers);
        Assert.Equal(new Graft.Instrumentation.Actions.DragPointSpec(0.1, 0.2, DragPointOrigins.Ratio), invoker.LastDragOptions?.FromPoint);
        Assert.Equal(new Graft.Instrumentation.Actions.DragPointSpec(0.9, 0.8, DragPointOrigins.Ratio), invoker.LastDragOptions?.ToPoint);

        var dragHumanResp = await PipeTestClient.SendAsync(
            client,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = "3",
                Method = ProtocolMethods.DragHuman,
                Params = JsonSerializer.SerializeToElement(
                    new
                    {
                        automationId = "Src",
                        toAutomationId = "Dst",
                        durationMs = 120,
                        moveDurationMs = 40,
                        holdMs = 20,
                        button = MouseButtons.Right,
                        modifiers = new[] { "alt" },
                        origin = DragPointOrigins.TopLeft,
                        fromOffsetX = 12.0,
                        fromOffsetY = 16.0,
                        toOffsetX = 32.0,
                        toOffsetY = 48.0,
                    }
                ),
            }
        );
        Assert.True(dragHumanResp.Ok, dragHumanResp.Error?.Message);
        Assert.Equal("Src", invoker.LastDragHumanFrom?.AutomationId);
        Assert.Equal("Dst", invoker.LastDragHumanTo?.AutomationId);
        Assert.Equal(MouseButtons.Right, invoker.LastDragHumanOptions?.Button);
        Assert.Equal(["Alt"], invoker.LastDragHumanOptions?.Modifiers);
        Assert.Equal(new Graft.Instrumentation.Actions.DragPointSpec(12.0, 16.0, DragPointOrigins.TopLeft), invoker.LastDragHumanOptions?.FromPoint);
        Assert.Equal(new Graft.Instrumentation.Actions.DragPointSpec(32.0, 48.0, DragPointOrigins.TopLeft), invoker.LastDragHumanOptions?.ToPoint);
    }

    private sealed class ExtendedDragRecordingInvoker : Graft.Instrumentation.Actions.IElementInvoker
    {
        public Graft.Instrumentation.Elements.ElementSelector? LastDragFrom { get; private set; }

        public Graft.Instrumentation.Elements.ElementSelector? LastDragTo { get; private set; }

        public Graft.Instrumentation.Actions.DragActionOptions? LastDragOptions { get; private set; }

        public Graft.Instrumentation.Elements.ElementSelector? LastDragHumanFrom { get; private set; }

        public Graft.Instrumentation.Elements.ElementSelector? LastDragHumanTo { get; private set; }

        public Graft.Instrumentation.Actions.DragActionOptions? LastDragHumanOptions { get; private set; }

        public void Invoke(Graft.Instrumentation.Elements.ElementSelector selector) { }

        public void BeginInvoke(Graft.Instrumentation.Elements.ElementSelector selector) { }

        public void RightClick(Graft.Instrumentation.Elements.ElementSelector selector) { }

        public void DoubleClick(Graft.Instrumentation.Elements.ElementSelector selector) { }

        public void Hover(Graft.Instrumentation.Elements.ElementSelector selector) { }

        public void Drag(Graft.Instrumentation.Elements.ElementSelector from, Graft.Instrumentation.Elements.ElementSelector to) =>
            Drag(from, to, Graft.Instrumentation.Actions.DragActionOptions.Default);

        public void Drag(
            Graft.Instrumentation.Elements.ElementSelector from,
            Graft.Instrumentation.Elements.ElementSelector? to,
            Graft.Instrumentation.Actions.DragActionOptions options
        )
        {
            LastDragFrom = from;
            LastDragTo = to;
            LastDragOptions = options;
        }

        public void ClickAt(Graft.Instrumentation.Elements.ElementSelector selector, double offsetX, double offsetY) { }

        public void Wheel(Graft.Instrumentation.Elements.ElementSelector selector, int delta) { }

        public void MoveHuman(Graft.Instrumentation.Elements.ElementSelector selector, Graft.Instrumentation.Actions.HumanMouseMotion motion) { }

        public void ClickHuman(
            Graft.Instrumentation.Elements.ElementSelector selector,
            Graft.Instrumentation.Actions.HumanMouseMotion motion,
            string button,
            int pressMs
        ) { }

        public void DoubleClickHuman(
            Graft.Instrumentation.Elements.ElementSelector selector,
            Graft.Instrumentation.Actions.HumanMouseMotion motion,
            int pressMs,
            int intervalMs
        ) { }

        public void DragHuman(
            Graft.Instrumentation.Elements.ElementSelector from,
            Graft.Instrumentation.Elements.ElementSelector to,
            Graft.Instrumentation.Actions.HumanMouseMotion motion,
            int moveDurationMs,
            int holdMs
        ) => DragHuman(from, to, motion, moveDurationMs, holdMs, Graft.Instrumentation.Actions.DragActionOptions.Default);

        public void DragHuman(
            Graft.Instrumentation.Elements.ElementSelector from,
            Graft.Instrumentation.Elements.ElementSelector? to,
            Graft.Instrumentation.Actions.HumanMouseMotion motion,
            int moveDurationMs,
            int holdMs,
            Graft.Instrumentation.Actions.DragActionOptions options
        )
        {
            LastDragHumanFrom = from;
            LastDragHumanTo = to;
            LastDragHumanOptions = options;
        }

        public void WheelHuman(Graft.Instrumentation.Elements.ElementSelector selector, int delta, int steps, int intervalMs, int moveDurationMs) { }
    }

    private static RequestMessage TargetRequest(string method, string automationId, string id) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Method = method,
            Params = JsonSerializer.SerializeToElement(new { automationId }),
        };
}
