using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;

namespace Graft.Docs;

/// <summary>
/// Discriminated target specification for <see cref="SessionScreenshotAnnotator"/>:
/// a single element selector, a multi-element selector union, or an explicit pixel-space rectangle.
/// </summary>
public readonly struct CaptureTarget
{
    private enum TargetKind
    {
        None = 0,
        SingleSelector,
        UnionSelectors,
        ExplicitRect,
    }

    private readonly TargetKind _kind;

    private CaptureTarget(TargetKind kind, Selector? selector, IReadOnlyList<Selector>? selectors, ScreenshotRect? rect)
    {
        _kind = kind;
        Selector = selector;
        Selectors = selectors;
        Rect = rect;
    }

    /// <summary>
    /// Gets the single wire-compatible selector when created via <see cref="FromAutomationId"/> or <see cref="FromSelector"/>.
    /// </summary>
    public Selector? Selector { get; }

    /// <summary>
    /// Gets the ordered wire-compatible selectors when created via <see cref="Union(IReadOnlyList{Graft.Core.Selectors.Selector})"/>
    /// or <see cref="Union(string[])"/>.
    /// </summary>
    public IReadOnlyList<Selector>? Selectors { get; }

    /// <summary>
    /// Gets the explicit pixel-space rectangle when created via <see cref="FromRect"/>.
    /// </summary>
    public ScreenshotRect? Rect { get; }

    /// <summary>
    /// Creates a capture target matching a single element by automation id.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <returns>A <see cref="CaptureTarget"/> targeting a single element.</returns>
    public static CaptureTarget FromAutomationId(string automationId) => FromSelector(Selector.ByAutomationId(automationId));

    /// <summary>
    /// Creates a capture target matching a single element by a wire-compatible <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <returns>A <see cref="CaptureTarget"/> targeting a single element.</returns>
    public static CaptureTarget FromSelector(Selector selector)
    {
        ScreenshotTargetRegistry.Validate(selector, nameof(selector));
        return new CaptureTarget(TargetKind.SingleSelector, selector, null, null);
    }

    /// <summary>
    /// Creates a capture target representing the minimal union bounding box enclosing all specified wire-compatible selectors.
    /// </summary>
    /// <param name="selectors">Non-empty list of wire-compatible element selectors.</param>
    /// <returns>A <see cref="CaptureTarget"/> targeting the union of all specified elements.</returns>
    public static CaptureTarget Union(IReadOnlyList<Selector> selectors)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        if (selectors.Count == 0)
        {
            throw new ArgumentException("Union target requires at least one selector.", nameof(selectors));
        }

        var copy = new Selector[selectors.Count];
        for (var i = 0; i < selectors.Count; i++)
        {
            var selector = selectors[i];
            ScreenshotTargetRegistry.Validate(selector, nameof(selectors));
            copy[i] = selector;
        }

        return new CaptureTarget(TargetKind.UnionSelectors, null, Array.AsReadOnly(copy), null);
    }

    /// <summary>
    /// Creates a capture target representing the minimal union bounding box enclosing all elements matching <paramref name="automationIds"/>.
    /// </summary>
    /// <param name="automationIds">Non-empty array of element automation ids.</param>
    /// <returns>A <see cref="CaptureTarget"/> targeting the union of all specified elements.</returns>
    public static CaptureTarget Union(params string[] automationIds)
    {
        ArgumentNullException.ThrowIfNull(automationIds);
        if (automationIds.Length == 0)
        {
            throw new ArgumentException("Union target requires at least one automation id.", nameof(automationIds));
        }

        var selectors = new Selector[automationIds.Length];
        for (var i = 0; i < automationIds.Length; i++)
        {
            selectors[i] = Selector.ByAutomationId(automationIds[i]);
        }

        return new CaptureTarget(TargetKind.UnionSelectors, null, Array.AsReadOnly(selectors), null);
    }

    /// <summary>
    /// Creates a capture target referencing an explicit pixel-space rectangle in captured PNG coordinates.
    /// </summary>
    /// <param name="rect">Pixel-space rectangle (<c>X &gt;= 0</c>, <c>Y &gt;= 0</c>, <c>Width &gt; 0</c>, <c>Height &gt; 0</c>).</param>
    /// <returns>A <see cref="CaptureTarget"/> targeting an explicit pixel rectangle.</returns>
    public static CaptureTarget FromRect(ScreenshotRect rect)
    {
        rect.ValidateBasic(nameof(rect));
        return new CaptureTarget(TargetKind.ExplicitRect, null, null, rect);
    }

    internal void EnsureInitialized(string paramName)
    {
        if (_kind == TargetKind.None)
        {
            throw new ArgumentException("Capture target must be created with FromAutomationId, FromSelector, Union, or FromRect.", paramName);
        }
    }
}
