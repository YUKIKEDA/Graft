namespace Graft.Core.Scenario;

/// <summary>
/// Resolved capture target identifiers for a single scenario <c>screenshot</c> annotation entry.
/// </summary>
public sealed class ScenarioAnnotationTargets
{
    /// <summary>
    /// Gets an empty target entry containing no resolved capture target identifiers.
    /// </summary>
    public static ScenarioAnnotationTargets Empty { get; } = new();

    /// <summary>
    /// Gets the single target identifier for non-arrow annotations, when applicable.
    /// </summary>
    public string? TargetId { get; init; }

    /// <summary>
    /// Gets the ordered target identifiers for a multi-element union non-arrow annotation, when applicable.
    /// </summary>
    public IReadOnlyList<string>? TargetIds { get; init; }

    /// <summary>
    /// Gets the single source target identifier for <c>arrow</c>, when applicable.
    /// </summary>
    public string? FromId { get; init; }

    /// <summary>
    /// Gets the ordered source target identifiers for a multi-element union <c>arrow</c> source, when applicable.
    /// </summary>
    public IReadOnlyList<string>? FromIds { get; init; }

    /// <summary>
    /// Gets the single destination target identifier for <c>arrow</c>, when applicable.
    /// </summary>
    public string? ToId { get; init; }

    /// <summary>
    /// Gets the ordered destination target identifiers for a multi-element union <c>arrow</c> destination, when applicable.
    /// </summary>
    public IReadOnlyList<string>? ToIds { get; init; }
}
