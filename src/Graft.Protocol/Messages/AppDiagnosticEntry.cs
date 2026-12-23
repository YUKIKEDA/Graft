using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// One runtime error entry captured inside the application under test.
/// </summary>
public sealed class AppDiagnosticEntry
{
    /// <summary>
    /// Gets the UTC timestamp when the diagnostic was captured.
    /// </summary>
    [JsonPropertyName("timestamp")]
    public DateTimeOffset Timestamp { get; init; }

    /// <summary>
    /// Gets the diagnostic category (see <see cref="AppDiagnosticCategories"/>).
    /// </summary>
    [JsonPropertyName("category")]
    public required string Category { get; init; }

    /// <summary>
    /// Gets the diagnostic message text.
    /// </summary>
    [JsonPropertyName("message")]
    public required string Message { get; init; }

    /// <summary>
    /// Gets optional source or element details when available.
    /// </summary>
    [JsonPropertyName("source")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; init; }
}
