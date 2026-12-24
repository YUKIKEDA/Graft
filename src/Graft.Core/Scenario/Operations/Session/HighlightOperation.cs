using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: render a non-hit-testable highlight adorner around an element.
/// </summary>
/// <param name="Target">Target selector.</param>
/// <param name="DurationMs">Optional auto-removal duration in milliseconds.</param>
/// <param name="Label">Optional caption label.</param>
/// <param name="Color">Optional color string.</param>
public sealed record HighlightOperation(Selector Target, int? DurationMs = null, string? Label = null, string? Color = null)
    : TimedScenarioOperation(ScenarioActions.Highlight);
