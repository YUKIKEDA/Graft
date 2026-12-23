using Graft.Instrumentation.Elements;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Framework-specific actionability stability and hit-test occlusion check (<c>waitForStable</c>).
/// </summary>
public interface IActionabilityChecker
{
    /// <summary>
    /// Waits until the element's bounds stabilize across consecutive frames and optionally verifies hit-test occlusion.
    /// </summary>
    /// <param name="selector">Target element selector.</param>
    /// <param name="options">Stability and occlusion check settings.</param>
    /// <exception cref="ElementResolveException">Selector or resolve failures.</exception>
    /// <exception cref="ElementActionException">Element is animating, detached, empty, or occluded when the check times out.</exception>
    void WaitForStable(ElementSelector selector, ActionabilityCheckOptions options);
}

#endif
