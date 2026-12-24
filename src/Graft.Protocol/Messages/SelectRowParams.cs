using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>selectRow</c>.
/// </summary>
public sealed class SelectRowParams : ElementTargetParams
{
    /// <summary>
    /// Gets the column Header key.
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
