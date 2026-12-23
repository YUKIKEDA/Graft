using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Diagnostics;

#if GRAFT_TEST

/// <summary>
/// Exposes captured application-side runtime diagnostics to the in-process agent.
/// </summary>
public interface IAppDiagnostics
{
    /// <summary>
    /// Returns buffered diagnostic entries in chronological order (oldest first).
    /// </summary>
    /// <returns>Captured diagnostic entries.</returns>
    GetDiagnosticsResult GetDiagnostics();

    /// <summary>
    /// Clears all buffered diagnostic entries.
    /// </summary>
    void ClearDiagnostics();
}

#endif
