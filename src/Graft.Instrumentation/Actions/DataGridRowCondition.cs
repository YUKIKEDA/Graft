using Graft.Protocol;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Text-condition row matcher passed to <see cref="IDataGridOperator"/> and <see cref="IElementCellAccessor"/>.
/// </summary>
/// <param name="ColumnKey">Column Header string used to locate the matching row.</param>
/// <param name="Value">Cell display text to match.</param>
/// <param name="MatchMode">Ordinal match mode (<see cref="DataGridRowMatchModes.Exact"/> or <see cref="DataGridRowMatchModes.Contains"/>).</param>
public sealed record DataGridRowCondition(string ColumnKey, string Value, string MatchMode = DataGridRowMatchModes.Exact);

#endif
