using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Windows;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Tests;

/// <summary>
/// Dispatch and error-mapping tests for the <c>shutdown</c> wire method.
/// </summary>
public sealed class ShutdownDispatchTests : IDisposable
{
    private readonly string _pipeName = "graft-shutdown-" + Guid.NewGuid().ToString("N");

    public ShutdownDispatchTests()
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
    /// shutdown dispatches to WindowCatalog.RequestShutdown and returns an empty ok response.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started with a fake IWindowCatalog recording RequestShutdown calls
    ///
    /// Steps:
    /// - Connect, handshake, and send a shutdown request with no params
    ///
    /// Expected:
    /// - Response has ok=true and Result is null
    /// - Fake window catalog recorded exactly one RequestShutdown call
    /// </remarks>
    [Fact]
    public async Task Shutdown_WithWindowCatalog_CallsRequestShutdownAndReturnsEmptyOk()
    {
        var fake = new RecordingWindowCatalog();
        Agent.Use(new AgentBackend { WindowCatalog = fake });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, ShutdownRequest());

        Assert.True(response.Ok, response.Error?.Message);
        Assert.Null(response.Result);
        Assert.Equal(1, fake.ShutdownCalls);
    }

    /// <summary>
    /// shutdown returns action.failed when no WindowCatalog is registered.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started with no WindowCatalog
    ///
    /// Steps:
    /// - Connect, handshake, and send a shutdown request
    ///
    /// Expected:
    /// - Response has ok=false with Error.Code action.failed
    /// </remarks>
    [Fact]
    public async Task Shutdown_WithoutWindowCatalog_ReturnsActionFailed()
    {
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, ShutdownRequest());

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// Default IWindowCatalog.RequestShutdown implementation throws ElementActionException and maps to action.failed over the pipe.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started with an IWindowCatalog test double that does not override RequestShutdown
    ///
    /// Steps:
    /// - Call RequestShutdown directly through the IWindowCatalog interface
    /// - Send a shutdown request over the named pipe
    ///
    /// Expected:
    /// - Direct call throws ElementActionException with code action.failed
    /// - Pipe response has ok=false with Error.Code action.failed
    /// </remarks>
    [Fact]
    public async Task Shutdown_DefaultInterfaceMethod_ThrowsAndReturnsActionFailed()
    {
        IWindowCatalog legacy = new LegacyWindowCatalog();
        var directEx = Assert.Throws<ElementActionException>(() => legacy.RequestShutdown());
        Assert.Equal(GraftErrorCodes.ActionFailed, directEx.Code);

        Agent.Use(new AgentBackend { WindowCatalog = legacy });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, ShutdownRequest());

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// shutdown maps any handler exception to action.failed via MapAllFailed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started with a window catalog whose RequestShutdown throws InvalidOperationException or ElementResolveException(window.notFound)
    ///
    /// Steps:
    /// - Connect, handshake, and send a shutdown request for each exception type
    ///
    /// Expected:
    /// - Both responses have ok=false with Error.Code action.failed and preserve the exception message
    /// </remarks>
    [Theory]
    [InlineData("invalidOp")]
    [InlineData("windowNotFound")]
    public async Task Shutdown_HandlerThrows_MapsAllExceptionsToActionFailed(string failureKind)
    {
        Exception toThrow = failureKind switch
        {
            "invalidOp" => new InvalidOperationException("dispatcher unavailable"),
            "windowNotFound" => new ElementResolveException(GraftErrorCodes.WindowNotFound, "window gone"),
            _ => throw new ArgumentOutOfRangeException(nameof(failureKind)),
        };

        Agent.Use(new AgentBackend { WindowCatalog = new ThrowingWindowCatalog(toThrow) });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, ShutdownRequest());

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
        Assert.Contains(toThrow.Message, response.Error?.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Agent.Stop cancels highlight cleanup in HandleConnectionAsync finally via Agent.ShutdownToken instead of deadlocking for 5 seconds.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started with a fake IElementHighlighter whose first ClearHighlight call blocks until Agent.ShutdownToken is canceled
    ///
    /// Steps:
    /// - Connect, handshake, and close the client pipe so HandleConnectionAsync enters finally
    /// - Wait until ClearHighlight is entered on the pipe thread, then call Agent.Stop()
    ///
    /// Expected:
    /// - Agent.ShutdownToken is cancelable inside HandleConnectionAsync finally and unblocks promptly when Agent.Stop runs
    /// - Agent.Stop completes well under the 5-second pipe loop wait timeout
    /// </remarks>
    [Fact]
    public async Task AgentStop_DuringDisconnectHighlightCleanup_UnblocksPromptlyViaShutdownToken()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observedCancelableToken = false;
        var observedCanceled = false;
        var highlighter = new ShutdownTokenAwareHighlighter(() =>
        {
            var token = Agent.ShutdownToken;
            if (!token.CanBeCanceled)
            {
                return;
            }

            observedCancelableToken = true;
            entered.TrySetResult();
            observedCanceled = token.WaitHandle.WaitOne(TimeSpan.FromSeconds(4));
        });

        Agent.Use(new AgentBackend { ElementHighlighter = highlighter });
        PipeTestClient.Start(_pipeName);

        await using (var client = await PipeTestClient.ConnectAsync(_pipeName))
        {
            Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);
        }

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await Task.Run(Agent.Stop).WaitAsync(TimeSpan.FromSeconds(3));
        sw.Stop();

        Assert.True(observedCancelableToken);
        Assert.True(observedCanceled);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"Agent.Stop blocked for {sw.Elapsed}.");
    }

    private static RequestMessage ShutdownRequest() =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = "2",
            Method = ProtocolMethods.Shutdown,
        };

    private sealed class ShutdownTokenAwareHighlighter(Action onClear) : IElementHighlighter
    {
        public void Highlight(ElementSelector selector, int? durationMs, string? label, string? color) { }

        public void ClearHighlight() => onClear();
    }

    private sealed class RecordingWindowCatalog : IWindowCatalog
    {
        public int ShutdownCalls { get; private set; }

        public ListWindowsResult ListWindows() => new() { Windows = [] };

        public void SwitchWindow(int windowId) { }

        public void ResizeWindow(int? windowId, double width, double height) { }

        public void MoveWindow(int? windowId, double left, double top) { }

        public void SetWindowState(int? windowId, string state) { }

        public void RequestShutdown() => ShutdownCalls++;
    }

    private sealed class LegacyWindowCatalog : IWindowCatalog
    {
        public ListWindowsResult ListWindows() => new() { Windows = [] };

        public void SwitchWindow(int windowId) { }

        public void ResizeWindow(int? windowId, double width, double height) { }

        public void MoveWindow(int? windowId, double left, double top) { }

        public void SetWindowState(int? windowId, string state) { }
    }

    private sealed class ThrowingWindowCatalog(Exception exception) : IWindowCatalog
    {
        public ListWindowsResult ListWindows() => new() { Windows = [] };

        public void SwitchWindow(int windowId) { }

        public void ResizeWindow(int? windowId, double width, double height) { }

        public void MoveWindow(int? windowId, double left, double top) { }

        public void SetWindowState(int? windowId, string state) { }

        public void RequestShutdown() => throw exception;
    }
}
