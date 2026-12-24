using Graft.Core.Diagnostics;

namespace Graft.Core;

/// <summary>
/// Represents an active logical test step started by <see cref="GraftSession.BeginStep(string)"/> or <see cref="GraftSession.BeginStep(string, string?)"/>.
/// </summary>
/// <remarks>
/// Call <see cref="MarkFailed"/> when a non-<see cref="GraftException"/> (such as an assertion failure)
/// is thrown inside the step so the timeline records <c>"failed"</c> instead of <c>"passed"</c> on dispose.
/// </remarks>
public sealed class StepScope : IDisposable
{
    private readonly StepTracker _owner;
    private readonly StepTracker.StepRecord _record;
    private volatile bool _failed;
    private int _disposed;

    internal StepScope(StepTracker owner, StepTracker.StepRecord record)
    {
        _owner = owner;
        _record = record;
    }

    /// <summary>
    /// Marks this step so disposal records <c>"failed"</c> instead of <c>"passed"</c>.
    /// </summary>
    /// <remarks>
    /// Safe to call multiple times. Calling this method after <see cref="Dispose"/> does not change the recorded status.
    /// </remarks>
    public void MarkFailed() => _failed = true;

    /// <summary>
    /// Closes this step and records its elapsed duration and status in the session timeline.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _owner.Complete(_record, _failed);
    }
}
