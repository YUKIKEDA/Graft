namespace Graft.Core.Scenario;

/// <summary>
/// Runtime options for <see cref="ScenarioRunner"/>.
/// </summary>
public sealed class ScenarioRunOptions
{
    /// <summary>
    /// Gets an absolute app path that overrides the Scenario <c>launch.appPath</c>.
    /// </summary>
    /// <remarks>
    /// Useful in tests that resolve the target project at runtime.
    /// </remarks>
    public string? AppPath { get; init; }

    /// <summary>
    /// Gets a directory used to resolve a relative Scenario <c>launch.appPath</c>
    /// when <see cref="AppPath"/> is not set.
    /// </summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// Gets an optional writer handling annotated screenshot outputs (<c>svg</c>, <c>bakedPng</c>, <c>sidecarPath</c>, or <c>annotations</c>).
    /// </summary>
    public IScenarioAnnotationWriter? AnnotationWriter { get; init; }

    /// <summary>
    /// Gets an optional path to write the serialized <c>v: 1</c> <see cref="ScenarioRunResult"/> JSON inside a <c>finally</c> block.
    /// </summary>
    public string? ResultOutputPath { get; init; }
}
