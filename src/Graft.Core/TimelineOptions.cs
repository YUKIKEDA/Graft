namespace Graft.Core;

/// <summary>
/// Opt-in operation timeline recording for a <see cref="GraftSession"/>.
/// </summary>
public sealed class TimelineOptions
{
    /// <summary>
    /// Gets the default per-frame dwell used by the HTML viewer (milliseconds).
    /// </summary>
    public const int DefaultFrameDelayMilliseconds = 800;

    /// <summary>
    /// Gets the default maximum number of frames captured for one session.
    /// </summary>
    public const int DefaultMaxFrames = 500;

    /// <summary>
    /// Gets the directory that receives <c>frames/</c>, <c>timeline.json</c>, and <c>index.html</c>.
    /// </summary>
    /// <remarks>Required when timeline recording is enabled.</remarks>
    public required string OutputDirectory { get; init; }

    /// <summary>
    /// Gets whether artifacts are always kept or only after a Graft failure.
    /// </summary>
    public TimelineRetention Retention { get; init; } = TimelineRetention.Always;

    /// <summary>
    /// Gets the HTML viewer default frame delay in milliseconds.
    /// </summary>
    public int FrameDelayMilliseconds { get; init; } = DefaultFrameDelayMilliseconds;

    /// <summary>
    /// Gets the maximum number of frames captured before additional captures are skipped.
    /// </summary>
    /// <remarks>Non-positive values fall back to <see cref="DefaultMaxFrames"/>.</remarks>
    public int MaxFrames { get; init; } = DefaultMaxFrames;

    /// <summary>
    /// Gets a value indicating whether to automatically highlight action targets during timeline capture (opt-in, default <see langword="false"/>).
    /// </summary>
    public bool AutoHighlight { get; init; }

    /// <summary>
    /// Gets the auto-highlight duration in milliseconds when <see cref="AutoHighlight"/> is enabled (default 600).
    /// </summary>
    public int HighlightDurationMs { get; init; } = 600;
}
