using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using SampleApp.Core.Models;
using SampleApp.Core.Solver;

if (args.Length > 0 && string.Equals(args[0], "--worker-hold", StringComparison.Ordinal))
{
    return await RunWorkerHoldAsync();
}

return await RunSolverAsync();

static async Task<int> RunWorkerHoldAsync()
{
    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cts.Cancel();
    };

    try
    {
        // Wait until cancelled or terminated by parent process / job object.
        await Task.Delay(Timeout.Infinite, cts.Token);
        return 0;
    }
    catch (OperationCanceledException)
    {
        return 0;
    }
}

static async Task<int> RunSolverAsync()
{
    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cts.Cancel();
    };

    var outputLock = new object();
    void Emit(SolverEvent ev)
    {
        var json = JsonSerializer.Serialize(ev, SolverJsonOptions.Default);
        lock (outputLock)
        {
            Console.Out.WriteLine(json);
            Console.Out.Flush();
        }
    }

    Process? grandchild = null;

    try
    {
        var input = await Console.In.ReadToEndAsync(cts.Token);
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new InvalidOperationException("No training request JSON was received on standard input.");
        }

        var request =
            JsonSerializer.Deserialize<TrainingRequest>(input, SolverJsonOptions.Default)
            ?? throw new InvalidOperationException("Training request JSON deserialized to null.");

        if (request.SpawnGrandchildProcess)
        {
            grandchild = StartGrandchildProcess();
            Emit(new SolverEvent { Kind = SolverEventKind.Log, Message = $"GrandchildPid={grandchild.Id}" });
        }

        var solver = new DeterministicSurrogateSolver();
        await solver.TrainAsync(request, SolverBackend.ExternalProcess, Emit, cts.Token);
        return 0;
    }
    catch (OperationCanceledException)
    {
        return 130;
    }
    catch (Exception ex)
    {
        Emit(
            new SolverEvent
            {
                Kind = SolverEventKind.Error,
                ErrorMessage = ex.Message,
                Message = ex.Message,
            }
        );
        return 2;
    }
    finally
    {
        CleanupGrandchild(grandchild);
    }
}

static Process StartGrandchildProcess()
{
    var processPath = Environment.ProcessPath;
    var entryAssembly = Assembly.GetEntryAssembly()?.Location;

    var startInfo = new ProcessStartInfo
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };

    if (
        !string.IsNullOrWhiteSpace(processPath)
        && !string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase)
    )
    {
        startInfo.FileName = processPath;
        startInfo.ArgumentList.Add("--worker-hold");
    }
    else if (!string.IsNullOrWhiteSpace(entryAssembly))
    {
        startInfo.FileName = "dotnet";
        startInfo.ArgumentList.Add(entryAssembly);
        startInfo.ArgumentList.Add("--worker-hold");
    }
    else
    {
        throw new InvalidOperationException("Unable to determine executable path for grandchild process.");
    }

    return Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start grandchild process.");
}

static void CleanupGrandchild(Process? grandchild)
{
    if (grandchild is null)
    {
        return;
    }

    try
    {
        if (!grandchild.HasExited)
        {
            grandchild.Kill(entireProcessTree: true);
            grandchild.WaitForExit(3000);
        }
    }
    catch (InvalidOperationException)
    {
        // Process already exited.
    }
    finally
    {
        grandchild.Dispose();
    }
}
