using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>resizeWindow</c>.
/// </summary>
public sealed class ResizeWindowParams
{
    /// <summary>
    /// Gets the optional session-local window id. Defaults to the current target window when omitted.
    /// </summary>
    [JsonPropertyName("windowId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? WindowId { get; init; }

    /// <summary>
    /// Gets the target window width in device-independent pixels (positive).
    /// </summary>
    [JsonPropertyName("width")]
    public double? Width { get; init; }

    /// <summary>
    /// Gets the target window height in device-independent pixels (positive).
    /// </summary>
    [JsonPropertyName("height")]
    public double? Height { get; init; }
}
