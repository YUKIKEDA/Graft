using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Graft.ApiDocGenerator;

internal sealed partial class TypeLinkCatalog
{
    private readonly Dictionary<Type, TypeTarget> _byType = [];
    private readonly Dictionary<string, TypeTarget> _byXmlName = new(StringComparer.Ordinal);

    public TypeLinkCatalog(IEnumerable<(string RelativePage, IEnumerable<Type> Types)> pages)
    {
        foreach ((string relativePage, IEnumerable<Type> types) in pages)
        {
            string fileName = Path.GetFileName(relativePage);
            var usedSlugs = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (Type type in types)
            {
                string shortName = TypeFormatter.ShortName(type);
                string anchor = MakeUniqueSlug(shortName, usedSlugs);
                var target = new TypeTarget(relativePage, fileName, anchor);
                _byType[type] = target;
                _byXmlName["T:" + GetXmlTypeName(type)] = target;
            }
        }
    }

    public static string Slugify(string headingText)
    {
        var sb = new StringBuilder(headingText.Length);
        foreach (char c in headingText.ToLowerInvariant())
        {
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-')
            {
                sb.Append(c);
            }
            else if (char.IsWhiteSpace(c))
            {
                sb.Append('-');
            }
        }

        return sb.ToString();
    }

    public static string GetXmlTypeName(Type type)
    {
        Type target = type.IsGenericType && !type.IsGenericTypeDefinition ? type.GetGenericTypeDefinition() : type;
        string fullName = target.FullName ?? target.Name;
        return fullName.Replace('+', '.');
    }

    public bool TryGetTarget(Type type, out TypeTarget target)
    {
        Type key = type.IsGenericType && !type.IsGenericTypeDefinition ? type.GetGenericTypeDefinition() : type;
        return _byType.TryGetValue(key, out target);
    }

    public bool TryGetTargetByXmlName(string xmlTypeId, out TypeTarget target) => _byXmlName.TryGetValue(xmlTypeId, out target);

    public string FormatHref(TypeTarget target, string currentPage) =>
        string.Equals(target.RelativePage, currentPage, StringComparison.Ordinal) ? $"#{target.Anchor}" : $"{target.FileName}#{target.Anchor}";

    public string FormatTypeBadge(Type type, NullabilityInfo? nullability, string currentPage)
    {
        string display = TypeFormatter.FormatType(type, nullability);
        string code = WrapInlineCode(display);
        TypeTarget? target = FindPrimaryTarget(type);
        return target is null ? code : $"[{code}]({FormatHref(target.Value, currentPage)})";
    }

    public string FormatCrefLink(string cref, string? customLabel, string currentPage)
    {
        string label = string.IsNullOrWhiteSpace(customLabel) ? FormatCrefLabel(cref) : customLabel.Trim();
        string code = WrapInlineCode(label);

        if (cref.StartsWith("T:", StringComparison.Ordinal))
        {
            string lookup = StripGenericArgsForLookup(cref);
            if (_byXmlName.TryGetValue(lookup, out TypeTarget target))
            {
                return $"[{code}]({FormatHref(target, currentPage)})";
            }

            return code;
        }

        if (
            cref.StartsWith("M:", StringComparison.Ordinal)
            || cref.StartsWith("P:", StringComparison.Ordinal)
            || cref.StartsWith("F:", StringComparison.Ordinal)
            || cref.StartsWith("E:", StringComparison.Ordinal)
        )
        {
            string body = cref[2..];
            int paren = body.IndexOf('(');
            if (paren >= 0)
            {
                body = body[..paren];
            }

            int lastDot = body.LastIndexOf('.');
            if (lastDot > 0)
            {
                string typeKey = "T:" + StripGenericArgsForLookup(body[..lastDot]);
                if (_byXmlName.TryGetValue(typeKey, out TypeTarget target))
                {
                    return $"[{code}]({FormatHref(target, currentPage)})";
                }
            }
        }

        return code;
    }

    public static string FormatCrefLabel(string cref)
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

    public static string WrapInlineCode(string text)
    {
        if (text.Length == 0)
        {
            return string.Empty;
        }

        return text.Contains('`') ? $"`` {text} ``" : $"`{text}`";
    }

    private TypeTarget? FindPrimaryTarget(Type type)
    {
        if (type.IsByRef || type.IsPointer || type.IsArray)
        {
            Type? element = type.GetElementType();
            return element is null ? null : FindPrimaryTarget(element);
        }

        if (type.IsGenericParameter)
        {
            return null;
        }

        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Nullable<>))
            {
                return FindPrimaryTarget(type.GetGenericArguments()[0]);
            }

            if (_byType.TryGetValue(definition, out TypeTarget defTarget))
            {
                return defTarget;
            }

            foreach (Type arg in type.GetGenericArguments())
            {
                TypeTarget? argTarget = FindPrimaryTarget(arg);
                if (argTarget is not null)
                {
                    return argTarget;
                }
            }

            return null;
        }

        return _byType.TryGetValue(type, out TypeTarget target) ? target : null;
    }

    private static string MakeUniqueSlug(string text, Dictionary<string, int> usedSlugs)
    {
        string baseSlug = Slugify(text);
        if (!usedSlugs.TryGetValue(baseSlug, out int count))
        {
            usedSlugs[baseSlug] = 1;
            return baseSlug;
        }

        string candidate;
        while (true)
        {
            candidate = $"{baseSlug}-{count}";
            count++;
            if (!usedSlugs.ContainsKey(candidate))
            {
                break;
            }
        }

        usedSlugs[baseSlug] = count;
        usedSlugs[candidate] = 1;
        return candidate;
    }

    private static string StripGenericArgsForLookup(string value)
    {
        int brace = value.IndexOf('{');
        return brace >= 0 ? value[..brace] : value;
    }

    [GeneratedRegex(@"``?\d+")]
    private static partial Regex GenericAritySegment();

    internal readonly record struct TypeTarget(string RelativePage, string FileName, string Anchor);
}
