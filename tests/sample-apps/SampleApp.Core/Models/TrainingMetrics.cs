namespace SampleApp.Core.Models;

public sealed record TrainingMetrics(double R2, double Rmse, double FinalLoss, long DurationMs);
