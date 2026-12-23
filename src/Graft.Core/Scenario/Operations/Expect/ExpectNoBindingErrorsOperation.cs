namespace Graft.Core.Scenario;

/// <summary>
/// Asserts that no WPF data-binding errors have been captured by the in-process agent.
/// </summary>
public sealed record ExpectNoBindingErrorsOperation() : ScenarioOperation(ScenarioActions.ExpectNoBindingErrors);
