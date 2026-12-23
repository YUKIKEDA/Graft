using System.Text.Json.Serialization;

namespace Graft.Protocol.Messages;

/// <summary>
/// Result payload returned by <c>getDiagnostics</c>.
/// </summary>
public sealed class GetDiagnosticsResult
{
    /// <summary>
    /// Gets the captured runtime diagnostic entries (oldest first).
    /// </summary>
    [JsonPropertyName("entries")]
    public required IReadOnlyList<AppDiagnosticEntry> Entries { get; init; }
}
