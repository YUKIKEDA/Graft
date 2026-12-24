using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: drag from source to destination along an eased trajectory (SendInput).
/// </summary>
/// <param name="Target">Source selector.</param>
/// <param name="To">Destination selector.</param>
/// <param name="DurationMs">Drag duration in milliseconds.</param>
/// <param name="MoveDurationMs">Optional move-to-source duration in milliseconds.</param>
/// <param name="HoldMs">Optional hold dwell duration in milliseconds.</param>
/// <param name="Steps">Optional explicit step count.</param>
/// <param name="Easing">Optional easing curve (<c>easeInOut</c> or <c>linear</c>).</param>
/// <param name="Curvature">Optional quadratic Bezier curvature ratio.</param>
public sealed record DragHumanOperation(
    Selector Target,
    Selector To,
    int DurationMs,
    int MoveDurationMs = 0,
    int? HoldMs = null,
    int? Steps = null,
    string? Easing = null,
    double Curvature = 0
) : TimedScenarioOperation(ScenarioActions.DragHuman);
