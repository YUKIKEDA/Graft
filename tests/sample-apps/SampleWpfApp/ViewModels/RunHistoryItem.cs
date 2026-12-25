using SampleApp.Core.Models;

namespace SampleWpfApp.ViewModels;

public sealed class RunHistoryItem
{
    public required string RunId { get; init; }

    public required ModelKind ModelKind { get; init; }

    public required SolverBackend Backend { get; init; }

    public required double R2 { get; init; }

    public required double Rmse { get; init; }

    public required int Epochs { get; init; }

    public required DateTimeOffset CompletedAt { get; init; }

    public required TrainingResult Result { get; init; }

    public string AutomationId => $"RunRow_{RunId}";
}
