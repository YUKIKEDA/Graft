using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: wait until an element's bounding box stabilizes and optionally check hit-test occlusion.
/// </summary>
/// <param name="Target">Target selector.</param>
/// <param name="StableFrames">Optional consecutive stationary sample count (&gt;= 2).</param>
/// <param name="FrameIntervalMs">Optional delay between samples in milliseconds (&gt;= 0).</param>
/// <param name="TimeoutMs">Optional timeout budget in milliseconds (&gt; 0).</param>
/// <param name="CheckOcclusion">Whether to verify the click point is not occluded.</param>
/// <param name="Tolerance">Optional maximum allowed bounds delta.</param>
public sealed record WaitForStableOperation(
    Selector Target,
    int? StableFrames = null,
    int? FrameIntervalMs = null,
    int? TimeoutMs = null,
    bool CheckOcclusion = false,
    double? Tolerance = null
) : ScenarioOperation(ScenarioActions.WaitForStable);
