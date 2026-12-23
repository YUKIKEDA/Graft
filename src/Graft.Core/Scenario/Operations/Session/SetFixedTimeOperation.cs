namespace Graft.Core.Scenario;

/// <summary>
/// Pins the app's registered <c>GraftClock</c> to an ISO-8601 UTC timestamp.
/// </summary>
/// <param name="UtcTime">Target timestamp (normalized to UTC).</param>
public sealed record SetFixedTimeOperation(DateTimeOffset UtcTime) : ScenarioOperation(ScenarioActions.SetFixedTime);
