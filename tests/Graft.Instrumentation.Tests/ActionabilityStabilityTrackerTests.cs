using System.Globalization;
using Graft.Instrumentation.Actions;

namespace Graft.Instrumentation.Tests;

public sealed class ActionabilityStabilityTrackerTests
{
    /// <summary>
    /// Stability tracker converges only after the required number of consecutive matching samples.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tracker configured with requiredStableFrames=3 and tolerance=0.5
    ///
    /// Steps:
    /// - Record a moving sequence followed by three identical samples
    ///
    /// Expected:
    /// - Returns false while bounds move and on the first two stationary samples
    /// - Returns true on the third consecutive stationary sample
    /// </remarks>
    [Fact]
    public void RecordSample_ResetsOnMovement_ConvergesAfterRequiredFrames()
    {
        var tracker = new ActionabilityStabilityTracker(requiredStableFrames: 3, tolerance: 0.5);

        Assert.False(tracker.RecordSample(new BoundsSnapshot(0, 0, 100, 40)));
        Assert.Equal(1, tracker.StableCount);

        Assert.False(tracker.RecordSample(new BoundsSnapshot(10, 0, 100, 40)));
        Assert.Equal(1, tracker.StableCount);

        Assert.False(tracker.RecordSample(new BoundsSnapshot(10.2, 0, 100, 40)));
        Assert.Equal(2, tracker.StableCount);

        // Exceeds tolerance -> streak resets to 1.
        Assert.False(tracker.RecordSample(new BoundsSnapshot(12, 0, 100, 40)));
        Assert.Equal(1, tracker.StableCount);

        Assert.False(tracker.RecordSample(new BoundsSnapshot(12, 0, 100, 40)));
        Assert.Equal(2, tracker.StableCount);

        Assert.True(tracker.RecordSample(new BoundsSnapshot(12, 0, 100, 40)));
        Assert.Equal(3, tracker.StableCount);
    }

    /// <summary>
    /// FormatTimeoutMessage reports animating and includes the changing bounds snapshots.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tracker has recorded two distinct bounds snapshots
    ///
    /// Steps:
    /// - Call FormatTimeoutMessage with automation id "SaveButton"
    ///
    /// Expected:
    /// - Message contains the automation id, "animating", and both bounds coordinates
    /// </remarks>
    [Fact]
    public void FormatTimeoutMessage_IncludesAnimatingAndBounds()
    {
        var tracker = new ActionabilityStabilityTracker(requiredStableFrames: 3, tolerance: 0.01);
        tracker.RecordSample(new BoundsSnapshot(10, 20, 100, 30));
        tracker.RecordSample(new BoundsSnapshot(25, 20, 100, 30));

        var message = tracker.FormatTimeoutMessage("SaveButton");

        Assert.Contains("SaveButton", message, StringComparison.Ordinal);
        Assert.Contains("animating", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("(10,20,100x30)", message, StringComparison.Ordinal);
        Assert.Contains("(25,20,100x30)", message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Invalid frame counts or tolerances throw ArgumentOutOfRangeException.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Frame count below 2 or negative/non-finite tolerance
    ///
    /// Steps:
    /// - Construct ActionabilityStabilityTracker
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException
    /// </remarks>
    [Theory]
    [InlineData(1, 0.01)]
    [InlineData(0, 0.01)]
    [InlineData(3, -0.1)]
    [InlineData(3, double.NaN)]
    public void Constructor_InvalidParameters_ThrowsArgumentOutOfRange(int frames, double tolerance)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ActionabilityStabilityTracker(frames, tolerance));
    }

    /// <summary>
    /// Stability tracker anchors each streak to its first sample so slow cumulative drift resets the streak.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tracker configured with requiredStableFrames=3 and tolerance=0.01
    ///
    /// Steps:
    /// - Record samples 0.0, 0.008, and 0.016
    ///
    /// Expected:
    /// - Sample 0.008 matches anchor 0.0 (StableCount=2)
    /// - Sample 0.016 exceeds tolerance from anchor 0.0 and resets StableCount to 1
    /// </remarks>
    [Fact]
    public void RecordSample_CumulativeDriftBeyondTolerance_ResetsStreak()
    {
        var tracker = new ActionabilityStabilityTracker(requiredStableFrames: 3, tolerance: 0.01);

        Assert.False(tracker.RecordSample(new BoundsSnapshot(0.0, 0, 100, 40)));
        Assert.Equal(1, tracker.StableCount);

        Assert.False(tracker.RecordSample(new BoundsSnapshot(0.008, 0, 100, 40)));
        Assert.Equal(2, tracker.StableCount);

        Assert.False(tracker.RecordSample(new BoundsSnapshot(0.016, 0, 100, 40)));
        Assert.Equal(1, tracker.StableCount);
        Assert.Equal(new BoundsSnapshot(0.0, 0, 100, 40), tracker.PreviousBounds);
        Assert.Equal(new BoundsSnapshot(0.016, 0, 100, 40), tracker.LastBounds);
    }

    /// <summary>
    /// BoundsSnapshot.ToString formats coordinates with invariant decimal separators under comma-decimal cultures.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - CurrentThread.CurrentCulture set to de-DE
    /// - BoundsSnapshot with fractional values
    ///
    /// Steps:
    /// - Call ToString() on BoundsSnapshot(10.5, 20.25, 100.5, 30.75)
    ///
    /// Expected:
    /// - Output equals "(10.5,20.25,100.5x30.75)" using dot decimal separators
    /// </remarks>
    [Fact]
    public void BoundsSnapshot_ToString_UsesInvariantCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var snapshot = new BoundsSnapshot(10.5, 20.25, 100.5, 30.75);

            Assert.Equal("(10.5,20.25,100.5x30.75)", snapshot.ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// BoundsSnapshot.Matches rejects negative and non-finite tolerances.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Two identical BoundsSnapshot values
    /// - InlineData covering -0.01, NaN, PositiveInfinity, and NegativeInfinity
    ///
    /// Steps:
    /// - Call Matches with each invalid tolerance
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException
    /// </remarks>
    [Theory]
    [InlineData(-0.01)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void BoundsSnapshot_Matches_InvalidTolerance_ThrowsArgumentOutOfRange(double tolerance)
    {
        var snapshot = new BoundsSnapshot(1, 2, 3, 4);

        Assert.Throws<ArgumentOutOfRangeException>(() => snapshot.Matches(snapshot, tolerance));
    }
}
