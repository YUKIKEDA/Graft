namespace Graft.Instrumentation.Wpf.Dialogs;

/// <summary>
/// Per-thread re-entrancy guard preventing nested dialog hooks from consuming more than one armed result.
/// </summary>
internal static class DialogHookReentrancy
{
    [ThreadStatic]
    private static int _depth;

    /// <summary>
    /// Gets a value indicating whether the current thread is already applying a consumed dialog arm.
    /// </summary>
    public static bool IsActive => _depth > 0;

    /// <summary>
    /// Enters a re-entrancy scope on the current thread until disposed.
    /// </summary>
    /// <returns>A disposable scope that restores the prior depth.</returns>
    public static Scope Enter()
    {
        _depth++;
        return default;
    }

    internal readonly struct Scope : IDisposable
    {
        public void Dispose()
        {
            _depth--;
        }
    }
}
