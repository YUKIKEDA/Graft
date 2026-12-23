using System.Diagnostics;
using Graft.Protocol;

namespace Graft.Core;

/// <summary>
/// Starts an instrumented app process with Graft environment variables.
/// </summary>
internal static class AppProcessLauncher
{
    /// <summary>
    /// Maximum number of stdout/stderr lines kept for launch diagnostics.
    /// </summary>
    internal const int MaxOutputTailLines = 40;

    public static Process Start(
        string appPath,
        string pipeName,
        string token,
        string configuration,
        IReadOnlyDictionary<string, string>? extraEnvironment = null
    ) => Start(appPath, pipeName, token, configuration, extraEnvironment, out _);

    public static Process Start(
        string appPath,
        string pipeName,
        string token,
        string configuration,
        IReadOnlyDictionary<string, string>? extraEnvironment,
        out OutputTail outputTail,
        string? workingDirectory = null,
        IReadOnlyList<string>? arguments = null,
        bool noBuild = false
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration);

        var fullAppPath = Path.GetFullPath(appPath);
        if (!File.Exists(fullAppPath))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"App path not found: {appPath}");
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory) && !Directory.Exists(workingDirectory))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"Working directory not found: {workingDirectory}");
        }

        var psi = BuildStartInfo(fullAppPath, pipeName, token, configuration, extraEnvironment, workingDirectory, arguments, noBuild);

        var process = Process.Start(psi) ?? throw new GraftException(GraftErrorCodes.ActionFailed, "Failed to start application process.");
        try
        {
            // Kill the app (and anything it spawns) if this controller process dies without disposing the session.
            _ = ChildProcessJob.TryAssign(process);

            // Drain stdout/stderr so the child cannot block on full pipes, keeping the last lines for
            // diagnostics when the app exits before the handshake. Event-based reads never throw into
            // an unobserved task.
            var tail = new OutputTail(MaxOutputTailLines);
            process.OutputDataReceived += (_, e) => tail.Add(e.Data);
            process.ErrorDataReceived += (_, e) => tail.Add(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            outputTail = tail;
            return process;
        }
        catch
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    _ = process.WaitForExit(5000);
                }
            }
            catch
            {
                // Best-effort cleanup on launch setup failure.
            }

            process.Dispose();
            throw;
        }
    }

    internal static ProcessStartInfo BuildStartInfo(
        string appPath,
        string pipeName,
        string token,
        string configuration,
        IReadOnlyDictionary<string, string>? extraEnvironment = null,
        string? workingDirectory = null,
        IReadOnlyList<string>? arguments = null,
        bool noBuild = false
    )
    {
        var psi = new ProcessStartInfo
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = false,
        };

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            psi.WorkingDirectory = Path.GetFullPath(workingDirectory);
        }

        if (extraEnvironment is not null)
        {
            foreach (var (key, value) in extraEnvironment)
            {
                if (string.IsNullOrWhiteSpace(key) || value is null || IsReservedGraftVariable(key))
                {
                    continue;
                }

                psi.Environment[key] = value;
            }
        }

        // Apply reserved Graft variables after caller overrides so callers cannot disable or hijack the agent pipe/token.
        psi.Environment[GraftEnvironmentNames.Enable] = "1";
        psi.Environment[GraftEnvironmentNames.PipeName] = pipeName;
        psi.Environment[GraftEnvironmentNames.ConnectToken] = token;

        // Resolve relative app paths against the controller working directory so WorkingDirectory cannot break lookup.
        var fullAppPath = Path.GetFullPath(appPath);
        var nonNullArgs = FilterNonNullArguments(arguments);

        if (fullAppPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            psi.FileName = "dotnet";
            psi.ArgumentList.Add("run");
            psi.ArgumentList.Add("--project");
            psi.ArgumentList.Add(fullAppPath);
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(configuration);
            if (noBuild)
            {
                psi.ArgumentList.Add("--no-build");
            }

            if (nonNullArgs.Count > 0)
            {
                psi.ArgumentList.Add("--");
                foreach (var arg in nonNullArgs)
                {
                    psi.ArgumentList.Add(arg);
                }
            }
        }
        else
        {
            psi.FileName = fullAppPath;
            foreach (var arg in nonNullArgs)
            {
                psi.ArgumentList.Add(arg);
            }
        }

        return psi;
    }

    private static bool IsReservedGraftVariable(string key) =>
        key.Equals(GraftEnvironmentNames.Enable, StringComparison.OrdinalIgnoreCase)
        || key.Equals(GraftEnvironmentNames.PipeName, StringComparison.OrdinalIgnoreCase)
        || key.Equals(GraftEnvironmentNames.ConnectToken, StringComparison.OrdinalIgnoreCase);

    private static List<string> FilterNonNullArguments(IReadOnlyList<string>? arguments)
    {
        var result = new List<string>();
        if (arguments is null)
        {
            return result;
        }

        foreach (var arg in arguments)
        {
            if (arg is not null)
            {
                result.Add(arg);
            }
        }

        return result;
    }

    /// <summary>
    /// Thread-safe ring buffer of the most recent child-process output lines.
    /// </summary>
    internal sealed class OutputTail
    {
        private readonly Queue<string> _lines = new();
        private readonly int _capacity;

        public OutputTail(int capacity)
        {
            _capacity = capacity;
        }

        public void Add(string? line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            lock (_lines)
            {
                _lines.Enqueue(line);
                while (_lines.Count > _capacity)
                {
                    _ = _lines.Dequeue();
                }
            }
        }

        public string Snapshot()
        {
            lock (_lines)
            {
                return string.Join(Environment.NewLine, _lines);
            }
        }
    }
}
