namespace Graft.Core.Scenario;

/// <summary>
/// Resizes a window to the specified dimensions in device-independent pixels.
/// </summary>
/// <param name="Width">Positive target width in DIP.</param>
/// <param name="Height">Positive target height in DIP.</param>
/// <param name="WindowId">Optional session-local window id.</param>
public sealed record ResizeWindowOperation(double Width, double Height, int? WindowId = null) : ScenarioOperation(ScenarioActions.ResizeWindow);
