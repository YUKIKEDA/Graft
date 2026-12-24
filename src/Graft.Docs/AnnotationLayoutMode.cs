namespace Graft.Docs;

/// <summary>
/// Controls how <see cref="CalloutLayoutEngine"/> behaves when an annotation cannot be placed without overlapping obstacles or clipping outside the canvas.
/// </summary>
public enum AnnotationLayoutMode
{
    /// <summary>
    /// Throws <see cref="AnnotationLayoutException"/> when any callout or badge has no collision-free placement inside canvas bounds (default).
    /// </summary>
    Strict,

    /// <summary>
    /// Selects the minimum-penalty clamped placement without throwing when no collision-free placement exists.
    /// </summary>
    BestEffort,
}
