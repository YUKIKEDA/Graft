using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: scroll the mouse wheel over an element in paced steps (SendInput).
/// </summary>
/// <param name="Target">Target selector.</param>
/// <param name="Delta">Total wheel delta.</param>
/// <param name="Steps">Number of wheel steps (must be positive).</param>
/// <param name="IntervalMs">Pause between wheel steps in milliseconds.</param>
/// <param name="MoveDurationMs">Optional duration in milliseconds to move to the target before scrolling.</param>
public sealed record WheelHumanOperation(Selector Target, int Delta, int Steps, int IntervalMs, int MoveDurationMs = 0)
    : TimedScenarioOperation(ScenarioActions.WheelHuman);
