using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: simulate dropping file paths onto a WPF <c>AllowDrop</c> target (<c>DataFormats.FileDrop</c>).
/// </summary>
/// <param name="Target">Target selector.</param>
/// <param name="Paths">Non-empty list of file paths.</param>
public sealed record DropFilesOperation(Selector Target, IReadOnlyList<string> Paths) : TimedScenarioOperation(ScenarioActions.DropFiles);
