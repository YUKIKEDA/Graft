using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.WebView2;

/// <summary>
/// Session-local table mapping negative synthetic <see cref="TreeNode.RuntimeId"/> values to
/// their owning WebView2 host control and CDP <c>backendNodeId</c>.
/// </summary>
internal sealed class WebView2DomRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<int, Entry> _entries = [];
    private TreeNode? _lastMergedRoot;
    private int _nextSyntheticId = -1;

    /// <summary>
    /// Clears all entries and resets synthetic ID allocation for a fresh tree capture.
    /// </summary>
    public void Reset()
    {
        lock (_gate)
        {
            _entries.Clear();
            _lastMergedRoot = null;
            _nextSyntheticId = -1;
        }
    }

    /// <summary>
    /// Records the latest merged WPF + WebView2 tree root so direct synthetic ID validation
    /// can evaluate tie-based selectors (<c>NearAutomationId</c>, <c>Nth</c>) without re-walking.
    /// </summary>
    /// <param name="mergedRoot">Root node of the merged tree capture.</param>
    public void SetLastMergedTree(TreeNode mergedRoot)
    {
        ArgumentNullException.ThrowIfNull(mergedRoot);
        lock (_gate)
        {
            _lastMergedRoot = mergedRoot;
        }
    }

    /// <summary>
    /// Gets the latest merged WPF + WebView2 tree root when available.
    /// </summary>
    /// <param name="mergedRoot">Latest merged tree root when set.</param>
    /// <returns><see langword="true"/> when a merged tree snapshot is recorded.</returns>
    public bool TryGetLastMergedTree(out TreeNode mergedRoot)
    {
        lock (_gate)
        {
            if (_lastMergedRoot is not null)
            {
                mergedRoot = _lastMergedRoot;
                return true;
            }
        }

        mergedRoot = null!;
        return false;
    }

    /// <summary>
    /// Allocates the next negative synthetic <c>runtimeId</c> (never colliding with positive WPF IDs).
    /// </summary>
    /// <returns>A negative <see cref="int"/> runtime ID.</returns>
    public int AllocateRuntimeId()
    {
        lock (_gate)
        {
            return _nextSyntheticId--;
        }
    }

    /// <summary>
    /// Registers a mapped DOM node under <paramref name="syntheticRuntimeId"/>.
    /// </summary>
    /// <param name="syntheticRuntimeId">Negative synthetic runtime ID.</param>
    /// <param name="hostControl">Owning WebView2 control.</param>
    /// <param name="backendNodeId">CDP <c>backendNodeId</c>.</param>
    /// <param name="node">Captured <see cref="TreeNode"/> snapshot.</param>
    /// <param name="isEditable">Whether the DOM node accepts text/value input for <c>setValue</c>.</param>
    public void Register(int syntheticRuntimeId, object hostControl, int backendNodeId, TreeNode node, bool isEditable)
    {
        ArgumentNullException.ThrowIfNull(hostControl);
        ArgumentNullException.ThrowIfNull(node);

        lock (_gate)
        {
            _entries[syntheticRuntimeId] = new Entry(new WeakReference<object>(hostControl), backendNodeId, node, isEditable);
        }
    }

    /// <summary>
    /// Attempts to look up a registered DOM node by its negative synthetic <c>runtimeId</c>.
    /// </summary>
    /// <param name="syntheticRuntimeId">Negative synthetic runtime ID.</param>
    /// <param name="entry">Resolved entry when found and the host control is still alive.</param>
    /// <returns><see langword="true"/> when found with a live host control.</returns>
    public bool TryGet(int syntheticRuntimeId, out Entry entry)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(syntheticRuntimeId, out var found) && found.HostControl.TryGetTarget(out _))
            {
                entry = found;
                return true;
            }
        }

        entry = default;
        return false;
    }

    /// <summary>
    /// Registered WebView2 DOM target metadata.
    /// </summary>
    /// <param name="HostControl">Weak reference to the owning WebView2 control.</param>
    /// <param name="BackendNodeId">CDP <c>backendNodeId</c>.</param>
    /// <param name="Node">Captured <see cref="TreeNode"/> snapshot.</param>
    /// <param name="IsEditable">Whether the DOM node is editable for <c>setValue</c>.</param>
    internal readonly record struct Entry(WeakReference<object> HostControl, int BackendNodeId, TreeNode Node, bool IsEditable);
}
