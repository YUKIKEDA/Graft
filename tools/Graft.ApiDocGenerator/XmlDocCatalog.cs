using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Graft.ApiDocGenerator;

internal sealed partial class XmlDocCatalog
{
    private readonly Dictionary<string, XElement> _members = new(StringComparer.Ordinal);
    private readonly TypeLinkCatalog _links;

    public XmlDocCatalog(IEnumerable<Assembly> assemblies, TypeLinkCatalog links)
    {
        _links = links;
        foreach (Assembly assembly in assemblies.Distinct())
        {
            string assemblyName = assembly.GetName().Name ?? string.Empty;
            string? xmlPath = FindXmlPath(assembly, assemblyName);
            if (xmlPath is null)
            {
                throw new FileNotFoundException($"Could not locate XML documentation file '{assemblyName}.xml' for assembly '{assembly.FullName}'.");
            }

            XDocument document = XDocument.Load(xmlPath);
            foreach (XElement member in document.Descendants("member"))
            {
                string? name = (string?)member.Attribute("name");
                if (!string.IsNullOrEmpty(name))
                {
                    _members[name] = member;
                }
            }
        }
    }

    public DocEntry GetTypeDoc(Type type, string currentPage) => BuildEntry($"T:{TypeLinkCatalog.GetXmlTypeName(type)}", currentPage, fallback: null);

    public DocEntry GetFieldDoc(FieldInfo field, string currentPage) =>
        BuildEntry($"F:{TypeLinkCatalog.GetXmlTypeName(field.DeclaringType!)}.{field.Name}", currentPage, fallback: null);

    public DocEntry GetPropertyDoc(PropertyInfo property, string currentPage)
    {
        string id = GetPropertyXmlId(property);
        XElement? element = ResolvePropertyElement(property, id);
        DocEntry entry = element is null ? DocEntry.Empty : ExtractEntry(element, currentPage);

        if (entry.SummaryInline.Length == 0 && property.DeclaringType is not null)
        {
            DocEntry? recordParamFallback = TryGetRecordPropertyFallback(property, currentPage);
            if (recordParamFallback is not null)
            {
                return Merge(entry, recordParamFallback);
            }

            DocEntry? externalFallback = TryGetExternalPropertyFallback(property);
            if (externalFallback is not null)
            {
                return Merge(entry, externalFallback);
            }
        }

        return entry;
    }

    public DocEntry GetConstructorDoc(ConstructorInfo ctor, string currentPage)
    {
        string id = GetConstructorXmlId(ctor);
        XElement? element = GetMember(id);
        DocEntry entry = element is null ? DocEntry.Empty : ExtractEntry(element, currentPage);

        if (entry.SummaryInline.Length == 0 && ctor.DeclaringType is not null && ctor.GetParameters().Length == 0)
        {
            return Merge(
                entry,
                new DocEntry(
                    $"Initializes a new instance of {TypeLinkCatalog.WrapInlineCode(TypeFormatter.ShortName(ctor.DeclaringType))}.",
                    $"Initializes a new instance of {TypeLinkCatalog.WrapInlineCode(TypeFormatter.ShortName(ctor.DeclaringType))}.",
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    [],
                    new(StringComparer.Ordinal),
                    string.Empty,
                    []
                )
            );
        }

        return entry;
    }

    public DocEntry GetMethodDoc(MethodInfo method, string currentPage)
    {
        string id = GetMethodXmlId(method);
        DocEntry entry = ResolveMethodDoc(method, id, currentPage, visited: new HashSet<string>(StringComparer.Ordinal));

        if (method.DeclaringType is not null && entry.SummaryInline.Length == 0)
        {
            DocEntry? synthesizedFallback = TryGetSynthesizedOrExternalMethodFallback(method, currentPage);
            if (synthesizedFallback is not null)
            {
                return Merge(entry, synthesizedFallback);
            }
        }

        return entry;
    }

    private DocEntry ResolveMethodDoc(MethodInfo method, string id, string currentPage, HashSet<string> visited)
    {
        if (!visited.Add(id))
        {
            return DocEntry.Empty;
        }

        XElement? element = GetMember(id);
        DocEntry own = DocEntry.Empty;
        bool hasInheritDoc = false;
        string? inheritCref = null;

        if (element is not null)
        {
            XElement? inherit = element.Element("inheritdoc");
            if (inherit is not null)
            {
                hasInheritDoc = true;
                inheritCref = (string?)inherit.Attribute("cref");
            }

            own = ExtractEntry(element, currentPage);
        }

        bool needsInheritance = hasInheritDoc || element is null;
        if (!needsInheritance)
        {
            return own;
        }

        if (!string.IsNullOrEmpty(inheritCref))
        {
            XElement? explicitTarget = GetMember(inheritCref);
            if (explicitTarget is not null)
            {
                own = Merge(own, ExtractEntry(explicitTarget, currentPage));
                if (own.SummaryInline.Length > 0)
                {
                    return own;
                }
            }
        }

        // Walk overridden base method.
        if (method.IsVirtual)
        {
            MethodInfo baseDef = method.GetBaseDefinition();
            if (baseDef != method && baseDef.DeclaringType != typeof(object))
            {
                DocEntry baseDoc = ResolveMethodDoc(baseDef, GetMethodXmlId(baseDef), currentPage, visited);
                own = Merge(own, baseDoc);
                if (own.SummaryInline.Length > 0 && !hasInheritDoc)
                {
                    return own;
                }
            }
        }

        // Walk implemented interfaces via interface map.
        Type? declaring = method.DeclaringType;
        if (declaring is not null && !declaring.IsInterface)
        {
            foreach (Type iface in declaring.GetInterfaces())
            {
                InterfaceMapping map;
                try
                {
                    map = declaring.GetInterfaceMap(iface);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                for (int i = 0; i < map.TargetMethods.Length; i++)
                {
                    if (map.TargetMethods[i] == method)
                    {
                        MethodInfo ifaceMethod = map.InterfaceMethods[i];
                        DocEntry ifaceDoc = ResolveMethodDoc(ifaceMethod, GetMethodXmlId(ifaceMethod), currentPage, visited);
                        own = Merge(own, ifaceDoc);
                        break;
                    }
                }
            }
        }

        return own;
    }

    private XElement? ResolvePropertyElement(PropertyInfo property, string id)
    {
        XElement? element = GetMember(id);
        if (element is not null && element.Element("inheritdoc") is null)
        {
            return element;
        }

        string? inheritCref = (string?)element?.Element("inheritdoc")?.Attribute("cref");
        if (!string.IsNullOrEmpty(inheritCref))
        {
            XElement? target = GetMember(inheritCref);
            if (target is not null)
            {
                return target;
            }
        }

        Type? declaring = property.DeclaringType;
        if (declaring is null)
        {
            return element;
        }

        for (Type? baseType = declaring.BaseType; baseType is not null && baseType != typeof(object); baseType = baseType.BaseType)
        {
            PropertyInfo? baseProp = baseType.GetProperty(property.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (baseProp is not null)
            {
                XElement? baseElement = GetMember(GetPropertyXmlId(baseProp));
                if (baseElement is not null && baseElement.Element("inheritdoc") is null)
                {
                    return baseElement;
                }
            }
        }

        foreach (Type iface in declaring.GetInterfaces())
        {
            PropertyInfo? ifaceProp = iface.GetProperty(property.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (ifaceProp is not null)
            {
                XElement? ifaceElement = GetMember(GetPropertyXmlId(ifaceProp));
                if (ifaceElement is not null && ifaceElement.Element("inheritdoc") is null)
                {
                    return ifaceElement;
                }
            }
        }

        return element;
    }

    private DocEntry? TryGetRecordPropertyFallback(PropertyInfo property, string currentPage)
    {
        Type declaring = property.DeclaringType!;
        if (!TypeFormatter.IsRecordClass(declaring) && !TypeFormatter.IsRecordStruct(declaring))
        {
            return null;
        }

        foreach (ConstructorInfo ctor in declaring.GetConstructors(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            XElement? ctorElement = GetMember(GetConstructorXmlId(ctor));
            if (ctorElement is null)
            {
                continue;
            }

            XElement? param = ctorElement
                .Elements("param")
                .FirstOrDefault(p => string.Equals((string?)p.Attribute("name"), property.Name, StringComparison.OrdinalIgnoreCase));
            if (param is not null)
            {
                string block = RenderBlock(param.Nodes(), currentPage);
                string inline = NormalizeTableCell(block);
                if (inline.Length > 0)
                {
                    return new DocEntry(block, inline, string.Empty, string.Empty, string.Empty, [], new(StringComparer.Ordinal), string.Empty, []);
                }
            }
        }

        return null;
    }

    private static DocEntry? TryGetExternalPropertyFallback(PropertyInfo property)
    {
        if (property.DeclaringType?.BaseType == typeof(TimeProvider) && property.Name == "TimestampFrequency")
        {
            const string text = "Gets the frequency of timestamps returned by `GetTimestamp`.";
            return new DocEntry(text, text, string.Empty, string.Empty, string.Empty, [], new(StringComparer.Ordinal), string.Empty, []);
        }

        if (property.DeclaringType?.BaseType?.Name == "DiagnosticAnalyzer" && property.Name == "SupportedDiagnostics")
        {
            const string text = "Gets the set of diagnostic descriptors that this analyzer can report.";
            return new DocEntry(text, text, string.Empty, string.Empty, string.Empty, [], new(StringComparer.Ordinal), string.Empty, []);
        }

        return null;
    }

    private DocEntry? TryGetSynthesizedOrExternalMethodFallback(MethodInfo method, string currentPage)
    {
        string name = method.Name;
        Type declaring = method.DeclaringType!;
        ParameterInfo[] parameters = method.GetParameters();

        if (name == "Dispose" && parameters.Length == 0 && typeof(IDisposable).IsAssignableFrom(declaring))
        {
            const string text = "Releases resources owned by this instance.";
            return SimpleMethodDoc(text, returns: string.Empty);
        }

        if (name == "DisposeAsync" && parameters.Length == 0 && method.ReturnType == typeof(ValueTask))
        {
            return SimpleMethodDoc(
                "Asynchronously releases resources owned by this instance.",
                "A task that represents the asynchronous dispose operation."
            );
        }

        if (name == "InitializeAsync" && parameters.Length == 0 && declaring.GetInterfaces().Any(i => i.Name == "IAsyncLifetime"))
        {
            return SimpleMethodDoc(
                "Initializes the fixture before tests in the collection run.",
                "A task that completes when initialization finishes."
            );
        }

        if (name == "DisposeAsync" && parameters.Length == 0 && declaring.GetInterfaces().Any(i => i.Name == "IAsyncLifetime"))
        {
            return SimpleMethodDoc("Disposes the fixture after tests in the collection finish.", "A task that completes when cleanup finishes.");
        }

        if (declaring.BaseType == typeof(TimeProvider))
        {
            return name switch
            {
                "GetUtcNow" when parameters.Length == 0 => SimpleMethodDoc(
                    "Returns the current UTC date and time from this time provider.",
                    "The current UTC `DateTimeOffset`."
                ),
                "GetTimestamp" when parameters.Length == 0 => SimpleMethodDoc(
                    "Returns a high-frequency timestamp from this time provider.",
                    "A timestamp value measured in `TimestampFrequency` ticks per second."
                ),
                "CreateTimer" => new DocEntry(
                    "Creates a timer bound to this time provider's clock.",
                    "Creates a timer bound to this time provider's clock.",
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    [],
                    new(StringComparer.Ordinal)
                    {
                        ["callback"] = "Delegate invoked when the timer fires.",
                        ["state"] = "Optional state object passed to `callback`.",
                        ["dueTime"] = "Delay before the first invocation, or `Timeout.InfiniteTimeSpan` to disable.",
                        ["period"] = "Interval between subsequent invocations, or `Timeout.InfiniteTimeSpan` for a one-shot timer.",
                    },
                    "An `ITimer` instance managed by this time provider.",
                    []
                ),
                _ => null,
            };
        }

        if (declaring.BaseType?.Name == "DiagnosticAnalyzer" && name == "Initialize" && parameters.Length == 1)
        {
            return new DocEntry(
                "Registers analyzer actions in the analysis context.",
                "Registers analyzer actions in the analysis context.",
                string.Empty,
                string.Empty,
                string.Empty,
                [],
                new(StringComparer.Ordinal) { [parameters[0].Name ?? "context"] = "Roslyn analysis context used to register callbacks." },
                string.Empty,
                []
            );
        }

        if (TypeFormatter.IsRecordClass(declaring) || TypeFormatter.IsRecordStruct(declaring))
        {
            if (name == "Equals" && parameters.Length == 1 && parameters[0].ParameterType == declaring)
            {
                string paramName = parameters[0].Name ?? "other";
                return new DocEntry(
                    $"Determines whether this instance has the same values as `{paramName}`.",
                    $"Determines whether this instance has the same values as `{paramName}`.",
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    [],
                    new(StringComparer.Ordinal) { [paramName] = $"The other `{TypeFormatter.ShortName(declaring)}` instance to compare." },
                    "`true` when all values are equal; otherwise `false`.",
                    []
                );
            }

            if (name == "Deconstruct" && parameters.Length > 0 && parameters.All(p => p.IsOut))
            {
                var paramDocs = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (ParameterInfo p in parameters)
                {
                    string pName = p.Name ?? "value";
                    PropertyInfo? prop = declaring.GetProperty(pName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    string propSummary = prop is not null ? GetPropertyDoc(prop, currentPage).SummaryInline : string.Empty;
                    paramDocs[pName] = propSummary.Length > 0 ? propSummary : $"Receives the `{prop?.Name ?? pName}` value.";
                }

                return new DocEntry(
                    "Deconstructs this record into its positional component values.",
                    "Deconstructs this record into its positional component values.",
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    [],
                    paramDocs,
                    string.Empty,
                    []
                );
            }
        }

        return null;
    }

    private static DocEntry SimpleMethodDoc(string summary, string returns) =>
        new(summary, summary, string.Empty, string.Empty, string.Empty, [], new(StringComparer.Ordinal), returns, []);

    private DocEntry BuildEntry(string id, string currentPage, DocEntry? fallback)
    {
        XElement? element = GetMember(id);
        if (element is null)
        {
            return fallback ?? DocEntry.Empty;
        }

        return ExtractEntry(element, currentPage);
    }

    private DocEntry ExtractEntry(XElement member, string currentPage)
    {
        string summaryBlock = string.Empty;
        XElement? summaryEl = member.Element("summary");
        if (summaryEl is not null)
        {
            summaryBlock = RenderBlock(summaryEl.Nodes(), currentPage);
        }

        string remarksBlock = string.Empty;
        XElement? remarksEl = member.Element("remarks");
        if (remarksEl is not null)
        {
            remarksBlock = RenderBlock(remarksEl.Nodes(), currentPage);
        }

        string valueInline = string.Empty;
        XElement? valueEl = member.Element("value");
        if (valueEl is not null)
        {
            valueInline = NormalizeTableCell(RenderBlock(valueEl.Nodes(), currentPage));
        }

        var typeParams = new List<(string Name, string Description)>();
        foreach (XElement tp in member.Elements("typeparam"))
        {
            string? name = (string?)tp.Attribute("name");
            if (!string.IsNullOrEmpty(name))
            {
                typeParams.Add((name, NormalizeTableCell(RenderBlock(tp.Nodes(), currentPage))));
            }
        }

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (XElement param in member.Elements("param"))
        {
            string? name = (string?)param.Attribute("name");
            if (!string.IsNullOrEmpty(name))
            {
                parameters[name] = NormalizeTableCell(RenderBlock(param.Nodes(), currentPage));
            }
        }

        string returns = string.Empty;
        XElement? returnsEl = member.Element("returns");
        if (returnsEl is not null)
        {
            returns = NormalizeTableCell(RenderBlock(returnsEl.Nodes(), currentPage));
        }

        var exceptions = new List<(string Cref, string Condition)>();
        foreach (XElement ex in member.Elements("exception"))
        {
            string cref = (string?)ex.Attribute("cref") ?? string.Empty;
            string condition = NormalizeTableCell(RenderBlock(ex.Nodes(), currentPage));
            if (cref.Length > 0 || condition.Length > 0)
            {
                exceptions.Add((cref, condition));
            }
        }

        return new DocEntry(
            summaryBlock,
            NormalizeTableCell(summaryBlock),
            remarksBlock,
            NormalizeTableCell(remarksBlock),
            valueInline,
            typeParams,
            parameters,
            returns,
            exceptions
        );
    }

    private static DocEntry Merge(DocEntry primary, DocEntry fallback)
    {
        var typeParams = primary.TypeParams.Count > 0 ? primary.TypeParams : fallback.TypeParams;
        var parameters = new Dictionary<string, string>(fallback.Params, StringComparer.Ordinal);
        foreach ((string name, string desc) in primary.Params)
        {
            if (desc.Length > 0 || !parameters.ContainsKey(name))
            {
                parameters[name] = desc;
            }
        }

        var exceptions = primary.Exceptions.Count > 0 ? primary.Exceptions : fallback.Exceptions;
        return new DocEntry(
            primary.SummaryBlock.Length > 0 ? primary.SummaryBlock : fallback.SummaryBlock,
            primary.SummaryInline.Length > 0 ? primary.SummaryInline : fallback.SummaryInline,
            primary.RemarksBlock.Length > 0 ? primary.RemarksBlock : fallback.RemarksBlock,
            primary.RemarksInline.Length > 0 ? primary.RemarksInline : fallback.RemarksInline,
            primary.ValueInline.Length > 0 ? primary.ValueInline : fallback.ValueInline,
            typeParams,
            parameters,
            primary.Returns.Length > 0 ? primary.Returns : fallback.Returns,
            exceptions
        );
    }

    private string RenderBlock(IEnumerable<XNode> nodes, string currentPage)
    {
        var blocks = new List<string>();
        var current = new StringBuilder();

        void FlushCurrent()
        {
            string text = CollapseInlineWhitespace(current.ToString());
            current.Clear();
            if (text.Length > 0)
            {
                blocks.Add(text);
            }
        }

        foreach (XNode node in nodes)
        {
            if (node is XElement element && element.Name.LocalName == "para")
            {
                FlushCurrent();
                string nested = RenderBlock(element.Nodes(), currentPage);
                if (nested.Length > 0)
                {
                    blocks.Add(nested);
                }

                continue;
            }

            if (node is XElement listEl && listEl.Name.LocalName == "list")
            {
                FlushCurrent();
                string listType = (string?)listEl.Attribute("type") ?? "bullet";
                var items = new List<string>();
                int index = 1;
                foreach (XElement item in listEl.Elements("item"))
                {
                    XElement? term = item.Element("term");
                    XElement? description = item.Element("description");
                    string itemText;
                    if (term is not null && description is not null)
                    {
                        itemText =
                            $"**{RenderInlineNodes(term.Nodes(), currentPage).Trim()}**: {RenderInlineNodes(description.Nodes(), currentPage).Trim()}";
                    }
                    else
                    {
                        itemText = RenderInlineNodes(description?.Nodes() ?? item.Nodes(), currentPage).Trim();
                    }

                    itemText = CollapseInlineWhitespace(itemText);
                    if (itemText.Length > 0)
                    {
                        string marker = listType == "number" ? $"{index}." : "-";
                        items.Add($"{marker} {itemText}");
                        index++;
                    }
                }

                if (items.Count > 0)
                {
                    blocks.Add(string.Join('\n', items));
                }

                continue;
            }

            current.Append(RenderInlineNode(node, currentPage));
        }

        FlushCurrent();
        return string.Join("\n\n", blocks);
    }

    private string RenderInlineNodes(IEnumerable<XNode> nodes, string currentPage)
    {
        var sb = new StringBuilder();
        foreach (XNode node in nodes)
        {
            sb.Append(RenderInlineNode(node, currentPage));
        }

        return sb.ToString();
    }

    private string RenderInlineNode(XNode node, string currentPage) =>
        node switch
        {
            XText text => EscapePlainText(text.Value),
            XElement element => RenderInlineElement(element, currentPage),
            _ => string.Empty,
        };

    private string RenderInlineElement(XElement element, string currentPage)
    {
        return element.Name.LocalName switch
        {
            "c" => TypeLinkCatalog.WrapInlineCode(element.Value.Trim()),
            "code" => TypeLinkCatalog.WrapInlineCode(CollapseInlineWhitespace(element.Value)),
            "paramref" => TypeLinkCatalog.WrapInlineCode((string?)element.Attribute("name") ?? element.Value.Trim()),
            "typeparamref" => TypeLinkCatalog.WrapInlineCode((string?)element.Attribute("name") ?? element.Value.Trim()),
            "see" or "seealso" => RenderSee(element, currentPage),
            "em" or "i" => $"*{CollapseInlineWhitespace(RenderInlineNodes(element.Nodes(), currentPage))}*",
            "b" or "strong" => $"**{CollapseInlineWhitespace(RenderInlineNodes(element.Nodes(), currentPage))}**",
            "para" => " " + CollapseInlineWhitespace(RenderInlineNodes(element.Nodes(), currentPage)) + " ",
            _ => RenderInlineNodes(element.Nodes(), currentPage),
        };
    }

    private string RenderSee(XElement element, string currentPage)
    {
        string? langword = (string?)element.Attribute("langword");
        if (!string.IsNullOrEmpty(langword))
        {
            return TypeLinkCatalog.WrapInlineCode(langword);
        }

        string? href = (string?)element.Attribute("href");
        if (!string.IsNullOrEmpty(href))
        {
            string label = element.Value.Trim();
            return label.Length > 0 ? $"[{EscapePlainText(label)}]({href})" : href;
        }

        string? cref = (string?)element.Attribute("cref");
        string inner = element.Value.Trim();
        if (!string.IsNullOrEmpty(cref))
        {
            return _links.FormatCrefLink(cref, inner.Length > 0 ? inner : null, currentPage);
        }

        return inner.Length > 0 ? TypeLinkCatalog.WrapInlineCode(inner) : string.Empty;
    }

    private XElement? GetMember(string id) => _members.TryGetValue(id, out XElement? element) ? element : null;

    private static string GetPropertyXmlId(PropertyInfo property)
    {
        string id = $"P:{TypeLinkCatalog.GetXmlTypeName(property.DeclaringType!)}.{property.Name}";
        ParameterInfo[] indexParams = property.GetIndexParameters();
        if (indexParams.Length > 0)
        {
            id += $"({string.Join(",", indexParams.Select(p => FormatXmlTypeRef(p.ParameterType)))})";
        }

        return id;
    }

    private static string GetConstructorXmlId(ConstructorInfo ctor)
    {
        string id = $"M:{TypeLinkCatalog.GetXmlTypeName(ctor.DeclaringType!)}.#ctor";
        ParameterInfo[] parameters = ctor.GetParameters();
        if (parameters.Length > 0)
        {
            id += $"({string.Join(",", parameters.Select(p => FormatXmlTypeRef(p.ParameterType)))})";
        }

        return id;
    }

    private static string GetMethodXmlId(MethodInfo method)
    {
        string id = $"M:{TypeLinkCatalog.GetXmlTypeName(method.DeclaringType!)}.{method.Name}";
        if (method.IsGenericMethodDefinition)
        {
            id += $"``{method.GetGenericArguments().Length}";
        }

        ParameterInfo[] parameters = method.GetParameters();
        if (parameters.Length > 0)
        {
            id += $"({string.Join(",", parameters.Select(p => FormatXmlTypeRef(p.ParameterType)))})";
        }

        return id;
    }

    private static string FormatXmlTypeRef(Type type)
    {
        if (type.IsByRef)
        {
            return FormatXmlTypeRef(type.GetElementType()!) + "@";
        }

        if (type.IsPointer)
        {
            return FormatXmlTypeRef(type.GetElementType()!) + "*";
        }

        if (type.IsArray)
        {
            int rank = type.GetArrayRank();
            string suffix = rank == 1 ? "[]" : "[" + string.Join(",", Enumerable.Repeat("0:", rank)) + "]";
            return FormatXmlTypeRef(type.GetElementType()!) + suffix;
        }

        if (type.IsGenericParameter)
        {
            return type.DeclaringMethod is not null ? $"``{type.GenericParameterPosition}" : $"`{type.GenericParameterPosition}";
        }

        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            string fullName = (definition.FullName ?? definition.Name).Replace('+', '.');
            int tickIndex = fullName.IndexOf('`');
            if (tickIndex >= 0)
            {
                fullName = fullName[..tickIndex];
            }

            fullName = GenericAritySegment().Replace(fullName, string.Empty);
            string args = string.Join(",", type.GetGenericArguments().Select(FormatXmlTypeRef));
            return $"{fullName}{{{args}}}";
        }

        return (type.FullName ?? type.Name).Replace('+', '.');
    }

    private static string? FindXmlPath(Assembly assembly, string assemblyName)
    {
        string baseCandidate = Path.Combine(AppContext.BaseDirectory, assemblyName + ".xml");
        if (File.Exists(baseCandidate))
        {
            return baseCandidate;
        }

        if (!string.IsNullOrEmpty(assembly.Location))
        {
            string sibling = Path.ChangeExtension(assembly.Location, ".xml");
            if (File.Exists(sibling))
            {
                return sibling;
            }
        }

        return null;
    }

    private static string EscapePlainText(string text) =>
        text.Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    private static string CollapseInlineWhitespace(string text) => Whitespace().Replace(text, " ").Trim();

    private static string NormalizeTableCell(string text) => CollapseInlineWhitespace(text).Replace("|", "\\|", StringComparison.Ordinal);

    [GeneratedRegex(@"``?\d+")]
    private static partial Regex GenericAritySegment();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    internal sealed record DocEntry(
        string SummaryBlock,
        string SummaryInline,
        string RemarksBlock,
        string RemarksInline,
        string ValueInline,
        List<(string Name, string Description)> TypeParams,
        Dictionary<string, string> Params,
        string Returns,
        List<(string Cref, string Condition)> Exceptions
    )
    {
        public static readonly DocEntry Empty = new(
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            [],
            new(StringComparer.Ordinal),
            string.Empty,
            []
        );
    }
}
