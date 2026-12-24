using Graft.Core.Scenario;
using Graft.Core.Selectors;

namespace Graft.Core;

/// <summary>
/// Immutable post-capture crop specification supporting explicit pixel rectangles, element-union crops, and annotation auto-crops.
/// </summary>
public sealed record ScreenshotCropSpec
{
    /// <summary>
    /// Mode identifier string for annotation auto-crop in Scenario JSON and MCP requests.
    /// </summary>
    public const string AnnotationsMode = "annotations";

    private ScreenshotCropSpec(ScreenshotCropKind kind, ScreenshotRect? rect, IReadOnlyList<Selector>? targets, int paddingPx)
    {
        Kind = kind;
        Rect = rect;
        Targets = targets;
        PaddingPx = paddingPx;
    }

    /// <summary>
    /// Gets the active crop mode.
    /// </summary>
    public ScreenshotCropKind Kind { get; }

    /// <summary>
    /// Gets the explicit pixel rectangle when <see cref="Kind"/> is <see cref="ScreenshotCropKind.Rect"/>; otherwise <see langword="null"/>.
    /// </summary>
    public ScreenshotRect? Rect { get; }

    /// <summary>
    /// Gets the wire-compatible target selectors when <see cref="Kind"/> is <see cref="ScreenshotCropKind.Targets"/>; otherwise <see langword="null"/>.
    /// </summary>
    public IReadOnlyList<Selector>? Targets { get; }

    /// <summary>
    /// Gets the non-negative expansion padding in pixels for <see cref="ScreenshotCropKind.Targets"/> and <see cref="ScreenshotCropKind.Annotations"/>.
    /// </summary>
    public int PaddingPx { get; }

    /// <summary>
    /// Creates an explicit pixel-rectangle crop specification.
    /// </summary>
    /// <param name="rect">Pixel-space crop rectangle with non-negative origin and positive dimensions.</param>
    /// <returns>A crop specification targeting <paramref name="rect"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rect"/> has negative origin or non-positive size.</exception>
    public static ScreenshotCropSpec FromRect(ScreenshotRect rect)
    {
        ValidateRectDimensions(rect, nameof(rect));
        return new ScreenshotCropSpec(ScreenshotCropKind.Rect, rect, targets: null, paddingPx: 0);
    }

    /// <summary>
    /// Creates an explicit pixel-rectangle crop specification from coordinates and dimensions.
    /// </summary>
    /// <param name="x">Zero-based left coordinate in PNG pixels.</param>
    /// <param name="y">Zero-based top coordinate in PNG pixels.</param>
    /// <param name="width">Width in PNG pixels.</param>
    /// <param name="height">Height in PNG pixels.</param>
    /// <returns>A crop specification targeting the given rectangle.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Origin is negative or size is non-positive.</exception>
    public static ScreenshotCropSpec FromRect(int x, int y, int width, int height) => FromRect(new ScreenshotRect(x, y, width, height));

    /// <summary>
    /// Creates an element-union crop specification from one or more wire-compatible selectors.
    /// </summary>
    /// <param name="targets">Non-empty list of wire-compatible element selectors.</param>
    /// <param name="paddingPx">Optional non-negative pixel padding expanded around the union before clamping to captured bounds.</param>
    /// <returns>A crop specification targeting the union of <paramref name="targets"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="targets"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="targets"/> is empty or contains an invalid or Core-only filtered selector.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="paddingPx"/> is negative.</exception>
    public static ScreenshotCropSpec FromTargets(IReadOnlyList<Selector> targets, int paddingPx = 0)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (targets.Count == 0)
        {
            throw new ArgumentException("Crop targets must contain at least one selector.", nameof(targets));
        }

        if (paddingPx < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(paddingPx), paddingPx, "Crop paddingPx must be non-negative.");
        }

        var copy = new Selector[targets.Count];
        for (var i = 0; i < targets.Count; i++)
        {
            var selector = targets[i];
            if (selector is null)
            {
                throw new ArgumentException($"Crop targets[{i}] must not be null.", nameof(targets));
            }

            ScreenshotTargetRegistry.Validate(selector, nameof(targets));
            copy[i] = selector;
        }

        return new ScreenshotCropSpec(ScreenshotCropKind.Targets, rect: null, Array.AsReadOnly(copy), paddingPx);
    }

    /// <summary>
    /// Creates an annotation auto-crop specification enclosing all annotations with optional pixel padding.
    /// </summary>
    /// <param name="paddingPx">Optional non-negative pixel padding expanded around the annotation bounding box before clamping to captured bounds.</param>
    /// <returns>An annotation auto-crop specification.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="paddingPx"/> is negative.</exception>
    public static ScreenshotCropSpec FromAnnotations(int paddingPx = 0)
    {
        if (paddingPx < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(paddingPx), paddingPx, "Crop paddingPx must be non-negative.");
        }

        return new ScreenshotCropSpec(ScreenshotCropKind.Annotations, rect: null, targets: null, paddingPx);
    }

    /// <inheritdoc />
    public bool Equals(ScreenshotCropSpec? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || Kind != other.Kind || Rect != other.Rect || PaddingPx != other.PaddingPx)
        {
            return false;
        }

        if (Targets is null && other.Targets is null)
        {
            return true;
        }

        if (Targets is null || other.Targets is null || Targets.Count != other.Targets.Count)
        {
            return false;
        }

        for (var i = 0; i < Targets.Count; i++)
        {
            if (
                !string.Equals(
                    ScreenshotTargetRegistry.BuildKey(Targets[i].ToQuery()),
                    ScreenshotTargetRegistry.BuildKey(other.Targets[i].ToQuery()),
                    StringComparison.Ordinal
                )
            )
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(Kind);
        hash.Add(Rect);
        hash.Add(PaddingPx);
        if (Targets is not null)
        {
            foreach (var target in Targets)
            {
                hash.Add(ScreenshotTargetRegistry.BuildKey(target.ToQuery()), StringComparer.Ordinal);
            }
        }

        return hash.ToHashCode();
    }

    internal static void ValidateRectDimensions(ScreenshotRect rect, string paramName)
    {
        if (rect.X < 0 || rect.Y < 0 || rect.Width <= 0 || rect.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(paramName, rect, "Crop rectangle must have non-negative X and Y and positive Width and Height.");
        }
    }
}
