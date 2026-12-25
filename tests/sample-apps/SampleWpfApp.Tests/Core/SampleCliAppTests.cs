using System.Diagnostics;
using System.Text.Json;
using SampleApp.Core.Data;
using SampleApp.Core.Models;

namespace SampleWpfApp.Tests.Core;

public sealed class SampleCliAppTests
{
    /// <summary>
    /// SampleCliApp streams log, progress, and completed JSONL events and exits with code 0.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Built SampleCliApp binary alongside the sample-apps folder
    ///
    /// Steps:
    /// - Launch SampleCliApp with redirected stdin/stdout
    /// - Send a valid Polynomial TrainingRequest JSON and close stdin
    /// - Parse each stdout line as SolverEvent
    ///
    /// Expected:
    /// - Process exits with code 0
    /// - Emits log, progress for each epoch, and a single completed event with metrics
    /// </remarks>
    [Fact]
    public async Task SampleCliApp_ValidRequest_StreamsJsonlAndExitsZero()
    {
        var request = new TrainingRequest
        {
            ModelKind = ModelKind.Polynomial,
            Epochs = 5,
            Points = SyntheticDatasetGenerator.Generate(32, seed: 42),
            SurfaceGridSize = 10,
        };

        var (exitCode, events, stderr) = await RunCliAsync(request);

        Assert.True(exitCode == 0, $"Expected exit code 0, got {exitCode}. stderr: {stderr}");
        Assert.Contains(events, e => e.Kind == SolverEventKind.Log);
        Assert.Equal(5, events.Count(e => e.Kind == SolverEventKind.Progress));
        var completed = Assert.Single(events, e => e.Kind == SolverEventKind.Completed);
        Assert.NotNull(completed.Result);
        Assert.Equal(SolverBackend.ExternalProcess, completed.Result!.Backend);
        Assert.True(completed.Result.Metrics.R2 > 0.9);
    }

    /// <summary>
    /// SampleCliApp emits an error JSONL event and exits non-zero when FailAtEpoch triggers.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Built SampleCliApp binary
    ///
    /// Steps:
    /// - Send a TrainingRequest with Epochs = 6 and FailAtEpoch = 2
    ///
    /// Expected:
    /// - Process exits with code 2
    /// - Emits an error SolverEvent mentioning epoch 2
    /// </remarks>
    [Fact]
    public async Task SampleCliApp_FailAtEpoch_EmitsErrorEventAndExitsNonZero()
    {
        var request = new TrainingRequest
        {
            ModelKind = ModelKind.Linear,
            Epochs = 6,
            FailAtEpoch = 2,
            Points = SyntheticDatasetGenerator.Generate(24, seed: 42),
        };

        var (exitCode, events, _) = await RunCliAsync(request);

        Assert.Equal(2, exitCode);
        var error = Assert.Single(events, e => e.Kind == SolverEventKind.Error);
        Assert.Contains("epoch 2", error.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// SampleCliApp spawns a grandchild worker process when requested and cleans it up on exit.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Built SampleCliApp binary
    ///
    /// Steps:
    /// - Send a TrainingRequest with SpawnGrandchildProcess = true
    /// - Parse GrandchildPid from emitted log event
    /// - Check whether the grandchild process is still alive after CLI exits
    ///
    /// Expected:
    /// - Exit code is 0
    /// - A valid GrandchildPid log entry is emitted
    /// - Grandchild process has exited after SampleCliApp finishes
    /// </remarks>
    [Fact]
    public async Task SampleCliApp_SpawnGrandchildProcess_LogsPidAndCleansUp()
    {
        var request = new TrainingRequest
        {
            ModelKind = ModelKind.Linear,
            Epochs = 3,
            SpawnGrandchildProcess = true,
            Points = SyntheticDatasetGenerator.Generate(24, seed: 42),
        };

        var (exitCode, events, stderr) = await RunCliAsync(request);

        Assert.True(exitCode == 0, $"Expected exit code 0, got {exitCode}. stderr: {stderr}");
        var pidLog = Assert.Single(
            events,
            e => e.Kind == SolverEventKind.Log && e.Message is not null && e.Message.StartsWith("GrandchildPid=", StringComparison.Ordinal)
        );
        var pid = int.Parse(pidLog.Message!["GrandchildPid=".Length..]);
        Assert.True(pid > 0);
        Assert.True(IsProcessExited(pid), $"Expected grandchild process {pid} to have exited.");
    }

    /// <summary>
    /// Terminating a running SampleCliApp process stops it cleanly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Built SampleCliApp binary
    ///
    /// Steps:
    /// - Launch SampleCliApp with a long StepDelayMs (5000 ms) and 20 epochs
    /// - Wait for the first log event to confirm execution started
    /// - Terminate the process tree and wait for exit
    ///
    /// Expected:
    /// - Process exits promptly after cancellation/kill
    /// </remarks>
    [Fact]
    public async Task SampleCliApp_CancelMidRun_TerminatesProcess()
    {
        var request = new TrainingRequest
        {
            ModelKind = ModelKind.Linear,
            Epochs = 20,
            StepDelayMs = 5000,
            Points = SyntheticDatasetGenerator.Generate(24, seed: 42),
        };

        using var process = StartCliProcess();
        var json = JsonSerializer.Serialize(request, SolverJsonOptions.Default);
        await process.StandardInput.WriteAsync(json);
        process.StandardInput.Close();

        var firstLine = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(firstLine);

        process.Kill(entireProcessTree: true);
        using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await process.WaitForExitAsync(waitCts.Token);

        Assert.True(process.HasExited);
    }

    private static async Task<(int ExitCode, List<SolverEvent> Events, string Stderr)> RunCliAsync(TrainingRequest request)
    {
        using var process = StartCliProcess();
        var json = JsonSerializer.Serialize(request, SolverJsonOptions.Default);
        await process.StandardInput.WriteAsync(json);
        process.StandardInput.Close();

        var events = new List<SolverEvent>();
        var stderrTask = process.StandardError.ReadToEndAsync();

        while (await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15)) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var ev = JsonSerializer.Deserialize<SolverEvent>(line, SolverJsonOptions.Default);
            if (ev is not null)
            {
                events.Add(ev);
            }
        }

        using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await process.WaitForExitAsync(waitCts.Token);
        var stderr = await stderrTask;
        return (process.ExitCode, events, stderr);
    }

    private static Process StartCliProcess()
    {
        var baseDir = new DirectoryInfo(AppContext.BaseDirectory);
        var config = baseDir.Parent?.Name ?? "Debug";
        var sampleAppsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var cliDir = Path.Combine(sampleAppsDir, "SampleCliApp", "bin", config, "net8.0");
        var exePath = Path.Combine(cliDir, "SampleCliApp.exe");
        var dllPath = Path.Combine(cliDir, "SampleCliApp.dll");

        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        if (File.Exists(exePath))
        {
            startInfo.FileName = exePath;
        }
        else if (File.Exists(dllPath))
        {
            startInfo.FileName = "dotnet";
            startInfo.ArgumentList.Add(dllPath);
        }
        else
        {
            throw new FileNotFoundException($"Could not locate SampleCliApp binary under '{cliDir}'.");
        }

        return Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start SampleCliApp process.");
    }

    private static bool IsProcessExited(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.WaitForExit(3000);
        }
        catch (ArgumentException)
        {
            return true;
        }
    }
}
