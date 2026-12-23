using Graft.Instrumentation.Elements;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Framework-specific visual element highlight overlay (<c>highlight</c>, <c>clearHighlight</c>).
/// </summary>
public interface IElementHighlighter
{
    /// <summary>
    /// Renders a non-hit-testable highlight overlay around the element matched by <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Target element selector.</param>
    /// <param name="durationMs">Optional auto-removal duration in milliseconds. Null or 0 keeps it until <see cref="ClearHighlight"/>.</param>
    /// <param name="label">Optional caption text rendered with the highlight.</param>
    /// <param name="color">Optional color string (e.g. <c>#FF3B30</c>).</param>
    /// <exception cref="ElementResolveException">Selector or resolve failures.</exception>
    /// <exception cref="ElementActionException">Invalid color/duration or missing adorner layer.</exception>
    void Highlight(ElementSelector selector, int? durationMs, string? label, string? color);

    /// <summary>
    /// Removes all active highlight overlays.
    /// </summary>
    void ClearHighlight();
}

#endif
