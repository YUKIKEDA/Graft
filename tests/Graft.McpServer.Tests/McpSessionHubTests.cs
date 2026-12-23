using Graft.McpServer.Session;

namespace Graft.McpServer.Tests;

/// <summary>
/// Lifecycle, locking, and disposal tests for <see cref="GraftSessionHub"/>.
/// </summary>
public sealed class McpSessionHubTests
{
    /// <summary>
    /// RunAsync throws ArgumentNullException when the delegate is null.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftSessionHub instance
    ///
    /// Steps:
    /// - Call RunAsync with a null delegate
    ///
    /// Expected:
    /// - Throws ArgumentNullException
    /// </remarks>
    [Fact]
    public async Task RunAsync_NullAction_ThrowsArgumentNullException()
    {
        await using var hub = new GraftSessionHub();

        await Assert.ThrowsAsync<ArgumentNullException>(() => hub.RunAsync<int>(null!));
    }

    /// <summary>
    /// RunAsync serializes concurrent calls so their delegates never overlap.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftSessionHub instance
    ///
    /// Steps:
    /// - Start two RunAsync calls concurrently that increment an active counter and yield
    ///
    /// Expected:
    /// - Peak active count equals 1 and both calls complete
    /// </remarks>
    [Fact]
    public async Task RunAsync_ConcurrentCalls_AreSerialized()
    {
        await using var hub = new GraftSessionHub();
        var active = 0;
        var maxActive = 0;
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = hub.RunAsync(async _ =>
        {
            var current = Interlocked.Increment(ref active);
            UpdateMax(ref maxActive, current);
            firstEntered.SetResult();
            await releaseFirst.Task;
            Interlocked.Decrement(ref active);
            return 1;
        });

        await firstEntered.Task;

        var second = hub.RunAsync(_ =>
        {
            var current = Interlocked.Increment(ref active);
            UpdateMax(ref maxActive, current);
            Interlocked.Decrement(ref active);
            return Task.FromResult(2);
        });

        // Give the second call a moment to contend on the gate before releasing the first.
        await Task.Delay(50);
        releaseFirst.SetResult();

        var results = await Task.WhenAll(first, second);
        Assert.Equal([1, 2], results);
        Assert.Equal(1, maxActive);
    }

    /// <summary>
    /// RunAsync releases the lock when the delegate throws so later calls can proceed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftSessionHub instance
    ///
    /// Steps:
    /// - Call RunAsync with a delegate that throws InvalidOperationException
    /// - Call RunAsync with a succeeding delegate
    ///
    /// Expected:
    /// - First call throws InvalidOperationException
    /// - Second call succeeds and returns 42
    /// </remarks>
    [Fact]
    public async Task RunAsync_DelegateThrows_ReleasesLock()
    {
        await using var hub = new GraftSessionHub();

        await Assert.ThrowsAsync<InvalidOperationException>(() => hub.RunAsync<int>(_ => throw new InvalidOperationException("boom")));

        var value = await hub.RunAsync(_ => Task.FromResult(42));
        Assert.Equal(42, value);
    }

    /// <summary>
    /// RunAsync canceled while waiting on the lock does not corrupt the semaphore count.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSessionHub lock held by an in-flight RunAsync call
    ///
    /// Steps:
    /// - Start a second RunAsync with a CancellationToken and cancel it while waiting
    /// - Release the first call and execute a third RunAsync
    ///
    /// Expected:
    /// - Second call throws OperationCanceledException
    /// - Third call succeeds without SemaphoreFullException or deadlock
    /// </remarks>
    [Fact]
    public async Task RunAsync_CanceledWhileWaiting_LeavesLockUsable()
    {
        await using var hub = new GraftSessionHub();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var holder = hub.RunAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        });

        await entered.Task;

        using var cts = new CancellationTokenSource();
        var waiter = hub.RunAsync(_ => Task.FromResult(false), cts.Token);
        await Task.Delay(30);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);
        release.SetResult();
        Assert.True(await holder);

        Assert.Equal(7, await hub.RunAsync(_ => Task.FromResult(7)));
    }

    /// <summary>
    /// A RunAsync waiting for the lock when DisposeAsync runs throws ObjectDisposedException instead of executing.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSessionHub lock held by an in-flight RunAsync call
    ///
    /// Steps:
    /// - Queue a waiting RunAsync call that sets a flag if invoked
    /// - Call DisposeAsync while the first call is still running
    /// - Release the first call and await both DisposeAsync and the waiting RunAsync
    ///
    /// Expected:
    /// - Waiting RunAsync throws ObjectDisposedException for GraftSessionHub and never executes its delegate
    /// - DisposeAsync completes cleanly
    /// </remarks>
    [Fact]
    public async Task RunAsync_DisposedWhileWaiting_ThrowsObjectDisposedAndDoesNotRun()
    {
        var hub = new GraftSessionHub();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiterExecuted = false;

        var holder = hub.RunAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        });

        await entered.Task;

        var waiter = hub.RunAsync(_ =>
        {
            waiterExecuted = true;
            return Task.FromResult(true);
        });

        await Task.Delay(30);
        var disposeTask = hub.DisposeAsync().AsTask();
        await Task.Delay(30);
        release.SetResult();

        Assert.True(await holder);
        await disposeTask;

        var ex = await Assert.ThrowsAsync<ObjectDisposedException>(() => waiter);
        Assert.Contains(nameof(GraftSessionHub), ex.ObjectName, StringComparison.Ordinal);
        Assert.False(waiterExecuted);
    }

    /// <summary>
    /// RunAsync and SetSession throw ObjectDisposedException after DisposeAsync, and concurrent DisposeAsync calls are idempotent.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftSessionHub instance
    ///
    /// Steps:
    /// - Call DisposeAsync concurrently from multiple tasks
    /// - Call RunAsync and SetSession after disposal
    ///
    /// Expected:
    /// - All DisposeAsync calls complete without throwing
    /// - Both RunAsync and SetSession throw ObjectDisposedException
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_ConcurrentAndAfterDispose_IsIdempotentAndRejectsCalls()
    {
        var hub = new GraftSessionHub();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => hub.DisposeAsync().AsTask()));

        await Assert.ThrowsAsync<ObjectDisposedException>(() => hub.RunAsync(_ => Task.FromResult(1)));
        Assert.Throws<ObjectDisposedException>(() => hub.SetSession(null));
    }

    /// <summary>
    /// During concurrent DisposeAsync, SetSession throws ObjectDisposedException while ClearSession succeeds without throwing.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSessionHub lock held by an in-flight RunAsync delegate
    ///
    /// Steps:
    /// - Start hub.DisposeAsync while the holder waits inside RunAsync
    /// - Verify hub.IsDisposed becomes true while DisposeAsync waits on the gate
    /// - Call hub.SetSession(null) and hub.ClearSession() inside the holder's finally block
    /// - Release the holder and await both tasks
    ///
    /// Expected:
    /// - SetSession throws ObjectDisposedException naming GraftSessionHub
    /// - ClearSession succeeds without throwing and DisposeAsync completes cleanly
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_RacingInFlightRun_SetSessionThrowsAndClearSessionSucceeds()
    {
        var hub = new GraftSessionHub();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ObjectDisposedException? setEx = null;

        var holder = hub.RunAsync(async _ =>
        {
            entered.SetResult();
            await disposeStarted.Task;
            try
            {
                setEx = Assert.Throws<ObjectDisposedException>(() => hub.SetSession(null));
            }
            finally
            {
                hub.ClearSession();
            }

            return true;
        });

        await entered.Task;
        var disposeTask = hub.DisposeAsync().AsTask();
        Assert.True(hub.IsDisposed);
        Assert.False(disposeTask.IsCompleted);

        disposeStarted.SetResult();
        Assert.True(await holder);
        await disposeTask;

        Assert.NotNull(setEx);
        Assert.Contains(nameof(GraftSessionHub), setEx.ObjectName, StringComparison.Ordinal);
    }

    private static void UpdateMax(ref int target, int candidate)
    {
        while (true)
        {
            var observed = Volatile.Read(ref target);
            if (candidate <= observed)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref target, candidate, observed) == observed)
            {
                return;
            }
        }
    }
}
