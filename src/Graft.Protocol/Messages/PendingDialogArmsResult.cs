using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Result payload for <c>getDialogArms</c>, reporting which one-shot dialog test seams still have a pending arm.
/// </summary>
public sealed record PendingDialogArmsResult
{
    /// <summary>
    /// Gets a value indicating whether the OpenFile dialog seam has an unconsumed arm.
    /// </summary>
    [JsonPropertyName("openFile")]
    public bool OpenFile { get; init; }

    /// <summary>
    /// Gets a value indicating whether the SaveFile dialog seam has an unconsumed arm.
    /// </summary>
    [JsonPropertyName("saveFile")]
    public bool SaveFile { get; init; }

    /// <summary>
    /// Gets a value indicating whether the OpenFolder dialog seam has an unconsumed arm.
    /// </summary>
    [JsonPropertyName("openFolder")]
    public bool OpenFolder { get; init; }

    /// <summary>
    /// Gets a value indicating whether the MessageBox seam has an unconsumed arm.
    /// </summary>
    [JsonPropertyName("messageBox")]
    public bool MessageBox { get; init; }

    /// <summary>
    /// Gets the total number of pending dialog arms (<c>0</c> to <c>4</c>).
    /// </summary>
    [JsonPropertyName("pendingCount")]
    public int PendingCount => (OpenFile ? 1 : 0) + (SaveFile ? 1 : 0) + (OpenFolder ? 1 : 0) + (MessageBox ? 1 : 0);
}
