using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using Graft.Core;
using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

/// <summary>
/// Unit tests for MCP selector filtering (<c>has</c>, <c>hasText</c>, <c>child</c>, <c>descendant</c>) and DataGrid <c>selectRow.match</c> / <c>rowWhere</c> tools.
/// </summary>
public sealed class McpDataGridRowWhereAndSelectorsTests
{
    /// <summary>
    /// MCP invoke and drag tools resolve filtered and descendant selectors via Core and send flat wire payloads.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Open GraftSessionHub backed by a fake agent exposing two ListBoxItems with inner Delete buttons and drop targets
    ///
    /// Steps:
    /// - Call tools.Invoke with a HasText + Descendant selector
    /// - Call tools.Drag with filtered target and to selectors
    ///
    /// Expected:
    /// - Both tool calls succeed with summaries including hasText and descendant
    /// - Wire RPC payloads carry only flat disambiguated fields
    /// </remarks>
    [Fact]
    public async Task InvokeAndDrag_WithFilteredAndDescendantSelectors_ResolveToFlatWireQueries()
    {
        var pipeName = "graft-mcp-sel-filter-" + Guid.NewGuid().ToString("N");
        var recorded = new List<(string Method, JsonElement Params)>();
        var server = RunFakeAgentAsync(pipeName, recorded);

        await using var hub = new GraftSessionHub();
        hub.SetSession(await CreateFakeSessionAsync(pipeName));
        var tools = new GraftAtomicTools(hub);

        try
        {
            var invokeSelector = new Selector
            {
                ControlType = "ListBoxItem",
                HasText = "Eggs",
                Descendant = new Selector { ControlType = "Button", Name = "Delete" },
            };
            var invokeResult = await tools.Invoke(target: invokeSelector);
            Assert.False(invokeResult.IsError, GetText(invokeResult));
            using (var doc = JsonDocument.Parse(GetText(invokeResult)))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("Eggs", doc.RootElement.GetProperty("target").GetProperty("hasText").GetString());
                Assert.Equal("Delete", doc.RootElement.GetProperty("target").GetProperty("descendant").GetProperty("name").GetString());
            }

            var dragFrom = new Selector
            {
                ControlType = "ListBoxItem",
                HasText = "Milk",
                Descendant = Selector.ByName("Delete"),
            };
            var dragTo = new Selector
            {
                ControlType = "ListBoxItem",
                HasText = "Eggs",
                Descendant = Selector.ByName("Delete"),
            };
            var dragResult = await tools.Drag(target: dragFrom, to: dragTo);
            Assert.False(dragResult.IsError, GetText(dragResult));

            Assert.Equal(2, recorded.Count);
            Assert.Equal(ProtocolMethods.Invoke, recorded[0].Method);
            Assert.Equal("DelEggs", recorded[0].Params.GetProperty("automationId").GetString());
            Assert.False(recorded[0].Params.TryGetProperty("descendant", out _));
            Assert.Equal(ProtocolMethods.Drag, recorded[1].Method);
            Assert.Equal("DelMilk", recorded[1].Params.GetProperty("automationId").GetString());
            Assert.Equal("DelEggs", recorded[1].Params.GetProperty("toAutomationId").GetString());
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// MCP DataGrid tools support selectRow.match and rowWhere (including redaction) and reject invalid row/rowWhere/match arguments with selector.invalid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Open GraftSessionHub backed by a fake agent exposing DataGrid "Grid"
    ///
    /// Steps:
    /// - Call SelectRow with match="contains", GetCellText, SetCellValue(redact: true), SelectCell, and ExpectCellText using rowWhere
    /// - Call tools with invalid combinations (both row and rowWhere, neither, negative row, unknown match, empty contains value)
    ///
    /// Expected:
    /// - Valid calls succeed, forward rowWhere / match on the wire, return rowWhere in tool output (omitting row), and redact secret values
    /// - Every invalid call returns IsError=true with code selector.invalid
    /// </remarks>
    [Fact]
    public async Task DataGridTools_RowWhereAndSelectRowMatch_ForwardWirePayloadsAndValidateErrors()
    {
        var pipeName = "graft-mcp-dg-rowwhere-" + Guid.NewGuid().ToString("N");
        var recorded = new List<(string Method, JsonElement Params)>();
        var server = RunFakeAgentAsync(pipeName, recorded);

        await using var hub = new GraftSessionHub();
        hub.SetSession(await CreateFakeSessionAsync(pipeName));
        var tools = new GraftAtomicTools(hub);

        try
        {
            var where = new DataGridRowWhereParams
            {
                ColumnKey = "Title",
                Value = "Needle",
                Match = DataGridRowMatchModes.Contains,
            };

            var selectRowRes = await tools.SelectRow("Title", "Needle", automationId: "Grid", match: DataGridRowMatchModes.Contains);
            Assert.False(selectRowRes.IsError, GetText(selectRowRes));
            using (var doc = JsonDocument.Parse(GetText(selectRowRes)))
            {
                Assert.Equal("contains", doc.RootElement.GetProperty("match").GetString());
            }

            var getRes = await tools.GetCellText(automationId: "Grid", columnKey: "Status", rowWhere: where);
            Assert.False(getRes.IsError, GetText(getRes));
            using (var doc = JsonDocument.Parse(GetText(getRes)))
            {
                Assert.Equal("Done", doc.RootElement.GetProperty("text").GetString());
                Assert.False(doc.RootElement.TryGetProperty("row", out _));
                Assert.Equal("Needle", doc.RootElement.GetProperty("rowWhere").GetProperty("value").GetString());
            }

            var setRes = await tools.SetCellValue("mcp-secret-99", automationId: "Grid", columnKey: "Secret", redact: true, rowWhere: where);
            Assert.False(setRes.IsError, GetText(setRes));
            Assert.DoesNotContain("mcp-secret-99", GetText(setRes), StringComparison.Ordinal);
            Assert.Contains(OperationLog.RedactedValue, GetText(setRes), StringComparison.Ordinal);

            var selectCellRes = await tools.SelectCell(automationId: "Grid", column: 0, rowWhere: where);
            Assert.False(selectCellRes.IsError, GetText(selectCellRes));

            var expectRes = await tools.ExpectCellText("Done", automationId: "Grid", columnKey: "Status", rowWhere: where);
            Assert.False(expectRes.IsError, GetText(expectRes));

            Assert.Equal(5, recorded.Count);
            Assert.Equal("contains", recorded[0].Params.GetProperty("match").GetString());
            Assert.Equal("Needle", recorded[1].Params.GetProperty("rowWhere").GetProperty("value").GetString());
            Assert.Equal("mcp-secret-99", recorded[2].Params.GetProperty("value").GetString());
            Assert.Equal("Needle", recorded[3].Params.GetProperty("rowWhere").GetProperty("value").GetString());
            Assert.Equal("Needle", recorded[4].Params.GetProperty("rowWhere").GetProperty("value").GetString());

            CallToolResult[] invalidCalls =
            [
                await tools.GetCellText(row: 0, automationId: "Grid", column: 0, rowWhere: where),
                await tools.GetCellText(automationId: "Grid", column: 0),
                await tools.GetCellText(row: -1, automationId: "Grid", column: 0),
                await tools.GetCellText(automationId: "Grid", column: 0, rowWhere: new DataGridRowWhereParams { ColumnKey = " ", Value = "x" }),
                await tools.GetCellText(automationId: "Grid", column: 0, rowWhere: new DataGridRowWhereParams { ColumnKey = "Title", Value = null }),
                await tools.GetCellText(
                    automationId: "Grid",
                    column: 0,
                    rowWhere: new DataGridRowWhereParams
                    {
                        ColumnKey = "Title",
                        Value = string.Empty,
                        Match = DataGridRowMatchModes.Contains,
                    }
                ),
                await tools.GetCellText(
                    automationId: "Grid",
                    column: 0,
                    rowWhere: new DataGridRowWhereParams
                    {
                        ColumnKey = "Title",
                        Value = "x",
                        Match = "regex",
                    }
                ),
                await tools.SelectRow("Title", "x", automationId: "Grid", match: "regex"),
                await tools.SelectRow("Title", string.Empty, automationId: "Grid", match: DataGridRowMatchModes.Contains),
            ];

            foreach (var bad in invalidCalls)
            {
                Assert.True(bad.IsError);
                using var doc = JsonDocument.Parse(GetText(bad));
                Assert.Equal(GraftErrorCodes.SelectorInvalid, doc.RootElement.GetProperty("code").GetString());
            }
        }
        finally
        {
            await hub.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static string GetText(CallToolResult result) => string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static async Task<GraftSession> CreateFakeSessionAsync(string pipeName)
    {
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
        var instance = Activator.CreateInstance(
            typeof(GraftSession),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: [process, connection, null],
            culture: null
        );
        return (GraftSession)instance!;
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
                                                AutomationId = "RowMilk",
                                                Enabled = true,
                                                Visible = true,
                                                Bounds = new ElementBounds(),
                                                Children =
                                                [
                                                    new TreeNode
                                                    {
                                                        ControlType = "Border",
                                                        Name = string.Empty,
                                                        AutomationId = "CardMilk",
                                                        Enabled = true,
                                                        Visible = true,
                                                        Bounds = new ElementBounds(),
                                                        Children =
                                                        [
                                                            new TreeNode
                                                            {
                                                                ControlType = "TextBlock",
                                                                Name = "Milk",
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
                                                                AutomationId = "DelMilk",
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
                                                        AutomationId = "CardEggs",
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

                if (request.Params is { } reqParams)
                {
                    recorded.Add((request.Method, reqParams.Clone()));
                }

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
