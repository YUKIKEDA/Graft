using SampleApp.Core.Models;

namespace SampleApp.Core.Solver;

public interface ISurrogateSolver
{
    Task<TrainingResult> TrainAsync(
        TrainingRequest request,
        SolverBackend backend,
        Action<SolverEvent>? onEvent = null,
        CancellationToken cancellationToken = default
    );
}
