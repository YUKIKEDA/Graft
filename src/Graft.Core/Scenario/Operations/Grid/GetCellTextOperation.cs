using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Read a DataGrid cell (result is not asserted; use expectCellText to verify).
/// Exactly one of <see cref="Row"/> / <see cref="RowWhere"/> and one of <see cref="Column"/> / <see cref="ColumnKey"/> is set.
/// </summary>
/// <param name="Target">DataGrid selector.</param>
/// <param name="Row">Zero-based row index, or <see langword="null"/> when using <paramref name="RowWhere"/>.</param>
/// <param name="Column">Zero-based column index, or <see langword="null"/> when using key.</param>
/// <param name="ColumnKey">Column Header string, or <see langword="null"/> when using index.</param>
/// <param name="RowWhere">Optional text-condition row matcher, or <see langword="null"/> when using <paramref name="Row"/>.</param>
public sealed record GetCellTextOperation(Selector Target, int? Row, int? Column, string? ColumnKey, DataGridRowCondition? RowWhere = null)
    : TimedScenarioOperation(ScenarioActions.GetCellText);
