using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Framework-specific DataGrid selection, sort header, and row CRUD operations.
/// </summary>
/// <remarks>
/// Stays separate from <see cref="IElementCellAccessor"/>. Cell text, including ListView reads, stays on that slot.
/// </remarks>
public interface IDataGridOperator
{
    /// <summary>
    /// Selects a single cell. Requires <c>SelectionUnit</c> Cell or CellOrRowHeader.
    /// Exactly one of <paramref name="column"/> / <paramref name="columnKey"/> must be set.
    /// </summary>
    /// <param name="selector">DataGrid selector.</param>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index, or <see langword="null"/> when using key.</param>
    /// <param name="columnKey">Column Header string, or <see langword="null"/> when using index.</param>
    void SelectCell(ElementSelector selector, int row, int? column, string? columnKey);

    /// <summary>
    /// Selects a single cell on the unique row matched by <paramref name="rowWhere"/>.
    /// Requires <c>SelectionUnit</c> Cell or CellOrRowHeader.
    /// Exactly one of <paramref name="column"/> / <paramref name="columnKey"/> must be set.
    /// </summary>
    /// <param name="selector">DataGrid selector.</param>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="column">Zero-based column index, or <see langword="null"/> when using key.</param>
    /// <param name="columnKey">Column Header string, or <see langword="null"/> when using index.</param>
    void SelectCell(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey) =>
        throw new ElementActionException(GraftErrorCodes.ActionFailed, $"selectCell with rowWhere is not supported by {GetType().Name}.");

    /// <summary>
    /// Selects the FullRow / SelectedItem whose cell at <paramref name="columnKey"/> equals
    /// <paramref name="value"/> (ordinal). Multiple matches → ambiguous.
    /// </summary>
    /// <param name="selector">DataGrid selector.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Exact cell display text.</param>
    void SelectRow(ElementSelector selector, string columnKey, string value);

    /// <summary>
    /// Selects the FullRow / SelectedItem whose cell at <paramref name="columnKey"/> matches
    /// <paramref name="value"/> using <paramref name="matchMode"/> (ordinal). Multiple matches → ambiguous.
    /// </summary>
    /// <param name="selector">DataGrid selector.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Cell display text to match.</param>
    /// <param name="matchMode">Ordinal match mode (<see cref="DataGridRowMatchModes.Exact"/> or <see cref="DataGridRowMatchModes.Contains"/>).</param>
    void SelectRow(ElementSelector selector, string columnKey, string value, string matchMode)
    {
        if (string.Equals(matchMode, DataGridRowMatchModes.Exact, StringComparison.Ordinal))
        {
            SelectRow(selector, columnKey, value);
            return;
        }

        throw new ElementActionException(GraftErrorCodes.ActionFailed, $"selectRow match mode '{matchMode}' is not supported by {GetType().Name}.");
    }

    /// <summary>
    /// Clicks the column header for <paramref name="columnKey"/> (user sort UI).
    /// </summary>
    /// <param name="selector">DataGrid selector.</param>
    /// <param name="columnKey">Column Header string.</param>
    void ClickColumnHeader(ElementSelector selector, string columnKey);

    /// <summary>
    /// Adds a new row (IEditableCollectionView.AddNew or collection Add).
    /// </summary>
    /// <param name="selector">DataGrid selector.</param>
    void AddRow(ElementSelector selector);

    /// <summary>
    /// Deletes currently selected rows from the ItemsSource collection.
    /// </summary>
    /// <param name="selector">DataGrid selector.</param>
    void DeleteSelectedRows(ElementSelector selector);
}

#endif
