using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>doubleClickHuman</c>.
/// </summary>
public sealed class DoubleClickHumanParams : ElementTargetParams
{
    /// <summary>
    /// Gets or sets the optional horizontal DIP offset from the clickable point.
    /// </summary>
    [JsonPropertyName("offsetX")]
    public double? OffsetX { get; set; }

    /// <summary>
    /// Gets or sets the optional vertical DIP offset from the clickable point.
    /// </summary>
    [JsonPropertyName("offsetY")]
    public double? OffsetY { get; set; }

    /// <summary>
    /// Gets or sets the total move duration in milliseconds (must be non-negative).
    /// </summary>
    [JsonPropertyName("durationMs")]
    public int? DurationMs { get; set; }

    /// <summary>
    /// Gets or sets the optional explicit step count (must be positive when set).
    /// </summary>
    [JsonPropertyName("steps")]
    public int? Steps { get; set; }

    /// <summary>
    /// Gets or sets the optional easing mode (<c>easeInOut</c> default, or <c>linear</c>).
    /// </summary>
    [JsonPropertyName("easing")]
    public string? Easing { get; set; }

    /// <summary>
    /// Gets or sets the optional quadratic Bezier curvature offset ratio (0 = straight line).
    /// </summary>
    [JsonPropertyName("curvature")]
    public double? Curvature { get; set; }

    /// <summary>
    /// Gets or sets the optional button press dwell duration in milliseconds (default 50).
    /// </summary>
    [JsonPropertyName("pressMs")]
    public int? PressMs { get; set; }

    /// <summary>
    /// Gets or sets the optional pause between the two clicks in milliseconds (default 80).
    /// </summary>
    [JsonPropertyName("intervalMs")]
    public int? IntervalMs { get; set; }
}
