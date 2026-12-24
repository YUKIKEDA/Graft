using Graft.Core.Selectors;
using Graft.Protocol;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: select a DataGrid row by column Header key, cell value, and ordinal match mode.
/// </summary>
/// <param name="Target">DataGrid selector.</param>
/// <param name="ColumnKey">Column Header string.</param>
/// <param name="Value">Cell display text to match.</param>
/// <param name="Match">Ordinal match mode (<see cref="DataGridRowMatchModes.Exact"/> default, or <see cref="DataGridRowMatchModes.Contains"/>).</param>
public sealed record SelectRowOperation(Selector Target, string ColumnKey, string Value, string Match = DataGridRowMatchModes.Exact)
    : TimedScenarioOperation(ScenarioActions.SelectRow);
