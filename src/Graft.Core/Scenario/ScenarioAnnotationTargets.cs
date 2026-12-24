namespace Graft.Core.Scenario;

/// <summary>
/// Resolved capture target identifiers for a single scenario <c>screenshot</c> annotation entry.
/// </summary>
/// <param name="TargetId">Primary single-target identifier for non-arrow annotations, when applicable.</param>
/// <param name="FromId">Arrow source single-target identifier, when applicable.</param>
/// <param name="ToId">Arrow destination single-target identifier, when applicable.</param>
public sealed record ScenarioAnnotationTargets(string? TargetId = null, string? FromId = null, string? ToId = null)
{
    /// <summary>
    /// Gets an empty target entry containing no resolved capture target identifiers.
    /// </summary>
    public static ScenarioAnnotationTargets Empty { get; } = new();

    /// <summary>
    /// Gets the ordered target identifiers for a multi-element union non-arrow annotation, when applicable.
    /// </summary>
    public IReadOnlyList<string>? TargetIds { get; init; }

    /// <summary>
    /// Gets the ordered source target identifiers for a multi-element union <c>arrow</c> source, when applicable.
    /// </summary>
    public IReadOnlyList<string>? FromIds { get; init; }

    /// <summary>
    /// Gets the ordered destination target identifiers for a multi-element union <c>arrow</c> destination, when applicable.
    /// </summary>
    public IReadOnlyList<string>? ToIds { get; init; }
}
