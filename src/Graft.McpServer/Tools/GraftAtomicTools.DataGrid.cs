using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Diagnostics;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// DataGrid cell, row, header, and cell-text expectation MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Reads DataGrid cell display text by row (or <paramref name="rowWhere"/>) and column index or Header key.
    /// </summary>
    /// <param name="row">Zero-based row index (xor <paramref name="rowWhere"/>).</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor <paramref name="columnKey"/>).</param>
    /// <param name="columnKey">Column Header string (xor <paramref name="column"/>).</param>
    /// <param name="rowWhere">Optional text-condition row matcher (xor <paramref name="row"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result with text.</returns>
    [McpServerTool(Name = "graft_get_cell_text")]
    [Description("Get DataGrid cell text by row or rowWhere and column index or columnKey (Header) in the open session.")]
    public partial Task<CallToolResult> GetCellText(
        [Description("Zero-based row index (xor rowWhere).")] int? row = null,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        [Description("Text-condition row matcher (xor row).")] DataGridRowWhereParams? rowWhere = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var (resolvedRow, resolvedRowWhere) = EnsureRowXor(row, rowWhere);
                var normalizedKey = EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                var text = resolvedRowWhere is not null
                    ? (
                        normalizedKey is null
                            ? await query.GetCellTextAsync(resolvedRowWhere, column!.Value, cancellationToken).ConfigureAwait(false)
                            : await query.GetCellTextAsync(resolvedRowWhere, normalizedKey, cancellationToken).ConfigureAwait(false)
                    )
                    : (
                        normalizedKey is null
                            ? await query.GetCellTextAsync(resolvedRow!.Value, column!.Value, cancellationToken).ConfigureAwait(false)
                            : await query.GetCellTextAsync(resolvedRow!.Value, normalizedKey, cancellationToken).ConfigureAwait(false)
                    );

                var payload = McpSelectors.ApplyTarget(new JsonObject { ["text"] = text }, selector);
                ApplyRowAndColumn(payload, resolvedRow, resolvedRowWhere, column, normalizedKey);
                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Sets a DataGrid cell value by row (or <paramref name="rowWhere"/>) and column index or Header key.
    /// </summary>
    /// <param name="value">Replacement text (CheckBox: True/False).</param>
    /// <param name="row">Zero-based row index (xor <paramref name="rowWhere"/>).</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor <paramref name="columnKey"/>).</param>
    /// <param name="columnKey">Column Header string (xor <paramref name="column"/>).</param>
    /// <param name="redact">When true, mask the value in logs, timelines, failure reports, and tool output.</param>
    /// <param name="rowWhere">Optional text-condition row matcher (xor <paramref name="row"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_set_cell_value")]
    [Description("Set DataGrid cell value by row or rowWhere and column index or columnKey (Header) in the open session.")]
    public partial Task<CallToolResult> SetCellValue(
        [Description("Replacement text (CheckBox: True/False).")] string value,
        [Description("Zero-based row index (xor rowWhere).")] int? row = null,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        [Description("When true, mask the value in logs, timelines, failure reports, and tool output.")] bool redact = false,
        [Description("Text-condition row matcher (xor row).")] DataGridRowWhereParams? rowWhere = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var (resolvedRow, resolvedRowWhere) = EnsureRowXor(row, rowWhere);
                var normalizedKey = EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                if (resolvedRowWhere is not null)
                {
                    if (normalizedKey is null)
                    {
                        await query.SetCellValueAsync(resolvedRowWhere, column!.Value, value, redact, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await query.SetCellValueAsync(resolvedRowWhere, normalizedKey, value, redact, cancellationToken).ConfigureAwait(false);
                    }
                }
                else if (normalizedKey is null)
                {
                    await query.SetCellValueAsync(resolvedRow!.Value, column!.Value, value, redact, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await query.SetCellValueAsync(resolvedRow!.Value, normalizedKey, value, redact, cancellationToken).ConfigureAwait(false);
                }

                var displayed = redact ? OperationLog.RedactedValue : value;
                var payload = McpSelectors.ApplyTarget(new JsonObject { ["value"] = displayed }, selector);
                ApplyRowAndColumn(payload, resolvedRow, resolvedRowWhere, column, normalizedKey);
                return ToolResults.Ok(payload);
            },
            cancellationToken,
            secretToScrub: redact ? value : null
        );

    /// <summary>
    /// Selects a DataGrid cell by row (or <paramref name="rowWhere"/>) and column index or Header key.
    /// </summary>
    /// <param name="row">Zero-based row index (xor <paramref name="rowWhere"/>).</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor <paramref name="columnKey"/>).</param>
    /// <param name="columnKey">Column Header string (xor <paramref name="column"/>).</param>
    /// <param name="rowWhere">Optional text-condition row matcher (xor <paramref name="row"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_select_cell")]
    [Description("selectCell on a DataGrid by row or rowWhere and column/columnKey in the open session.")]
    public partial Task<CallToolResult> SelectCell(
        [Description("Zero-based row index (xor rowWhere).")] int? row = null,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        [Description("Text-condition row matcher (xor row).")] DataGridRowWhereParams? rowWhere = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var (resolvedRow, resolvedRowWhere) = EnsureRowXor(row, rowWhere);
                var normalizedKey = EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                if (resolvedRowWhere is not null)
                {
                    if (normalizedKey is null)
                    {
                        await query.SelectCellAsync(resolvedRowWhere, column!.Value, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await query.SelectCellAsync(resolvedRowWhere, normalizedKey, cancellationToken).ConfigureAwait(false);
                    }
                }
                else if (normalizedKey is null)
                {
                    await query.SelectCellAsync(resolvedRow!.Value, column!.Value, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await query.SelectCellAsync(resolvedRow!.Value, normalizedKey, cancellationToken).ConfigureAwait(false);
                }

                var payload = McpSelectors.ApplyTarget(new JsonObject(), selector);
                ApplyRowAndColumn(payload, resolvedRow, resolvedRowWhere, column, normalizedKey);
                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    /// <summary>
    /// Selects a DataGrid row by column Header key, cell value, and optional ordinal match mode.
    /// </summary>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Cell display text to match.</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="match">Optional match mode (<see cref="DataGridRowMatchModes.Exact"/> default, or <see cref="DataGridRowMatchModes.Contains"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_select_row")]
    [Description("selectRow on a DataGrid by columnKey + value (exact or contains) in the open session.")]
    public partial Task<CallToolResult> SelectRow(
        [Description("Column Header.")] string columnKey,
        [Description("Cell display text to match.")] string value,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Match mode: 'exact' (default) or 'contains'.")] string match = "exact",
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                EnsureValidMatchMode(match, value, "match", "value");
                var selector = McpSelectors.Require(automationId, target);
                await session.GetBy(selector).SelectRowAsync(columnKey, value, match, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(
                    McpSelectors.ApplyTarget(
                        new JsonObject
                        {
                            ["columnKey"] = columnKey,
                            ["value"] = value,
                            ["match"] = match,
                        },
                        selector
                    )
                );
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
    /// Expects DataGrid cell display text by row (or <paramref name="rowWhere"/>) and column index or Header key.
    /// </summary>
    /// <param name="text">Expected cell text.</param>
    /// <param name="row">Zero-based row index (xor <paramref name="rowWhere"/>).</param>
    /// <param name="automationId">DataGrid automation id.</param>
    /// <param name="target">Public selector. Omit when <paramref name="automationId"/> is set.</param>
    /// <param name="column">Zero-based column index (xor <paramref name="columnKey"/>).</param>
    /// <param name="columnKey">Column Header string (xor <paramref name="column"/>).</param>
    /// <param name="rowWhere">Optional text-condition row matcher (xor <paramref name="row"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_expect_cell_text")]
    [Description("Expect DataGrid cell text by row or rowWhere and column index or columnKey (Header) in the open session.")]
    public partial Task<CallToolResult> ExpectCellText(
        [Description("Expected cell text.")] string text,
        [Description("Zero-based row index (xor rowWhere).")] int? row = null,
        [Description("Target automation id. Omit when target is set.")] string? automationId = null,
        [Description("Public selector. Omit when automationId is set.")] Selector? target = null,
        [Description("Column index (xor columnKey).")] int? column = null,
        [Description("Column Header (xor column).")] string? columnKey = null,
        [Description("Text-condition row matcher (xor row).")] DataGridRowWhereParams? rowWhere = null,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var (resolvedRow, resolvedRowWhere) = EnsureRowXor(row, rowWhere);
                var normalizedKey = EnsureColumnXor(column, columnKey);
                var selector = McpSelectors.Require(automationId, target);
                var query = session.GetBy(selector);
                if (resolvedRowWhere is not null)
                {
                    if (normalizedKey is null)
                    {
                        await query.ExpectCellTextAsync(resolvedRowWhere, column!.Value, text, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await query.ExpectCellTextAsync(resolvedRowWhere, normalizedKey, text, cancellationToken).ConfigureAwait(false);
                    }
                }
                else if (normalizedKey is null)
                {
                    await query.ExpectCellTextAsync(resolvedRow!.Value, column!.Value, text, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await query.ExpectCellTextAsync(resolvedRow!.Value, normalizedKey, text, cancellationToken).ConfigureAwait(false);
                }

                var payload = McpSelectors.ApplyTarget(new JsonObject { ["text"] = text }, selector);
                ApplyRowAndColumn(payload, resolvedRow, resolvedRowWhere, column, normalizedKey);
                return ToolResults.Ok(payload);
            },
            cancellationToken
        );

    private static (int? Row, DataGridRowCondition? RowWhere) EnsureRowXor(int? row, DataGridRowWhereParams? rowWhere)
    {
        var hasRow = row is not null;
        var hasRowWhere = rowWhere is not null;
        if (hasRow == hasRowWhere)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Exactly one of row or rowWhere is required.");
        }

        if (hasRow)
        {
            if (row < 0)
            {
                throw new GraftException(GraftErrorCodes.SelectorInvalid, "row must be a non-negative integer.");
            }

            return (row, null);
        }

        var raw = rowWhere!;
        if (string.IsNullOrWhiteSpace(raw.ColumnKey))
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "rowWhere.columnKey must be a non-empty string.");
        }

        if (raw.Value is null)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "rowWhere.value is required.");
        }

        var match = raw.Match ?? DataGridRowMatchModes.Exact;
        EnsureValidMatchMode(match, raw.Value, "rowWhere.match", "rowWhere.value");
        return (null, new DataGridRowCondition(raw.ColumnKey, raw.Value, match));
    }

    private static void EnsureValidMatchMode(string? match, string? value, string matchField, string valueField)
    {
        if (!DataGridRowMatchModes.IsValid(match))
        {
            throw new GraftException(
                GraftErrorCodes.SelectorInvalid,
                $"{matchField} must be '{DataGridRowMatchModes.Exact}' or '{DataGridRowMatchModes.Contains}'."
            );
        }

        if (string.Equals(match, DataGridRowMatchModes.Contains, StringComparison.Ordinal) && string.IsNullOrEmpty(value))
        {
            throw new GraftException(
                GraftErrorCodes.SelectorInvalid,
                $"{valueField} must be non-empty when {matchField} is '{DataGridRowMatchModes.Contains}'."
            );
        }
    }

    private static void ApplyRowAndColumn(JsonObject payload, int? row, DataGridRowCondition? rowWhere, int? column, string? normalizedKey)
    {
        if (rowWhere is not null)
        {
            payload["rowWhere"] = new JsonObject
            {
                ["columnKey"] = rowWhere.ColumnKey,
                ["value"] = rowWhere.Value,
                ["match"] = rowWhere.Match,
            };
        }
        else
        {
            payload["row"] = row!.Value;
        }

        if (normalizedKey is null)
        {
            payload["column"] = column;
        }
        else
        {
            payload["columnKey"] = normalizedKey;
        }
    }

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
