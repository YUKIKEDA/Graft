using System.Diagnostics;

namespace Graft.Core.Diagnostics;

/// <summary>
/// Tracks active and completed logical test steps (supporting nesting) for timeline grouping and failure breadcrumbs.
/// </summary>
internal sealed class StepTracker
{
    private readonly object _gate = new();
    private readonly List<StepRecord> _all = [];
    private readonly List<StepRecord> _active = [];
    private int _nextId = 1;

    /// <summary>
    /// Starts a new step (nested under the currently active step, if any).
    /// </summary>
    /// <param name="name">Non-empty step label.</param>
    /// <returns>An <see cref="IDisposable"/> handle that closes the step.</returns>
    public StepHandle Begin(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        StepRecord record;
        lock (_gate)
        {
            var parentId = _active.Count > 0 ? _active[^1].Id : (int?)null;
            record = new StepRecord
            {
                Id = _nextId++,
                Name = name,
                ParentId = parentId,
                StartedTimestamp = Stopwatch.GetTimestamp(),
                Status = TimelineStepStatus.Running,
            };
            _all.Add(record);
            _active.Add(record);
        }

        return new StepHandle(this, record);
    }

    /// <summary>
    /// Gets the active step breadcrumb from outermost to innermost, or <see langword="null"/> when no step is active.
    /// </summary>
    public IReadOnlyList<string>? GetActivePath()
    {
        lock (_gate)
        {
            if (_active.Count == 0)
            {
                return null;
            }

            var path = new string[_active.Count];
            for (var i = 0; i < _active.Count; i++)
            {
                path[i] = _active[i].Name;
            }

            return path;
        }
    }

    /// <summary>
    /// Gets the innermost active step id and active breadcrumb snapshot.
    /// </summary>
    public (int? StepId, IReadOnlyList<string>? StepPath) GetCurrentContext()
    {
        lock (_gate)
        {
            if (_active.Count == 0)
            {
                return (null, null);
            }

            var path = new string[_active.Count];
            for (var i = 0; i < _active.Count; i++)
            {
                path[i] = _active[i].Name;
            }

            return (_active[^1].Id, path);
        }
    }

    /// <summary>
    /// Marks every currently active step as failed (used when an operation throws inside a step).
    /// </summary>
    public void MarkActiveFailed()
    {
        lock (_gate)
        {
            foreach (var step in _active)
            {
                step.Status = TimelineStepStatus.Failed;
            }
        }
    }

    /// <summary>
    /// Records that a frame was captured while the given step id was active.
    /// </summary>
    public void AttachFrame(int? stepId, int frameIndex)
    {
        if (stepId is null)
        {
            return;
        }

        lock (_gate)
        {
            var currentId = stepId;
            while (currentId is not null)
            {
                var step = _all.FirstOrDefault(s => s.Id == currentId.Value);
                if (step is null)
                {
                    break;
                }

                step.StartFrameIndex = step.StartFrameIndex is null ? frameIndex : Math.Min(step.StartFrameIndex.Value, frameIndex);
                step.EndFrameIndex = step.EndFrameIndex is null ? frameIndex : Math.Max(step.EndFrameIndex.Value, frameIndex);
                currentId = step.ParentId;
            }
        }
    }

    /// <summary>
    /// Takes an immutable snapshot of all recorded steps in creation order.
    /// </summary>
    public TimelineStepSnapshot[] Snapshot()
    {
        lock (_gate)
        {
            if (_all.Count == 0)
            {
                return [];
            }

            var result = new TimelineStepSnapshot[_all.Count];
            for (var i = 0; i < _all.Count; i++)
            {
                var s = _all[i];
                var elapsedMs =
                    s.DurationMs ?? Math.Round(Stopwatch.GetElapsedTime(s.StartedTimestamp).TotalMilliseconds, 1, MidpointRounding.AwayFromZero);
                result[i] = new TimelineStepSnapshot
                {
                    Id = s.Id,
                    Name = s.Name,
                    ParentId = s.ParentId,
                    Status = s.Status,
                    DurationMs = elapsedMs,
                    StartFrameIndex = s.StartFrameIndex,
                    EndFrameIndex = s.EndFrameIndex,
                };
            }

            return result;
        }
    }

    private void Complete(StepRecord record, bool failed)
    {
        lock (_gate)
        {
            if (record.Completed)
            {
                return;
            }

            record.Completed = true;
            record.DurationMs = Math.Round(Stopwatch.GetElapsedTime(record.StartedTimestamp).TotalMilliseconds, 1, MidpointRounding.AwayFromZero);
            if (failed || record.Status == TimelineStepStatus.Failed)
            {
                record.Status = TimelineStepStatus.Failed;
            }
            else
            {
                record.Status = TimelineStepStatus.Passed;
            }

            for (var i = _active.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_active[i], record))
                {
                    _active.RemoveAt(i);
                    break;
                }
            }
        }
    }

    internal static class TimelineStepStatus
    {
        public const string Running = "running";
        public const string Passed = "passed";
        public const string Failed = "failed";
    }

    internal sealed class TimelineStepSnapshot
    {
        public int Id { get; init; }

        public string Name { get; init; } = string.Empty;

        public int? ParentId { get; init; }

        public string Status { get; init; } = string.Empty;

        public double DurationMs { get; init; }

        public int? StartFrameIndex { get; init; }

        public int? EndFrameIndex { get; init; }
    }

    internal sealed class StepHandle : IDisposable
    {
        private readonly StepTracker _owner;
        private readonly StepRecord _record;
        private bool _failed;
        private int _disposed;

        internal StepHandle(StepTracker owner, StepRecord record)
        {
            _owner = owner;
            _record = record;
        }

        public void MarkFailed() => _failed = true;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _owner.Complete(_record, _failed);
        }
    }

    internal sealed class StepRecord
    {
        public int Id { get; init; }

        public string Name { get; init; } = string.Empty;

        public int? ParentId { get; init; }

        public long StartedTimestamp { get; init; }

        public string Status { get; set; } = TimelineStepStatus.Running;

        public double? DurationMs { get; set; }

        public int? StartFrameIndex { get; set; }

        public int? EndFrameIndex { get; set; }

        public bool Completed { get; set; }
    }
}
