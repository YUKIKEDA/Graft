namespace Graft.Core.Scenario;

/// <summary>
/// Base record for Scenario operations that accept an optional per-step <c>timeoutMs</c> budget.
/// </summary>
/// <param name="Action">Action id (see <see cref="ScenarioActions"/>).</param>
public abstract record TimedScenarioOperation(string Action) : ScenarioOperation(Action)
{
    /// <summary>
    /// Gets an optional per-step timeout override in milliseconds (positive 32-bit integer when specified).
    /// </summary>
    public int? TimeoutMs { get; init; }
}
