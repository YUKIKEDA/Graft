using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>setWindowState</c>.
/// </summary>
public sealed class SetWindowStateParams
{
    /// <summary>
    /// Gets the optional session-local window id. Defaults to the current target window when omitted.
    /// </summary>
    [JsonPropertyName("windowId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? WindowId { get; init; }

    /// <summary>
    /// Gets the target window state (<c>"normal"</c>, <c>"minimized"</c>, or <c>"maximized"</c>).
    /// </summary>
    [JsonPropertyName("state")]
    public string? State { get; init; }
}
