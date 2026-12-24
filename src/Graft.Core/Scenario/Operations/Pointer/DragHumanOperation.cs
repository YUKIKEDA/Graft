using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: drag from source to destination (or within the same element) along an eased trajectory (SendInput).
/// </summary>
/// <param name="Target">Source selector.</param>
/// <param name="To">Optional destination selector, or <see langword="null"/> for a same-element drag.</param>
/// <param name="DurationMs">Drag duration in milliseconds.</param>
/// <param name="MoveDurationMs">Optional move-to-source duration in milliseconds.</param>
/// <param name="HoldMs">Optional hold dwell duration in milliseconds.</param>
/// <param name="Steps">Optional explicit step count.</param>
/// <param name="Easing">Optional easing curve (<c>easeInOut</c> or <c>linear</c>).</param>
/// <param name="Curvature">Optional quadratic Bezier curvature ratio.</param>
/// <param name="Button">Optional mouse button (<c>left</c>, <c>right</c>, or <c>middle</c>).</param>
/// <param name="Modifiers">Optional canonical modifier keys held during the drag.</param>
/// <param name="Origin">Optional point origin (<c>center</c>, <c>topLeft</c>, or <c>ratio</c>).</param>
/// <param name="FromOffsetX">Optional start horizontal coordinate or offset.</param>
/// <param name="FromOffsetY">Optional start vertical coordinate or offset.</param>
/// <param name="ToOffsetX">Optional destination horizontal coordinate or offset.</param>
/// <param name="ToOffsetY">Optional destination vertical coordinate or offset.</param>
public sealed record DragHumanOperation(
    Selector Target,
    Selector? To,
    int DurationMs,
    int MoveDurationMs = 0,
    int? HoldMs = null,
    int? Steps = null,
    string? Easing = null,
    double Curvature = 0,
    string? Button = null,
    IReadOnlyList<string>? Modifiers = null,
    string? Origin = null,
    double? FromOffsetX = null,
    double? FromOffsetY = null,
    double? ToOffsetX = null,
    double? ToOffsetY = null
) : TimedScenarioOperation(ScenarioActions.DragHuman);
