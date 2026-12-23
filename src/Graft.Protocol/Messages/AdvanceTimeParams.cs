using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>advanceTime</c>.
/// </summary>
public sealed class AdvanceTimeParams
{
    /// <summary>
    /// Gets the non-negative delta in milliseconds to advance the deterministic clock by.
    /// </summary>
    [JsonPropertyName("deltaMs")]
    public double? DeltaMs { get; init; }
}
