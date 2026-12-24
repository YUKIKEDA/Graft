namespace Graft.Protocol;

/// <summary>
/// Wire match modes accepted by <c>selectRow</c> and <c>rowWhere</c> DataGrid row targeting.
/// </summary>
public static class DataGridRowMatchModes
{
    /// <summary>
    /// Exact ordinal string equality. Default.
    /// </summary>
    public const string Exact = "exact";

    /// <summary>
    /// Ordinal substring match. Requires a non-empty match value.
    /// </summary>
    public const string Contains = "contains";

    /// <summary>
    /// Gets the canonical allowed DataGrid row match modes.
    /// </summary>
    public static IReadOnlyList<string> All { get; } = [Exact, Contains];

    /// <summary>
    /// Determines whether <paramref name="value"/> is a recognized DataGrid row match mode (ordinal, lowercase).
    /// </summary>
    /// <param name="value">Candidate match mode string.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is one of <see cref="All"/>; otherwise <see langword="false"/>.</returns>
    public static bool IsValid(string? value) =>
        string.Equals(value, Exact, StringComparison.Ordinal) || string.Equals(value, Contains, StringComparison.Ordinal);
}
