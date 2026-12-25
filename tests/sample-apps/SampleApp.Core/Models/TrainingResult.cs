namespace SampleApp.Core.Models;

public sealed record TrainingResult
{
    public required string RunId { get; init; }

    public required ModelKind ModelKind { get; init; }

    public required SolverBackend Backend { get; init; }

    public required TrainingMetrics Metrics { get; init; }

    public required IReadOnlyList<double> PredictedY { get; init; }

    public required IReadOnlyList<double> LossHistory { get; init; }

    public required SurfaceGrid Surface { get; init; }

    public required DateTimeOffset CompletedAtUtc { get; init; }
}
