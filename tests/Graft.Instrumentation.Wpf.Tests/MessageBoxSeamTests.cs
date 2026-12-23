using System.Windows;
using Graft.Instrumentation.Dialogs;
using Graft.Instrumentation.Wpf;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Verifies the Harmony <see cref="MessageBox.Show"/> arm seam.
/// </summary>
public sealed class MessageBoxSeamTests
{
    /// <summary>
    /// Armed Yes makes MessageBox.Show return Yes without UI.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the MessageBox patch
    ///
    /// Steps:
    /// - MessageBoxArm.ArmResult Yes
    /// - MessageBox.Show with YesNo
    ///
    /// Expected:
    /// - Result is Yes
    /// </remarks>
    [StaFact]
    public void ArmYes_Show_ReturnsYes()
    {
        WpfGraft.ResetForTests();
        MessageBoxArm.Reset();
        WpfGraft.Use();

        MessageBoxArm.ArmResult("Yes");
        var result = MessageBox.Show("q", "t", MessageBoxButton.YesNo);
        Assert.Equal(MessageBoxResult.Yes, result);
    }

    /// <summary>
    /// Armed No makes MessageBox.Show return No without UI.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the MessageBox patch
    ///
    /// Steps:
    /// - MessageBoxArm.ArmResult No
    /// - MessageBox.Show with YesNo
    ///
    /// Expected:
    /// - Result is No
    /// </remarks>
    [StaFact]
    public void ArmNo_Show_ReturnsNo()
    {
        WpfGraft.ResetForTests();
        MessageBoxArm.Reset();
        WpfGraft.Use();

        MessageBoxArm.ArmResult("No");
        var result = MessageBox.Show("q", "t", MessageBoxButton.YesNo);
        Assert.Equal(MessageBoxResult.No, result);
    }

    /// <summary>
    /// MessageBox arm is one-shot: a second TryConsume reports unarmed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - MessageBox arm reset
    ///
    /// Steps:
    /// - Arm MessageBox with OK
    /// - Call MessageBoxArm.TryConsume twice
    ///
    /// Expected:
    /// - First TryConsume returns true with "OK"
    /// - Second TryConsume returns false with null result
    /// </remarks>
    [StaFact]
    public void TryConsume_OneShot_SecondCallReturnsUnarmed()
    {
        MessageBoxArm.Reset();
        try
        {
            MessageBoxArm.ArmResult("OK");

            Assert.True(MessageBoxArm.TryConsume(out var first));
            Assert.Equal("OK", first);

            Assert.False(MessageBoxArm.TryConsume(out var second));
            Assert.Null(second);
        }
        finally
        {
            MessageBoxArm.Reset();
        }
    }

    /// <summary>
    /// Arming MessageBox does not arm OpenFile, SaveFile, or OpenFolder.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - All dialog and MessageBox arms reset
    ///
    /// Steps:
    /// - Arm MessageBoxArm with Cancel
    /// - TryConsume on OpenFile, SaveFile, and OpenFolder
    /// - TryConsume on MessageBoxArm
    ///
    /// Expected:
    /// - Dialog arms report false (unarmed)
    /// - MessageBox arm remains intact until consumed
    /// </remarks>
    [StaFact]
    public void ArmResult_DoesNotAffectDialogArms()
    {
        DialogArm.OpenFile.Reset();
        DialogArm.SaveFile.Reset();
        DialogArm.OpenFolder.Reset();
        MessageBoxArm.Reset();
        try
        {
            MessageBoxArm.ArmResult("Cancel");

            Assert.False(DialogArm.OpenFile.TryConsume(out _, out _));
            Assert.False(DialogArm.SaveFile.TryConsume(out _, out _));
            Assert.False(DialogArm.OpenFolder.TryConsume(out _, out _));

            Assert.True(MessageBoxArm.TryConsume(out var result));
            Assert.Equal("Cancel", result);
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
