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

    /// <summary>
    /// Gets optional extra environment variables merged over <c>launch.environment</c> with case-insensitive precedence.
    /// </summary>
    /// <remarks>
    /// Values are never emitted in logs, failure reports, or exception messages.
    /// Reserved Graft variables (<c>GRAFT_ENABLE</c>, <c>GRAFT_PIPE_NAME</c>, <c>GRAFT_CONNECT_TOKEN</c>),
    /// empty or whitespace-only keys, <see langword="null"/> values, and case-insensitive duplicate keys are rejected.
    /// </remarks>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>
    /// Gets optional runtime wait and polling options that override any root <c>waitOptions</c> declared in the Scenario document.
    /// </summary>
    /// <remarks>
    /// When non-<see langword="null"/>, this replaces <see cref="ScenarioDocument.WaitOptions"/> as a whole while preserving
    /// <see cref="Graft.Core.WaitOptions"/> non-positive fallback semantics. Per-step <c>timeoutMs</c> still takes precedence.
    /// </remarks>
    public WaitOptions? WaitOptions { get; init; }
}
