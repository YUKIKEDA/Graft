using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: wait for a transient element to appear and optionally disappear.
/// </summary>
/// <param name="Target">Target selector.</param>
/// <param name="AppearTimeoutMs">Optional timeout in milliseconds for the appearance phase (&gt; 0).</param>
/// <param name="DisappearTimeoutMs">Optional timeout in milliseconds for the disappearance phase (&gt; 0).</param>
/// <param name="ExpectDisappear">Whether to wait for the element to disappear after it appears.</param>
/// <param name="ExpectedName">Optional exact ordinal node name predicate.</param>
/// <param name="ExpectedNameContains">Optional non-empty ordinal substring predicate for node name.</param>
public sealed record WaitForTransientOperation(
    Selector Target,
    int? AppearTimeoutMs = null,
    int? DisappearTimeoutMs = null,
    bool ExpectDisappear = true,
    string? ExpectedName = null,
    string? ExpectedNameContains = null
) : ScenarioOperation(ScenarioActions.WaitForTransient);
