using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Framework-specific DataGrid cell text read/write by row and column index or Header key.
/// </summary>
/// <remarks>
/// Stays separate from <see cref="IDataGridOperator"/>. This slot also reads ListView/GridView cells.
/// Selection, header sort, and row add/delete stay on <see cref="IDataGridOperator"/>.
/// </remarks>
public interface IElementCellAccessor
{
    /// <summary>
    /// Returns the display text of the cell at <paramref name="row"/> on the DataGrid matched by
    /// <paramref name="selector"/>. Exactly one of <paramref name="column"/> /
    /// <paramref name="columnKey"/> must be set.
    /// </summary>
    /// <param name="selector">DataGrid selector (automationId required).</param>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index, or <see langword="null"/> when using key.</param>
    /// <param name="columnKey">Column Header string, or <see langword="null"/> when using index.</param>
    /// <returns>Cell display text (CheckBox: <c>True</c>/<c>False</c>).</returns>
    /// <exception cref="ElementResolveException">Selector / resolve failures.</exception>
    /// <exception cref="ElementActionException">Unsupported column or read failed.</exception>
    string GetCellText(ElementSelector selector, int row, int? column, string? columnKey);

    /// <summary>
    /// Returns the display text of the cell on the unique row matched by <paramref name="rowWhere"/> on the DataGrid matched by
    /// <paramref name="selector"/>. Exactly one of <paramref name="column"/> /
    /// <paramref name="columnKey"/> must be set.
    /// </summary>
    /// <param name="selector">DataGrid selector.</param>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="column">Zero-based column index, or <see langword="null"/> when using key.</param>
    /// <param name="columnKey">Column Header string, or <see langword="null"/> when using index.</param>
    /// <returns>Cell display text (CheckBox: <c>True</c>/<c>False</c>).</returns>
    /// <exception cref="ElementResolveException">Selector / resolve failures.</exception>
    /// <exception cref="ElementActionException">Unsupported target, unsupported column, or read failed.</exception>
    string GetCellText(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey) =>
        throw new ElementActionException(GraftErrorCodes.ActionFailed, $"getCellText with rowWhere is not supported by {GetType().Name}.");

    /// <summary>
    /// Edits the cell at <paramref name="row"/> via BeginEdit → value → CommitEdit.
    /// Exactly one of <paramref name="column"/> / <paramref name="columnKey"/> must be set.
    /// </summary>
    /// <param name="selector">DataGrid selector (automationId required).</param>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index, or <see langword="null"/> when using key.</param>
    /// <param name="columnKey">Column Header string, or <see langword="null"/> when using index.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <exception cref="ElementResolveException">Selector / resolve failures.</exception>
    /// <exception cref="ElementActionException">Not actionable, read-only, unsupported column, or the edit failed.</exception>
    void SetCellValue(ElementSelector selector, int row, int? column, string? columnKey, string value);

    /// <summary>
    /// Edits the cell on the unique row matched by <paramref name="rowWhere"/> via BeginEdit → value → CommitEdit.
    /// Exactly one of <paramref name="column"/> / <paramref name="columnKey"/> must be set.
    /// </summary>
    /// <param name="selector">DataGrid selector.</param>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="column">Zero-based column index, or <see langword="null"/> when using key.</param>
    /// <param name="columnKey">Column Header string, or <see langword="null"/> when using index.</param>
    /// <param name="value">Replacement text (CheckBox: <c>True</c>/<c>False</c>).</param>
    /// <exception cref="ElementResolveException">Selector / resolve failures.</exception>
    /// <exception cref="ElementActionException">Not actionable, read-only, unsupported target or column, or the edit failed.</exception>
    void SetCellValue(ElementSelector selector, DataGridRowCondition rowWhere, int? column, string? columnKey, string value) =>
        throw new ElementActionException(GraftErrorCodes.ActionFailed, $"setCellValue with rowWhere is not supported by {GetType().Name}.");
}

#endif
