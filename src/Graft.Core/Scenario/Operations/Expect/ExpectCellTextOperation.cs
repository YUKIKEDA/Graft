using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Expect DataGrid cell display text. Exactly one of <see cref="Row"/> / <see cref="RowWhere"/> and one of <see cref="Column"/> / <see cref="ColumnKey"/> is set.
/// </summary>
/// <param name="Target">DataGrid selector.</param>
/// <param name="Row">Zero-based row index, or <see langword="null"/> when using <paramref name="RowWhere"/>.</param>
/// <param name="Column">Zero-based column index, or <see langword="null"/> when using key.</param>
/// <param name="ColumnKey">Column Header string, or <see langword="null"/> when using index.</param>
/// <param name="Text">Expected cell text.</param>
/// <param name="RowWhere">Optional text-condition row matcher, or <see langword="null"/> when using <paramref name="Row"/>.</param>
public sealed record ExpectCellTextOperation(
    Selector Target,
    int? Row,
    int? Column,
    string? ColumnKey,
    string Text,
    DataGridRowCondition? RowWhere = null
) : TimedScenarioOperation(ScenarioActions.ExpectCellText);
