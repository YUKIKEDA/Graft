namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Consumed <c>DialogArm</c> result passed to custom dialog hook callbacks.
/// </summary>
/// <param name="Canceled"><see langword="true"/> when the armed result canceled the dialog.</param>
/// <param name="Paths">Selected paths when not canceled; empty when <paramref name="Canceled"/> is <see langword="true"/>.</param>
public readonly record struct DialogHookResult(bool Canceled, IReadOnlyList<string> Paths)
{
    /// <summary>
    /// Gets the first selected path, or <see langword="null"/> when canceled or empty.
    /// </summary>
    public string? Path => Paths is { Count: > 0 } ? Paths[0] : null;
}
