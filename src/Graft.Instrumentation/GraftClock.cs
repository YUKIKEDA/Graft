namespace Graft.Instrumentation;

/// <summary>
/// Opt-in deterministic <see cref="TimeProvider"/> seam for applications under test.
/// </summary>
/// <remarks>
/// In <c>GRAFT_TEST</c> builds, inject <see cref="Current"/> (or a dedicated instance registered with
/// <c>Register</c>) so Graft can drive <c>setFixedTime</c>, <c>advanceTime</c>, and <c>resetClock</c>
/// deterministically without real-time sleeps. In non-<c>GRAFT_TEST</c> builds, <see cref="Current"/>
/// returns <see cref="TimeProvider.System"/> with zero test overhead.
/// </remarks>
#if GRAFT_TEST
public sealed class GraftClock : TimeProvider
{
    private static readonly object SharedGate = new();
    private static GraftClock? _registered;

    private readonly object _gate = new();
    private readonly List<VirtualTimer> _timers = [];
    private DateTimeOffset _utcNow;
    private bool _isFrozen;

    /// <summary>
    /// Initializes a new instance of the <see cref="GraftClock"/> class.
    /// </summary>
    public GraftClock()
    {
        _utcNow = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Gets the process-wide clock provider registered with the agent (creating and registering one on first access).
    /// </summary>
    public static TimeProvider Current
    {
        get
        {
            lock (SharedGate)
            {
                _registered ??= new GraftClock();
                return _registered;
            }
        }
    }

    /// <summary>
    /// Gets the currently registered <see cref="GraftClock"/> instance, or <see langword="null"/> if the app has not registered one.
    /// </summary>
    public static GraftClock? Registered
    {
        get
        {
            lock (SharedGate)
            {
                return _registered;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether this clock is currently pinned to virtual time.
    /// </summary>
    public bool IsFrozen
    {
        get
        {
            lock (_gate)
            {
                return _isFrozen;
            }
        }
    }

    /// <summary>
    /// Registers a <see cref="GraftClock"/> instance for remote control via the agent pipe.
    /// </summary>
    /// <param name="clock">Clock instance to register, or <see langword="null"/> to create and register a new one.</param>
    /// <returns>The registered clock instance.</returns>
    public static GraftClock Register(GraftClock? clock = null)
    {
        var instance = clock ?? new GraftClock();
        lock (SharedGate)
        {
            _registered = instance;
        }

        return instance;
    }

    /// <summary>
    /// Clears the registered clock instance (tests only).
    /// </summary>
    public static void ResetRegistrationForTests()
    {
        lock (SharedGate)
        {
            _registered = null;
        }
    }

    /// <inheritdoc />
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _isFrozen ? _utcNow : DateTimeOffset.UtcNow;
        }
    }

    /// <inheritdoc />
    public override long GetTimestamp()
    {
        lock (_gate)
        {
            return (_isFrozen ? _utcNow : DateTimeOffset.UtcNow).UtcTicks;
        }
    }

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new VirtualTimer(this, callback, state, dueTime, period);
        lock (_gate)
        {
            _timers.Add(timer);
        }

        return timer;
    }

    /// <summary>
    /// Pins the clock to <paramref name="utcTime"/> (normalized to UTC).
    /// </summary>
    /// <param name="utcTime">Target timestamp.</param>
    public void SetFixedTime(DateTimeOffset utcTime)
    {
        var utc = utcTime.ToUniversalTime();
        lock (_gate)
        {
            var previous = _isFrozen ? _utcNow : DateTimeOffset.UtcNow;
            var shift = utc - previous;
            _utcNow = utc;
            _isFrozen = true;
            foreach (var timer in _timers)
            {
                if (!timer.IsDisposed && timer.NextDueUtc is { } due)
                {
                    timer.NextDueUtc = due + shift;
                }
            }
        }
    }

    /// <summary>
    /// Advances virtual time by <paramref name="delta"/> and fires due <see cref="ITimer"/> callbacks deterministically in order.
    /// </summary>
    /// <param name="delta">Non-negative duration to advance.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delta"/> is negative.</exception>
    public void AdvanceTime(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "Time advance delta must be non-negative.");
        }

        DateTimeOffset targetUtc;
        lock (_gate)
        {
            if (!_isFrozen)
            {
                _utcNow = DateTimeOffset.UtcNow;
                _isFrozen = true;
            }

            targetUtc = _utcNow + delta;
        }

        while (true)
        {
            VirtualTimer? nextTimer = null;
            DateTimeOffset nextDue = default;

            lock (_gate)
            {
                foreach (var timer in _timers)
                {
                    if (timer.IsDisposed || timer.NextDueUtc is not { } due || due > targetUtc)
                    {
                        continue;
                    }

                    if (nextTimer is null || due < nextDue || (due == nextDue && timer.Sequence < nextTimer.Sequence))
                    {
                        nextTimer = timer;
                        nextDue = due;
                    }
                }

                if (nextTimer is null)
                {
                    _utcNow = targetUtc;
                    return;
                }

                _utcNow = nextDue;
                nextTimer.NextDueUtc = nextTimer.Period is { } period && period > TimeSpan.Zero ? nextDue + period : null;
            }

            nextTimer.Fire();
        }
    }

    /// <summary>
    /// Returns the clock to live system time.
    /// </summary>
    public void Reset()
    {
        lock (_gate)
        {
            _isFrozen = false;
            _utcNow = DateTimeOffset.UtcNow;
        }
    }

    private void RemoveTimer(VirtualTimer timer)
    {
        lock (_gate)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class VirtualTimer : ITimer
    {
        private static long _nextSequence;

        private readonly GraftClock _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;

        public VirtualTimer(GraftClock owner, TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _owner = owner;
            _callback = callback;
            _state = state;
            Sequence = Interlocked.Increment(ref _nextSequence);
            ApplySchedule(dueTime, period, owner.GetUtcNow());
        }

        public long Sequence { get; }

        public DateTimeOffset? NextDueUtc { get; set; }

        public TimeSpan? Period { get; private set; }

        public bool IsDisposed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_owner._gate)
            {
                if (IsDisposed)
                {
                    return false;
                }

                ApplySchedule(dueTime, period, _owner._isFrozen ? _owner._utcNow : DateTimeOffset.UtcNow);
                return true;
            }
        }

        public void Fire() => _callback(_state);

        public void Dispose()
        {
            lock (_owner._gate)
            {
                if (IsDisposed)
                {
                    return;
                }

                IsDisposed = true;
                NextDueUtc = null;
            }

            _owner.RemoveTimer(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        private void ApplySchedule(TimeSpan dueTime, TimeSpan period, DateTimeOffset nowUtc)
        {
            Period = period == Timeout.InfiniteTimeSpan || period <= TimeSpan.Zero ? null : period;
            NextDueUtc = dueTime == Timeout.InfiniteTimeSpan ? null : nowUtc + (dueTime < TimeSpan.Zero ? TimeSpan.Zero : dueTime);
        }
    }
}
#else
public static class GraftClock
{
    /// <summary>
    /// Gets <see cref="TimeProvider.System"/> in non-<c>GRAFT_TEST</c> builds.
    /// </summary>
    public static TimeProvider Current => TimeProvider.System;
}
#endif
