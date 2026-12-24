using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Graft.Instrumentation.Dialogs;
using HarmonyLib;

namespace Graft.Instrumentation.Wpf.Dialogs;

/// <summary>
/// Zero-dependency reflection-based Harmony patch for WinForms
/// <c>FolderBrowserDialog</c>, <c>OpenFileDialog</c>, and <c>SaveFileDialog</c>
/// via <c>CommonDialog.RunDialog(IntPtr)</c> and derived overrides.
/// </summary>
internal static class WinFormsDialogPatch
{
    private const string HarmonyId = "Graft.Instrumentation.Wpf.WinFormsDialog";
    private const string CommonDialogTypeName = "System.Windows.Forms.CommonDialog";
    private const string FileDialogTypeName = "System.Windows.Forms.FileDialog";
    private const string FolderBrowserDialogTypeName = "System.Windows.Forms.FolderBrowserDialog";
    private const string OpenFileDialogTypeName = "System.Windows.Forms.OpenFileDialog";
    private const string SaveFileDialogTypeName = "System.Windows.Forms.SaveFileDialog";

    private static readonly object Gate = new();
    private static readonly HashSet<MethodBase> PatchedMethods = [];
    private static readonly ConcurrentDictionary<MethodBase, WinFormsMetadata> MetadataByMethod = [];
    private static readonly MethodInfo PrefixMethod = typeof(WinFormsDialogPatch).GetMethod(
        nameof(Prefix),
        BindingFlags.Static | BindingFlags.NonPublic
    )!;

    private static Harmony? _harmony;

    /// <summary>
    /// Patches any already-loaded WinForms assembly and subscribes for lazy loads.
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
    /// Attempts to patch WinForms dialog <c>RunDialog(IntPtr)</c> methods defined in <paramref name="assembly"/>.
    /// </summary>
    /// <param name="assembly">Candidate non-dynamic assembly.</param>
    /// <returns><see langword="true"/> if at least one new method was patched.</returns>
    internal static bool TryPatchAssembly(Assembly assembly)
    {
        if (assembly.IsDynamic)
        {
            return false;
        }

        var commonDialogType = assembly.GetType(CommonDialogTypeName, throwOnError: false);
        if (commonDialogType is null)
        {
            return false;
        }

        var fileDialogType = assembly.GetType(FileDialogTypeName, throwOnError: false);
        var folderDialogType = assembly.GetType(FolderBrowserDialogTypeName, throwOnError: false);
        var openFileDialogType = assembly.GetType(OpenFileDialogTypeName, throwOnError: false);
        var saveFileDialogType = assembly.GetType(SaveFileDialogTypeName, throwOnError: false);

        return TryPatchTypes(commonDialogType, fileDialogType, folderDialogType, openFileDialogType, saveFileDialogType);
    }

    internal static bool TryPatchTypes(
        Type commonDialogType,
        Type? fileDialogType,
        Type? folderDialogType,
        Type? openFileDialogType,
        Type? saveFileDialogType
    )
    {
        var metadata = BuildMetadata(commonDialogType, fileDialogType, folderDialogType, openFileDialogType, saveFileDialogType);
        if (metadata is null)
        {
            return false;
        }

        var candidates = CollectRunDialogMethods(commonDialogType, fileDialogType, folderDialogType, openFileDialogType, saveFileDialogType);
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

    internal static WinFormsMetadata? BuildMetadata(
        Type commonDialogType,
        Type? fileDialogType,
        Type? folderDialogType,
        Type? openFileDialogType,
        Type? saveFileDialogType
    )
    {
        if (folderDialogType is null && openFileDialogType is null && saveFileDialogType is null)
        {
            return null;
        }

        // Verify CommonDialog.RunDialog(IntPtr) exists with bool return type (may be abstract on real WinForms).
        var baseRunDialog = FindDeclaredRunDialog(commonDialogType);
        if (baseRunDialog is null)
        {
            return null;
        }

        FolderDialogAccessors? folderAccessors = null;
        if (folderDialogType is not null)
        {
            folderAccessors = ResolveFolderAccessors(folderDialogType);
            if (folderAccessors is null)
            {
                folderDialogType = null;
            }
        }

        FileDialogAccessors? openFileAccessors = null;
        if (openFileDialogType is not null)
        {
            openFileAccessors = ResolveFileAccessors(openFileDialogType, fileDialogType, checkMultiselect: true);
            if (openFileAccessors is null)
            {
                openFileDialogType = null;
            }
        }

        FileDialogAccessors? saveFileAccessors = null;
        if (saveFileDialogType is not null)
        {
            saveFileAccessors = ResolveFileAccessors(saveFileDialogType, fileDialogType, checkMultiselect: false);
            if (saveFileAccessors is null)
            {
                saveFileDialogType = null;
            }
        }

        if (folderDialogType is null && openFileDialogType is null && saveFileDialogType is null)
        {
            return null;
        }

        return new WinFormsMetadata(folderDialogType, folderAccessors, openFileDialogType, openFileAccessors, saveFileDialogType, saveFileAccessors);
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

    private static FolderDialogAccessors? ResolveFolderAccessors(Type folderDialogType)
    {
        var selectedPathField = FindField(folderDialogType, typeof(string), "_selectedPath", "selectedPath");
        var selectedPathsField = FindField(folderDialogType, typeof(string[]), "_selectedPaths", "selectedPaths");
        var selectedPathProperty = FindWritableProperty(folderDialogType, typeof(string), "SelectedPath");
        var selectedPathsProperty = FindWritableProperty(folderDialogType, typeof(string[]), "SelectedPaths");

        if (selectedPathField is null && selectedPathsField is null && selectedPathProperty is null)
        {
            return null;
        }

        var multiselectProperty = folderDialogType.GetProperty("Multiselect", BindingFlags.Public | BindingFlags.Instance);
        if (multiselectProperty is not null && (multiselectProperty.PropertyType != typeof(bool) || !multiselectProperty.CanRead))
        {
            return null;
        }

        return new FolderDialogAccessors(selectedPathField, selectedPathsField, selectedPathProperty, selectedPathsProperty, multiselectProperty);
    }

    private static FileDialogAccessors? ResolveFileAccessors(Type dialogType, Type? fileDialogType, bool checkMultiselect)
    {
        var fileNamesField =
            FindField(dialogType, typeof(string[]), "_fileNames", "fileNames")
            ?? (fileDialogType is null ? null : FindField(fileDialogType, typeof(string[]), "_fileNames", "fileNames"));
        var fileNameProperty = FindWritableProperty(dialogType, typeof(string), "FileName");
        var fileNamesProperty = FindWritableProperty(dialogType, typeof(string[]), "FileNames");

        if (fileNamesField is null && fileNameProperty is null)
        {
            return null;
        }

        PropertyInfo? multiselectProperty = null;
        if (checkMultiselect)
        {
            multiselectProperty = dialogType.GetProperty("Multiselect", BindingFlags.Public | BindingFlags.Instance);
            if (multiselectProperty is not null && (multiselectProperty.PropertyType != typeof(bool) || !multiselectProperty.CanRead))
            {
                return null;
            }
        }

        return new FileDialogAccessors(fileNamesField, fileNameProperty, fileNamesProperty, multiselectProperty);
    }

    private static FieldInfo? FindField(Type type, Type fieldType, params string[] names)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var name in names)
            {
                var field = current.GetField(name, flags | BindingFlags.DeclaredOnly);
                if (field is not null && field.FieldType == fieldType)
                {
                    return field;
                }
            }
        }

        return null;
    }

    private static PropertyInfo? FindWritableProperty(Type type, Type propertyType, string name)
    {
        var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        return property is not null && property.PropertyType == propertyType && property.CanWrite ? property : null;
    }

    private static List<MethodBase> CollectRunDialogMethods(
        Type commonDialogType,
        Type? fileDialogType,
        Type? folderDialogType,
        Type? openFileDialogType,
        Type? saveFileDialogType
    )
    {
        var methods = new List<MethodBase>();
        Type?[] types = [commonDialogType, fileDialogType, folderDialogType, openFileDialogType, saveFileDialogType];
        foreach (var type in types)
        {
            if (type is null)
            {
                continue;
            }

            var method = FindDeclaredRunDialog(type);
            if (method is not null && !method.IsAbstract && !method.IsGenericMethodDefinition && !methods.Contains(method))
            {
                methods.Add(method);
            }
        }

        return methods;
    }

    private static MethodInfo? FindDeclaredRunDialog(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var method = type.GetMethod("RunDialog", flags, binder: null, types: [typeof(IntPtr)], modifiers: null);
        return method is not null && method.ReturnType == typeof(bool) ? method : null;
    }

    /// <summary>
    /// Harmony prefix: consumes matching <see cref="DialogArm"/> state for WinForms dialogs.
    /// </summary>
    /// <param name="__originalMethod">Intercepted <c>RunDialog(IntPtr)</c> method.</param>
    /// <param name="__instance">Dialog instance.</param>
    /// <param name="__result">Stubbed <c>RunDialog</c> return value.</param>
    /// <returns>
    /// <see langword="false"/> to skip the original dialog when an arm was consumed; otherwise
    /// <see langword="true"/> to run the real dialog.
    /// </returns>
    [SuppressMessage(
        "Style",
        "SA1313:Parameter names should begin with lower-case letter",
        Justification = "Harmony injects __originalMethod / __instance / __result by conventional names."
    )]
    private static bool Prefix(MethodBase __originalMethod, object __instance, ref bool __result)
    {
        if (DialogHookReentrancy.IsActive)
        {
            return true;
        }

        if (!MetadataByMethod.TryGetValue(__originalMethod, out var metadata))
        {
            return true;
        }

        if (metadata.FolderDialogType is not null && metadata.FolderDialogType.IsInstanceOfType(__instance))
        {
            if (!DialogArm.OpenFolder.TryConsumePaths(out var paths, out var canceled))
            {
                return true;
            }

            using (DialogHookReentrancy.Enter())
            {
                if (canceled || paths.Length == 0)
                {
                    __result = false;
                    return false;
                }

                metadata.FolderAccessors!.Apply(__instance, paths);
                __result = true;
                return false;
            }
        }

        if (metadata.OpenFileDialogType is not null && metadata.OpenFileDialogType.IsInstanceOfType(__instance))
        {
            if (!DialogArm.OpenFile.TryConsumePaths(out var paths, out var canceled))
            {
                return true;
            }

            using (DialogHookReentrancy.Enter())
            {
                if (canceled || paths.Length == 0)
                {
                    __result = false;
                    return false;
                }

                metadata.OpenFileAccessors!.Apply(__instance, paths);
                __result = true;
                return false;
            }
        }

        if (metadata.SaveFileDialogType is not null && metadata.SaveFileDialogType.IsInstanceOfType(__instance))
        {
            if (!DialogArm.SaveFile.TryConsume(out var path, out var canceled))
            {
                return true;
            }

            using (DialogHookReentrancy.Enter())
            {
                if (canceled || string.IsNullOrEmpty(path))
                {
                    __result = false;
                    return false;
                }

                metadata.SaveFileAccessors!.Apply(__instance, [path]);
                __result = true;
                return false;
            }
        }

        return true;
    }

    internal sealed class WinFormsMetadata(
        Type? folderDialogType,
        FolderDialogAccessors? folderAccessors,
        Type? openFileDialogType,
        FileDialogAccessors? openFileAccessors,
        Type? saveFileDialogType,
        FileDialogAccessors? saveFileAccessors
    )
    {
        public Type? FolderDialogType { get; } = folderDialogType;

        public FolderDialogAccessors? FolderAccessors { get; } = folderAccessors;

        public Type? OpenFileDialogType { get; } = openFileDialogType;

        public FileDialogAccessors? OpenFileAccessors { get; } = openFileAccessors;

        public Type? SaveFileDialogType { get; } = saveFileDialogType;

        public FileDialogAccessors? SaveFileAccessors { get; } = saveFileAccessors;
    }

    internal sealed class FolderDialogAccessors(
        FieldInfo? selectedPathField,
        FieldInfo? selectedPathsField,
        PropertyInfo? selectedPathProperty,
        PropertyInfo? selectedPathsProperty,
        PropertyInfo? multiselectProperty
    )
    {
        public void Apply(object instance, string[] paths)
        {
            var allowMultiselect = multiselectProperty?.GetValue(instance) is true;
            var effectivePaths = paths.Length > 1 && allowMultiselect ? (string[])paths.Clone() : [paths[0]];

            if (selectedPathsField is not null)
            {
                selectedPathsField.SetValue(instance, effectivePaths);
            }

            if (selectedPathField is not null)
            {
                selectedPathField.SetValue(instance, effectivePaths[0]);
            }

            if (selectedPathsField is null && selectedPathField is null)
            {
                selectedPathProperty?.SetValue(instance, effectivePaths[0]);
                selectedPathsProperty?.SetValue(instance, effectivePaths);
            }
        }
    }

    internal sealed class FileDialogAccessors(
        FieldInfo? fileNamesField,
        PropertyInfo? fileNameProperty,
        PropertyInfo? fileNamesProperty,
        PropertyInfo? multiselectProperty
    )
    {
        public void Apply(object instance, string[] paths)
        {
            var allowMultiselect = multiselectProperty?.GetValue(instance) is true;
            var effectivePaths = paths.Length > 1 && allowMultiselect ? (string[])paths.Clone() : [paths[0]];

            if (fileNamesField is not null)
            {
                fileNamesField.SetValue(instance, effectivePaths);
                return;
            }

            fileNameProperty?.SetValue(instance, effectivePaths[0]);
            fileNamesProperty?.SetValue(instance, effectivePaths);
        }
    }
}
