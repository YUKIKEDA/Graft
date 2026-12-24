namespace Graft.Core.Scenario;

/// <summary>
/// Execution result for a single scenario step or <see cref="GroupOperation"/>.
/// </summary>
public sealed class ScenarioStepResult
{
    /// <summary>
    /// Gets the action identifier (see <see cref="ScenarioActions"/>).
    /// </summary>
    public required string Action { get; init; }

    /// <summary>
    /// Gets the optional step name (populated for <see cref="GroupOperation"/> entries).
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the optional step description copied from <see cref="ScenarioOperation.Description"/>.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets the enclosing group names ordered from outermost to innermost, or <see langword="null"/> at the root level.
    /// </summary>
    public IReadOnlyList<string>? GroupPath { get; init; }

    /// <summary>
    /// Gets the step execution status (<see cref="ScenarioRunStatuses.Passed"/> or <see cref="ScenarioRunStatuses.Failed"/>).
    /// </summary>
    public required string Status { get; init; }

    /// <summary>
    /// Gets the elapsed duration in milliseconds.
    /// </summary>
    public required double DurationMs { get; init; }

    /// <summary>
    /// Gets the nested step results for a <see cref="GroupOperation"/>, or <see langword="null"/> for leaf operations.
    /// </summary>
    public IReadOnlyList<ScenarioStepResult>? Steps { get; init; }

    /// <summary>
    /// Gets optional artifact paths emitted by this step.
    /// </summary>
    public ScenarioStepArtifacts? Artifacts { get; init; }

    /// <summary>
    /// Gets the structured error when this step threw <see cref="GraftException"/>; otherwise <see langword="null"/>.
    /// </summary>
    public ScenarioRunError? Error { get; init; }
}
