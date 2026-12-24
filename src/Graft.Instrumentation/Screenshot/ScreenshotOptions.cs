using Graft.Instrumentation.Elements;

namespace Graft.Instrumentation.Screenshot;

#if GRAFT_TEST

/// <summary>
/// Options for <c>screenshot</c> capture (window PNG, or an element clip when
/// <see cref="Selector"/> is set).
/// </summary>
public sealed class ScreenshotOptions
{
    /// <summary>
    /// Gets the default options instance (target window, no element clip).
    /// </summary>
    public static ScreenshotOptions Default { get; } = new();

    /// <summary>
    /// Gets an optional element selector. When unset, the target window is captured.
    /// </summary>
    public ElementSelector? Selector { get; init; }

    /// <summary>
    /// Gets optional target selectors to measure in the same UI dispatcher pass as the screenshot render.
    /// </summary>
    public IReadOnlyList<ScreenshotTargetSpec>? Targets { get; init; }

    /// <summary>
    /// Gets optional non-negative padding in pixels around an element clip, clamped to the rendered bitmap bounds.
    /// </summary>
    public int? PaddingPx { get; init; }

    /// <summary>
    /// Gets the optional background mode (<c>transparent</c>, <c>theme</c>, or <c>white</c>).
    /// </summary>
    public string? Background { get; init; }

    /// <summary>
    /// Gets the optional fixed capture DPI override (<c>24.0</c>–<c>960.0</c>), applied to both axes.
    /// </summary>
    public double? Dpi { get; init; }

    /// <summary>
    /// Gets a value indicating whether to collect visible leaf UI element obstacles in the same UI dispatcher frame.
    /// </summary>
    public bool IncludeObstacles { get; init; }

    /// <summary>
    /// Gets a value indicating whether an element clip was requested.
    /// </summary>
    public bool HasElementSelector =>
        Selector is not null && (!string.IsNullOrWhiteSpace(Selector.AutomationId) || Selector.HasScoringField || Selector.RuntimeId is not null);
}

#endif
