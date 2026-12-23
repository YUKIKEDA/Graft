using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.Protocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// DataGrid cell, row, header, and cell-text expectation MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Reads DataGrid cell display text by row and column index or Header key.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor columnKey).</param>
    /// <param name="columnKey">Column Header string (xor column).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result with text.</returns>
    [McpServerTool(Name = "graft_get_cell_text")]
    [Description("Get DataGrid cell text by row and column index or columnKey (Header) in the open session.")]
    public partial Task<CallToolResult> GetCellText(
        [Description("Zero-based row index.")] int row,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var normalizedKey = EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                var text = normalizedKey is null
                    ? await session.GetBy(selector).GetCellTextAsync(row, column!.Value, cancellationToken).ConfigureAwait(false)
                    : await session.GetBy(selector).GetCellTextAsync(row, normalizedKey, cancellationToken).ConfigureAwait(false);
                var payload = McpSelectors.ApplyTarget(new JsonObject { ["row"] = row, ["text"] = text }, selector);
                if (normalizedKey is null)
                {
                    payload["column"] = column;
                }
                else
                {
                    payload["columnKey"] = normalizedKey;
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Sets a DataGrid cell value by row and column index or Header key.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="value">Replacement text (CheckBox: True/False).</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor columnKey).</param>
    /// <param name="columnKey">Column Header string (xor column).</param>
    /// <param name="redact">When true, mask the value in logs, timelines, failure reports, and tool output.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_set_cell_value")]
    [Description("Set DataGrid cell value by row and column index or columnKey (Header) in the open session.")]
    public partial Task<CallToolResult> SetCellValue(
        [Description("Zero-based row index.")] int row,
        [Description("Replacement text (CheckBox: True/False).")] string value,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        [Description("When true, mask the value in logs, timelines, failure reports, and tool output.")] bool redact = false,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var normalizedKey = EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                if (normalizedKey is null)
                {
                    await session.GetBy(selector).SetCellValueAsync(row, column!.Value, value, redact, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await session.GetBy(selector).SetCellValueAsync(row, normalizedKey, value, redact, cancellationToken).ConfigureAwait(false);
                }

                var displayed = redact ? OperationLog.RedactedValue : value;
                var payload = McpSelectors.ApplyTarget(new JsonObject { ["row"] = row, ["value"] = displayed }, selector);
                if (normalizedKey is null)
                {
                    payload["column"] = column;
                }
                else
                {
                    payload["columnKey"] = normalizedKey;
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken,
            secretToScrub: redact ? value : null
        );

    /// <summary>
    /// Selects a DataGrid cell by row and column index or Header key.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor columnKey).</param>
    /// <param name="columnKey">Column Header string (xor column).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_select_cell")]
    [Description("selectCell on a DataGrid by row and column/columnKey in the open session.")]
    public partial Task<CallToolResult> SelectCell(
        [Description("Zero-based row index.")] int row,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var normalizedKey = EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                if (normalizedKey is null)
                {
                    await session.GetBy(selector).SelectCellAsync(row, column!.Value, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await session.GetBy(selector).SelectCellAsync(row, normalizedKey, cancellationToken).ConfigureAwait(false);
                }

                var payload = McpSelectors.ApplyTarget(new JsonObject { ["row"] = row }, selector);
                if (normalizedKey is null)
                {
                    payload["column"] = column;
                }
                else
                {
                    payload["columnKey"] = normalizedKey;
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Selects a DataGrid row by column Header key and cell value.
    /// </summary>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Exact cell display text.</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_select_row")]
    [Description("selectRow on a DataGrid by columnKey + value in the open session.")]
    public partial Task<CallToolResult> SelectRow(
        [Description("Column Header.")] string columnKey,
        [Description("Exact cell display text.")] string value,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).SelectRowAsync(columnKey, value, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["columnKey"] = columnKey, ["value"] = value }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Clicks a DataGrid column header (sort UI).
    /// </summary>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_click_column_header")]
    [Description("clickColumnHeader on a DataGrid in the open session.")]
    public partial Task<CallToolResult> ClickColumnHeader(
        [Description("Column Header.")] string columnKey,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).ClickColumnHeaderAsync(columnKey, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject { ["columnKey"] = columnKey }, selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Adds a DataGrid row.
    /// </summary>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_add_row")]
    [Description("addRow on a DataGrid in the open session.")]
    public partial Task<CallToolResult> AddRow(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).AddRowAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Deletes selected DataGrid rows.
    /// </summary>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_delete_selected_rows")]
    [Description("deleteSelectedRows on a DataGrid in the open session.")]
    public partial Task<CallToolResult> DeleteSelectedRows(
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).DeleteSelectedRowsAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(McpSelectors.ApplyTarget(new JsonObject(), selector));
            },
            cancellationToken
        );

    /// <summary>
    /// Expects DataGrid cell display text by row and column index or Header key.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="text">Expected cell text.</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor columnKey).</param>
    /// <param name="columnKey">Column Header string (xor column).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_cell_text")]
    [Description("Expect DataGrid cell text by row and column index or columnKey (Header) in the open session.")]
    public partial Task<CallToolResult> ExpectCellText(
        [Description("Zero-based row index.")] int row,
        [Description("Expected cell text.")] string text,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var normalizedKey = EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                if (normalizedKey is null)
                {
                    await session.GetBy(selector).ExpectCellTextAsync(row, column!.Value, text, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await session.GetBy(selector).ExpectCellTextAsync(row, normalizedKey, text, cancellationToken).ConfigureAwait(false);
                }

                var payload = McpSelectors.ApplyTarget(new JsonObject { ["row"] = row, ["text"] = text }, selector);
                if (normalizedKey is null)
                {
                    payload["column"] = column;
                }
                else
                {
                    payload["columnKey"] = normalizedKey;
                }

                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    private static string? EnsureColumnXor(int? column, string? columnKey)
    {
        var hasColumn = column is not null;
        var hasKey = !string.IsNullOrWhiteSpace(columnKey);
        if (hasColumn == hasKey)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Exactly one of column or columnKey is required.");
        }

        return hasKey ? columnKey : null;
    }
}
