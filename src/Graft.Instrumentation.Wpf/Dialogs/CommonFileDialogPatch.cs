using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Graft.Instrumentation.Dialogs;
using HarmonyLib;

namespace Graft.Instrumentation.Wpf.Dialogs;

/// <summary>
/// Zero-dependency reflection-based Harmony patch for Windows API Code Pack
/// <c>CommonFileDialog</c> (<c>CommonOpenFileDialog</c> and <c>CommonSaveFileDialog</c>).
/// </summary>
internal static class CommonFileDialogPatch
{
    private const string HarmonyId = "Graft.Instrumentation.Wpf.CommonFileDialog";
    private const string CommonFileDialogTypeName = "Microsoft.WindowsAPICodePack.Dialogs.CommonFileDialog";
    private const string CommonOpenFileDialogTypeName = "Microsoft.WindowsAPICodePack.Dialogs.CommonOpenFileDialog";
    private const string CommonSaveFileDialogTypeName = "Microsoft.WindowsAPICodePack.Dialogs.CommonSaveFileDialog";
    private const string CommonFileDialogResultTypeName = "Microsoft.WindowsAPICodePack.Dialogs.CommonFileDialogResult";

    private static readonly object Gate = new();
    private static readonly HashSet<MethodBase> PatchedMethods = [];
    private static readonly ConcurrentDictionary<MethodBase, CodePackMetadata> MetadataByMethod = [];
    private static readonly MethodInfo PrefixMethod = typeof(CommonFileDialogPatch).GetMethod(
        nameof(Prefix),
        BindingFlags.Static | BindingFlags.NonPublic
    )!;

    private static Harmony? _harmony;

    /// <summary>
    /// Patches any already-loaded Windows API Code Pack assembly and subscribes for lazy loads.
    /// </summary>
    public static void Apply()
    {
        // Subscribe before scanning so assemblies loaded concurrently during enumeration are not missed.
        ThirdPartyDialogAssemblyWatcher.EnsureSubscribed();

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic)
            {
                continue;
            }

            TryPatchAssembly(assembly);
        }
    }

    /// <summary>
    /// Attempts to patch Windows API Code Pack dialog methods defined in <paramref name="assembly"/>.
    /// </summary>
    /// <param name="assembly">Candidate non-dynamic assembly.</param>
    /// <returns><see langword="true"/> if at least one new method was patched.</returns>
    internal static bool TryPatchAssembly(Assembly assembly)
    {
        if (assembly.IsDynamic)
        {
            return false;
        }

        var baseDialogType = assembly.GetType(CommonFileDialogTypeName, throwOnError: false);
        if (baseDialogType is null)
        {
            return false;
        }

        var openDialogType = assembly.GetType(CommonOpenFileDialogTypeName, throwOnError: false);
        var saveDialogType = assembly.GetType(CommonSaveFileDialogTypeName, throwOnError: false);
        var resultEnumType = assembly.GetType(CommonFileDialogResultTypeName, throwOnError: false);
        return TryPatchTypes(baseDialogType, openDialogType, saveDialogType, resultEnumType);
    }

    internal static bool TryPatchTypes(Type baseDialogType, Type? openDialogType, Type? saveDialogType, Type? resultEnumType)
    {
        var metadata = BuildMetadata(baseDialogType, openDialogType, saveDialogType, resultEnumType);
        if (metadata is null)
        {
            return false;
        }

        var candidates = CollectShowDialogMethods(metadata);
        if (candidates.Count == 0)
        {
            return false;
        }

        lock (Gate)
        {
            _harmony ??= new Harmony(HarmonyId);
            var prefix = new HarmonyMethod(PrefixMethod);
            var newlyPatched = new List<MethodBase>();
            var patchedAny = false;

            try
            {
                foreach (var method in candidates)
                {
                    if (PatchedMethods.Contains(method))
                    {
                        continue;
                    }

                    _harmony.Patch(method, prefix: prefix);
                    newlyPatched.Add(method);
                    MetadataByMethod[method] = metadata;
                    PatchedMethods.Add(method);
                    patchedAny = true;
                }
            }
            catch (Exception ex) when (ex is HarmonyException or InvalidOperationException or NotSupportedException or ArgumentException)
            {
                Rollback(newlyPatched);
                return false;
            }

            return patchedAny;
        }
    }

    private static void Rollback(List<MethodBase> newlyPatched)
    {
        foreach (var method in newlyPatched)
        {
            MetadataByMethod.TryRemove(method, out _);
            PatchedMethods.Remove(method);
            try
            {
                _harmony?.Unpatch(method, PrefixMethod);
            }
            catch
            {
                // Keep rollback best-effort so optional dialog discovery never throws.
            }
        }
    }

    private static CodePackMetadata? BuildMetadata(Type baseDialogType, Type? openDialogType, Type? saveDialogType, Type? resultEnumType)
    {
        if (resultEnumType is null || !resultEnumType.IsEnum)
        {
            return null;
        }

        if (!TryGetEnumValue(resultEnumType, "Ok", out var okValue) || !TryGetEnumValue(resultEnumType, "Cancel", out var cancelValue))
        {
            return null;
        }

        if (openDialogType is null && saveDialogType is null)
        {
            return null;
        }

        PropertyInfo? isFolderPickerProperty = null;
        PropertyInfo? multiselectProperty = null;
        if (openDialogType is not null)
        {
            isFolderPickerProperty = openDialogType.GetProperty("IsFolderPicker", BindingFlags.Public | BindingFlags.Instance);
            if (isFolderPickerProperty is not null && (isFolderPickerProperty.PropertyType != typeof(bool) || !isFolderPickerProperty.CanRead))
            {
                return null;
            }

            multiselectProperty = openDialogType.GetProperty("Multiselect", BindingFlags.Public | BindingFlags.Instance);
            if (multiselectProperty is not null && (multiselectProperty.PropertyType != typeof(bool) || !multiselectProperty.CanRead))
            {
                return null;
            }
        }

        var fileNamesField = FindFileNamesField(baseDialogType);
        var fileNameProperty = baseDialogType.GetProperty("FileName", BindingFlags.Public | BindingFlags.Instance);
        var writableFileNameProperty =
            fileNameProperty is not null && fileNameProperty.PropertyType == typeof(string) && fileNameProperty.CanWrite ? fileNameProperty : null;
        var fileNamesProperty = baseDialogType.GetProperty("FileNames", BindingFlags.Public | BindingFlags.Instance);
        var writableFileNamesProperty =
            fileNamesProperty is not null && fileNamesProperty.CanWrite && IsSupportedFileNamesPropertyType(fileNamesProperty.PropertyType)
                ? fileNamesProperty
                : null;

        if (fileNamesField is null && writableFileNameProperty is null)
        {
            return null;
        }

        var showStateField = baseDialogType.GetField("showState", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        object? closedStateValue = null;
        if (showStateField is not null && showStateField.FieldType.IsEnum && TryGetEnumValue(showStateField.FieldType, "Closed", out var closed))
        {
            closedStateValue = closed;
        }
        else
        {
            showStateField = null;
        }

        var canceledField = baseDialogType.GetField("canceled", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        if (canceledField is not null && canceledField.FieldType != typeof(bool) && canceledField.FieldType != typeof(bool?))
        {
            canceledField = null;
        }

        return new CodePackMetadata(
            baseDialogType,
            openDialogType,
            saveDialogType,
            resultEnumType,
            okValue,
            cancelValue,
            isFolderPickerProperty,
            multiselectProperty,
            fileNamesField,
            writableFileNameProperty,
            writableFileNamesProperty,
            showStateField,
            closedStateValue,
            canceledField
        );
    }

    private static List<MethodBase> CollectShowDialogMethods(CodePackMetadata metadata)
    {
        var methods = new List<MethodBase>();
        AddDeclaredShowDialogMethods(metadata.BaseDialogType, metadata.ResultEnumType, methods);
        if (metadata.OpenDialogType is not null && metadata.OpenDialogType != metadata.BaseDialogType)
        {
            AddDeclaredShowDialogMethods(metadata.OpenDialogType, metadata.ResultEnumType, methods);
        }

        if (metadata.SaveDialogType is not null && metadata.SaveDialogType != metadata.BaseDialogType)
        {
            AddDeclaredShowDialogMethods(metadata.SaveDialogType, metadata.ResultEnumType, methods);
        }

        return methods;
    }

    private static void AddDeclaredShowDialogMethods(Type type, Type resultEnumType, List<MethodBase> methods)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(flags))
        {
            if (
                method.Name == "ShowDialog"
                && !method.IsAbstract
                && !method.IsGenericMethodDefinition
                && method.ReturnType == resultEnumType
                && !methods.Contains(method)
            )
            {
                methods.Add(method);
            }
        }
    }

    private static FieldInfo? FindFileNamesField(Type baseDialogType)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        string[] candidateNames = ["filenames", "_fileNames", "fileNames"];
        foreach (var name in candidateNames)
        {
            var field = baseDialogType.GetField(name, flags);
            if (field is not null && (typeof(IList<string>).IsAssignableFrom(field.FieldType) || field.FieldType == typeof(string[])))
            {
                return field;
            }
        }

        return null;
    }

    private static bool IsSupportedFileNamesPropertyType(Type propertyType) =>
        propertyType == typeof(string[])
        || propertyType == typeof(IEnumerable<string>)
        || propertyType == typeof(IReadOnlyList<string>)
        || propertyType == typeof(IReadOnlyCollection<string>)
        || typeof(IList<string>).IsAssignableFrom(propertyType);

    private static bool TryGetEnumValue(Type enumType, string name, out object value)
    {
        if (Enum.IsDefined(enumType, name))
        {
            value = Enum.Parse(enumType, name);
            return true;
        }

        value = null!;
        return false;
    }

    /// <summary>
    /// Harmony prefix: consumes matching <see cref="DialogArm"/> state for Code Pack dialogs.
    /// </summary>
    /// <param name="__originalMethod">Intercepted <c>ShowDialog</c> overload.</param>
    /// <param name="__instance">Dialog instance.</param>
    /// <param name="__result">Stubbed <c>CommonFileDialogResult</c> value.</param>
    /// <returns>
    /// <see langword="false"/> to skip the original dialog when an arm was consumed; otherwise
    /// <see langword="true"/> to run the real dialog.
    /// </returns>
    [SuppressMessage(
        "Style",
        "SA1313:Parameter names should begin with lower-case letter",
        Justification = "Harmony injects __originalMethod / __instance / __result by conventional names."
    )]
    private static bool Prefix(MethodBase __originalMethod, object __instance, ref object __result)
    {
        if (DialogHookReentrancy.IsActive)
        {
            return true;
        }

        if (!MetadataByMethod.TryGetValue(__originalMethod, out var metadata))
        {
            return true;
        }

        if (metadata.OpenDialogType is not null && metadata.OpenDialogType.IsInstanceOfType(__instance))
        {
            var isFolderPicker = metadata.IsFolderPicker(__instance);
            var arm = isFolderPicker ? DialogArm.OpenFolder : DialogArm.OpenFile;
            if (!arm.TryConsumePaths(out var paths, out var canceled))
            {
                return true;
            }

            using (DialogHookReentrancy.Enter())
            {
                ApplyResult(metadata, __instance, paths, canceled, allowMultiselect: metadata.IsMultiselect(__instance), ref __result);
            }

            return false;
        }

        if (metadata.SaveDialogType is not null && metadata.SaveDialogType.IsInstanceOfType(__instance))
        {
            if (!DialogArm.SaveFile.TryConsume(out var path, out var canceled))
            {
                return true;
            }

            using (DialogHookReentrancy.Enter())
            {
                string[] paths = canceled || path is null ? [] : [path];
                ApplyResult(metadata, __instance, paths, canceled, allowMultiselect: false, ref __result);
            }

            return false;
        }

        return true;
    }

    private static void ApplyResult(
        CodePackMetadata metadata,
        object instance,
        string[] paths,
        bool canceled,
        bool allowMultiselect,
        ref object result
    )
    {
        if (metadata.ShowStateField is not null && metadata.ClosedStateValue is not null)
        {
            metadata.ShowStateField.SetValue(instance, metadata.ClosedStateValue);
        }

        if (metadata.CanceledField is not null)
        {
            metadata.CanceledField.SetValue(instance, canceled);
        }

        if (canceled || paths.Length == 0)
        {
            ClearPaths(metadata, instance);
            result = metadata.CancelValue;
            return;
        }

        var effectivePaths = paths.Length > 1 && allowMultiselect ? (string[])paths.Clone() : [paths[0]];
        SetPaths(metadata, instance, effectivePaths);
        result = metadata.OkValue;
    }

    private static void ClearPaths(CodePackMetadata metadata, object instance)
    {
        if (metadata.FileNamesField is not null)
        {
            if (metadata.FileNamesField.FieldType == typeof(string[]))
            {
                metadata.FileNamesField.SetValue(instance, Array.Empty<string>());
            }
            else if (metadata.FileNamesField.GetValue(instance) is IList<string> list)
            {
                list.Clear();
            }
        }
    }

    private static void SetPaths(CodePackMetadata metadata, object instance, string[] effectivePaths)
    {
        if (metadata.FileNamesField is not null)
        {
            if (metadata.FileNamesField.FieldType == typeof(string[]))
            {
                metadata.FileNamesField.SetValue(instance, effectivePaths);
            }
            else
            {
                var list = metadata.FileNamesField.GetValue(instance) as IList<string>;
                if (list is null)
                {
                    list = CreateStringList(metadata.FileNamesField.FieldType);
                    metadata.FileNamesField.SetValue(instance, list);
                }

                list.Clear();
                foreach (var path in effectivePaths)
                {
                    list.Add(path);
                }
            }

            return;
        }

        metadata.WritableFileNameProperty?.SetValue(instance, effectivePaths[0]);
        if (metadata.WritableFileNamesProperty is not null)
        {
            if (metadata.WritableFileNamesProperty.PropertyType == typeof(List<string>))
            {
                metadata.WritableFileNamesProperty.SetValue(instance, new List<string>(effectivePaths));
            }
            else if (metadata.WritableFileNamesProperty.PropertyType == typeof(Collection<string>))
            {
                metadata.WritableFileNamesProperty.SetValue(instance, new Collection<string>(effectivePaths));
            }
            else
            {
                metadata.WritableFileNamesProperty.SetValue(instance, effectivePaths);
            }
        }
    }

    private static IList<string> CreateStringList(Type fieldType)
    {
        if (fieldType.IsAssignableFrom(typeof(Collection<string>)))
        {
            return new Collection<string>();
        }

        if (fieldType.IsAssignableFrom(typeof(List<string>)))
        {
            return [];
        }

        if (Activator.CreateInstance(fieldType) is IList<string> created)
        {
            return created;
        }

        throw new InvalidOperationException($"Could not instantiate CommonFileDialog filenames field of type '{fieldType.FullName}'.");
    }

    private sealed class CodePackMetadata(
        Type baseDialogType,
        Type? openDialogType,
        Type? saveDialogType,
        Type resultEnumType,
        object okValue,
        object cancelValue,
        PropertyInfo? isFolderPickerProperty,
        PropertyInfo? multiselectProperty,
        FieldInfo? fileNamesField,
        PropertyInfo? writableFileNameProperty,
        PropertyInfo? writableFileNamesProperty,
        FieldInfo? showStateField,
        object? closedStateValue,
        FieldInfo? canceledField
    )
    {
        public Type BaseDialogType { get; } = baseDialogType;

        public Type? OpenDialogType { get; } = openDialogType;

        public Type? SaveDialogType { get; } = saveDialogType;

        public Type ResultEnumType { get; } = resultEnumType;

        public object OkValue { get; } = okValue;

        public object CancelValue { get; } = cancelValue;

        public FieldInfo? FileNamesField { get; } = fileNamesField;

        public PropertyInfo? WritableFileNameProperty { get; } = writableFileNameProperty;

        public PropertyInfo? WritableFileNamesProperty { get; } = writableFileNamesProperty;

        public FieldInfo? ShowStateField { get; } = showStateField;

        public object? ClosedStateValue { get; } = closedStateValue;

        public FieldInfo? CanceledField { get; } = canceledField;

        public bool IsFolderPicker(object instance) => isFolderPickerProperty?.GetValue(instance) is true;

        public bool IsMultiselect(object instance) => multiselectProperty?.GetValue(instance) is true;
    }
}
