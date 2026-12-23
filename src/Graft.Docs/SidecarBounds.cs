using System.Text.Json.Serialization;

namespace Graft.Docs;

/// <summary>
/// Element bounding box entry inside <see cref="SidecarDocument.Bounds"/>.
/// </summary>
public sealed class SidecarBounds
{
    /// <summary>
    /// Gets the stable target identifier referenced by annotations.
    /// </summary>
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    /// <summary>
    /// Gets the element automation id when available.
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
