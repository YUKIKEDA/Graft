namespace Graft.Core.Scenario;

/// <summary>
/// Resolved capture target identifiers for a single scenario screenshot annotation entry.
/// </summary>
/// <param name="TargetId">Primary single-target identifier, when applicable.</param>
/// <param name="FromId">Arrow source single-target identifier, when applicable.</param>
/// <param name="ToId">Arrow destination single-target identifier, when applicable.</param>
public sealed record ScenarioAnnotationTargets(string? TargetId = null, string? FromId = null, string? ToId = null);
