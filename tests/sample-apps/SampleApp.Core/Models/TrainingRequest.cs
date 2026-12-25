namespace SampleApp.Core.Models;

public sealed record TrainingRequest
{
    public required ModelKind ModelKind { get; init; }

    public double Regularization { get; init; } = 0.01;

    public int Epochs { get; init; } = 20;

    public bool StandardizeInputs { get; init; } = true;

    public IReadOnlyList<string> SelectedFeatures { get; init; } = ["X1", "X2"];

    public required IReadOnlyList<DataPoint> Points { get; init; }

    public int StepDelayMs { get; init; }

    public bool SpawnGrandchildProcess { get; init; }

    public int? FailAtEpoch { get; init; }

    public int SurfaceGridSize { get; init; } = 15;
}
