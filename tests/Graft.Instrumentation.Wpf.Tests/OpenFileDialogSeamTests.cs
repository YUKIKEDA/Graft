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
