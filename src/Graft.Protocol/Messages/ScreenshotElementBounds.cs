using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Resolved element bounding box in exact output PNG pixel coordinates with origin (0, 0) at the top-left corner.
/// </summary>
public sealed class ScreenshotElementBounds
{
    /// <summary>
    /// Gets the optional caller-assigned target identifier.
    /// </summary>
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the resolved element automation id when present.
    /// </summary>
    [JsonPropertyName("automationId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AutomationId { get; init; }

    /// <summary>
    /// Gets the left edge in output PNG pixels.
    /// </summary>
    [JsonPropertyName("x")]
    public int X { get; init; }

    /// <summary>
    /// Gets the top edge in output PNG pixels.
    /// </summary>
    [JsonPropertyName("y")]
    public int Y { get; init; }

    /// <summary>
    /// Gets the width in output PNG pixels.
    /// </summary>
    [JsonPropertyName("width")]
    public int Width { get; init; }

    /// <summary>
    /// Gets the height in output PNG pixels.
    /// </summary>
    [JsonPropertyName("height")]
    public int Height { get; init; }
}
