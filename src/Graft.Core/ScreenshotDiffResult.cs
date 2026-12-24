namespace Graft.Core;

/// <summary>
/// Result of a screenshot expectation and pixel-diff comparison.
/// </summary>
public sealed class ScreenshotDiffResult
{
    /// <summary>
    /// Gets a value indicating whether the captured screenshot matched the baseline within the configured thresholds (or updated the baseline).
    /// </summary>
    public required bool Matched { get; init; }

    /// <summary>
    /// Gets the width of the captured screenshot in pixels.
    /// </summary>
    public required int Width { get; init; }

    /// <summary>
    /// Gets the height of the captured screenshot in pixels.
    /// </summary>
    public required int Height { get; init; }

    /// <summary>
    /// Gets the number of unmasked pixels exceeding the configured channel tolerance.
    /// </summary>
    public required int DiffPixelCount { get; init; }

    /// <summary>
    /// Gets the total number of pixels in the captured image (<see cref="Width"/> * <see cref="Height"/>).
    /// </summary>
    public required int TotalPixelCount { get; init; }

    /// <summary>
    /// Gets the ratio of mismatched pixels to total pixels (<c>0.0</c>–<c>1.0</c>).
    /// </summary>
    public required double DiffPixelRatio { get; init; }

    /// <summary>
    /// Gets the resolved full path to the baseline PNG file.
    /// </summary>
    public required string BaselinePath { get; init; }

    /// <summary>
    /// Gets the full path to the written <c>.actual.png</c> artifact when a mismatch occurred, or <see langword="null"/> on match.
    /// </summary>
    public string? ActualPath { get; init; }

    /// <summary>
    /// Gets the full path to the written <c>.diff.png</c> artifact when a same-dimension mismatch occurred, or <see langword="null"/> otherwise.
    /// </summary>
    public string? DiffPath { get; init; }

    /// <summary>
    /// Gets a value indicating whether the baseline file was created or overwritten instead of compared.
    /// </summary>
    public required bool BaselineUpdated { get; init; }
}
