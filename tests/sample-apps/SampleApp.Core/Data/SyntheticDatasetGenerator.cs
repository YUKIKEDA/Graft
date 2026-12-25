using SampleApp.Core.Models;

namespace SampleApp.Core.Data;

public static class SyntheticDatasetGenerator
{
    public static IReadOnlyList<DataPoint> Generate(int count, int seed = 42)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "Count must be non-negative.");
        }

        var rng = new Random(seed);
        var points = new List<DataPoint>(count);

        for (var i = 0; i < count; i++)
        {
            var x1 = Math.Round((rng.NextDouble() * 4.0) - 2.0, 4);
            var x2 = Math.Round((rng.NextDouble() * 4.0) - 2.0, 4);
            var noise = (rng.NextDouble() - 0.5) * 0.1;
            var y = Math.Round(EvaluateTrueSurface(x1, x2) + noise, 4);
            var label = $"Sample-{i + 1:D4}";
            var notes = i % 5 == 0 ? "Baseline checkpoint" : string.Empty;
            points.Add(new DataPoint(i + 1, x1, x2, y, true, label, notes));
        }

        return points;
    }

    public static double EvaluateTrueSurface(double x1, double x2)
    {
        return 2.0 + (1.5 * x1) - (0.8 * x2) + (0.5 * x1 * x1) - (0.3 * x1 * x2) + (0.4 * Math.Sin(x2));
    }
}
