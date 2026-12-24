namespace Graft.Core.Scenario;

/// <summary>
/// Compiled Scenario: versioned document ready for <see cref="ScenarioRunner"/>.
/// </summary>
public sealed class ScenarioDocument
{
    /// <summary>
    /// Current supported document version (<c>v</c> in JSON).
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// Gets the document version.
    /// </summary>
    public required int Version { get; init; }

    /// <summary>
    /// Gets an optional human-readable name.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets an optional human-readable description.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets optional default wait and polling budgets declared at the root of the Scenario document.
    /// </summary>
    public ScenarioWaitOptions? WaitOptions { get; init; }

    /// <summary>
    /// Gets the compiled operation list (execution order).
    /// </summary>
    public required IReadOnlyList<ScenarioOperation> Operations { get; init; }
}
