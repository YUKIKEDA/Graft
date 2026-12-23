namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Tracks consecutive element bounds samples and determines when an element has stabilized.
/// </summary>
public sealed class ActionabilityStabilityTracker
{
    private readonly int _requiredStableFrames;
    private readonly double _tolerance;
    private BoundsSnapshot? _anchor;
    private BoundsSnapshot? _last;
    private int _stableCount;

    /// <summary>
    /// Initializes a new instance of the <see cref="ActionabilityStabilityTracker"/> class.
    /// </summary>
    /// <param name="requiredStableFrames">Required consecutive stationary samples (must be &gt;= 2).</param>
    /// <param name="tolerance">Maximum allowed difference from the streak anchor (must be finite and non-negative).</param>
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
    public BoundsSnapshot? LastBounds => _last;

    /// <summary>
    /// Gets the prior sample or streak anchor that <see cref="LastBounds"/> was compared against, or <see langword="null"/>.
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
    /// <returns><see langword="true"/> once <c>requiredStableFrames</c> consecutive samples match the streak anchor.</returns>
    public bool RecordSample(BoundsSnapshot current)
    {
        if (_anchor is { } anchor && anchor.Matches(current, _tolerance))
        {
            PreviousBounds = anchor;
            _last = current;
            _stableCount++;
        }
        else
        {
            PreviousBounds = _anchor;
            _anchor = current;
            _last = current;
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
        PreviousBounds is { } prev && _last is { } last
            ? $"Element '{automationId}' is not actionable (animating: bounds changed from {prev} to {last})."
            : $"Element '{automationId}' is not actionable (animating: bounds did not stabilize within {_requiredStableFrames} consecutive samples).";
}

#endif
