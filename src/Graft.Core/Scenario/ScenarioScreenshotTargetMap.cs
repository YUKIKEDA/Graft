namespace Graft.Core.Scenario;

/// <summary>
/// Resolved capture target identifiers for all annotations in a scenario <c>screenshot</c> step.
/// </summary>
public sealed class ScenarioScreenshotTargetMap
{
    private readonly IReadOnlyDictionary<int, ScenarioAnnotationTargets> _annotations;

    /// <summary>
    /// Gets an empty target map.
    /// </summary>
    public static ScenarioScreenshotTargetMap Empty { get; } = new(new Dictionary<int, ScenarioAnnotationTargets>());

    /// <summary>
    /// Initializes a new instance of the <see cref="ScenarioScreenshotTargetMap"/> class.
    /// </summary>
    /// <param name="annotations">Mapping from zero-based annotation index to resolved target identifiers.</param>
    public ScenarioScreenshotTargetMap(IReadOnlyDictionary<int, ScenarioAnnotationTargets> annotations)
    {
        ArgumentNullException.ThrowIfNull(annotations);
        _annotations = new Dictionary<int, ScenarioAnnotationTargets>(annotations);
    }

    /// <summary>
    /// Gets the mapping from zero-based annotation index to resolved target identifiers.
    /// </summary>
    public IReadOnlyDictionary<int, ScenarioAnnotationTargets> Annotations => _annotations;

    /// <summary>
    /// Converts single-target entries into the legacy tuple dictionary shape for backward-compatible writers.
    /// </summary>
    /// <returns>Dictionary mapping annotation index to single target, source, and destination identifiers.</returns>
    public IReadOnlyDictionary<int, (string? TargetId, string? FromId, string? ToId)> ToLegacyTargetIds()
    {
        var legacy = new Dictionary<int, (string? TargetId, string? FromId, string? ToId)>(_annotations.Count);
        foreach (var (index, entry) in _annotations)
        {
            legacy[index] = entry is null ? (null, null, null) : (entry.TargetId, entry.FromId, entry.ToId);
        }

        return legacy;
    }

    /// <summary>
    /// Creates a <see cref="ScenarioScreenshotTargetMap"/> from a legacy single-target dictionary.
    /// </summary>
    /// <param name="legacyTargetIds">Legacy tuple dictionary mapping annotation index to target identifiers.</param>
    /// <returns>A new <see cref="ScenarioScreenshotTargetMap"/>.</returns>
    public static ScenarioScreenshotTargetMap FromLegacyTargetIds(
        IReadOnlyDictionary<int, (string? TargetId, string? FromId, string? ToId)> legacyTargetIds
    )
    {
        ArgumentNullException.ThrowIfNull(legacyTargetIds);
        var map = new Dictionary<int, ScenarioAnnotationTargets>(legacyTargetIds.Count);
        foreach (var (index, ids) in legacyTargetIds)
        {
            map[index] = new ScenarioAnnotationTargets
            {
                TargetId = ids.TargetId,
                FromId = ids.FromId,
                ToId = ids.ToId,
            };
        }

        return new ScenarioScreenshotTargetMap(map);
    }
}
