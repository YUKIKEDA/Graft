using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Options for <see cref="ElementQuery.WaitForTransientAsync"/>.
/// </summary>
public sealed class TransientWaitOptions
{
    /// <summary>
    /// Gets the wait options used for the appearance phase.
    /// When <see langword="null"/>, the session's <see cref="GraftSession.WaitOptions"/> are used.
    /// </summary>
    public WaitOptions? Appear { get; init; }

    /// <summary>
    /// Gets the wait options used for the disappearance phase.
    /// When <see langword="null"/>, the session's <see cref="GraftSession.WaitOptions"/> are used.
    /// </summary>
    public WaitOptions? Disappear { get; init; }

    /// <summary>
    /// Gets a value indicating whether to wait for the matched element to disappear after it appears (default <see langword="true"/>).
    /// </summary>
    public bool ExpectDisappear { get; init; } = true;

    /// <summary>
    /// Gets an optional predicate used to filter matching nodes during appearance and disappearance polling.
    /// </summary>
    public Func<TreeNode, bool>? Predicate { get; init; }
}
