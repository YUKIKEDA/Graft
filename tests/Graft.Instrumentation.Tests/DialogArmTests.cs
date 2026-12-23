using System.IO.Pipes;
using Graft.Instrumentation.Dialogs;
using Graft.Instrumentation.Pipe;

namespace Graft.Instrumentation.Tests;

public sealed class DialogArmTests
{
    /// <summary>
    /// Gets the open-file, save-file, and open-folder arms.
    /// </summary>
    public static TheoryData<DialogArm> Arms { get; } = new() { DialogArm.OpenFile, DialogArm.SaveFile, DialogArm.OpenFolder };

    /// <summary>
    /// ArmPath is one-shot: first consume returns the path, second is unarmed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Each of DialogArm.OpenFile, DialogArm.SaveFile, and DialogArm.OpenFolder starts clean (Reset)
    ///
    /// Steps:
    /// - ArmPath C:\a.txt
    /// - TryConsume twice
    ///
    /// Expected:
    /// - First consume returns C:\a.txt and canceled false; second returns false
    /// </remarks>
    [Theory]
    [MemberData(nameof(Arms))]
    public void ArmPath_IsOneShot(DialogArm arm)
    {
        arm.Reset();
        arm.ArmPath(@"C:\a.txt");
        Assert.True(arm.TryConsume(out var path, out var canceled));
        Assert.Equal(@"C:\a.txt", path);
        Assert.False(canceled);
        Assert.False(arm.TryConsume(out _, out _));
    }

    /// <summary>
    /// ArmCancel returns canceled true and a null path once.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Each arm from <see cref="Arms"/> is reset
    ///
    /// Steps:
    /// - ArmCancel, then TryConsume twice
    ///
    /// Expected:
    /// - First consume has canceled true and a null path; second returns false
    /// </remarks>
    [Theory]
    [MemberData(nameof(Arms))]
    public void ArmCancel_IsOneShot(DialogArm arm)
    {
        arm.Reset();
        arm.ArmCancel();
        Assert.True(arm.TryConsume(out var path, out var canceled));
        Assert.Null(path);
        Assert.True(canceled);
        Assert.False(arm.TryConsume(out _, out _));
    }

    /// <summary>
    /// A second ArmPath replaces a pending path that has not been consumed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Each arm from <see cref="Arms"/> is reset
    ///
    /// Steps:
    /// - ArmPath C:\a.txt, then ArmPath C:\b.txt, then TryConsume
    ///
    /// Expected:
    /// - The consumed path is C:\b.txt
    /// </remarks>
    [Theory]
    [MemberData(nameof(Arms))]
    public void ArmPath_OverwritePending(DialogArm arm)
    {
        arm.Reset();
        arm.ArmPath(@"C:\a.txt");
        arm.ArmPath(@"C:\b.txt");
        Assert.True(arm.TryConsume(out var path, out _));
        Assert.Equal(@"C:\b.txt", path);
    }

    /// <summary>
    /// Open file, save file, and open folder arms keep separate pending paths.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - DialogArm.OpenFile, DialogArm.SaveFile, and DialogArm.OpenFolder are reset
    ///
    /// Steps:
    /// - Arm each with a different path
    /// - Consume each
    ///
    /// Expected:
    /// - Open file returns C:\open.txt, save file returns C:\save.txt, open folder returns C:\folder
    /// </remarks>
    [Fact]
    public void Arms_AreIndependent()
    {
        DialogArm.OpenFile.Reset();
        DialogArm.SaveFile.Reset();
        DialogArm.OpenFolder.Reset();
        DialogArm.OpenFile.ArmPath(@"C:\open.txt");
        DialogArm.SaveFile.ArmPath(@"C:\save.txt");
        DialogArm.OpenFolder.ArmPath(@"C:\folder");

        Assert.True(DialogArm.OpenFile.TryConsume(out var openPath, out _));
        Assert.True(DialogArm.SaveFile.TryConsume(out var savePath, out _));
        Assert.True(DialogArm.OpenFolder.TryConsume(out var folderPath, out _));
        Assert.Equal(@"C:\open.txt", openPath);
        Assert.Equal(@"C:\save.txt", savePath);
        Assert.Equal(@"C:\folder", folderPath);
    }

    /// <summary>
    /// Agent.Stop clears all pending file, folder, and MessageBox arms.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - OpenFile, SaveFile, OpenFolder, and MessageBoxArm are armed.
    ///
    /// Steps:
    /// - Call Agent.Stop().
    /// - Call TryConsume on all four arms.
    ///
    /// Expected:
    /// - Every TryConsume returns false.
    /// </remarks>
    [Fact]
    public void AgentStop_ResetsAllDialogAndMessageBoxArms()
    {
        DialogArm.OpenFile.ArmPath(@"C:\open.txt");
        DialogArm.SaveFile.ArmPath(@"C:\save.txt");
        DialogArm.OpenFolder.ArmPath(@"C:\folder");
        MessageBoxArm.ArmResult("OK");

        Agent.Stop();

        Assert.False(DialogArm.OpenFile.TryConsume(out _, out _));
        Assert.False(DialogArm.SaveFile.TryConsume(out _, out _));
        Assert.False(DialogArm.OpenFolder.TryConsume(out _, out _));
        Assert.False(MessageBoxArm.TryConsumeResult(out _));
    }

    /// <summary>
    /// Disconnecting a client from AgentPipeServer clears all pending dialog and MessageBox arms.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Running AgentPipeServer on a unique pipe name.
    ///
    /// Steps:
    /// - Connect a NamedPipeClientStream to the server.
    /// - Arm OpenFile, SaveFile, OpenFolder, and MessageBoxArm.
    /// - Dispose the client stream and wait briefly for disconnect handling.
    ///
    /// Expected:
    /// - Every arm's TryConsume returns false after the client disconnects.
    /// </remarks>
    [Fact]
    public async Task AgentPipeServer_ClientDisconnect_ResetsAllDialogAndMessageBoxArms()
    {
        var pipeName = $"graft-arm-reset-{Guid.NewGuid():N}";
        using var server = new AgentPipeServer(pipeName, "test-token", backend: null);

        using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await client.ConnectAsync(5000);
            DialogArm.OpenFile.ArmPath(@"C:\open.txt");
            DialogArm.SaveFile.ArmPath(@"C:\save.txt");
            DialogArm.OpenFolder.ArmPath(@"C:\folder");
            MessageBoxArm.ArmResult("Yes");
        }

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (
                !DialogArm.OpenFile.HasPendingArm
                && !DialogArm.SaveFile.HasPendingArm
                && !DialogArm.OpenFolder.HasPendingArm
                && !MessageBoxArm.HasPendingArm
            )
            {
                return;
            }

            await Task.Delay(25);
        }

        Assert.Fail("Expected dialog and MessageBox arms to reset after client disconnect.");
    }

    /// <summary>
    /// ArmPaths returns all armed paths once via TryConsumePaths and the first path via TryConsume.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - DialogArm.OpenFile starts clean (Reset).
    ///
    /// Steps:
    /// - ArmPaths with two paths.
    /// - Call TryConsumePaths twice.
    /// - Re-arm with the same two paths and call TryConsume.
    ///
    /// Expected:
    /// - First TryConsumePaths returns both paths with canceled=false; second returns false.
    /// - TryConsume returns the first path.
    /// </remarks>
    [Fact]
    public void ArmPaths_IsOneShot_ReturnsAllPathsAndFirstPath()
    {
        DialogArm.OpenFile.Reset();
        var input = new[] { @"C:\one.txt", @"C:\two.txt" };

        DialogArm.OpenFile.ArmPaths(input);
        Assert.True(DialogArm.OpenFile.TryConsumePaths(out var paths, out var canceled));
        Assert.False(canceled);
        Assert.Equal(input, paths);
        Assert.False(DialogArm.OpenFile.TryConsumePaths(out _, out _));

        DialogArm.OpenFile.ArmPaths(input);
        Assert.True(DialogArm.OpenFile.TryConsume(out var firstPath, out canceled));
        Assert.False(canceled);
        Assert.Equal(@"C:\one.txt", firstPath);
    }

    /// <summary>
    /// ArmPaths rejects empty lists and whitespace entries.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - DialogArm.OpenFile starts clean (Reset).
    ///
    /// Steps:
    /// - Call ArmPaths with an empty array and with an array containing a blank entry.
    ///
    /// Expected:
    /// - Throws ArgumentException in both cases without arming DialogArm.OpenFile.
    /// </remarks>
    [Fact]
    public void ArmPaths_EmptyOrBlankEntry_Throws()
    {
        DialogArm.OpenFile.Reset();

        Assert.Throws<ArgumentException>(() => DialogArm.OpenFile.ArmPaths([]));
        Assert.Throws<ArgumentException>(() => DialogArm.OpenFile.ArmPaths([@"C:\valid.txt", " "]));
        Assert.False(DialogArm.OpenFile.HasPendingArm);
    }
}
