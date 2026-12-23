using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Captured payload from the most recent intercepted <c>MessageBox.Show</c> call.
/// </summary>
public sealed record MessageBoxCapture
{
    /// <summary>
    /// Gets the message text passed to <c>MessageBox.Show</c>.
    /// </summary>
    [JsonPropertyName("text")]
    public required string Text { get; init; }

    /// <summary>
    /// Gets the caption passed to <c>MessageBox.Show</c>, or <see langword="null"/> when the overload omits it.
    /// </summary>
    [JsonPropertyName("caption")]
    public string? Caption { get; init; }

    /// <summary>
    /// Gets the <c>MessageBoxButton</c> name, or <see langword="null"/> when the overload omits it.
    /// </summary>
    [JsonPropertyName("button")]
    public string? Button { get; init; }

    /// <summary>
    /// Gets the <c>MessageBoxImage</c> name, or <see langword="null"/> when the overload omits it.
    /// </summary>
    [JsonPropertyName("icon")]
    public string? Icon { get; init; }
}
