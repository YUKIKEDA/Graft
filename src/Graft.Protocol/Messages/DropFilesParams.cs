using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>dropFiles</c>.
/// </summary>
public sealed class DropFilesParams : ElementTargetParams
{
    /// <summary>
    /// Gets or sets the file paths to drop onto the target element (non-empty).
    /// </summary>
    [JsonPropertyName("paths")]
    public string[]? Paths { get; set; }
}
