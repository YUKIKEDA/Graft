using SampleApp.Core.Models;

namespace SampleWpfApp.Services;

public interface ISolverRunner
{
    Task<TrainingResult> RunAsync(
        TrainingRequest request,
        SolverBackend backend,
        string? customSolverPath,
        Action<SolverEvent>? onEvent,
        CancellationToken cancellationToken
    );
}
