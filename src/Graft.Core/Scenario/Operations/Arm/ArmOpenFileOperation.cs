namespace Graft.Core.Scenario;

/// <summary>
/// Arm the next Graft OpenFile seam to return <see cref="Path"/> or <see cref="Paths"/> (OK).
/// </summary>
/// <param name="Path">Single file path to return (or the first path when <paramref name="Paths"/> is set).</param>
/// <param name="Paths">Optional list of file paths to return when <c>Multiselect</c> is enabled.</param>
public sealed record ArmOpenFileOperation(string Path, IReadOnlyList<string>? Paths = null) : ScenarioOperation(ScenarioActions.ArmOpenFile);
