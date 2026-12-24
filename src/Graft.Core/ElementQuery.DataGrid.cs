using System.Globalization;
using Graft.Core.Diagnostics;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// DataGrid cell, row, header, and cell-text expectation operations for <see cref="ElementQuery"/>.
/// </summary>
public sealed partial class ElementQuery
{
    /// <summary>
    /// Waits until the DataGrid is actionable, then returns cell display text by column index.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cell display text.</returns>
    /// <exception cref="GraftException">Wait, resolve, or getCellText failed.</exception>
    public Task<string> GetCellTextAsync(int row, int column, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        return GetCellTextCoreAsync(row, rowWhere: null, column, columnKey: null, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then returns cell display text by column Header.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cell display text.</returns>
    /// <exception cref="GraftException">Wait, resolve, or getCellText failed.</exception>
    public Task<string> GetCellTextAsync(int row, string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return GetCellTextCoreAsync(row, rowWhere: null, column: null, columnKey, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then returns cell display text on the row matched by <paramref name="rowWhere"/> using a column index.
    /// </summary>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cell display text.</returns>
    /// <exception cref="GraftException">Wait, resolve, or getCellText failed.</exception>
    public Task<string> GetCellTextAsync(DataGridRowCondition rowWhere, int column, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        rowWhere.Validate();
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        return GetCellTextCoreAsync(row: null, rowWhere, column, columnKey: null, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then returns cell display text on the row matched by <paramref name="rowWhere"/> using a column Header.
    /// </summary>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cell display text.</returns>
    /// <exception cref="GraftException">Wait, resolve, or getCellText failed.</exception>
    public Task<string> GetCellTextAsync(DataGridRowCondition rowWhere, string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        rowWhere.Validate();
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return GetCellTextCoreAsync(row: null, rowWhere, column: null, columnKey, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then sets a cell by column index.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setCellValue failed.</exception>
    public Task SetCellValueAsync(int row, int column, string value, CancellationToken cancellationToken = default) =>
        SetCellValueAsync(row, column, value, redact: false, cancellationToken);

    /// <summary>
    /// Waits until the DataGrid is actionable, then sets a cell by column index.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <param name="redact">When <see langword="true"/>, mask <paramref name="value"/> in logs, timelines, failure reports, and error messages.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setCellValue failed.</exception>
    public Task SetCellValueAsync(int row, int column, string value, bool redact, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        return SetCellValueCoreAsync(row, rowWhere: null, column, columnKey: null, value, redact, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then sets a cell by column Header.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setCellValue failed.</exception>
    public Task SetCellValueAsync(int row, string columnKey, string value, CancellationToken cancellationToken = default) =>
        SetCellValueAsync(row, columnKey, value, redact: false, cancellationToken);

    /// <summary>
    /// Waits until the DataGrid is actionable, then sets a cell by column Header.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <param name="redact">When <see langword="true"/>, mask <paramref name="value"/> in logs, timelines, failure reports, and error messages.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setCellValue failed.</exception>
    public Task SetCellValueAsync(int row, string columnKey, string value, bool redact, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return SetCellValueCoreAsync(row, rowWhere: null, column: null, columnKey, value, redact, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then sets a cell on the row matched by <paramref name="rowWhere"/> using a column index.
    /// </summary>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setCellValue failed.</exception>
    public Task SetCellValueAsync(DataGridRowCondition rowWhere, int column, string value, CancellationToken cancellationToken = default) =>
        SetCellValueAsync(rowWhere, column, value, redact: false, cancellationToken);

    /// <summary>
    /// Waits until the DataGrid is actionable, then sets a cell on the row matched by <paramref name="rowWhere"/> using a column index.
    /// </summary>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <param name="redact">When <see langword="true"/>, mask <paramref name="value"/> in logs, timelines, failure reports, and error messages.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setCellValue failed.</exception>
    public Task SetCellValueAsync(DataGridRowCondition rowWhere, int column, string value, bool redact, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        rowWhere.Validate();
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        return SetCellValueCoreAsync(row: null, rowWhere, column, columnKey: null, value, redact, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then sets a cell on the row matched by <paramref name="rowWhere"/> using a column Header.
    /// </summary>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setCellValue failed.</exception>
    public Task SetCellValueAsync(DataGridRowCondition rowWhere, string columnKey, string value, CancellationToken cancellationToken = default) =>
        SetCellValueAsync(rowWhere, columnKey, value, redact: false, cancellationToken);

    /// <summary>
    /// Waits until the DataGrid is actionable, then sets a cell on the row matched by <paramref name="rowWhere"/> using a column Header.
    /// </summary>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <param name="redact">When <see langword="true"/>, mask <paramref name="value"/> in logs, timelines, failure reports, and error messages.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">Wait, resolve, or setCellValue failed.</exception>
    public Task SetCellValueAsync(
        DataGridRowCondition rowWhere,
        string columnKey,
        string value,
        bool redact,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        rowWhere.Validate();
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return SetCellValueCoreAsync(row: null, rowWhere, column: null, columnKey, value, redact, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then selects a cell by column index.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectCell succeeds.</returns>
    public Task SelectCellAsync(int row, int column, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        return SelectCellCoreAsync(row, rowWhere: null, column, columnKey: null, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then selects a cell by column Header.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectCell succeeds.</returns>
    public Task SelectCellAsync(int row, string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return SelectCellCoreAsync(row, rowWhere: null, column: null, columnKey, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then selects a cell on the row matched by <paramref name="rowWhere"/> using a column index.
    /// </summary>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectCell succeeds.</returns>
    public Task SelectCellAsync(DataGridRowCondition rowWhere, int column, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        rowWhere.Validate();
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        return SelectCellCoreAsync(row: null, rowWhere, column, columnKey: null, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then selects a cell on the row matched by <paramref name="rowWhere"/> using a column Header.
    /// </summary>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectCell succeeds.</returns>
    public Task SelectCellAsync(DataGridRowCondition rowWhere, string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        rowWhere.Validate();
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return SelectCellCoreAsync(row: null, rowWhere, column: null, columnKey, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then selects the row whose cell at
    /// <paramref name="columnKey"/> equals <paramref name="value"/>.
    /// </summary>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Exact cell display text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectRow succeeds.</returns>
    public Task SelectRowAsync(string columnKey, string value, CancellationToken cancellationToken = default) =>
        SelectRowAsync(columnKey, value, DataGridRowMatchModes.Exact, cancellationToken);

    /// <summary>
    /// Waits until the DataGrid is actionable, then selects the row whose cell at
    /// <paramref name="columnKey"/> matches <paramref name="value"/> using <paramref name="match"/>.
    /// </summary>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Cell display text to match.</param>
    /// <param name="match">Ordinal match mode (<see cref="DataGridRowMatchModes.Exact"/> or <see cref="DataGridRowMatchModes.Contains"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectRow succeeds.</returns>
    public Task SelectRowAsync(string columnKey, string value, string match, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        ArgumentNullException.ThrowIfNull(value);
        AgentConnection.ValidateRowMatchMode(match, value);
        var conditionLabel = string.Equals(match, DataGridRowMatchModes.Exact, StringComparison.Ordinal)
            ? $"{columnKey}={value}"
            : $"{columnKey}({match})={value}";
        return RunActionAsync(
            FailureSteps.SelectRow,
            id => _session.Connection.SelectRowAsync(id, columnKey, value, match, cancellationToken),
            cancellationToken,
            detail: id => $"{id}[{conditionLabel}]"
        );
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then clicks a column header (sort UI).
    /// </summary>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when clickColumnHeader succeeds.</returns>
    public Task ClickColumnHeaderAsync(string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return RunActionAsync(
            FailureSteps.ClickColumnHeader,
            id => _session.Connection.ClickColumnHeaderAsync(id, columnKey, cancellationToken),
            cancellationToken,
            detail: id => $"{id}:{columnKey}"
        );
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then adds a new row.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when addRow succeeds.</returns>
    public Task AddRowAsync(CancellationToken cancellationToken = default) =>
        RunActionAsync(FailureSteps.AddRow, id => _session.Connection.AddRowAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// Waits until the DataGrid is actionable, then deletes selected rows.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when deleteSelectedRows succeeds.</returns>
    public Task DeleteSelectedRowsAsync(CancellationToken cancellationToken = default) =>
        RunActionAsync(FailureSteps.DeleteSelectedRows, id => _session.Connection.DeleteSelectedRowsAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// Waits until the DataGrid cell text equals <paramref name="expectedText"/> (column index).
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="expectedText">Expected cell display text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the text differs;
    /// <c>action.timeout</c> when the cell never matches in time.
    /// </exception>
    public Task ExpectCellTextAsync(int row, int column, string expectedText, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentNullException.ThrowIfNull(expectedText);
        return ExpectCellTextCoreAsync(row, rowWhere: null, column, columnKey: null, expectedText, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid cell text equals <paramref name="expectedText"/> (column Header).
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="expectedText">Expected cell display text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the text differs;
    /// <c>action.timeout</c> when the cell never matches in time.
    /// </exception>
    public Task ExpectCellTextAsync(int row, string columnKey, string expectedText, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        ArgumentNullException.ThrowIfNull(expectedText);
        return ExpectCellTextCoreAsync(row, rowWhere: null, column: null, columnKey, expectedText, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid cell text on the row matched by <paramref name="rowWhere"/> equals <paramref name="expectedText"/> (column index).
    /// </summary>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="expectedText">Expected cell display text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the text differs;
    /// <c>action.timeout</c> when the host, row, or column never appears in time;
    /// <c>action.failed</c>, <c>element.ambiguous</c>, <c>selector.invalid</c>, or <c>element.notActionable</c> immediately on non-retriable failures.
    /// </exception>
    public Task ExpectCellTextAsync(DataGridRowCondition rowWhere, int column, string expectedText, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        rowWhere.Validate();
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentNullException.ThrowIfNull(expectedText);
        return ExpectCellTextCoreAsync(row: null, rowWhere, column, columnKey: null, expectedText, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid cell text on the row matched by <paramref name="rowWhere"/> equals <paramref name="expectedText"/> (column Header).
    /// </summary>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="expectedText">Expected cell display text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the expectation holds.</returns>
    /// <exception cref="GraftException">
    /// <c>expect.failed</c> when the text differs;
    /// <c>action.timeout</c> when the host, row, or column never appears in time;
    /// <c>action.failed</c>, <c>element.ambiguous</c>, <c>selector.invalid</c>, or <c>element.notActionable</c> immediately on non-retriable failures.
    /// </exception>
    public Task ExpectCellTextAsync(
        DataGridRowCondition rowWhere,
        string columnKey,
        string expectedText,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        rowWhere.Validate();
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        ArgumentNullException.ThrowIfNull(expectedText);
        return ExpectCellTextCoreAsync(row: null, rowWhere, column: null, columnKey, expectedText, cancellationToken);
    }

    private Task<string> GetCellTextCoreAsync(
        int? row,
        DataGridRowCondition? rowWhere,
        int? column,
        string? columnKey,
        CancellationToken cancellationToken
    )
    {
        var rowLabel = rowWhere is not null ? rowWhere.FormatDetail() : row!.Value.ToString(CultureInfo.InvariantCulture);
        return RunActionAsync(
            FailureSteps.GetCellText,
            id =>
                rowWhere is not null
                    ? (
                        columnKey is null
                            ? _session.Connection.GetCellTextAsync(id, rowWhere, column!.Value, cancellationToken)
                            : _session.Connection.GetCellTextAsync(id, rowWhere, columnKey, cancellationToken)
                    )
                    : (
                        columnKey is null
                            ? _session.Connection.GetCellTextAsync(id, row!.Value, column!.Value, cancellationToken)
                            : _session.Connection.GetCellTextAsync(id, row!.Value, columnKey, cancellationToken)
                    ),
            cancellationToken,
            detail: (id, _) => columnKey is null ? $"{id}[{rowLabel},{column}]" : $"{id}[{rowLabel},{columnKey}]"
        );
    }

    private Task SetCellValueCoreAsync(
        int? row,
        DataGridRowCondition? rowWhere,
        int? column,
        string? columnKey,
        string value,
        bool redact,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        if (redact)
        {
            Scenario.ScenarioExecutionScope.Current?.RecordRedactedSecret(value);
        }

        var recorded = redact ? OperationLog.RedactedValue : value;
        var rowLabel = rowWhere is not null ? rowWhere.FormatDetail() : row!.Value.ToString(CultureInfo.InvariantCulture);
        return RunActionAsync(
            FailureSteps.SetCellValue,
            id =>
                rowWhere is not null
                    ? (
                        columnKey is null
                            ? _session.Connection.SetCellValueAsync(id, rowWhere, column!.Value, value, cancellationToken)
                            : _session.Connection.SetCellValueAsync(id, rowWhere, columnKey, value, cancellationToken)
                    )
                    : (
                        columnKey is null
                            ? _session.Connection.SetCellValueAsync(id, row!.Value, column!.Value, value, cancellationToken)
                            : _session.Connection.SetCellValueAsync(id, row!.Value, columnKey, value, cancellationToken)
                    ),
            cancellationToken,
            expected: recorded,
            detail: id => columnKey is null ? $"{id}[{rowLabel},{column}]={recorded}" : $"{id}[{rowLabel},{columnKey}]={recorded}",
            secretToScrub: redact ? value : null
        );
    }

    private Task SelectCellCoreAsync(int? row, DataGridRowCondition? rowWhere, int? column, string? columnKey, CancellationToken cancellationToken)
    {
        var rowLabel = rowWhere is not null ? rowWhere.FormatDetail() : row!.Value.ToString(CultureInfo.InvariantCulture);
        return RunActionAsync(
            FailureSteps.SelectCell,
            id =>
                rowWhere is not null
                    ? (
                        columnKey is null
                            ? _session.Connection.SelectCellAsync(id, rowWhere, column!.Value, cancellationToken)
                            : _session.Connection.SelectCellAsync(id, rowWhere, columnKey, cancellationToken)
                    )
                    : (
                        columnKey is null
                            ? _session.Connection.SelectCellAsync(id, row!.Value, column!.Value, cancellationToken)
                            : _session.Connection.SelectCellAsync(id, row!.Value, columnKey, cancellationToken)
                    ),
            cancellationToken,
            detail: id => columnKey is null ? $"{id}[{rowLabel},{column}]" : $"{id}[{rowLabel},{columnKey}]"
        );
    }

    private async Task ExpectCellTextCoreAsync(
        int? row,
        DataGridRowCondition? rowWhere,
        int? column,
        string? columnKey,
        string expectedText,
        CancellationToken cancellationToken
    )
    {
        if (_call.Value is null)
        {
            await InCallAsync(async () =>
                {
                    await ExpectCellTextCoreAsync(row, rowWhere, column, columnKey, expectedText, cancellationToken).ConfigureAwait(false);
                    return true;
                })
                .ConfigureAwait(false);
            return;
        }

        ArgumentNullException.ThrowIfNull(expectedText);
        var timeout = _session.WaitOptions.ResolvedExpectTimeout;
        SelectorQuery? host = null;
        string? lastActual = null;
        TreeNode? lastRoot = null;
        var sawCell = false;
        var matched = await PollUntilAsync(
                timeout,
                async ct =>
                {
                    try
                    {
                        if (host is null)
                        {
                            var tree = await _session.Connection.GetTreeAsync(ct).ConfigureAwait(false);
                            lastRoot = tree.Root;
                            var node = ResolveNode(tree.Root);
                            if (!node.Enabled || !node.Visible)
                            {
                                return false;
                            }

                            host = TargetFor(node);
                        }
                        else
                        {
                            // Clear poll-1 tree snapshots so success baselines and timeout reports never reuse stale trees.
                            lastRoot = null;
                            Call.SuccessRoot = null;
                        }

                        var actual = rowWhere is not null
                            ? (
                                columnKey is null
                                    ? await _session.Connection.GetCellTextAsync(host, rowWhere, column!.Value, ct).ConfigureAwait(false)
                                    : await _session.Connection.GetCellTextAsync(host, rowWhere, columnKey, ct).ConfigureAwait(false)
                            )
                            : (
                                columnKey is null
                                    ? await _session.Connection.GetCellTextAsync(host, row!.Value, column!.Value, ct).ConfigureAwait(false)
                                    : await _session.Connection.GetCellTextAsync(host, row!.Value, columnKey, ct).ConfigureAwait(false)
                            );
                        sawCell = true;
                        if (string.Equals(actual, expectedText, StringComparison.Ordinal))
                        {
                            await RecordSuccessAsync(FailureSteps.ExpectCellText, expectedText, ct).ConfigureAwait(false);
                            return true;
                        }

                        lastActual = actual;
                        return false;
                    }
                    catch (GraftException ex) when (rowWhere is null && ex.Code is GraftErrorCodes.ElementNotFound or GraftErrorCodes.ActionFailed)
                    {
                        if (ex.Code is GraftErrorCodes.ElementNotFound)
                        {
                            host = null;
                        }

                        // Still waiting for the cell / grid to be ready.
                        return false;
                    }
                    catch (GraftException ex) when (rowWhere is not null && ex.Code is GraftErrorCodes.ElementNotFound)
                    {
                        host = null;

                        // Host, matching row, or column is not ready yet.
                        return false;
                    }
                    catch (GraftException ex)
                        when (rowWhere is not null
                            && ex.Report is null
                            && ex.Code
                                is GraftErrorCodes.ActionFailed
                                    or GraftErrorCodes.ElementAmbiguous
                                    or GraftErrorCodes.SelectorInvalid
                                    or GraftErrorCodes.ElementNotActionable
                        )
                    {
                        throw await CreateFailureAsync(
                                ex.Code,
                                ex.Message,
                                FailureSteps.ExpectCellText,
                                expected: expectedText,
                                treeRoot: lastRoot,
                                innerException: ex,
                                cancellationToken: ct
                            )
                            .ConfigureAwait(false);
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        if (matched)
        {
            return;
        }

        if (sawCell && lastActual is not null)
        {
            throw await CreateFailureAsync(
                    GraftErrorCodes.ExpectFailed,
                    $"Expected cell text '{expectedText}' but was '{lastActual}'.",
                    FailureSteps.ExpectCellText,
                    expected: expectedText,
                    actual: lastActual,
                    timedOut: true,
                    treeRoot: lastRoot,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }

        throw await CreateFailureAsync(
                GraftErrorCodes.ActionTimeout,
                string.Create(CultureInfo.InvariantCulture, $"Timed out after {timeout.TotalSeconds:0.###}s waiting for cell text '{expectedText}'."),
                FailureSteps.ExpectCellText,
                expected: expectedText,
                timedOut: true,
                treeRoot: lastRoot,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
    }
}
