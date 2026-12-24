namespace Graft.Protocol;

/// <summary>
/// Wire coordinate origins for drag start and destination points.
/// </summary>
public static class DragPointOrigins
{
    /// <summary>
    /// Offsets in DIPs relative to the element's clickable point or visible center. Default.
    /// </summary>
    public const string Center = "center";

    /// <summary>
    /// Non-negative DIP coordinates relative to the element's top-left corner.
    /// </summary>
    public const string TopLeft = "topLeft";

    /// <summary>
    /// Normalized coordinates in <c>[0.0, 1.0]</c> relative to the element's width and height.
    /// </summary>
    public const string Ratio = "ratio";

    /// <summary>
    /// Gets the canonical allowed drag point origin names.
    /// </summary>
    public static IReadOnlyList<string> All { get; } = [Center, TopLeft, Ratio];

    /// <summary>
    /// Determines whether <paramref name="value"/> is a recognized drag point origin name (ordinal).
    /// </summary>
    /// <param name="value">Candidate origin string.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is one of <see cref="All"/>; otherwise <see langword="false"/>.</returns>
    public static bool IsValid(string? value) =>
        string.Equals(value, Center, StringComparison.Ordinal)
        || string.Equals(value, TopLeft, StringComparison.Ordinal)
        || string.Equals(value, Ratio, StringComparison.Ordinal);
}
