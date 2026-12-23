namespace Graft.Core.Scenario;

/// <summary>
/// Groups nested scenario operations under a named step label.
/// </summary>
/// <param name="Name">Human-readable step group label.</param>
/// <param name="Steps">Nested scenario operations executed within the step group.</param>
public sealed record GroupOperation(string Name, IReadOnlyList<ScenarioOperation> Steps) : ScenarioOperation(ScenarioActions.Group);
