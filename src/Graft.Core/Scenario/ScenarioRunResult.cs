using System.Runtime.ExceptionServices;
using System.Text.Json.Serialization;
using Graft.Protocol;

namespace Graft.Core.Scenario;

/// <summary>
/// Versioned (<c>v: 1</c>) structured result returned by <see cref="ScenarioRunner.RunWithResultAsync(ScenarioDocument, ScenarioRunOptions?, CancellationToken)"/>.
/// </summary>
public sealed class ScenarioRunResult
{
    /// <summary>
    /// Current supported result schema version (<c>v</c> in JSON).
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// Gets the result schema version.
    /// </summary>
    [JsonPropertyName("v")]
    [JsonRequired]
    public int Version { get; init; } = CurrentVersion;

    /// <summary>
    /// Gets the optional scenario name.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the optional scenario description.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets the overall execution status (<see cref="ScenarioRunStatuses.Passed"/> or <see cref="ScenarioRunStatuses.Failed"/>).
    /// </summary>
    public required string Status { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when scenario execution started.
    /// </summary>
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when scenario execution finished.
    /// </summary>
    public required DateTimeOffset FinishedAt { get; init; }

    /// <summary>
    /// Gets the total elapsed duration in milliseconds.
    /// </summary>
    public required double DurationMs { get; init; }

    /// <summary>
    /// Gets the total count of executed leaf (non-<c>group</c>) operations.
    /// </summary>
    public required int TotalSteps { get; init; }

    /// <summary>
    /// Gets the count of leaf (non-<c>group</c>) operations that passed.
    /// </summary>
    public required int PassedSteps { get; init; }

    /// <summary>
    /// Gets the count of leaf (non-<c>group</c>) operations that failed.
    /// </summary>
    public required int FailedSteps { get; init; }

    /// <summary>
    /// Gets the top-level step results (with <see cref="GroupOperation"/> entries nesting their child <see cref="ScenarioStepResult.Steps"/>).
    /// </summary>
    public required IReadOnlyList<ScenarioStepResult> Steps { get; init; }

    /// <summary>
    /// Gets the structured error when <see cref="Status"/> is <see cref="ScenarioRunStatuses.Failed"/>; otherwise <see langword="null"/>.
    /// </summary>
    public ScenarioRunError? Error { get; init; }

    [JsonIgnore]
    internal ExceptionDispatchInfo? CapturedException { get; init; }

    /// <summary>
    /// Throws a <see cref="GraftException"/> when <see cref="Status"/> is <see cref="ScenarioRunStatuses.Failed"/>.
    /// </summary>
    /// <remarks>
    /// When the result was captured in-memory by <see cref="ScenarioRunner.RunWithResultAsync(ScenarioDocument, ScenarioRunOptions?, CancellationToken)"/> and no secret scrubbing replaced the exception,
    /// the original <see cref="GraftException"/> is rethrown with its original stack trace.
    /// </remarks>
    /// <exception cref="GraftException">Thrown when <see cref="Status"/> is <see cref="ScenarioRunStatuses.Failed"/>.</exception>
    public void ThrowIfFailed()
    {
        if (!string.Equals(Status, ScenarioRunStatuses.Failed, StringComparison.Ordinal))
        {
            return;
        }

        if (CapturedException is not null)
        {
            CapturedException.Throw();
        }

        throw new GraftException(Error?.Code ?? GraftErrorCodes.ActionFailed, Error?.Message ?? "Scenario failed.", Error?.Report);
    }
}
