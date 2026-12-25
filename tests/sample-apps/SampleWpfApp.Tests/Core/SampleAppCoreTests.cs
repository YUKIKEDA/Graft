using SampleApp.Core.Data;
using SampleApp.Core.Models;
using SampleApp.Core.Solver;

namespace SampleWpfApp.Tests.Core;

public sealed class SampleAppCoreTests
{
    /// <summary>
    /// SyntheticDatasetGenerator produces deterministic datasets for the same seed and count.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - None
    ///
    /// Steps:
    /// - Generate two 48-row datasets with seed 42
    /// - Generate a 5,000-row dataset for virtualization sizing
    ///
    /// Expected:
    /// - Both 48-row datasets are identical
    /// - The large dataset contains 5,000 finite rows with sequential IDs
    /// </remarks>
    [Fact]
    public void SyntheticDatasetGenerator_IsDeterministicAndSupportsLargeCounts()
    {
        var first = SyntheticDatasetGenerator.Generate(48, seed: 42);
        var second = SyntheticDatasetGenerator.Generate(48, seed: 42);
        var large = SyntheticDatasetGenerator.Generate(5000, seed: 42);

        Assert.Equal(48, first.Count);
        Assert.Equal(first, second);
        Assert.Equal(5000, large.Count);
        Assert.Equal(1, large[0].Id);
        Assert.Equal(5000, large[^1].Id);
        Assert.All(large, p => Assert.True(double.IsFinite(p.X1) && double.IsFinite(p.X2) && double.IsFinite(p.Y)));
    }

    /// <summary>
    /// DatasetCsvCodec round-trips rows including commas, quotes, and notes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - DataPoint rows containing commas, double quotes, and inactive flag
    ///
    /// Steps:
    /// - Serialize rows to CSV
    /// - Deserialize CSV back into DataPoint list
    ///
    /// Expected:
    /// - Every field matches the original input exactly
    /// </remarks>
    [Fact]
    public void DatasetCsvCodec_RoundTripsQuotedFields()
    {
        var original = new[]
        {
            new DataPoint(1, -1.25, 0.5, 3.75, true, "Point, A", "Quote \"test\""),
            new DataPoint(2, 2.0, -0.125, 1.5, false, "Point B", "Plain note"),
        };

        var csv = DatasetCsvCodec.Serialize(original);
        var roundTripped = DatasetCsvCodec.Deserialize(csv);

        Assert.Equal(original, roundTripped);
    }

    /// <summary>
    /// DeterministicSurrogateSolver fits Linear, Polynomial, and RBF models with a 15x15 response surface.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Deterministic 48-row synthetic dataset
    ///
    /// Steps:
    /// - Train each ModelKind twice with identical parameters
    ///
    /// Expected:
    /// - R2 and RMSE are finite, R2 exceeds model-appropriate threshold, surface is 15x15, and predictions are deterministic
    /// </remarks>
    [Theory]
    [InlineData(ModelKind.Linear, 0.5)]
    [InlineData(ModelKind.Polynomial, 0.95)]
    [InlineData(ModelKind.Rbf, 0.90)]
    public async Task DeterministicSurrogateSolver_FitsModelDeterministically(ModelKind modelKind, double minR2)
    {
        var points = SyntheticDatasetGenerator.Generate(48, seed: 42);
        var request = new TrainingRequest
        {
            ModelKind = modelKind,
            Regularization = 0.01,
            Epochs = 10,
            StandardizeInputs = true,
            SelectedFeatures = ["X1", "X2"],
            Points = points,
            SurfaceGridSize = 15,
        };

        var solver = new DeterministicSurrogateSolver();
        var events = new List<SolverEvent>();

        var first = await solver.TrainAsync(request, SolverBackend.InProcess, events.Add);
        var second = await solver.TrainAsync(request, SolverBackend.InProcess);

        Assert.True(double.IsFinite(first.Metrics.R2));
        Assert.True(double.IsFinite(first.Metrics.Rmse));
        Assert.True(first.Metrics.R2 >= minR2, $"Expected R2 >= {minR2} for {modelKind}, got {first.Metrics.R2}.");
        Assert.Equal(points.Count, first.PredictedY.Count);
        Assert.Equal(10, first.LossHistory.Count);
        Assert.Equal(15, first.Surface.X1Values.Count);
        Assert.Equal(15, first.Surface.X2Values.Count);
        Assert.Equal(15, first.Surface.YGrid.Count);
        Assert.All(first.Surface.YGrid, row => Assert.Equal(15, row.Count));
        Assert.Equal(first.PredictedY, second.PredictedY);
        Assert.Equal(first.LossHistory, second.LossHistory);
        Assert.Contains(events, e => e.Kind == SolverEventKind.Log);
        Assert.Equal(10, events.Count(e => e.Kind == SolverEventKind.Progress));
        Assert.Single(events, e => e.Kind == SolverEventKind.Completed);
    }

    /// <summary>
    /// DeterministicSurrogateSolver throws InvalidOperationException when FailAtEpoch is reached.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - 48-row synthetic dataset and FailAtEpoch set to 3
    ///
    /// Steps:
    /// - Call TrainAsync with Epochs = 6 and FailAtEpoch = 3
    ///
    /// Expected:
    /// - InvalidOperationException mentioning epoch 3 is thrown after progress events 1 and 2
    /// </remarks>
    [Fact]
    public async Task DeterministicSurrogateSolver_FailAtEpoch_Throws()
    {
        var request = new TrainingRequest
        {
            ModelKind = ModelKind.Linear,
            Epochs = 6,
            FailAtEpoch = 3,
            Points = SyntheticDatasetGenerator.Generate(48, seed: 42),
        };

        var solver = new DeterministicSurrogateSolver();
        var events = new List<SolverEvent>();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => solver.TrainAsync(request, SolverBackend.InProcess, events.Add));

        Assert.Contains("epoch 3", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, events.Count(e => e.Kind == SolverEventKind.Progress));
    }

    /// <summary>
    /// DeterministicSurrogateSolver honors CancellationToken during training loop.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A pre-cancelled CancellationTokenSource
    ///
    /// Steps:
    /// - Call TrainAsync with the cancelled token
    ///
    /// Expected:
    /// - OperationCanceledException is thrown
    /// </remarks>
    [Fact]
    public async Task DeterministicSurrogateSolver_Cancellation_Throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var request = new TrainingRequest
        {
            ModelKind = ModelKind.Linear,
            Epochs = 10,
            Points = SyntheticDatasetGenerator.Generate(48, seed: 42),
        };

        var solver = new DeterministicSurrogateSolver();

        await Assert.ThrowsAsync<OperationCanceledException>(() => solver.TrainAsync(request, SolverBackend.InProcess, cancellationToken: cts.Token));
    }

    /// <summary>
    /// DeterministicSurrogateSolver uses the injected TimeProvider for StepDelayMs delays.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Custom manual TimeProvider tracking created timers
    ///
    /// Steps:
    /// - Start TrainAsync with StepDelayMs = 5000 and Epochs = 2
    /// - Advance the manual TimeProvider twice
    ///
    /// Expected:
    /// - Training completes promptly without waiting 10 real seconds
    /// </remarks>
    [Fact]
    public async Task DeterministicSurrogateSolver_UsesInjectedTimeProvider()
    {
        var timeProvider = new ManualTimeProvider();
        var request = new TrainingRequest
        {
            ModelKind = ModelKind.Linear,
            Epochs = 2,
            StepDelayMs = 5000,
            Points = SyntheticDatasetGenerator.Generate(24, seed: 7),
        };

        var solver = new DeterministicSurrogateSolver(timeProvider);
        var trainTask = solver.TrainAsync(request, SolverBackend.InProcess);

        for (var i = 0; i < 2; i++)
        {
            await timeProvider.WaitForPendingTimerAsync(TimeSpan.FromSeconds(5));
            timeProvider.FireAll();
        }

        var result = await trainTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, result.LossHistory.Count);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly object _lock = new();
        private readonly List<ManualTimer> _timers = [];
        private readonly TaskCompletionSource _timerRegistered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource _nextTimer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            lock (_lock)
            {
                return _now;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state, this);
            lock (_lock)
            {
                _timers.Add(timer);
                _timerRegistered.TrySetResult();
                var current = _nextTimer;
                _nextTimer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                current.TrySetResult();
            }

            return timer;
        }

        public async Task WaitForPendingTimerAsync(TimeSpan timeout)
        {
            Task waitTask;
            lock (_lock)
            {
                if (_timers.Count > 0)
                {
                    return;
                }

                waitTask = _nextTimer.Task;
            }

            await waitTask.WaitAsync(timeout);
        }

        public void FireAll()
        {
            List<ManualTimer> toFire;
            lock (_lock)
            {
                toFire = [.. _timers];
                _timers.Clear();
                _now = _now.AddSeconds(5);
            }

            foreach (var timer in toFire)
            {
                timer.Invoke();
            }
        }

        private void Remove(ManualTimer timer)
        {
            lock (_lock)
            {
                _timers.Remove(timer);
            }
        }

        private sealed class ManualTimer(TimerCallback callback, object? state, ManualTimeProvider owner) : ITimer
        {
            private int _disposed;

            public void Invoke()
            {
                if (Volatile.Read(ref _disposed) == 0)
                {
                    callback(state);
                }
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                return Volatile.Read(ref _disposed) == 0;
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    owner.Remove(this);
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
