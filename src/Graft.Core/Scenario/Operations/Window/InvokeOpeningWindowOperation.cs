using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Invokes an element that may open a window (modal-safe BeginInvoke path).
/// </summary>
/// <param name="Target">Target automation id.</param>
/// <param name="WaitForNewWindow">
/// When true (default), waits for a new WPF window and switches to it.
/// When false, only queues BeginInvoke (for OpenFile, SaveFile, OpenFolder, or MessageBox seams).
/// </param>
public sealed record InvokeOpeningWindowOperation(Selector Target, bool WaitForNewWindow = true)
    : TimedScenarioOperation(ScenarioActions.InvokeOpeningWindow);
