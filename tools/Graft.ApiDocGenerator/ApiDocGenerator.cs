using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Graft.Core;
using Graft.Docs;
using Graft.Docs.Skia;
using Graft.Instrumentation;
using Graft.Instrumentation.Analyzer;
using Graft.Instrumentation.Wpf;
using Graft.Protocol;
using Graft.TestUtilities;

namespace Graft.ApiDocGenerator;

public static class ApiDocGenerator
{
    public const string CoreApiPath = "docs/guide/reference/core-api.md";
    public const string InstrumentationApiPath = "docs/guide/reference/instrumentation-api.md";
    public const string DocsAnnotationApiPath = "docs/guide/reference/docs-annotation-api.md";
    public const string ProtocolAndErrorCodesPath = "docs/guide/reference/protocol-and-error-codes.md";

    public static IReadOnlyList<string> GeneratedRelativePaths { get; } =
    [CoreApiPath, InstrumentationApiPath, DocsAnnotationApiPath, ProtocolAndErrorCodesPath];

    public static IReadOnlyDictionary<string, string> GenerateAll()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CoreApiPath] = RenderPage(
                title: "Graft Core and test utilities API reference",
                introParagraphs:
                [
                    "This page is generated from the compiled assemblies and XML documentation of `Graft.Core` (excluding `Graft.Core.Scenario` types) and `Graft.TestUtilities`. Types under `Graft.Core.Scenario` are documented in the [Scenario JSON reference](scenario-json.md).",
                ],
                assemblies:
                [
                    new AssemblySpec(
                        typeof(GraftSession).Assembly,
                        "Graft.Core",
                        type => type.Namespace is null || !type.Namespace.StartsWith("Graft.Core.Scenario", StringComparison.Ordinal)
                    ),
                    new AssemblySpec(typeof(GraftAppFixture).Assembly, "Graft.TestUtilities"),
                ],
                footerParagraphs: []
            ),
            [InstrumentationApiPath] = RenderPage(
                title: "Instrumentation API reference",
                introParagraphs:
                [
                    "This page is generated from the `GraftTest` builds and XML documentation of `Graft.Instrumentation`, `Graft.Instrumentation.Wpf`, and `Graft.Instrumentation.Analyzer`.",
                    "`Graft.Instrumentation` and `Graft.Instrumentation.Wpf` ship stripped assemblies in normal `Debug` and `Release` builds and swap in the `GRAFT_TEST` assemblies only when MSBuild sets `GraftTest` to `true` (or `Configuration` is `GraftTest`). See [Packages and MSBuild](packages-and-msbuild.md) for package layout, MSBuild properties, and analyzer rule `GRAFT001`.",
                ],
                assemblies:
                [
                    new AssemblySpec(typeof(Agent).Assembly, "Graft.Instrumentation"),
                    new AssemblySpec(typeof(WpfGraft).Assembly, "Graft.Instrumentation.Wpf"),
                    new AssemblySpec(typeof(AgentStartRequiresGraftTestAnalyzer).Assembly, "Graft.Instrumentation.Analyzer"),
                ],
                footerParagraphs: []
            ),
            [DocsAnnotationApiPath] = RenderPage(
                title: "Docs annotation API reference",
                introParagraphs: ["This page is generated from the compiled assemblies and XML documentation of `Graft.Docs` and `Graft.Docs.Skia`."],
                assemblies:
                [
                    new AssemblySpec(typeof(AnnotatedScreenshot).Assembly, "Graft.Docs"),
                    new AssemblySpec(typeof(SkiaAnnotationRenderer).Assembly, "Graft.Docs.Skia"),
                ],
                footerParagraphs:
                [
                    "## Redaction security boundary",
                    "SVG output from `ToSvg` and `SaveSvgAsync` provides visual masking only because the underlying PNG pixels remain intact inside the linked image or embedded data URI. Use `SkiaAnnotationRenderer` (`Graft.Docs.Skia`) via `RenderBakedPng` or `SaveBakedPngAsync` whenever sensitive pixels must be permanently removed before distribution. See [Determinism, diagnostics, and visual annotations](../explanation/determinism-diagnostics-and-visual-annotations.md) for the architectural overview.",
                ]
            ),
            [ProtocolAndErrorCodesPath] = RenderPage(
                title: "Protocol and error codes",
                introParagraphs:
                [
                    "This page is generated from the compiled assembly and XML documentation of `Graft.Protocol` (`ProtocolVersion.Current` = `1`).",
                    "`Graft.Protocol` defines the shared wire contract between controllers (`Graft.Core`) and in-process agents (`Graft.Instrumentation` and `Graft.Instrumentation.Wpf`) over a same-user Windows named pipe using length-prefixed UTF-8 JSON frames. See [Packages and MSBuild](packages-and-msbuild.md) for package versions and environment setup.",
                ],
                assemblies: [new AssemblySpec(typeof(ProtocolMethods).Assembly, "Graft.Protocol")],
                footerParagraphs: []
            ),
        };

        return result;
    }

    private static string RenderPage(
        string title,
        IReadOnlyList<string> introParagraphs,
        IReadOnlyList<AssemblySpec> assemblies,
        IReadOnlyList<string> footerParagraphs
    )
    {
        var sb = new StringBuilder();
        sb.Append("<!-- Generated by tools/Graft.ApiDocGenerator. Do not edit manually. -->\n\n");
        sb.Append("# ").Append(title).Append("\n");

        foreach (string paragraph in introParagraphs)
        {
            sb.Append('\n').Append(paragraph).Append('\n');
        }

        var groups = new List<(string PackageName, XmlDocReader Docs, string Namespace, List<Type> Types)>();
        foreach (AssemblySpec spec in assemblies)
        {
            var docs = new XmlDocReader(spec.Assembly);
            IEnumerable<IGrouping<string, Type>> byNamespace = spec
                .Assembly.GetExportedTypes()
                .Where(t => t.DeclaringType is null && (spec.Filter is null || spec.Filter(t)))
                .GroupBy(t => t.Namespace ?? string.Empty, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal);

            foreach (IGrouping<string, Type> group in byNamespace)
            {
                List<Type> types =
                [
                    .. group.OrderBy(TypeFormatter.ShortName, StringComparer.Ordinal).ThenBy(t => t.FullName, StringComparer.Ordinal),
                ];
                groups.Add((spec.PackageName, docs, group.Key, types));
            }
        }

        sb.Append("\n## Namespaces\n\n");
        sb.Append("| Namespace | Package | Types |\n");
        sb.Append("| --- | --- | --- |\n");
        foreach ((string packageName, _, string ns, List<Type> types) in groups)
        {
            string nsDisplay = ns.Length == 0 ? "(global)" : $"`{ns}`";
            sb.Append("| ").Append(nsDisplay).Append(" | `").Append(packageName).Append("` | ").Append(types.Count).Append(" |\n");
        }

        foreach ((string packageName, XmlDocReader docs, string ns, List<Type> types) in groups)
        {
            string nsHeading = ns.Length == 0 ? packageName : $"`{ns}`";
            sb.Append("\n## ").Append(nsHeading).Append("\n");

            foreach (Type type in types)
            {
                RenderType(sb, docs, type);
            }
        }

        foreach (string line in footerParagraphs)
        {
            sb.Append('\n').Append(line).Append('\n');
        }

        return sb.ToString();
    }

    private static void RenderType(StringBuilder sb, XmlDocReader docs, Type type)
    {
        string shortName = TypeFormatter.ShortName(type);
        string declaration = TypeFormatter.FormatDeclaration(type);
        string summary = docs.GetTypeSummary(type);

        sb.Append("\n### `").Append(shortName).Append("`\n\n");
        sb.Append('`').Append(declaration).Append("`\n");

        if (summary.Length > 0)
        {
            sb.Append('\n').Append(summary).Append('\n');
        }

        if (type.IsEnum)
        {
            RenderEnumMembers(sb, docs, type);
            return;
        }

        RenderConstantsAndFields(sb, docs, type);
        RenderConstructors(sb, docs, type);
        RenderProperties(sb, docs, type);
        RenderMethods(sb, docs, type);
    }

    private static void RenderEnumMembers(StringBuilder sb, XmlDocReader docs, Type type)
    {
        FieldInfo[] fields =
        [
            .. type.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.IsLiteral)
                .OrderBy(f => f.GetRawConstantValue())
                .ThenBy(f => f.Name, StringComparer.Ordinal),
        ];
        if (fields.Length == 0)
        {
            return;
        }

        sb.Append("\n#### Members\n\n");
        sb.Append("| Member | Value | Description |\n");
        sb.Append("| --- | --- | --- |\n");
        foreach (FieldInfo field in fields)
        {
            string value = Convert.ToString(field.GetRawConstantValue(), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
            string description = docs.GetFieldSummary(field);
            sb.Append("| `").Append(field.Name).Append("` | `").Append(value).Append("` | ").Append(description).Append(" |\n");
        }
    }

    private static void RenderConstantsAndFields(StringBuilder sb, XmlDocReader docs, Type type)
    {
        FieldInfo[] fields =
        [
            .. type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(f => !f.IsSpecialName && !f.IsDefined(typeof(CompilerGeneratedAttribute)))
                .OrderBy(f => f.Name, StringComparer.Ordinal),
        ];
        if (fields.Length == 0)
        {
            return;
        }

        sb.Append("\n#### Fields and constants\n\n");
        sb.Append("| Name | Type | Value | Description |\n");
        sb.Append("| --- | --- | --- | --- |\n");
        foreach (FieldInfo field in fields)
        {
            string kindPrefix =
                field.IsLiteral ? "const "
                : field.IsStatic && field.IsInitOnly ? "static readonly "
                : field.IsStatic ? "static "
                : field.IsInitOnly ? "readonly "
                : string.Empty;
            string typeText = kindPrefix + TypeFormatter.FormatType(field.FieldType);
            string valueCell = string.Empty;
            if (field.IsLiteral)
            {
                object? raw = field.GetRawConstantValue();
                string formatted = raw switch
                {
                    string s => s.Replace("|", "\\|", StringComparison.Ordinal),
                    null => "null",
                    bool b => b ? "true" : "false",
                    _ => Convert.ToString(raw, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                };
                valueCell = WrapInlineCode(formatted);
            }

            string description = docs.GetFieldSummary(field);
            sb.Append("| `")
                .Append(field.Name)
                .Append("` | `")
                .Append(typeText)
                .Append("` | ")
                .Append(valueCell)
                .Append(" | ")
                .Append(description)
                .Append(" |\n");
        }
    }

    private static void RenderConstructors(StringBuilder sb, XmlDocReader docs, Type type)
    {
        ConstructorInfo[] ctors =
        [
            .. type.GetConstructors(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .OrderBy(c => c.GetParameters().Length)
                .ThenBy(TypeFormatter.FormatConstructorSignature, StringComparer.Ordinal),
        ];
        if (ctors.Length == 0)
        {
            return;
        }

        sb.Append("\n#### Constructors\n\n");
        sb.Append("| Signature | Description |\n");
        sb.Append("| --- | --- |\n");
        foreach (ConstructorInfo ctor in ctors)
        {
            string sig = TypeFormatter.FormatConstructorSignature(ctor);
            string description = docs.GetConstructorSummary(ctor);
            sb.Append("| `").Append(sig).Append("` | ").Append(description).Append(" |\n");
        }
    }

    private static void RenderProperties(StringBuilder sb, XmlDocReader docs, Type type)
    {
        PropertyInfo[] properties =
        [
            .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(p => !p.IsSpecialName && !p.IsDefined(typeof(CompilerGeneratedAttribute)))
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .ThenBy(p => p.GetIndexParameters().Length),
        ];
        if (properties.Length == 0)
        {
            return;
        }

        sb.Append("\n#### Properties\n\n");
        sb.Append("| Property | Type | Access | Description |\n");
        sb.Append("| --- | --- | --- | --- |\n");
        foreach (PropertyInfo property in properties)
        {
            string typeText = TypeFormatter.FormatType(property.PropertyType);
            bool hasGet = property.GetMethod?.IsPublic == true;
            bool hasSet = property.SetMethod?.IsPublic == true;
            string access = (hasGet, hasSet) switch
            {
                (true, true) => IsInitOnly(property.SetMethod!) ? "get; init" : "get; set",
                (true, false) => "get",
                (false, true) => "set",
                _ => string.Empty,
            };
            string description = docs.GetPropertySummary(property);
            sb.Append("| `")
                .Append(property.Name)
                .Append("` | `")
                .Append(typeText)
                .Append("` | ")
                .Append(access)
                .Append(" | ")
                .Append(description)
                .Append(" |\n");
        }
    }

    private static void RenderMethods(StringBuilder sb, XmlDocReader docs, Type type)
    {
        MethodInfo[] methods =
        [
            .. type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m =>
                    !m.IsSpecialName && !m.IsDefined(typeof(CompilerGeneratedAttribute)) && m.GetBaseDefinition().DeclaringType != typeof(object)
                )
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .ThenBy(m => m.GetParameters().Length)
                .ThenBy(TypeFormatter.FormatMethodSignature, StringComparer.Ordinal),
        ];
        if (methods.Length == 0)
        {
            return;
        }

        sb.Append("\n#### Methods\n\n");
        sb.Append("| Method | Signature | Description |\n");
        sb.Append("| --- | --- | --- |\n");
        foreach (MethodInfo method in methods)
        {
            string signature = TypeFormatter.FormatMethodSignature(method).Replace("|", "\\|", StringComparison.Ordinal);
            string description = docs.GetMethodSummary(method);
            sb.Append("| `").Append(method.Name).Append("` | `").Append(signature).Append("` | ").Append(description).Append(" |\n");
        }
    }

    private static bool IsInitOnly(MethodInfo setMethod) =>
        setMethod.ReturnParameter.GetRequiredCustomModifiers().Any(t => t.FullName == "System.Runtime.CompilerServices.IsExternalInit");

    private static string WrapInlineCode(string text) => text.Contains('`') ? $"`` {text} ``" : $"`{text}`";

    private sealed record AssemblySpec(Assembly Assembly, string PackageName, Func<Type, bool>? Filter = null);
}
