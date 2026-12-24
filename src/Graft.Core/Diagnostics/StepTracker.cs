using System.Diagnostics;
using System.Text.Json.Serialization;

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
    /// <param name="description">Optional non-empty step description.</param>
    /// <returns>A <see cref="StepScope"/> that closes the step when disposed.</returns>
    public StepScope Begin(string name, string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (description is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(description);
        }

        StepRecord record;
        lock (_gate)
        {
            var parentId = _active.Count > 0 ? _active[^1].Id : (int?)null;
            record = new StepRecord
            {
                Id = _nextId++,
                Name = name,
                Description = description,
                ParentId = parentId,
                StartedTimestamp = Stopwatch.GetTimestamp(),
                Status = TimelineStepStatus.Running,
            };
            _all.Add(record);
            _active.Add(record);
        }

        return new StepScope(this, record);
    }

    /// <summary>
    /// Gets the innermost active step id, active breadcrumb snapshot, and innermost step description.
    /// </summary>
    public (int? StepId, IReadOnlyList<string>? StepPath, string? StepDescription) GetCurrentContext()
    {
        lock (_gate)
        {
            if (_active.Count == 0)
            {
                return (null, null, null);
            }

            var path = new string[_active.Count];
            for (var i = 0; i < _active.Count; i++)
            {
                path[i] = _active[i].Name;
            }

            var innermost = _active[^1];
            return (innermost.Id, path, innermost.Description);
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
                    Description = s.Description,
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

    internal void Complete(StepRecord record, bool failed)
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

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Description { get; init; }

        public int? ParentId { get; init; }

        public string Status { get; init; } = string.Empty;

        public double DurationMs { get; init; }

        public int? StartFrameIndex { get; init; }

        public int? EndFrameIndex { get; init; }
    }

    internal sealed class StepRecord
    {
        public int Id { get; init; }

        public string Name { get; init; } = string.Empty;

        public string? Description { get; init; }

        public int? ParentId { get; init; }

        public long StartedTimestamp { get; init; }

        public string Status { get; set; } = TimelineStepStatus.Running;

        public double? DurationMs { get; set; }

        public int? StartFrameIndex { get; set; }

        public int? EndFrameIndex { get; set; }

        public bool Completed { get; set; }
    }
}
