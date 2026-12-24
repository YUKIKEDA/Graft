namespace Graft.Core.Scenario;

/// <summary>
/// Optional plug-in writer invoked by <see cref="ScenarioRunner"/> when a <c>screenshot</c> step
/// requests <c>svg</c>, <c>bakedPng</c>, <c>sidecarPath</c>, or <c>annotations</c>.
/// </summary>
public interface IScenarioAnnotationWriter
{
    /// <summary>
    /// Writes the requested annotated output and optional sidecar JSON file.
    /// </summary>
    /// <param name="screenshot">Captured screenshot containing atomic pixel-space bounds.</param>
    /// <param name="operation">Scenario screenshot operation metadata.</param>
    /// <param name="outputPath">Resolved destination image/SVG path.</param>
    /// <param name="sidecarPath">Optional resolved sidecar JSON path.</param>
    /// <param name="targetIds">Mapping from annotation index to capture target id(s).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when all outputs are written.</returns>
    Task WriteAsync(
        Screenshot screenshot,
        ScreenshotOperation operation,
        string outputPath,
        string? sidecarPath,
        IReadOnlyDictionary<int, (string? TargetId, string? FromId, string? ToId)> targetIds,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Writes the requested annotated or transformed output and optional sidecar JSON file using structured target mappings
    /// supporting single-element, multi-element union, explicit pixel-rectangle annotations, and element-union crop targets.
    /// </summary>
    /// <param name="screenshot">Captured screenshot containing atomic pixel-space bounds.</param>
    /// <param name="operation">Scenario screenshot operation metadata.</param>
    /// <param name="outputPath">Resolved destination image/SVG path.</param>
    /// <param name="sidecarPath">Optional resolved sidecar JSON path.</param>
    /// <param name="targetMap">Structured mapping of annotation targets and element-union crop targets.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when all outputs are written.</returns>
    Task WriteAsync(
        Screenshot screenshot,
        ScreenshotOperation operation,
        string outputPath,
        string? sidecarPath,
        ScenarioScreenshotTargetMap targetMap,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(targetMap);
        return WriteAsync(screenshot, operation, outputPath, sidecarPath, targetMap.ToLegacyDictionary(), cancellationToken);
    }
}
