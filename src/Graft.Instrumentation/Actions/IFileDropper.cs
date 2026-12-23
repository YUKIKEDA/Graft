using Graft.Instrumentation.Elements;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Framework-specific deterministic file drag-and-drop action (<c>dropFiles</c>).
/// </summary>
public interface IFileDropper
{
    /// <summary>
    /// Simulates dropping <paramref name="paths"/> onto the element matched by <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Target element selector.</param>
    /// <param name="paths">Non-empty list of file paths.</param>
    /// <exception cref="ElementResolveException">Selector or resolve failures.</exception>
    /// <exception cref="ElementActionException">Empty paths, invalid entry, or target does not accept drops (<c>element.notActionable</c>).</exception>
    void DropFiles(ElementSelector selector, IReadOnlyList<string> paths);
}

#endif
