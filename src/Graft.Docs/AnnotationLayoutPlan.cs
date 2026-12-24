namespace Graft.Docs;

/// <summary>
/// Immutable layout plan produced by <see cref="CalloutLayoutEngine.ComputeLayout(AnnotatedScreenshot)"/> containing
/// resolved placements for every badge and callout in an <see cref="AnnotatedScreenshot"/>.
/// </summary>
public sealed class AnnotationLayoutPlan
{
    private readonly IReadOnlyDictionary<int, ResolvedBadgeLayout> _badges;
    private readonly IReadOnlyDictionary<int, ResolvedCalloutLayout> _callouts;

    internal AnnotationLayoutPlan(IReadOnlyDictionary<int, ResolvedBadgeLayout> badges, IReadOnlyDictionary<int, ResolvedCalloutLayout> callouts)
    {
        _badges = badges;
        _callouts = callouts;
    }

    /// <summary>
    /// Gets resolved badge placements keyed by annotation index in <see cref="AnnotatedScreenshot.Annotations"/>.
    /// </summary>
    public IReadOnlyDictionary<int, ResolvedBadgeLayout> Badges => _badges;

    /// <summary>
    /// Gets resolved callout placements keyed by annotation index in <see cref="AnnotatedScreenshot.Annotations"/>.
    /// </summary>
    public IReadOnlyDictionary<int, ResolvedCalloutLayout> Callouts => _callouts;
}
