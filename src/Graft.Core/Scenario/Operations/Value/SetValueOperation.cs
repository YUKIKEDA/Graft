using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// setValue on an element by automation id.
/// </summary>
/// <param name="Target">Target automation id.</param>
/// <param name="Value">Replacement text.</param>
/// <param name="Redact">When <see langword="true"/>, mask <paramref name="Value"/> in logs, timelines, failure reports, and error messages.</param>
public sealed record SetValueOperation(Selector Target, string Value, bool Redact = false) : TimedScenarioOperation(ScenarioActions.SetValue);
