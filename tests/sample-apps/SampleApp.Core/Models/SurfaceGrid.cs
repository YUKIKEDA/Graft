namespace SampleApp.Core.Models;

public sealed record SurfaceGrid(IReadOnlyList<double> X1Values, IReadOnlyList<double> X2Values, IReadOnlyList<IReadOnlyList<double>> YGrid);
