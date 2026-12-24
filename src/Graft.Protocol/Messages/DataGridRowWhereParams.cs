using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Text-condition row matcher embedded in <see cref="CellParams"/> for virtualization-safe DataGrid cell operations.
/// </summary>
public sealed class DataGridRowWhereParams
{
    /// <summary>
    /// Gets the column Header key used to locate the matching row.
    /// </summary>
    [JsonPropertyName("columnKey")]
    public string? ColumnKey { get; init; }

    /// <summary>
    /// Gets the cell display text to match.
    /// </summary>
    [JsonPropertyName("value")]
    public string? Value { get; init; }

    /// <summary>
    /// Gets the optional match mode (<see cref="DataGridRowMatchModes.Exact"/> default, or <see cref="DataGridRowMatchModes.Contains"/>).
    /// </summary>
    [JsonPropertyName("match")]
    public string? Match { get; init; }
}
