using System.Reflection;
using System.Text.Json;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Docs;
using Graft.Docs.Skia;
using Graft.Instrumentation;
using Graft.Instrumentation.Analyzer;
using Graft.Instrumentation.Wpf;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.TestUtilities;

namespace Graft.Guide.Tests;

/// <summary>
/// Enforces 100% public surface coverage across the seven Reference pages under <c>docs/guide/reference/</c>.
/// </summary>
public sealed class ReferencePagesTests
{
    private static readonly string[] ShippedPackages =
    [
        "Graft.Core",
        "Graft.Docs",
        "Graft.Docs.Skia",
        "Graft.Instrumentation",
        "Graft.Instrumentation.Analyzer",
        "Graft.Instrumentation.Wpf",
        "Graft.McpServer",
        "Graft.Protocol",
        "Graft.TestUtilities",
    ];

    /// <summary>
    /// Verifies that <c>packages-and-msbuild.md</c> documents all 9 packages, MSBuild properties, analyzer rules, and environment variables.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - <c>docs/guide/reference/packages-and-msbuild.md</c> exists.
    ///
    /// Steps:
    /// - Check for every package ID, MSBuild property/symbol, analyzer rule, and documented environment variable as exact inline code spans.
    ///
    /// Expected:
    /// - Zero missing entries.
    /// </remarks>
    [Fact]
    public void PackagesAndMsBuild_AllPackagesAndSettings_AreDocumented()
    {
        string[] required =
        [
            .. ShippedPackages,
            "GraftTest",
            "GRAFT_TEST",
            "GRAFT001",
            "GRAFT_ENABLE",
            "GRAFT_PIPE_NAME",
            "GRAFT_CONNECT_TOKEN",
            "GRAFT_UPDATE_SNAPSHOTS",
            "GRAFT_MCP_ALLOWED_ROOTS",
            "GRAFT_MCP_ALLOW_ANY_PATH",
        ];

        AssertNoMissing(ReferencePages.FindMissingOnPage("docs/guide/reference/packages-and-msbuild.md", required));
    }

    /// <summary>
    /// Verifies that <c>core-api.md</c> covers every non-Scenario exported type, public method, and public property in <c>Graft.Core</c> and <c>Graft.TestUtilities</c>.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - <c>docs/guide/reference/core-api.md</c> exists and <c>Graft.Core</c> / <c>Graft.TestUtilities</c> are referenced.
    ///
    /// Steps:
    /// - Reflect exported top-level types, declared public methods, declared public properties, constants, and enum members.
    ///
    /// Expected:
    /// - Zero missing identifiers on <c>core-api.md</c>.
    /// </remarks>
    [Fact]
    public void CoreApi_AllNonScenarioCoreAndTestUtilitiesSymbols_AreDocumented()
    {
        List<string> missing = [];
        missing.AddRange(
            CheckAssemblySurface(
                "docs/guide/reference/core-api.md",
                typeof(GraftSession).Assembly,
                type => type.Namespace is null || !type.Namespace.StartsWith("Graft.Core.Scenario", StringComparison.Ordinal)
            )
        );
        missing.AddRange(CheckAssemblySurface("docs/guide/reference/core-api.md", typeof(GraftAppFixture).Assembly));
        AssertNoMissing(missing);
    }

    /// <summary>
    /// Verifies that <c>instrumentation-api.md</c> covers every exported type, public method, and public property in the <c>GraftTest</c> instrumentation and analyzer assemblies.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - <c>docs/guide/reference/instrumentation-api.md</c> exists and instrumentation projects are referenced with <c>Configuration=GraftTest</c>.
    ///
    /// Steps:
    /// - Reflect exported top-level types, declared public methods, declared public properties, constants, and enum members.
    ///
    /// Expected:
    /// - Zero missing identifiers on <c>instrumentation-api.md</c>.
    /// </remarks>
    [Fact]
    public void InstrumentationApi_AllGraftTestSymbols_AreDocumented()
    {
        List<string> missing = [];
        missing.AddRange(CheckAssemblySurface("docs/guide/reference/instrumentation-api.md", typeof(Agent).Assembly));
        missing.AddRange(CheckAssemblySurface("docs/guide/reference/instrumentation-api.md", typeof(WpfGraft).Assembly));
        missing.AddRange(CheckAssemblySurface("docs/guide/reference/instrumentation-api.md", typeof(AgentStartRequiresGraftTestAnalyzer).Assembly));
        AssertNoMissing(missing);
    }

    /// <summary>
    /// Verifies that <c>docs-annotation-api.md</c> covers every exported type, public method, and public property in <c>Graft.Docs</c> and <c>Graft.Docs.Skia</c>.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - <c>docs/guide/reference/docs-annotation-api.md</c> exists.
    ///
    /// Steps:
    /// - Reflect exported top-level types, declared public methods, declared public properties, constants, and enum members.
    ///
    /// Expected:
    /// - Zero missing identifiers on <c>docs-annotation-api.md</c>.
    /// </remarks>
    [Fact]
    public void DocsAnnotationApi_AllDocsAndSkiaSymbols_AreDocumented()
    {
        List<string> missing = [];
        missing.AddRange(CheckAssemblySurface("docs/guide/reference/docs-annotation-api.md", typeof(AnnotatedScreenshot).Assembly));
        missing.AddRange(CheckAssemblySurface("docs/guide/reference/docs-annotation-api.md", typeof(SkiaAnnotationRenderer).Assembly));
        AssertNoMissing(missing);
    }

    /// <summary>
    /// Verifies that <c>scenario-json.md</c> documents every Scenario action and every <c>Graft.Core.Scenario*</c> type, method, and property.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - <c>docs/guide/reference/scenario-json.md</c> and <c>docs/scenario.schema.json</c> exist.
    ///
    /// Steps:
    /// - Collect action strings from both <see cref="ScenarioActions"/> and <c>docs/scenario.schema.json</c>.
    /// - Collect all exported types, methods, properties, and constants under <c>Graft.Core.Scenario*</c>.
    ///
    /// Expected:
    /// - Zero missing actions or Scenario API symbols.
    /// </remarks>
    [Fact]
    public void ScenarioJson_AllActionsAndScenarioTypes_AreDocumented()
    {
        const string page = "docs/guide/reference/scenario-json.md";
        var actions = new HashSet<string>(
            ReferencePages.PublicStringConstants(typeof(ScenarioActions)).Select(pair => pair.Value),
            StringComparer.Ordinal
        );
        actions.UnionWith(ReadSchemaActions());

        List<string> missing = [];
        missing.AddRange(ReferencePages.FindMissingOnPage(page, actions));
        missing.AddRange(
            CheckAssemblySurface(
                page,
                typeof(ScenarioActions).Assembly,
                type => type.Namespace is not null && type.Namespace.StartsWith("Graft.Core.Scenario", StringComparison.Ordinal)
            )
        );
        AssertNoMissing(missing);
    }

    /// <summary>
    /// Verifies that <c>mcp-server.md</c> lists every <c>[McpServerTool]</c> tool declared in <c>Graft.McpServer</c>.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - <c>docs/guide/reference/mcp-server.md</c> exists.
    ///
    /// Steps:
    /// - Reflect all MCP tool names from <c>Graft.McpServer</c> using <see cref="ReferencePages.McpToolNames"/>.
    ///
    /// Expected:
    /// - Every tool name appears as an exact inline code span on <c>mcp-server.md</c>.
    /// </remarks>
    [Fact]
    public void McpServer_AllTools_AreDocumented()
    {
        IReadOnlyList<string> tools = ReferencePages.McpToolNames(typeof(GraftAtomicTools).Assembly);
        Assert.NotEmpty(tools);
        AssertNoMissing(ReferencePages.FindMissingOnPage("docs/guide/reference/mcp-server.md", tools));
    }

    /// <summary>
    /// Verifies that the committed C# API reference pages match the deterministic output of <see cref="Graft.ApiDocGenerator.ApiDocGenerator"/>.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - The four generated Markdown files exist under <c>docs/guide/reference/</c> and XML documentation files are copied to output.
    ///
    /// Steps:
    /// - Call <see cref="Graft.ApiDocGenerator.ApiDocGenerator.GenerateAll"/> and compare each generated page against the committed file normalized to LF.
    ///
    /// Expected:
    /// - Every generated API reference page matches the committed file byte-for-byte (LF-normalized).
    /// </remarks>
    [Fact]
    public void GeneratedApiReferencePages_MatchCommittedFiles()
    {
        IReadOnlyDictionary<string, string> generated = Graft.ApiDocGenerator.ApiDocGenerator.GenerateAll();
        var stale = new List<string>();

        foreach ((string relativePath, string expected) in generated.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            string fullPath = ReferencePages.RepositoryFile(relativePath);
            if (!File.Exists(fullPath))
            {
                stale.Add($"{relativePath} (missing)");
                continue;
            }

            string actual = File.ReadAllText(fullPath).ReplaceLineEndings("\n");
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                stale.Add(relativePath);
            }
        }

        string message =
            "Generated API reference pages are out of date. Run 'dotnet run --project tools/Graft.ApiDocGenerator/Graft.ApiDocGenerator.csproj':"
            + Environment.NewLine
            + string.Join(Environment.NewLine, stale);
        Assert.True(stale.Count == 0, message);
    }

    /// <summary>
    /// Verifies that <c>protocol-and-error-codes.md</c> covers every exported type, public method, public property, constant name, and constant value in <c>Graft.Protocol</c>.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - <c>docs/guide/reference/protocol-and-error-codes.md</c> exists.
    ///
    /// Steps:
    /// - Reflect the full public surface of <c>Graft.Protocol</c>, including all <see cref="ProtocolMethods"/>, <see cref="GraftErrorCodes"/>, and <see cref="GraftEnvironmentNames"/> constants and values.
    ///
    /// Expected:
    /// - Zero missing identifiers or wire strings.
    /// </remarks>
    [Fact]
    public void ProtocolAndErrorCodes_AllProtocolSymbolsAndConstants_AreDocumented()
    {
        const string page = "docs/guide/reference/protocol-and-error-codes.md";
        List<string> missing = [.. CheckAssemblySurface(page, typeof(ProtocolMethods).Assembly)];
        AssertNoMissing(missing);
    }

    private static List<string> CheckAssemblySurface(string page, Assembly assembly, Func<Type, bool>? filter = null)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Type type in assembly.GetExportedTypes().Where(t => t.DeclaringType is null && (filter is null || filter(t))))
        {
            names.Add(type.Name.Split('`')[0]);
            foreach (string method in ReferencePages.DeclaredMethodNames(type))
            {
                names.Add(method);
            }

            foreach (string property in ReferencePages.DeclaredPropertyNames(type))
            {
                names.Add(property);
            }

            foreach ((string constName, string constValue) in ReferencePages.PublicStringConstants(type))
            {
                names.Add(constName);
                names.Add(constValue);
            }

            if (type.IsEnum)
            {
                foreach (string member in Enum.GetNames(type))
                {
                    names.Add(member);
                }
            }
        }

        return [.. ReferencePages.FindMissingOnPage(page, names)];
    }

    private static IReadOnlyList<string> ReadSchemaActions()
    {
        string path = ReferencePages.RepositoryFile("docs/scenario.schema.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        var actions = new HashSet<string>(StringComparer.Ordinal);
        CollectActionConsts(doc.RootElement, actions);
        return [.. actions];
    }

    private static void CollectActionConsts(JsonElement element, HashSet<string> actions)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (
                element.TryGetProperty("properties", out JsonElement props)
                && props.ValueKind == JsonValueKind.Object
                && props.TryGetProperty("action", out JsonElement actionProp)
                && actionProp.ValueKind == JsonValueKind.Object
            )
            {
                if (actionProp.TryGetProperty("const", out JsonElement constValue) && constValue.ValueKind == JsonValueKind.String)
                {
                    actions.Add(constValue.GetString()!);
                }

                if (actionProp.TryGetProperty("enum", out JsonElement enumValues) && enumValues.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in enumValues.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            actions.Add(item.GetString()!);
                        }
                    }
                }
            }

            foreach (JsonProperty property in element.EnumerateObject())
            {
                CollectActionConsts(property.Value, actions);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                CollectActionConsts(item, actions);
            }
        }
    }

    private static void AssertNoMissing(IReadOnlyList<string> missing)
    {
        Assert.True(
            missing.Count == 0,
            missing.Count + " missing reference entries:" + Environment.NewLine + string.Join(Environment.NewLine, missing)
        );
    }
}
