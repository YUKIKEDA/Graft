using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>paste</c>.
/// </summary>
public sealed class PasteParams : ElementTargetParams
{
    /// <summary>
    /// Gets the text to paste. JSON null is an empty string. Omitted means the field is missing.
    /// </summary>
    [JsonPropertyName("text")]
    [JsonConverter(typeof(NullAsEmptyStringConverter))]
    public string? Text { get; init; }

    /// <summary>
    /// Gets a value indicating whether to restore the previous clipboard contents after pasting. Defaults to <see langword="true"/>.
    /// </summary>
    [JsonPropertyName("restoreClipboard")]
    public bool RestoreClipboard { get; init; } = true;
}
