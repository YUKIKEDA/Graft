using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for arming an OpenFile, SaveFile, or OpenFolder seam with one or more paths.
/// </summary>
public sealed class DialogPathParams
{
    /// <summary>
    /// Gets the single path the seam returns.
    /// </summary>
    [JsonPropertyName("path")]
    public string? Path { get; init; }

    /// <summary>
    /// Gets multiple paths the OpenFile seam returns when <c>Multiselect</c> is enabled.
    /// </summary>
    [JsonPropertyName("paths")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Paths { get; init; }
}
