using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Graft.Instrumentation.Dialogs;
using Graft.Instrumentation.Wpf.Dialogs;
using Microsoft.WindowsAPICodePack.Dialogs;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Verifies zero-dependency reflection-based patches for Windows API Code Pack and WinForms dialogs.
/// </summary>
public sealed class ThirdPartyDialogPatchesTests
{
    /// <summary>
    /// CommonOpenFileDialog folder mode consumes DialogArm.OpenFolder and handles single, multiselect, and cancel.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Reflection fakes for Windows API Code Pack are loaded in the test assembly.
    /// - WpfGraft.Use applies third-party dialog patches outside WpfGraft.Gate.
    ///
    /// Steps:
    /// - Arm single folder path, multiple paths with Multiselect true and false, and cancel.
    /// - Call ShowDialog() and ShowDialog(IntPtr.Zero).
    /// - Call ShowDialog() once while unarmed.
    ///
    /// Expected:
    /// - Armed calls return Ok or Cancel without invoking the real body and populate FileName/FileNames.
    /// - Unarmed call invokes the real body once.
    /// </remarks>
    [StaFact]
    public void CommonOpenFileDialog_FolderMode_ConsumesOpenFolderArm()
    {
        ResetArmsAndUse();
        try
        {
            DialogArm.OpenFolder.ArmPath(@"C:\codepack-folder");
            var single = new CommonOpenFileDialog { IsFolderPicker = true };
            Assert.Equal(CommonFileDialogResult.Ok, single.ShowDialog());
            Assert.Equal(@"C:\codepack-folder", single.FileName);
            Assert.Equal(0, single.RealShowDialogCalls);

            string[] multiPaths = [@"C:\codepack-f1", @"C:\codepack-f2"];
            DialogArm.OpenFolder.ArmPaths(multiPaths);
            var multi = new CommonOpenFileDialog { IsFolderPicker = true, Multiselect = true };
            Assert.Equal(CommonFileDialogResult.Ok, multi.ShowDialog(IntPtr.Zero));
            Assert.Equal(multiPaths, multi.FileNames);
            Assert.Equal(0, multi.RealShowDialogCalls);

            DialogArm.OpenFolder.ArmPaths(multiPaths);
            var nonMulti = new CommonOpenFileDialog { IsFolderPicker = true, Multiselect = false };
            Assert.Equal(CommonFileDialogResult.Ok, nonMulti.ShowDialog());
            Assert.Equal([multiPaths[0]], nonMulti.FileNames);
            Assert.Equal(0, nonMulti.RealShowDialogCalls);

            DialogArm.OpenFolder.ArmCancel();
            var canceled = new CommonOpenFileDialog { IsFolderPicker = true };
            Assert.Equal(CommonFileDialogResult.Cancel, canceled.ShowDialog());
            Assert.Equal(0, canceled.RealShowDialogCalls);
            Assert.Throws<InvalidOperationException>(() => canceled.FileName);

            var unarmed = new CommonOpenFileDialog { IsFolderPicker = true };
            Assert.Equal(CommonFileDialogResult.Cancel, unarmed.ShowDialog());
            Assert.Equal(1, unarmed.RealShowDialogCalls);
        }
        finally
        {
            ResetArms();
        }
    }

    /// <summary>
    /// CommonOpenFileDialog file mode consumes DialogArm.OpenFile and respects Multiselect.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - WpfGraft.Use has installed the CommonFileDialog patch.
    ///
    /// Steps:
    /// - Arm single file path, multiple paths with Multiselect true and false, and cancel.
    /// - Invoke ShowDialog() for each case.
    ///
    /// Expected:
    /// - Each armed call returns the expected CommonFileDialogResult and FileNames without calling the real body.
    /// </remarks>
    [StaFact]
    public void CommonOpenFileDialog_FileMode_ConsumesOpenFileArm()
    {
        ResetArmsAndUse();
        try
        {
            DialogArm.OpenFile.ArmPath(@"C:\codepack-open.txt");
            var single = new CommonOpenFileDialog { IsFolderPicker = false };
            Assert.Equal(CommonFileDialogResult.Ok, single.ShowDialog());
            Assert.Equal(@"C:\codepack-open.txt", single.FileName);
            Assert.Equal(0, single.RealShowDialogCalls);

            string[] multiPaths = [@"C:\codepack-a.txt", @"C:\codepack-b.txt"];
            DialogArm.OpenFile.ArmPaths(multiPaths);
            var multi = new CommonOpenFileDialog { IsFolderPicker = false, Multiselect = true };
            Assert.Equal(CommonFileDialogResult.Ok, multi.ShowDialog());
            Assert.Equal(multiPaths, multi.FileNames);
            Assert.Equal(0, multi.RealShowDialogCalls);

            DialogArm.OpenFile.ArmPaths(multiPaths);
            var nonMulti = new CommonOpenFileDialog { IsFolderPicker = false, Multiselect = false };
            Assert.Equal(CommonFileDialogResult.Ok, nonMulti.ShowDialog());
            Assert.Equal([multiPaths[0]], nonMulti.FileNames);

            DialogArm.OpenFile.ArmCancel();
            var canceled = new CommonOpenFileDialog { IsFolderPicker = false };
            Assert.Equal(CommonFileDialogResult.Cancel, canceled.ShowDialog());
            Assert.Equal(0, canceled.RealShowDialogCalls);
        }
        finally
        {
            ResetArms();
        }
    }

    /// <summary>
    /// CommonSaveFileDialog consumes DialogArm.SaveFile and leaves unarmed calls intact.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - WpfGraft.Use has installed the CommonFileDialog patch.
    ///
    /// Steps:
    /// - Arm save path and call ShowDialog().
    /// - Arm cancel and call ShowDialog().
    /// - Call ShowDialog() unarmed.
    ///
    /// Expected:
    /// - Armed save sets FileName and returns Ok; cancel returns Cancel without running the real body.
    /// - Unarmed call runs the real body once.
    /// </remarks>
    [StaFact]
    public void CommonSaveFileDialog_ConsumesSaveFileArm()
    {
        ResetArmsAndUse();
        try
        {
            DialogArm.SaveFile.ArmPath(@"C:\codepack-save.txt");
            var save = new CommonSaveFileDialog();
            Assert.Equal(CommonFileDialogResult.Ok, save.ShowDialog());
            Assert.Equal(@"C:\codepack-save.txt", save.FileName);
            Assert.Equal(0, save.RealShowDialogCalls);

            DialogArm.SaveFile.ArmCancel();
            var canceled = new CommonSaveFileDialog();
            Assert.Equal(CommonFileDialogResult.Cancel, canceled.ShowDialog());
            Assert.Equal(0, canceled.RealShowDialogCalls);

            var unarmed = new CommonSaveFileDialog();
            Assert.Equal(CommonFileDialogResult.Cancel, unarmed.ShowDialog());
            Assert.Equal(1, unarmed.RealShowDialogCalls);
        }
        finally
        {
            ResetArms();
        }
    }

    /// <summary>
    /// Real System.Windows.Forms dialogs consume DialogArm.OpenFolder, OpenFile, and SaveFile without showing UI.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - WpfGraft.Use runs before touching System.Windows.Forms dialogs so lazy AssemblyLoad patching is active.
    /// - Only armed calls execute ShowDialog so no native UI is ever opened.
    ///
    /// Steps:
    /// - Exercise FolderBrowserDialog (ok, cancel), OpenFileDialog (single, multiselect true/false, cancel), and SaveFileDialog (ok, cancel).
    ///
    /// Expected:
    /// - Each armed call returns DialogResult.OK or DialogResult.Cancel and populates SelectedPath or FileName/FileNames.
    /// </remarks>
    [StaFact]
    public void WinFormsDialogs_RealTypes_ConsumeMatchingArms()
    {
        ResetArmsAndUse();
        try
        {
            ExerciseRealWinFormsDialogs();
        }
        finally
        {
            ResetArms();
        }
    }

    /// <summary>
    /// Fake WinForms dialogs cover unarmed pass-through, .NET 10-style _selectedPaths multiselect, and delegating RunDialog overrides.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Local fake dialog types mimic .NET 10 FolderBrowserDialog (_selectedPaths + Multiselect) and FileDialog overrides.
    ///
    /// Steps:
    /// - Patch the fake types through WinFormsDialogPatch.TryPatchTypes.
    /// - Arm two folder paths with Multiselect true and false, arm cancel, and invoke unarmed.
    /// - Exercise a derived RunDialog override while armed and unarmed.
    ///
    /// Expected:
    /// - Multiselect true populates both paths; Multiselect false populates only the first path.
    /// - Unarmed calls invoke the real RunDialog once.
    /// - Armed derived RunDialog consumes exactly once and does not invoke base.RunDialog.
    /// </remarks>
    [Fact]
    public void WinFormsDialogPatch_FakeDialogs_HandleMultiselectUnarmedAndOverride()
    {
        ResetArms();
        try
        {
            Assert.True(
                WinFormsDialogPatch.TryPatchTypes(
                    typeof(FakeCommonDialog),
                    typeof(FakeFileDialog),
                    typeof(Net10StyleFolderBrowserDialog),
                    typeof(FakeOpenFileDialog),
                    typeof(FakeSaveFileDialog)
                )
            );

            string[] paths = [@"C:\wf10-a", @"C:\wf10-b"];
            DialogArm.OpenFolder.ArmPaths(paths);
            var multi = new Net10StyleFolderBrowserDialog { Multiselect = true };
            Assert.True(multi.InvokeRunDialog());
            Assert.Equal(paths[0], multi.SelectedPath);
            Assert.Equal(paths, multi.SelectedPaths);
            Assert.Equal(0, multi.RealRunDialogCalls);

            DialogArm.OpenFolder.ArmPaths(paths);
            var single = new Net10StyleFolderBrowserDialog { Multiselect = false };
            Assert.True(single.InvokeRunDialog());
            Assert.Equal([paths[0]], single.SelectedPaths);

            DialogArm.OpenFolder.ArmCancel();
            var cancelFolder = new Net10StyleFolderBrowserDialog();
            Assert.False(cancelFolder.InvokeRunDialog());
            Assert.Equal(0, cancelFolder.RealRunDialogCalls);

            var unarmedFolder = new Net10StyleFolderBrowserDialog();
            Assert.False(unarmedFolder.InvokeRunDialog());
            Assert.Equal(1, unarmedFolder.RealRunDialogCalls);

            DialogArm.OpenFile.ArmPath(@"C:\wf-override.txt");
            var openOverride = new FakeOpenFileDialog();
            Assert.True(openOverride.InvokeRunDialog());
            Assert.Equal(@"C:\wf-override.txt", openOverride.FileName);
            Assert.Equal(0, openOverride.BaseRunDialogCalls);
            Assert.Equal(0, openOverride.OverrideRunDialogCalls);
            Assert.False(DialogArm.OpenFile.TryConsume(out _, out _));

            var openUnarmed = new FakeOpenFileDialog();
            Assert.False(openUnarmed.InvokeRunDialog());
            Assert.Equal(1, openUnarmed.OverrideRunDialogCalls);
            Assert.Equal(1, openUnarmed.BaseRunDialogCalls);

            DialogArm.SaveFile.ArmPath(@"C:\wf-save-fake.txt");
            var save = new FakeSaveFileDialog();
            Assert.True(save.InvokeRunDialog());
            Assert.Equal(@"C:\wf-save-fake.txt", save.FileName);
            Assert.Equal(0, save.BaseRunDialogCalls);
        }
        finally
        {
            ResetArms();
        }
    }

    /// <summary>
    /// Absent assemblies, dynamic assemblies, and incompatible signatures are skipped without throwing, and patching is idempotent.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Core library assembly contains neither Code Pack nor WinForms dialog types.
    /// - A dynamic assembly is created with AssemblyBuilderAccess.Run.
    /// - Incompatible nested fake types have wrong property types or missing enum values.
    ///
    /// Steps:
    /// - Invoke TryPatchAssembly on typeof(object).Assembly and on the dynamic assembly.
    /// - Invoke TryPatchAssembly twice on the test assembly after WpfGraft.Use.
    /// - Invoke TryPatchTypes on incompatible Code Pack and WinForms fakes.
    ///
    /// Expected:
    /// - Every absent, dynamic, already-patched, or incompatible call returns false without throwing.
    /// </remarks>
    [Fact]
    public void Patchers_AbsentDynamicIncompatibleAndRepeated_NoOpWithoutThrowing()
    {
        ResetArmsAndUse();

        var absentAssembly = typeof(object).Assembly;
        Assert.False(CommonFileDialogPatch.TryPatchAssembly(absentAssembly));
        Assert.False(WinFormsDialogPatch.TryPatchAssembly(absentAssembly));

        var dynamicAssembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("DynamicDialogProbe"), AssemblyBuilderAccess.Run);
        Assert.True(dynamicAssembly.IsDynamic);
        Assert.False(CommonFileDialogPatch.TryPatchAssembly(dynamicAssembly));
        Assert.False(WinFormsDialogPatch.TryPatchAssembly(dynamicAssembly));

        var testAssembly = typeof(ThirdPartyDialogPatchesTests).Assembly;
        Assert.False(CommonFileDialogPatch.TryPatchAssembly(testAssembly));
        Assert.False(WinFormsDialogPatch.TryPatchAssembly(testAssembly));

        Assert.False(
            CommonFileDialogPatch.TryPatchTypes(
                typeof(IncompatibleCodePackBase),
                typeof(IncompatibleCodePackOpen),
                saveDialogType: null,
                typeof(IncompatibleCodePackResult)
            )
        );
        Assert.False(
            WinFormsDialogPatch.TryPatchTypes(
                typeof(IncompatibleWinFormsBase),
                fileDialogType: null,
                typeof(IncompatibleWinFormsFolder),
                openFileDialogType: null,
                saveFileDialogType: null
            )
        );
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ExerciseRealWinFormsDialogs()
    {
        DialogArm.OpenFolder.ArmPath(@"C:\wf-real-folder");
        using var folder = new System.Windows.Forms.FolderBrowserDialog();
        Assert.Equal(System.Windows.Forms.DialogResult.OK, folder.ShowDialog());
        Assert.Equal(@"C:\wf-real-folder", folder.SelectedPath);

        DialogArm.OpenFolder.ArmCancel();
        using var folderCancel = new System.Windows.Forms.FolderBrowserDialog();
        Assert.Equal(System.Windows.Forms.DialogResult.Cancel, folderCancel.ShowDialog());

        string[] filePaths = [@"C:\wf-real-1.txt", @"C:\wf-real-2.txt"];
        DialogArm.OpenFile.ArmPaths(filePaths);
        using var openMulti = new System.Windows.Forms.OpenFileDialog { Multiselect = true };
        Assert.Equal(System.Windows.Forms.DialogResult.OK, openMulti.ShowDialog());
        Assert.Equal(filePaths[0], openMulti.FileName);
        Assert.Equal(filePaths, openMulti.FileNames);

        DialogArm.OpenFile.ArmPaths(filePaths);
        using var openSingle = new System.Windows.Forms.OpenFileDialog { Multiselect = false };
        Assert.Equal(System.Windows.Forms.DialogResult.OK, openSingle.ShowDialog());
        Assert.Equal([filePaths[0]], openSingle.FileNames);

        DialogArm.OpenFile.ArmCancel();
        using var openCancel = new System.Windows.Forms.OpenFileDialog();
        Assert.Equal(System.Windows.Forms.DialogResult.Cancel, openCancel.ShowDialog());

        DialogArm.SaveFile.ArmPath(@"C:\wf-real-save.txt");
        using var save = new System.Windows.Forms.SaveFileDialog();
        Assert.Equal(System.Windows.Forms.DialogResult.OK, save.ShowDialog());
        Assert.Equal(@"C:\wf-real-save.txt", save.FileName);

        DialogArm.SaveFile.ArmCancel();
        using var saveCancel = new System.Windows.Forms.SaveFileDialog();
        Assert.Equal(System.Windows.Forms.DialogResult.Cancel, saveCancel.ShowDialog());
    }

    private static void ResetArmsAndUse()
    {
        WpfGraft.ResetForTests();
        ResetArms();
        WpfGraft.Use();
    }

    private static void ResetArms()
    {
        DialogArm.OpenFile.Reset();
        DialogArm.SaveFile.Reset();
        DialogArm.OpenFolder.Reset();
    }

    private enum IncompatibleCodePackResult
    {
        Unknown = 0,
    }

    private abstract class FakeCommonDialog
    {
        public bool InvokeRunDialog() => RunDialog(IntPtr.Zero);

        protected abstract bool RunDialog(IntPtr hwndOwner);
    }

    private abstract class FakeFileDialog : FakeCommonDialog
    {
        private string[] _fileNames = [];

        public int BaseRunDialogCalls { get; private set; }

        public string FileName => _fileNames.Length > 0 ? _fileNames[0] : string.Empty;

        protected override bool RunDialog(IntPtr hwndOwner)
        {
            BaseRunDialogCalls++;
            return false;
        }
    }

    private sealed class FakeOpenFileDialog : FakeFileDialog
    {
        public bool Multiselect { get; set; }

        public int OverrideRunDialogCalls { get; private set; }

        protected override bool RunDialog(IntPtr hwndOwner)
        {
            OverrideRunDialogCalls++;
            return base.RunDialog(hwndOwner);
        }
    }

    private sealed class FakeSaveFileDialog : FakeFileDialog { }

    private sealed class Net10StyleFolderBrowserDialog : FakeCommonDialog
    {
        private string[] _selectedPaths = [];

        public bool Multiselect { get; set; }

        public int RealRunDialogCalls { get; private set; }

        public string SelectedPath => _selectedPaths.Length > 0 ? _selectedPaths[0] : string.Empty;

        public string[] SelectedPaths => (string[])_selectedPaths.Clone();

        protected override bool RunDialog(IntPtr hwndOwner)
        {
            RealRunDialogCalls++;
            return false;
        }
    }

    private abstract class IncompatibleCodePackBase
    {
        public IncompatibleCodePackResult ShowDialog() => IncompatibleCodePackResult.Unknown;
    }

    private sealed class IncompatibleCodePackOpen : IncompatibleCodePackBase
    {
        public string IsFolderPicker { get; set; } = string.Empty;
    }

    private abstract class IncompatibleWinFormsBase
    {
        protected abstract string RunDialog(IntPtr hwndOwner);
    }

    private sealed class IncompatibleWinFormsFolder : IncompatibleWinFormsBase
    {
        protected override string RunDialog(IntPtr hwndOwner) => string.Empty;
    }
}
