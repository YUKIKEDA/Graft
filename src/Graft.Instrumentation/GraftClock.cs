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
    private long _epoch;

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

        lock (_gate)
        {
            var isFrozen = _isFrozen;
            var nowUtc = isFrozen ? _utcNow : DateTimeOffset.UtcNow;
            var (nextDueUtc, normalizedPeriod) = ComputeSchedule(dueTime, period, nowUtc, nameof(dueTime));

            var timer = new VirtualTimer(this, callback, state, nextDueUtc, normalizedPeriod);

            if (!isFrozen && dueTime != Timeout.InfiniteTimeSpan)
            {
                var epoch = _epoch;
                var version = timer.ScheduleVersion;
                var systemTimer = TimeProvider.System.CreateTimer(_ => timer.FireFromSystem(epoch, version), null, dueTime, period);
                timer.AttachSystemTimer(systemTimer);
            }

            _timers.Add(timer);
            return timer;
        }
    }

    /// <summary>
    /// Pins the clock to <paramref name="utcTime"/> (normalized to UTC).
    /// </summary>
    /// <param name="utcTime">Target timestamp.</param>
    /// <exception cref="ArgumentOutOfRangeException">Shifting an existing timer would overflow or underflow <see cref="DateTimeOffset"/>.</exception>
    public void SetFixedTime(DateTimeOffset utcTime)
    {
        var utc = utcTime.ToUniversalTime();
        List<ITimer>? toDispose = null;

        lock (_gate)
        {
            var previous = _isFrozen ? _utcNow : DateTimeOffset.UtcNow;
            var shift = utc - previous;
            List<(VirtualTimer Timer, DateTimeOffset NextDue)>? shifted = null;

            foreach (var timer in _timers)
            {
                if (timer.IsDisposed || timer.NextDueUtc is not { } due)
                {
                    continue;
                }

                if (!TryAddUtc(due, shift, out var newDue))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(utcTime),
                        utcTime,
                        "Setting fixed time would shift an existing timer outside the representable DateTimeOffset range."
                    );
                }

                shifted ??= new List<(VirtualTimer, DateTimeOffset)>(_timers.Count);
                shifted.Add((timer, newDue));
            }

            _epoch++;
            _utcNow = utc;
            _isFrozen = true;

            if (shifted is not null)
            {
                foreach (var (timer, newDue) in shifted)
                {
                    timer.NextDueUtc = newDue;
                }
            }

            foreach (var timer in _timers)
            {
                timer.DetachSystemTimer(ref toDispose);
            }
        }

        DisposeTimers(toDispose);
    }

    /// <summary>
    /// Advances virtual time by <paramref name="delta"/> and fires due <see cref="ITimer"/> callbacks deterministically in order.
    /// </summary>
    /// <param name="delta">Non-negative duration to advance.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delta"/> is negative or would exceed <see cref="DateTimeOffset.MaxValue"/>.</exception>
    public void AdvanceTime(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "Time advance delta must be non-negative.");
        }

        DateTimeOffset targetUtc;
        long epoch;
        List<ITimer>? toDispose = null;

        lock (_gate)
        {
            var baseUtc = _isFrozen ? _utcNow : DateTimeOffset.UtcNow;
            if (!TryAddUtc(baseUtc, delta, out targetUtc))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(delta),
                    delta,
                    "Target time after advance is outside the representable DateTimeOffset range."
                );
            }

            if (!_isFrozen)
            {
                _epoch++;
                _utcNow = baseUtc;
                _isFrozen = true;
                foreach (var timer in _timers)
                {
                    timer.DetachSystemTimer(ref toDispose);
                }
            }

            epoch = _epoch;
        }

        DisposeTimers(toDispose);

        while (true)
        {
            VirtualTimer? nextTimer = null;
            DateTimeOffset nextDue = default;

            lock (_gate)
            {
                if (_epoch != epoch)
                {
                    return;
                }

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
                    if (targetUtc > _utcNow)
                    {
                        _utcNow = targetUtc;
                    }

                    return;
                }

                if (nextDue > _utcNow)
                {
                    _utcNow = nextDue;
                }

                nextTimer.NextDueUtc = nextTimer.Period is { } period && TryAddUtc(nextDue, period, out var rescheduled) ? rescheduled : null;
            }

            nextTimer.Fire();
        }
    }

    /// <summary>
    /// Returns the clock to live system time and detaches previously tracked timers.
    /// </summary>
    public void Reset()
    {
        List<ITimer>? toDispose = null;

        lock (_gate)
        {
            _epoch++;
            _isFrozen = false;
            _utcNow = DateTimeOffset.UtcNow;

            foreach (var timer in _timers)
            {
                timer.DetachForReset(ref toDispose);
            }

            _timers.Clear();
        }

        DisposeTimers(toDispose);
    }

    private static (DateTimeOffset? NextDueUtc, TimeSpan? Period) ComputeSchedule(
        TimeSpan dueTime,
        TimeSpan period,
        DateTimeOffset nowUtc,
        string dueParamName
    )
    {
        var normalizedPeriod = period == Timeout.InfiniteTimeSpan || period <= TimeSpan.Zero ? (TimeSpan?)null : period;
        if (dueTime == Timeout.InfiniteTimeSpan)
        {
            return (null, normalizedPeriod);
        }

        var effectiveDue = dueTime < TimeSpan.Zero ? TimeSpan.Zero : dueTime;
        if (!TryAddUtc(nowUtc, effectiveDue, out var nextDue))
        {
            throw new ArgumentOutOfRangeException(dueParamName, dueTime, "Timer due time is outside the representable DateTimeOffset range.");
        }

        return (nextDue, normalizedPeriod);
    }

    private static bool TryAddUtc(DateTimeOffset utc, TimeSpan offset, out DateTimeOffset result)
    {
        var ticks = utc.UtcTicks;
        var offsetTicks = offset.Ticks;
        if (offsetTicks >= 0)
        {
            if (offsetTicks > DateTimeOffset.MaxValue.UtcTicks - ticks)
            {
                result = default;
                return false;
            }
        }
        else if (offsetTicks < DateTimeOffset.MinValue.UtcTicks - ticks)
        {
            result = default;
            return false;
        }

        result = new DateTimeOffset(ticks + offsetTicks, TimeSpan.Zero);
        return true;
    }

    private static void DisposeTimers(List<ITimer>? timers)
    {
        if (timers is null)
        {
            return;
        }

        foreach (var timer in timers)
        {
            timer.Dispose();
        }
    }

    private sealed class VirtualTimer : ITimer
    {
        private static long _nextSequence;

        private readonly GraftClock _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;
        private ITimer? _systemTimer;
        private long _scheduleVersion;

        public VirtualTimer(GraftClock owner, TimerCallback callback, object? state, DateTimeOffset? nextDueUtc, TimeSpan? period)
        {
            _owner = owner;
            _callback = callback;
            _state = state;
            NextDueUtc = nextDueUtc;
            Period = period;
            Sequence = Interlocked.Increment(ref _nextSequence);
        }

        public long Sequence { get; }

        public DateTimeOffset? NextDueUtc { get; set; }

        public TimeSpan? Period { get; private set; }

        public bool IsDisposed { get; private set; }

        public long ScheduleVersion => _scheduleVersion;

        public void AttachSystemTimer(ITimer systemTimer) => _systemTimer = systemTimer;

        public void DetachSystemTimer(ref List<ITimer>? toDispose)
        {
            _scheduleVersion++;
            if (_systemTimer is not { } systemTimer)
            {
                return;
            }

            toDispose ??= [];
            toDispose.Add(systemTimer);
            _systemTimer = null;
        }

        public void DetachForReset(ref List<ITimer>? toDispose)
        {
            IsDisposed = true;
            NextDueUtc = null;
            Period = null;
            DetachSystemTimer(ref toDispose);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            ITimer? oldSystemTimer;

            lock (_owner._gate)
            {
                if (IsDisposed)
                {
                    return false;
                }

                var isFrozen = _owner._isFrozen;
                var nowUtc = isFrozen ? _owner._utcNow : DateTimeOffset.UtcNow;
                var (nextDueUtc, normalizedPeriod) = ComputeSchedule(dueTime, period, nowUtc, nameof(dueTime));

                ITimer? newSystemTimer = null;
                var nextVersion = _scheduleVersion + 1;
                if (!isFrozen && dueTime != Timeout.InfiniteTimeSpan)
                {
                    var epoch = _owner._epoch;
                    newSystemTimer = TimeProvider.System.CreateTimer(_ => FireFromSystem(epoch, nextVersion), null, dueTime, period);
                }

                _scheduleVersion = nextVersion;
                NextDueUtc = nextDueUtc;
                Period = normalizedPeriod;
                oldSystemTimer = _systemTimer;
                _systemTimer = newSystemTimer;
            }

            oldSystemTimer?.Dispose();
            return true;
        }

        public void Fire() => _callback(_state);

        public void FireFromSystem(long epoch, long version)
        {
            lock (_owner._gate)
            {
                if (IsDisposed || _owner._isFrozen || _owner._epoch != epoch || _scheduleVersion != version)
                {
                    return;
                }

                if (Period is { } period)
                {
                    NextDueUtc = TryAddUtc(DateTimeOffset.UtcNow, period, out var nextDue) ? nextDue : null;
                }
                else
                {
                    NextDueUtc = null;
                }
            }

            _callback(_state);
        }

        public void Dispose()
        {
            ITimer? systemTimer;

            lock (_owner._gate)
            {
                if (IsDisposed)
                {
                    return;
                }

                IsDisposed = true;
                _scheduleVersion++;
                NextDueUtc = null;
                Period = null;
                systemTimer = _systemTimer;
                _systemTimer = null;
                _owner._timers.Remove(this);
            }

            systemTimer?.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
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
