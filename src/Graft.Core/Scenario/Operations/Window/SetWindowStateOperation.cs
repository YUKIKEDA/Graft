namespace Graft.Core.Scenario;

/// <summary>
/// Sets a window's state (<c>"normal"</c>, <c>"minimized"</c>, or <c>"maximized"</c>).
/// </summary>
/// <param name="State">Target window state name.</param>
/// <param name="WindowId">Optional session-local window id.</param>
public sealed record SetWindowStateOperation(string State, int? WindowId = null) : ScenarioOperation(ScenarioActions.SetWindowState);
