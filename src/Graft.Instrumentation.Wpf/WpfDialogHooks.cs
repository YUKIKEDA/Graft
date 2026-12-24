using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Graft.Instrumentation.Dialogs;
using Graft.Instrumentation.Wpf.Dialogs;
using HarmonyLib;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Custom Harmony dialog hook registration API for pickers not covered by built-in reflection patches.
/// </summary>
/// <remarks>
/// Call from the app under test inside <c>GRAFT_TEST</c>.
/// Registered handlers consume the corresponding <see cref="DialogArm"/> when armed and otherwise
/// let the original dialog method execute unchanged.
/// </remarks>
public static class WpfDialogHooks
{
    private const string HarmonyId = "Graft.Instrumentation.Wpf.CustomDialogHooks";
    private static readonly object Gate = new();
    private static readonly Dictionary<MethodBase, HookRegistration> Handlers = [];
    private static readonly HashSet<MethodBase> PatchedMethods = [];
    private static readonly MethodInfo VoidPrefixMethod = typeof(WpfDialogHooks).GetMethod(
        nameof(VoidPrefix),
        BindingFlags.Static | BindingFlags.NonPublic
    )!;

    private static readonly MethodInfo ValuePrefixMethod = typeof(WpfDialogHooks).GetMethod(
        nameof(ValuePrefix),
        BindingFlags.Static | BindingFlags.NonPublic
    )!;

    private static Harmony? _harmony;

    /// <summary>
    /// Registers a Harmony prefix on <paramref name="targetMethod"/> that consumes <see cref="DialogArm.OpenFolder"/>.
    /// </summary>
    /// <param name="targetMethod">Dialog method to intercept.</param>
    /// <param name="applyResult">Callback that applies the consumed result and returns the stubbed return value.</param>
    public static void RegisterOpenFolder(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult) =>
        Register(DialogHookKind.OpenFolder, targetMethod, applyResult);

    /// <summary>
    /// Registers a Harmony prefix on <paramref name="targetMethod"/> that consumes <see cref="DialogArm.OpenFile"/>.
    /// </summary>
    /// <param name="targetMethod">Dialog method to intercept.</param>
    /// <param name="applyResult">Callback that applies the consumed result and returns the stubbed return value.</param>
    public static void RegisterOpenFile(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult) =>
        Register(DialogHookKind.OpenFile, targetMethod, applyResult);

    /// <summary>
    /// Registers a Harmony prefix on <paramref name="targetMethod"/> that consumes <see cref="DialogArm.SaveFile"/>.
    /// </summary>
    /// <param name="targetMethod">Dialog method to intercept.</param>
    /// <param name="applyResult">Callback that applies the consumed result and returns the stubbed return value.</param>
    public static void RegisterSaveFile(MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult) =>
        Register(DialogHookKind.SaveFile, targetMethod, applyResult);

    /// <summary>
    /// Tries to consume a pending <see cref="DialogArm.OpenFolder"/> arm.
    /// </summary>
    /// <param name="paths">Selected folder paths when not canceled; otherwise empty.</param>
    /// <param name="canceled"><see langword="true"/> when armed for cancel.</param>
    /// <returns><see langword="true"/> when an arm was consumed.</returns>
    public static bool TryConsumeOpenFolder(out string[] paths, out bool canceled) => DialogArm.OpenFolder.TryConsumePaths(out paths, out canceled);

    /// <summary>
    /// Tries to consume a pending <see cref="DialogArm.OpenFile"/> arm.
    /// </summary>
    /// <param name="paths">Selected file paths when not canceled; otherwise empty.</param>
    /// <param name="canceled"><see langword="true"/> when armed for cancel.</param>
    /// <returns><see langword="true"/> when an arm was consumed.</returns>
    public static bool TryConsumeOpenFile(out string[] paths, out bool canceled) => DialogArm.OpenFile.TryConsumePaths(out paths, out canceled);

    /// <summary>
    /// Tries to consume a pending <see cref="DialogArm.SaveFile"/> arm.
    /// </summary>
    /// <param name="path">Selected save path when not canceled; otherwise <see langword="null"/>.</param>
    /// <param name="canceled"><see langword="true"/> when armed for cancel.</param>
    /// <returns><see langword="true"/> when an arm was consumed.</returns>
    public static bool TryConsumeSaveFile(out string? path, out bool canceled) => DialogArm.SaveFile.TryConsume(out path, out canceled);

    /// <summary>
    /// Unpatches all custom hooks registered via <see cref="WpfDialogHooks"/> and clears the handler table.
    /// </summary>
    /// <remarks>
    /// Built-in Harmony dialog patches stay installed.
    /// </remarks>
    public static void Clear()
    {
        lock (Gate)
        {
            Handlers.Clear();
            PatchedMethods.Clear();
            _harmony?.UnpatchAll(HarmonyId);
        }
    }

    private static void Register(DialogHookKind kind, MethodBase targetMethod, Func<object?, DialogHookResult, object?> applyResult)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        ArgumentNullException.ThrowIfNull(applyResult);

        lock (Gate)
        {
            if (!PatchedMethods.Contains(targetMethod))
            {
                _harmony ??= new Harmony(HarmonyId);
                var isVoid = targetMethod is ConstructorInfo || (targetMethod is MethodInfo methodInfo && methodInfo.ReturnType == typeof(void));
                var prefix = new HarmonyMethod(isVoid ? VoidPrefixMethod : ValuePrefixMethod);
                _harmony.Patch(targetMethod, prefix: prefix);
                PatchedMethods.Add(targetMethod);
            }

            Handlers[targetMethod] = new HookRegistration(kind, applyResult);
        }
    }

    [SuppressMessage(
        "Style",
        "SA1313:Parameter names should begin with lower-case letter",
        Justification = "Harmony injects __originalMethod / __instance by conventional names."
    )]
    private static bool VoidPrefix(MethodBase __originalMethod, object? __instance) => ExecutePrefix(__originalMethod, __instance, out _);

    [SuppressMessage(
        "Style",
        "SA1313:Parameter names should begin with lower-case letter",
        Justification = "Harmony injects __originalMethod / __instance / __result by conventional names."
    )]
    private static bool ValuePrefix(MethodBase __originalMethod, object? __instance, ref object? __result)
    {
        if (!ExecutePrefix(__originalMethod, __instance, out var stubResult))
        {
            __result = stubResult;
            return false;
        }

        return true;
    }

    private static bool ExecutePrefix(MethodBase originalMethod, object? instance, out object? stubResult)
    {
        stubResult = null;
        if (DialogHookReentrancy.IsActive)
        {
            return true;
        }

        HookRegistration? registration;
        lock (Gate)
        {
            Handlers.TryGetValue(originalMethod, out registration);
        }

        if (registration is null || !TryConsume(registration.Kind, out var result))
        {
            return true;
        }

        // Invoke callback outside Gate so it can safely call Clear or register additional hooks.
        using (DialogHookReentrancy.Enter())
        {
            stubResult = registration.ApplyResult(instance, result);
        }

        return false;
    }

    private static bool TryConsume(DialogHookKind kind, out DialogHookResult result)
    {
        switch (kind)
        {
            case DialogHookKind.OpenFolder:
                if (!TryConsumeOpenFolder(out var folderPaths, out var folderCanceled))
                {
                    result = default;
                    return false;
                }

                result = folderCanceled || folderPaths.Length == 0 ? new DialogHookResult(true, []) : new DialogHookResult(false, folderPaths);
                return true;

            case DialogHookKind.OpenFile:
                if (!TryConsumeOpenFile(out var filePaths, out var fileCanceled))
                {
                    result = default;
                    return false;
                }

                result = fileCanceled || filePaths.Length == 0 ? new DialogHookResult(true, []) : new DialogHookResult(false, filePaths);
                return true;

            case DialogHookKind.SaveFile:
                if (!TryConsumeSaveFile(out var savePath, out var saveCanceled))
                {
                    result = default;
                    return false;
                }

                result = saveCanceled || string.IsNullOrEmpty(savePath) ? new DialogHookResult(true, []) : new DialogHookResult(false, [savePath]);
                return true;

            default:
                result = default;
                return false;
        }
    }

    private enum DialogHookKind
    {
        OpenFolder,
        OpenFile,
        SaveFile,
    }

    private sealed record HookRegistration(DialogHookKind Kind, Func<object?, DialogHookResult, object?> ApplyResult);
}
