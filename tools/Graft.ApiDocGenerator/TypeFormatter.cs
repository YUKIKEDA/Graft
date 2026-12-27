using System.Reflection;

namespace Graft.ApiDocGenerator;

internal static class TypeFormatter
{
    private static readonly Dictionary<Type, string> Aliases = new()
    {
        [typeof(void)] = "void",
        [typeof(bool)] = "bool",
        [typeof(byte)] = "byte",
        [typeof(sbyte)] = "sbyte",
        [typeof(short)] = "short",
        [typeof(ushort)] = "ushort",
        [typeof(int)] = "int",
        [typeof(uint)] = "uint",
        [typeof(long)] = "long",
        [typeof(ulong)] = "ulong",
        [typeof(float)] = "float",
        [typeof(double)] = "double",
        [typeof(decimal)] = "decimal",
        [typeof(char)] = "char",
        [typeof(string)] = "string",
        [typeof(object)] = "object",
    };

    public static string ShortName(Type type) => type.Name.Split('`')[0];

    public static string TypeKind(Type type)
    {
        if (type.IsEnum)
        {
            return "enum";
        }

        if (type.IsInterface)
        {
            return "interface";
        }

        if (type.IsValueType)
        {
            return "struct";
        }

        if (typeof(Delegate).IsAssignableFrom(type))
        {
            return "delegate";
        }

        if (type.IsAbstract && type.IsSealed)
        {
            return "static class";
        }

        if (type.IsAbstract)
        {
            return "abstract class";
        }

        if (type.IsSealed)
        {
            return "sealed class";
        }

        return "class";
    }

    public static string FormatType(Type type)
    {
        if (Aliases.TryGetValue(type, out string? alias))
        {
            return alias;
        }

        if (type.IsByRef)
        {
            return FormatType(type.GetElementType()!);
        }

        if (type.IsPointer)
        {
            return FormatType(type.GetElementType()!) + "*";
        }

        if (type.IsArray)
        {
            int rank = type.GetArrayRank();
            string brackets = rank == 1 ? "[]" : "[" + new string(',', rank - 1) + "]";
            return FormatType(type.GetElementType()!) + brackets;
        }

        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Nullable<>))
            {
                return FormatType(type.GetGenericArguments()[0]) + "?";
            }

            string baseName = definition.Name.Split('`')[0];
            string args = string.Join(", ", type.GetGenericArguments().Select(FormatType));
            return $"{baseName}<{args}>";
        }

        return type.Name;
    }

    public static string FormatDeclaration(Type type)
    {
        string kind = TypeKind(type);
        string name = FormatType(type);
        string full = string.IsNullOrEmpty(type.Namespace) ? name : $"{type.Namespace}.{name}";
        return $"{kind} {full}";
    }

    public static string FormatConstructorSignature(ConstructorInfo ctor)
    {
        string typeName = ShortName(ctor.DeclaringType!);
        string parameters = FormatParameters(ctor.GetParameters());
        return $"{typeName}({parameters})";
    }

    public static string FormatMethodSignature(MethodInfo method)
    {
        string prefix = method.IsStatic ? "static " : string.Empty;
        string returnType = FormatType(method.ReturnType);
        string name = method.Name;
        if (method.IsGenericMethodDefinition)
        {
            name += "<" + string.Join(", ", method.GetGenericArguments().Select(a => a.Name)) + ">";
        }

        string parameters = FormatParameters(method.GetParameters());
        return $"{prefix}{returnType} {name}({parameters})";
    }

    public static string FormatParameters(ParameterInfo[] parameters) => string.Join(", ", parameters.Select(FormatParameter));

    private static string FormatParameter(ParameterInfo parameter)
    {
        string modifier = string.Empty;
        if (parameter.IsOut)
        {
            modifier = "out ";
        }
        else if (parameter.ParameterType.IsByRef)
        {
            modifier = parameter.IsIn ? "in " : "ref ";
        }
        else if (parameter.IsDefined(typeof(ParamArrayAttribute), inherit: false))
        {
            modifier = "params ";
        }

        string typeName = FormatType(parameter.ParameterType);
        string name = parameter.Name ?? "arg";
        if (parameter.HasDefaultValue)
        {
            return $"{modifier}{typeName} {name} = {FormatDefaultValue(parameter)}";
        }

        return $"{modifier}{typeName} {name}";
    }

    private static string FormatDefaultValue(ParameterInfo parameter)
    {
        object? value = parameter.DefaultValue;
        if (value is null)
        {
            return "default";
        }

        if (value is string s)
        {
            return $"\"{s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
        }

        if (value is bool b)
        {
            return b ? "true" : "false";
        }

        if (value is Enum)
        {
            return $"{ShortName(value.GetType())}.{value}";
        }

        return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "default";
    }
}
