namespace Graft.Core.Scenario;

/// <summary>
/// Moves a window to the specified coordinates in device-independent pixels.
/// </summary>
/// <param name="Left">Target left edge coordinate in DIP.</param>
/// <param name="Top">Target top edge coordinate in DIP.</param>
/// <param name="WindowId">Optional session-local window id.</param>
public sealed record MoveWindowOperation(double Left, double Top, int? WindowId = null) : ScenarioOperation(ScenarioActions.MoveWindow);
