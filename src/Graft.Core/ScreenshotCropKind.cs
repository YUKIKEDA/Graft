namespace Graft.Core;

/// <summary>
/// Crop selection mode for <see cref="ScreenshotCropSpec"/>.
/// </summary>
public enum ScreenshotCropKind
{
    /// <summary>
    /// Crops to an explicit pixel rectangle in captured PNG coordinates.
    /// </summary>
    Rect,

    /// <summary>
    /// Crops to the union bounding box of one or more wire-compatible element selectors.
    /// </summary>
    Targets,

    /// <summary>
    /// Crops automatically to the minimal bounding box enclosing all annotations.
    /// </summary>
    Annotations,
}
