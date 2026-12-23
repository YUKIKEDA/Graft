namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: remove all active highlight overlays.
/// </summary>
public sealed record ClearHighlightOperation() : ScenarioOperation(ScenarioActions.ClearHighlight);
