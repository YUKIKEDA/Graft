namespace Graft.Core.Scenario;

/// <summary>
/// Optional file paths produced by a screenshot or screenshot-expectation scenario step.
/// </summary>
public sealed class ScenarioStepArtifacts
{
    /// <summary>
    /// Gets the written screenshot or SVG output path, when produced.
    /// </summary>
    public string? ScreenshotPath { get; init; }

    /// <summary>
    /// Gets the written sidecar JSON path, when produced.
    /// </summary>
    public string? SidecarPath { get; init; }

    /// <summary>
    /// Gets the resolved baseline PNG path for an <c>expectScreenshot</c> step, when evaluated.
    /// </summary>
    public string? BaselinePath { get; init; }

    /// <summary>
    /// Gets the written <c>.actual.png</c> path produced on an <c>expectScreenshot</c> mismatch, when written.
    /// </summary>
    public string? ActualPath { get; init; }

    /// <summary>
    /// Gets the written <c>.diff.png</c> path produced on a same-dimension <c>expectScreenshot</c> mismatch, when written.
    /// </summary>
    public string? DiffPath { get; init; }
}
