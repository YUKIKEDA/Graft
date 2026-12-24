using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Set a DataGrid cell value. Exactly one of <see cref="Row"/> / <see cref="RowWhere"/> and one of <see cref="Column"/> / <see cref="ColumnKey"/> is set.
/// </summary>
/// <param name="Target">DataGrid selector.</param>
/// <param name="Row">Zero-based row index, or <see langword="null"/> when using <paramref name="RowWhere"/>.</param>
/// <param name="Column">Zero-based column index, or <see langword="null"/> when using key.</param>
/// <param name="ColumnKey">Column Header string, or <see langword="null"/> when using index.</param>
/// <param name="Value">Replacement text.</param>
/// <param name="Redact">When <see langword="true"/>, mask <paramref name="Value"/> in logs, timelines, failure reports, and error messages.</param>
/// <param name="RowWhere">Optional text-condition row matcher, or <see langword="null"/> when using <paramref name="Row"/>.</param>
public sealed record SetCellValueOperation(
    Selector Target,
    int? Row,
    int? Column,
    string? ColumnKey,
    string Value,
    bool Redact = false,
    DataGridRowCondition? RowWhere = null
) : TimedScenarioOperation(ScenarioActions.SetCellValue);
