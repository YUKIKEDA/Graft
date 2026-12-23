using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>wheelHuman</c>.
/// </summary>
public sealed class WheelHumanParams : ElementTargetParams
{
    /// <summary>
    /// Gets or sets the total wheel delta (typically multiples of 120).
    /// </summary>
    [JsonPropertyName("delta")]
    public int? Delta { get; set; }

    /// <summary>
    /// Gets or sets the number of wheel steps (must be positive).
    /// </summary>
    [JsonPropertyName("steps")]
    public int? Steps { get; set; }

    /// <summary>
    /// Gets or sets the interval between wheel steps in milliseconds (must be non-negative).
    /// </summary>
    [JsonPropertyName("intervalMs")]
    public int? IntervalMs { get; set; }

    /// <summary>
    /// Gets or sets the optional duration in milliseconds to move to the target element before scrolling.
    /// </summary>
    [JsonPropertyName("moveDurationMs")]
    public int? MoveDurationMs { get; set; }
}
