using Graft.Instrumentation.Dialogs;
using Graft.Instrumentation.Wpf;
using Microsoft.Win32;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Verifies the Harmony <c>CommonItemDialog.RunDialog</c> OpenFolder arm seam.
/// </summary>
public sealed class OpenFolderDialogSeamTests
{
    /// <summary>
    /// Armed path makes <see cref="OpenFolderDialog.ShowDialog()"/> return OK without UI.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the RunDialog patch
    ///
    /// Steps:
    /// - DialogArm.OpenFolder.ArmPath
    /// - OpenFolderDialog.ShowDialog
    ///
    /// Expected:
    /// - Result is true and FolderName matches the arm
    /// </remarks>
    [StaFact]
    public void ArmPath_ShowDialog_ReturnsArmedFolderName()
    {
        WpfGraft.ResetForTests();
        DialogArm.OpenFolder.Reset();
        WpfGraft.Use();

        const string path = @"C:\graft-seam-folder-ok";
        DialogArm.OpenFolder.ArmPath(path);

        var dialog = new OpenFolderDialog();
        var result = dialog.ShowDialog();

        Assert.True(result);
        Assert.Equal(path, dialog.FolderName);
    }

    /// <summary>
    /// Armed multiselect paths populate both FolderName and FolderNames when Multiselect is true.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the RunDialog patch
    /// - DialogArm.OpenFolder armed with two folder paths
    ///
    /// Steps:
    /// - OpenFolderDialog { Multiselect = true }.ShowDialog()
    ///
    /// Expected:
    /// - Returns true, FolderName is the first path, and FolderNames matches both armed paths
    /// </remarks>
    [StaFact]
    public void ArmPaths_MultiselectTrue_SetsFolderNameAndFolderNames()
    {
        WpfGraft.ResetForTests();
        DialogArm.OpenFolder.Reset();
        WpfGraft.Use();

        string[] paths = [@"C:\graft-seam-folder-a", @"C:\graft-seam-folder-b"];
        DialogArm.OpenFolder.ArmPaths(paths);

        var dialog = new OpenFolderDialog { Multiselect = true };
        var result = dialog.ShowDialog();

        Assert.True(result);
        Assert.Equal(paths[0], dialog.FolderName);
        Assert.Equal(paths, dialog.FolderNames);
    }

    /// <summary>
    /// Armed multiselect paths set only the first FolderName when Multiselect is false.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the RunDialog patch
    /// - DialogArm.OpenFolder armed with two folder paths
    ///
    /// Steps:
    /// - OpenFolderDialog { Multiselect = false }.ShowDialog()
    ///
    /// Expected:
    /// - Returns true and FolderNames contains only the first path
    /// </remarks>
    [StaFact]
    public void ArmPaths_MultiselectFalse_SetsOnlyFirstPath()
    {
        WpfGraft.ResetForTests();
        DialogArm.OpenFolder.Reset();
        WpfGraft.Use();

        string[] paths = [@"C:\graft-seam-folder-a", @"C:\graft-seam-folder-b"];
        DialogArm.OpenFolder.ArmPaths(paths);

        var dialog = new OpenFolderDialog { Multiselect = false };
        var result = dialog.ShowDialog();

        Assert.True(result);
        Assert.Equal(paths[0], dialog.FolderName);
        Assert.Equal([paths[0]], dialog.FolderNames);
    }

    /// <summary>
    /// Armed cancel makes <see cref="OpenFolderDialog.ShowDialog()"/> return false without UI.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the RunDialog patch
    ///
    /// Steps:
    /// - DialogArm.OpenFolder.ArmCancel
    /// - OpenFolderDialog.ShowDialog
    ///
    /// Expected:
    /// - Result is false
    /// </remarks>
    [StaFact]
    public void ArmCancel_ShowDialog_ReturnsFalse()
    {
        WpfGraft.ResetForTests();
        DialogArm.OpenFolder.Reset();
        WpfGraft.Use();

        DialogArm.OpenFolder.ArmCancel();

        var dialog = new OpenFolderDialog();
        var result = dialog.ShowDialog();

        Assert.False(result);
    }

    /// <summary>
    /// OpenFolder arm is one-shot: a second TryConsume reports unarmed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - OpenFolder arm reset
    ///
    /// Steps:
    /// - Arm OpenFolder with a path and consume twice
    /// - Arm OpenFolder for cancel and consume twice
    ///
    /// Expected:
    /// - First TryConsume returns true with the armed state
    /// - Second TryConsume returns false with null path and canceled=false
    /// </remarks>
    [StaFact]
    public void TryConsume_OneShot_SecondCallReturnsUnarmed()
    {
        DialogArm.OpenFolder.Reset();
        try
        {
            DialogArm.OpenFolder.ArmPath(@"C:\graft-oneshot-folder");
            Assert.True(DialogArm.OpenFolder.TryConsume(out var firstPath, out var firstCanceled));
            Assert.Equal(@"C:\graft-oneshot-folder", firstPath);
            Assert.False(firstCanceled);

            Assert.False(DialogArm.OpenFolder.TryConsume(out var secondPath, out var secondCanceled));
            Assert.Null(secondPath);
            Assert.False(secondCanceled);

            DialogArm.OpenFolder.ArmCancel();
            Assert.True(DialogArm.OpenFolder.TryConsume(out var cancelPath, out var canceled));
            Assert.Null(cancelPath);
            Assert.True(canceled);

            Assert.False(DialogArm.OpenFolder.TryConsume(out var afterCancelPath, out var afterCancel));
            Assert.Null(afterCancelPath);
            Assert.False(afterCancel);
        }
        finally
        {
            DialogArm.OpenFolder.Reset();
        }
    }

    /// <summary>
    /// Arming OpenFolder does not arm OpenFile, SaveFile, or MessageBox.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - All dialog and MessageBox arms reset
    ///
    /// Steps:
    /// - Arm DialogArm.OpenFolder
    /// - TryConsume on OpenFile, SaveFile, and MessageBoxArm
    /// - TryConsume on OpenFolder
    ///
    /// Expected:
    /// - Other arms report false (unarmed)
    /// - OpenFolder arm remains intact until consumed
    /// </remarks>
    [StaFact]
    public void ArmOpenFolder_DoesNotAffectOtherArms()
    {
        DialogArm.OpenFile.Reset();
        DialogArm.SaveFile.Reset();
        DialogArm.OpenFolder.Reset();
        MessageBoxArm.Reset();
        try
        {
            DialogArm.OpenFolder.ArmPath(@"C:\graft-isolated-folder");

            Assert.False(DialogArm.OpenFile.TryConsume(out _, out _));
            Assert.False(DialogArm.SaveFile.TryConsume(out _, out _));
            Assert.False(MessageBoxArm.TryConsume(out _));

            Assert.True(DialogArm.OpenFolder.TryConsume(out var path, out var canceled));
            Assert.Equal(@"C:\graft-isolated-folder", path);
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
}
