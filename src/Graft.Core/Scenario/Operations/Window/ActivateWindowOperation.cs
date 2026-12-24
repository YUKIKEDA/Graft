namespace Graft.Core.Scenario;

/// <summary>
/// Performs best-effort activation on a window without changing the current target window.
/// </summary>
/// <param name="WindowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
public sealed record ActivateWindowOperation(int? WindowId = null) : ScenarioOperation(ScenarioActions.ActivateWindow);
