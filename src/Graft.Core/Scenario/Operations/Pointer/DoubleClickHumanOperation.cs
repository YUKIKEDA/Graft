using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: move along an eased trajectory and double-click an element (SendInput).
/// </summary>
/// <param name="Target">Target selector.</param>
/// <param name="DurationMs">Move duration in milliseconds.</param>
/// <param name="PressMs">Optional press dwell duration in milliseconds.</param>
/// <param name="IntervalMs">Optional pause between clicks in milliseconds.</param>
/// <param name="OffsetX">Optional horizontal DIP offset.</param>
/// <param name="OffsetY">Optional vertical DIP offset.</param>
/// <param name="Steps">Optional explicit step count.</param>
/// <param name="Easing">Optional easing curve (<c>easeInOut</c> or <c>linear</c>).</param>
/// <param name="Curvature">Optional quadratic Bezier curvature ratio.</param>
public sealed record DoubleClickHumanOperation(
    Selector Target,
    int DurationMs,
    int? PressMs = null,
    int? IntervalMs = null,
    double OffsetX = 0,
    double OffsetY = 0,
    int? Steps = null,
    string? Easing = null,
    double Curvature = 0
) : TimedScenarioOperation(ScenarioActions.DoubleClickHuman);
