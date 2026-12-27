using System.Globalization;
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
        PageSpec[] pageSpecs =
        [
            new(
                CoreApiPath,
                "Graft Core and test utilities API reference",
                [
                    "This page is generated from the compiled assemblies and XML documentation of `Graft.Core` (excluding `Graft.Core.Scenario` types) and `Graft.TestUtilities`. Types under `Graft.Core.Scenario` are documented in the [Scenario JSON reference](scenario-json.md).",
                ],
                [
                    new AssemblySpec(
                        typeof(GraftSession).Assembly,
                        "Graft.Core",
                        type => type.Namespace is null || !type.Namespace.StartsWith("Graft.Core.Scenario", StringComparison.Ordinal)
                    ),
                    new AssemblySpec(typeof(GraftAppFixture).Assembly, "Graft.TestUtilities"),
                ],
                []
            ),
            new(
                InstrumentationApiPath,
                "Instrumentation API reference",
                [
                    "This page is generated from the `GraftTest` builds and XML documentation of `Graft.Instrumentation`, `Graft.Instrumentation.Wpf`, and `Graft.Instrumentation.Analyzer`.",
                    "`Graft.Instrumentation` and `Graft.Instrumentation.Wpf` ship stripped assemblies in normal `Debug` and `Release` builds and swap in the `GRAFT_TEST` assemblies only when MSBuild sets `GraftTest` to `true` (or `Configuration` is `GraftTest`). See [Packages and MSBuild](packages-and-msbuild.md) for package layout, MSBuild properties, and analyzer rule `GRAFT001`.",
                ],
                [
                    new AssemblySpec(typeof(Agent).Assembly, "Graft.Instrumentation"),
                    new AssemblySpec(typeof(WpfGraft).Assembly, "Graft.Instrumentation.Wpf"),
                    new AssemblySpec(typeof(AgentStartRequiresGraftTestAnalyzer).Assembly, "Graft.Instrumentation.Analyzer"),
                ],
                []
            ),
            new(
                DocsAnnotationApiPath,
                "Docs annotation API reference",
                ["This page is generated from the compiled assemblies and XML documentation of `Graft.Docs` and `Graft.Docs.Skia`."],
                [
                    new AssemblySpec(typeof(AnnotatedScreenshot).Assembly, "Graft.Docs"),
                    new AssemblySpec(typeof(SkiaAnnotationRenderer).Assembly, "Graft.Docs.Skia"),
                ],
                [
                    "## Redaction security boundary",
                    "SVG output from `ToSvg` and `SaveSvgAsync` provides visual masking only because the underlying PNG pixels remain intact inside the linked image or embedded data URI. Use [`SkiaAnnotationRenderer`](#skiaannotationrenderer) (`Graft.Docs.Skia`) via `RenderBakedPng` or `SaveBakedPngAsync` whenever sensitive pixels must be permanently removed before distribution. See [Determinism, diagnostics, and visual annotations](../explanation/determinism-diagnostics-and-visual-annotations.md) for the architectural overview.",
                ]
            ),
            new(
                ProtocolAndErrorCodesPath,
                "Protocol and error codes",
                [
                    "This page is generated from the compiled assembly and XML documentation of `Graft.Protocol` (`ProtocolVersion.Current` = `1`).",
                    "`Graft.Protocol` defines the shared wire contract between controllers (`Graft.Core`) and in-process agents (`Graft.Instrumentation` and `Graft.Instrumentation.Wpf`) over a same-user Windows named pipe using length-prefixed UTF-8 JSON frames. See [Packages and MSBuild](packages-and-msbuild.md) for package versions and environment setup.",
                ],
                [new AssemblySpec(typeof(ProtocolMethods).Assembly, "Graft.Protocol")],
                []
            ),
        ];

        var preparedPages = new List<(PageSpec Spec, List<NamespaceGroup> Groups)>();
        var allAssemblies = new List<Assembly>();
        foreach (PageSpec pageSpec in pageSpecs)
        {
            var groups = new List<NamespaceGroup>();
            foreach (AssemblySpec spec in pageSpec.Assemblies)
            {
                allAssemblies.Add(spec.Assembly);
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
                    groups.Add(new NamespaceGroup(spec.PackageName, spec.Assembly, group.Key, types));
                }
            }

            preparedPages.Add((pageSpec, groups));
        }

        var links = new TypeLinkCatalog(preparedPages.Select(p => (p.Spec.RelativePath, p.Groups.SelectMany(g => g.Types))));
        var docs = new XmlDocCatalog(allAssemblies, links);
        var nullability = new NullabilityInfoContext();

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((PageSpec spec, List<NamespaceGroup> groups) in preparedPages)
        {
            result[spec.RelativePath] = RenderPage(spec, groups, docs, links, nullability);
        }

        return result;
    }

    private static string RenderPage(
        PageSpec spec,
        IReadOnlyList<NamespaceGroup> groups,
        XmlDocCatalog docs,
        TypeLinkCatalog links,
        NullabilityInfoContext nullability
    )
    {
        var sb = new StringBuilder();
        sb.Append("<!-- Generated by tools/Graft.ApiDocGenerator. Do not edit manually. -->\n\n");
        sb.Append("# ").Append(spec.Title).Append('\n');

        foreach (string paragraph in spec.IntroParagraphs)
        {
            sb.Append('\n').Append(paragraph).Append('\n');
        }

        sb.Append("\n## Namespaces\n\n");
        sb.Append("| Namespace | Package | Types |\n");
        sb.Append("| --- | --- | --- |\n");
        foreach (NamespaceGroup group in groups)
        {
            string headingText = group.Namespace.Length == 0 ? group.PackageName : group.Namespace;
            string nsAnchor = TypeLinkCatalog.Slugify(headingText);
            string nsDisplay = group.Namespace.Length == 0 ? "(global)" : $"[`{group.Namespace}`](#{nsAnchor})";
            sb.Append("| ").Append(nsDisplay).Append(" | `").Append(group.PackageName).Append("` | ").Append(group.Types.Count).Append(" |\n");
        }

        foreach (NamespaceGroup group in groups)
        {
            string nsHeading = group.Namespace.Length == 0 ? group.PackageName : $"`{group.Namespace}`";
            sb.Append("\n## ").Append(nsHeading).Append("\n\n");
            sb.Append("| Type | Kind | Summary |\n");
            sb.Append("| --- | --- | --- |\n");
            foreach (Type type in group.Types)
            {
                string shortName = TypeFormatter.ShortName(type);
                string kind = TypeFormatter.TypeKind(type);
                string summary = docs.GetTypeDoc(type, spec.RelativePath).SummaryInline;
                string typeLink = links.FormatTypeBadge(type, nullability: null, spec.RelativePath);
                if (type.IsGenericTypeDefinition)
                {
                    typeLink = links.TryGetTarget(type, out TypeLinkCatalog.TypeTarget target)
                        ? $"[`{shortName}`]({links.FormatHref(target, spec.RelativePath)})"
                        : $"`{shortName}`";
                }

                sb.Append("| ").Append(typeLink).Append(" | `").Append(kind).Append("` | ").Append(summary).Append(" |\n");
            }

            foreach (Type type in group.Types)
            {
                sb.Append("\n---\n");
                RenderType(sb, spec.RelativePath, group.Assembly, type, docs, links, nullability);
            }
        }

        if (spec.FooterParagraphs.Count > 0)
        {
            sb.Append("\n---\n");
            foreach (string line in spec.FooterParagraphs)
            {
                sb.Append('\n').Append(line).Append('\n');
            }
        }

        return sb.ToString();
    }

    private static void RenderType(
        StringBuilder sb,
        string currentPage,
        Assembly assembly,
        Type type,
        XmlDocCatalog docs,
        TypeLinkCatalog links,
        NullabilityInfoContext nullability
    )
    {
        string shortName = TypeFormatter.ShortName(type);
        XmlDocCatalog.DocEntry typeDoc = docs.GetTypeDoc(type, currentPage);
        string assemblyFile = (assembly.GetName().Name ?? string.Empty) + ".dll";

        sb.Append("\n### `").Append(shortName).Append("`\n\n");

        var meta = new List<string>();
        if (!string.IsNullOrEmpty(type.Namespace))
        {
            meta.Add($"**Namespace:** `{type.Namespace}`");
        }

        meta.Add($"**Assembly:** `{assemblyFile}`");

        Type? baseType = TypeFormatter.GetMeaningfulBaseType(type);
        if (baseType is not null)
        {
            meta.Add($"**Inherits:** {links.FormatTypeBadge(baseType, nullability: null, currentPage)}");
        }

        Type[] directInterfaces = TypeFormatter.GetDirectInterfaces(type);
        if (directInterfaces.Length > 0)
        {
            string ifaceList = string.Join(", ", directInterfaces.Select(i => links.FormatTypeBadge(i, nullability: null, currentPage)));
            meta.Add($"**Implements:** {ifaceList}");
        }

        sb.Append(string.Join(" · ", meta)).Append('\n');

        if (typeDoc.SummaryBlock.Length > 0)
        {
            sb.Append('\n').Append(typeDoc.SummaryBlock).Append('\n');
        }

        sb.Append("\n```csharp\n").Append(TypeFormatter.FormatTypeDeclaration(type, nullability)).Append("\n```\n");

        RenderTypeParameters(sb, typeDoc.TypeParams);

        if (typeDoc.RemarksBlock.Length > 0)
        {
            sb.Append("\n**Remarks**\n\n").Append(typeDoc.RemarksBlock).Append('\n');
        }

        if (type.IsEnum)
        {
            RenderEnumMembers(sb, currentPage, type, docs);
            return;
        }

        RenderConstantsAndFields(sb, currentPage, type, docs, links, nullability);
        RenderConstructors(sb, currentPage, type, docs, links, nullability);
        RenderProperties(sb, currentPage, type, docs, links, nullability);
        RenderMethods(sb, currentPage, type, docs, links, nullability);
    }

    private static void RenderEnumMembers(StringBuilder sb, string currentPage, Type type, XmlDocCatalog docs)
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
            string value = Convert.ToString(field.GetRawConstantValue(), CultureInfo.InvariantCulture) ?? string.Empty;
            XmlDocCatalog.DocEntry doc = docs.GetFieldDoc(field, currentPage);
            string description = CombineTableDescription(doc);
            sb.Append("| `").Append(field.Name).Append("` | `").Append(value).Append("` | ").Append(description).Append(" |\n");
        }
    }

    private static void RenderConstantsAndFields(
        StringBuilder sb,
        string currentPage,
        Type type,
        XmlDocCatalog docs,
        TypeLinkCatalog links,
        NullabilityInfoContext nullability
    )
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
                field.IsLiteral ? "`const` "
                : field.IsStatic && field.IsInitOnly ? "`static readonly` "
                : field.IsStatic ? "`static` "
                : field.IsInitOnly ? "`readonly` "
                : string.Empty;
            string typeCell = kindPrefix + links.FormatTypeBadge(field.FieldType, TypeFormatter.SafeCreate(nullability, field), currentPage);
            string valueCell = string.Empty;
            if (field.IsLiteral)
            {
                object? raw = field.GetRawConstantValue();
                string formatted = raw switch
                {
                    string s => s.Replace("|", "\\|", StringComparison.Ordinal),
                    null => "null",
                    bool b => b ? "true" : "false",
                    _ => Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty,
                };
                valueCell = TypeLinkCatalog.WrapInlineCode(formatted);
            }

            XmlDocCatalog.DocEntry doc = docs.GetFieldDoc(field, currentPage);
            sb.Append("| `")
                .Append(field.Name)
                .Append("` | ")
                .Append(typeCell)
                .Append(" | ")
                .Append(valueCell)
                .Append(" | ")
                .Append(CombineTableDescription(doc))
                .Append(" |\n");
        }
    }

    private static void RenderConstructors(
        StringBuilder sb,
        string currentPage,
        Type type,
        XmlDocCatalog docs,
        TypeLinkCatalog links,
        NullabilityInfoContext nullability
    )
    {
        ConstructorInfo[] allCtors =
        [
            .. type.GetConstructors(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .OrderBy(c => c.GetParameters().Length)
                .ThenBy(c => TypeFormatter.FormatConstructorDeclaration(c, nullability), StringComparer.Ordinal),
        ];
        if (allCtors.Length == 0)
        {
            return;
        }

        // Skip a lone parameterless compiler-synthesized constructor when it has no XML doc summary.
        var rendered = new List<(ConstructorInfo Ctor, XmlDocCatalog.DocEntry Doc)>();
        foreach (ConstructorInfo ctor in allCtors)
        {
            XmlDocCatalog.DocEntry doc = docs.GetConstructorDoc(ctor, currentPage);
            if (
                allCtors.Length == 1
                && ctor.GetParameters().Length == 0
                && doc.SummaryInline.StartsWith("Initializes a new instance of ", StringComparison.Ordinal)
            )
            {
                continue;
            }

            rendered.Add((ctor, doc));
        }

        if (rendered.Count == 0)
        {
            return;
        }

        sb.Append("\n#### Constructors\n");
        string shortName = TypeFormatter.ShortName(type);
        bool multiple = rendered.Count > 1;
        foreach ((ConstructorInfo ctor, XmlDocCatalog.DocEntry doc) in rendered)
        {
            string headingSuffix = multiple ? $" ({TypeFormatter.FormatShortParameterTypes(ctor)})" : string.Empty;
            sb.Append("\n##### `").Append(shortName).Append('`').Append(headingSuffix).Append('\n');

            if (doc.SummaryBlock.Length > 0)
            {
                sb.Append('\n').Append(doc.SummaryBlock).Append('\n');
            }

            sb.Append("\n```csharp\n").Append(TypeFormatter.FormatConstructorDeclaration(ctor, nullability)).Append("\n```\n");

            RenderParameters(sb, currentPage, ctor.GetParameters(), doc.Params, links, nullability);
            RenderExceptions(sb, currentPage, doc.Exceptions, links);

            if (doc.RemarksBlock.Length > 0)
            {
                sb.Append("\n**Remarks**\n\n").Append(doc.RemarksBlock).Append('\n');
            }
        }
    }

    private static void RenderProperties(
        StringBuilder sb,
        string currentPage,
        Type type,
        XmlDocCatalog docs,
        TypeLinkCatalog links,
        NullabilityInfoContext nullability
    )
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
            ParameterInfo[] indexParams = property.GetIndexParameters();
            string propLabel =
                indexParams.Length > 0
                    ? $"this[{string.Join(", ", indexParams.Select(p => TypeFormatter.FormatType(p.ParameterType, TypeFormatter.SafeCreate(nullability, p))))}]"
                    : property.Name;
            string typeCell = links.FormatTypeBadge(property.PropertyType, TypeFormatter.SafeCreate(nullability, property), currentPage);

            var accessParts = new List<string>();
            if (property.GetMethod?.IsStatic == true || property.SetMethod?.IsStatic == true)
            {
                accessParts.Add("static");
            }

            if (TypeFormatter.IsRequiredProperty(property))
            {
                accessParts.Add("required");
            }

            if (property.GetMethod?.IsPublic == true)
            {
                accessParts.Add("get");
            }

            if (property.SetMethod?.IsPublic == true)
            {
                accessParts.Add(TypeFormatter.IsInitOnly(property.SetMethod) ? "init" : "set");
            }

            XmlDocCatalog.DocEntry doc = docs.GetPropertyDoc(property, currentPage);
            string description = CombinePropertyDescription(currentPage, doc, links);
            sb.Append("| `")
                .Append(propLabel)
                .Append("` | ")
                .Append(typeCell)
                .Append(" | ")
                .Append(string.Join("; ", accessParts))
                .Append(" | ")
                .Append(description)
                .Append(" |\n");
        }
    }

    private static void RenderMethods(
        StringBuilder sb,
        string currentPage,
        Type type,
        XmlDocCatalog docs,
        TypeLinkCatalog links,
        NullabilityInfoContext nullability
    )
    {
        MethodInfo[] methods =
        [
            .. type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m =>
                    !m.IsSpecialName && !m.IsDefined(typeof(CompilerGeneratedAttribute)) && m.GetBaseDefinition().DeclaringType != typeof(object)
                )
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .ThenBy(m => m.GetParameters().Length)
                .ThenBy(m => TypeFormatter.FormatMethodDeclaration(m, nullability), StringComparer.Ordinal),
        ];
        if (methods.Length == 0)
        {
            return;
        }

        Dictionary<string, int> overloadCounts = methods
            .GroupBy(m => m.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        sb.Append("\n#### Methods\n");
        foreach (MethodInfo method in methods)
        {
            XmlDocCatalog.DocEntry doc = docs.GetMethodDoc(method, currentPage);
            bool hasOverloads = overloadCounts[method.Name] > 1;
            string paramSuffix = hasOverloads ? $" ({TypeFormatter.FormatShortParameterTypes(method)})" : string.Empty;
            sb.Append("\n##### `").Append(method.Name).Append('`').Append(paramSuffix).Append('\n');

            if (doc.SummaryBlock.Length > 0)
            {
                sb.Append('\n').Append(doc.SummaryBlock).Append('\n');
            }

            sb.Append("\n```csharp\n").Append(TypeFormatter.FormatMethodDeclaration(method, nullability)).Append("\n```\n");

            RenderTypeParameters(sb, doc.TypeParams);
            RenderParameters(sb, currentPage, method.GetParameters(), doc.Params, links, nullability);

            if (method.ReturnType != typeof(void) || doc.Returns.Length > 0)
            {
                string returnBadge = links.FormatTypeBadge(
                    method.ReturnType,
                    TypeFormatter.SafeCreate(nullability, method.ReturnParameter),
                    currentPage
                );
                sb.Append("\n**Returns**\n\n").Append(returnBadge);
                if (doc.Returns.Length > 0)
                {
                    sb.Append(" — ").Append(doc.Returns);
                }

                sb.Append('\n');
            }

            RenderExceptions(sb, currentPage, doc.Exceptions, links);

            if (doc.RemarksBlock.Length > 0)
            {
                sb.Append("\n**Remarks**\n\n").Append(doc.RemarksBlock).Append('\n');
            }
        }
    }

    private static void RenderTypeParameters(StringBuilder sb, IReadOnlyList<(string Name, string Description)> typeParams)
    {
        if (typeParams.Count == 0)
        {
            return;
        }

        sb.Append("\n**Type parameters**\n\n");
        sb.Append("| Name | Description |\n");
        sb.Append("| --- | --- |\n");
        foreach ((string name, string description) in typeParams)
        {
            sb.Append("| `").Append(name).Append("` | ").Append(description).Append(" |\n");
        }
    }

    private static void RenderParameters(
        StringBuilder sb,
        string currentPage,
        ParameterInfo[] parameters,
        IReadOnlyDictionary<string, string> paramDocs,
        TypeLinkCatalog links,
        NullabilityInfoContext nullability
    )
    {
        if (parameters.Length == 0)
        {
            return;
        }

        sb.Append("\n**Parameters**\n\n");
        sb.Append("| Name | Type | Description |\n");
        sb.Append("| --- | --- | --- |\n");
        foreach (ParameterInfo parameter in parameters)
        {
            string name = parameter.Name ?? "arg";
            string typeCell = links.FormatTypeBadge(parameter.ParameterType, TypeFormatter.SafeCreate(nullability, parameter), currentPage);
            paramDocs.TryGetValue(name, out string? description);
            sb.Append("| `").Append(name).Append("` | ").Append(typeCell).Append(" | ").Append(description ?? string.Empty).Append(" |\n");
        }
    }

    private static void RenderExceptions(
        StringBuilder sb,
        string currentPage,
        IReadOnlyList<(string Cref, string Condition)> exceptions,
        TypeLinkCatalog links
    )
    {
        if (exceptions.Count == 0)
        {
            return;
        }

        sb.Append("\n**Exceptions**\n\n");
        sb.Append("| Exception | Condition |\n");
        sb.Append("| --- | --- |\n");
        foreach ((string cref, string condition) in exceptions)
        {
            string exceptionCell = cref.Length > 0 ? links.FormatCrefLink(cref, customLabel: null, currentPage) : string.Empty;
            sb.Append("| ").Append(exceptionCell).Append(" | ").Append(condition).Append(" |\n");
        }
    }

    private static string CombineTableDescription(XmlDocCatalog.DocEntry doc)
    {
        if (doc.RemarksInline.Length == 0)
        {
            return doc.SummaryInline;
        }

        if (doc.SummaryInline.Length == 0)
        {
            return doc.RemarksInline;
        }

        return $"{doc.SummaryInline}<br />**Remarks:** {doc.RemarksInline}";
    }

    private static string CombinePropertyDescription(string currentPage, XmlDocCatalog.DocEntry doc, TypeLinkCatalog links)
    {
        var parts = new List<string>();
        if (doc.SummaryInline.Length > 0)
        {
            parts.Add(doc.SummaryInline);
        }

        if (doc.ValueInline.Length > 0)
        {
            parts.Add($"**Value:** {doc.ValueInline}");
        }

        if (doc.RemarksInline.Length > 0)
        {
            parts.Add($"**Remarks:** {doc.RemarksInline}");
        }

        if (doc.Exceptions.Count > 0)
        {
            string exText = string.Join(
                "; ",
                doc.Exceptions.Select(ex =>
                {
                    string exLink = ex.Cref.Length > 0 ? links.FormatCrefLink(ex.Cref, customLabel: null, currentPage) : string.Empty;
                    return ex.Condition.Length > 0 ? $"{exLink}: {ex.Condition}" : exLink;
                })
            );
            parts.Add($"**Exceptions:** {exText}");
        }

        return string.Join("<br />", parts);
    }

    private sealed record AssemblySpec(Assembly Assembly, string PackageName, Func<Type, bool>? Filter = null);

    private sealed record PageSpec(
        string RelativePath,
        string Title,
        IReadOnlyList<string> IntroParagraphs,
        IReadOnlyList<AssemblySpec> Assemblies,
        IReadOnlyList<string> FooterParagraphs
    );

    private sealed record NamespaceGroup(string PackageName, Assembly Assembly, string Namespace, List<Type> Types);
}
