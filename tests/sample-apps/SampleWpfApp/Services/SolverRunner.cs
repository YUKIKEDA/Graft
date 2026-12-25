using System.Diagnostics;
using System.IO;
using System.Text.Json;
using SampleApp.Core.Models;
using SampleApp.Core.Solver;

namespace SampleWpfApp.Services;

public sealed class SolverRunner : ISolverRunner
{
    private readonly ISurrogateSolver _inProcessSolver;

    public SolverRunner(ISurrogateSolver inProcessSolver)
    {
        _inProcessSolver = inProcessSolver;
    }

    public Task<TrainingResult> RunAsync(
        TrainingRequest request,
        SolverBackend backend,
        string? customSolverPath,
        Action<SolverEvent>? onEvent,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        return backend == SolverBackend.InProcess
            ? _inProcessSolver.TrainAsync(request, SolverBackend.InProcess, onEvent, cancellationToken)
            : RunExternalProcessAsync(request, customSolverPath, onEvent, cancellationToken);
    }

    private static async Task<TrainingResult> RunExternalProcessAsync(
        TrainingRequest request,
        string? customSolverPath,
        Action<SolverEvent>? onEvent,
        CancellationToken cancellationToken
    )
    {
        var startInfo = CreateSolverStartInfo(customSolverPath);
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start external solver process.");

        using var registration = cancellationToken.Register(() => TryKillProcessTree(process));

        try
        {
            var payload = JsonSerializer.Serialize(request, SolverJsonOptions.Default);
            await process.StandardInput.WriteAsync(payload);
            process.StandardInput.Close();

            TrainingResult? completedResult = null;
            string? errorMessage = null;
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

            while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var ev = JsonSerializer.Deserialize<SolverEvent>(line, SolverJsonOptions.Default);
                if (ev is null)
                {
                    continue;
                }

                onEvent?.Invoke(ev);

                if (ev.Kind == SolverEventKind.Completed && ev.Result is not null)
                {
                    completedResult = ev.Result;
                }
                else if (ev.Kind == SolverEventKind.Error)
                {
                    errorMessage = ev.ErrorMessage ?? ev.Message ?? "External solver reported an error.";
                }
            }

            await process.WaitForExitAsync(cancellationToken);
            var stderr = await stderrTask;

            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (errorMessage is not null)
            {
                throw new InvalidOperationException(errorMessage);
            }

            if (process.ExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(stderr) ? string.Empty : $" stderr: {stderr.Trim()}";
                throw new InvalidOperationException($"External solver exited with code {process.ExitCode}.{detail}");
            }

            return completedResult ?? throw new InvalidOperationException("External solver exited without emitting a completed event.");
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process);
            throw;
        }
    }

    private static ProcessStartInfo CreateSolverStartInfo(string? customSolverPath)
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        if (!string.IsNullOrWhiteSpace(customSolverPath) && File.Exists(customSolverPath))
        {
            if (string.Equals(Path.GetExtension(customSolverPath), ".dll", StringComparison.OrdinalIgnoreCase))
            {
                startInfo.FileName = "dotnet";
                startInfo.ArgumentList.Add(customSolverPath);
            }
            else
            {
                startInfo.FileName = customSolverPath;
            }

            return startInfo;
        }

        var solverDir = Path.Combine(AppContext.BaseDirectory, "solver");
        var exePath = Path.Combine(solverDir, "SampleCliApp.exe");
        var dllPath = Path.Combine(solverDir, "SampleCliApp.dll");

        if (File.Exists(exePath))
        {
            startInfo.FileName = exePath;
            return startInfo;
        }

        if (File.Exists(dllPath))
        {
            startInfo.FileName = "dotnet";
            startInfo.ArgumentList.Add(dllPath);
            return startInfo;
        }

        throw new FileNotFoundException($"Could not locate SampleCliApp binary under '{solverDir}'.");
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Process already exited.
        }
    }
}
