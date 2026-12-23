using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Graft.Core.Tests;

/// <summary>
/// Kill-on-close Job Object assignment for launched processes (#89 / #98).
/// </summary>
public sealed class ChildProcessJobTests
{
    /// <summary>
    /// A started process is assigned to the controller's kill-on-close job on Windows (no-op elsewhere).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A long-running child process (ping on Windows, sleep elsewhere)
    ///
    /// Steps:
    /// - ChildProcessJob.TryAssign(process)
    /// - On Windows, query IsProcessInJob against ChildProcessJob.Handle
    ///
    /// Expected:
    /// - Windows: TryAssign true and the process is in the job
    /// - Other OS: TryAssign false (best-effort no-op)
    /// </remarks>
    [Fact]
    public void TryAssign_PutsProcessInKillOnCloseJob_OnWindows()
    {
        var psi = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("ping", "-n 30 127.0.0.1")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            }
            : new ProcessStartInfo("sleep", "30") { UseShellExecute = false };

        using var process = Process.Start(psi)!;
        try
        {
            var assigned = ChildProcessJob.TryAssign(process);

            if (!OperatingSystem.IsWindows())
            {
                Assert.False(assigned);
                return;
            }

            Assert.True(assigned);
            Assert.True(IsProcessInJob(process.Handle, ChildProcessJob.Handle, out var inJob));
            Assert.True(inJob);
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
        }
    }

    /// <summary>
    /// Closing a kill-on-close job handle terminates an assigned child process on Windows.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Windows: dedicated kill-on-close job handle created via ChildProcessJob.CreateKillOnCloseJob
    /// - Long-running child process (ping -n 30 127.0.0.1)
    ///
    /// Steps:
    /// - Assign the child process to the dedicated job handle
    /// - Close the job handle via ChildProcessJob.CloseHandle
    /// - Wait up to 5 seconds for process exit
    ///
    /// Expected:
    /// - Windows: child process terminates automatically when the job handle closes
    /// - Other OS: returns early (best-effort no-op)
    /// </remarks>
    [Fact]
    public void CloseJobHandle_TerminatesAssignedChildProcess_OnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var job = ChildProcessJob.CreateKillOnCloseJob();
        Assert.NotEqual(IntPtr.Zero, job);

        var psi = new ProcessStartInfo("ping", "-n 30 127.0.0.1")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };

        using var process = Process.Start(psi)!;
        var closed = false;
        try
        {
            Assert.True(ChildProcessJob.AssignProcessToJobObject(job, process.Handle));
            Assert.True(ChildProcessJob.CloseHandle(job));
            closed = true;

            Assert.True(process.WaitForExit(5000), "Assigned child process did not terminate when the job handle closed.");
        }
        finally
        {
            if (!closed)
            {
                _ = ChildProcessJob.CloseHandle(job);
            }

            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
    }

    /// <summary>
    /// TryAssign returns false gracefully when given a process that has already exited.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A short-lived child process that has already exited
    ///
    /// Steps:
    /// - Start the process and wait for exit
    /// - Call ChildProcessJob.TryAssign(process)
    ///
    /// Expected:
    /// - Returns false without throwing
    /// </remarks>
    [Fact]
    public void TryAssign_AlreadyExitedProcess_ReturnsFalse()
    {
        var psi = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd", "/c exit 0") { UseShellExecute = false, CreateNoWindow = true }
            : new ProcessStartInfo("true") { UseShellExecute = false };

        using var process = Process.Start(psi)!;
        Assert.True(process.WaitForExit(5000));

        var assigned = ChildProcessJob.TryAssign(process);

        Assert.False(assigned);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessInJob(IntPtr process, IntPtr job, [MarshalAs(UnmanagedType.Bool)] out bool result);
}
