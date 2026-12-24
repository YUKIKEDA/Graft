using System.Text.Json;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Tests;

public sealed class PasteDispatchTests : IDisposable
{
    public PasteDispatchTests()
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
    /// Dispatches paste with default restoreClipboard=true and explicit restoreClipboard=false to IElementPaster.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent is started with a recording IElementPaster
    ///
    /// Steps:
    /// - Send paste with text and omitted restoreClipboard
    /// - Send paste with text=null and restoreClipboard=false
    ///
    /// Expected:
    /// - First call passes text="hello" and restoreClipboard=true
    /// - Second call coerces null text to "" and passes restoreClipboard=false
    /// </remarks>
    [Fact]
    public async Task Paste_ValidParams_DispatchesToElementPaster()
    {
        var recorder = new RecordingPaster();
        Agent.Use(new AgentBackend { ElementPaster = recorder });
        var pipeName = "graft-paste-ok-" + Guid.NewGuid().ToString("N");
        PipeTestClient.Start(pipeName);

        await using var client = await PipeTestClient.ConnectAsync(pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var resp1 = await PipeTestClient.SendAsync(
            client,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = "1",
                Method = ProtocolMethods.Paste,
                Params = JsonDocument.Parse("""{ "automationId": "Box", "text": "hello" }""").RootElement,
            }
        );
        Assert.True(resp1.Ok, resp1.Error?.Message);

        var resp2 = await PipeTestClient.SendAsync(
            client,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = "2",
                Method = ProtocolMethods.Paste,
                Params = JsonDocument.Parse("""{ "automationId": "Box", "text": null, "restoreClipboard": false }""").RootElement,
            }
        );
        Assert.True(resp2.Ok, resp2.Error?.Message);

        Assert.Equal(2, recorder.Calls.Count);
        Assert.Equal(("Box", "hello", true), recorder.Calls[0]);
        Assert.Equal(("Box", string.Empty, false), recorder.Calls[1]);
    }

    /// <summary>
    /// Rejects paste when text is omitted or when no IElementPaster is registered.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent is started without ElementPaster, then restarted with a recording ElementPaster
    ///
    /// Steps:
    /// - Send paste without ElementPaster registered
    /// - Register ElementPaster and send paste with omitted text property
    ///
    /// Expected:
    /// - Unregistered backend returns action.failed
    /// - Omitted text returns selector.invalid
    /// </remarks>
    [Fact]
    public async Task Paste_MissingServiceOrOmittedText_ReturnsExpectedErrors()
    {
        Agent.Use(new AgentBackend());
        var pipeName1 = "graft-paste-nosvc-" + Guid.NewGuid().ToString("N");
        PipeTestClient.Start(pipeName1);

        await using (var client = await PipeTestClient.ConnectAsync(pipeName1))
        {
            Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);
            var missingSvc = await PipeTestClient.SendAsync(
                client,
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = "1",
                    Method = ProtocolMethods.Paste,
                    Params = JsonMessageCodec.SerializeParams(new PasteParams { AutomationId = "Box", Text = "x" }),
                }
            );
            Assert.False(missingSvc.Ok);
            Assert.Equal(GraftErrorCodes.ActionFailed, missingSvc.Error?.Code);
        }

        Agent.Stop();
        Agent.Reset();
        PipeTestClient.ClearEnvironment();

        Agent.Use(new AgentBackend { ElementPaster = new RecordingPaster() });
        var pipeName2 = "graft-paste-notext-" + Guid.NewGuid().ToString("N");
        PipeTestClient.Start(pipeName2);

        await using var client2 = await PipeTestClient.ConnectAsync(pipeName2);
        Assert.True((await PipeTestClient.HandshakeAsync(client2)).Ok);
        var omittedText = await PipeTestClient.SendAsync(
            client2,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = "2",
                Method = ProtocolMethods.Paste,
                Params = JsonDocument.Parse("""{ "automationId": "Box" }""").RootElement,
            }
        );
        Assert.False(omittedText.Ok);
        Assert.Equal(GraftErrorCodes.SelectorInvalid, omittedText.Error?.Code);
    }

    private sealed class RecordingPaster : IElementPaster
    {
        public List<(string? AutomationId, string Text, bool RestoreClipboard)> Calls { get; } = [];

        public void Paste(ElementSelector selector, string text, bool restoreClipboard = true) =>
            Calls.Add((selector.AutomationId, text, restoreClipboard));
    }
}
