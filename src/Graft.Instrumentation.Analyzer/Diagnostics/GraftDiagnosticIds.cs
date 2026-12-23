namespace Graft.Instrumentation.Analyzer.Diagnostics;

/// <summary>
/// Stable diagnostic identifiers for Graft instrumentation analyzers.
/// </summary>
internal static class GraftDiagnosticIds
{
    /// <summary>
    /// <c>Agent.Start</c>, <c>WpfGraft.Use</c>, or <c>WpfControlActions</c> used without the <c>GRAFT_TEST</c> preprocessor symbol.
    /// </summary>
    public const string Graft001 = "GRAFT001";
}
