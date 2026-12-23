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
    /// Intercepted MessageBox.Show records text, caption, button, and icon in MessageBoxArm.LastCapture.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the MessageBox patch.
    ///
    /// Steps:
    /// - ArmResult OK.
    /// - Call MessageBox.Show("Delete item?", "Confirm", MessageBoxButton.YesNo, MessageBoxImage.Warning).
    /// - Read MessageBoxArm.LastCapture.
    ///
    /// Expected:
    /// - Result is OK and LastCapture records text, caption, button, and icon (using <see cref="MessageBoxImage.Warning"/>'s canonical enum name).
    /// </remarks>
    [StaFact]
    public void InterceptedShow_FullArgs_CapturesPayload()
    {
        WpfGraft.ResetForTests();
        MessageBoxArm.Reset();
        WpfGraft.Use();

        MessageBoxArm.ArmResult("OK");
        var result = MessageBox.Show("Delete item?", "Confirm", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        Assert.Equal(MessageBoxResult.OK, result);
        var capture = MessageBoxArm.LastCapture;
        Assert.NotNull(capture);
        Assert.Equal("Delete item?", capture.Text);
        Assert.Equal("Confirm", capture.Caption);
        Assert.Equal("YesNo", capture.Button);
        Assert.Equal(MessageBoxImage.Warning.ToString(), capture.Icon);
    }

    /// <summary>
    /// Intercepted single-argument MessageBox.Show records text with null optional fields.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; WpfGraft.Use installed the MessageBox patch.
    ///
    /// Steps:
    /// - ArmResult OK.
    /// - Call MessageBox.Show("Saved").
    /// - Read MessageBoxArm.LastCapture.
    ///
    /// Expected:
    /// - Result is OK, Text is "Saved", and Caption, Button, and Icon are null.
    /// </remarks>
    [StaFact]
    public void InterceptedShow_TextOnlyOverload_CapturesTextWithNullOptionals()
    {
        WpfGraft.ResetForTests();
        MessageBoxArm.Reset();
        WpfGraft.Use();

        MessageBoxArm.ArmResult("OK");
        var result = MessageBox.Show("Saved");

        Assert.Equal(MessageBoxResult.OK, result);
        var capture = MessageBoxArm.LastCapture;
        Assert.NotNull(capture);
        Assert.Equal("Saved", capture.Text);
        Assert.Null(capture.Caption);
        Assert.Null(capture.Button);
        Assert.Null(capture.Icon);
    }
}
