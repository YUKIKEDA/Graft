using System.Diagnostics;
using SampleApp.Core.Models;

namespace SampleApp.Core.Solver;

public sealed class DeterministicSurrogateSolver : ISurrogateSolver
{
    private const int MaxRbfCenters = 25;
    private const double DefaultRbfLengthScale = 1.25;
    private readonly TimeProvider _timeProvider;

    public DeterministicSurrogateSolver(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<TrainingResult> TrainAsync(
        TrainingRequest request,
        SolverBackend backend,
        Action<SolverEvent>? onEvent = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var stopwatch = Stopwatch.StartNew();
        var activePoints = request.Points.Where(p => p.IsActive).ToList();
        if (activePoints.Count < 3)
        {
            throw new InvalidOperationException($"At least 3 active data points are required for training, but found {activePoints.Count}.");
        }

        if (request.Epochs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Epochs, "Epochs must be positive.");
        }

        if (request.SurfaceGridSize < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.SurfaceGridSize, "SurfaceGridSize must be at least 2.");
        }

        var useX1 = request.SelectedFeatures.Count == 0 || request.SelectedFeatures.Contains("X1", StringComparer.OrdinalIgnoreCase);
        var useX2 = request.SelectedFeatures.Count == 0 || request.SelectedFeatures.Contains("X2", StringComparer.OrdinalIgnoreCase);
        if (!useX1 && !useX2)
        {
            throw new InvalidOperationException("At least one feature (X1 or X2) must be selected.");
        }

        onEvent?.Invoke(
            new SolverEvent
            {
                Kind = SolverEventKind.Log,
                Message =
                    $"Starting {request.ModelKind} training ({backend}) on {activePoints.Count} active points, epochs={request.Epochs}, reg={request.Regularization:G4}.",
            }
        );

        var (mean1, std1, mean2, std2) = request.StandardizeInputs ? ComputeStandardization(activePoints) : (0.0, 1.0, 0.0, 1.0);

        var scaledInputs = activePoints.Select(p => (X1: useX1 ? (p.X1 - mean1) / std1 : 0.0, X2: useX2 ? (p.X2 - mean2) / std2 : 0.0)).ToArray();
        var targets = activePoints.Select(p => p.Y).ToArray();

        var centers = request.ModelKind == ModelKind.Rbf ? SelectRbfCenters(scaledInputs, MaxRbfCenters) : [];
        var basisBuilder = CreateBasisBuilder(request.ModelKind, useX1, useX2, centers);
        var regularization = Math.Max(request.Regularization, 1e-8);

        var weights = FitRidgeRegression(scaledInputs, targets, basisBuilder, regularization);
        var finalPredictions = PredictAll(scaledInputs, basisBuilder, weights);
        var (r2, rmse) = ComputeMetrics(targets, finalPredictions);
        var finalLoss = rmse * rmse;
        var initialLoss = Math.Max(ComputeVariance(targets), finalLoss * 4.0);
        if (initialLoss <= 0.0)
        {
            initialLoss = 1.0;
        }

        var lossHistory = new List<double>(request.Epochs);
        for (var epoch = 1; epoch <= request.Epochs; epoch++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (request.StepDelayMs > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(request.StepDelayMs), _timeProvider, cancellationToken);
            }

            if (request.FailAtEpoch.HasValue && epoch == request.FailAtEpoch.Value)
            {
                throw new InvalidOperationException($"Simulated solver failure at epoch {epoch}.");
            }

            var progress = (double)epoch / request.Epochs;
            var decay = Math.Exp(-4.5 * progress);
            var simulatedLoss = finalLoss + ((initialLoss - finalLoss) * decay);
            if (epoch == request.Epochs)
            {
                simulatedLoss = finalLoss;
            }

            lossHistory.Add(simulatedLoss);
            onEvent?.Invoke(
                new SolverEvent
                {
                    Kind = SolverEventKind.Progress,
                    Epoch = epoch,
                    TotalEpochs = request.Epochs,
                    Loss = simulatedLoss,
                    Message = $"Epoch {epoch}/{request.Epochs} - loss={simulatedLoss:F5}",
                }
            );
        }

        var surface = BuildSurfaceGrid(activePoints, request.SurfaceGridSize, useX1, useX2, mean1, std1, mean2, std2, basisBuilder, weights);

        var allScaled = request.Points.Select(p => (X1: useX1 ? (p.X1 - mean1) / std1 : 0.0, X2: useX2 ? (p.X2 - mean2) / std2 : 0.0)).ToArray();
        var allPredicted = PredictAll(allScaled, basisBuilder, weights);

        stopwatch.Stop();

        var runId = $"run-{_timeProvider.GetUtcNow():yyyyMMddHHmmssfff}-{request.ModelKind}";
        var result = new TrainingResult
        {
            RunId = runId,
            ModelKind = request.ModelKind,
            Backend = backend,
            Metrics = new TrainingMetrics(r2, rmse, finalLoss, stopwatch.ElapsedMilliseconds),
            PredictedY = allPredicted,
            LossHistory = lossHistory,
            Surface = surface,
            CompletedAtUtc = _timeProvider.GetUtcNow(),
        };

        onEvent?.Invoke(
            new SolverEvent
            {
                Kind = SolverEventKind.Completed,
                Epoch = request.Epochs,
                TotalEpochs = request.Epochs,
                Loss = finalLoss,
                Message = $"Training completed: R2={r2:F4}, RMSE={rmse:F4}",
                Result = result,
            }
        );

        return result;
    }

    private static (double Mean1, double Std1, double Mean2, double Std2) ComputeStandardization(IReadOnlyList<DataPoint> points)
    {
        var mean1 = points.Average(p => p.X1);
        var mean2 = points.Average(p => p.X2);
        var var1 = points.Average(p => Math.Pow(p.X1 - mean1, 2));
        var var2 = points.Average(p => Math.Pow(p.X2 - mean2, 2));
        var std1 = Math.Sqrt(var1);
        var std2 = Math.Sqrt(var2);

        return (mean1, std1 > 1e-12 ? std1 : 1.0, mean2, std2 > 1e-12 ? std2 : 1.0);
    }

    private static (double X1, double X2)[] SelectRbfCenters((double X1, double X2)[] inputs, int maxCenters)
    {
        if (inputs.Length <= maxCenters)
        {
            return inputs;
        }

        var centers = new (double X1, double X2)[maxCenters];
        for (var i = 0; i < maxCenters; i++)
        {
            var index = (int)Math.Round((double)i * (inputs.Length - 1) / (maxCenters - 1));
            centers[i] = inputs[index];
        }

        return centers;
    }

    private static Func<double, double, double[]> CreateBasisBuilder(ModelKind modelKind, bool useX1, bool useX2, (double X1, double X2)[] centers)
    {
        return modelKind switch
        {
            ModelKind.Linear => (x1, x2) =>
            {
                var features = new List<double>(3) { 1.0 };
                if (useX1)
                {
                    features.Add(x1);
                }

                if (useX2)
                {
                    features.Add(x2);
                }

                return [.. features];
            },
            ModelKind.Polynomial => (x1, x2) =>
            {
                var features = new List<double>(6) { 1.0 };
                if (useX1)
                {
                    features.Add(x1);
                    features.Add(x1 * x1);
                }

                if (useX2)
                {
                    features.Add(x2);
                    features.Add(x2 * x2);
                }

                if (useX1 && useX2)
                {
                    features.Add(x1 * x2);
                }

                return [.. features];
            },
            ModelKind.Rbf => (x1, x2) =>
            {
                var invTwoSigmaSq = 1.0 / (2.0 * DefaultRbfLengthScale * DefaultRbfLengthScale);
                var features = new double[centers.Length + 1];
                features[0] = 1.0;

                for (var i = 0; i < centers.Length; i++)
                {
                    var d1 = useX1 ? x1 - centers[i].X1 : 0.0;
                    var d2 = useX2 ? x2 - centers[i].X2 : 0.0;
                    features[i + 1] = Math.Exp(-((d1 * d1) + (d2 * d2)) * invTwoSigmaSq);
                }

                return features;
            },
            _ => throw new ArgumentOutOfRangeException(nameof(modelKind), modelKind, "Unsupported model kind."),
        };
    }

    private static double[] FitRidgeRegression(
        (double X1, double X2)[] inputs,
        double[] targets,
        Func<double, double, double[]> basisBuilder,
        double regularization
    )
    {
        var sampleBasis = basisBuilder(inputs[0].X1, inputs[0].X2);
        var dim = sampleBasis.Length;
        var a = new double[dim, dim];
        var b = new double[dim];

        for (var n = 0; n < inputs.Length; n++)
        {
            var phi = basisBuilder(inputs[n].X1, inputs[n].X2);
            var y = targets[n];

            for (var i = 0; i < dim; i++)
            {
                b[i] += phi[i] * y;
                for (var j = 0; j < dim; j++)
                {
                    a[i, j] += phi[i] * phi[j];
                }
            }
        }

        // Do not penalize the intercept term (index 0).
        for (var i = 1; i < dim; i++)
        {
            a[i, i] += regularization;
        }

        return SolveLinearSystem(a, b, dim);
    }

    private static double[] SolveLinearSystem(double[,] matrix, double[] rhs, int n)
    {
        var aug = new double[n, n + 1];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                aug[i, j] = matrix[i, j];
            }

            aug[i, n] = rhs[i];
        }

        for (var col = 0; col < n; col++)
        {
            var pivotRow = col;
            var maxAbs = Math.Abs(aug[col, col]);
            for (var row = col + 1; row < n; row++)
            {
                var candidate = Math.Abs(aug[row, col]);
                if (candidate > maxAbs)
                {
                    maxAbs = candidate;
                    pivotRow = row;
                }
            }

            if (pivotRow != col)
            {
                for (var k = col; k <= n; k++)
                {
                    (aug[col, k], aug[pivotRow, k]) = (aug[pivotRow, k], aug[col, k]);
                }
            }

            var pivot = aug[col, col];
            if (Math.Abs(pivot) < 1e-12)
            {
                aug[col, col] = 1e-12;
                pivot = 1e-12;
            }

            for (var row = col + 1; row < n; row++)
            {
                var factor = aug[row, col] / pivot;
                for (var k = col; k <= n; k++)
                {
                    aug[row, k] -= factor * aug[col, k];
                }
            }
        }

        var solution = new double[n];
        for (var i = n - 1; i >= 0; i--)
        {
            var sum = aug[i, n];
            for (var j = i + 1; j < n; j++)
            {
                sum -= aug[i, j] * solution[j];
            }

            solution[i] = sum / aug[i, i];
        }

        return solution;
    }

    private static double[] PredictAll((double X1, double X2)[] inputs, Func<double, double, double[]> basisBuilder, double[] weights)
    {
        var predictions = new double[inputs.Length];
        for (var i = 0; i < inputs.Length; i++)
        {
            var phi = basisBuilder(inputs[i].X1, inputs[i].X2);
            double sum = 0.0;
            for (var j = 0; j < weights.Length; j++)
            {
                sum += phi[j] * weights[j];
            }

            predictions[i] = sum;
        }

        return predictions;
    }

    private static (double R2, double Rmse) ComputeMetrics(double[] actual, double[] predicted)
    {
        var mean = actual.Average();
        double ssRes = 0.0;
        double ssTot = 0.0;

        for (var i = 0; i < actual.Length; i++)
        {
            var err = actual[i] - predicted[i];
            ssRes += err * err;
            var diff = actual[i] - mean;
            ssTot += diff * diff;
        }

        var rmse = Math.Sqrt(ssRes / actual.Length);
        var r2 = ssTot > 1e-12 ? 1.0 - (ssRes / ssTot) : 1.0;
        return (r2, rmse);
    }

    private static double ComputeVariance(double[] values)
    {
        var mean = values.Average();
        return values.Average(v => Math.Pow(v - mean, 2));
    }

    private static SurfaceGrid BuildSurfaceGrid(
        IReadOnlyList<DataPoint> points,
        int gridSize,
        bool useX1,
        bool useX2,
        double mean1,
        double std1,
        double mean2,
        double std2,
        Func<double, double, double[]> basisBuilder,
        double[] weights
    )
    {
        var min1 = points.Min(p => p.X1);
        var max1 = points.Max(p => p.X1);
        var min2 = points.Min(p => p.X2);
        var max2 = points.Max(p => p.X2);

        if (Math.Abs(max1 - min1) < 1e-6)
        {
            min1 -= 1.0;
            max1 += 1.0;
        }

        if (Math.Abs(max2 - min2) < 1e-6)
        {
            min2 -= 1.0;
            max2 += 1.0;
        }

        var x1Values = LinSpace(min1, max1, gridSize);
        var x2Values = LinSpace(min2, max2, gridSize);
        var yGrid = new List<IReadOnlyList<double>>(gridSize);

        for (var i = 0; i < gridSize; i++)
        {
            var row = new double[gridSize];
            var sx2 = useX2 ? (x2Values[i] - mean2) / std2 : 0.0;
            for (var j = 0; j < gridSize; j++)
            {
                var sx1 = useX1 ? (x1Values[j] - mean1) / std1 : 0.0;
                var phi = basisBuilder(sx1, sx2);
                double sum = 0.0;
                for (var k = 0; k < weights.Length; k++)
                {
                    sum += phi[k] * weights[k];
                }

                row[j] = sum;
            }

            yGrid.Add(row);
        }

        return new SurfaceGrid(x1Values, x2Values, yGrid);
    }

    private static double[] LinSpace(double start, double end, int count)
    {
        var result = new double[count];
        var step = (end - start) / (count - 1);
        for (var i = 0; i < count; i++)
        {
            result[i] = start + (step * i);
        }

        return result;
    }
}
