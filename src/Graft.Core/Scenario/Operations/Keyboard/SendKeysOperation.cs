using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Type literal text into an element by automation id.
/// </summary>
/// <param name="Target">Target automation id.</param>
/// <param name="Text">Literal text (no chord DSL).</param>
/// <param name="Redact">When <see langword="true"/>, mask <paramref name="Text"/> in logs, timelines, failure reports, and error messages.</param>
public sealed record SendKeysOperation(Selector Target, string Text, bool Redact = false) : TimedScenarioOperation(ScenarioActions.SendKeys);
