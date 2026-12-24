using System.Text.Json;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Windows;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Tests;

/// <summary>
/// Pipe dispatch and default interface tests for <see cref="ProtocolMethods.ActivateWindow"/>.
/// </summary>
public sealed class WindowActivationDispatchTests : IDisposable
{
    private readonly string _pipeName = "graft-activate-win-" + Guid.NewGuid().ToString("N");

    public WindowActivationDispatchTests()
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
    /// activateWindow forwards omitted params as null and explicit windowId values to IWindowCatalog.ActivateWindow.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording IWindowCatalog registered on AgentBackend
    /// - Agent started and handshaken over named pipe
    ///
    /// Steps:
    /// - Send activateWindow with null params, empty object params, and {"windowId": 2}
    ///
    /// Expected:
    /// - All three requests return ok=true with result omitted
    /// - Catalog records [null, null, 2]
    /// </remarks>
    [Fact]
    public async Task ActivateWindow_OmittedAndExplicitWindowId_ForwardsToCatalog()
    {
        var catalog = new RecordingWindowCatalog();
        Agent.Use(new AgentBackend { WindowCatalog = catalog });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var omitted = await PipeTestClient.SendAsync(client, Request(null, "2"));
        Assert.True(omitted.Ok, omitted.Error?.Message);
        Assert.Null(omitted.Result);

        using var emptyObj = JsonDocument.Parse("{}");
        var empty = await PipeTestClient.SendAsync(client, Request(emptyObj.RootElement.Clone(), "3"));
        Assert.True(empty.Ok, empty.Error?.Message);
        Assert.Null(empty.Result);

        using var explicitId = JsonDocument.Parse("""{"windowId":2}""");
        var withId = await PipeTestClient.SendAsync(client, Request(explicitId.RootElement.Clone(), "4"));
        Assert.True(withId.Ok, withId.Error?.Message);
        Assert.Null(withId.Result);

        Assert.Equal([null, null, 2], catalog.ActivatedIds);
    }

    /// <summary>
    /// activateWindow rejects non-integer windowId values and non-object params with selector.invalid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording IWindowCatalog registered on AgentBackend
    /// - InlineData covers string windowId, fractional number windowId, boolean windowId, and array params
    ///
    /// Steps:
    /// - Handshake then send activateWindow with each invalid payload
    ///
    /// Expected:
    /// - Response ok=false with error code selector.invalid
    /// - IWindowCatalog.ActivateWindow is never called
    /// </remarks>
    [Theory]
    [InlineData("""{"windowId":"2"}""")]
    [InlineData("""{"windowId":1.5}""")]
    [InlineData("""{"windowId":true}""")]
    [InlineData("""[1,2]""")]
    public async Task ActivateWindow_InvalidParams_ReturnsSelectorInvalid(string json)
    {
        var catalog = new RecordingWindowCatalog();
        Agent.Use(new AgentBackend { WindowCatalog = catalog });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.SelectorInvalid, response.Error?.Code);
        Assert.Empty(catalog.ActivatedIds);
    }

    /// <summary>
    /// activateWindow returns action.failed when no IWindowCatalog is registered.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started with no WindowCatalog registered
    ///
    /// Steps:
    /// - Handshake then send activateWindow
    ///
    /// Expected:
    /// - Response ok=false with error code action.failed
    /// </remarks>
    [Fact]
    public async Task ActivateWindow_WithoutWindowCatalog_ReturnsActionFailed()
    {
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, Request(null, "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// activateWindow maps ElementResolveException(window.notFound) from IWindowCatalog onto the wire error.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - IWindowCatalog whose ActivateWindow throws ElementResolveException(GraftErrorCodes.WindowNotFound, ...)
    ///
    /// Steps:
    /// - Handshake then send activateWindow with {"windowId":99}
    ///
    /// Expected:
    /// - Response ok=false with error code window.notFound
    /// </remarks>
    [Fact]
    public async Task ActivateWindow_UnknownOrClosedWindow_ReturnsWindowNotFound()
    {
        var catalog = new RecordingWindowCatalog
        {
            ThrowOnActivate = new ElementResolveException(GraftErrorCodes.WindowNotFound, "Window 99 missing."),
        };
        Agent.Use(new AgentBackend { WindowCatalog = catalog });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse("""{"windowId":99}""");
        var response = await PipeTestClient.SendAsync(client, Request(doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.WindowNotFound, response.Error?.Code);
    }

    /// <summary>
    /// IWindowCatalog default ActivateWindow throws ElementActionException(action.failed) and maps to action.failed over the pipe.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal IWindowCatalog implementation that does not override ActivateWindow
    ///
    /// Steps:
    /// - Call ActivateWindow directly through IWindowCatalog
    /// - Register the catalog on AgentBackend and send activateWindow over the named pipe
    ///
    /// Expected:
    /// - Direct call throws ElementActionException with code action.failed
    /// - Pipe response has ok=false and error code action.failed
    /// </remarks>
    [Fact]
    public async Task ActivateWindow_DefaultInterfaceImplementation_ThrowsAndMapsToActionFailed()
    {
        IWindowCatalog minimal = new MinimalWindowCatalog();
        var directEx = Assert.Throws<ElementActionException>(() => minimal.ActivateWindow(null));
        Assert.Equal(GraftErrorCodes.ActionFailed, directEx.Code);

        Agent.Use(new AgentBackend { WindowCatalog = minimal });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, Request(null, "2"));
        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    private static RequestMessage Request(JsonElement? parameters, string id) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Method = ProtocolMethods.ActivateWindow,
            Params = parameters,
        };

    private sealed class RecordingWindowCatalog : IWindowCatalog
    {
        public List<int?> ActivatedIds { get; } = [];

        public Exception? ThrowOnActivate { get; init; }

        public ListWindowsResult ListWindows() => new() { Windows = [] };

        public void SwitchWindow(int windowId) { }

        public void ActivateWindow(int? windowId = null)
        {
            if (ThrowOnActivate is not null)
            {
                throw ThrowOnActivate;
            }

            ActivatedIds.Add(windowId);
        }

        public void ResizeWindow(int? windowId, double width, double height) { }

        public void MoveWindow(int? windowId, double left, double top) { }

        public void SetWindowState(int? windowId, string state) { }
    }

    private sealed class MinimalWindowCatalog : IWindowCatalog
    {
        public ListWindowsResult ListWindows() => new() { Windows = [] };

        public void SwitchWindow(int windowId) { }

        public void ResizeWindow(int? windowId, double width, double height) { }

        public void MoveWindow(int? windowId, double left, double top) { }

        public void SetWindowState(int? windowId, string state) { }
    }
}
