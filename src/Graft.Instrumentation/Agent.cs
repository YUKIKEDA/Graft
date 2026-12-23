#if GRAFT_TEST
using Graft.Instrumentation.Dialogs;
#endif

namespace Graft.Instrumentation;

/// <summary>
/// In-process agent entry point hosted inside the application under test.
/// </summary>
/// <remarks>
/// <c>Start</c> / <c>Stop</c> exist only when this assembly is compiled with
/// <c>GRAFT_TEST</c>. Call sites in consumer apps must also be gated with <c>#if GRAFT_TEST</c>.
/// </remarks>
public static class Agent
{
#if GRAFT_TEST
    private static readonly object Sync = new();
    private static readonly object LifecycleSync = new();
    private static readonly AsyncLocal<CancellationToken> CurrentShutdownToken = new();

    private static AgentBackend? _backend;
    private static AgentSession? _current;

    /// <summary>
    /// Gets the active session when the agent has started; otherwise <see langword="null"/>.
    /// </summary>
    public static AgentSession? Current
    {
        get
        {
            lock (Sync)
            {
                return _current;
            }
        }
    }

    /// <summary>
    /// Gets the cancellation token signaled when the active pipe server begins shutting down during a dispatched request.
    /// </summary>
    public static CancellationToken ShutdownToken => CurrentShutdownToken.Value;

    /// <summary>
    /// Gets the backend passed to <see cref="Use"/>, or <see langword="null"/> when none is registered.
    /// </summary>
    public static AgentBackend? Backend
    {
        get
        {
            lock (Sync)
            {
                return _backend;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a session is active.
    /// </summary>
    public static bool IsRunning
    {
        get
        {
            lock (Sync)
            {
                return _current is not null;
            }
        }
    }

    /// <summary>
    /// Registers the framework backend used by the next <see cref="Start"/>.
    /// </summary>
    /// <param name="backend">Backend instance, or <see langword="null"/> to clear it.</param>
    /// <remarks>
    /// Call this before <see cref="Start"/>. The pipe server keeps the instance it was given.
    /// </remarks>
    public static void Use(AgentBackend? backend)
    {
        lock (Sync)
        {
            _backend = backend;
        }
    }

    /// <summary>
    /// Clears <see cref="Backend"/> and the dialog arms.
    /// </summary>
    /// <remarks>
    /// Tests call this so one process-wide agent does not keep the previous backend or a pending dialog arm.
    /// </remarks>
    public static void Reset()
    {
        AgentBackend? previousBackend;
        lock (Sync)
        {
            previousBackend = _backend;
            _backend = null;
        }

        ResetDialogArms();
        ClearHighlightsBestEffort(previousBackend);
    }

    /// <summary>
    /// Starts the agent when <c>GRAFT_ENABLE=1</c> and required environment variables are present.
    /// </summary>
    /// <remarks>
    /// Without <c>GRAFT_ENABLE=1</c> this method returns without starting.
    /// When enabled, listens on <c>GRAFT_PIPE_NAME</c> with same-user ACL and accepts a single
    /// client (reconnect after disconnect is allowed).
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when enabled but <c>GRAFT_PIPE_NAME</c> or <c>GRAFT_CONNECT_TOKEN</c> is missing or empty.
    /// An empty token would let any same-user process pass the handshake, so it is rejected.
    /// </exception>
    public static void Start()
    {
        if (!GraftEnvironment.IsEnableFlagSet())
        {
            return;
        }

        var pipeName = Environment.GetEnvironmentVariable(GraftEnvironment.PipeName);
        if (string.IsNullOrWhiteSpace(pipeName))
        {
            throw new InvalidOperationException($"{GraftEnvironment.PipeName} is required when {GraftEnvironment.Enable}=1.");
        }

        var token = Environment.GetEnvironmentVariable(GraftEnvironment.ConnectToken);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException($"{GraftEnvironment.ConnectToken} is required when {GraftEnvironment.Enable}=1.");
        }

        lock (LifecycleSync)
        {
            AgentSession? previous;
            AgentBackend? backend;
            lock (Sync)
            {
                previous = _current;
                _current = null;
                backend = _backend;
            }

            // Dispose outside Sync so shutdown callbacks reading Current/Backend/IsRunning cannot block for up to 5s.
            previous?.Dispose();

            var session = new AgentSession(pipeName, token, backend);
            lock (Sync)
            {
                _current = session;
            }
        }
    }

    /// <summary>
    /// Stops the agent, closes the pipe server, clears <see cref="Current"/>, and resets pending dialog arms.
    /// </summary>
    public static void Stop()
    {
        AgentBackend? previousBackend;
        AgentBackend? currentBackend;
        lock (LifecycleSync)
        {
            AgentSession? previous;
            lock (Sync)
            {
                previous = _current;
                _current = null;
                currentBackend = _backend;
            }

            previousBackend = previous?.Backend;
            previous?.Dispose();
        }

        ResetDialogArms();
        ClearHighlightsBestEffort(previousBackend);
        if (!ReferenceEquals(previousBackend, currentBackend))
        {
            ClearHighlightsBestEffort(currentBackend);
        }
    }

    /// <summary>
    /// Clears all pending file, folder, and MessageBox dialog arms.
    /// </summary>
    internal static void ResetDialogArms()
    {
        DialogArm.OpenFile.Reset();
        DialogArm.SaveFile.Reset();
        DialogArm.OpenFolder.Reset();
        MessageBoxArm.Reset();
        GraftClock.Registered?.Reset();
    }

    internal static void ClearHighlightsBestEffort(AgentBackend? backend)
    {
        try
        {
            backend?.ElementHighlighter?.ClearHighlight();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Trace.TraceWarning($"Graft agent: failed to clear highlights during cleanup: {ex.Message}");
        }
    }

    internal static IDisposable PushShutdownToken(CancellationToken token)
    {
        var previous = CurrentShutdownToken.Value;
        CurrentShutdownToken.Value = token;
        return new ShutdownTokenScope(previous);
    }

    private sealed class ShutdownTokenScope(CancellationToken previous) : IDisposable
    {
        public void Dispose() => CurrentShutdownToken.Value = previous;
    }
#endif
}
