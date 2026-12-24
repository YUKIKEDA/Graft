namespace Graft.Core.Scenario;

/// <summary>
/// Stable status values emitted in <see cref="ScenarioRunResult"/> and <see cref="ScenarioStepResult"/>.
/// </summary>
public static class ScenarioRunStatuses
{
    /// <summary>
    /// All executed operations completed without failure.
    /// </summary>
    public const string Passed = "passed";

    /// <summary>
    /// Execution or validation failed.
    /// </summary>
    public const string Failed = "failed";
}
