using System.Reflection;
using System.Text.Json;
using Graft.Instrumentation;
using Graft.Instrumentation.Tree;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Tests;

public sealed class WireParamsDispatchTests : IDisposable
{
    private const string Missing = "missing";
    private const string WrongType = "wrong-type";

    private static readonly JsonDocument WrongTypeDocument = JsonDocument.Parse(
        """
        {
          "automationId": 1,
          "token": 1,
          "path": 1,
          "value": 1,
          "text": 1,
          "restoreClipboard": "b",
          "keys": 1,
          "toAutomationId": 1,
          "columnKey": 1,
          "key": 1,
          "result": 1,
          "offsetX": "x",
          "offsetY": "y",
          "delta": "d",
          "delayMs": "d",
          "durationMs": "d",
          "steps": "s",
          "intervalMs": "i",
          "pressMs": "p",
          "holdMs": "h",
          "moveDurationMs": "m",
          "easing": 1,
          "button": 1,
          "origin": 1,
          "modifiers": 1,
          "fromOffsetX": "x",
          "fromOffsetY": "y",
          "toOffsetX": "x",
          "toOffsetY": "y",
          "curvature": "c",
          "stableFrames": "f",
          "frameIntervalMs": "f",
          "timeoutMs": "t",
          "checkStability": "b",
          "checkOcclusion": "b",
          "tolerance": "t",
          "label": 1,
          "color": 1,
          "paths": "not-an-array",
          "windowId": "w",
          "width": "w",
          "height": "h",
          "left": "l",
          "top": "t",
          "state": 1,
          "utcTime": 1,
          "deltaMs": "d",
          "row": "r",
          "column": "c",
          "index": "i",
          "indexes": "n",
          "depth": "d",
          "maxNodes": "m"
        }
        """
    );

    /// <summary>
    /// Expected error code for omitted params and for a wrong JSON type. Null means the call succeeds.
    /// </summary>
    /// <remarks>
    /// handshake swallows a bad payload and rejects with handshake.rejected. listWindows and the arm-cancel methods do not read params.
    /// Methods whose only target is an optional selector (plus getTree and screenshot) succeed when params are omitted and reject a wrong JSON type.
    /// </remarks>
    private static readonly Dictionary<string, (string? Missing, string? WrongType)> Expected = new(StringComparer.Ordinal)
    {
        [ProtocolMethods.Handshake] = (GraftErrorCodes.HandshakeRejected, GraftErrorCodes.HandshakeRejected),
        [ProtocolMethods.GetTree] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ListWindows] = (null, null),
        [ProtocolMethods.SwitchWindow] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ActivateWindow] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ResizeWindow] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.MoveWindow] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.SetWindowState] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.InvokeOpeningWindow] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.Screenshot] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.Invoke] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.RightClick] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.DoubleClick] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.Hover] = (null, GraftErrorCodes.SelectorInvalid),

        // Omitted params parses as a same-element drag, which the legacy FakeElementInvoker default interface method rejects with action.failed.
        [ProtocolMethods.Drag] = (GraftErrorCodes.ActionFailed, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ClickAt] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.Wheel] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.MoveHuman] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ClickHuman] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.DoubleClickHuman] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.DragHuman] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.WheelHuman] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.WaitForStable] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.Highlight] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ClearHighlight] = (null, null),
        [ProtocolMethods.DropFiles] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.SetValue] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.Toggle] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.SendKeys] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.TypeHuman] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.PressKeys] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.Paste] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ScrollIntoView] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.Select] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.SelectMany] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.SelectMenu] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.SelectTree] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.Expand] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.Collapse] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.GetCellText] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.SetCellValue] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.SelectCell] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.SelectRow] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ClickColumnHeader] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.AddRow] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.DeleteSelectedRows] = (null, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ArmOpenFile] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ArmOpenFileCancel] = (null, null),
        [ProtocolMethods.ArmSaveFile] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ArmSaveFileCancel] = (null, null),
        [ProtocolMethods.ArmOpenFolder] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ArmOpenFolderCancel] = (null, null),
        [ProtocolMethods.ArmMessageBox] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.GetLastMessageBox] = (null, null),
        [ProtocolMethods.GetDialogArms] = (null, null),
        [ProtocolMethods.GetDiagnostics] = (null, null),
        [ProtocolMethods.ClearDiagnostics] = (null, null),
        [ProtocolMethods.SetFixedTime] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.AdvanceTime] = (GraftErrorCodes.SelectorInvalid, GraftErrorCodes.SelectorInvalid),
        [ProtocolMethods.ResetClock] = (null, null),
        [ProtocolMethods.Shutdown] = (null, null),
    };

    private readonly string _pipeName = "graft-params-" + Guid.NewGuid().ToString("N");

    public WireParamsDispatchTests()
    {
        PipeTestClient.ClearEnvironment();
        Agent.Stop();
        Agent.Reset();
        RecordingServices.RegisterAll();
        PipeTestClient.Start(_pipeName);
    }

    public void Dispose()
    {
        Agent.Stop();
        Agent.Reset();
        PipeTestClient.ClearEnvironment();
    }

    /// <summary>
    /// Gets every wire method twice: once with params omitted and once with the wrong JSON types.
    /// </summary>
    public static IEnumerable<object[]> Cases()
    {
        foreach (var method in ProtocolMethodNames())
        {
            yield return new object[] { method, Missing };
            yield return new object[] { method, WrongType };
        }
    }

    /// <summary>
    /// Every wire method rejects omitted params or a wrong JSON type with the code in <see cref="Expected"/>, or succeeds when that payload is legal.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A recording fake is registered for every agent service
    /// - Agent started with token secret
    ///
    /// Steps:
    /// - For handshake, send that method as the first request
    /// - For every other method, handshake, then send the method with params omitted or with wrong JSON types
    ///
    /// Expected:
    /// - The response code matches <see cref="Expected"/> for that method and payload
    /// - A method missing from <see cref="Expected"/> fails the row
    /// </remarks>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task BadParams_ReturnsTheExpectedError(string method, string payload)
    {
        Assert.True(Expected.TryGetValue(method, out var expected), $"Add an expected params result for '{method}'.");
        var code = payload == Missing ? expected.Missing : expected.WrongType;
        JsonElement? parameters = payload == WrongType ? WrongTypeDocument.RootElement.Clone() : null;

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        ResponseMessage response;
        if (method == ProtocolMethods.Handshake)
        {
            response = await PipeTestClient.SendAsync(client, Request(method, parameters, "1"));
        }
        else
        {
            Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);
            response = await PipeTestClient.SendAsync(client, Request(method, parameters, "2"));
        }

        if (code is null)
        {
            Assert.True(response.Ok, response.Error?.Message);
            return;
        }

        Assert.False(response.Ok);
        Assert.Equal(code, response.Error?.Code);
    }

    /// <summary>
    /// armMessageBox maps an unknown result name ArgumentException to action.failed rather than selector.invalid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken over named pipe
    ///
    /// Steps:
    /// - Send armMessageBox with params {"result":"Maybe"}
    ///
    /// Expected:
    /// - Response is not ok and Error.Code equals action.failed
    /// </remarks>
    [Fact]
    public async Task ArmMessageBox_InvalidResultName_ReturnsActionFailed()
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var parameters = JsonSerializer.SerializeToElement(new { result = "Maybe" });
        var response = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.ArmMessageBox, parameters, "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// Requests with null or whitespace id or method are rejected with selector.invalid instead of throwing.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken
    ///
    /// Steps:
    /// - Send raw JSON requests with explicit null id, whitespace id, null method, and empty method
    ///
    /// Expected:
    /// - Every response has ok=false, code selector.invalid, and a non-null Id
    /// </remarks>
    [Theory]
    [InlineData("""{"v":1,"id":null,"method":"listWindows"}""", "")]
    [InlineData("""{"v":1,"id":"   ","method":"listWindows"}""", "")]
    [InlineData("""{"v":1,"id":"3","method":null}""", "3")]
    [InlineData("""{"v":1,"id":"4","method":""}""", "4")]
    public async Task NullOrWhitespaceIdOrMethod_ReturnsSelectorInvalid(string rawJson, string expectedId)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        await Graft.Protocol.Framing.FrameIO.WriteAsync(client, System.Text.Encoding.UTF8.GetBytes(rawJson));
        var response = await Graft.Protocol.Framing.JsonMessageCodec.ReadResponseAsync(client);

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.SelectorInvalid, response.Error?.Code);
        Assert.Equal(expectedId, response.Id);
    }

    /// <summary>
    /// Non-object JSON params are rejected with selector.invalid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken
    ///
    /// Steps:
    /// - Send screenshot with a JSON array payload
    ///
    /// Expected:
    /// - Response ok=false with selector.invalid
    /// </remarks>
    [Fact]
    public async Task NonObjectParams_ReturnsSelectorInvalid()
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse("[1, 2, 3]");
        var response = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.Screenshot, doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.SelectorInvalid, response.Error?.Code);
    }

    /// <summary>
    /// Negative indexes and negative row/column values are rejected with selector.invalid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Each case supplies a JSON payload with a negative index, row, or column
    ///
    /// Steps:
    /// - Handshake then send the method with the invalid payload
    ///
    /// Expected:
    /// - Every case returns ok=false with selector.invalid
    /// </remarks>
    [Theory]
    [InlineData(ProtocolMethods.ScrollIntoView, """{"automationId":"List","index":-1}""")]
    [InlineData(ProtocolMethods.Select, """{"automationId":"List","index":-1}""")]
    [InlineData(ProtocolMethods.SelectMany, """{"automationId":"List","indexes":[0,-2]}""")]
    [InlineData(ProtocolMethods.GetCellText, """{"automationId":"Grid","row":-1,"column":0}""")]
    [InlineData(ProtocolMethods.GetCellText, """{"automationId":"Grid","row":0,"column":-1}""")]
    public async Task NegativeIndex_ReturnsSelectorInvalid(string method, string json)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(method, doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.SelectorInvalid, response.Error?.Code);
    }

    /// <summary>
    /// selectMany accepts an empty indexes array to clear multi-selection.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken with recording fakes registered
    ///
    /// Steps:
    /// - Send selectMany with {"automationId":"List","indexes":[]}
    ///
    /// Expected:
    /// - Response has ok=true
    /// </remarks>
    [Fact]
    public async Task SelectMany_EmptyIndexes_Succeeds()
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse("""{"automationId":"List","indexes":[]}""");
        var response = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.SelectMany, doc.RootElement.Clone(), "2"));

        Assert.True(response.Ok, response.Error?.Message);
    }

    /// <summary>
    /// Cell methods reject dual column plus blank columnKey payloads and whitespace-only columnKey values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken with recording fakes registered
    ///
    /// Steps:
    /// - Send getCellText with column and empty/whitespace columnKey, and with whitespace-only columnKey
    ///
    /// Expected:
    /// - Every response has ok=false, code selector.invalid, and the expected validation message
    /// </remarks>
    [Theory]
    [InlineData("""{"automationId":"Grid","row":0,"column":1,"columnKey":""}""", "Exactly one of params.column or params.columnKey is required.")]
    [InlineData("""{"automationId":"Grid","row":0,"column":1,"columnKey":"   "}""", "Exactly one of params.column or params.columnKey is required.")]
    [InlineData("""{"automationId":"Grid","row":0,"columnKey":"   "}""", "params.columnKey must be a non-empty string.")]
    public async Task GetCellText_BlankOrDualColumnKey_ReturnsSelectorInvalid(string json, string expectedMessage)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.GetCellText, doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.SelectorInvalid, response.Error?.Code);
        Assert.Equal(expectedMessage, response.Error?.Message);
    }

    /// <summary>
    /// clickAt rejects JSON numeric overflow literals that deserialize to Infinity.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken with recording fakes registered
    ///
    /// Steps:
    /// - Send clickAt with offsetX/offsetY set to 1e400 or -1e400
    ///
    /// Expected:
    /// - Every response has ok=false and Error.Code equal to action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{"automationId":"Btn","offsetX":1e400,"offsetY":0}""")]
    [InlineData("""{"automationId":"Btn","offsetX":-1e400,"offsetY":0}""")]
    [InlineData("""{"automationId":"Btn","offsetX":0,"offsetY":1e400}""")]
    [InlineData("""{"automationId":"Btn","offsetX":0,"offsetY":-1e400}""")]
    public async Task ClickAt_NonFiniteOffset_ReturnsActionFailed(string json)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.ClickAt, doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// selectRow accepts an empty string value to match empty DataGrid cells.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON payload with columnKey="Name" and value=""
    ///
    /// Steps:
    /// - Call RequestParamsReader.ReadSelectRow
    ///
    /// Expected:
    /// - Parsed value is string.Empty without throwing
    /// </remarks>
    [Fact]
    public void ReadSelectRow_AllowsEmptyValue()
    {
        using var doc = JsonDocument.Parse("""{"automationId":"Grid","columnKey":"Name","value":""}""");

        var (_, columnKey, value, matchMode) = Graft.Instrumentation.Pipe.RequestParamsReader.ReadSelectRow(doc.RootElement);

        Assert.Equal("Name", columnKey);
        Assert.Equal(string.Empty, value);
        Assert.Equal(DataGridRowMatchModes.Exact, matchMode);
    }

    /// <summary>
    /// drag and dragHuman reject orphan destination hints, allow omitted destination for same-element drag, and preserve toRuntimeId alongside a base destination criterion.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON payloads setting orphan toRuntimeId, orphan toNth, blank toAutomationId, omitted destination (same-element), and toAutomationId paired with toRuntimeId
    ///
    /// Steps:
    /// - Call RequestParamsReader.ReadDrag and ReadDragHuman with each payload
    ///
    /// Expected:
    /// - Orphan toRuntimeId, orphan toNth, and blank toAutomationId throw InvalidParamsException
    /// - Omitted destination fields return null To selector for same-element drag
    /// - Destination with toAutomationId and toRuntimeId preserves both values
    /// </remarks>
    [Fact]
    public void ReadDragAndReadDragHuman_ValidateDestinationSelector_AndAllowSameElementDrag()
    {
        foreach (
            var orphanJson in new[]
            {
                """{"runtimeId":7,"toRuntimeId":42,"durationMs":100}""",
                """{"automationId":"A","toNth":0,"durationMs":100}""",
                """{"automationId":"A","toAutomationId":"   ","durationMs":100}""",
            }
        )
        {
            using var doc = JsonDocument.Parse(orphanJson);
            Assert.Throws<Graft.Instrumentation.Pipe.InvalidParamsException>(() =>
                Graft.Instrumentation.Pipe.RequestParamsReader.ReadDrag(doc.RootElement)
            );
            Assert.Throws<Graft.Instrumentation.Pipe.InvalidParamsException>(() =>
                Graft.Instrumentation.Pipe.RequestParamsReader.ReadDragHuman(doc.RootElement)
            );
        }

        using var sameElement = JsonDocument.Parse(
            """{"automationId":"Canvas","button":"middle","modifiers":["Ctrl","Alt"],"origin":"ratio","fromOffsetX":0.1,"fromOffsetY":0.2,"toOffsetX":0.9,"toOffsetY":0.8,"durationMs":100}"""
        );
        var (sameDragFrom, sameDragTo, sameDragOpts) = Graft.Instrumentation.Pipe.RequestParamsReader.ReadDrag(sameElement.RootElement);
        Assert.Equal("Canvas", sameDragFrom.AutomationId);
        Assert.Null(sameDragTo);
        Assert.Equal(MouseButtons.Middle, sameDragOpts.Button);
        Assert.Equal(["Control", "Alt"], sameDragOpts.Modifiers);
        Assert.Equal(new Graft.Instrumentation.Actions.DragPointSpec(0.1, 0.2, DragPointOrigins.Ratio), sameDragOpts.FromPoint);
        Assert.Equal(new Graft.Instrumentation.Actions.DragPointSpec(0.9, 0.8, DragPointOrigins.Ratio), sameDragOpts.ToPoint);

        var (sameHumanFrom, sameHumanTo, _, _, _, sameHumanOpts) = Graft.Instrumentation.Pipe.RequestParamsReader.ReadDragHuman(
            sameElement.RootElement
        );
        Assert.Equal("Canvas", sameHumanFrom.AutomationId);
        Assert.Null(sameHumanTo);
        Assert.Equal(sameDragOpts.Button, sameHumanOpts.Button);
        Assert.Equal(sameDragOpts.Modifiers, sameHumanOpts.Modifiers);
        Assert.Equal(sameDragOpts.FromPoint, sameHumanOpts.FromPoint);
        Assert.Equal(sameDragOpts.ToPoint, sameHumanOpts.ToPoint);

        using var withSelector = JsonDocument.Parse("""{"automationId":"A","toAutomationId":"B","toRuntimeId":42,"durationMs":100}""");
        var (_, dragTo, dragOpts) = Graft.Instrumentation.Pipe.RequestParamsReader.ReadDrag(withSelector.RootElement);
        Assert.NotNull(dragTo);
        Assert.Equal("B", dragTo.AutomationId);
        Assert.Equal(42, dragTo.RuntimeId);
        Assert.Equal(MouseButtons.Left, dragOpts.Button);
        Assert.Null(dragOpts.Modifiers);
        Assert.Null(dragOpts.FromPoint);
        Assert.Null(dragOpts.ToPoint);

        var (_, dragHumanTo, _, _, _, dragHumanOpts) = Graft.Instrumentation.Pipe.RequestParamsReader.ReadDragHuman(withSelector.RootElement);
        Assert.NotNull(dragHumanTo);
        Assert.Equal("B", dragHumanTo.AutomationId);
        Assert.Equal(42, dragHumanTo.RuntimeId);
        Assert.Equal(MouseButtons.Left, dragHumanOpts.Button);
    }

    /// <summary>
    /// resizeWindow rejects non-positive dimensions and setWindowState rejects unknown states with action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken over named pipe with recording fakes registered
    ///
    /// Steps:
    /// - Send resizeWindow with zero/negative width or height
    /// - Send setWindowState with an unknown state string
    ///
    /// Expected:
    /// - Every response has ok=false and Error.Code equal to action.failed
    /// </remarks>
    [Theory]
    [InlineData(ProtocolMethods.ResizeWindow, """{"width":0,"height":400}""")]
    [InlineData(ProtocolMethods.ResizeWindow, """{"width":640,"height":-1}""")]
    [InlineData(ProtocolMethods.SetWindowState, """{"state":"fullscreen"}""")]
    [InlineData(ProtocolMethods.SetWindowState, """{"state":"Normal"}""")]
    public async Task WindowGeometry_InvalidValue_ReturnsActionFailed(string method, string json)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(method, doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// Invalid durations, non-positive steps, and unsupported easing/button on human mouse methods return action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken over named pipe
    /// - Recording fakes registered for all services
    ///
    /// Steps:
    /// - Send human mouse wire methods with negative or excessive durationMs, pressMs, intervalMs, moveDurationMs, holdMs, steps, or curvature, invalid easing, or invalid button
    ///
    /// Expected:
    /// - Every response has ok=false and Error.Code equal to action.failed
    /// </remarks>
    [Theory]
    [InlineData(ProtocolMethods.MoveHuman, """{"automationId":"Btn","durationMs":-1}""")]
    [InlineData(ProtocolMethods.MoveHuman, """{"automationId":"Btn","durationMs":100000}""")]
    [InlineData(ProtocolMethods.MoveHuman, """{"automationId":"Btn","durationMs":100,"steps":0}""")]
    [InlineData(ProtocolMethods.MoveHuman, """{"automationId":"Btn","durationMs":100,"steps":20000}""")]
    [InlineData(ProtocolMethods.MoveHuman, """{"automationId":"Btn","durationMs":100,"curvature":100}""")]
    [InlineData(ProtocolMethods.MoveHuman, """{"automationId":"Btn","durationMs":100,"easing":"bounce"}""")]
    [InlineData(ProtocolMethods.ClickHuman, """{"automationId":"Btn","durationMs":100,"button":"xbutton1"}""")]
    [InlineData(ProtocolMethods.ClickHuman, """{"automationId":"Btn","durationMs":100,"pressMs":100000}""")]
    [InlineData(ProtocolMethods.DoubleClickHuman, """{"automationId":"Btn","durationMs":100,"intervalMs":-5}""")]
    [InlineData(ProtocolMethods.DoubleClickHuman, """{"automationId":"Btn","durationMs":100,"intervalMs":100000}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","toAutomationId":"B","button":"xbutton1"}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","toAutomationId":"B","origin":"bottomRight"}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","toAutomationId":"B","modifiers":["Win"]}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","toAutomationId":"B","modifiers":["Ctrl","Control"]}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","toAutomationId":"B","modifiers":["   "]}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","origin":"topLeft","fromOffsetX":10}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","origin":"topLeft","fromOffsetX":-1,"fromOffsetY":5}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","origin":"ratio","toOffsetX":0.5}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","origin":"ratio","fromOffsetX":1.1,"fromOffsetY":0.5}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","origin":"ratio","fromOffsetX":-0.1,"fromOffsetY":0.5}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","fromOffsetX":1e400}""")]
    [InlineData(ProtocolMethods.DragHuman, """{"automationId":"A","toAutomationId":"B","durationMs":-10}""")]
    [InlineData(ProtocolMethods.DragHuman, """{"automationId":"A","toAutomationId":"B","durationMs":100,"moveDurationMs":100000}""")]
    [InlineData(ProtocolMethods.DragHuman, """{"automationId":"A","toAutomationId":"B","durationMs":100,"holdMs":100000}""")]
    [InlineData(ProtocolMethods.DragHuman, """{"automationId":"A","durationMs":100,"button":"xbutton1"}""")]
    [InlineData(ProtocolMethods.DragHuman, """{"automationId":"A","durationMs":100,"origin":"ratio","fromOffsetX":0.5,"fromOffsetY":1.5}""")]
    [InlineData(ProtocolMethods.DragHuman, """{"automationId":"A","durationMs":100,"modifiers":["Shift","shift"]}""")]
    [InlineData(ProtocolMethods.WheelHuman, """{"automationId":"List","delta":120,"steps":0,"intervalMs":10}""")]
    [InlineData(ProtocolMethods.WheelHuman, """{"automationId":"List","delta":120,"steps":20000,"intervalMs":10}""")]
    [InlineData(ProtocolMethods.WheelHuman, """{"automationId":"List","delta":120,"steps":3,"intervalMs":-1}""")]
    [InlineData(ProtocolMethods.WheelHuman, """{"automationId":"List","delta":120,"steps":3,"intervalMs":100000}""")]
    public async Task HumanMouse_InvalidSemanticParams_ReturnsActionFailed(string method, string json)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(method, doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// clickHuman accepts middle button on the wire protocol.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken over named pipe with recording fakes registered
    ///
    /// Steps:
    /// - Send clickHuman with button="middle"
    ///
    /// Expected:
    /// - Response has ok=true
    /// </remarks>
    [Fact]
    public async Task ClickHuman_MiddleButton_Succeeds()
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse("""{"automationId":"Btn","durationMs":50,"button":"middle"}""");
        var response = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.ClickHuman, doc.RootElement.Clone(), "2"));

        Assert.True(response.Ok, response.Error?.Message);
    }

    /// <summary>
    /// drag and dragHuman reject orphan destination hints over the pipe with selector.invalid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken over named pipe
    ///
    /// Steps:
    /// - Send drag and dragHuman with toRuntimeId or toNth without any base destination criterion
    ///
    /// Expected:
    /// - Every response has ok=false and Error.Code equal to selector.invalid
    /// </remarks>
    [Theory]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","toRuntimeId":42}""")]
    [InlineData(ProtocolMethods.Drag, """{"automationId":"A","toNth":0}""")]
    [InlineData(ProtocolMethods.DragHuman, """{"automationId":"A","toRuntimeId":42,"durationMs":50}""")]
    [InlineData(ProtocolMethods.DragHuman, """{"automationId":"A","toNth":0,"durationMs":50}""")]
    public async Task Drag_OrphanDestinationHint_ReturnsSelectorInvalid(string method, string json)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(method, doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.SelectorInvalid, response.Error?.Code);
    }

    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken over named pipe
    /// - Recording fakes registered for all services
    ///
    /// Steps:
    /// - Send waitForStable with stableFrames=1, frameIntervalMs=-1, timeoutMs=0, or tolerance=-0.1
    ///
    /// Expected:
    /// - Every response has ok=false and Error.Code equal to action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{"automationId":"Panel","stableFrames":1}""")]
    [InlineData("""{"automationId":"Panel","frameIntervalMs":-1}""")]
    [InlineData("""{"automationId":"Panel","timeoutMs":0}""")]
    [InlineData("""{"automationId":"Panel","tolerance":-0.1}""")]
    public async Task WaitForStable_InvalidSemanticParams_ReturnsActionFailed(string json)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.WaitForStable, doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// Invalid highlight semantic parameters return action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken over named pipe
    /// - Recording fakes registered for all services
    ///
    /// Steps:
    /// - Send highlight with negative durationMs
    ///
    /// Expected:
    /// - Response has ok=false and Error.Code equal to action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{"automationId":"Btn","durationMs":-1}""")]
    public async Task Highlight_InvalidSemanticParams_ReturnsActionFailed(string json)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.Highlight, doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// Invalid dropFiles semantic parameters return action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken over named pipe
    /// - Recording fakes registered for all services
    ///
    /// Steps:
    /// - Send dropFiles with an empty paths array or a whitespace entry
    ///
    /// Expected:
    /// - Response has ok=false and Error.Code equal to action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{"automationId":"DropZone","paths":[]}""")]
    [InlineData("""{"automationId":"DropZone","paths":["   "]}""")]
    public async Task DropFiles_InvalidSemanticParams_ReturnsActionFailed(string json)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.DropFiles, doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// selectRow validates match modes and delegates exact mode to legacy 3-argument IDataGridOperator implementations.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording fakes registered (GridFake implements only 3-arg SelectRow; default 4-arg method delegates exact and fails on contains)
    ///
    /// Steps:
    /// - Send selectRow with exact match (explicit and omitted), contains match on GridFake, unknown match, and contains with empty value
    ///
    /// Expected:
    /// - Exact match succeeds through the default interface method
    /// - Contains match on legacy GridFake returns action.failed
    /// - Unknown match and empty value with contains return selector.invalid
    /// </remarks>
    [Theory]
    [InlineData("""{"automationId":"Grid","columnKey":"Name","value":"Ada"}""", true, null)]
    [InlineData("""{"automationId":"Grid","columnKey":"Name","value":"Ada","match":"exact"}""", true, null)]
    [InlineData("""{"automationId":"Grid","columnKey":"Name","value":"","match":"exact"}""", true, null)]
    [InlineData("""{"automationId":"Grid","columnKey":"Name","value":"Ada","match":"contains"}""", false, GraftErrorCodes.ActionFailed)]
    [InlineData("""{"automationId":"Grid","columnKey":"Name","value":"","match":"contains"}""", false, GraftErrorCodes.SelectorInvalid)]
    [InlineData("""{"automationId":"Grid","columnKey":"Name","value":"Ada","match":"regex"}""", false, GraftErrorCodes.SelectorInvalid)]
    [InlineData("""{"automationId":"Grid","columnKey":"Name","value":"Ada","match":"Exact"}""", false, GraftErrorCodes.SelectorInvalid)]
    public async Task SelectRow_MatchModesAndDefaultInterfaceFallback_ReturnExpectedResult(string json, bool expectOk, string? expectedCode)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.SelectRow, doc.RootElement.Clone(), "2"));

        Assert.Equal(expectOk, response.Ok);
        if (!expectOk)
        {
            Assert.Equal(expectedCode, response.Error?.Code);
        }
    }

    /// <summary>
    /// Cell wire methods enforce row XOR rowWhere, validate rowWhere fields, and fail with action.failed on legacy backends lacking rowWhere overrides.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording fakes registered (CellFake and GridFake use default interface methods for rowWhere)
    ///
    /// Steps:
    /// - Send getCellText, setCellValue, and selectCell with invalid row/rowWhere combinations and with valid rowWhere against legacy fakes
    ///
    /// Expected:
    /// - Dual row + rowWhere, missing both, blank columnKey, null value, unknown match, and empty value with contains return selector.invalid
    /// - Valid rowWhere on legacy CellFake / GridFake returns action.failed
    /// </remarks>
    [Theory]
    [InlineData(
        ProtocolMethods.GetCellText,
        """{"automationId":"Grid","row":0,"rowWhere":{"columnKey":"Name","value":"Ada"},"column":0}""",
        GraftErrorCodes.SelectorInvalid
    )]
    [InlineData(ProtocolMethods.GetCellText, """{"automationId":"Grid","column":0}""", GraftErrorCodes.SelectorInvalid)]
    [InlineData(
        ProtocolMethods.GetCellText,
        """{"automationId":"Grid","rowWhere":{"columnKey":" ","value":"Ada"},"column":0}""",
        GraftErrorCodes.SelectorInvalid
    )]
    [InlineData(
        ProtocolMethods.GetCellText,
        """{"automationId":"Grid","rowWhere":{"columnKey":"Name"},"column":0}""",
        GraftErrorCodes.SelectorInvalid
    )]
    [InlineData(
        ProtocolMethods.GetCellText,
        """{"automationId":"Grid","rowWhere":{"columnKey":"Name","value":"Ada","match":"regex"},"column":0}""",
        GraftErrorCodes.SelectorInvalid
    )]
    [InlineData(
        ProtocolMethods.GetCellText,
        """{"automationId":"Grid","rowWhere":{"columnKey":"Name","value":"","match":"contains"},"column":0}""",
        GraftErrorCodes.SelectorInvalid
    )]
    [InlineData(
        ProtocolMethods.GetCellText,
        """{"automationId":"Grid","rowWhere":{"columnKey":"Name","value":"Ada"},"column":0}""",
        GraftErrorCodes.ActionFailed
    )]
    [InlineData(
        ProtocolMethods.SetCellValue,
        """{"automationId":"Grid","rowWhere":{"columnKey":"Name","value":"Ada","match":"contains"},"columnKey":"Status","value":"Done"}""",
        GraftErrorCodes.ActionFailed
    )]
    [InlineData(
        ProtocolMethods.SelectCell,
        """{"automationId":"Grid","rowWhere":{"columnKey":"Name","value":"Ada"},"columnKey":"Status"}""",
        GraftErrorCodes.ActionFailed
    )]
    public async Task CellMethods_RowWhereValidationAndDefaultInterfaceFallback_ReturnExpectedCode(string method, string json, string expectedCode)
    {
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(json);
        var response = await PipeTestClient.SendAsync(client, Request(method, doc.RootElement.Clone(), "2"));

        Assert.False(response.Ok);
        Assert.Equal(expectedCode, response.Error?.Code);
    }

    /// <summary>
    /// AgentPipeServer dispatches rowWhere cell operations and selectRow match modes to backends that implement the new interface methods.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent backend configured with a recording IElementCellAccessor and IDataGridOperator overriding rowWhere and 4-arg SelectRow
    ///
    /// Steps:
    /// - Send getCellText, setCellValue, selectCell with rowWhere and selectRow with match="contains" over the named pipe
    ///
    /// Expected:
    /// - All four RPC calls succeed and pass the expected DataGridRowCondition and matchMode to the backend
    /// </remarks>
    [Fact]
    public async Task CellAndSelectRowMethods_WithRowWhereBackend_DispatchConditionAndMatchMode()
    {
        var cellRecorder = new RowWhereCellAccessor();
        var gridRecorder = new RowWhereGridOperator();
        Agent.Stop();
        Agent.Use(new AgentBackend { ElementCellAccessor = cellRecorder, DataGridOperator = gridRecorder });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var getDoc = JsonDocument.Parse(
            """{"automationId":"Grid","rowWhere":{"columnKey":"Title","value":"Inv","match":"contains"},"columnKey":"Status"}"""
        );
        var getResp = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.GetCellText, getDoc.RootElement.Clone(), "2"));
        Assert.True(getResp.Ok, getResp.Error?.Message);
        Assert.Equal("Paid", getResp.Result!.Value.GetProperty("text").GetString());
        Assert.Equal(
            new Graft.Instrumentation.Actions.DataGridRowCondition("Title", "Inv", DataGridRowMatchModes.Contains),
            cellRecorder.LastGetCondition
        );

        using var setDoc = JsonDocument.Parse(
            """{"automationId":"Grid","rowWhere":{"columnKey":"Title","value":"Invoice-1"},"column":2,"value":"Archived"}"""
        );
        var setResp = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.SetCellValue, setDoc.RootElement.Clone(), "3"));
        Assert.True(setResp.Ok, setResp.Error?.Message);
        Assert.Equal(
            new Graft.Instrumentation.Actions.DataGridRowCondition("Title", "Invoice-1", DataGridRowMatchModes.Exact),
            cellRecorder.LastSetCondition
        );
        Assert.Equal("Archived", cellRecorder.LastSetValue);

        using var selCellDoc = JsonDocument.Parse(
            """{"automationId":"Grid","rowWhere":{"columnKey":"Title","value":"Inv","match":"contains"},"columnKey":"Amount"}"""
        );
        var selCellResp = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.SelectCell, selCellDoc.RootElement.Clone(), "4"));
        Assert.True(selCellResp.Ok, selCellResp.Error?.Message);
        Assert.Equal(
            new Graft.Instrumentation.Actions.DataGridRowCondition("Title", "Inv", DataGridRowMatchModes.Contains),
            gridRecorder.LastSelectCellCondition
        );

        using var selRowDoc = JsonDocument.Parse("""{"automationId":"Grid","columnKey":"Title","value":"Inv","match":"contains"}""");
        var selRowResp = await PipeTestClient.SendAsync(client, Request(ProtocolMethods.SelectRow, selRowDoc.RootElement.Clone(), "5"));
        Assert.True(selRowResp.Ok, selRowResp.Error?.Message);
        Assert.Equal(DataGridRowMatchModes.Contains, gridRecorder.LastSelectRowMatchMode);
    }

    private sealed class RowWhereCellAccessor : Graft.Instrumentation.Actions.IElementCellAccessor
    {
        public Graft.Instrumentation.Actions.DataGridRowCondition? LastGetCondition { get; private set; }

        public Graft.Instrumentation.Actions.DataGridRowCondition? LastSetCondition { get; private set; }

        public string? LastSetValue { get; private set; }

        public string GetCellText(Graft.Instrumentation.Elements.ElementSelector selector, int row, int? column, string? columnKey) => string.Empty;

        public string GetCellText(
            Graft.Instrumentation.Elements.ElementSelector selector,
            Graft.Instrumentation.Actions.DataGridRowCondition rowWhere,
            int? column,
            string? columnKey
        )
        {
            LastGetCondition = rowWhere;
            return "Paid";
        }

        public void SetCellValue(Graft.Instrumentation.Elements.ElementSelector selector, int row, int? column, string? columnKey, string value) { }

        public void SetCellValue(
            Graft.Instrumentation.Elements.ElementSelector selector,
            Graft.Instrumentation.Actions.DataGridRowCondition rowWhere,
            int? column,
            string? columnKey,
            string value
        )
        {
            LastSetCondition = rowWhere;
            LastSetValue = value;
        }
    }

    private sealed class RowWhereGridOperator : Graft.Instrumentation.Actions.IDataGridOperator
    {
        public Graft.Instrumentation.Actions.DataGridRowCondition? LastSelectCellCondition { get; private set; }

        public string? LastSelectRowMatchMode { get; private set; }

        public void SelectCell(Graft.Instrumentation.Elements.ElementSelector selector, int row, int? column, string? columnKey) { }

        public void SelectCell(
            Graft.Instrumentation.Elements.ElementSelector selector,
            Graft.Instrumentation.Actions.DataGridRowCondition rowWhere,
            int? column,
            string? columnKey
        ) => LastSelectCellCondition = rowWhere;

        public void SelectRow(Graft.Instrumentation.Elements.ElementSelector selector, string columnKey, string value) =>
            LastSelectRowMatchMode = DataGridRowMatchModes.Exact;

        public void SelectRow(Graft.Instrumentation.Elements.ElementSelector selector, string columnKey, string value, string matchMode) =>
            LastSelectRowMatchMode = matchMode;

        public void ClickColumnHeader(Graft.Instrumentation.Elements.ElementSelector selector, string columnKey) { }

        public void AddRow(Graft.Instrumentation.Elements.ElementSelector selector) { }

        public void DeleteSelectedRows(Graft.Instrumentation.Elements.ElementSelector selector) { }
    }

    private static RequestMessage Request(string method, JsonElement? parameters, string id) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Method = method,
            Params = parameters,
        };

    private static IEnumerable<string> ProtocolMethodNames() =>
        typeof(ProtocolMethods)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!);
}
