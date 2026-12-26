using Microsoft.CodeAnalysis;

namespace Graft.Instrumentation.Analyzer.Diagnostics;

/// <summary>
/// Shared <see cref="DiagnosticDescriptor"/> instances for Graft analyzers.
/// </summary>
internal static class GraftDescriptors
{
    /// <summary>
    /// Error when <c>GRAFT_TEST</c>-only <c>Agent</c>, <c>WpfGraft</c>, <c>WpfControlActions</c>, or <c>WpfDialogHooks</c> APIs are referenced without <c>GRAFT_TEST</c>.
    /// </summary>
    public static readonly DiagnosticDescriptor Graft001AgentStartRequiresGraftTest = new(
        id: GraftDiagnosticIds.Graft001,
        title: "Graft instrumentation API requires GRAFT_TEST",
        messageFormat: "{0} requires the GRAFT_TEST preprocessor symbol. Enable GraftTest=true (or define GRAFT_TEST) for builds that reference it.",
        category: "Graft.Safety",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Calling or referencing GRAFT_TEST-only Agent, WpfGraft, WpfControlActions, or WpfDialogHooks APIs outside a GRAFT_TEST compilation is not allowed. The instrumentation packages ship this analyzer so accidental production enablement fails at build time.",
        helpLinkUri: "https://github.com/YUKIKEDA/Graft/blob/main/docs/guide/how-to/configure-msbuild-and-keep-production-clean.md"
    );
}
