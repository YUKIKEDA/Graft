using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Params for <c>setFixedTime</c>.
/// </summary>
public sealed class SetFixedTimeParams
{
    /// <summary>
    /// Gets the ISO-8601 UTC timestamp to pin the clock to.
    /// </summary>
    [JsonPropertyName("utcTime")]
    public string? UtcTime { get; init; }
}
