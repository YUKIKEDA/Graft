using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Graft.Instrumentation.Dialogs;
using HarmonyLib;
using Microsoft.Win32;

namespace Graft.Instrumentation.Wpf.Dialogs;

/// <summary>
/// Harmony prefix on <c>CommonItemDialog.RunDialog</c> for OpenFile / SaveFile / OpenFolder arms.
/// </summary>
/// <remarks>
/// On modern .NET, these dialogs implement <c>RunDialog</c> via <c>Microsoft.Win32.CommonItemDialog</c>.
/// Patches that <c>bool</c>-returning method instead of <c>ShowDialog</c> (<c>bool?</c>)
/// to avoid Harmony ABI issues with nullable value-type returns.
/// When an arm is consumed, <c>CheckFileExists</c>, <c>CheckPathExists</c>, <c>DefaultExt</c>, and
/// <c>AddExtension</c> are intentionally bypassed as default test-seam behavior so tests can arm
/// synthetic paths without creating files on disk.
/// </remarks>
internal static class CommonItemDialogPatch
{
    private const string HarmonyId = "Graft.Instrumentation.Wpf.CommonItemDialog";
    private static readonly object Gate = new();
    private static bool _applied;

    /// <summary>
    /// Applies the RunDialog prefix once per process, rolling back if patching throws.
    /// </summary>
    public static void Apply()
    {
        Harmony? harmony = null;
        HarmonyPatchOnce.Run(
            Gate,
            ref _applied,
            apply: () =>
            {
                harmony = new Harmony(HarmonyId);
                var runDialog = ResolveRunDialogMethod();
                if (runDialog is null)
                {
                    throw new InvalidOperationException("Could not locate CommonItemDialog/FileDialog.RunDialog(IntPtr) for file dialog seam.");
                }

                harmony.Patch(
                    runDialog,
                    prefix: new HarmonyMethod(typeof(CommonItemDialogPatch).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic)!)
                );
            },
            rollback: () => harmony?.UnpatchAll(HarmonyId)
        );
    }

    private static readonly FieldInfo? ItemNamesField = ResolveItemNamesField();

    private static MethodInfo? ResolveRunDialogMethod()
    {
        var commonItemDialog = AccessTools.TypeByName("Microsoft.Win32.CommonItemDialog");
        if (commonItemDialog is not null)
        {
            var method = AccessTools.Method(commonItemDialog, "RunDialog", [typeof(IntPtr)]);
            if (method is not null)
            {
                return method;
            }
        }

        return AccessTools.Method(typeof(FileDialog), "RunDialog", [typeof(IntPtr)]);
    }

    private static FieldInfo? ResolveItemNamesField()
    {
        var commonItemDialog = AccessTools.TypeByName("Microsoft.Win32.CommonItemDialog");
        if (commonItemDialog is not null)
        {
            var field = AccessTools.Field(commonItemDialog, "_itemNames");
            if (field is not null)
            {
                return field;
            }
        }

        return AccessTools.Field(typeof(FileDialog), "_fileNames");
    }

    /// <summary>
    /// Harmony prefix: when a file/folder arm is pending, stub the dialog result.
    /// </summary>
    /// <param name="__instance">Dialog instance.</param>
    /// <param name="__result">Stubbed RunDialog result when skipping the original.</param>
    /// <returns>
    /// <see langword="false"/> to skip the original when an arm was consumed; otherwise
    /// <see langword="true"/> to run the real dialog.
    /// </returns>
    [SuppressMessage(
        "Style",
        "SA1313:Parameter names should begin with lower-case letter",
        Justification = "Harmony injects __instance / __result by conventional names."
    )]
    private static bool Prefix(object __instance, ref bool __result)
    {
        if (__instance is OpenFileDialog open)
        {
            return TryApplyOpenFileArm(open, ref __result);
        }

        if (__instance is SaveFileDialog save)
        {
            return TryApplyFileArm(save, DialogArm.SaveFile.TryConsume, ref __result);
        }

        if (__instance is OpenFolderDialog folder)
        {
            return TryApplyFolderArm(folder, ref __result);
        }

        return true;
    }

    private static bool TryApplyOpenFileArm(OpenFileDialog dialog, ref bool result)
    {
        if (!DialogArm.OpenFile.TryConsumePaths(out var paths, out var canceled))
        {
            return true;
        }

        if (canceled)
        {
            result = false;
            return false;
        }

        dialog.FileName = paths[0];
        if (paths.Length > 1 && dialog.Multiselect)
        {
            if (ItemNamesField is null)
            {
                throw new InvalidOperationException("Could not locate CommonItemDialog._itemNames or FileDialog._fileNames for multiselect seam.");
            }

            ItemNamesField.SetValue(dialog, (string[])paths.Clone());
        }

        result = true;
        return false;
    }

    private static bool TryApplyFileArm(FileDialog dialog, TryConsumeArm tryConsume, ref bool result)
    {
        if (!tryConsume(out var path, out var canceled))
        {
            return true;
        }

        if (canceled)
        {
            result = false;
            return false;
        }

        dialog.FileName = path!;
        result = true;
        return false;
    }

    private static bool TryApplyFolderArm(OpenFolderDialog dialog, ref bool result)
    {
        if (!DialogArm.OpenFolder.TryConsumePaths(out var paths, out var canceled))
        {
            return true;
        }

        if (canceled)
        {
            result = false;
            return false;
        }

        dialog.FolderName = paths[0];
        if (paths.Length > 1 && dialog.Multiselect)
        {
            if (ItemNamesField is null)
            {
                throw new InvalidOperationException("Could not locate CommonItemDialog._itemNames or FileDialog._fileNames for multiselect seam.");
            }

            ItemNamesField.SetValue(dialog, (string[])paths.Clone());
        }

        result = true;
        return false;
    }

    private delegate bool TryConsumeArm(out string? path, out bool canceled);
}
