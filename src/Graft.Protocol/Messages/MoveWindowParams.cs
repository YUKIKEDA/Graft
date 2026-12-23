using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>moveWindow</c>.
/// </summary>
public sealed class MoveWindowParams
{
    /// <summary>
    /// Gets the optional session-local window id. Defaults to the current target window when omitted.
    /// </summary>
    [JsonPropertyName("windowId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? WindowId { get; init; }

    /// <summary>
    /// Gets the target window left edge coordinate in device-independent pixels.
    /// </summary>
    [JsonPropertyName("left")]
    public double? Left { get; init; }

    /// <summary>
    /// Gets the target window top edge coordinate in device-independent pixels.
    /// </summary>
    [JsonPropertyName("top")]
    public double? Top { get; init; }
}
