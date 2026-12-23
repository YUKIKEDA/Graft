using Graft.Instrumentation.Dialogs;
using Graft.Instrumentation.Wpf;
using Microsoft.Win32;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Verifies the Harmony <c>CommonItemDialog.RunDialog</c> SaveFile arm seam.
/// </summary>
public sealed class SaveFileDialogSeamTests
{
    /// <summary>
    /// Armed path makes <see cref="SaveFileDialog.ShowDialog()"/> return OK without UI.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the RunDialog patch
    ///
    /// Steps:
    /// - DialogArm.SaveFile.ArmPath
    /// - SaveFileDialog.ShowDialog
    ///
    /// Expected:
    /// - Result is true and FileName matches the arm
    /// </remarks>
    [StaFact]
    public void ArmPath_ShowDialog_ReturnsArmedFileName()
    {
        WpfGraft.ResetForTests();
        DialogArm.SaveFile.Reset();
        WpfGraft.Use();

        const string path = @"C:\graft-seam-save-ok.txt";
        DialogArm.SaveFile.ArmPath(path);

        var dialog = new SaveFileDialog();
        var result = dialog.ShowDialog();

        Assert.True(result);
        Assert.Equal(path, dialog.FileName);
    }

    /// <summary>
    /// Armed cancel makes <see cref="SaveFileDialog.ShowDialog()"/> return false without UI.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the RunDialog patch
    ///
    /// Steps:
    /// - DialogArm.SaveFile.ArmCancel
    /// - SaveFileDialog.ShowDialog
    ///
    /// Expected:
    /// - Result is false
    /// </remarks>
    [StaFact]
    public void ArmCancel_ShowDialog_ReturnsFalse()
    {
        WpfGraft.ResetForTests();
        DialogArm.SaveFile.Reset();
        WpfGraft.Use();

        DialogArm.SaveFile.ArmCancel();

        var dialog = new SaveFileDialog();
        var result = dialog.ShowDialog();

        Assert.False(result);
    }

    /// <summary>
    /// SaveFile arm is one-shot: a second TryConsume reports unarmed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SaveFile arm reset
    ///
    /// Steps:
    /// - Arm SaveFile with a path and consume twice
    /// - Arm SaveFile for cancel and consume twice
    ///
    /// Expected:
    /// - First TryConsume returns true with the armed state
    /// - Second TryConsume returns false with null path and canceled=false
    /// </remarks>
    [StaFact]
    public void TryConsume_OneShot_SecondCallReturnsUnarmed()
    {
        DialogArm.SaveFile.Reset();
        try
        {
            DialogArm.SaveFile.ArmPath(@"C:\graft-oneshot-save.txt");
            Assert.True(DialogArm.SaveFile.TryConsume(out var firstPath, out var firstCanceled));
            Assert.Equal(@"C:\graft-oneshot-save.txt", firstPath);
            Assert.False(firstCanceled);

            Assert.False(DialogArm.SaveFile.TryConsume(out var secondPath, out var secondCanceled));
            Assert.Null(secondPath);
            Assert.False(secondCanceled);

            DialogArm.SaveFile.ArmCancel();
            Assert.True(DialogArm.SaveFile.TryConsume(out var cancelPath, out var canceled));
            Assert.Null(cancelPath);
            Assert.True(canceled);

            Assert.False(DialogArm.SaveFile.TryConsume(out var afterCancelPath, out var afterCancel));
            Assert.Null(afterCancelPath);
            Assert.False(afterCancel);
        }
        finally
        {
            DialogArm.SaveFile.Reset();
        }
    }

    /// <summary>
    /// Arming SaveFile does not arm OpenFile, OpenFolder, or MessageBox.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - All dialog and MessageBox arms reset
    ///
    /// Steps:
    /// - Arm DialogArm.SaveFile
    /// - TryConsume on OpenFile, OpenFolder, and MessageBoxArm
    /// - TryConsume on SaveFile
    ///
    /// Expected:
    /// - Other arms report false (unarmed)
    /// - SaveFile arm remains intact until consumed
    /// </remarks>
    [StaFact]
    public void ArmSaveFile_DoesNotAffectOtherArms()
    {
        DialogArm.OpenFile.Reset();
        DialogArm.SaveFile.Reset();
        DialogArm.OpenFolder.Reset();
        MessageBoxArm.Reset();
        try
        {
            DialogArm.SaveFile.ArmPath(@"C:\graft-isolated-save.txt");

            Assert.False(DialogArm.OpenFile.TryConsume(out _, out _));
            Assert.False(DialogArm.OpenFolder.TryConsume(out _, out _));
            Assert.False(MessageBoxArm.TryConsume(out _));

            Assert.True(DialogArm.SaveFile.TryConsume(out var path, out var canceled));
            Assert.Equal(@"C:\graft-isolated-save.txt", path);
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
