namespace Graft.Docs;

/// <summary>
/// Per-annotation highlight configuration options.
/// </summary>
/// <param name="Spotlight"><see langword="true"/> to dim the surrounding image outside the highlight target.</param>
/// <param name="BorderPlacement">Optional per-annotation border placement override.</param>
/// <param name="BorderOffsetPx">Optional per-annotation finite non-negative border offset in pixels.</param>
public sealed record HighlightOptions(bool Spotlight = false, HighlightBorderPlacement? BorderPlacement = null, double? BorderOffsetPx = null);
