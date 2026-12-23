using System.Collections.Immutable;
using Graft.Instrumentation.Analyzer.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Graft.Instrumentation.Analyzer;

/// <summary>
/// Reports <c>GRAFT001</c> when <c>Agent.Start</c>, <c>WpfGraft.Use</c>, or
/// <c>WpfControlActions</c> methods are invoked or referenced without <c>GRAFT_TEST</c>.
/// </summary>
/// <remarks>
/// Judgment uses only the preprocessor symbol <c>GRAFT_TEST</c> on the syntax tree
/// containing the diagnostic node (see project.md Q35). Configuration names and
/// syntactic <c>#if</c> heuristics are not used.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AgentStartRequiresGraftTestAnalyzer : DiagnosticAnalyzer
{
    private const string AgentMetadataName = "Graft.Instrumentation.Agent";
    private const string StartMethodName = "Start";
    private const string WpfGraftMetadataName = "Graft.Instrumentation.Wpf.WpfGraft";
    private const string UseMethodName = "Use";
    private const string WpfControlActionsMetadataName = "Graft.Instrumentation.Wpf.WpfControlActions";
    private const string GraftTestSymbol = "GRAFT_TEST";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(GraftDescriptors.Graft001AgentStartRequiresGraftTest);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static compilationStartContext =>
        {
            var compilation = compilationStartContext.Compilation;
            var agentType = compilation.GetTypeByMetadataName(AgentMetadataName);
            var wpfGraftType = compilation.GetTypeByMetadataName(WpfGraftMetadataName);
            var wpfControlActionsType = compilation.GetTypeByMetadataName(WpfControlActionsMetadataName);
            if (agentType is null && wpfGraftType is null && wpfControlActionsType is null)
            {
                return;
            }

            compilationStartContext.RegisterOperationAction(
                analysisContext => AnalyzeOperation(analysisContext, agentType, wpfGraftType, wpfControlActionsType),
                OperationKind.Invocation,
                OperationKind.MethodReference,
                OperationKind.Invalid
            );
        });
    }

    private static bool DefinesGraftTest(SyntaxTree tree)
    {
        if (tree.Options is not CSharpParseOptions parseOptions)
        {
            return false;
        }

        foreach (var symbol in parseOptions.PreprocessorSymbolNames)
        {
            if (symbol == GraftTestSymbol)
            {
                return true;
            }
        }

        return false;
    }

    private static void AnalyzeOperation(
        OperationAnalysisContext context,
        INamedTypeSymbol? agentType,
        INamedTypeSymbol? wpfGraftType,
        INamedTypeSymbol? wpfControlActionsType
    )
    {
        var method = context.Operation switch
        {
            IInvocationOperation invocation => invocation.TargetMethod,
            IMethodReferenceOperation methodReference => methodReference.Method,
            IInvalidOperation invalid => ResolveInvalidInvocationMethod(
                invalid,
                context.CancellationToken,
                agentType,
                wpfGraftType,
                wpfControlActionsType
            ),
            _ => null,
        };

        if (method is null || method.ContainingType is null)
        {
            return;
        }

        if (!IsProtectedMethod(method, agentType, wpfGraftType, wpfControlActionsType))
        {
            return;
        }

        var syntaxTree = context.Operation.Syntax.SyntaxTree;
        if (syntaxTree is null || DefinesGraftTest(syntaxTree))
        {
            return;
        }

        var apiName = $"{method.ContainingType.Name}.{method.Name}";
        context.ReportDiagnostic(
            Diagnostic.Create(GraftDescriptors.Graft001AgentStartRequiresGraftTest, context.Operation.Syntax.GetLocation(), apiName)
        );
    }

    private static IMethodSymbol? ResolveInvalidInvocationMethod(
        IInvalidOperation invalid,
        CancellationToken cancellationToken,
        INamedTypeSymbol? agentType,
        INamedTypeSymbol? wpfGraftType,
        INamedTypeSymbol? wpfControlActionsType
    )
    {
        if (invalid.Syntax is not InvocationExpressionSyntax invocation || invalid.SemanticModel is null)
        {
            return null;
        }

        var symbolInfo = invalid.SemanticModel.GetSymbolInfo(invocation, cancellationToken);
        if (symbolInfo.Symbol is IMethodSymbol resolved && IsProtectedMethod(resolved, agentType, wpfGraftType, wpfControlActionsType))
        {
            return resolved;
        }

        foreach (var candidate in symbolInfo.CandidateSymbols)
        {
            if (candidate is IMethodSymbol candidateMethod && IsProtectedMethod(candidateMethod, agentType, wpfGraftType, wpfControlActionsType))
            {
                return candidateMethod;
            }
        }

        return null;
    }

    private static bool IsProtectedMethod(
        IMethodSymbol method,
        INamedTypeSymbol? agentType,
        INamedTypeSymbol? wpfGraftType,
        INamedTypeSymbol? wpfControlActionsType
    )
    {
        if (method.ContainingType is null)
        {
            return false;
        }

        var containingType = method.ContainingType.OriginalDefinition;
        if (agentType is not null && method.Name == StartMethodName && SymbolEqualityComparer.Default.Equals(containingType, agentType))
        {
            return true;
        }

        if (wpfGraftType is not null && method.Name == UseMethodName && SymbolEqualityComparer.Default.Equals(containingType, wpfGraftType))
        {
            return true;
        }

        return wpfControlActionsType is not null && SymbolEqualityComparer.Default.Equals(containingType, wpfControlActionsType);
    }
}
