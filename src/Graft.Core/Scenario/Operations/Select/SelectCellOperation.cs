using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: select a DataGrid cell by row (or <see cref="RowWhere"/>) and column index or Header key.
/// </summary>
/// <param name="Target">DataGrid selector.</param>
/// <param name="Row">Zero-based row index, or <see langword="null"/> when using <paramref name="RowWhere"/>.</param>
/// <param name="Column">Zero-based column index (xor <paramref name="ColumnKey"/>).</param>
/// <param name="ColumnKey">Column Header key (xor <paramref name="Column"/>).</param>
/// <param name="RowWhere">Optional text-condition row matcher (xor <paramref name="Row"/>).</param>
public sealed record SelectCellOperation(
    Selector Target,
    int? Row,
    int? Column = null,
    string? ColumnKey = null,
    DataGridRowCondition? RowWhere = null
) : TimedScenarioOperation(ScenarioActions.SelectCell);
