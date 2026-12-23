using Graft.Core;

namespace Graft.McpServer.Session;

/// <summary>
/// Holds at most one <see cref="GraftSession"/> for atomic MCP tools (stdio process lifetime).
/// </summary>
public sealed class GraftSessionHub : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private GraftSession? _session;
    private int _disposed;

    /// <summary>
    /// Runs <paramref name="action"/> under the session lock.
    /// </summary>
    /// <typeparam name="T">Result type.</typeparam>
    /// <param name="action">Work that may read or replace the current session.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The action result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The hub has already been disposed.</exception>
    public async Task<T> RunAsync<T>(Func<GraftSession?, Task<T>> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            return await action(Volatile.Read(ref _session)).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Replaces the current session (caller must hold the lock via <see cref="RunAsync{T}"/> and dispose the previous session when needed).
    /// </summary>
    /// <param name="session">New session, or <see langword="null"/> to clear.</param>
    /// <exception cref="ObjectDisposedException">The hub has already been disposed.</exception>
    public void SetSession(GraftSession? session)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        Volatile.Write(ref _session, session);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // Do not dispose _gate because concurrent RunAsync callers may still be waiting on or releasing it.
        // SemaphoreSlim allocates no unmanaged wait handle unless AvailableWaitHandle is accessed.
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var session = Interlocked.Exchange(ref _session, null);
            if (session is not null)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Gets a value indicating whether disposal has started or completed.
    /// </summary>
    internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>
    /// Clears the current session while holding the hub lock, even if <see cref="DisposeAsync"/> has started waiting.
    /// </summary>
    internal void ClearSession() => Volatile.Write(ref _session, null);
}
