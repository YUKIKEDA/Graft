using System.Reflection;
using Graft.Instrumentation.Dialogs;
using Microsoft.Win32;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Verifies <see cref="WpfDialogHooks"/> and <see cref="DialogHookResult"/> behavior.
/// </summary>
public sealed class WpfDialogHooksTests
{
    /// <summary>
    /// Register methods reject null targetMethod and null applyResult arguments.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A valid MethodInfo for a sample dialog method.
    ///
    /// Steps:
    /// - Call RegisterOpenFolder, RegisterOpenFile, and RegisterSaveFile with null targetMethod and with null applyResult.
    ///
    /// Expected:
    /// - Each call throws ArgumentNullException.
    /// </remarks>
    [Fact]
    public void Register_NullArguments_ThrowsArgumentNullException()
    {
        var method = typeof(CustomPicker).GetMethod(nameof(CustomPicker.PickFolder))!;

        Assert.Throws<ArgumentNullException>(() => WpfDialogHooks.RegisterOpenFolder(null!, (_, _) => null));
        Assert.Throws<ArgumentNullException>(() => WpfDialogHooks.RegisterOpenFile(null!, (_, _) => null));
        Assert.Throws<ArgumentNullException>(() => WpfDialogHooks.RegisterSaveFile(null!, (_, _) => null));
        Assert.Throws<ArgumentNullException>(() => WpfDialogHooks.RegisterOpenFolder(method, null!));
        Assert.Throws<ArgumentNullException>(() => WpfDialogHooks.RegisterOpenFile(method, null!));
        Assert.Throws<ArgumentNullException>(() => WpfDialogHooks.RegisterSaveFile(method, null!));
    }

    /// <summary>
    /// RegisterOpenFolder, RegisterOpenFile, and RegisterSaveFile intercept armed calls and pass unarmed calls through.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Custom hooks are cleared and all DialogArms are reset.
    ///
    /// Steps:
    /// - Register handlers for open-folder, open-file, and save-file picker methods.
    /// - Invoke each with OK (single/multi), cancel, and unarmed states.
    ///
    /// Expected:
    /// - Armed calls invoke applyResult with expected DialogHookResult and return the stubbed value without running the original method.
    /// - Cancel delivers empty Paths and Path == null.
    /// - Unarmed calls run the original method unchanged.
    /// </remarks>
    [Fact]
    public void Register_FolderFileAndSave_InterceptsArmedAndPassesUnarmedThrough()
    {
        ResetState();
        try
        {
            var folderMethod = typeof(CustomPicker).GetMethod(nameof(CustomPicker.PickFolder))!;
            var fileMethod = typeof(CustomPicker).GetMethod(nameof(CustomPicker.PickFiles))!;
            var saveMethod = typeof(CustomPicker).GetMethod(nameof(CustomPicker.PickSavePath))!;

            DialogHookResult? lastFolderResult = null;
            DialogHookResult? lastFileResult = null;
            DialogHookResult? lastSaveResult = null;

            WpfDialogHooks.RegisterOpenFolder(
                folderMethod,
                (instance, result) =>
                {
                    lastFolderResult = result;
                    var picker = (CustomPicker)instance!;
                    picker.SelectedPaths = result.Paths.ToArray();
                    return !result.Canceled;
                }
            );
            WpfDialogHooks.RegisterOpenFile(
                fileMethod,
                (instance, result) =>
                {
                    lastFileResult = result;
                    var picker = (CustomPicker)instance!;
                    picker.SelectedPaths = result.Paths.ToArray();
                    return !result.Canceled;
                }
            );
            WpfDialogHooks.RegisterSaveFile(
                saveMethod,
                (instance, result) =>
                {
                    lastSaveResult = result;
                    var picker = (CustomPicker)instance!;
                    picker.SelectedPaths = result.Path is null ? [] : [result.Path];
                    return !result.Canceled;
                }
            );

            var picker = new CustomPicker();

            DialogArm.OpenFolder.ArmPath(@"C:\hook-folder");
            Assert.True(picker.PickFolder());
            Assert.Equal(@"C:\hook-folder", lastFolderResult?.Path);
            Assert.Equal([@"C:\hook-folder"], picker.SelectedPaths);
            Assert.Equal(0, picker.RealCalls);

            DialogArm.OpenFolder.ArmCancel();
            Assert.False(picker.PickFolder());
            Assert.True(lastFolderResult?.Canceled);
            Assert.Empty(lastFolderResult?.Paths ?? []);
            Assert.Null(lastFolderResult?.Path);

            Assert.False(picker.PickFolder());
            Assert.Equal(1, picker.RealCalls);

            string[] files = [@"C:\hook-1.txt", @"C:\hook-2.txt"];
            DialogArm.OpenFile.ArmPaths(files);
            Assert.True(picker.PickFiles());
            Assert.Equal(files[0], lastFileResult?.Path);
            Assert.Equal(files, lastFileResult?.Paths);
            Assert.Equal(files, picker.SelectedPaths);
            Assert.Equal(1, picker.RealCalls);

            DialogArm.SaveFile.ArmPath(@"C:\hook-save.txt");
            Assert.True(picker.PickSavePath());
            Assert.Equal(@"C:\hook-save.txt", lastSaveResult?.Path);
            Assert.Equal([@"C:\hook-save.txt"], lastSaveResult?.Paths);
            Assert.Equal(1, picker.RealCalls);

            DialogArm.SaveFile.ArmCancel();
            Assert.False(picker.PickSavePath());
            Assert.True(lastSaveResult?.Canceled);
            Assert.Empty(lastSaveResult?.Paths ?? []);
            Assert.Null(lastSaveResult?.Path);
        }
        finally
        {
            ResetState();
        }
    }

    /// <summary>
    /// Static factory methods receive a null instance and void methods skip their body without touching a return value.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Custom hooks are cleared and DialogArms are reset.
    ///
    /// Steps:
    /// - Register OpenFolder on a static method returning string? and on a void instance method.
    /// - Invoke both while armed and once unarmed.
    ///
    /// Expected:
    /// - Static method callback receives null instance and returns the stubbed path.
    /// - Void method skips its original body when armed and runs its original body when unarmed.
    /// </remarks>
    [Fact]
    public void Register_StaticAndVoidMethods_WorkCorrectly()
    {
        ResetState();
        try
        {
            var staticMethod = typeof(CustomPicker).GetMethod(nameof(CustomPicker.StaticPickFolder))!;
            var voidMethod = typeof(CustomPicker).GetMethod(nameof(CustomPicker.PickFolderVoid))!;
            object? observedInstance = new();
            string? observedVoidPath = null;

            WpfDialogHooks.RegisterOpenFolder(
                staticMethod,
                (instance, result) =>
                {
                    observedInstance = instance;
                    return result.Canceled ? null : result.Path;
                }
            );
            WpfDialogHooks.RegisterOpenFolder(
                voidMethod,
                (_, result) =>
                {
                    observedVoidPath = result.Path;
                    return "ignored";
                }
            );

            DialogArm.OpenFolder.ArmPath(@"C:\static-folder");
            Assert.Equal(@"C:\static-folder", CustomPicker.StaticPickFolder());
            Assert.Null(observedInstance);

            var picker = new CustomPicker();
            DialogArm.OpenFolder.ArmPath(@"C:\void-folder");
            picker.PickFolderVoid();
            Assert.Equal(@"C:\void-folder", observedVoidPath);
            Assert.Equal(0, picker.RealCalls);

            picker.PickFolderVoid();
            Assert.Equal(1, picker.RealCalls);
        }
        finally
        {
            ResetState();
        }
    }

    /// <summary>
    /// Re-entrant calls during hook execution do not consume a second armed result.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Outer and inner methods are registered on OpenFolder.
    /// - Outer callback invokes the inner method while another OpenFolder arm is pending.
    ///
    /// Steps:
    /// - Arm OpenFolder and invoke OuterPick, whose callback re-arms OpenFolder and calls InnerPick.
    /// - Call TryConsumeOpenFolder afterward.
    ///
    /// Expected:
    /// - InnerPick runs its original body instead of consuming the second arm.
    /// - TryConsumeOpenFolder afterward retrieves the second arm intact.
    /// </remarks>
    [Fact]
    public void Register_ReentrantCall_DoesNotDoubleConsumeArm()
    {
        ResetState();
        try
        {
            var outerMethod = typeof(CustomPicker).GetMethod(nameof(CustomPicker.OuterPick))!;
            var innerMethod = typeof(CustomPicker).GetMethod(nameof(CustomPicker.InnerPick))!;
            var picker = new CustomPicker();

            WpfDialogHooks.RegisterOpenFolder(
                innerMethod,
                (_, _) =>
                {
                    Assert.Fail("InnerPick must not consume an arm while OuterPick is applying a result.");
                    return true;
                }
            );
            WpfDialogHooks.RegisterOpenFolder(
                outerMethod,
                (instance, result) =>
                {
                    DialogArm.OpenFolder.ArmPath(@"C:\second-arm");
                    var innerRanOriginal = !((CustomPicker)instance!).InnerPick();
                    Assert.True(innerRanOriginal);
                    return result.Path == @"C:\first-arm";
                }
            );

            DialogArm.OpenFolder.ArmPath(@"C:\first-arm");
            Assert.True(picker.OuterPick());
            Assert.Equal(1, picker.InnerOriginalCalls);

            Assert.True(WpfDialogHooks.TryConsumeOpenFolder(out var remainingPaths, out var canceled));
            Assert.False(canceled);
            Assert.Equal([@"C:\second-arm"], remainingPaths);
        }
        finally
        {
            ResetState();
        }
    }

    /// <summary>
    /// Clear unpatches custom hooks, keeps built-in patches active, and WpfGraft.ResetForTests calls Clear automatically.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - WpfGraft.Use has installed built-in patches.
    /// - A custom hook is registered on CustomPicker.PickFolder.
    ///
    /// Steps:
    /// - Call WpfDialogHooks.Clear(), arm OpenFolder, and invoke CustomPicker.PickFolder().
    /// - Verify built-in OpenFileDialog still intercepts DialogArm.OpenFile.
    /// - Re-register the custom hook, call WpfGraft.ResetForTests(), arm OpenFolder, and invoke CustomPicker.PickFolder().
    ///
    /// Expected:
    /// - After Clear and after ResetForTests, CustomPicker.PickFolder executes its original body even while armed.
    /// - Built-in OpenFileDialog remains patched after Clear.
    /// </remarks>
    [StaFact]
    public void Clear_AndResetForTests_UnpatchesCustomHooksButKeepsBuiltInPatches()
    {
        ResetState();
        WpfGraft.Use();
        try
        {
            var method = typeof(CustomPicker).GetMethod(nameof(CustomPicker.PickFolder))!;
            var picker = new CustomPicker();

            WpfDialogHooks.RegisterOpenFolder(method, (_, _) => true);
            WpfDialogHooks.RegisterOpenFolder(method, (_, _) => true);
            WpfDialogHooks.Clear();

            DialogArm.OpenFolder.ArmPath(@"C:\after-clear");
            Assert.False(picker.PickFolder());
            Assert.Equal(1, picker.RealCalls);
            Assert.True(WpfDialogHooks.TryConsumeOpenFolder(out _, out _));

            DialogArm.OpenFile.ArmPath(@"C:\builtin-still-active.txt");
            var builtIn = new OpenFileDialog();
            Assert.True(builtIn.ShowDialog());
            Assert.Equal(@"C:\builtin-still-active.txt", builtIn.FileName);

            WpfDialogHooks.RegisterOpenFolder(method, (_, _) => true);
            WpfGraft.ResetForTests();

            DialogArm.OpenFolder.ArmPath(@"C:\after-reset");
            Assert.False(picker.PickFolder());
            Assert.Equal(2, picker.RealCalls);
        }
        finally
        {
            ResetState();
        }
    }

    /// <summary>
    /// TryConsume helper methods consume their matching DialogArm one-shot and return false when unarmed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - All DialogArms are reset.
    ///
    /// Steps:
    /// - Arm OpenFolder, OpenFile, and SaveFile sequentially and consume each twice via WpfDialogHooks.
    ///
    /// Expected:
    /// - First consume returns true with the armed values; second returns false.
    /// </remarks>
    [Fact]
    public void TryConsumeHelpers_ConsumeMatchingArmsOneShot()
    {
        ResetState();
        try
        {
            DialogArm.OpenFolder.ArmPaths([@"C:\f1", @"C:\f2"]);
            Assert.True(WpfDialogHooks.TryConsumeOpenFolder(out var folders, out var folderCanceled));
            Assert.False(folderCanceled);
            Assert.Equal([@"C:\f1", @"C:\f2"], folders);
            Assert.False(WpfDialogHooks.TryConsumeOpenFolder(out _, out _));

            DialogArm.OpenFile.ArmPath(@"C:\open.txt");
            Assert.True(WpfDialogHooks.TryConsumeOpenFile(out var files, out var fileCanceled));
            Assert.False(fileCanceled);
            Assert.Equal([@"C:\open.txt"], files);
            Assert.False(WpfDialogHooks.TryConsumeOpenFile(out _, out _));

            DialogArm.SaveFile.ArmPath(@"C:\save.txt");
            Assert.True(WpfDialogHooks.TryConsumeSaveFile(out var savePath, out var saveCanceled));
            Assert.False(saveCanceled);
            Assert.Equal(@"C:\save.txt", savePath);
            Assert.False(WpfDialogHooks.TryConsumeSaveFile(out _, out _));
        }
        finally
        {
            ResetState();
        }
    }

    private static void ResetState()
    {
        WpfDialogHooks.Clear();
        DialogArm.OpenFile.Reset();
        DialogArm.SaveFile.Reset();
        DialogArm.OpenFolder.Reset();
    }

    private sealed class CustomPicker
    {
        public int RealCalls { get; private set; }

        public int InnerOriginalCalls { get; private set; }

        public string[] SelectedPaths { get; set; } = [];

        public static string? StaticPickFolder() => "real-static";

        public bool PickFolder()
        {
            RealCalls++;
            return false;
        }

        public bool PickFiles()
        {
            RealCalls++;
            return false;
        }

        public bool PickSavePath()
        {
            RealCalls++;
            return false;
        }

        public void PickFolderVoid()
        {
            RealCalls++;
        }

        public bool OuterPick() => false;

        public bool InnerPick()
        {
            InnerOriginalCalls++;
            return false;
        }
    }
}
