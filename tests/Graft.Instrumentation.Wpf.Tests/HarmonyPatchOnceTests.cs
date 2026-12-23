using System.IO;
using Graft.Instrumentation.Wpf.Dialogs;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Verifies <see cref="HarmonyPatchOnce"/> rollback and retry semantics.
/// </summary>
public sealed class HarmonyPatchOnceTests
{
    /// <summary>
    /// Run rolls back state and resets the applied flag when apply throws, allowing a later retry to succeed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - applied starts at 0.
    /// - First apply attempt throws InvalidOperationException; second attempt succeeds.
    ///
    /// Steps:
    /// - Call HarmonyPatchOnce.Run twice with rollback tracking.
    /// - Call a third time to verify idempotency after success.
    ///
    /// Expected:
    /// - First call throws InvalidOperationException, calls rollback once, and resets applied to 0.
    /// - Second call succeeds and sets applied to 1.
    /// - Third call is a no-op.
    /// </remarks>
    [Fact]
    public void Run_ApplyThrows_RollsBackAndAllowsRetry()
    {
        var applied = 0;
        var applyCount = 0;
        var rollbackCount = 0;

        Assert.Throws<InvalidOperationException>(() =>
            HarmonyPatchOnce.Run(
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

        Assert.Equal(0, applied);
        Assert.Equal(1, applyCount);
        Assert.Equal(1, rollbackCount);

        HarmonyPatchOnce.Run(ref applied, () => applyCount++, () => rollbackCount++);
        HarmonyPatchOnce.Run(ref applied, () => applyCount++, () => rollbackCount++);

        Assert.Equal(1, applied);
        Assert.Equal(2, applyCount);
        Assert.Equal(1, rollbackCount);
    }

    /// <summary>
    /// Run preserves the original apply exception and still resets applied when rollback throws.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - applied starts at 0; both apply and rollback throw distinct exceptions.
    ///
    /// Steps:
    /// - Call HarmonyPatchOnce.Run.
    ///
    /// Expected:
    /// - The original InvalidOperationException propagates and applied is reset to 0.
    /// </remarks>
    [Fact]
    public void Run_RollbackThrows_PreservesOriginalExceptionAndResetsApplied()
    {
        var applied = 0;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            HarmonyPatchOnce.Run(ref applied, () => throw new InvalidOperationException("original"), () => throw new IOException("rollback"))
        );

        Assert.Equal("original", ex.Message);
        Assert.Equal(0, applied);
    }
}
