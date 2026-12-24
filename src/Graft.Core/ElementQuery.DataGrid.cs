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
        return GetCellTextCoreAsync(row, column, columnKey: null, cancellationToken);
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
        return GetCellTextCoreAsync(row, column: null, columnKey, cancellationToken);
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
        return SetCellValueCoreAsync(row, column, columnKey: null, value, redact, cancellationToken);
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
        return SetCellValueCoreAsync(row, column: null, columnKey, value, redact, cancellationToken);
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
        return SelectCellCoreAsync(row, column, columnKey: null, cancellationToken);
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
        return SelectCellCoreAsync(row, column: null, columnKey, cancellationToken);
    }

    /// <summary>
    /// Waits until the DataGrid is actionable, then selects the row whose cell at
    /// <paramref name="columnKey"/> equals <paramref name="value"/>.
    /// </summary>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Exact cell display text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectRow succeeds.</returns>
    public Task SelectRowAsync(string columnKey, string value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        ArgumentNullException.ThrowIfNull(value);
        return RunActionAsync(
            FailureSteps.SelectRow,
            id => _session.Connection.SelectRowAsync(id, columnKey, value, cancellationToken),
            cancellationToken,
            detail: id => $"{id}[{columnKey}={value}]"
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
        return ExpectCellTextCoreAsync(row, column, columnKey: null, expectedText, cancellationToken);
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
        return ExpectCellTextCoreAsync(row, column: null, columnKey, expectedText, cancellationToken);
    }

    private Task<string> GetCellTextCoreAsync(int row, int? column, string? columnKey, CancellationToken cancellationToken) =>
        RunActionAsync(
            FailureSteps.GetCellText,
            id =>
                columnKey is null
                    ? _session.Connection.GetCellTextAsync(id, row, column!.Value, cancellationToken)
                    : _session.Connection.GetCellTextAsync(id, row, columnKey, cancellationToken),
            cancellationToken,
            detail: (id, _) => columnKey is null ? $"{id}[{row},{column}]" : $"{id}[{row},{columnKey}]"
        );

    private Task SetCellValueCoreAsync(int row, int? column, string? columnKey, string value, bool redact, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (redact)
        {
            Scenario.ScenarioExecutionScope.Current?.RecordRedactedSecret(value);
        }

        var recorded = redact ? OperationLog.RedactedValue : value;
        return RunActionAsync(
            FailureSteps.SetCellValue,
            id =>
                columnKey is null
                    ? _session.Connection.SetCellValueAsync(id, row, column!.Value, value, cancellationToken)
                    : _session.Connection.SetCellValueAsync(id, row, columnKey, value, cancellationToken),
            cancellationToken,
            expected: recorded,
            detail: id => columnKey is null ? $"{id}[{row},{column}]={recorded}" : $"{id}[{row},{columnKey}]={recorded}",
            secretToScrub: redact ? value : null
        );
    }

    private Task SelectCellCoreAsync(int row, int? column, string? columnKey, CancellationToken cancellationToken) =>
        RunActionAsync(
            FailureSteps.SelectCell,
            id =>
                columnKey is null
                    ? _session.Connection.SelectCellAsync(id, row, column!.Value, cancellationToken)
                    : _session.Connection.SelectCellAsync(id, row, columnKey, cancellationToken),
            cancellationToken,
            detail: id => columnKey is null ? $"{id}[{row},{column}]" : $"{id}[{row},{columnKey}]"
        );

    private async Task ExpectCellTextCoreAsync(int row, int? column, string? columnKey, string expectedText, CancellationToken cancellationToken)
    {
        if (_call.Value is null)
        {
            await InCallAsync(async () =>
                {
                    await ExpectCellTextCoreAsync(row, column, columnKey, expectedText, cancellationToken).ConfigureAwait(false);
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

                        var actual = columnKey is null
                            ? await _session.Connection.GetCellTextAsync(host, row, column!.Value, ct).ConfigureAwait(false)
                            : await _session.Connection.GetCellTextAsync(host, row, columnKey, ct).ConfigureAwait(false);
                        sawCell = true;
                        if (string.Equals(actual, expectedText, StringComparison.Ordinal))
                        {
                            await RecordSuccessAsync(FailureSteps.ExpectCellText, expectedText, ct).ConfigureAwait(false);
                            return true;
                        }

                        lastActual = actual;
                        return false;
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.ElementNotFound or GraftErrorCodes.ActionFailed)
                    {
                        if (ex.Code is GraftErrorCodes.ElementNotFound)
                        {
                            host = null;
                        }

                        // Still waiting for the cell / grid to be ready.
                        return false;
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
