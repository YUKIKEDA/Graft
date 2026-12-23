namespace Graft.Protocol.Messages;

/// <summary>
/// Wire state values accepted by <c>setWindowState</c>.
/// </summary>
public static class WindowStates
{
    /// <summary>
    /// Restored (normal) window state.
    /// </summary>
    public const string Normal = "normal";

    /// <summary>
    /// Minimized window state.
    /// </summary>
    public const string Minimized = "minimized";

    /// <summary>
    /// Maximized window state.
    /// </summary>
    public const string Maximized = "maximized";

    /// <summary>
    /// Gets the canonical allowed window state names.
    /// </summary>
    public static IReadOnlyList<string> All { get; } = [Normal, Minimized, Maximized];

    /// <summary>
    /// Determines whether <paramref name="state"/> is a recognized window state (ordinal, lowercase).
    /// </summary>
    /// <param name="state">Candidate state string.</param>
    /// <returns><see langword="true"/> when <paramref name="state"/> is one of <see cref="All"/>; otherwise <see langword="false"/>.</returns>
    public static bool IsValid(string? state) =>
        string.Equals(state, Normal, StringComparison.Ordinal)
        || string.Equals(state, Minimized, StringComparison.Ordinal)
        || string.Equals(state, Maximized, StringComparison.Ordinal);
}
