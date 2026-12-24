using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>switchWindow</c> and <c>activateWindow</c>.
/// </summary>
public sealed class WindowIdParams
{
    /// <summary>
    /// Gets the session-local window id (required for <c>switchWindow</c>; optional for <c>activateWindow</c>, defaulting to the current target window).
    /// </summary>
    [JsonPropertyName("windowId")]
    public int? WindowId { get; init; }
}
