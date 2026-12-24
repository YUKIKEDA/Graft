using Graft.Core;

namespace Graft.Docs;

/// <summary>
/// Discriminated target specification for <see cref="AnnotatedScreenshotBuilder"/>:
/// a single target id, a multi-target union, or an explicit pixel-space rectangle.
/// </summary>
public readonly struct AnnotationTarget
{
    private enum TargetKind
    {
        None = 0,
        SingleId,
        UnionIds,
        ExplicitRect,
    }

    private readonly TargetKind _kind;

    private AnnotationTarget(TargetKind kind, string? targetId, IReadOnlyList<string>? targetIds, ScreenshotRect? rect)
    {
        _kind = kind;
        TargetId = targetId;
        TargetIds = targetIds;
        Rect = rect;
    }

    /// <summary>
    /// Gets the single target id or automation id when created via <see cref="FromId"/>.
    /// </summary>
    public string? TargetId { get; }

    /// <summary>
    /// Gets the ordered target ids or automation ids when created via <see cref="Union(IReadOnlyList{string})"/>.
    /// </summary>
    public IReadOnlyList<string>? TargetIds { get; }

    /// <summary>
    /// Gets the explicit pixel-space rectangle when created via <see cref="FromRect"/>.
    /// </summary>
    public ScreenshotRect? Rect { get; }

    /// <summary>
    /// Creates a target referencing a single target id or automation id.
    /// </summary>
    /// <param name="targetOrAutomationId">Target id or element automation id present in screenshot bounds.</param>
    /// <returns>An <see cref="AnnotationTarget"/> targeting a single element.</returns>
    public static AnnotationTarget FromId(string targetOrAutomationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetOrAutomationId);
        return new AnnotationTarget(TargetKind.SingleId, targetOrAutomationId, null, null);
    }

    /// <summary>
    /// Creates a target representing the minimal union bounding box enclosing all specified target ids.
    /// </summary>
    /// <param name="targetOrAutomationIds">Non-empty list of target ids or element automation ids.</param>
    /// <returns>An <see cref="AnnotationTarget"/> targeting the union of all specified elements.</returns>
    public static AnnotationTarget Union(IReadOnlyList<string> targetOrAutomationIds)
    {
        ArgumentNullException.ThrowIfNull(targetOrAutomationIds);
        if (targetOrAutomationIds.Count == 0)
        {
            throw new ArgumentException("Union target requires at least one target id.", nameof(targetOrAutomationIds));
        }

        var copy = new string[targetOrAutomationIds.Count];
        for (var i = 0; i < targetOrAutomationIds.Count; i++)
        {
            var id = targetOrAutomationIds[i];
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException($"Union target id at index {i} must not be null or whitespace.", nameof(targetOrAutomationIds));
            }

            copy[i] = id;
        }

        return new AnnotationTarget(TargetKind.UnionIds, null, Array.AsReadOnly(copy), null);
    }

    /// <summary>
    /// Creates a target representing the minimal union bounding box enclosing all specified target ids.
    /// </summary>
    /// <param name="targetOrAutomationIds">Non-empty array of target ids or element automation ids.</param>
    /// <returns>An <see cref="AnnotationTarget"/> targeting the union of all specified elements.</returns>
    public static AnnotationTarget Union(params string[] targetOrAutomationIds) => Union((IReadOnlyList<string>)targetOrAutomationIds);

    /// <summary>
    /// Creates a target referencing an explicit pixel-space rectangle in captured PNG coordinates.
    /// </summary>
    /// <param name="rect">Pixel-space rectangle (<c>X &gt;= 0</c>, <c>Y &gt;= 0</c>, <c>Width &gt; 0</c>, <c>Height &gt; 0</c>).</param>
    /// <returns>An <see cref="AnnotationTarget"/> targeting an explicit pixel rectangle.</returns>
    public static AnnotationTarget FromRect(ScreenshotRect rect)
    {
        rect.ValidateBasic(nameof(rect));
        return new AnnotationTarget(TargetKind.ExplicitRect, null, null, rect);
    }

    internal void EnsureInitialized(string paramName)
    {
        if (_kind == TargetKind.None)
        {
            throw new ArgumentException("Annotation target must be created with FromId, Union, or FromRect.", paramName);
        }
    }
}
