using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Expect the number of elements matching <see cref="Target"/> to equal <see cref="Count"/>.
/// </summary>
/// <param name="Target">Target selector.</param>
/// <param name="Count">Expected matching element count (&gt;= 0).</param>
public sealed record ExpectCountOperation(Selector Target, int Count) : TimedScenarioOperation(ScenarioActions.ExpectCount);
