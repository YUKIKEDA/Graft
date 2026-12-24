namespace Graft.Protocol;

/// <summary>
/// Wire mouse button names for pointer click and drag actions.
/// </summary>
public static class MouseButtons
{
    /// <summary>
    /// Primary (left) mouse button. Default.
    /// </summary>
    public const string Left = "left";

    /// <summary>
    /// Secondary (right) mouse button.
    /// </summary>
    public const string Right = "right";

    /// <summary>
    /// Middle (wheel) mouse button.
    /// </summary>
    public const string Middle = "middle";

    /// <summary>
    /// Gets the canonical allowed mouse button names.
    /// </summary>
    public static IReadOnlyList<string> All { get; } = [Left, Right, Middle];

    /// <summary>
    /// Determines whether <paramref name="value"/> is a recognized mouse button name (ordinal, lowercase).
    /// </summary>
    /// <param name="value">Candidate button string.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is one of <see cref="All"/>; otherwise <see langword="false"/>.</returns>
    public static bool IsValid(string? value) =>
        string.Equals(value, Left, StringComparison.Ordinal)
        || string.Equals(value, Right, StringComparison.Ordinal)
        || string.Equals(value, Middle, StringComparison.Ordinal);
}
