namespace Graft.Core.Scenario;

/// <summary>
/// Resolved capture target identifiers for a scenario <c>screenshot</c> step, including annotation targets and element-union crop targets.
/// </summary>
public sealed class ScenarioScreenshotTargetMap
{
    /// <summary>
    /// Gets an empty target map.
    /// </summary>
    public static ScenarioScreenshotTargetMap Empty { get; } = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ScenarioScreenshotTargetMap"/> class.
    /// </summary>
    /// <param name="annotations">Optional mapping from annotation index to resolved annotation target identifiers.</param>
    /// <param name="cropTargetIds">Optional ordered target identifiers registered for element-union cropping.</param>
    /// <param name="avoidTargetIds">Optional mapping from avoid-entry index to resolved obstacle target identifier.</param>
    public ScenarioScreenshotTargetMap(
        IReadOnlyDictionary<int, ScenarioAnnotationTargets>? annotations = null,
        IReadOnlyList<string>? cropTargetIds = null,
        IReadOnlyDictionary<int, string>? avoidTargetIds = null
    )
    {
        Annotations = annotations is null
            ? new Dictionary<int, ScenarioAnnotationTargets>()
            : new Dictionary<int, ScenarioAnnotationTargets>(annotations);
        CropTargetIds = cropTargetIds is null ? [] : Array.AsReadOnly(cropTargetIds.ToArray());
        AvoidTargetIds = avoidTargetIds is null ? new Dictionary<int, string>() : new Dictionary<int, string>(avoidTargetIds);
    }

    /// <summary>
    /// Gets the mapping from zero-based annotation index to resolved target identifiers.
    /// </summary>
    public IReadOnlyDictionary<int, ScenarioAnnotationTargets> Annotations { get; }

    /// <summary>
    /// Gets the ordered target identifiers registered for element-union cropping.
    /// </summary>
    public IReadOnlyList<string> CropTargetIds { get; }

    /// <summary>
    /// Gets the mapping from avoid-entry index to resolved obstacle target identifier.
    /// </summary>
    public IReadOnlyDictionary<int, string> AvoidTargetIds { get; }

    /// <summary>
    /// Converts <see cref="Annotations"/> into the legacy tuple dictionary shape for backward-compatible writers.
    /// </summary>
    /// <returns>A dictionary mapping annotation index to <c>(TargetId, FromId, ToId)</c>.</returns>
    public Dictionary<int, (string? TargetId, string? FromId, string? ToId)> ToLegacyDictionary() =>
        Annotations.ToDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value is null ? (null, null, null) : (kvp.Value.TargetId, kvp.Value.FromId, kvp.Value.ToId)
        );

    /// <summary>
    /// Creates a <see cref="ScenarioScreenshotTargetMap"/> from a legacy tuple dictionary.
    /// </summary>
    /// <param name="targetIds">Legacy annotation target map.</param>
    /// <param name="cropTargetIds">Optional ordered target identifiers registered for element-union cropping.</param>
    /// <returns>A new <see cref="ScenarioScreenshotTargetMap"/>.</returns>
    public static ScenarioScreenshotTargetMap FromLegacyDictionary(
        IReadOnlyDictionary<int, (string? TargetId, string? FromId, string? ToId)> targetIds,
        IReadOnlyList<string>? cropTargetIds = null
    )
    {
        ArgumentNullException.ThrowIfNull(targetIds);
        var mapped = targetIds.ToDictionary(
            kvp => kvp.Key,
            kvp => new ScenarioAnnotationTargets(kvp.Value.TargetId, kvp.Value.FromId, kvp.Value.ToId)
        );
        return new ScenarioScreenshotTargetMap(mapped, cropTargetIds);
    }
}
