using Graft.Instrumentation.Elements;

namespace Graft.Instrumentation.Actions;

#if GRAFT_TEST

/// <summary>
/// Framework-specific clipboard paste action (<c>paste</c>).
/// </summary>
public interface IElementPaster
{
    /// <summary>
    /// Pastes <paramref name="text"/> into the resolved element via the clipboard.
    /// </summary>
    /// <param name="selector">Element selector.</param>
    /// <param name="text">Text to place on the clipboard and paste.</param>
    /// <param name="restoreClipboard">When <see langword="true"/>, restores the previous clipboard contents after pasting.</param>
    /// <exception cref="ElementResolveException">Selector or element resolution failed.</exception>
    /// <exception cref="ElementActionException">The element is not actionable or paste failed.</exception>
    void Paste(ElementSelector selector, string text, bool restoreClipboard = true);
}

#endif
