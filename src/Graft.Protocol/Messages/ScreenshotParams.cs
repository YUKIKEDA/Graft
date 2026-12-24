using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>screenshot</c>, extending <see cref="ElementTargetParams"/> with atomic bounds targets, padding crop, and background fill options.
/// </summary>
public sealed class ScreenshotParams : ElementTargetParams
{
    /// <summary>
    /// Gets or sets optional target selectors to measure in the same UI dispatcher pass as the screenshot render.
    /// </summary>
    [JsonPropertyName("targets")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ScreenshotTargetParams>? Targets { get; set; }

    /// <summary>
    /// Gets or sets optional non-negative padding in pixels around an element clip, clamped to the rendered bitmap bounds. Ignored for window captures.
    /// </summary>
    [JsonPropertyName("paddingPx")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PaddingPx { get; set; }

    /// <summary>
    /// Gets or sets the optional background mode (<c>transparent</c>, <c>theme</c>, or <c>white</c>).
    /// </summary>
    [JsonPropertyName("background")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Background { get; set; }

    /// <summary>
    /// Gets or sets the optional fixed capture DPI override (<c>24.0</c>–<c>960.0</c>), applied to both axes.
    /// </summary>
    [JsonPropertyName("dpi")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Dpi { get; set; }

    /// <summary>
    /// Gets or sets whether to collect visible leaf UI element bounds in the same UI dispatcher frame as the screenshot render.
    /// </summary>
    [JsonPropertyName("includeObstacles")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IncludeObstacles { get; set; }
}
