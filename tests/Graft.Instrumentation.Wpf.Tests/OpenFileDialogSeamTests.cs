using Graft.Instrumentation.Dialogs;
using Graft.Instrumentation.Wpf;
using Microsoft.Win32;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Verifies the shared Harmony <c>CommonItemDialog.RunDialog</c> OpenFile arm seam.
/// </summary>
public sealed class OpenFileDialogSeamTests
{
    /// <summary>
    /// Armed path makes <see cref="OpenFileDialog.ShowDialog()"/> return OK without UI.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the RunDialog patch
    ///
    /// Steps:
    /// - DialogArm.OpenFile.ArmPath
    /// - OpenFileDialog.ShowDialog
    ///
    /// Expected:
    /// - Result is true and FileName matches the arm
    /// </remarks>
    [StaFact]
    public void ArmPath_ShowDialog_ReturnsArmedFileName()
    {
        WpfGraft.ResetForTests();
        DialogArm.OpenFile.Reset();
        WpfGraft.Use();

        const string path = @"C:\graft-seam-ok.txt";
        DialogArm.OpenFile.ArmPath(path);

        var dialog = new OpenFileDialog();
        var result = dialog.ShowDialog();

        Assert.True(result);
        Assert.Equal(path, dialog.FileName);
    }

    /// <summary>
    /// Armed cancel makes <see cref="OpenFileDialog.ShowDialog()"/> return false without UI.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the RunDialog patch
    ///
    /// Steps:
    /// - DialogArm.OpenFile.ArmCancel
    /// - OpenFileDialog.ShowDialog
    ///
    /// Expected:
    /// - Result is false
    /// </remarks>
    [StaFact]
    public void ArmCancel_ShowDialog_ReturnsFalse()
    {
        WpfGraft.ResetForTests();
        DialogArm.OpenFile.Reset();
        WpfGraft.Use();

        DialogArm.OpenFile.ArmCancel();

        var dialog = new OpenFileDialog();
        var result = dialog.ShowDialog();

        Assert.False(result);
    }

    /// <summary>
    /// OpenFile arm is one-shot: a second TryConsume reports unarmed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - All dialog and MessageBox arms reset
    ///
    /// Steps:
    /// - Arm OpenFile with a path and consume twice
    /// - Arm OpenFile for cancel and consume twice
    ///
    /// Expected:
    /// - First TryConsume returns true with the armed state
    /// - Second TryConsume returns false with null path and canceled=false
    /// </remarks>
    [StaFact]
    public void TryConsume_OneShot_SecondCallReturnsUnarmed()
    {
        DialogArm.OpenFile.Reset();
        try
        {
            DialogArm.OpenFile.ArmPath(@"C:\graft-oneshot.txt");
            Assert.True(DialogArm.OpenFile.TryConsume(out var firstPath, out var firstCanceled));
            Assert.Equal(@"C:\graft-oneshot.txt", firstPath);
            Assert.False(firstCanceled);

            Assert.False(DialogArm.OpenFile.TryConsume(out var secondPath, out var secondCanceled));
            Assert.Null(secondPath);
            Assert.False(secondCanceled);

            DialogArm.OpenFile.ArmCancel();
            Assert.True(DialogArm.OpenFile.TryConsume(out var cancelPath, out var canceled));
            Assert.Null(cancelPath);
            Assert.True(canceled);

            Assert.False(DialogArm.OpenFile.TryConsume(out var afterCancelPath, out var afterCancel));
            Assert.Null(afterCancelPath);
            Assert.False(afterCancel);
        }
        finally
        {
            DialogArm.OpenFile.Reset();
        }
    }

    /// <summary>
    /// Arming OpenFile does not arm SaveFile, OpenFolder, or MessageBox.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - All dialog and MessageBox arms reset
    ///
    /// Steps:
    /// - Arm DialogArm.OpenFile
    /// - TryConsume on SaveFile, OpenFolder, and MessageBoxArm
    /// - TryConsume on OpenFile
    ///
    /// Expected:
    /// - Other arms report false (unarmed)
    /// - OpenFile arm remains intact until consumed
    /// </remarks>
    [StaFact]
    public void ArmOpenFile_DoesNotAffectOtherArms()
    {
        DialogArm.OpenFile.Reset();
        DialogArm.SaveFile.Reset();
        DialogArm.OpenFolder.Reset();
        MessageBoxArm.Reset();
        try
        {
            DialogArm.OpenFile.ArmPath(@"C:\graft-isolated-open.txt");

            Assert.False(DialogArm.SaveFile.TryConsume(out _, out _));
            Assert.False(DialogArm.OpenFolder.TryConsume(out _, out _));
            Assert.False(MessageBoxArm.TryConsume(out _));

            Assert.True(DialogArm.OpenFile.TryConsume(out var path, out var canceled));
            Assert.Equal(@"C:\graft-isolated-open.txt", path);
            Assert.False(canceled);
        }
        finally
        {
            DialogArm.OpenFile.Reset();
            DialogArm.SaveFile.Reset();
            DialogArm.OpenFolder.Reset();
            MessageBoxArm.Reset();
        }
    }

    /// <summary>
    /// Armed multiple paths populate both FileName and FileNames when Multiselect is true.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the RunDialog patch.
    ///
    /// Steps:
    /// - DialogArm.OpenFile.ArmPaths with two paths.
    /// - ShowDialog on an OpenFileDialog with Multiselect = true.
    ///
    /// Expected:
    /// - Result is true, FileName is the first path, and FileNames contains both armed paths in order.
    /// </remarks>
    [StaFact]
    public void ArmPaths_MultiselectTrue_SetsFileNameAndFileNames()
    {
        WpfGraft.ResetForTests();
        DialogArm.OpenFile.Reset();
        WpfGraft.Use();

        string[] paths = [@"C:\graft-multi-1.txt", @"C:\graft-multi-2.txt"];
        DialogArm.OpenFile.ArmPaths(paths);

        var dialog = new OpenFileDialog { Multiselect = true };
        var result = dialog.ShowDialog();

        Assert.True(result);
        Assert.Equal(paths[0], dialog.FileName);
        Assert.Equal(paths, dialog.FileNames);
    }

    /// <summary>
    /// Armed multiple paths set only the first path when Multiselect is false.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the RunDialog patch.
    ///
    /// Steps:
    /// - DialogArm.OpenFile.ArmPaths with two paths.
    /// - ShowDialog on an OpenFileDialog with Multiselect = false.
    ///
    /// Expected:
    /// - Result is true, FileName is the first path, and FileNames contains only the first path.
    /// </remarks>
    [StaFact]
    public void ArmPaths_MultiselectFalse_SetsOnlyFirstPath()
    {
        WpfGraft.ResetForTests();
        DialogArm.OpenFile.Reset();
        WpfGraft.Use();

        string[] paths = [@"C:\graft-single-1.txt", @"C:\graft-single-2.txt"];
        DialogArm.OpenFile.ArmPaths(paths);

        var dialog = new OpenFileDialog { Multiselect = false };
        var result = dialog.ShowDialog();

        Assert.True(result);
        Assert.Equal(paths[0], dialog.FileName);
        Assert.Equal([paths[0]], dialog.FileNames);
    }
}
