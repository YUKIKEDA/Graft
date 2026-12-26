using System.Collections.Immutable;
using Graft.Instrumentation.Analyzer;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Testing.Verifiers;

namespace Graft.Instrumentation.Analyzer.Tests;

public sealed class AgentStartRequiresGraftTestAnalyzerTests
{
    private const string WpfStubSource = """
        using System;
        using System.Collections.Generic;
        using System.Reflection;

        namespace Graft.Instrumentation.Wpf
        {
            public static class WpfGraft
            {
                public static void Use() { }
                public static void ResetForTests() { }
            }

            public static class WpfControlActions
            {
                public static void RegisterInvoke<T>(Func<T, bool> handler) { }
                public static void RegisterSetValue<T>(Func<T, string, bool> handler) { }
                public static void RegisterToggle<T>(Func<T, bool> handler) { }
                public static void Clear() { }
            }

            public readonly record struct DialogHookResult(bool Canceled, IReadOnlyList<string> Paths)
            {
                public string? Path => Paths.Count > 0 ? Paths[0] : null;
            }

            public static class WpfDialogHooks
            {
                public static void RegisterOpenFolder(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult) { }
                public static void RegisterOpenFile(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult) { }
                public static void RegisterSaveFile(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult) { }
                public static bool TryConsumeOpenFolder(out string[] paths, out bool canceled)
                {
                    paths = Array.Empty<string>();
                    canceled = false;
                    return false;
                }
                public static bool TryConsumeOpenFile(out string[] paths, out bool canceled)
                {
                    paths = Array.Empty<string>();
                    canceled = false;
                    return false;
                }
                public static bool TryConsumeSaveFile(out string? path, out bool canceled)
                {
                    path = null;
                    canceled = false;
                    return false;
                }
                public static void Clear() { }
            }
        }
        """;

    private const string StrippedAgentStubSource = """
        namespace Graft.Instrumentation
        {
            public static class Agent
            {
            }
        }
        """;

    private const string StrippedWpfStubSource = """
        namespace Graft.Instrumentation.Wpf
        {
            internal static class WpfInstrumentationAssembly { }
        }
        """;

    private static readonly Lazy<Task<ImmutableArray<MetadataReference>>> Net80References = new(static () =>
        ReferenceAssemblies.Net.Net80.ResolveAsync(LanguageNames.CSharp, CancellationToken.None)
    );

    private static readonly Lazy<Task<MetadataReference>> WpfStubReference = new(CreateWpfStubReferenceAsync);
    private static readonly Lazy<Task<MetadataReference>> StrippedAgentStubReference = new(CreateStrippedAgentStubReferenceAsync);
    private static readonly Lazy<Task<MetadataReference>> StrippedWpfStubReference = new(CreateStrippedWpfStubReferenceAsync);

    /// <summary>
    /// Agent.Start without GRAFT_TEST reports GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Metadata reference to Graft.Instrumentation (built with GRAFT_TEST so Start exists)
    ///
    /// Steps:
    /// - Analyze a source that invokes Agent.Start()
    ///
    /// Expected:
    /// - One GRAFT001 diagnostic on the invocation
    /// </remarks>
    [Fact]
    public async Task AgentStart_WithoutGraftTest_ReportsGraft001()
    {
        const string testCode = """
            using Graft.Instrumentation;

            class C
            {
                void M()
                {
                    {|GRAFT001:Agent.Start()|};
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: false);
    }

    /// <summary>
    /// Agent.Start with GRAFT_TEST defined does not report GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation defines GRAFT_TEST
    /// - Metadata reference to Graft.Instrumentation
    ///
    /// Steps:
    /// - Analyze a source that invokes Agent.Start()
    ///
    /// Expected:
    /// - No diagnostics
    /// </remarks>
    [Fact]
    public async Task AgentStart_WithGraftTest_NoDiagnostic()
    {
        const string testCode = """
            using Graft.Instrumentation;

            class C
            {
                void M()
                {
                    Agent.Start();
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: true);
    }

    /// <summary>
    /// Unrelated Start methods are ignored.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Local type also named Agent with Start()
    ///
    /// Steps:
    /// - Analyze invocation of the local Agent.Start
    ///
    /// Expected:
    /// - No GRAFT001 (only Graft.Instrumentation.Agent.Start is in scope for the rule)
    /// </remarks>
    [Fact]
    public async Task OtherAgentStart_WithoutGraftTest_NoDiagnostic()
    {
        const string testCode = """
            class Agent
            {
                public static void Start() { }
            }

            class C
            {
                void M()
                {
                    Agent.Start();
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: false, referenceInstrumentation: false);
    }

    /// <summary>
    /// WpfGraft.Use without GRAFT_TEST reports GRAFT001 even when Graft.Instrumentation is not referenced.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Metadata reference to a WPF stub assembly defining Graft.Instrumentation.Wpf.WpfGraft without Graft.Instrumentation
    ///
    /// Steps:
    /// - Analyze a source that invokes WpfGraft.Use()
    ///
    /// Expected:
    /// - One GRAFT001 diagnostic on the invocation
    /// </remarks>
    [Fact]
    public async Task WpfGraftUse_WithoutGraftTest_ReportsGraft001()
    {
        const string testCode = """
            using Graft.Instrumentation.Wpf;

            class C
            {
                void M()
                {
                    {|GRAFT001:WpfGraft.Use()|};
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: false, referenceInstrumentation: false, referenceWpfStub: true);
    }

    /// <summary>
    /// WpfGraft.Use with GRAFT_TEST defined does not report GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation defines GRAFT_TEST
    /// - Metadata reference to the WPF stub assembly
    ///
    /// Steps:
    /// - Analyze a source that invokes WpfGraft.Use()
    ///
    /// Expected:
    /// - No diagnostics
    /// </remarks>
    [Fact]
    public async Task WpfGraftUse_WithGraftTest_NoDiagnostic()
    {
        const string testCode = """
            using Graft.Instrumentation.Wpf;

            class C
            {
                void M()
                {
                    WpfGraft.Use();
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: true, referenceInstrumentation: false, referenceWpfStub: true);
    }

    /// <summary>
    /// Any method on WpfControlActions without GRAFT_TEST reports GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Metadata reference to the WPF stub assembly defining WpfControlActions
    ///
    /// Steps:
    /// - Analyze invocations of WpfControlActions.RegisterInvoke&lt;object&gt; and WpfControlActions.Clear
    ///
    /// Expected:
    /// - One GRAFT001 diagnostic on each invocation
    /// </remarks>
    [Fact]
    public async Task WpfControlActionsMethods_WithoutGraftTest_ReportsGraft001()
    {
        const string testCode = """
            using Graft.Instrumentation.Wpf;

            class C
            {
                void M()
                {
                    {|GRAFT001:WpfControlActions.RegisterInvoke<object>(_ => true)|};
                    {|GRAFT001:WpfControlActions.Clear()|};
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: false, referenceInstrumentation: false, referenceWpfStub: true);
    }

    /// <summary>
    /// All 7 public methods on WpfDialogHooks without GRAFT_TEST report GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Metadata reference to the WPF stub assembly defining WpfDialogHooks
    ///
    /// Steps:
    /// - Invoke RegisterOpenFolder, RegisterOpenFile, RegisterSaveFile, TryConsumeOpenFolder, TryConsumeOpenFile, TryConsumeSaveFile, and Clear
    ///
    /// Expected:
    /// - One GRAFT001 diagnostic on each of the 7 invocations
    /// </remarks>
    [Fact]
    public async Task WpfDialogHooksMethods_WithoutGraftTest_ReportsGraft001()
    {
        const string testCode = """
            using System.Reflection;
            using Graft.Instrumentation.Wpf;

            class C
            {
                void M(MethodBase method)
                {
                    {|GRAFT001:WpfDialogHooks.RegisterOpenFolder(method, (_, _) => null)|};
                    {|GRAFT001:WpfDialogHooks.RegisterOpenFile(method, (_, _) => null)|};
                    {|GRAFT001:WpfDialogHooks.RegisterSaveFile(method, (_, _) => null)|};
                    {|GRAFT001:WpfDialogHooks.TryConsumeOpenFolder(out _, out _)|};
                    {|GRAFT001:WpfDialogHooks.TryConsumeOpenFile(out _, out _)|};
                    {|GRAFT001:WpfDialogHooks.TryConsumeSaveFile(out _, out _)|};
                    {|GRAFT001:WpfDialogHooks.Clear()|};
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: false, referenceInstrumentation: false, referenceWpfStub: true);
    }

    /// <summary>
    /// All 7 public methods on WpfDialogHooks with GRAFT_TEST defined report no GRAFT001 diagnostic.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation defines GRAFT_TEST
    /// - Metadata reference to the WPF stub assembly defining WpfDialogHooks
    ///
    /// Steps:
    /// - Invoke all 7 public methods on WpfDialogHooks
    ///
    /// Expected:
    /// - No diagnostics
    /// </remarks>
    [Fact]
    public async Task WpfDialogHooksMethods_WithGraftTest_NoDiagnostic()
    {
        const string testCode = """
            using System.Reflection;
            using Graft.Instrumentation.Wpf;

            class C
            {
                void M(MethodBase method)
                {
                    WpfDialogHooks.RegisterOpenFolder(method, (_, _) => null);
                    WpfDialogHooks.RegisterOpenFile(method, (_, _) => null);
                    WpfDialogHooks.RegisterSaveFile(method, (_, _) => null);
                    WpfDialogHooks.TryConsumeOpenFolder(out _, out _);
                    WpfDialogHooks.TryConsumeOpenFile(out _, out _);
                    WpfDialogHooks.TryConsumeSaveFile(out _, out _);
                    WpfDialogHooks.Clear();
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: true, referenceInstrumentation: false, referenceWpfStub: true);
    }

    /// <summary>
    /// Stripped Release WPF assembly still reports GRAFT001 for all 7 WpfDialogHooks methods and ignores nameof and unrelated types.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Stripped WPF stub containing only WpfInstrumentationAssembly
    ///
    /// Steps:
    /// - Invoke all 7 WpfDialogHooks methods via namespace import, alias, qualified name, and using static
    /// - Evaluate nameof(WpfDialogHooks.Clear) and call a local unrelated WpfDialogHooks.Clear()
    ///
    /// Expected:
    /// - Exactly 7 GRAFT001 diagnostics for the Graft WpfDialogHooks methods
    /// - No diagnostic for nameof or the local unrelated type
    /// </remarks>
    [Fact]
    public async Task StrippedAssemblies_WpfDialogHooksWithoutGraftTest_ReportsGraft001()
    {
        const string testCode = """
            using System.Reflection;
            using Graft.Instrumentation.Wpf;
            using DH = Graft.Instrumentation.Wpf.WpfDialogHooks;
            using static Graft.Instrumentation.Wpf.WpfDialogHooks;

            namespace Local
            {
                static class WpfDialogHooks
                {
                    public static void Clear() { }
                }
            }

            class C
            {
                void M(MethodBase method)
                {
                    WpfDialogHooks.RegisterOpenFolder(method, null);
                    DH.RegisterOpenFile(method, null);
                    Graft.Instrumentation.Wpf.WpfDialogHooks.RegisterSaveFile(method, null);
                    TryConsumeOpenFolder(out _, out _);
                    WpfDialogHooks.TryConsumeOpenFile(out _, out _);
                    DH.TryConsumeSaveFile(out _, out _);
                    WpfDialogHooks.Clear();
                    var name = nameof(WpfDialogHooks.Clear);
                    Local.WpfDialogHooks.Clear();
                }
            }
            """;

        var diagnostics = await GetAnalyzerDiagnosticsAsync(
            testCode,
            defineGraftTest: false,
            referenceInstrumentation: false,
            referenceWpfStub: false,
            referenceStrippedAgent: false,
            referenceStrippedWpf: true
        );

        var messages = diagnostics.Where(d => d.Id == "GRAFT001").Select(d => d.GetMessage()).ToList();
        Assert.Equal(7, messages.Count);
        Assert.Contains(messages, m => m.Contains("WpfDialogHooks.RegisterOpenFolder", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("WpfDialogHooks.RegisterOpenFile", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("WpfDialogHooks.RegisterSaveFile", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("WpfDialogHooks.TryConsumeOpenFolder", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("WpfDialogHooks.TryConsumeOpenFile", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("WpfDialogHooks.TryConsumeSaveFile", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("WpfDialogHooks.Clear", StringComparison.Ordinal));
    }

    /// <summary>
    /// Delegate and method group references without GRAFT_TEST report GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Metadata references to Graft.Instrumentation and the WPF stub assembly
    ///
    /// Steps:
    /// - Assign Agent.Start, WpfGraft.Use, and WpfControlActions.RegisterInvoke&lt;object&gt; to delegates
    ///
    /// Expected:
    /// - One GRAFT001 diagnostic on each method group reference
    /// </remarks>
    [Fact]
    public async Task ProtectedApis_DelegateReferencesWithoutGraftTest_ReportGraft001()
    {
        const string testCode = """
            using System;
            using Graft.Instrumentation;
            using Graft.Instrumentation.Wpf;

            class C
            {
                void M()
                {
                    Action start = {|GRAFT001:Agent.Start|};
                    Action use = {|GRAFT001:WpfGraft.Use|};
                    Action<Func<object, bool>> register = {|GRAFT001:WpfControlActions.RegisterInvoke<object>|};
                    start();
                    use();
                    register(_ => true);
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: false, referenceInstrumentation: true, referenceWpfStub: true);
    }

    /// <summary>
    /// Calls made via using static directives without GRAFT_TEST report GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Metadata references to Graft.Instrumentation and the WPF stub assembly
    ///
    /// Steps:
    /// - Invoke Start, Use, and RegisterInvoke&lt;object&gt; via using static directives
    ///
    /// Expected:
    /// - One GRAFT001 diagnostic on each invocation
    /// </remarks>
    [Fact]
    public async Task ProtectedApis_UsingStaticWithoutGraftTest_ReportsGraft001()
    {
        const string testCode = """
            using static Graft.Instrumentation.Agent;
            using static Graft.Instrumentation.Wpf.WpfGraft;
            using static Graft.Instrumentation.Wpf.WpfControlActions;

            class C
            {
                void M()
                {
                    {|GRAFT001:Start()|};
                    {|GRAFT001:Use()|};
                    {|GRAFT001:RegisterInvoke<object>(_ => true)|};
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: false, referenceInstrumentation: true, referenceWpfStub: true);
    }

    /// <summary>
    /// Calls made via type alias imports without GRAFT_TEST report GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Metadata references to Graft.Instrumentation and the WPF stub assembly
    ///
    /// Steps:
    /// - Invoke Agent.Start and WpfGraft.Use through type aliases
    ///
    /// Expected:
    /// - One GRAFT001 diagnostic on each invocation
    /// </remarks>
    [Fact]
    public async Task ProtectedApis_AliasImportsWithoutGraftTest_ReportsGraft001()
    {
        const string testCode = """
            using A = Graft.Instrumentation.Agent;
            using W = Graft.Instrumentation.Wpf.WpfGraft;
            using CA = Graft.Instrumentation.Wpf.WpfControlActions;

            class C
            {
                void M()
                {
                    {|GRAFT001:A.Start()|};
                    {|GRAFT001:W.Use()|};
                    {|GRAFT001:CA.RegisterToggle<object>(_ => false)|};
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: false, referenceInstrumentation: true, referenceWpfStub: true);
    }

    /// <summary>
    /// Unrelated types named WpfGraft or WpfControlActions are ignored.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Local types named WpfGraft and WpfControlActions
    ///
    /// Steps:
    /// - Invoke Use and RegisterInvoke on the local types
    ///
    /// Expected:
    /// - No GRAFT001 diagnostics
    /// </remarks>
    [Fact]
    public async Task OtherWpfTypes_WithoutGraftTest_NoDiagnostic()
    {
        const string testCode = """
            using System;

            class WpfGraft
            {
                public static void Use() { }
            }

            class WpfControlActions
            {
                public static void RegisterInvoke<T>(Func<T, bool> handler) { }
            }

            class C
            {
                void M()
                {
                    WpfGraft.Use();
                    WpfControlActions.RegisterInvoke<object>(_ => true);
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: false, referenceInstrumentation: false, referenceWpfStub: false);
    }

    /// <summary>
    /// nameof expressions referencing protected APIs without GRAFT_TEST do not report GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Metadata references to Graft.Instrumentation and the WPF stub assembly
    ///
    /// Steps:
    /// - Evaluate nameof(Agent.Start), nameof(WpfGraft.Use), and nameof(WpfControlActions.RegisterInvoke)
    ///
    /// Expected:
    /// - No GRAFT001 diagnostics because nameof does not invoke or reference the method at runtime
    /// </remarks>
    [Fact]
    public async Task ProtectedApis_NameOfWithoutGraftTest_NoDiagnostic()
    {
        const string testCode = """
            using Graft.Instrumentation;
            using Graft.Instrumentation.Wpf;

            class C
            {
                string M() =>
                    nameof(Agent.Start)
                    + nameof(WpfGraft.Use)
                    + nameof(WpfControlActions.RegisterInvoke);
            }
            """;

        await RunAsync(testCode, defineGraftTest: false, referenceInstrumentation: true, referenceWpfStub: true);
    }

    /// <summary>
    /// Preprocessor symbols are evaluated per syntax tree in a multi-tree compilation.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - First syntax tree defines GRAFT_TEST and calls Agent.Start()
    /// - Second syntax tree does not define GRAFT_TEST and calls Agent.Start() and WpfGraft.Use()
    ///
    /// Steps:
    /// - Run the analyzer over the combined compilation
    ///
    /// Expected:
    /// - No diagnostics in the first tree
    /// - Two GRAFT001 diagnostics in the second tree, one per call, with messages naming each API
    /// </remarks>
    [Fact]
    public async Task MultiSyntaxTree_MixedGraftTestSymbols_ReportsOnlyForTreeWithoutSymbol()
    {
        const string guardedSource = """
            using Graft.Instrumentation;
            using Graft.Instrumentation.Wpf;

            class Guarded
            {
                void M()
                {
                    Agent.Start();
                    WpfGraft.Use();
                }
            }
            """;

        const string unguardedSource = """
            using Graft.Instrumentation;
            using Graft.Instrumentation.Wpf;

            class Unguarded
            {
                void M()
                {
                    Agent.Start();
                    WpfGraft.Use();
                }
            }
            """;

        var guardedTree = CSharpSyntaxTree.ParseText(guardedSource, new CSharpParseOptions(preprocessorSymbols: ["GRAFT_TEST"]), path: "Guarded.cs");
        var unguardedTree = CSharpSyntaxTree.ParseText(unguardedSource, new CSharpParseOptions(), path: "Unguarded.cs");

        var references = (await Net80References.Value).ToList();
        references.Add(MetadataReference.CreateFromFile(typeof(Agent).Assembly.Location));
        references.Add(await WpfStubReference.Value);

        var compilation = CSharpCompilation.Create(
            "MixedTreesTest",
            [guardedTree, unguardedTree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        var diagnostics = await compilation.WithAnalyzers([new AgentStartRequiresGraftTestAnalyzer()]).GetAnalyzerDiagnosticsAsync();

        var ordered = diagnostics.OrderBy(d => d.Location.GetLineSpan().StartLinePosition.Line).ToImmutableArray();
        Assert.Equal(2, ordered.Length);
        Assert.All(
            ordered,
            d =>
            {
                Assert.Equal("GRAFT001", d.Id);
                Assert.Equal("Unguarded.cs", d.Location.SourceTree?.FilePath);
            }
        );
        Assert.Contains("Agent.Start", ordered[0].GetMessage());
        Assert.Contains("WpfGraft.Use", ordered[1].GetMessage());
    }

    /// <summary>
    /// GRAFT001 descriptor publishes a non-empty help link URI.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - AgentStartRequiresGraftTestAnalyzer is instantiated
    ///
    /// Steps:
    /// - Inspect SupportedDiagnostics for GRAFT001
    ///
    /// Expected:
    /// - HelpLinkUri points to the Graft MSBuild documentation
    /// </remarks>
    [Fact]
    public void Graft001Descriptor_HasHelpLinkUri()
    {
        var analyzer = new AgentStartRequiresGraftTestAnalyzer();
        var descriptor = Assert.Single(analyzer.SupportedDiagnostics, d => d.Id == "GRAFT001");

        Assert.False(string.IsNullOrWhiteSpace(descriptor.HelpLinkUri));
        Assert.Contains("docs/guide/how-to/configure-msbuild-and-keep-production-clean.md", descriptor.HelpLinkUri, StringComparison.Ordinal);
    }

    /// <summary>
    /// Unresolved or mismatched-argument invocations of Agent.Start without GRAFT_TEST still report GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Metadata reference to Graft.Instrumentation where Agent.Start exists
    ///
    /// Steps:
    /// - Analyze a source that calls Agent.Start with an invalid argument list
    ///
    /// Expected:
    /// - One GRAFT001 diagnostic is emitted on the invocation alongside CS1501
    /// </remarks>
    [Fact]
    public async Task AgentStart_UnresolvedOverloadWithoutGraftTest_ReportsGraft001()
    {
        const string testCode = """
            using Graft.Instrumentation;

            class C
            {
                void M()
                {
                    Agent.Start(123);
                }
            }
            """;

        var tree = CSharpSyntaxTree.ParseText(testCode, new CSharpParseOptions(), path: "OverloadError.cs");
        var references = (await Net80References.Value).ToList();
        references.Add(MetadataReference.CreateFromFile(typeof(Agent).Assembly.Location));

        var compilation = CSharpCompilation.Create(
            "OverloadErrorTest",
            [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        var diagnostics = await compilation.WithAnalyzers([new AgentStartRequiresGraftTestAnalyzer()]).GetAnalyzerDiagnosticsAsync();

        var graft001 = Assert.Single(diagnostics, d => d.Id == "GRAFT001");
        Assert.Contains("Agent.Start", graft001.GetMessage(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Unresolved invocations with multiple candidate symbols still report GRAFT001 when any candidate is protected.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - A using static imports both an unrelated Start(string) helper and Graft.Instrumentation.Agent.Start
    ///
    /// Steps:
    /// - Analyze a source that calls Start(123) so CandidateSymbols contains both methods
    ///
    /// Expected:
    /// - Exactly one GRAFT001 diagnostic naming Agent.Start is reported
    /// </remarks>
    [Fact]
    public async Task AgentStart_MultipleCandidatesWithoutGraftTest_ReportsGraft001()
    {
        const string testCode = """
            using static Other;
            using static Graft.Instrumentation.Agent;

            static class Other
            {
                public static void Start(string name) { }
            }

            class C
            {
                void M()
                {
                    Start(123);
                }
            }
            """;

        var tree = CSharpSyntaxTree.ParseText(testCode, new CSharpParseOptions(), path: "MultipleCandidates.cs");
        var references = (await Net80References.Value).ToList();
        references.Add(MetadataReference.CreateFromFile(typeof(Agent).Assembly.Location));

        var compilation = CSharpCompilation.Create(
            "MultipleCandidatesTest",
            [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        var diagnostics = await compilation.WithAnalyzers([new AgentStartRequiresGraftTestAnalyzer()]).GetAnalyzerDiagnosticsAsync();

        var graft001 = Assert.Single(diagnostics, d => d.Id == "GRAFT001");
        Assert.Contains("Agent.Start", graft001.GetMessage(), StringComparison.Ordinal);
    }

    /// <summary>
    /// All GRAFT_TEST-only methods on Agent and WpfGraft report GRAFT001 without GRAFT_TEST.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Full metadata references to Graft.Instrumentation and the WPF stub assembly
    ///
    /// Steps:
    /// - Invoke Agent.Start, Agent.Stop, Agent.Use, Agent.Reset, WpfGraft.Use, and WpfGraft.ResetForTests
    ///
    /// Expected:
    /// - Exactly one GRAFT001 diagnostic on each invocation
    /// </remarks>
    [Fact]
    public async Task AllProtectedAgentAndWpfGraftMethods_WithoutGraftTest_ReportGraft001()
    {
        const string testCode = """
            using Graft.Instrumentation;
            using Graft.Instrumentation.Wpf;

            class C
            {
                void M()
                {
                    {|GRAFT001:Agent.Start()|};
                    {|GRAFT001:Agent.Stop()|};
                    {|GRAFT001:Agent.Use(null)|};
                    {|GRAFT001:Agent.Reset()|};
                    {|GRAFT001:WpfGraft.Use()|};
                    {|GRAFT001:WpfGraft.ResetForTests()|};
                }
            }
            """;

        await RunAsync(testCode, defineGraftTest: false, referenceInstrumentation: true, referenceWpfStub: true);
    }

    /// <summary>
    /// Stripped Release metadata references still report GRAFT001 for Agent, WpfGraft, and WpfControlActions.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Stripped stub references containing only empty Agent and internal WpfInstrumentationAssembly
    ///
    /// Steps:
    /// - Invoke Agent.Start/Stop/Use/Reset, WpfGraft.Use/ResetForTests, and WpfControlActions methods via namespace import, qualified name, alias, and using static
    /// - Reference Agent.Start and WpfGraft.Use as method groups
    ///
    /// Expected:
    /// - One GRAFT001 diagnostic is emitted for each protected API usage alongside raw missing-member errors
    /// - Zero GRAFT001 diagnostics for nameof expressions
    /// </remarks>
    [Fact]
    public async Task StrippedAssemblies_WithoutGraftTest_ReportGraft001()
    {
        const string testCode = """
            using System;
            using Graft.Instrumentation;
            using Graft.Instrumentation.Wpf;
            using W = Graft.Instrumentation.Wpf.WpfGraft;
            using static Graft.Instrumentation.Agent;

            class C
            {
                void M()
                {
                    Agent.Start();
                    Agent.Stop();
                    Agent.Use(null);
                    Agent.Reset();
                    Start();
                    WpfGraft.Use();
                    WpfGraft.ResetForTests();
                    W.Use();
                    Graft.Instrumentation.Wpf.WpfGraft.Use();
                    WpfControlActions.Clear();
                    WpfControlActions.RegisterInvoke<object>(_ => true);
                    Action a = Agent.Start;
                    Action u = WpfGraft.Use;
                    var n = nameof(Agent.Start) + nameof(WpfGraft.Use) + nameof(WpfControlActions.Clear);
                }
            }
            """;

        var diagnostics = await GetAnalyzerDiagnosticsAsync(
            testCode,
            defineGraftTest: false,
            referenceInstrumentation: false,
            referenceWpfStub: false,
            referenceStrippedAgent: true,
            referenceStrippedWpf: true
        );

        var messages = diagnostics.Where(d => d.Id == "GRAFT001").Select(d => d.GetMessage()).ToList();
        Assert.Equal(13, messages.Count);
        Assert.Contains(messages, m => m.Contains("Agent.Start", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("Agent.Stop", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("Agent.Use", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("Agent.Reset", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("WpfGraft.Use", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("WpfGraft.ResetForTests", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("WpfControlActions.Clear", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("WpfControlActions.RegisterInvoke", StringComparison.Ordinal));
    }

    /// <summary>
    /// Stripped WPF assembly does not trigger GRAFT001 for unrelated local types or non-Graft Start/Stop calls.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Stripped Agent and stripped WpfInstrumentationAssembly references are loaded
    ///
    /// Steps:
    /// - Define local Agent/WpfGraft types with Start/Stop/Use and call them alongside an unrelated Other.Start()
    ///
    /// Expected:
    /// - Zero GRAFT001 diagnostics
    /// </remarks>
    [Fact]
    public async Task StrippedAssemblies_UnrelatedLocalTypes_NoDiagnostic()
    {
        const string testCode = """
            namespace App
            {
                static class Agent
                {
                    public static void Start() { }
                    public static void Stop() { }
                }

                static class WpfGraft
                {
                    public static void Use() { }
                }

                static class Other
                {
                    public static void Start() { }
                }

                class C
                {
                    void M()
                    {
                        Agent.Start();
                        Agent.Stop();
                        WpfGraft.Use();
                        Other.Start();
                    }
                }
            }
            """;

        var diagnostics = await GetAnalyzerDiagnosticsAsync(
            testCode,
            defineGraftTest: false,
            referenceInstrumentation: false,
            referenceWpfStub: false,
            referenceStrippedAgent: true,
            referenceStrippedWpf: true
        );

        Assert.DoesNotContain(diagnostics, d => d.Id == "GRAFT001");
    }

    /// <summary>
    /// Stripped assemblies with GRAFT_TEST defined do not report GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation defines GRAFT_TEST
    /// - Stripped Agent and stripped WPF stub references are loaded
    ///
    /// Steps:
    /// - Call Agent.Start() and WpfGraft.Use()
    ///
    /// Expected:
    /// - Zero GRAFT001 diagnostics
    /// </remarks>
    [Fact]
    public async Task StrippedAssemblies_WithGraftTest_NoDiagnostic()
    {
        const string testCode = """
            using Graft.Instrumentation;
            using Graft.Instrumentation.Wpf;

            class C
            {
                void M()
                {
                    Agent.Start();
                    WpfGraft.Use();
                }
            }
            """;

        var diagnostics = await GetAnalyzerDiagnosticsAsync(
            testCode,
            defineGraftTest: true,
            referenceInstrumentation: false,
            referenceWpfStub: false,
            referenceStrippedAgent: true,
            referenceStrippedWpf: true
        );

        Assert.DoesNotContain(diagnostics, d => d.Id == "GRAFT001");
    }

    /// <summary>
    /// Invalid delegate conversions targeting protected APIs without GRAFT_TEST report GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Full metadata references to Graft.Instrumentation and the WPF stub assembly
    ///
    /// Steps:
    /// - Assign Agent.Start, WpfGraft.Use, and WpfControlActions.Clear to incompatible Action&lt;int&gt; delegates, and pass Agent.Stop to an incompatible Foo(Action&lt;int&gt;) call
    ///
    /// Expected:
    /// - Exactly one GRAFT001 diagnostic for each invalid method-group conversion alongside CS0123 / CS1503
    /// </remarks>
    [Fact]
    public async Task ProtectedApis_InvalidDelegateConversionsWithoutGraftTest_ReportGraft001()
    {
        const string testCode = """
            using System;
            using Graft.Instrumentation;
            using Graft.Instrumentation.Wpf;

            class C
            {
                void M()
                {
                    Action<int> a = Agent.Start;
                    Action<int> u = WpfGraft.Use;
                    Action<int> c = WpfControlActions.Clear;
                    Foo(Agent.Stop);
                }

                void Foo(Action<int> callback) { }
            }
            """;

        var diagnostics = await GetAnalyzerDiagnosticsAsync(testCode, defineGraftTest: false, referenceInstrumentation: true, referenceWpfStub: true);

        var ordered = diagnostics.Where(d => d.Id == "GRAFT001").OrderBy(d => d.Location.GetLineSpan().StartLinePosition.Line).ToImmutableArray();
        Assert.Equal(4, ordered.Length);
        Assert.Contains("Agent.Start", ordered[0].GetMessage(), StringComparison.Ordinal);
        Assert.Contains("WpfGraft.Use", ordered[1].GetMessage(), StringComparison.Ordinal);
        Assert.Contains("WpfControlActions.Clear", ordered[2].GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Agent.Stop", ordered[3].GetMessage(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Dynamic invocations targeting protected APIs without GRAFT_TEST report GRAFT001.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Compilation does not define GRAFT_TEST
    /// - Full metadata references to Graft.Instrumentation and the WPF stub assembly
    ///
    /// Steps:
    /// - Invoke WpfControlActions.RegisterInvoke&lt;object&gt; and Agent.Use with dynamic arguments
    ///
    /// Expected:
    /// - Exactly one GRAFT001 diagnostic on each dynamic invocation
    /// </remarks>
    [Fact]
    public async Task ProtectedApis_DynamicInvocationsWithoutGraftTest_ReportGraft001()
    {
        const string testCode = """
            using Graft.Instrumentation;
            using Graft.Instrumentation.Wpf;

            class C
            {
                void M(object d)
                {
                    WpfControlActions.RegisterInvoke<object>((dynamic)d);
                    Agent.Use((dynamic)d);
                }
            }
            """;

        var diagnostics = await GetAnalyzerDiagnosticsAsync(testCode, defineGraftTest: false, referenceInstrumentation: true, referenceWpfStub: true);

        var ordered = diagnostics.Where(d => d.Id == "GRAFT001").OrderBy(d => d.Location.GetLineSpan().StartLinePosition.Line).ToImmutableArray();
        Assert.Equal(2, ordered.Length);
        Assert.Contains("WpfControlActions.RegisterInvoke", ordered[0].GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Agent.Use", ordered[1].GetMessage(), StringComparison.Ordinal);
    }

    private static async Task<ImmutableArray<Diagnostic>> GetAnalyzerDiagnosticsAsync(
        string testCode,
        bool defineGraftTest,
        bool referenceInstrumentation,
        bool referenceWpfStub,
        bool referenceStrippedAgent = false,
        bool referenceStrippedWpf = false
    )
    {
        var parseOptions = defineGraftTest ? new CSharpParseOptions(preprocessorSymbols: ["GRAFT_TEST"]) : new CSharpParseOptions();
        var tree = CSharpSyntaxTree.ParseText(testCode, parseOptions, path: "Test.cs");
        var references = (await Net80References.Value).ToList();

        if (referenceInstrumentation)
        {
            references.Add(MetadataReference.CreateFromFile(typeof(Agent).Assembly.Location));
        }

        if (referenceWpfStub)
        {
            references.Add(await WpfStubReference.Value);
        }

        if (referenceStrippedAgent)
        {
            references.Add(await StrippedAgentStubReference.Value);
        }

        if (referenceStrippedWpf)
        {
            references.Add(await StrippedWpfStubReference.Value);
        }

        var compilation = CSharpCompilation.Create(
            "AnalyzerTest",
            [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        return await compilation.WithAnalyzers([new AgentStartRequiresGraftTestAnalyzer()]).GetAnalyzerDiagnosticsAsync();
    }

    private static async Task RunAsync(string testCode, bool defineGraftTest, bool referenceInstrumentation = true, bool referenceWpfStub = false)
    {
        var test = new CSharpAnalyzerTest<AgentStartRequiresGraftTestAnalyzer, DefaultVerifier>
        {
            TestCode = testCode,
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        };

        if (referenceInstrumentation)
        {
            test.TestState.AdditionalReferences.Add(MetadataReference.CreateFromFile(typeof(Agent).Assembly.Location));
        }

        if (referenceWpfStub)
        {
            test.TestState.AdditionalReferences.Add(await WpfStubReference.Value);
        }

        if (defineGraftTest)
        {
            test.SolutionTransforms.Add(
                static (solution, projectId) =>
                {
                    var project = solution.GetProject(projectId)!;
                    var options = (CSharpParseOptions)project.ParseOptions!;
                    return solution.WithProjectParseOptions(projectId, options.WithPreprocessorSymbols("GRAFT_TEST"));
                }
            );
        }

        await test.RunAsync();
    }

    private static Task<MetadataReference> CreateWpfStubReferenceAsync() => CreateStubReferenceAsync("Graft.Instrumentation.Wpf", WpfStubSource);

    private static Task<MetadataReference> CreateStrippedAgentStubReferenceAsync() =>
        CreateStubReferenceAsync("Graft.Instrumentation", StrippedAgentStubSource);

    private static Task<MetadataReference> CreateStrippedWpfStubReferenceAsync() =>
        CreateStubReferenceAsync("Graft.Instrumentation.Wpf", StrippedWpfStubSource);

    private static async Task<MetadataReference> CreateStubReferenceAsync(string assemblyName, string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);
        var net80References = await Net80References.Value;
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [syntaxTree],
            net80References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        using var stream = new MemoryStream();
        var emitResult = compilation.Emit(stream);
        if (!emitResult.Success)
        {
            var errors = string.Join(Environment.NewLine, emitResult.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
            throw new InvalidOperationException($"Failed to emit stub assembly '{assemblyName}':{Environment.NewLine}{errors}");
        }

        return MetadataReference.CreateFromImage(stream.ToArray());
    }
}
