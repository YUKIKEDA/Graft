using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>highlight</c>.
/// </summary>
public sealed class HighlightParams : ElementTargetParams
{
    /// <summary>
    /// Gets or sets the optional auto-clear duration in milliseconds. When <see langword="null"/> or 0, stays visible until <c>clearHighlight</c>.
    /// </summary>
    [JsonPropertyName("durationMs")]
    public int? DurationMs { get; set; }

    /// <summary>
    /// Gets or sets the optional caption label rendered above the highlighted element.
    /// </summary>
    [JsonPropertyName("label")]
    public string? Label { get; set; }

    /// <summary>
    /// Gets or sets the optional border color string (e.g. <c>#FF3B30</c> or <c>DodgerBlue</c>).
    /// </summary>
    [JsonPropertyName("color")]
    public string? Color { get; set; }
}
