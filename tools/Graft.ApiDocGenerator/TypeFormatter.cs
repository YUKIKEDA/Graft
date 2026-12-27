using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace Graft.ApiDocGenerator;

internal static class TypeFormatter
{
    private const int WrapThreshold = 88;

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

    public static bool IsRecordClass(Type type)
    {
        if (!type.IsClass || type.IsDelegate())
        {
            return false;
        }

        return type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is not null
            || type.GetProperty("EqualityContract", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) is not null;
    }

    public static bool IsRecordStruct(Type type)
    {
        if (!type.IsValueType || type.IsEnum)
        {
            return false;
        }

        return type.GetMethod("PrintMembers", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly, [typeof(StringBuilder)])
            is not null;
    }

    public static bool IsReadOnlyStruct(Type type) =>
        type.IsValueType
        && !type.IsEnum
        && type.GetCustomAttributes().Any(a => a.GetType().FullName == "System.Runtime.CompilerServices.IsReadOnlyAttribute");

    public static bool IsRequiredProperty(PropertyInfo property) =>
        property.GetCustomAttributes().Any(a => a.GetType().FullName == "System.Runtime.CompilerServices.RequiredMemberAttribute");

    public static bool IsInitOnly(MethodInfo setMethod) =>
        setMethod.ReturnParameter.GetRequiredCustomModifiers().Any(t => t.FullName == "System.Runtime.CompilerServices.IsExternalInit");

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

        if (IsRecordStruct(type))
        {
            return IsReadOnlyStruct(type) ? "readonly record struct" : "record struct";
        }

        if (type.IsValueType)
        {
            return IsReadOnlyStruct(type) ? "readonly struct" : "struct";
        }

        if (type.IsDelegate())
        {
            return "delegate";
        }

        if (IsRecordClass(type))
        {
            if (type.IsAbstract)
            {
                return "abstract record";
            }

            return type.IsSealed ? "sealed record" : "record";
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

    public static Type[] GetDirectInterfaces(Type type)
    {
        Type[] all = type.GetInterfaces();
        if (all.Length == 0)
        {
            return [];
        }

        var inherited = new HashSet<Type>();
        if (type.BaseType is not null)
        {
            inherited.UnionWith(type.BaseType.GetInterfaces());
        }

        foreach (Type iface in all)
        {
            inherited.UnionWith(iface.GetInterfaces());
        }

        bool isRecord = IsRecordClass(type) || IsRecordStruct(type);
        return
        [
            .. all.Where(iface =>
                    !inherited.Contains(iface)
                    && !(
                        isRecord
                        && iface.IsGenericType
                        && iface.GetGenericTypeDefinition() == typeof(IEquatable<>)
                        && iface.GetGenericArguments()[0] == type
                    )
                )
                .OrderBy(i => FormatType(i, nullability: null), StringComparer.Ordinal),
        ];
    }

    public static Type? GetMeaningfulBaseType(Type type)
    {
        Type? baseType = type.BaseType;
        if (baseType is null || baseType == typeof(object) || baseType == typeof(ValueType) || baseType == typeof(Enum))
        {
            return null;
        }

        if (type.IsDelegate() && (baseType == typeof(MulticastDelegate) || baseType == typeof(Delegate)))
        {
            return null;
        }

        return baseType;
    }

    public static string FormatType(Type type, NullabilityInfo? nullability = null)
    {
        if (type.IsByRef)
        {
            return FormatType(type.GetElementType()!, nullability);
        }

        if (type.IsPointer)
        {
            return FormatType(type.GetElementType()!, nullability: null) + "*";
        }

        if (type.IsArray)
        {
            int rank = type.GetArrayRank();
            string brackets = rank == 1 ? "[]" : "[" + new string(',', rank - 1) + "]";
            string element = FormatType(type.GetElementType()!, nullability?.ElementType);
            string nullableSuffix = IsNullableReference(type, nullability) ? "?" : string.Empty;
            return $"{element}{brackets}{nullableSuffix}";
        }

        if (type.IsGenericParameter)
        {
            string suffix = IsNullableReference(type, nullability) ? "?" : string.Empty;
            return type.Name + suffix;
        }

        if (Aliases.TryGetValue(type, out string? alias))
        {
            string suffix = !type.IsValueType && IsNullableReference(type, nullability) ? "?" : string.Empty;
            return alias + suffix;
        }

        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Nullable<>))
            {
                return FormatType(type.GetGenericArguments()[0], nullability: null) + "?";
            }

            string baseName = definition.Name.Split('`')[0];
            Type[] args = type.GetGenericArguments();
            NullabilityInfo[]? argNulls = nullability?.GenericTypeArguments;
            string formattedArgs = string.Join(
                ", ",
                args.Select((arg, i) => FormatType(arg, argNulls is not null && i < argNulls.Length ? argNulls[i] : null))
            );
            string suffix = !type.IsValueType && IsNullableReference(type, nullability) ? "?" : string.Empty;
            return $"{baseName}<{formattedArgs}>{suffix}";
        }

        string plainSuffix = !type.IsValueType && IsNullableReference(type, nullability) ? "?" : string.Empty;
        return type.Name + plainSuffix;
    }

    public static string FormatTypeDeclaration(Type type, NullabilityInfoContext nullabilityContext)
    {
        var sb = new StringBuilder();
        if (type.IsEnum && type.IsDefined(typeof(FlagsAttribute), inherit: false))
        {
            sb.Append("[Flags]\n");
        }

        if (type.IsDelegate())
        {
            MethodInfo invoke = type.GetMethod("Invoke")!;
            string returnType = FormatType(invoke.ReturnType, SafeCreate(nullabilityContext, invoke.ReturnParameter));
            string name = FormatGenericTypeHeader(type);
            string[] parameters = FormatParameterList(invoke.GetParameters(), nullabilityContext);
            sb.Append("public delegate ").Append(returnType).Append(' ').Append(name);
            AppendParameters(sb, parameters);
            AppendGenericConstraints(sb, type.GetGenericArguments());
            sb.Append(';');
            return sb.ToString();
        }

        sb.Append("public ").Append(TypeKind(type)).Append(' ').Append(FormatGenericTypeHeader(type));

        if (type.IsEnum)
        {
            Type underlying = Enum.GetUnderlyingType(type);
            if (underlying != typeof(int))
            {
                sb.Append(" : ").Append(FormatType(underlying, nullability: null));
            }

            return sb.ToString();
        }

        var bases = new List<string>();
        Type? baseType = GetMeaningfulBaseType(type);
        if (baseType is not null)
        {
            bases.Add(FormatType(baseType, nullability: null));
        }

        foreach (Type iface in GetDirectInterfaces(type))
        {
            bases.Add(FormatType(iface, nullability: null));
        }

        if (bases.Count > 0)
        {
            sb.Append(" : ").Append(string.Join(", ", bases));
        }

        AppendGenericConstraints(sb, type.GetGenericArguments());
        return sb.ToString();
    }

    public static string FormatConstructorDeclaration(ConstructorInfo ctor, NullabilityInfoContext nullabilityContext)
    {
        string typeName = ShortName(ctor.DeclaringType!);
        string[] parameters = FormatParameterList(ctor.GetParameters(), nullabilityContext);
        var sb = new StringBuilder();
        sb.Append("public ").Append(typeName);
        AppendParameters(sb, parameters);
        return sb.ToString();
    }

    public static string FormatMethodDeclaration(MethodInfo method, NullabilityInfoContext nullabilityContext)
    {
        bool isInterface = method.DeclaringType?.IsInterface == true;
        var modifiers = new List<string>();
        if (!isInterface)
        {
            modifiers.Add("public");
        }

        if (method.IsStatic)
        {
            modifiers.Add("static");
        }
        else if (!isInterface)
        {
            if (method.IsAbstract)
            {
                modifiers.Add("abstract");
            }
            else if (method.IsVirtual && !method.IsFinal)
            {
                MethodInfo baseDef = method.GetBaseDefinition();
                bool isOverride = baseDef != method && baseDef.DeclaringType != typeof(object);
                modifiers.Add(isOverride ? "override" : "virtual");
            }
        }

        string returnType = FormatType(method.ReturnType, SafeCreate(nullabilityContext, method.ReturnParameter));
        string name = method.Name;
        Type[] genericArgs = method.IsGenericMethodDefinition ? method.GetGenericArguments() : [];
        if (genericArgs.Length > 0)
        {
            name += "<" + string.Join(", ", genericArgs.Select(a => a.Name)) + ">";
        }

        string[] parameters = FormatParameterList(method.GetParameters(), nullabilityContext);
        var sb = new StringBuilder();
        if (modifiers.Count > 0)
        {
            sb.Append(string.Join(' ', modifiers)).Append(' ');
        }

        sb.Append(returnType).Append(' ').Append(name);
        AppendParameters(sb, parameters);
        AppendGenericConstraints(sb, genericArgs);
        return sb.ToString();
    }

    public static string FormatShortParameterTypes(MethodInfo method)
    {
        ParameterInfo[] parameters = method.GetParameters();
        if (parameters.Length == 0)
        {
            return string.Empty;
        }

        return string.Join(
            ", ",
            parameters.Select(p =>
            {
                string modifier =
                    p.IsOut ? "out "
                    : p.ParameterType.IsByRef ? (p.IsIn ? "in " : "ref ")
                    : string.Empty;
                return $"`{modifier}{FormatType(p.ParameterType, nullability: null)}`";
            })
        );
    }

    public static string FormatShortParameterTypes(ConstructorInfo ctor)
    {
        ParameterInfo[] parameters = ctor.GetParameters();
        if (parameters.Length == 0)
        {
            return string.Empty;
        }

        return string.Join(
            ", ",
            parameters.Select(p =>
            {
                string modifier =
                    p.IsOut ? "out "
                    : p.ParameterType.IsByRef ? (p.IsIn ? "in " : "ref ")
                    : string.Empty;
                return $"`{modifier}{FormatType(p.ParameterType, nullability: null)}`";
            })
        );
    }

    public static NullabilityInfo? SafeCreate(NullabilityInfoContext context, ParameterInfo parameter)
    {
        try
        {
            return context.Create(parameter);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    public static NullabilityInfo? SafeCreate(NullabilityInfoContext context, PropertyInfo property)
    {
        try
        {
            return context.Create(property);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    public static NullabilityInfo? SafeCreate(NullabilityInfoContext context, FieldInfo field)
    {
        try
        {
            return context.Create(field);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static string[] FormatParameterList(ParameterInfo[] parameters, NullabilityInfoContext nullabilityContext) =>
        [.. parameters.Select(p => FormatParameter(p, nullabilityContext))];

    private static string FormatParameter(ParameterInfo parameter, NullabilityInfoContext nullabilityContext)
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

        string typeName = FormatType(parameter.ParameterType, SafeCreate(nullabilityContext, parameter));
        string name = parameter.Name ?? "arg";
        if (parameter.HasDefaultValue)
        {
            return $"{modifier}{typeName} {name} = {FormatDefaultValue(parameter)}";
        }

        return $"{modifier}{typeName} {name}";
    }

    private static void AppendParameters(StringBuilder sb, string[] parameters)
    {
        if (parameters.Length == 0)
        {
            sb.Append("()");
            return;
        }

        string singleLine = $"({string.Join(", ", parameters)})";
        if (parameters.Length >= 2 && sb.Length + singleLine.Length > WrapThreshold)
        {
            sb.Append("(\n");
            for (int i = 0; i < parameters.Length; i++)
            {
                sb.Append("    ").Append(parameters[i]);
                if (i < parameters.Length - 1)
                {
                    sb.Append(',');
                }

                sb.Append('\n');
            }

            sb.Append(')');
            return;
        }

        sb.Append(singleLine);
    }

    private static string FormatGenericTypeHeader(Type type)
    {
        string baseName = ShortName(type);
        if (!type.IsGenericTypeDefinition)
        {
            return baseName;
        }

        Type[] args = type.GetGenericArguments();
        string formatted = string.Join(
            ", ",
            args.Select(arg =>
            {
                GenericParameterAttributes variance = arg.GenericParameterAttributes & GenericParameterAttributes.VarianceMask;
                string prefix = variance switch
                {
                    GenericParameterAttributes.Covariant => "out ",
                    GenericParameterAttributes.Contravariant => "in ",
                    _ => string.Empty,
                };
                return prefix + arg.Name;
            })
        );
        return $"{baseName}<{formatted}>";
    }

    private static void AppendGenericConstraints(StringBuilder sb, Type[] genericArgs)
    {
        foreach (Type arg in genericArgs)
        {
            var constraints = new List<string>();
            GenericParameterAttributes special = arg.GenericParameterAttributes & GenericParameterAttributes.SpecialConstraintMask;
            if ((special & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0)
            {
                constraints.Add("struct");
            }
            else if ((special & GenericParameterAttributes.ReferenceTypeConstraint) != 0)
            {
                constraints.Add("class");
            }

            foreach (Type constraint in arg.GetGenericParameterConstraints())
            {
                if (constraint == typeof(ValueType) && (special & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0)
                {
                    continue;
                }

                constraints.Add(FormatType(constraint, nullability: null));
            }

            if (
                (special & GenericParameterAttributes.DefaultConstructorConstraint) != 0
                && (special & GenericParameterAttributes.NotNullableValueTypeConstraint) == 0
            )
            {
                constraints.Add("new()");
            }

            if (constraints.Count > 0)
            {
                sb.Append("\n    where ").Append(arg.Name).Append(" : ").Append(string.Join(", ", constraints));
            }
        }
    }

    private static string FormatDefaultValue(ParameterInfo parameter)
    {
        object? value = parameter.DefaultValue;
        Type paramType = parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType;
        if (value is null)
        {
            bool isNullableValue = paramType.IsGenericType && paramType.GetGenericTypeDefinition() == typeof(Nullable<>);
            return !paramType.IsValueType || isNullableValue ? "null" : "default";
        }

        if (value is string s)
        {
            return $"\"{s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
        }

        if (value is char c)
        {
            return c switch
            {
                '\'' => "'\\''",
                '\\' => "'\\\\'",
                '\n' => "'\\n'",
                '\r' => "'\\r'",
                '\t' => "'\\t'",
                _ => $"'{c}'",
            };
        }

        if (value is bool b)
        {
            return b ? "true" : "false";
        }

        if (value is Enum)
        {
            return $"{ShortName(value.GetType())}.{value}";
        }

        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "default";
    }

    private static bool IsNullableReference(Type type, NullabilityInfo? nullability) =>
        !type.IsValueType && nullability?.ReadState == NullabilityState.Nullable;

    private static bool IsDelegate(this Type type) => typeof(Delegate).IsAssignableFrom(type);
}
