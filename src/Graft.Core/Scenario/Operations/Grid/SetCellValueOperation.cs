using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Set a DataGrid cell value. Exactly one of <see cref="Column"/> / <see cref="ColumnKey"/> is set.
/// </summary>
/// <param name="Target">DataGrid automation id.</param>
/// <param name="Row">Zero-based row index.</param>
/// <param name="Column">Zero-based column index, or <see langword="null"/> when using key.</param>
/// <param name="ColumnKey">Column Header string, or <see langword="null"/> when using index.</param>
/// <param name="Value">Replacement text.</param>
/// <param name="Redact">When <see langword="true"/>, mask <paramref name="Value"/> in logs, timelines, failure reports, and error messages.</param>
public sealed record SetCellValueOperation(Selector Target, int Row, int? Column, string? ColumnKey, string Value, bool Redact = false)
    : TimedScenarioOperation(ScenarioActions.SetCellValue);
