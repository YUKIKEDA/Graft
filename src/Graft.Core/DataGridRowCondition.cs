using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Text-condition row matcher for virtualization-safe DataGrid cell operations.
/// </summary>
/// <param name="ColumnKey">Column Header string used to locate the matching row.</param>
/// <param name="Value">Cell display text to match (empty string allowed for <see cref="DataGridRowMatchModes.Exact"/>; non-empty required for <see cref="DataGridRowMatchModes.Contains"/>).</param>
/// <param name="Match">Ordinal match mode (<see cref="DataGridRowMatchModes.Exact"/> default, or <see cref="DataGridRowMatchModes.Contains"/>).</param>
public sealed record DataGridRowCondition(string ColumnKey, string Value, string Match = DataGridRowMatchModes.Exact)
{
    internal void Validate(string paramName = "rowWhere")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ColumnKey, $"{paramName}.{nameof(ColumnKey)}");
        ArgumentNullException.ThrowIfNull(Value, $"{paramName}.{nameof(Value)}");
        if (!DataGridRowMatchModes.IsValid(Match))
        {
            throw new ArgumentOutOfRangeException(
                $"{paramName}.{nameof(Match)}",
                Match,
                $"Match mode must be '{DataGridRowMatchModes.Exact}' or '{DataGridRowMatchModes.Contains}'."
            );
        }

        if (string.Equals(Match, DataGridRowMatchModes.Contains, StringComparison.Ordinal) && Value.Length == 0)
        {
            throw new ArgumentException(
                $"Value must be non-empty when match mode is '{DataGridRowMatchModes.Contains}'.",
                $"{paramName}.{nameof(Value)}"
            );
        }
    }

    internal DataGridRowWhereParams ToParams() =>
        new()
        {
            ColumnKey = ColumnKey,
            Value = Value,
            Match = Match,
        };

    internal string FormatDetail() =>
        string.Equals(Match, DataGridRowMatchModes.Exact, StringComparison.Ordinal) ? $"{ColumnKey}={Value}" : $"{ColumnKey}({Match})={Value}";
}
