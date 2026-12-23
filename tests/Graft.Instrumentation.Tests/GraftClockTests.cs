using System.Text.Json;
using Graft.Instrumentation;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Tests;

/// <summary>
/// Unit tests for <see cref="GraftClock"/> timer ordering, negative delta rejection, and wire dispatch.
/// </summary>
public sealed class GraftClockTests : IDisposable
{
    private readonly string _pipeName = "graft-clock-" + Guid.NewGuid().ToString("N");

    public GraftClockTests()
    {
        PipeTestClient.ClearEnvironment();
        Agent.Stop();
        Agent.Reset();
        GraftClock.ResetRegistrationForTests();
    }

    public void Dispose()
    {
        Agent.Stop();
        Agent.Reset();
        GraftClock.ResetRegistrationForTests();
        PipeTestClient.ClearEnvironment();
    }

    /// <summary>
    /// AdvanceTime fires one-shot and periodic ITimer callbacks deterministically in chronological order.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftClock pinned to 2026-01-01T00:00:00Z
    /// - One-shot timer due at 150ms, one-shot timer due at 50ms, and periodic timer due at 100ms every 100ms
    ///
    /// Steps:
    /// - Call AdvanceTime(300ms)
    ///
    /// Expected:
    /// - Callbacks fire in exact order: 50ms, 100ms, 150ms, 200ms, 300ms
    /// - GetUtcNow equals 2026-01-01T00:00:00.300Z
    /// </remarks>
    [Fact]
    public void AdvanceTime_FiresDueTimersInChronologicalOrder()
    {
        var clock = new GraftClock();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        clock.SetFixedTime(start);

        var fired = new List<string>();
        using var t150 = clock.CreateTimer(_ => fired.Add($"150@{Ms(clock, start)}"), null, TimeSpan.FromMilliseconds(150), Timeout.InfiniteTimeSpan);
        using var t50 = clock.CreateTimer(_ => fired.Add($"50@{Ms(clock, start)}"), null, TimeSpan.FromMilliseconds(50), Timeout.InfiniteTimeSpan);
        using var tPeriodic = clock.CreateTimer(
            _ => fired.Add($"p@{Ms(clock, start)}"),
            null,
            TimeSpan.FromMilliseconds(100),
            TimeSpan.FromMilliseconds(100)
        );

        clock.AdvanceTime(TimeSpan.FromMilliseconds(300));

        Assert.Equal(["50@50", "p@100", "150@150", "p@200", "p@300"], fired);
        Assert.Equal(start.AddMilliseconds(300), clock.GetUtcNow());
    }

    /// <summary>
    /// AdvanceTime rejects a negative delta with ArgumentOutOfRangeException.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftClock instance
    ///
    /// Steps:
    /// - Call AdvanceTime with -1ms
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public void AdvanceTime_NegativeDelta_ThrowsArgumentOutOfRange()
    {
        var clock = new GraftClock();
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.AdvanceTime(TimeSpan.FromMilliseconds(-1)));
    }

    /// <summary>
    /// Wire clock methods reject unregistered clock and negative deltaMs with action.failed, and drive registered clock when valid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started without registering GraftClock
    ///
    /// Steps:
    /// - Call setFixedTime, advanceTime, and resetClock before registration
    /// - Register GraftClock, send negative advanceTime deltaMs and invalid utcTime
    /// - Send valid setFixedTime, advanceTime, and resetClock
    ///
    /// Expected:
    /// - Unregistered calls, negative deltaMs, and invalid utcTime fail with action.failed
    /// - Valid calls succeed and update GraftClock.GetUtcNow()
    /// </remarks>
    [Fact]
    public async Task PipeDispatch_ValidatesRegistrationAndDelta_AndDrivesClock()
    {
        PipeTestClient.Start(_pipeName);
        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var unreg = await PipeTestClient.SendAsync(
            client,
            Request(ProtocolMethods.SetFixedTime, JsonSerializer.SerializeToElement(new { utcTime = "2026-01-01T00:00:00Z" }), "2")
        );
        Assert.False(unreg.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, unreg.Error?.Code);

        var clock = GraftClock.Register();

        var badTime = await PipeTestClient.SendAsync(
            client,
            Request(ProtocolMethods.SetFixedTime, JsonSerializer.SerializeToElement(new { utcTime = "not-a-date" }), "3")
        );
        Assert.False(badTime.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, badTime.Error?.Code);

        var negative = await PipeTestClient.SendAsync(
            client,
            Request(ProtocolMethods.AdvanceTime, JsonSerializer.SerializeToElement(new { deltaMs = -10 }), "4")
        );
        Assert.False(negative.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, negative.Error?.Code);

        Assert.True(
            (
                await PipeTestClient.SendAsync(
                    client,
                    Request(ProtocolMethods.SetFixedTime, JsonSerializer.SerializeToElement(new { utcTime = "2026-06-01T12:00:00Z" }), "5")
                )
            ).Ok
        );
        Assert.True(
            (
                await PipeTestClient.SendAsync(
                    client,
                    Request(ProtocolMethods.AdvanceTime, JsonSerializer.SerializeToElement(new { deltaMs = 500 }), "6")
                )
            ).Ok
        );
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 12, 0, 0, 500, TimeSpan.Zero), clock.GetUtcNow());

        Assert.True((await PipeTestClient.SendAsync(client, Request(ProtocolMethods.ResetClock, null, "7"))).Ok);
        Assert.False(clock.IsFrozen);
    }

    /// <summary>
    /// A timer callback calling SetFixedTime during AdvanceTime is not overwritten backward.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftClock pinned to 2026-01-01T00:00:00Z
    /// - Timer t1 at 100ms calls SetFixedTime(start + 10s); timer t2 is scheduled at 200ms
    ///
    /// Steps:
    /// - Call AdvanceTime(300ms)
    /// - Then call AdvanceTime(100ms)
    ///
    /// Expected:
    /// - After the first AdvanceTime, GetUtcNow equals start + 10s and t2 has not fired
    /// - After the second AdvanceTime(100ms), t2 fires at start + 10.1s
    /// </remarks>
    [Fact]
    public void AdvanceTime_ReentrantSetFixedTime_DoesNotRewindClock()
    {
        var clock = new GraftClock();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var jumped = start.AddSeconds(10);
        clock.SetFixedTime(start);

        var fired = new List<string>();
        using var t1 = clock.CreateTimer(
            _ =>
            {
                fired.Add($"t1@{Ms(clock, start)}");
                clock.SetFixedTime(jumped);
            },
            null,
            TimeSpan.FromMilliseconds(100),
            Timeout.InfiniteTimeSpan
        );
        using var t2 = clock.CreateTimer(_ => fired.Add($"t2@{Ms(clock, start)}"), null, TimeSpan.FromMilliseconds(200), Timeout.InfiniteTimeSpan);

        clock.AdvanceTime(TimeSpan.FromMilliseconds(300));

        Assert.Equal(jumped, clock.GetUtcNow());
        Assert.Equal(["t1@100"], fired);

        clock.AdvanceTime(TimeSpan.FromMilliseconds(100));

        Assert.Equal(["t1@100", "t2@10100"], fired);
        Assert.Equal(jumped.AddMilliseconds(100), clock.GetUtcNow());
    }

    /// <summary>
    /// A timer callback calling Reset during AdvanceTime stops advancing and clears remaining timers.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftClock pinned to 2026-01-01T00:00:00Z
    /// - Timer t1 at 100ms calls Reset(); timer t2 is scheduled at 200ms
    ///
    /// Steps:
    /// - Call AdvanceTime(300ms)
    /// - Re-freeze at start and call AdvanceTime(300ms) again
    ///
    /// Expected:
    /// - Clock is unfrozen after the first AdvanceTime
    /// - t2 never fires before or after re-freezing
    /// </remarks>
    [Fact]
    public void AdvanceTime_ReentrantReset_StopsAdvancingAndClearsTimers()
    {
        var clock = new GraftClock();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        clock.SetFixedTime(start);

        var t2Fired = 0;
        using var t1 = clock.CreateTimer(_ => clock.Reset(), null, TimeSpan.FromMilliseconds(100), Timeout.InfiniteTimeSpan);
        using var t2 = clock.CreateTimer(_ => t2Fired++, null, TimeSpan.FromMilliseconds(200), Timeout.InfiniteTimeSpan);

        clock.AdvanceTime(TimeSpan.FromMilliseconds(300));

        Assert.False(clock.IsFrozen);
        Assert.Equal(0, t2Fired);

        clock.SetFixedTime(start);
        clock.AdvanceTime(TimeSpan.FromMilliseconds(300));

        Assert.Equal(0, t2Fired);
    }

    /// <summary>
    /// SetFixedTime rejects timestamps that would shift an existing timer past DateTimeOffset.MaxValue without mutating state.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Frozen GraftClock at start with timers at 100ms (fits) and 500ms (overflows)
    /// - Unfrozen GraftClock with a timer scheduled 10 seconds from now
    ///
    /// Steps:
    /// - Call SetFixedTime(DateTimeOffset.MaxValue - 200ms) on the frozen clock, then AdvanceTime(500ms)
    /// - Call SetFixedTime(DateTimeOffset.MaxValue) on the unfrozen clock
    ///
    /// Expected:
    /// - Both overflowing SetFixedTime calls throw ArgumentOutOfRangeException
    /// - Frozen clock retains start and fires both timers at 100ms and 500ms without partial shifts
    /// - Unfrozen clock remains unfrozen
    /// </remarks>
    [Fact]
    public void SetFixedTime_OverflowingExistingTimer_ThrowsWithoutMutatingState()
    {
        var frozen = new GraftClock();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        frozen.SetFixedTime(start);

        var fired = new List<string>();
        using var t100 = frozen.CreateTimer(
            _ => fired.Add($"100@{Ms(frozen, start)}"),
            null,
            TimeSpan.FromMilliseconds(100),
            Timeout.InfiniteTimeSpan
        );
        using var t500 = frozen.CreateTimer(
            _ => fired.Add($"500@{Ms(frozen, start)}"),
            null,
            TimeSpan.FromMilliseconds(500),
            Timeout.InfiniteTimeSpan
        );

        Assert.Throws<ArgumentOutOfRangeException>(() => frozen.SetFixedTime(DateTimeOffset.MaxValue.AddMilliseconds(-200)));
        Assert.True(frozen.IsFrozen);
        Assert.Equal(start, frozen.GetUtcNow());

        frozen.AdvanceTime(TimeSpan.FromMilliseconds(500));
        Assert.Equal(["100@100", "500@500"], fired);

        var unfrozen = new GraftClock();
        using var liveTimer = unfrozen.CreateTimer(_ => { }, null, TimeSpan.FromSeconds(10), Timeout.InfiniteTimeSpan);
        Assert.Throws<ArgumentOutOfRangeException>(() => unfrozen.SetFixedTime(DateTimeOffset.MaxValue));
        Assert.False(unfrozen.IsFrozen);
    }

    /// <summary>
    /// AdvanceTime rejects deltas that would exceed DateTimeOffset.MaxValue without freezing or mutating GetUtcNow.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Unfrozen GraftClock
    /// - Frozen GraftClock near DateTimeOffset.MaxValue
    ///
    /// Steps:
    /// - Call AdvanceTime(TimeSpan.MaxValue) on the unfrozen clock
    /// - Call AdvanceTime(200ms) on the clock frozen at MaxValue - 100ms
    ///
    /// Expected:
    /// - Both calls throw ArgumentOutOfRangeException
    /// - Unfrozen clock stays unfrozen; frozen clock retains its timestamp
    /// </remarks>
    [Fact]
    public void AdvanceTime_OverflowingMaxValue_ThrowsWithoutFreezingOrMutating()
    {
        var unfrozen = new GraftClock();
        Assert.Throws<ArgumentOutOfRangeException>(() => unfrozen.AdvanceTime(TimeSpan.MaxValue));
        Assert.False(unfrozen.IsFrozen);

        var nearMax = DateTimeOffset.MaxValue.AddMilliseconds(-100);
        var frozen = new GraftClock();
        frozen.SetFixedTime(nearMax);

        Assert.Throws<ArgumentOutOfRangeException>(() => frozen.AdvanceTime(TimeSpan.FromMilliseconds(200)));
        Assert.Equal(nearMax, frozen.GetUtcNow());
    }

    /// <summary>
    /// A periodic timer whose next due time overflows DateTimeOffset.MaxValue stops rescheduling cleanly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftClock frozen at DateTimeOffset.MaxValue - 50ms
    /// - Periodic timer due in 10ms with period 100ms
    ///
    /// Steps:
    /// - Call AdvanceTime(50ms)
    ///
    /// Expected:
    /// - Timer fires once at MaxValue - 40ms without throwing
    /// - GetUtcNow reaches DateTimeOffset.MaxValue
    /// </remarks>
    [Fact]
    public void AdvanceTime_PeriodicTimerRescheduleOverflow_StopsReschedulingCleanly()
    {
        var clock = new GraftClock();
        var start = DateTimeOffset.MaxValue.AddMilliseconds(-50);
        clock.SetFixedTime(start);

        var firedAt = new List<DateTimeOffset>();
        using var periodic = clock.CreateTimer(
            _ => firedAt.Add(clock.GetUtcNow()),
            null,
            TimeSpan.FromMilliseconds(10),
            TimeSpan.FromMilliseconds(100)
        );

        clock.AdvanceTime(TimeSpan.FromMilliseconds(50));

        Assert.Equal([start.AddMilliseconds(10)], firedAt);
        Assert.Equal(DateTimeOffset.MaxValue, clock.GetUtcNow());
    }

    /// <summary>
    /// Timer Change and CreateTimer reject an overflowing dueTime without altering the existing schedule.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftClock frozen at DateTimeOffset.MaxValue - 100ms
    /// - Periodic timer scheduled at 50ms every 50ms
    ///
    /// Steps:
    /// - Call timer.Change(200ms, Infinite)
    /// - Call clock.CreateTimer with dueTime 200ms
    /// - Call AdvanceTime(100ms)
    ///
    /// Expected:
    /// - Both Change and CreateTimer throw ArgumentOutOfRangeException
    /// - The existing periodic timer still fires twice at 50ms and 100ms
    /// </remarks>
    [Fact]
    public void TimerChange_OverflowingDueTime_ThrowsWithoutMutatingSchedule()
    {
        var clock = new GraftClock();
        var start = DateTimeOffset.MaxValue.AddMilliseconds(-100);
        clock.SetFixedTime(start);

        var fired = 0;
        using var timer = clock.CreateTimer(_ => fired++, null, TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50));

        Assert.Throws<ArgumentOutOfRangeException>(() => timer.Change(TimeSpan.FromMilliseconds(200), Timeout.InfiniteTimeSpan));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            clock.CreateTimer(_ => fired += 100, null, TimeSpan.FromMilliseconds(200), Timeout.InfiniteTimeSpan)
        );

        clock.AdvanceTime(TimeSpan.FromMilliseconds(100));
        Assert.Equal(2, fired);
    }

    /// <summary>
    /// An unfrozen GraftClock delegates timers to TimeProvider.System so Task.Delay completes in real time.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh unfrozen GraftClock
    ///
    /// Steps:
    /// - Await Task.Delay(30ms, clock) raced against a 2-second timeout
    ///
    /// Expected:
    /// - The clock delay task completes first and IsFrozen remains false
    /// </remarks>
    [Fact]
    public async Task UnfrozenClock_TaskDelay_CompletesInRealTime()
    {
        var clock = new GraftClock();

        Assert.False(clock.IsFrozen);
        var delayTask = Task.Delay(TimeSpan.FromMilliseconds(30), clock);
        var completed = await Task.WhenAny(delayTask, Task.Delay(TimeSpan.FromSeconds(2)));
        Assert.Same(delayTask, completed);
        Assert.False(clock.IsFrozen);
    }

    /// <summary>
    /// Reset clears previously registered virtual timers so they cannot fire in subsequent frozen runs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftClock pinned to start with a timer scheduled at 100ms
    ///
    /// Steps:
    /// - Call Reset()
    /// - Call SetFixedTime(start) and AdvanceTime(100ms)
    ///
    /// Expected:
    /// - The pre-reset timer does not fire
    /// </remarks>
    [Fact]
    public void Reset_ClearsStaleVirtualTimers()
    {
        var clock = new GraftClock();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        clock.SetFixedTime(start);

        var staleFired = 0;
        using var stale = clock.CreateTimer(_ => staleFired++, null, TimeSpan.FromMilliseconds(100), Timeout.InfiniteTimeSpan);

        clock.Reset();
        clock.SetFixedTime(start);
        clock.AdvanceTime(TimeSpan.FromMilliseconds(100));

        Assert.Equal(0, staleFired);
    }

    /// <summary>
    /// Concurrent CreateTimer and SetFixedTime register and shift the timer atomically.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 200 fresh GraftClock instances
    /// - Target fixed time set to 2020-01-01T00:00:00Z (well before wall-clock time)
    ///
    /// Steps:
    /// - On each iteration, release CreateTimer(10s) and SetFixedTime(target) across a 2-thread barrier
    /// - Wait for both tasks and call AdvanceTime(11s)
    ///
    /// Expected:
    /// - The newly created timer fires exactly once on every iteration
    /// </remarks>
    [Fact]
    public async Task CreateTimer_ConcurrentWithSetFixedTime_NeverLeavesTimerUnshifted()
    {
        var target = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

        for (var i = 0; i < 200; i++)
        {
            var clock = new GraftClock();
            var fired = 0;
            ITimer? timer = null;
            using var barrier = new Barrier(2);

            var createTask = Task.Run(() =>
            {
                barrier.SignalAndWait();
                timer = clock.CreateTimer(_ => Interlocked.Increment(ref fired), null, TimeSpan.FromSeconds(10), Timeout.InfiniteTimeSpan);
            });
            var setTask = Task.Run(() =>
            {
                barrier.SignalAndWait();
                clock.SetFixedTime(target);
            });

            await Task.WhenAll(createTask, setTask);
            using (timer)
            {
                clock.AdvanceTime(TimeSpan.FromSeconds(11));
                Assert.True(Volatile.Read(ref fired) == 1, $"Iteration {i}: expected timer to fire once, fired={fired}.");
            }
        }
    }

    /// <summary>
    /// A timer callback calling a longer nested AdvanceTime is not rewound when the outer AdvanceTime finishes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftClock pinned to 2026-01-01T00:00:00Z
    /// - Timer t1 at 100ms calls AdvanceTime(500ms); timer t2 is scheduled at 400ms
    ///
    /// Steps:
    /// - Call AdvanceTime(300ms)
    ///
    /// Expected:
    /// - Callbacks fire in order: t1@100, t2@400
    /// - GetUtcNow remains at start + 600ms after the outer AdvanceTime returns
    /// </remarks>
    [Fact]
    public void AdvanceTime_NestedLongerAdvance_DoesNotRewindClock()
    {
        var clock = new GraftClock();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        clock.SetFixedTime(start);

        var fired = new List<string>();
        DateTimeOffset innerEnd = default;
        using var t1 = clock.CreateTimer(
            _ =>
            {
                fired.Add($"t1@{Ms(clock, start)}");
                clock.AdvanceTime(TimeSpan.FromMilliseconds(500));
                innerEnd = clock.GetUtcNow();
            },
            null,
            TimeSpan.FromMilliseconds(100),
            Timeout.InfiniteTimeSpan
        );
        using var t2 = clock.CreateTimer(_ => fired.Add($"t2@{Ms(clock, start)}"), null, TimeSpan.FromMilliseconds(400), Timeout.InfiniteTimeSpan);

        clock.AdvanceTime(TimeSpan.FromMilliseconds(300));

        Assert.Equal(["t1@100", "t2@400"], fired);
        Assert.Equal(start.AddMilliseconds(600), innerEnd);
        Assert.Equal(start.AddMilliseconds(600), clock.GetUtcNow());
    }

    /// <summary>
    /// A concurrent AdvanceTime that finishes earlier with a later target is not rewound by an in-flight shorter AdvanceTime.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh GraftClock pinned to 2026-01-01T00:00:00Z
    /// - Timer t1 at 50ms signals entered and waits on release (5s timeout)
    ///
    /// Steps:
    /// - Start Task A calling AdvanceTime(100ms) and wait until t1 pauses inside its callback
    /// - Call AdvanceTime(500ms) on the test thread so virtual time reaches start + 550ms
    /// - Release Task A and wait for it to finish
    ///
    /// Expected:
    /// - GetUtcNow equals start + 550ms both after the 500ms advance and after Task A returns
    /// </remarks>
    [Fact]
    public async Task AdvanceTime_ConcurrentLongerAdvance_DoesNotRewindClock()
    {
        var clock = new GraftClock();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        clock.SetFixedTime(start);

        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var gateTimeout = TimeSpan.FromSeconds(5);

        using var t1 = clock.CreateTimer(
            _ =>
            {
                entered.Set();
                Assert.True(release.Wait(gateTimeout), "Timed out waiting for concurrent AdvanceTime gate release.");
            },
            null,
            TimeSpan.FromMilliseconds(50),
            Timeout.InfiniteTimeSpan
        );

        var shorterAdvance = Task.Run(() => clock.AdvanceTime(TimeSpan.FromMilliseconds(100)));
        try
        {
            Assert.True(entered.Wait(gateTimeout), "Timed out waiting for timer callback entry.");
            clock.AdvanceTime(TimeSpan.FromMilliseconds(500));
            Assert.Equal(start.AddMilliseconds(550), clock.GetUtcNow());
        }
        finally
        {
            release.Set();
        }

        await shorterAdvance.WaitAsync(gateTimeout);
        Assert.Equal(start.AddMilliseconds(550), clock.GetUtcNow());
    }

    private static int Ms(GraftClock clock, DateTimeOffset start) => (int)(clock.GetUtcNow() - start).TotalMilliseconds;

    private static RequestMessage Request(string method, JsonElement? parameters, string id) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Method = method,
            Params = parameters,
        };
}
