using System.Globalization;

namespace Graft.Docs;

/// <summary>
/// Exception thrown by <see cref="CalloutLayoutEngine"/> under <see cref="AnnotationLayoutMode.Strict"/> when a callout or badge
/// cannot be placed inside canvas bounds without overlapping obstacles.
/// </summary>
public sealed class AnnotationLayoutException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AnnotationLayoutException"/> class.
    /// </summary>
    /// <param name="annotationIndex">Zero-based index of the failing annotation in <see cref="AnnotatedScreenshot.Annotations"/>.</param>
    /// <param name="annotationType">Annotation type (<c>callout</c> or <c>badge</c>).</param>
    /// <param name="targetId">Resolved target identifier for the failing annotation, when available.</param>
    /// <param name="label">Annotation label or badge text, when available.</param>
    /// <param name="canvasBounds">Canvas bounds in output PNG pixels.</param>
    /// <param name="blockingObstacles">Concise list of obstacles intersecting evaluated candidate placements.</param>
    public AnnotationLayoutException(
        int annotationIndex,
        string annotationType,
        string? targetId,
        string? label,
        PixelRect canvasBounds,
        IReadOnlyList<PixelRect> blockingObstacles
    )
        : base(BuildMessage(annotationIndex, annotationType, targetId, label, canvasBounds, blockingObstacles))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(annotationType);
        ArgumentNullException.ThrowIfNull(blockingObstacles);

        AnnotationIndex = annotationIndex;
        AnnotationType = annotationType;
        TargetId = targetId;
        Label = label;
        CanvasBounds = canvasBounds;
        BlockingObstacles = Array.AsReadOnly(blockingObstacles.ToArray());
    }

    /// <summary>
    /// Gets the zero-based index of the failing annotation.
    /// </summary>
    public int AnnotationIndex { get; }

    /// <summary>
    /// Gets the failing annotation type (<c>callout</c> or <c>badge</c>).
    /// </summary>
    public string AnnotationType { get; }

    /// <summary>
    /// Gets the target identifier of the failing annotation, when available.
    /// </summary>
    public string? TargetId { get; }

    /// <summary>
    /// Gets the text label of the failing annotation, when available.
    /// </summary>
    public string? Label { get; }

    /// <summary>
    /// Gets the canvas bounding rectangle in output PNG pixels.
    /// </summary>
    public PixelRect CanvasBounds { get; }

    /// <summary>
    /// Gets the concise list of blocking obstacle rectangles that collided with candidate placements.
    /// </summary>
    public IReadOnlyList<PixelRect> BlockingObstacles { get; }

    private static string BuildMessage(
        int annotationIndex,
        string annotationType,
        string? targetId,
        string? label,
        PixelRect canvasBounds,
        IReadOnlyList<PixelRect>? blockingObstacles
    )
    {
        var count = blockingObstacles?.Count ?? 0;
        var parts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(targetId))
        {
            parts.Add($"target '{targetId}'");
        }

        if (!string.IsNullOrWhiteSpace(label))
        {
            parts.Add($"label '{label}'");
        }

        var detailClause = parts.Count > 0 ? $" ({string.Join(", ", parts)})" : string.Empty;
        var reason =
            count > 0
                ? string.Create(CultureInfo.InvariantCulture, $"without overlapping {count} blocking obstacle(s)")
                : "without clipping outside canvas bounds";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Could not place {annotationType} annotation #{annotationIndex}{detailClause} inside {canvasBounds.Width:0}x{canvasBounds.Height:0} canvas {reason}. Add canvasPadding, switch callout placement to 'auto', shorten the label, or opt into AnnotationLayoutMode.BestEffort."
        );
    }
}
