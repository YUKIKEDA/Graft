using System.Reflection;
using System.Text.Json;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Protocol.Tests;

public sealed class RequestParamsRoundTripTests
{
    /// <summary>
    /// Each wire params type serializes with camelCase names and deserializes back to the same JSON.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - One populated instance of every params type in <see cref="ProtocolMethodCatalog"/>
    ///
    /// Steps:
    /// - Serialize with <see cref="JsonMessageCodec.SerializeParams{T}"/>
    /// - Deserialize with <see cref="JsonMessageCodec.Options"/> and serialize again
    ///
    /// Expected:
    /// - The JSON contains the wire property name
    /// - The second serialization matches the first
    /// - getCellText params omit a null value and keep column 0
    /// </remarks>
    [Fact]
    public void EachParamsType_RoundTrip_PreservesJson()
    {
        var covered = new HashSet<Type>();

        AssertRoundTrip(new HandshakeParams { Token = "abc" }, "token", covered);
        AssertRoundTrip(new GetTreeParams { Depth = 25, MaxNodes = 2000 }, "maxNodes", covered);
        AssertRoundTrip(new EmptyParams(), "{}", covered);
        AssertRoundTrip(new WindowIdParams { WindowId = 3 }, "windowId", covered);
        AssertRoundTrip(new WindowIdParams(), "{}", covered);
        Assert.Null(JsonSerializer.Deserialize<WindowIdParams>("{}", JsonMessageCodec.Options)!.WindowId);
        AssertRoundTrip(
            new ResizeWindowParams
            {
                WindowId = 3,
                Width = 1024,
                Height = 768,
            },
            "width",
            covered
        );
        AssertRoundTrip(
            new MoveWindowParams
            {
                WindowId = 3,
                Left = 40,
                Top = 20,
            },
            "left",
            covered
        );
        AssertRoundTrip(new SetWindowStateParams { WindowId = 3, State = WindowStates.Maximized }, "state", covered);
        AssertRoundTrip(new ElementTargetParams { AutomationId = "Button", RuntimeId = 4 }, "runtimeId", covered);
        AssertRoundTrip(
            new ScreenshotParams
            {
                AutomationId = "Panel",
                PaddingPx = 8,
                Background = ScreenshotBackground.Theme,
                Targets = [new ScreenshotTargetParams { Id = "ok", AutomationId = "OkButton" }],
            },
            "paddingPx",
            covered
        );
        AssertRoundTrip(
            new DragParams
            {
                AutomationId = "From",
                ToAutomationId = "To",
                Button = MouseButtons.Middle,
                Modifiers = ["Control", "Shift"],
                Origin = DragPointOrigins.Ratio,
                FromOffsetX = 0.1,
                FromOffsetY = 0.2,
                ToOffsetX = 0.9,
                ToOffsetY = 0.8,
            },
            "toAutomationId",
            covered
        );
        AssertRoundTrip(
            new ClickAtParams
            {
                AutomationId = "Target",
                OffsetX = 1.5,
                OffsetY = -2,
            },
            "offsetX",
            covered
        );
        AssertRoundTrip(new WheelParams { AutomationId = "List", Delta = 120 }, "delta", covered);
        AssertRoundTrip(
            new MoveHumanParams
            {
                AutomationId = "Target",
                OffsetX = 4.5,
                OffsetY = -1.5,
                DurationMs = 240,
                Steps = 12,
                Easing = MouseEasings.EaseInOut,
                Curvature = 0.2,
            },
            "curvature",
            covered
        );
        AssertRoundTrip(
            new ClickHumanParams
            {
                AutomationId = "Target",
                DurationMs = 200,
                Steps = 10,
                Easing = MouseEasings.Linear,
                Button = MouseButtons.Middle,
                PressMs = 55,
            },
            "pressMs",
            covered
        );
        AssertRoundTrip(
            new DoubleClickHumanParams
            {
                AutomationId = "Target",
                DurationMs = 180,
                PressMs = 45,
                IntervalMs = 85,
            },
            "intervalMs",
            covered
        );
        AssertRoundTrip(
            new DragHumanParams
            {
                AutomationId = "From",
                ToAutomationId = "To",
                DurationMs = 300,
                MoveDurationMs = 120,
                HoldMs = 40,
                Steps = 15,
                Easing = MouseEasings.EaseInOut,
                Curvature = -0.15,
                Button = MouseButtons.Right,
                Modifiers = ["Alt"],
                Origin = DragPointOrigins.TopLeft,
                FromOffsetX = 12,
                FromOffsetY = 24,
                ToOffsetX = 120,
                ToOffsetY = 48,
            },
            "moveDurationMs",
            covered
        );
        AssertRoundTrip(
            new WheelHumanParams
            {
                AutomationId = "List",
                Delta = -360,
                Steps = 3,
                IntervalMs = 40,
                MoveDurationMs = 100,
            },
            "intervalMs",
            covered
        );
        AssertRoundTrip(
            new WaitForStableParams
            {
                AutomationId = "Panel",
                StableFrames = 4,
                FrameIntervalMs = 20,
                TimeoutMs = 2000,
                CheckStability = false,
                CheckOcclusion = true,
                Tolerance = 0.5,
            },
            "checkStability",
            covered
        );
        AssertRoundTrip(
            new HighlightParams
            {
                AutomationId = "SaveBtn",
                DurationMs = 500,
                Label = "Save",
                Color = "#FF3B30",
            },
            "label",
            covered
        );
        AssertRoundTrip(new DropFilesParams { AutomationId = "DropZone", Paths = [@"C:\temp\a.txt", @"C:\temp\b.png"] }, "paths", covered);
        AssertRoundTrip(new SetValueParams { AutomationId = "Box", Value = "hello" }, "value", covered);
        AssertRoundTrip(new SendKeysParams { AutomationId = "Box", Text = "ab" }, "text", covered);
        AssertRoundTrip(
            new TypeHumanParams
            {
                AutomationId = "Box",
                Text = "ab",
                DelayMs = 40,
            },
            "delayMs",
            covered
        );
        AssertRoundTrip(new PressKeysParams { AutomationId = "Box", Keys = "Control+A" }, "keys", covered);
        AssertRoundTrip(
            new PasteParams
            {
                AutomationId = "Box",
                Text = "pasted",
                RestoreClipboard = false,
            },
            "restoreClipboard",
            covered
        );
        AssertRoundTrip(new ScrollIntoViewParams { AutomationId = "List", Index = 2 }, "index", covered);
        AssertRoundTrip(new SelectParams { AutomationId = "List", Key = "Item" }, "key", covered);
        AssertRoundTrip(new SelectManyParams { AutomationId = "List", Indexes = [1, 3] }, "indexes", covered);
        AssertRoundTrip(new ElementPathParams { AutomationId = "Menu", Path = "File/Save" }, "path", covered);
        AssertRoundTrip(
            new CellParams
            {
                AutomationId = "Grid",
                Row = 1,
                ColumnKey = "Name",
                Value = "Ada",
            },
            "columnKey",
            covered
        );
        AssertRoundTrip(
            new CellParams
            {
                AutomationId = "Grid",
                RowWhere = new DataGridRowWhereParams
                {
                    ColumnKey = "Title",
                    Value = "Invoice",
                    Match = DataGridRowMatchModes.Contains,
                },
                ColumnKey = "Status",
            },
            "rowWhere",
            covered
        );
        AssertRoundTrip(
            new SelectRowParams
            {
                AutomationId = "Grid",
                ColumnKey = "Name",
                Value = "Ada",
                Match = DataGridRowMatchModes.Contains,
            },
            "match",
            covered
        );
        AssertRoundTrip(new ColumnKeyParams { AutomationId = "Grid", ColumnKey = "Name" }, "columnKey", covered);
        AssertRoundTrip(new DialogPathParams { Path = @"C:\temp\a.txt" }, "path", covered);
        AssertRoundTrip(new DialogPathParams { Paths = [@"C:\temp\a.txt", @"C:\temp\b.txt"] }, "paths", covered);
        AssertRoundTrip(new MessageBoxArmParams { Result = "OK" }, "result", covered);
        AssertRoundTrip(
            new MessageBoxCapture
            {
                Text = "Delete file?",
                Caption = "Confirm",
                Button = "YesNo",
                Icon = "Warning",
            },
            "caption",
            covered
        );
        AssertRoundTrip(new PendingDialogArmsResult { OpenFile = true, MessageBox = true }, "pendingCount", covered);
        AssertRoundTrip(
            new GetDiagnosticsResult
            {
                Entries =
                [
                    new AppDiagnosticEntry
                    {
                        Timestamp = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
                        Category = AppDiagnosticCategories.Binding,
                        Message = "MissingProperty not found",
                        Source = "System.Windows.Data",
                    },
                ],
            },
            "category",
            covered
        );
        AssertRoundTrip(new SetFixedTimeParams { UtcTime = "2026-06-01T12:00:00Z" }, "utcTime", covered);
        AssertRoundTrip(new AdvanceTimeParams { DeltaMs = 250 }, "deltaMs", covered);

        var catalogTypes = ProtocolMethodCatalog.ParamTypes.Values.ToHashSet();
        Assert.Subset(covered, catalogTypes);
        Assert.Equal(typeof(ScreenshotParams), ProtocolMethodCatalog.ParamTypes[ProtocolMethods.Screenshot]);

        var cellWithoutValue = JsonMessageCodec.SerializeParams(
            new CellParams
            {
                AutomationId = "Grid",
                Row = 1,
                Column = 0,
            }
        );
        Assert.DoesNotContain("value", cellWithoutValue.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("\"column\":0", cellWithoutValue.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A JSON null string becomes empty, and an omitted string stays null.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - setValue JSON with value null, and setValue JSON with no value property
    ///
    /// Steps:
    /// - Deserialize both documents as <see cref="SetValueParams"/>
    ///
    /// Expected:
    /// - Null value is an empty string
    /// - Omitted value is null
    /// </remarks>
    [Fact]
    public void SetValue_NullValue_BecomesEmpty_OmittedStaysNull()
    {
        var present = JsonSerializer.Deserialize<SetValueParams>("""{"automationId":"Box","value":null}""", JsonMessageCodec.Options);
        var omitted = JsonSerializer.Deserialize<SetValueParams>("""{"automationId":"Box"}""", JsonMessageCodec.Options);

        Assert.NotNull(present);
        Assert.Equal(string.Empty, present.Value);
        Assert.NotNull(omitted);
        Assert.Null(omitted.Value);
    }

    /// <summary>
    /// Non-string, non-null tokens throw JsonException naming the unexpected token type.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON payloads for <see cref="SetValueParams"/> with numeric, boolean, and object values
    ///
    /// Steps:
    /// - Deserialize each payload with <see cref="JsonMessageCodec.Options"/>
    ///
    /// Expected:
    /// - Throws <see cref="JsonException"/> whose message includes the unexpected <see cref="JsonTokenType"/>
    /// </remarks>
    [Theory]
    [InlineData("""{"automationId":"Box","value":123}""", "Number")]
    [InlineData("""{"automationId":"Box","value":true}""", "True")]
    [InlineData("""{"automationId":"Box","value":{}}""", "StartObject")]
    public void SetValue_UnexpectedTokenType_ThrowsJsonExceptionWithTokenType(string json, string expectedTokenName)
    {
        var ex = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SetValueParams>(json, JsonMessageCodec.Options));
        Assert.Contains(expectedTokenName, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every <see cref="ProtocolMethods"/> constant has exactly one params type.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - <see cref="ProtocolMethodCatalog.ParamTypes"/> is populated
    ///
    /// Steps:
    /// - Read public string constants on <see cref="ProtocolMethods"/>
    /// - Compare them to the catalog keys
    ///
    /// Expected:
    /// - The two sets are equal
    /// </remarks>
    [Fact]
    public void Catalog_Covers_EveryProtocolMethod()
    {
        var names = typeof(ProtocolMethods)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(names.Order(StringComparer.Ordinal), ProtocolMethodCatalog.ParamTypes.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(1, ProtocolVersion.Current);
        Assert.Equal(typeof(EmptyParams), ProtocolMethodCatalog.ParamTypes[ProtocolMethods.Shutdown]);
    }

    /// <summary>
    /// PasteParams defaults RestoreClipboard to true and coerces JSON null text to empty string while keeping omitted text null.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON objects with omitted restoreClipboard, null text, and omitted text
    ///
    /// Steps:
    /// - Deserialize each payload as PasteParams using JsonMessageCodec.Options
    ///
    /// Expected:
    /// - Omitted restoreClipboard defaults to true
    /// - JSON null text deserializes as empty string
    /// - Omitted text remains null
    /// </remarks>
    [Fact]
    public void PasteParams_DefaultsAndNullTextCoercion_WorkAsDesigned()
    {
        var withDefaults = JsonSerializer.Deserialize<PasteParams>("""{ "automationId": "Box", "text": "abc" }""", JsonMessageCodec.Options);
        Assert.NotNull(withDefaults);
        Assert.Equal("abc", withDefaults.Text);
        Assert.True(withDefaults.RestoreClipboard);

        var withNullText = JsonSerializer.Deserialize<PasteParams>("""{ "automationId": "Box", "text": null }""", JsonMessageCodec.Options);
        Assert.NotNull(withNullText);
        Assert.Equal(string.Empty, withNullText.Text);
        Assert.True(withNullText.RestoreClipboard);

        var withoutText = JsonSerializer.Deserialize<PasteParams>("""{ "automationId": "Box" }""", JsonMessageCodec.Options);
        Assert.NotNull(withoutText);
        Assert.Null(withoutText.Text);
        Assert.True(withoutText.RestoreClipboard);
    }

    /// <summary>
    /// PendingDialogArmsResult round-trips all five JSON fields and computes PendingCount from the four booleans.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - InlineData covering PendingCount values 0 through 4 across openFile, saveFile, openFolder, and messageBox
    ///
    /// Steps:
    /// - Serialize PendingDialogArmsResult with JsonMessageCodec.Options
    /// - Inspect JSON property names and values, then deserialize back
    ///
    /// Expected:
    /// - JSON contains openFile, saveFile, openFolder, messageBox, and pendingCount matching the boolean sum
    /// - Deserialized record equals the original and computes PendingCount consistently
    /// </remarks>
    [Theory]
    [InlineData(false, false, false, false, 0)]
    [InlineData(true, false, false, false, 1)]
    [InlineData(true, true, false, false, 2)]
    [InlineData(true, true, true, false, 3)]
    [InlineData(true, true, true, true, 4)]
    public void PendingDialogArmsResult_RoundTripsAndComputesPendingCount(
        bool openFile,
        bool saveFile,
        bool openFolder,
        bool messageBox,
        int expectedCount
    )
    {
        var original = new PendingDialogArmsResult
        {
            OpenFile = openFile,
            SaveFile = saveFile,
            OpenFolder = openFolder,
            MessageBox = messageBox,
        };

        Assert.Equal(expectedCount, original.PendingCount);

        var json = JsonSerializer.Serialize(original, JsonMessageCodec.Options);
        using (var doc = JsonDocument.Parse(json))
        {
            Assert.Equal(openFile, doc.RootElement.GetProperty("openFile").GetBoolean());
            Assert.Equal(saveFile, doc.RootElement.GetProperty("saveFile").GetBoolean());
            Assert.Equal(openFolder, doc.RootElement.GetProperty("openFolder").GetBoolean());
            Assert.Equal(messageBox, doc.RootElement.GetProperty("messageBox").GetBoolean());
            Assert.Equal(expectedCount, doc.RootElement.GetProperty("pendingCount").GetInt32());
        }

        var decoded = JsonSerializer.Deserialize<PendingDialogArmsResult>(json, JsonMessageCodec.Options);
        Assert.Equal(original, decoded);
        Assert.Equal(expectedCount, decoded!.PendingCount);
    }

    /// <summary>
    /// DataGridRowMatchModes exposes exact and contains and validates them using ordinal equality.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid match modes ("exact", "contains") and invalid values (null, empty, wrong casing, "regex")
    ///
    /// Steps:
    /// - Inspect DataGridRowMatchModes.All
    /// - Call DataGridRowMatchModes.IsValid for valid and invalid strings
    ///
    /// Expected:
    /// - All equals ["exact", "contains"]
    /// - IsValid returns true only for lowercase "exact" and "contains"
    /// </remarks>
    [Fact]
    public void DataGridRowMatchModes_ValidatesOrdinalModes()
    {
        Assert.Equal([DataGridRowMatchModes.Exact, DataGridRowMatchModes.Contains], DataGridRowMatchModes.All);
        Assert.True(DataGridRowMatchModes.IsValid("exact"));
        Assert.True(DataGridRowMatchModes.IsValid("contains"));
        Assert.False(DataGridRowMatchModes.IsValid(null));
        Assert.False(DataGridRowMatchModes.IsValid(string.Empty));
        Assert.False(DataGridRowMatchModes.IsValid("Exact"));
        Assert.False(DataGridRowMatchModes.IsValid("CONTAINS"));
        Assert.False(DataGridRowMatchModes.IsValid("regex"));
    }

    /// <summary>
    /// DragParams and DragHumanParams omit null destination fields for same-element drags and round-trip extended options cleanly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Same-element DragParams and DragHumanParams with button, modifiers, origin, and start/end coordinates and no destination fields
    ///
    /// Steps:
    /// - Serialize and deserialize both payloads with JsonMessageCodec
    ///
    /// Expected:
    /// - Serialized JSON omits toAutomationId and preserves button, modifiers, origin, and all four offset properties
    /// </remarks>
    [Fact]
    public void DragAndDragHumanParams_SameElementExtendedOptions_RoundTripWithoutDestinationFields()
    {
        var drag = new DragParams
        {
            AutomationId = "Canvas",
            Button = MouseButtons.Middle,
            Modifiers = ["Control", "Alt"],
            Origin = DragPointOrigins.Ratio,
            FromOffsetX = 0.25,
            FromOffsetY = 0.5,
            ToOffsetX = 0.75,
            ToOffsetY = 0.5,
        };
        var dragEl = JsonMessageCodec.SerializeParams(drag);
        var dragRaw = dragEl.GetRawText();
        Assert.DoesNotContain("toAutomationId", dragRaw, StringComparison.Ordinal);
        Assert.Contains("\"button\":\"middle\"", dragRaw, StringComparison.Ordinal);
        Assert.Contains("\"origin\":\"ratio\"", dragRaw, StringComparison.Ordinal);
        var dragBack = dragEl.Deserialize<DragParams>(JsonMessageCodec.Options);
        Assert.NotNull(dragBack);
        Assert.Null(dragBack.ToAutomationId);
        Assert.Equal(MouseButtons.Middle, dragBack.Button);
        Assert.Equal(["Control", "Alt"], dragBack.Modifiers);
        Assert.Equal(DragPointOrigins.Ratio, dragBack.Origin);
        Assert.Equal(0.25, dragBack.FromOffsetX);
        Assert.Equal(0.75, dragBack.ToOffsetX);

        var dragHuman = new DragHumanParams
        {
            AutomationId = "Canvas",
            DurationMs = 200,
            Button = MouseButtons.Right,
            Modifiers = ["Shift"],
            Origin = DragPointOrigins.TopLeft,
            FromOffsetX = 10,
            FromOffsetY = 20,
            ToOffsetX = 110,
            ToOffsetY = 120,
        };
        var dragHumanEl = JsonMessageCodec.SerializeParams(dragHuman);
        Assert.DoesNotContain("toAutomationId", dragHumanEl.GetRawText(), StringComparison.Ordinal);
        var dragHumanBack = dragHumanEl.Deserialize<DragHumanParams>(JsonMessageCodec.Options);
        Assert.NotNull(dragHumanBack);
        Assert.Null(dragHumanBack.ToAutomationId);
        Assert.Equal(MouseButtons.Right, dragHumanBack.Button);
        Assert.Equal(["Shift"], dragHumanBack.Modifiers);
        Assert.Equal(DragPointOrigins.TopLeft, dragHumanBack.Origin);
        Assert.Equal(10, dragHumanBack.FromOffsetX);
        Assert.Equal(120, dragHumanBack.ToOffsetY);
    }

    private static void AssertRoundTrip<T>(T value, string expectedFragment, HashSet<Type> covered)
    {
        covered.Add(typeof(T));
        var element = JsonMessageCodec.SerializeParams(value);
        var json = element.GetRawText();
        Assert.Contains(expectedFragment, json, StringComparison.Ordinal);

        var again = element.Deserialize<T>(JsonMessageCodec.Options);
        Assert.NotNull(again);
        Assert.Equal(json, JsonMessageCodec.SerializeParams(again).GetRawText());
    }
}
