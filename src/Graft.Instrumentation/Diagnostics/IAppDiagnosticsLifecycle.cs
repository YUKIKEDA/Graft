namespace Graft.Instrumentation.Diagnostics;

#if GRAFT_TEST

/// <summary>
/// Optional lifecycle hook implemented by <see cref="IAppDiagnostics"/> collectors that attach global observers while the agent runs.
/// </summary>
internal interface IAppDiagnosticsLifecycle
{
    /// <summary>
    /// Attaches diagnostic observers.
    /// </summary>
    void Attach();

    /// <summary>
    /// Detaches diagnostic observers without permanently disposing the instance.
    /// </summary>
    void Detach();
}

#endif
