using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Scenario parsing, validation, and execution tests for Q171 selector filtering and DataGrid <c>rowWhere</c> / <c>selectRow.match</c>.
/// </summary>
public sealed class ScenarioSelectorAndRowWhereTests
{
    /// <summary>
    /// ScenarioJson parses has, hasText, child, and descendant on action targets, drag destinations, and top-level screenshot clips up to depth 8.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - v:1 Scenario JSON with nested has, hasText, child, descendant, and a depth-8 target selector
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse and inspect compiled operations
    ///
    /// Expected:
    /// - All recursive selector fields compile accurately, including drag.to and screenshot.target
    /// - Depth 8 compiles cleanly
    /// </remarks>
    [Fact]
    public void Parse_FilteredAndNestedSelectorsUpToDepth8_CompileCleanly()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.exe" },
                {
                  "action": "invoke",
                  "target": {
                    "controlType": "ListBoxItem",
                    "hasText": "Eggs",
                    "has": { "controlType": "TextBlock", "name": "In Stock" },
                    "descendant": { "controlType": "Button", "name": "Delete" }
                  }
                },
                {
                  "action": "drag",
                  "target": { "controlType": "Panel", "child": { "name": "SourceCard" } },
                  "to": { "controlType": "Panel", "hasText": "TargetColumn", "descendant": { "name": "DropSlot" } }
                },
                {
                  "action": "screenshot",
                  "path": "clip.png",
                  "target": { "controlType": "ListBoxItem", "hasText": "Eggs" }
                }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var invoke = Assert.IsType<InvokeOperation>(scenario.Operations[1]);
        Assert.Equal("ListBoxItem", invoke.Target.ControlType);
        Assert.Equal("Eggs", invoke.Target.HasText);
        Assert.Equal("In Stock", invoke.Target.Has?.Name);
        Assert.Equal("Delete", invoke.Target.Descendant?.Name);

        var drag = Assert.IsType<DragOperation>(scenario.Operations[2]);
        Assert.Equal("SourceCard", drag.Target.Child?.Name);
        Assert.NotNull(drag.To);
        Assert.Equal("TargetColumn", drag.To.HasText);
        Assert.Equal("DropSlot", drag.To.Descendant?.Name);

        var shot = Assert.IsType<ScreenshotOperation>(scenario.Operations[3]);
        Assert.Equal("Eggs", shot.Target?.HasText);

        var depth8Json = BuildNestedTargetScenarioJson(Selector.MaxNestingDepth);
        var parsedDepth8 = ScenarioJson.Parse(depth8Json);
        Assert.Single(parsedDepth8.Operations);
    }

    /// <summary>
    /// ScenarioJson rejects child + descendant mutual exclusion, depth greater than 8, blank hasText, and empty nested selectors with action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid Scenario JSON payloads for child + descendant, depth 9, whitespace hasText, and empty nested descendant
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Each throws GraftException with code action.failed
    /// </remarks>
    [Fact]
    public void Parse_InvalidNestedSelectors_ThrowsActionFailed()
    {
        string[] invalidPayloads =
        [
            """{ "v": 1, "steps": [ { "action": "invoke", "target": { "controlType": "Panel", "child": { "name": "A" }, "descendant": { "name": "B" } } } ] }""",
            """{ "v": 1, "steps": [ { "action": "invoke", "target": { "controlType": "Panel", "hasText": "   " } } ] }""",
            """{ "v": 1, "steps": [ { "action": "invoke", "target": { "controlType": "Panel", "descendant": { "nth": 0 } } } ] }""",
            """{ "v": 1, "steps": [ { "action": "invoke", "target": { "controlType": "Panel", "has": { "controlType": "Border", "child": { "name": "A" }, "descendant": { "name": "B" } } } } ] }""",
            BuildNestedTargetScenarioJson(Selector.MaxNestingDepth + 1),
        ];

        foreach (var json in invalidPayloads)
        {
            var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
    }

    /// <summary>
    /// ScenarioJson compiles selectRow.match and rowWhere on getCellText, setCellValue, selectCell, and expectCellText and rejects invalid combinations.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid Scenario JSON exercising selectRow with match="contains" and all four cell steps with rowWhere
    /// - Invalid Scenario JSON payloads violating row XOR rowWhere, match enum, or non-empty value for contains
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse on valid and invalid payloads
    ///
    /// Expected:
    /// - Valid payload populates Match and RowWhere on each operation
    /// - Every invalid payload throws GraftException with code action.failed
    /// </remarks>
    [Fact]
    public void Parse_SelectRowMatchAndCellRowWhere_ValidatesAndCompiles()
    {
        const string validJson = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.exe" },
                { "action": "selectRow", "automationId": "Grid", "columnKey": "Title", "value": "Needle", "match": "contains" },
                { "action": "getCellText", "automationId": "Grid", "rowWhere": { "columnKey": "Title", "value": "Needle", "match": "contains" }, "columnKey": "Status" },
                { "action": "setCellValue", "automationId": "Grid", "rowWhere": { "columnKey": "Title", "value": "Row 1" }, "column": 1, "value": "Done", "redact": true },
                { "action": "selectCell", "automationId": "Grid", "rowWhere": { "columnKey": "Title", "value": "Row 1", "match": "exact" }, "columnKey": "Status" },
                { "action": "expectCellText", "automationId": "Grid", "rowWhere": { "columnKey": "Title", "value": "Needle", "match": "contains" }, "columnKey": "Status", "text": "Done" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(validJson);
        var selectRow = Assert.IsType<SelectRowOperation>(scenario.Operations[1]);
        Assert.Equal(DataGridRowMatchModes.Contains, selectRow.Match);

        var get = Assert.IsType<GetCellTextOperation>(scenario.Operations[2]);
        Assert.Null(get.Row);
        Assert.Equal(new DataGridRowCondition("Title", "Needle", DataGridRowMatchModes.Contains), get.RowWhere);

        var set = Assert.IsType<SetCellValueOperation>(scenario.Operations[3]);
        Assert.Null(set.Row);
        Assert.Equal(new DataGridRowCondition("Title", "Row 1", DataGridRowMatchModes.Exact), set.RowWhere);
        Assert.True(set.Redact);

        var selectCell = Assert.IsType<SelectCellOperation>(scenario.Operations[4]);
        Assert.Null(selectCell.Row);
        Assert.Equal(new DataGridRowCondition("Title", "Row 1", DataGridRowMatchModes.Exact), selectCell.RowWhere);

        var expect = Assert.IsType<ExpectCellTextOperation>(scenario.Operations[5]);
        Assert.Null(expect.Row);
        Assert.Equal(new DataGridRowCondition("Title", "Needle", DataGridRowMatchModes.Contains), expect.RowWhere);

        string[] invalidPayloads =
        [
            """{ "v": 1, "steps": [ { "action": "selectRow", "automationId": "Grid", "columnKey": "Title", "value": "x", "match": "regex" } ] }""",
            """{ "v": 1, "steps": [ { "action": "selectRow", "automationId": "Grid", "columnKey": "Title", "value": "", "match": "contains" } ] }""",
            """{ "v": 1, "steps": [ { "action": "getCellText", "automationId": "Grid", "row": 0, "rowWhere": { "columnKey": "Title", "value": "x" }, "column": 0 } ] }""",
            """{ "v": 1, "steps": [ { "action": "getCellText", "automationId": "Grid", "column": 0 } ] }""",
            """{ "v": 1, "steps": [ { "action": "setCellValue", "automationId": "Grid", "rowWhere": { "columnKey": " ", "value": "x" }, "column": 0, "value": "v" } ] }""",
            """{ "v": 1, "steps": [ { "action": "selectCell", "automationId": "Grid", "rowWhere": { "columnKey": "Title", "value": "", "match": "contains" }, "column": 0 } ] }""",
            """{ "v": 1, "steps": [ { "action": "expectCellText", "automationId": "Grid", "rowWhere": { "columnKey": "Title", "value": "x", "match": "fuzzy" }, "column": 0, "text": "y" } ] }""",
            """{ "v": 1, "steps": [ { "action": "getCellText", "automationId": "Grid", "rowWhere": { "columnKey": "Title", "value": "x", "extra": 1 }, "column": 0 } ] }""",
        ];

        foreach (var bad in invalidPayloads)
        {
            var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(bad));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
    }

    /// <summary>
    /// ScenarioRunner validates programmatic row XOR rowWhere and match modes before launching the app and executes valid scenarios end-to-end.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Programmatic ScenarioDocuments with invalid row/rowWhere combinations and invalid SelectRowOperation.Match
    /// - Valid parsed Scenario JSON combining filtered selectors, selectRow(match="contains"), and rowWhere cell steps against a fake named-pipe agent
    ///
    /// Steps:
    /// - Run invalid programmatic documents and confirm pre-launch failure
    /// - Run the valid scenario through ScenarioRunner.RunAsync with a fake pipe launcher
    ///
    /// Expected:
    /// - Invalid programmatic scenarios throw GraftException action.failed without launching
    /// - Valid scenario dispatches flat invoke target plus selectRow/getCellText/setCellValue/selectCell with rowWhere and match="contains"
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_PreValidatesRowWhereAndExecutesFilteredSelectorsAndRowWhereSteps()
    {
        var grid = Selector.ByAutomationId("Grid");
        ScenarioOperation[] invalidOps =
        [
            new GetCellTextOperation(grid, Row: 0, Column: 0, ColumnKey: null, RowWhere: new DataGridRowCondition("Title", "A")),
            new GetCellTextOperation(grid, Row: null, Column: 0, ColumnKey: null, RowWhere: null),
            new SetCellValueOperation(
                grid,
                Row: null,
                Column: 0,
                ColumnKey: null,
                Value: "x",
                RowWhere: new DataGridRowCondition("Title", string.Empty, DataGridRowMatchModes.Contains)
            ),
            new SelectRowOperation(grid, "Title", "x", "regex"),
            new ExpectCellTextOperation(
                grid,
                Row: null,
                Column: null,
                ColumnKey: "Status",
                Text: "Done",
                RowWhere: new DataGridRowCondition(" ", "x")
            ),
        ];

        foreach (var invalidOp in invalidOps)
        {
            var launched = false;
            var doc = new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [new LaunchOperation("App.exe"), invalidOp] };
            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                ScenarioRunner.RunAsync(
                    doc,
                    options: null,
                    (_, _) =>
                    {
                        launched = true;
                        throw new InvalidOperationException("Should not launch.");
                    }
                )
            );
            Assert.False(launched);
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }

        const string runnableJson = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.exe" },
                {
                  "action": "invoke",
                  "target": {
                    "controlType": "ListBoxItem",
                    "hasText": "Eggs",
                    "descendant": { "controlType": "Button", "name": "Delete" }
                  }
                },
                { "action": "selectRow", "automationId": "Grid", "columnKey": "Title", "value": "Needle", "match": "contains" },
                { "action": "getCellText", "automationId": "Grid", "rowWhere": { "columnKey": "Title", "value": "Needle", "match": "contains" }, "columnKey": "Status" },
                { "action": "setCellValue", "automationId": "Grid", "rowWhere": { "columnKey": "Title", "value": "Needle", "match": "contains" }, "columnKey": "Status", "value": "Done" },
                { "action": "selectCell", "automationId": "Grid", "rowWhere": { "columnKey": "Title", "value": "Needle", "match": "contains" }, "column": 0 },
                { "action": "expectCellText", "automationId": "Grid", "rowWhere": { "columnKey": "Title", "value": "Needle", "match": "contains" }, "columnKey": "Status", "text": "Done" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(runnableJson);
        var pipeName = "graft-scen-q171-" + Guid.NewGuid().ToString("N");
        var recorded = new List<(string Method, JsonElement Params)>();
        var server = RunFakeAgentAsync(pipeName, recorded);

        await ScenarioRunner.RunAsync(
            scenario,
            options: null,
            async (_, ct) =>
            {
                var conn = await AgentConnection.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5), ct);
                return new GraftSession(new Process(), conn);
            }
        );
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(6, recorded.Count);
        Assert.Equal(ProtocolMethods.Invoke, recorded[0].Method);
        Assert.Equal("DelEggs", recorded[0].Params.GetProperty("automationId").GetString());
        Assert.False(recorded[0].Params.TryGetProperty("descendant", out _));
        Assert.Equal(ProtocolMethods.SelectRow, recorded[1].Method);
        Assert.Equal("contains", recorded[1].Params.GetProperty("match").GetString());
        Assert.Equal(ProtocolMethods.GetCellText, recorded[2].Method);
        Assert.Equal("Needle", recorded[2].Params.GetProperty("rowWhere").GetProperty("value").GetString());
        Assert.Equal(ProtocolMethods.SetCellValue, recorded[3].Method);
        Assert.Equal("Done", recorded[3].Params.GetProperty("value").GetString());
        Assert.Equal(ProtocolMethods.SelectCell, recorded[4].Method);
        Assert.Equal(ProtocolMethods.GetCellText, recorded[5].Method);
    }

    private static string BuildNestedTargetScenarioJson(int depth)
    {
        var target = """{ "controlType": "Button" }""";
        for (var i = depth - 1; i >= 0; i--)
        {
            var key = (i % 3) switch
            {
                0 => "descendant",
                1 => "child",
                _ => "has",
            };
            target = $$"""{ "controlType": "Panel", "{{key}}": {{target}} }""";
        }

        return $$"""{ "v": 1, "steps": [ { "action": "invoke", "target": {{target}} } ] }""";
    }

    private static async Task RunFakeAgentAsync(string pipeName, List<(string Method, JsonElement Params)> recorded)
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
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(
                                new GetTreeResult
                                {
                                    Root = new TreeNode
                                    {
                                        ControlType = "Window",
                                        Name = "Main",
                                        AutomationId = "Main",
                                        Enabled = true,
                                        Visible = true,
                                        Bounds = new ElementBounds(),
                                        Children =
                                        [
                                            new TreeNode
                                            {
                                                ControlType = "ListBoxItem",
                                                Name = string.Empty,
                                                AutomationId = "RowEggs",
                                                Enabled = true,
                                                Visible = true,
                                                Bounds = new ElementBounds(),
                                                Children =
                                                [
                                                    new TreeNode
                                                    {
                                                        ControlType = "Border",
                                                        Name = string.Empty,
                                                        AutomationId = "WrapEggs",
                                                        Enabled = true,
                                                        Visible = true,
                                                        Bounds = new ElementBounds(),
                                                        Children =
                                                        [
                                                            new TreeNode
                                                            {
                                                                ControlType = "TextBlock",
                                                                Name = "Eggs",
                                                                AutomationId = string.Empty,
                                                                Enabled = true,
                                                                Visible = true,
                                                                Bounds = new ElementBounds(),
                                                                Children = [],
                                                            },
                                                            new TreeNode
                                                            {
                                                                ControlType = "Button",
                                                                Name = "Delete",
                                                                AutomationId = "DelEggs",
                                                                Enabled = true,
                                                                Visible = true,
                                                                Bounds = new ElementBounds(),
                                                                Children = [],
                                                            },
                                                        ],
                                                    },
                                                ],
                                            },
                                            new TreeNode
                                            {
                                                ControlType = "DataGrid",
                                                Name = "Grid",
                                                AutomationId = "Grid",
                                                Enabled = true,
                                                Visible = true,
                                                Bounds = new ElementBounds(),
                                                Children = [],
                                            },
                                        ],
                                    },
                                },
                                JsonMessageCodec.Options
                            ),
                        }
                    );
                    continue;
                }

                recorded.Add((request.Method, request.Params!.Value.Clone()));
                object payload = request.Method == ProtocolMethods.GetCellText ? new CellTextResult { Text = "Done" } : new { };
                await JsonMessageCodec.WriteResponseAsync(
                    server,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = request.Id,
                        Ok = true,
                        Result = JsonSerializer.SerializeToElement(payload, JsonMessageCodec.Options),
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
