using Graft.Core.Diagnostics;

namespace Graft.Core.Scenario;

/// <summary>
/// Structured error recorded in a <see cref="ScenarioRunResult"/> or <see cref="ScenarioStepResult"/>.
/// </summary>
public sealed class ScenarioRunError
{
    /// <summary>
    /// Gets the stable error code (see <see cref="Graft.Protocol.GraftErrorCodes"/>).
    /// </summary>
    public required string Code { get; init; }

    /// <summary>
    /// Gets the human-readable error message.
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// Gets the optional structured failure report attached when diagnostics were captured.
    /// </summary>
    public FailureReport? Report { get; init; }
}
