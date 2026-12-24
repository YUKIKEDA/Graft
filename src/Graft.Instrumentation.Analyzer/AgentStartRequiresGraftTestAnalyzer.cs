using System.Collections.Immutable;
using Graft.Instrumentation.Analyzer.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Graft.Instrumentation.Analyzer;

/// <summary>
/// Reports <c>GRAFT001</c> when <c>GRAFT_TEST</c>-only <c>Agent</c>, <c>WpfGraft</c>,
/// <c>WpfControlActions</c>, or <c>WpfDialogHooks</c> methods are invoked or referenced without <c>GRAFT_TEST</c>.
/// </summary>
/// <remarks>
/// Judgment uses only the preprocessor symbol <c>GRAFT_TEST</c> on the syntax tree
/// containing the diagnostic node (see docs/design.md Q35). Configuration names and
/// syntactic <c>#if</c> heuristics are not used. When compiled against stripped
/// non-<c>GraftTest</c> assemblies, unresolved references to protected APIs still report
/// <c>GRAFT001</c>.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AgentStartRequiresGraftTestAnalyzer : DiagnosticAnalyzer
{
    private const string AgentMetadataName = "Graft.Instrumentation.Agent";
    private const string WpfNamespaceName = "Graft.Instrumentation.Wpf";
    private const string WpfAssemblyName = "Graft.Instrumentation.Wpf";
    private const string WpfGraftMetadataName = "Graft.Instrumentation.Wpf.WpfGraft";
    private const string WpfControlActionsMetadataName = "Graft.Instrumentation.Wpf.WpfControlActions";
    private const string WpfDialogHooksMetadataName = "Graft.Instrumentation.Wpf.WpfDialogHooks";
    private const string WpfInstrumentationAssemblyMetadataName = "Graft.Instrumentation.Wpf.WpfInstrumentationAssembly";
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
            var wpfDialogHooksType = compilation.GetTypeByMetadataName(WpfDialogHooksMetadataName);
            var hasWpfAssembly =
                wpfGraftType is not null
                || wpfControlActionsType is not null
                || wpfDialogHooksType is not null
                || compilation.GetTypeByMetadataName(WpfInstrumentationAssemblyMetadataName) is not null
                || ReferencesAssembly(compilation, WpfAssemblyName);
            if (agentType is null && !hasWpfAssembly)
            {
                return;
            }

            var globalImports = GlobalImportInfo.Collect(compilation);
            var analyzerContext = new ProtectedApiContext(
                agentType,
                wpfGraftType,
                wpfControlActionsType,
                wpfDialogHooksType,
                hasWpfAssembly,
                globalImports
            );

            compilationStartContext.RegisterOperationAction(
                analysisContext => AnalyzeOperation(analysisContext, analyzerContext),
                OperationKind.Invocation,
                OperationKind.MethodReference,
                OperationKind.DelegateCreation,
                OperationKind.DynamicInvocation,
                OperationKind.Invalid
            );
        });
    }

    private static bool ReferencesAssembly(Compilation compilation, string assemblyName)
    {
        foreach (var reference in compilation.ReferencedAssemblyNames)
        {
            if (string.Equals(reference.Name, assemblyName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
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

    private static void AnalyzeOperation(OperationAnalysisContext context, ProtectedApiContext apiContext)
    {
        var syntax = context.Operation.Syntax;
        var syntaxTree = syntax.SyntaxTree;
        if (syntaxTree is null || DefinesGraftTest(syntaxTree))
        {
            return;
        }

        var apiName = context.Operation switch
        {
            IInvocationOperation invocation => GetProtectedApiName(invocation.TargetMethod, apiContext),
            IMethodReferenceOperation methodReference => GetProtectedApiName(methodReference.Method, apiContext),
            IDelegateCreationOperation delegateCreation => ResolveDelegateCreationApi(delegateCreation, apiContext, context.CancellationToken),
            IDynamicInvocationOperation dynamicInvocation => ResolveDynamicInvocationApi(dynamicInvocation, apiContext, context.CancellationToken),
            IInvalidOperation invalid => ResolveInvalidOperationApi(invalid, apiContext, context.CancellationToken),
            _ => null,
        };

        if (apiName is null)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(GraftDescriptors.Graft001AgentStartRequiresGraftTest, syntax.GetLocation(), apiName));
    }

    private static string? ResolveDelegateCreationApi(
        IDelegateCreationOperation delegateCreation,
        ProtectedApiContext apiContext,
        CancellationToken cancellationToken
    )
    {
        // Valid method-group bindings use IMethodReferenceOperation and are handled above.
        // Incompatible delegate conversions (CS0123) leave Target as OperationKind.None.
        if (delegateCreation.Target.Kind != OperationKind.None || delegateCreation.SemanticModel is null)
        {
            return null;
        }

        return ResolveFromSemanticModelOrFallback(delegateCreation.Target.Syntax, delegateCreation.SemanticModel, apiContext, cancellationToken);
    }

    private static string? ResolveDynamicInvocationApi(
        IDynamicInvocationOperation dynamicInvocation,
        ProtectedApiContext apiContext,
        CancellationToken cancellationToken
    )
    {
        if (dynamicInvocation.Operation is IMethodReferenceOperation methodReference)
        {
            var resolved = GetProtectedApiName(methodReference.Method, apiContext);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        if (dynamicInvocation.Syntax is not InvocationExpressionSyntax invocation || dynamicInvocation.SemanticModel is null)
        {
            return null;
        }

        return ResolveFromSemanticModelOrFallback(invocation, dynamicInvocation.SemanticModel, apiContext, cancellationToken);
    }

    private static string? ResolveInvalidOperationApi(IInvalidOperation invalid, ProtectedApiContext apiContext, CancellationToken cancellationToken)
    {
        var syntax = invalid.Syntax;
        var semanticModel = invalid.SemanticModel;
        if (semanticModel is null || IsInsideNameOf(syntax, semanticModel, cancellationToken))
        {
            return null;
        }

        if (syntax is InvocationExpressionSyntax invocation)
        {
            var resolved = ResolveFromSemanticModelOrFallback(invocation, semanticModel, apiContext, cancellationToken);
            if (resolved is not null)
            {
                return resolved;
            }

            // Invalid call arguments such as Foo(Agent.Start) (CS1503) appear as OperationKind.None children.
            foreach (var argument in invocation.ArgumentList.Arguments)
            {
                if (argument.Expression is not (MemberAccessExpressionSyntax or SimpleNameSyntax))
                {
                    continue;
                }

                if (semanticModel.GetOperation(argument.Expression, cancellationToken)?.Kind != OperationKind.None)
                {
                    continue;
                }

                var argApi = FindProtectedMethodInSymbolInfo(semanticModel.GetSymbolInfo(argument.Expression, cancellationToken), apiContext);
                if (argApi is not null)
                {
                    return argApi;
                }
            }

            return null;
        }

        if (syntax is MemberAccessExpressionSyntax or SimpleNameSyntax)
        {
            // Avoid reporting twice when the enclosing invocation is also analyzed.
            if (syntax.Parent is InvocationExpressionSyntax parentInvocation && parentInvocation.Expression == syntax)
            {
                return null;
            }

            return ResolveFromSemanticModelOrFallback(syntax, semanticModel, apiContext, cancellationToken);
        }

        return null;
    }

    private static string? ResolveFromSemanticModelOrFallback(
        SyntaxNode syntax,
        SemanticModel semanticModel,
        ProtectedApiContext apiContext,
        CancellationToken cancellationToken
    )
    {
        var symbolInfo = semanticModel.GetSymbolInfo(syntax, cancellationToken);
        var resolved = FindProtectedMethodInSymbolInfo(symbolInfo, apiContext);
        if (resolved is not null)
        {
            return resolved;
        }

        var targetExpression = syntax is InvocationExpressionSyntax invocation ? invocation.Expression : syntax;
        if (targetExpression != syntax)
        {
            var exprSymbolInfo = semanticModel.GetSymbolInfo(targetExpression, cancellationToken);
            resolved = FindProtectedMethodInSymbolInfo(exprSymbolInfo, apiContext);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        return ResolveTargetExpressionFallback(targetExpression, semanticModel, apiContext, cancellationToken);
    }

    private static string? FindProtectedMethodInSymbolInfo(SymbolInfo symbolInfo, ProtectedApiContext apiContext)
    {
        if (symbolInfo.Symbol is IMethodSymbol method)
        {
            var resolved = GetProtectedApiName(method, apiContext);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        foreach (var candidate in symbolInfo.CandidateSymbols)
        {
            if (candidate is IMethodSymbol candidateMethod)
            {
                var resolved = GetProtectedApiName(candidateMethod, apiContext);
                if (resolved is not null)
                {
                    return resolved;
                }
            }
        }

        return null;
    }

    private static string? ResolveTargetExpressionFallback(
        SyntaxNode targetExpression,
        SemanticModel semanticModel,
        ProtectedApiContext apiContext,
        CancellationToken cancellationToken
    )
    {
        if (targetExpression is MemberAccessExpressionSyntax memberAccess)
        {
            var memberName = memberAccess.Name.Identifier.ValueText;
            var receiver = memberAccess.Expression;

            // Receiver resolves to a known type (e.g. stripped Graft.Instrumentation.Agent or full WpfGraft/WpfControlActions).
            var receiverSymbol = semanticModel.GetSymbolInfo(receiver, cancellationToken).Symbol;
            if (receiverSymbol is INamedTypeSymbol receiverType)
            {
                return MatchProtectedTypeMember(receiverType, memberName, apiContext);
            }

            if (receiverSymbol is not null)
            {
                return null;
            }

            // Receiver is unresolved: check stripped WpfGraft / WpfControlActions only when Graft.Instrumentation.Wpf is referenced.
            if (!apiContext.HasWpfAssembly)
            {
                return null;
            }

            var resolvedTypeName = ResolveUnresolvedWpfTypeName(receiver, apiContext.GlobalImports);
            return resolvedTypeName is null ? null : MatchStrippedWpfMember(resolvedTypeName, memberName);
        }

        if (targetExpression is SimpleNameSyntax simpleName)
        {
            var memberName = simpleName.Identifier.ValueText;
            if (semanticModel.GetSymbolInfo(simpleName, cancellationToken).Symbol is not null)
            {
                return null;
            }

            return ResolveUsingStaticMember(simpleName, memberName, apiContext);
        }

        return null;
    }

    private static string? MatchProtectedTypeMember(INamedTypeSymbol receiverType, string memberName, ProtectedApiContext apiContext)
    {
        var original = receiverType.OriginalDefinition;
        if (
            apiContext.AgentType is not null
            && IsAgentProtectedMethod(memberName)
            && SymbolEqualityComparer.Default.Equals(original, apiContext.AgentType)
        )
        {
            return $"Agent.{memberName}";
        }

        if (
            apiContext.WpfGraftType is not null
            && IsWpfGraftProtectedMethod(memberName)
            && SymbolEqualityComparer.Default.Equals(original, apiContext.WpfGraftType)
        )
        {
            return $"WpfGraft.{memberName}";
        }

        if (apiContext.WpfControlActionsType is not null && SymbolEqualityComparer.Default.Equals(original, apiContext.WpfControlActionsType))
        {
            return $"WpfControlActions.{memberName}";
        }

        if (
            apiContext.WpfDialogHooksType is not null
            && IsWpfDialogHooksPublicMethod(memberName)
            && SymbolEqualityComparer.Default.Equals(original, apiContext.WpfDialogHooksType)
        )
        {
            return $"WpfDialogHooks.{memberName}";
        }

        return null;
    }

    private static string? MatchStrippedWpfMember(string typeName, string memberName)
    {
        if (typeName == "WpfGraft" && IsWpfGraftProtectedMethod(memberName))
        {
            return $"WpfGraft.{memberName}";
        }

        if (typeName == "WpfControlActions" && IsWpfControlActionsPublicMethod(memberName))
        {
            return $"WpfControlActions.{memberName}";
        }

        if (typeName == "WpfDialogHooks" && IsWpfDialogHooksPublicMethod(memberName))
        {
            return $"WpfDialogHooks.{memberName}";
        }

        return null;
    }

    private static string? ResolveUnresolvedWpfTypeName(ExpressionSyntax receiver, GlobalImportInfo globalImports)
    {
        var qualified = TryGetQualifiedName(receiver);
        if (qualified is null)
        {
            return null;
        }

        if (qualified == WpfGraftMetadataName)
        {
            return "WpfGraft";
        }

        if (qualified == WpfControlActionsMetadataName)
        {
            return "WpfControlActions";
        }

        if (qualified == WpfDialogHooksMetadataName)
        {
            return "WpfDialogHooks";
        }

        // Only match unqualified names when the scope imports Graft.Instrumentation.Wpf or defines a matching alias.
        if (qualified.IndexOf('.') >= 0)
        {
            return null;
        }

        if (TryResolveAliasTarget(receiver, qualified, globalImports, out var aliasTarget))
        {
            if (aliasTarget == WpfGraftMetadataName)
            {
                return "WpfGraft";
            }

            if (aliasTarget == WpfControlActionsMetadataName)
            {
                return "WpfControlActions";
            }

            if (aliasTarget == WpfDialogHooksMetadataName)
            {
                return "WpfDialogHooks";
            }

            return null;
        }

        if (
            (qualified == "WpfGraft" || qualified == "WpfControlActions" || qualified == "WpfDialogHooks")
            && HasNamespaceImport(receiver, WpfNamespaceName, globalImports)
        )
        {
            return qualified;
        }

        return null;
    }

    private static string? ResolveUsingStaticMember(SyntaxNode node, string memberName, ProtectedApiContext apiContext)
    {
        if (
            apiContext.AgentType is not null
            && IsAgentProtectedMethod(memberName)
            && HasStaticImport(node, AgentMetadataName, apiContext.GlobalImports)
        )
        {
            return $"Agent.{memberName}";
        }

        if (!apiContext.HasWpfAssembly)
        {
            return null;
        }

        if (IsWpfGraftProtectedMethod(memberName) && HasStaticImport(node, WpfGraftMetadataName, apiContext.GlobalImports))
        {
            return $"WpfGraft.{memberName}";
        }

        if (IsWpfControlActionsPublicMethod(memberName) && HasStaticImport(node, WpfControlActionsMetadataName, apiContext.GlobalImports))
        {
            return $"WpfControlActions.{memberName}";
        }

        if (IsWpfDialogHooksPublicMethod(memberName) && HasStaticImport(node, WpfDialogHooksMetadataName, apiContext.GlobalImports))
        {
            return $"WpfDialogHooks.{memberName}";
        }

        return null;
    }

    private static bool TryResolveAliasTarget(SyntaxNode node, string aliasName, GlobalImportInfo globalImports, out string? target)
    {
        foreach (var usingDirective in EnumerateEnclosingUsings(node))
        {
            if (usingDirective.Alias is null || usingDirective.Name is null)
            {
                continue;
            }

            if (usingDirective.Alias.Name.Identifier.ValueText == aliasName)
            {
                target = NormalizeNameSyntax(usingDirective.Name);
                return true;
            }
        }

        return globalImports.Aliases.TryGetValue(aliasName, out target);
    }

    private static bool HasNamespaceImport(SyntaxNode node, string namespaceName, GlobalImportInfo globalImports)
    {
        if (globalImports.Namespaces.Contains(namespaceName))
        {
            return true;
        }

        foreach (var usingDirective in EnumerateEnclosingUsings(node))
        {
            if (usingDirective.Alias is not null || !usingDirective.StaticKeyword.IsKind(SyntaxKind.None) || usingDirective.Name is null)
            {
                continue;
            }

            if (NormalizeNameSyntax(usingDirective.Name) == namespaceName)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasStaticImport(SyntaxNode node, string typeMetadataName, GlobalImportInfo globalImports)
    {
        if (globalImports.StaticTypes.Contains(typeMetadataName))
        {
            return true;
        }

        foreach (var usingDirective in EnumerateEnclosingUsings(node))
        {
            if (usingDirective.Alias is not null || usingDirective.StaticKeyword.IsKind(SyntaxKind.None) || usingDirective.Name is null)
            {
                continue;
            }

            if (NormalizeNameSyntax(usingDirective.Name) == typeMetadataName)
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<UsingDirectiveSyntax> EnumerateEnclosingUsings(SyntaxNode node)
    {
        for (SyntaxNode? current = node; current is not null; current = current.Parent)
        {
            if (current is BaseNamespaceDeclarationSyntax ns)
            {
                foreach (var u in ns.Usings)
                {
                    yield return u;
                }
            }
            else if (current is CompilationUnitSyntax unit)
            {
                foreach (var u in unit.Usings)
                {
                    yield return u;
                }
            }
        }
    }

    private static string? TryGetQualifiedName(ExpressionSyntax expression)
    {
        var parts = new List<string>();
        ExpressionSyntax? current = expression;
        while (current is not null)
        {
            switch (current)
            {
                case IdentifierNameSyntax identifier:
                    parts.Add(identifier.Identifier.ValueText);
                    current = null;
                    break;
                case AliasQualifiedNameSyntax aliasQualified when aliasQualified.Alias.Identifier.ValueText == "global":
                    parts.Add(aliasQualified.Name.Identifier.ValueText);
                    current = null;
                    break;
                case MemberAccessExpressionSyntax memberAccess:
                    parts.Add(memberAccess.Name.Identifier.ValueText);
                    current = memberAccess.Expression;
                    break;
                default:
                    return null;
            }
        }

        if (parts.Count == 0)
        {
            return null;
        }

        parts.Reverse();
        return string.Join(".", parts);
    }

    private static string NormalizeNameSyntax(NameSyntax name)
    {
        var parts = new List<string>();
        NameSyntax? current = name;
        while (current is not null)
        {
            switch (current)
            {
                case IdentifierNameSyntax identifier:
                    parts.Add(identifier.Identifier.ValueText);
                    current = null;
                    break;
                case AliasQualifiedNameSyntax aliasQualified when aliasQualified.Alias.Identifier.ValueText == "global":
                    parts.Add(aliasQualified.Name.Identifier.ValueText);
                    current = null;
                    break;
                case QualifiedNameSyntax qualified:
                    parts.Add(qualified.Right.Identifier.ValueText);
                    current = qualified.Left;
                    break;
                default:
                    return name.ToString();
            }
        }

        parts.Reverse();
        return string.Join(".", parts);
    }

    private static bool IsInsideNameOf(SyntaxNode node, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        for (SyntaxNode? current = node.Parent; current is not null; current = current.Parent)
        {
            if (
                current is ArgumentSyntax argument
                && argument.Parent is ArgumentListSyntax argumentList
                && argumentList.Parent is InvocationExpressionSyntax invocation
            )
            {
                if (invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" })
                {
                    if (semanticModel.GetOperation(invocation, cancellationToken) is INameOfOperation)
                    {
                        return true;
                    }

                    if (semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is null)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static string? GetProtectedApiName(IMethodSymbol method, ProtectedApiContext apiContext)
    {
        if (method.ContainingType is null)
        {
            return null;
        }

        var containingType = method.ContainingType.OriginalDefinition;
        if (
            apiContext.AgentType is not null
            && IsAgentProtectedMethod(method.Name)
            && SymbolEqualityComparer.Default.Equals(containingType, apiContext.AgentType)
        )
        {
            return $"{method.ContainingType.Name}.{method.Name}";
        }

        if (
            apiContext.WpfGraftType is not null
            && IsWpfGraftProtectedMethod(method.Name)
            && SymbolEqualityComparer.Default.Equals(containingType, apiContext.WpfGraftType)
        )
        {
            return $"{method.ContainingType.Name}.{method.Name}";
        }

        if (apiContext.WpfControlActionsType is not null && SymbolEqualityComparer.Default.Equals(containingType, apiContext.WpfControlActionsType))
        {
            return $"{method.ContainingType.Name}.{method.Name}";
        }

        if (
            apiContext.WpfDialogHooksType is not null
            && IsWpfDialogHooksPublicMethod(method.Name)
            && SymbolEqualityComparer.Default.Equals(containingType, apiContext.WpfDialogHooksType)
        )
        {
            return $"{method.ContainingType.Name}.{method.Name}";
        }

        return null;
    }

    private static bool IsAgentProtectedMethod(string name) => name is "Start" or "Stop" or "Use" or "Reset";

    private static bool IsWpfGraftProtectedMethod(string name) => name is "Use" or "ResetForTests";

    private static bool IsWpfControlActionsPublicMethod(string name) => name is "RegisterInvoke" or "RegisterSetValue" or "RegisterToggle" or "Clear";

    private static bool IsWpfDialogHooksPublicMethod(string name) =>
        name
            is "RegisterOpenFolder"
                or "RegisterOpenFile"
                or "RegisterSaveFile"
                or "TryConsumeOpenFolder"
                or "TryConsumeOpenFile"
                or "TryConsumeSaveFile"
                or "Clear";

    private sealed class ProtectedApiContext(
        INamedTypeSymbol? agentType,
        INamedTypeSymbol? wpfGraftType,
        INamedTypeSymbol? wpfControlActionsType,
        INamedTypeSymbol? wpfDialogHooksType,
        bool hasWpfAssembly,
        GlobalImportInfo globalImports
    )
    {
        public INamedTypeSymbol? AgentType { get; } = agentType;

        public INamedTypeSymbol? WpfGraftType { get; } = wpfGraftType;

        public INamedTypeSymbol? WpfControlActionsType { get; } = wpfControlActionsType;

        public INamedTypeSymbol? WpfDialogHooksType { get; } = wpfDialogHooksType;

        public bool HasWpfAssembly { get; } = hasWpfAssembly;

        public GlobalImportInfo GlobalImports { get; } = globalImports;
    }

    private sealed class GlobalImportInfo
    {
        public HashSet<string> Namespaces { get; } = new(StringComparer.Ordinal);

        public HashSet<string> StaticTypes { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> Aliases { get; } = new(StringComparer.Ordinal);

        public static GlobalImportInfo Collect(Compilation compilation)
        {
            var info = new GlobalImportInfo();
            foreach (var tree in compilation.SyntaxTrees)
            {
                if (tree.GetRoot() is not CompilationUnitSyntax root)
                {
                    continue;
                }

                foreach (var usingDirective in root.Usings)
                {
                    if (usingDirective.GlobalKeyword.IsKind(SyntaxKind.None) || usingDirective.Name is null)
                    {
                        continue;
                    }

                    var target = NormalizeNameSyntax(usingDirective.Name);
                    if (usingDirective.Alias is not null)
                    {
                        info.Aliases[usingDirective.Alias.Name.Identifier.ValueText] = target;
                    }
                    else if (!usingDirective.StaticKeyword.IsKind(SyntaxKind.None))
                    {
                        info.StaticTypes.Add(target);
                    }
                    else
                    {
                        info.Namespaces.Add(target);
                    }
                }
            }

            return info;
        }
    }
}
