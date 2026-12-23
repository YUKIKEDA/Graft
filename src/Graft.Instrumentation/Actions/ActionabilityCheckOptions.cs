namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Configuration for <see cref="IActionabilityChecker.WaitForStable"/>.
/// </summary>
public sealed record ActionabilityCheckOptions
{
    /// <summary>
    /// Default number of consecutive stationary samples required.
    /// </summary>
    public const int DefaultStableFrames = 3;

    /// <summary>
    /// Default interval between samples, in milliseconds.
    /// </summary>
    public const int DefaultFrameIntervalMs = 16;

    /// <summary>
    /// Default timeout budget, in milliseconds.
    /// </summary>
    public const int DefaultTimeoutMs = 5000;

    /// <summary>
    /// Default edge/size tolerance in logical DIPs.
    /// </summary>
    public const double DefaultTolerance = 0.01;

    /// <summary>
    /// Gets the required consecutive stationary sample count.
    /// </summary>
    public int StableFrames { get; init; } = DefaultStableFrames;

    /// <summary>
    /// Gets the delay between samples in milliseconds.
    /// </summary>
    public int FrameIntervalMs { get; init; } = DefaultFrameIntervalMs;

    /// <summary>
    /// Gets the maximum wait budget in milliseconds.
    /// </summary>
    public int TimeoutMs { get; init; } = DefaultTimeoutMs;

    /// <summary>
    /// Gets a value indicating whether to verify bounding-box stability across consecutive samples.
    /// </summary>
    public bool CheckStability { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether to verify the click point is not occluded by another element.
    /// </summary>
    public bool CheckOcclusion { get; init; }

    /// <summary>
    /// Gets the maximum allowed difference between consecutive bounds samples in logical DIPs.
    /// </summary>
    public double Tolerance { get; init; } = DefaultTolerance;
}

#endif
