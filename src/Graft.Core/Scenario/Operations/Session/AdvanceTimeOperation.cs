namespace Graft.Core.Scenario;

/// <summary>
/// Advances the app's registered <c>GraftClock</c> by the specified non-negative number of milliseconds.
/// </summary>
/// <param name="DeltaMs">Non-negative duration in milliseconds.</param>
public sealed record AdvanceTimeOperation(double DeltaMs) : ScenarioOperation(ScenarioActions.AdvanceTime);
