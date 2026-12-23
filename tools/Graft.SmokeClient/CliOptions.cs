using System.Globalization;

namespace Graft.SmokeClient;

internal enum SmokeMode
{
    Launch,
    Connect,
}

internal sealed class CliOptions
{
    public required SmokeMode Mode { get; init; }

    public string? AppPath { get; init; }

    public string? PipeName { get; init; }

    public string Token { get; init; } = "graft-smoke-token";

    public int TimeoutSec { get; init; } = 30;

    /// <summary>
    /// Optional path to write the screenshot PNG. When null, a temp file is used.
    /// </summary>
    public string? ScreenshotOut { get; init; }

    public static bool TryParse(string[] args, out CliOptions? options, out string? error)
    {
        options = null;
        error = null;

        if (args.Length == 0)
        {
            error = "Missing mode. Use: launch | connect";
            return false;
        }

        SmokeMode mode;
        if (string.Equals(args[0], "launch", StringComparison.OrdinalIgnoreCase))
        {
            mode = SmokeMode.Launch;
        }
        else if (string.Equals(args[0], "connect", StringComparison.OrdinalIgnoreCase))
        {
            mode = SmokeMode.Connect;
        }
        else
        {
            error = $"Unknown mode '{args[0]}'. Use: launch | connect";
            return false;
        }

        string? app = null;
        string? pipeName = null;
        string? screenshotOut = null;
        var token = "graft-smoke-token";
        var timeoutSec = 30;

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                error = $"Unexpected argument '{arg}'.";
                return false;
            }

            static bool ReadValue(string[] a, ref int index, out string value, out string? readError)
            {
                if (index + 1 >= a.Length)
                {
                    value = string.Empty;
                    readError = $"Missing value for '{a[index]}'.";
                    return false;
                }

                index++;
                value = a[index];
                readError = null;
                return true;
            }

            switch (arg)
            {
                case "--app":
                    if (!ReadValue(args, ref i, out var appValue, out error))
                    {
                        return false;
                    }

                    app = appValue;
                    break;
                case "--pipe-name":
                    if (!ReadValue(args, ref i, out var pipeValue, out error))
                    {
                        return false;
                    }

                    pipeName = pipeValue;
                    break;
                case "--token":
                    if (!ReadValue(args, ref i, out var tokenValue, out error))
                    {
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(tokenValue))
                    {
                        error = "--token must be non-empty.";
                        return false;
                    }

                    token = tokenValue;
                    break;
                case "--timeout-sec":
                    if (!ReadValue(args, ref i, out var timeoutValue, out error))
                    {
                        return false;
                    }

                    if (
                        !int.TryParse(timeoutValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out timeoutSec)
                        || timeoutSec <= 0
                        || (long)timeoutSec * 1000L > uint.MaxValue - 1
                    )
                    {
                        error = "--timeout-sec must be a positive integer between 1 and 4294967.";
                        return false;
                    }

                    break;
                case "--screenshot-out":
                    if (!ReadValue(args, ref i, out var shotValue, out error))
                    {
                        return false;
                    }

                    screenshotOut = shotValue;
                    break;
                default:
                    error = $"Unknown option '{arg}'.";
                    return false;
            }
        }

        if (mode == SmokeMode.Connect && string.IsNullOrWhiteSpace(pipeName))
        {
            error = "connect requires --pipe-name.";
            return false;
        }

        options = new CliOptions
        {
            Mode = mode,
            AppPath = app,
            PipeName = pipeName,
            Token = token,
            TimeoutSec = timeoutSec,
            ScreenshotOut = screenshotOut,
        };
        return true;
    }

    public static string Usage { get; } =
        """
            Graft.SmokeClient — M1 Handshake + Screenshot + invoke smoke tool

            Usage:
              Graft.SmokeClient launch [--app <csproj|exe>] [--pipe-name <name>] [--token <secret>] [--timeout-sec <n>] [--screenshot-out <path>]
              Graft.SmokeClient connect --pipe-name <name> [--token <secret>] [--timeout-sec <n>] [--screenshot-out <path>]

            Launch starts SampleWpfApp (GraftTest) through Graft.Core.
            Connect attaches to a running agent (Graft.Core Connect + Handshake).
            Both modes run: wait/expect SampleButton -> screenshot (PNG) -> invoke(SampleButton) -> StatusText name == "Clicked 1".
            """;
}
