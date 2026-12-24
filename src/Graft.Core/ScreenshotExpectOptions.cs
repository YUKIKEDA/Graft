namespace Graft.Core;

/// <summary>
/// Options controlling screenshot pixel comparison in <see cref="GraftSession.ExpectScreenshotAsync"/> and <see cref="ElementQuery.ExpectScreenshotAsync"/>.
/// </summary>
public sealed class ScreenshotExpectOptions
{
    /// <summary>
    /// Environment variable that enables baseline creation and overwrite when set to <c>1</c> or <c>true</c> (case-insensitive).
    /// </summary>
    public const string UpdateSnapshotsEnvironmentVariable = "GRAFT_UPDATE_SNAPSHOTS";

    private double _maxDiffPixelRatio;

    /// <summary>
    /// Gets the maximum allowed per-channel absolute difference (<c>0</c>–<c>255</c>). Default is <c>0</c>.
    /// </summary>
    public int ChannelTolerance { get; init; }

    /// <summary>
    /// Gets the maximum allowed ratio of mismatched pixels to total image pixels (<c>0.0</c>–<c>1.0</c>). Default is <c>0.0</c>.
    /// </summary>
    public double MaxDiffPixelRatio
    {
        get => _maxDiffPixelRatio;
        init
        {
            _maxDiffPixelRatio = value;
            HasExplicitMaxDiffPixelRatio = true;
        }
    }

    /// <summary>
    /// Gets the optional maximum allowed count of mismatched pixels (&gt;= 0). Default is <see langword="null"/>.
    /// </summary>
    public int? MaxDiffPixels { get; init; }

    /// <summary>
    /// Gets optional pixel-space rectangles excluded from comparison and shown neutralized in diff output.
    /// </summary>
    public IReadOnlyList<ScreenshotMaskRegion>? MaskRegions { get; init; }

    /// <summary>
    /// Gets a value indicating whether to create or overwrite the baseline PNG instead of comparing.
    /// </summary>
    public bool UpdateBaseline { get; init; }

    /// <summary>
    /// Gets the optional directory for mismatch artifacts (<c>.actual.png</c> and <c>.diff.png</c>).
    /// When <see langword="null"/>, defaults to the sibling directory containing the baseline PNG.
    /// </summary>
    public string? DiffOutputDirectory { get; init; }

    /// <summary>
    /// Gets optional capture options (<see cref="ScreenshotCaptureOptions.PaddingPx"/>, <see cref="ScreenshotCaptureOptions.Background"/>, and related fields).
    /// </summary>
    public ScreenshotCaptureOptions? CaptureOptions { get; init; }

    internal bool HasExplicitMaxDiffPixelRatio { get; private set; }
}
