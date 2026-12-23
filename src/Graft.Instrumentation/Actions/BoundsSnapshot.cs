using System.Globalization;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Immutable logical DIP bounds snapshot used for stability checks.
/// </summary>
/// <param name="Left">Left coordinate in logical DIPs.</param>
/// <param name="Top">Top coordinate in logical DIPs.</param>
/// <param name="Width">Width in logical DIPs.</param>
/// <param name="Height">Height in logical DIPs.</param>
public readonly record struct BoundsSnapshot(double Left, double Top, double Width, double Height)
{
    /// <summary>
    /// Determines whether another snapshot is within <paramref name="tolerance"/> on every edge and dimension.
    /// </summary>
    /// <param name="other">Other snapshot to compare against.</param>
    /// <param name="tolerance">Finite non-negative maximum allowed delta in logical DIPs.</param>
    /// <returns><see langword="true"/> when all components differ by at most <paramref name="tolerance"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative or non-finite.</exception>
    public bool Matches(BoundsSnapshot other, double tolerance)
    {
        if (!double.IsFinite(tolerance) || tolerance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), tolerance, "Tolerance must be a finite non-negative number.");
        }

        return Math.Abs(Left - other.Left) <= tolerance
            && Math.Abs(Top - other.Top) <= tolerance
            && Math.Abs(Width - other.Width) <= tolerance
            && Math.Abs(Height - other.Height) <= tolerance;
    }

    /// <summary>
    /// Formats this snapshot for diagnostic messages using invariant formatting.
    /// </summary>
    /// <returns>Compact coordinate summary.</returns>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"({Left:0.##},{Top:0.##},{Width:0.##}x{Height:0.##})");
}

#endif
