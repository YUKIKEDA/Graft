using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Docs;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.Protocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Session-scoped atomic MCP tools wrapping Fluent Core APIs.
/// </summary>
[McpServerToolType]
public sealed partial class GraftAtomicTools
{
    internal const int MaxGetTreeDepth = AgentConnection.DefaultTreeDepth;

    internal const int MaxGetTreeMaxNodes = AgentConnection.DefaultTreeMaxNodes;

    internal static readonly TimeSpan MaxLaunchTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private readonly GraftSessionHub _hub;
    private readonly IAnnotationRenderer? _annotationRenderer;
    private readonly DocsScenarioAnnotationWriter _annotationWriter;

    /// <summary>
    /// Initializes a new instance of the <see cref="GraftAtomicTools"/> class.
    /// </summary>
    /// <param name="hub">Process-wide session hub.</param>
    /// <param name="annotationRenderer">Optional baked PNG annotation renderer (for example <c>Graft.Docs.Skia.SkiaAnnotationRenderer</c>).</param>
    public GraftAtomicTools(GraftSessionHub hub, IAnnotationRenderer? annotationRenderer = null)
    {
        ArgumentNullException.ThrowIfNull(hub);
        _hub = hub;
        _annotationRenderer = annotationRenderer;
        _annotationWriter = new DocsScenarioAnnotationWriter(annotationRenderer);
    }

    /// <summary>
    /// Launches an instrumented app and opens the MCP session.
    /// </summary>
    /// <param name="appPath">Absolute path to exe or csproj.</param>
    /// <param name="configuration">MSBuild configuration when <paramref name="appPath"/> is a csproj.</param>
    /// <param name="timeoutSeconds">Launch + handshake budget in seconds.</param>
    /// <param name="workingDirectory">Optional working directory under the allowed roots.</param>
    /// <param name="arguments">Optional command-line arguments passed via ArgumentList.</param>
    /// <param name="noBuild">When true and launching a csproj, passes --no-build.</param>
    /// <param name="initialWindowWidth">Optional initial window width in device-independent pixels (DIP). Must be specified together with <paramref name="initialWindowHeight"/>.</param>
    /// <param name="initialWindowHeight">Optional initial window height in device-independent pixels (DIP). Must be specified together with <paramref name="initialWindowWidth"/>.</param>
    /// <param name="initialWindowX">Optional initial window X coordinate in device-independent pixels (DIP). Must be specified together with <paramref name="initialWindowY"/>.</param>
    /// <param name="initialWindowY">Optional initial window Y coordinate in device-independent pixels (DIP). Must be specified together with <paramref name="initialWindowX"/>.</param>
    /// <param name="environment">Optional extra environment variables passed to the launched process. Values are never emitted in logs, failure reports, or tool output.</param>
    /// <param name="gracefulShutdown">When <see langword="true"/> (default), requests graceful application shutdown on dispose before falling back to process termination.</param>
    /// <param name="shutdownTimeoutSeconds">Optional graceful shutdown timeout in seconds before killing the process (default 5; 0 kills immediately).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_launch")]
    [Description(
        "Launch an instrumented app and open a Graft session. Fails if a session is already open. "
            + "appPath and workingDirectory must be under the server's allowed roots (default: its working directory; see GRAFT_MCP_ALLOWED_ROOTS)."
    )]
    public partial Task<CallToolResult> Launch(
        [Description("Absolute path to the app exe or csproj, inside the allowed roots.")] string appPath,
        [Description("MSBuild configuration (default GraftTest).")] string? configuration = null,
        [Description("Launch timeout in seconds (default 30).")] double? timeoutSeconds = null,
        [Description("Optional working directory inside the allowed roots.")] string? workingDirectory = null,
        [Description("Optional command-line arguments.")] string[]? arguments = null,
        [Description("Pass --no-build when launching a csproj.")] bool noBuild = false,
        [Description("Initial window width in device-independent pixels (DIP). Requires initialWindowHeight.")] int? initialWindowWidth = null,
        [Description("Initial window height in device-independent pixels (DIP). Requires initialWindowWidth.")] int? initialWindowHeight = null,
        [Description("Initial window X coordinate in device-independent pixels (DIP). Requires initialWindowY.")] int? initialWindowX = null,
        [Description("Initial window Y coordinate in device-independent pixels (DIP). Requires initialWindowX.")] int? initialWindowY = null,
        [Description("Optional env vars (no GRAFT_*, blank, or duplicate keys).")] Dictionary<string, string>? environment = null,
        [Description("Request graceful shutdown on dispose before killing (default true).")] bool gracefulShutdown = true,
        [Description("Graceful shutdown timeout in seconds (default 5; 0 kills immediately).")] double? shutdownTimeoutSeconds = null,
        CancellationToken cancellationToken = default
    ) =>
        _hub.RunAsync(
            async session =>
            {
                if (session is not null)
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "A session is already open. Call graft_dispose first.");
                }

                if (string.IsNullOrWhiteSpace(appPath))
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "appPath must be non-empty.");
                }

                return await InvokeGuardedAsync(
                        async () =>
                        {
                            var fullAppPath = McpPathPolicy.EnsureAllowed(appPath, "appPath");
                            var fullWorkingDir = string.IsNullOrWhiteSpace(workingDirectory)
                                ? null
                                : McpPathPolicy.EnsureAllowed(workingDirectory, "workingDirectory");
                            var validatedEnvironment = LaunchEnvironment.ValidateAndCopy(environment, "environment");
                            var options = new LaunchOptions
                            {
                                AppPath = fullAppPath,
                                Configuration = LaunchOptions.NormalizeConfiguration(configuration),
                                Timeout = ResolveLaunchTimeout(timeoutSeconds),
                                GracefulShutdown = gracefulShutdown,
                                ShutdownTimeout = ResolveShutdownTimeout(shutdownTimeoutSeconds),
                                WorkingDirectory = fullWorkingDir,
                                Arguments = arguments,
                                NoBuild = noBuild,
                                InitialWindowWidth = initialWindowWidth,
                                InitialWindowHeight = initialWindowHeight,
                                InitialWindowX = initialWindowX,
                                InitialWindowY = initialWindowY,
                                Environment = validatedEnvironment,
                            };

                            var launched = await Application.LaunchAsync(options, cancellationToken).ConfigureAwait(false);
                            try
                            {
                                _hub.SetSession(launched);
                            }
                            catch
                            {
                                await launched.DisposeAsync().ConfigureAwait(false);
                                throw;
                            }

                            return ToolResults.Ok(new JsonObject { ["processId"] = launched.ProcessId, ["appPath"] = fullAppPath });
                        },
                        _hub
                    )
                    .ConfigureAwait(false);
            },
            cancellationToken
        );

    /// <summary>
    /// Returns buffered application-side runtime diagnostics (binding errors and unhandled exceptions).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_get_diagnostics")]
    [Description("Return buffered WPF data-binding errors and unhandled exceptions captured by the in-process agent.")]
    public partial Task<CallToolResult> GetDiagnostics(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                var result = await session.GetDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
                var entries = new JsonArray();
                foreach (var entry in result.Entries)
                {
                    var obj = new JsonObject
                    {
                        ["timestamp"] = entry.Timestamp,
                        ["category"] = entry.Category,
                        ["message"] = entry.Message,
                    };
                    if (entry.Source is not null)
                    {
                        obj["source"] = entry.Source;
                    }

                    entries.Add(obj);
                }

                return ToolResults.Ok(new JsonObject { ["entries"] = entries });
            },
            cancellationToken
        );

    /// <summary>
    /// Disposes the open Graft session (pipe + child process).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_dispose")]
    [Description("Dispose the open Graft session (requests graceful shutdown when enabled, closes pipe, and kills the app process on timeout).")]
    public partial Task<CallToolResult> DisposeSession(CancellationToken cancellationToken = default) =>
        _hub.RunAsync(
            async session =>
            {
                if (session is null)
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "No open session to dispose.");
                }

                return await InvokeGuardedAsync(
                        async () =>
                        {
                            try
                            {
                                await session.DisposeAsync().ConfigureAwait(false);
                                return ToolResults.Ok(new JsonObject { ["disposed"] = true });
                            }
                            finally
                            {
                                _hub.ClearSession();
                            }
                        },
                        _hub
                    )
                    .ConfigureAwait(false);
            },
            cancellationToken
        );

    internal static TimeSpan ResolveLaunchTimeout(double? timeoutSeconds)
    {
        if (timeoutSeconds is not { } seconds)
        {
            return LaunchOptions.DefaultTimeout;
        }

        if (!double.IsFinite(seconds) || seconds <= 0 || seconds > MaxLaunchTimeout.TotalSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeoutSeconds),
                timeoutSeconds,
                "timeoutSeconds must be a finite positive number at most 4294967.294 seconds (uint.MaxValue - 1 ms)."
            );
        }

        var timeout = TimeSpan.FromSeconds(seconds);
        if (timeout <= TimeSpan.Zero || timeout > MaxLaunchTimeout)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutSeconds), timeoutSeconds, "timeoutSeconds is out of range.");
        }

        return timeout;
    }

    internal static TimeSpan ResolveShutdownTimeout(double? shutdownTimeoutSeconds)
    {
        if (shutdownTimeoutSeconds is not { } seconds)
        {
            return LaunchOptions.DefaultShutdownTimeout;
        }

        if (!double.IsFinite(seconds) || seconds < 0 || seconds > MaxLaunchTimeout.TotalSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(shutdownTimeoutSeconds),
                shutdownTimeoutSeconds,
                "shutdownTimeoutSeconds must be a finite non-negative number at most 4294967.294 seconds (uint.MaxValue - 1 ms)."
            );
        }

        var timeout = TimeSpan.FromSeconds(seconds);
        if (timeout < TimeSpan.Zero || timeout > MaxLaunchTimeout)
        {
            throw new ArgumentOutOfRangeException(nameof(shutdownTimeoutSeconds), shutdownTimeoutSeconds, "shutdownTimeoutSeconds is out of range.");
        }

        return timeout;
    }

    internal static (int Depth, int MaxNodes) ResolveGetTreeLimits(int? depth, int? maxNodes)
    {
        var resolvedDepth = depth ?? MaxGetTreeDepth;
        if (resolvedDepth < 0 || resolvedDepth > MaxGetTreeDepth)
        {
            throw new ArgumentOutOfRangeException(nameof(depth), depth, $"depth must be between 0 and {MaxGetTreeDepth}.");
        }

        var resolvedMaxNodes = maxNodes ?? MaxGetTreeMaxNodes;
        if (resolvedMaxNodes <= 0 || resolvedMaxNodes > MaxGetTreeMaxNodes)
        {
            throw new ArgumentOutOfRangeException(nameof(maxNodes), maxNodes, $"maxNodes must be between 1 and {MaxGetTreeMaxNodes}.");
        }

        return (resolvedDepth, resolvedMaxNodes);
    }

    internal static async Task<CallToolResult> InvokeGuardedAsync(
        Func<Task<CallToolResult>> action,
        GraftSessionHub? hub = null,
        string? secretToScrub = null
    )
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (GraftException ex)
        {
            var message = secretToScrub is null ? ex.Message : ElementQuery.ScrubSecret(ex.Message, secretToScrub);
            var report = secretToScrub is null ? ex.Report : ScrubReport(ex.Report, secretToScrub);
            return ToolResults.Error(ex.Code, message, report);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ObjectDisposedException ex)
            when (hub is { IsDisposed: true } && string.Equals(ex.ObjectName, typeof(GraftSessionHub).FullName, StringComparison.Ordinal))
        {
            throw;
        }
        catch (Exception ex)
        {
            var message = secretToScrub is null ? ex.Message : ElementQuery.ScrubSecret(ex.Message, secretToScrub);
            return ToolResults.Error(GraftErrorCodes.ActionFailed, message);
        }
    }

    internal static Graft.Core.Diagnostics.FailureReport? ScrubReport(Graft.Core.Diagnostics.FailureReport? report, string secret)
    {
        if (report is null || string.IsNullOrEmpty(secret))
        {
            return report;
        }

        var expected = report.Expected is null ? null : ElementQuery.ScrubSecret(report.Expected, secret);
        var actual = report.Actual is null ? null : ElementQuery.ScrubSecret(report.Actual, secret);
        var recent = report
            .RecentOperations?.Select(entry =>
                entry.Detail is null
                    ? entry
                    : new Graft.Core.Diagnostics.OperationLogEntry
                    {
                        At = entry.At,
                        Action = entry.Action,
                        Detail = ElementQuery.ScrubSecret(entry.Detail, secret),
                    }
            )
            .ToArray();
        var failures = report.Failures?.Select(f => ScrubReport(f, secret)!).ToArray();

        return new Graft.Core.Diagnostics.FailureReport
        {
            Step = report.Step,
            StepPath = report.StepPath,
            StepDescription = report.StepDescription,
            Expected = expected,
            Actual = actual,
            TimedOut = report.TimedOut,
            Selector = report.Selector,
            RecentOperations = recent,
            Tree = null,
            ScreenshotPath = null,
            HealingCandidates = null,
            TreeDiff = null,
            AppDiagnostics = null,
            Failures = failures,
        };
    }

    private Task<CallToolResult> WithSessionAsync(
        Func<GraftSession, Task<CallToolResult>> action,
        CancellationToken cancellationToken,
        string? secretToScrub = null
    ) =>
        _hub.RunAsync(
            async session =>
            {
                if (session is null)
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "No open session. Call graft_launch first.");
                }

                return await InvokeGuardedAsync(() => action(session), _hub, secretToScrub).ConfigureAwait(false);
            },
            cancellationToken
        );
}
