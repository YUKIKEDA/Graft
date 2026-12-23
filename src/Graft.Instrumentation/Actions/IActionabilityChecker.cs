using Graft.Instrumentation.Elements;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Immutable screen-space bounds snapshot used for stability checks.
/// </summary>
/// <param name="Left">Left coordinate in pixels.</param>
/// <param name="Top">Top coordinate in pixels.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
public readonly record struct BoundsSnapshot(double Left, double Top, double Width, double Height)
{
    /// <summary>
    /// Determines whether another snapshot is within <paramref name="tolerance"/> on every edge and dimension.
    /// </summary>
    /// <param name="other">Other snapshot to compare against.</param>
    /// <param name="tolerance">Non-negative maximum allowed delta.</param>
    /// <returns><see langword="true"/> when all components differ by at most <paramref name="tolerance"/>.</returns>
    public bool Matches(BoundsSnapshot other, double tolerance) =>
        Math.Abs(Left - other.Left) <= tolerance
        && Math.Abs(Top - other.Top) <= tolerance
        && Math.Abs(Width - other.Width) <= tolerance
        && Math.Abs(Height - other.Height) <= tolerance;

    /// <summary>
    /// Formats this snapshot for diagnostic messages.
    /// </summary>
    /// <returns>Compact coordinate summary.</returns>
    public override string ToString() => $"({Left:0.##},{Top:0.##},{Width:0.##}x{Height:0.##})";
}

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
    /// Default edge/size tolerance in pixels/DIPs.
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
    /// Gets a value indicating whether to verify the click point is not occluded by another element.
    /// </summary>
    public bool CheckOcclusion { get; init; }

    /// <summary>
    /// Gets the maximum allowed difference between consecutive bounds samples.
    /// </summary>
    public double Tolerance { get; init; } = DefaultTolerance;
}

/// <summary>
/// Tracks consecutive element bounds samples and determines when an element has stabilized.
/// </summary>
public sealed class ActionabilityStabilityTracker
{
    private readonly int _requiredStableFrames;
    private readonly double _tolerance;
    private BoundsSnapshot? _previous;
    private int _stableCount;

    /// <summary>
    /// Initializes a new instance of the <see cref="ActionabilityStabilityTracker"/> class.
    /// </summary>
    /// <param name="requiredStableFrames">Required consecutive stationary samples (must be &gt;= 2).</param>
    /// <param name="tolerance">Maximum allowed difference between consecutive samples (must be finite and non-negative).</param>
    public ActionabilityStabilityTracker(int requiredStableFrames, double tolerance)
    {
        if (requiredStableFrames < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(requiredStableFrames), requiredStableFrames, "Stable frame count must be at least 2.");
        }

        if (!double.IsFinite(tolerance) || tolerance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), tolerance, "Tolerance must be a finite non-negative number.");
        }

        _requiredStableFrames = requiredStableFrames;
        _tolerance = tolerance;
    }

    /// <summary>
    /// Gets the most recent bounds sample, or <see langword="null"/> before the first sample.
    /// </summary>
    public BoundsSnapshot? LastBounds => _previous;

    /// <summary>
    /// Gets the prior sample that <see cref="LastBounds"/> was compared against, or <see langword="null"/>.
    /// </summary>
    public BoundsSnapshot? PreviousBounds { get; private set; }

    /// <summary>
    /// Gets the current consecutive stationary sample count.
    /// </summary>
    public int StableCount => _stableCount;

    /// <summary>
    /// Records a new bounds sample and returns whether the stability window is satisfied.
    /// </summary>
    /// <param name="current">Current element bounds snapshot.</param>
    /// <returns><see langword="true"/> once <c>requiredStableFrames</c> consecutive matching samples have been observed.</returns>
    public bool RecordSample(BoundsSnapshot current)
    {
        if (_previous is { } prev && prev.Matches(current, _tolerance))
        {
            PreviousBounds = prev;
            _previous = current;
            _stableCount++;
        }
        else
        {
            PreviousBounds = _previous;
            _previous = current;
            _stableCount = 1;
        }

        return _stableCount >= _requiredStableFrames;
    }

    /// <summary>
    /// Builds a diagnostic message describing why stability timed out.
    /// </summary>
    /// <param name="automationId">Target element automation id.</param>
    /// <returns>Human-readable failure message mentioning <c>animating</c>.</returns>
    public string FormatTimeoutMessage(string automationId) =>
        PreviousBounds is { } prev && _previous is { } last
            ? $"Element '{automationId}' is not actionable (animating: bounds changed from {prev} to {last})."
            : $"Element '{automationId}' is not actionable (animating: bounds did not stabilize within {_requiredStableFrames} consecutive samples).";
}

/// <summary>
/// Framework-specific actionability stability and hit-test occlusion check (<c>waitForStable</c>).
/// </summary>
public interface IActionabilityChecker
{
    /// <summary>
    /// Waits until the element's bounds stabilize across consecutive frames and optionally verifies hit-test occlusion.
    /// </summary>
    /// <param name="selector">Target element selector.</param>
    /// <param name="options">Stability and occlusion check settings.</param>
    /// <exception cref="ElementResolveException">Selector or resolve failures.</exception>
    /// <exception cref="ElementActionException">Element is animating or occluded when the check times out.</exception>
    void WaitForStable(ElementSelector selector, ActionabilityCheckOptions options);
}

#endif
