using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Explicit obstacle region to avoid during annotation auto-layout in a Scenario <c>screenshot</c> step,
/// specified as either a wire-compatible element <see cref="Target"/> or an explicit pixel-space <see cref="Rect"/>.
/// </summary>
public sealed record ScreenshotAvoidSpec
{
    private ScreenshotAvoidSpec(Selector? target, ScreenshotRect? rect)
    {
        Target = target;
        Rect = rect;
    }

    /// <summary>
    /// Gets the wire-compatible element selector to avoid, or <see langword="null"/> when <see cref="Rect"/> is set.
    /// </summary>
    public Selector? Target { get; }

    /// <summary>
    /// Gets the explicit pixel-space rectangle to avoid, or <see langword="null"/> when <see cref="Target"/> is set.
    /// </summary>
    public ScreenshotRect? Rect { get; }

    /// <summary>
    /// Creates an avoid specification targeting a UI element matched by <paramref name="target"/>.
    /// </summary>
    /// <param name="target">Wire-compatible element selector.</param>
    /// <returns>An avoid specification backed by <paramref name="target"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="target"/> uses Core-only filters or specifies no criteria.</exception>
    public static ScreenshotAvoidSpec FromTarget(Selector target)
    {
        ScreenshotTargetRegistry.Validate(target, nameof(target));
        return new ScreenshotAvoidSpec(target, rect: null);
    }

    /// <summary>
    /// Creates an avoid specification for an explicit pixel-space <paramref name="rect"/>.
    /// </summary>
    /// <param name="rect">Non-empty pixel-space rectangle with non-negative coordinates.</param>
    /// <returns>An avoid specification backed by <paramref name="rect"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rect"/> has negative origin or non-positive dimensions.</exception>
    public static ScreenshotAvoidSpec FromRect(ScreenshotRect rect)
    {
        if (rect.X < 0 || rect.Y < 0 || rect.Width <= 0 || rect.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rect), rect, "Avoid rectangle requires x >= 0, y >= 0, width > 0, and height > 0.");
        }

        return new ScreenshotAvoidSpec(target: null, rect);
    }
}
