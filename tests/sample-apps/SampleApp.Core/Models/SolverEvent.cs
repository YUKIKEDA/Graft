namespace SampleApp.Core.Models;

public sealed record SolverEvent
{
    public required SolverEventKind Kind { get; init; }

    public int? Epoch { get; init; }

    public int? TotalEpochs { get; init; }

    public double? Loss { get; init; }

    public string? Message { get; init; }

    public TrainingResult? Result { get; init; }

    public string? ErrorMessage { get; init; }
}
