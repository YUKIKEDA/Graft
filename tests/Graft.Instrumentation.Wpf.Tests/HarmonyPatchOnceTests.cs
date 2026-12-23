using System.IO;
using Graft.Instrumentation.Wpf.Dialogs;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Verifies <see cref="HarmonyPatchOnce"/> rollback and retry semantics.
/// </summary>
public sealed class HarmonyPatchOnceTests
{
    /// <summary>
    /// Run rolls back state and leaves the applied flag false when apply throws, allowing a later retry to succeed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - applied starts as false.
    /// - First apply attempt throws InvalidOperationException; second attempt succeeds.
    ///
    /// Steps:
    /// - Call HarmonyPatchOnce.Run twice with rollback tracking.
    /// - Call a third time to verify idempotency after success.
    ///
    /// Expected:
    /// - First call throws InvalidOperationException, calls rollback once, and leaves applied false.
    /// - Second call succeeds and sets applied to true.
    /// - Third call is a no-op.
    /// </remarks>
    [Fact]
    public void Run_ApplyThrows_RollsBackAndAllowsRetry()
    {
        var gate = new object();
        var applied = false;
        var applyCount = 0;
        var rollbackCount = 0;

        Assert.Throws<InvalidOperationException>(() =>
            HarmonyPatchOnce.Run(
                gate,
                ref applied,
                () =>
                {
                    applyCount++;
                    throw new InvalidOperationException("patch failed");
                },
                () =>
                {
                    rollbackCount++;
                }
            )
        );

        Assert.False(applied);
        Assert.Equal(1, applyCount);
        Assert.Equal(1, rollbackCount);

        HarmonyPatchOnce.Run(gate, ref applied, () => applyCount++, () => rollbackCount++);
        HarmonyPatchOnce.Run(gate, ref applied, () => applyCount++, () => rollbackCount++);

        Assert.True(applied);
        Assert.Equal(2, applyCount);
        Assert.Equal(1, rollbackCount);
    }

    /// <summary>
    /// Run preserves the original apply exception and leaves applied false when rollback throws.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - applied starts as false; both apply and rollback throw distinct exceptions.
    ///
    /// Steps:
    /// - Call HarmonyPatchOnce.Run.
    ///
    /// Expected:
    /// - The original InvalidOperationException propagates and applied stays false.
    /// </remarks>
    [Fact]
    public void Run_RollbackThrows_PreservesOriginalExceptionAndResetsApplied()
    {
        var gate = new object();
        var applied = false;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            HarmonyPatchOnce.Run(gate, ref applied, () => throw new InvalidOperationException("original"), () => throw new IOException("rollback"))
        );

        Assert.Equal("original", ex.Message);
        Assert.False(applied);
    }

    /// <summary>
    /// Run serializes concurrent callers so the second caller waits until the first finishes apply.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - applied starts as false.
    /// - First caller pauses inside apply until released by the test.
    ///
    /// Steps:
    /// - Start two tasks calling HarmonyPatchOnce.Run concurrently with the same gate.
    /// - Confirm the second task does not complete while the first is still inside apply.
    /// - Release the first task and await both.
    ///
    /// Expected:
    /// - Second caller blocks until the first finishes; apply runs exactly once and applied is true.
    /// </remarks>
    [Fact]
    public async Task Run_ConcurrentCallers_BlockUntilApplyCompletes()
    {
        var gate = new object();
        var applied = false;
        var applyCount = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = Task.Run(() =>
            HarmonyPatchOnce.Run(
                gate,
                ref applied,
                () =>
                {
                    Interlocked.Increment(ref applyCount);
                    entered.TrySetResult();
                    release.Task.Wait(TimeSpan.FromSeconds(5));
                },
                static () => { }
            )
        );

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var second = Task.Run(() => HarmonyPatchOnce.Run(gate, ref applied, () => Interlocked.Increment(ref applyCount), static () => { }));
        await Task.Delay(100);
        Assert.False(second.IsCompleted);

        release.TrySetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(applied);
        Assert.Equal(1, applyCount);
    }
}
