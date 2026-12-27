using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Graft.ApiDocGenerator;

internal sealed partial class XmlDocReader
{
    private readonly Dictionary<string, XElement> _members = new(StringComparer.Ordinal);

    public XmlDocReader(Assembly assembly)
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

    public string GetTypeSummary(Type type) => FormatSummary(GetMember($"T:{GetXmlTypeName(type)}"));

    public string GetFieldSummary(FieldInfo field) => FormatSummary(GetMember($"F:{GetXmlTypeName(field.DeclaringType!)}.{field.Name}"));

    public string GetPropertySummary(PropertyInfo property)
    {
        string id = $"P:{GetXmlTypeName(property.DeclaringType!)}.{property.Name}";
        ParameterInfo[] indexParams = property.GetIndexParameters();
        if (indexParams.Length > 0)
        {
            id += $"({string.Join(",", indexParams.Select(p => FormatXmlTypeRef(p.ParameterType)))})";
        }

        return FormatSummary(GetMember(id));
    }

    public string GetConstructorSummary(ConstructorInfo ctor)
    {
        string id = $"M:{GetXmlTypeName(ctor.DeclaringType!)}.#ctor";
        ParameterInfo[] parameters = ctor.GetParameters();
        if (parameters.Length > 0)
        {
            id += $"({string.Join(",", parameters.Select(p => FormatXmlTypeRef(p.ParameterType)))})";
        }

        return FormatMethodElement(GetMember(id), includeReturns: false);
    }

    public string GetMethodSummary(MethodInfo method)
    {
        string id = $"M:{GetXmlTypeName(method.DeclaringType!)}.{method.Name}";
        if (method.IsGenericMethodDefinition)
        {
            id += $"``{method.GetGenericArguments().Length}";
        }

        ParameterInfo[] parameters = method.GetParameters();
        if (parameters.Length > 0)
        {
            id += $"({string.Join(",", parameters.Select(p => FormatXmlTypeRef(p.ParameterType)))})";
        }

        return FormatMethodElement(GetMember(id), includeReturns: true);
    }

    private XElement? GetMember(string id) => _members.TryGetValue(id, out XElement? element) ? element : null;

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

    private static string GetXmlTypeName(Type type)
    {
        Type target = type.IsGenericType && !type.IsGenericTypeDefinition ? type.GetGenericTypeDefinition() : type;
        string fullName = target.FullName ?? target.Name;
        return fullName.Replace('+', '.');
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

            // For nested generic types, outer arity markers appear in FullName; strip arity on the declaring chain.
            fullName = GenericAritySegment().Replace(fullName, string.Empty);
            string args = string.Join(",", type.GetGenericArguments().Select(FormatXmlTypeRef));
            return $"{fullName}{{{args}}}";
        }

        return (type.FullName ?? type.Name).Replace('+', '.');
    }

    private static string FormatSummary(XElement? member)
    {
        XElement? summary = member?.Element("summary");
        return summary is null ? string.Empty : NormalizeTableCell(RenderNodes(summary.Nodes()));
    }

    private static string FormatMethodElement(XElement? member, bool includeReturns)
    {
        if (member is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        XElement? summary = member.Element("summary");
        if (summary is not null)
        {
            string text = RenderNodes(summary.Nodes()).Trim();
            if (text.Length > 0)
            {
                parts.Add(text);
            }
        }

        if (includeReturns)
        {
            XElement? returns = member.Element("returns");
            if (returns is not null)
            {
                string text = RenderNodes(returns.Nodes()).Trim();
                if (text.Length > 0)
                {
                    parts.Add("Returns: " + text);
                }
            }
        }

        return NormalizeTableCell(string.Join(" ", parts));
    }

    private static string RenderNodes(IEnumerable<XNode> nodes)
    {
        var sb = new StringBuilder();
        foreach (XNode node in nodes)
        {
            switch (node)
            {
                case XText text:
                    sb.Append(EscapePlainText(text.Value));
                    break;
                case XElement element:
                    sb.Append(RenderElement(element));
                    break;
            }
        }

        return sb.ToString();
    }

    private static string RenderElement(XElement element)
    {
        return element.Name.LocalName switch
        {
            "c" => WrapInlineCode(element.Value.Trim()),
            "code" => WrapInlineCode(CollapseWhitespace(element.Value)),
            "paramref" => WrapInlineCode((string?)element.Attribute("name") ?? element.Value.Trim()),
            "typeparamref" => WrapInlineCode((string?)element.Attribute("name") ?? element.Value.Trim()),
            "see" => RenderSee(element),
            "seealso" => RenderSee(element),
            "para" => " " + RenderNodes(element.Nodes()).Trim() + " ",
            "list" => " " + string.Join("; ", element.Elements("item").Select(item => RenderNodes(item.Nodes()).Trim())) + " ",
            _ => RenderNodes(element.Nodes()),
        };
    }

    private static string RenderSee(XElement element)
    {
        string? langword = (string?)element.Attribute("langword");
        if (!string.IsNullOrEmpty(langword))
        {
            return WrapInlineCode(langword);
        }

        string? href = (string?)element.Attribute("href");
        if (!string.IsNullOrEmpty(href))
        {
            string label = element.Value.Trim();
            return label.Length > 0 ? $"[{EscapePlainText(label)}]({href})" : href;
        }

        string inner = element.Value.Trim();
        if (inner.Length > 0)
        {
            return WrapInlineCode(inner);
        }

        string? cref = (string?)element.Attribute("cref");
        return string.IsNullOrEmpty(cref) ? string.Empty : WrapInlineCode(FormatCref(cref));
    }

    private static string FormatCref(string cref)
    {
        string value = cref;
        if (value.Length > 2 && value[1] == ':')
        {
            value = value[2..];
        }

        int parenIndex = value.IndexOf('(');
        if (parenIndex >= 0)
        {
            value = value[..parenIndex];
        }

        value = value.Replace('+', '.');
        value = GenericAritySegment().Replace(value, string.Empty);
        value = value.Replace(".#ctor", string.Empty, StringComparison.Ordinal);

        string[] parts = value.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return cref;
        }

        if (
            cref.StartsWith("M:", StringComparison.Ordinal)
            || cref.StartsWith("P:", StringComparison.Ordinal)
            || cref.StartsWith("F:", StringComparison.Ordinal)
            || cref.StartsWith("E:", StringComparison.Ordinal)
        )
        {
            return parts.Length >= 2 ? $"{parts[^2]}.{parts[^1]}" : parts[^1];
        }

        return parts[^1];
    }

    private static string WrapInlineCode(string text)
    {
        if (text.Length == 0)
        {
            return string.Empty;
        }

        if (!text.Contains('`'))
        {
            return $"`{text}`";
        }

        return $"`` {text} ``";
    }

    private static string EscapePlainText(string text) =>
        text.Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    private static string NormalizeTableCell(string text)
    {
        string collapsed = CollapseWhitespace(text);
        return collapsed.Replace("|", "\\|", StringComparison.Ordinal);
    }

    private static string CollapseWhitespace(string text) => Whitespace().Replace(text, " ").Trim();

    [GeneratedRegex(@"``?\d+")]
    private static partial Regex GenericAritySegment();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
