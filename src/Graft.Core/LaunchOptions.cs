using Graft.Protocol;

namespace Graft.Core;

/// <summary>
/// Options for <see cref="Application.LaunchAsync"/>.
/// </summary>
public sealed class LaunchOptions
{
    /// <summary>
    /// MSBuild configuration used when <see cref="Configuration"/> is omitted.
    /// </summary>
    public const string DefaultConfiguration = GraftEnvironmentNames.TestConfiguration;

    /// <summary>
    /// Gets the default launch + handshake timeout (30 seconds).
    /// </summary>
    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets the default graceful shutdown timeout (5 seconds).
    /// </summary>
    public static TimeSpan DefaultShutdownTimeout { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the path to an executable or <c>.csproj</c> to launch.
    /// </summary>
    /// <remarks>
    /// When a <c>.csproj</c> is supplied, Graft runs
    /// <c>dotnet run --project … -c</c> <see cref="Configuration"/>.
    /// </remarks>
    public required string AppPath { get; init; }

    /// <summary>
    /// Gets the named pipe name. When null, a unique name is generated.
    /// </summary>
    public string? PipeName { get; init; }

    /// <summary>
    /// Gets the connect token. When null, a unique token is generated.
    /// </summary>
    public string? Token { get; init; }

    /// <summary>
    /// Gets the overall process-start + connect + handshake budget.
    /// </summary>
    public TimeSpan Timeout { get; init; } = DefaultTimeout;

    /// <summary>
    /// Gets a value indicating whether <see cref="GraftSession.DisposeAsync"/> requests graceful shutdown before falling back to process termination.
    /// </summary>
    /// <remarks>
    /// Default is <see langword="true"/>. Set to <see langword="false"/> to skip graceful shutdown and terminate immediately on dispose.
    /// </remarks>
    public bool GracefulShutdown { get; init; } = true;

    /// <summary>
    /// Gets the maximum duration <see cref="GraftSession.DisposeAsync"/> waits for the app under test to exit gracefully before forcibly killing it.
    /// </summary>
    /// <remarks>
    /// Default is <see cref="DefaultShutdownTimeout"/> (5 seconds). Set to <see cref="TimeSpan.Zero"/> to skip graceful shutdown and terminate immediately.
    /// </remarks>
    public TimeSpan ShutdownTimeout { get; init; } = DefaultShutdownTimeout;

    /// <summary>
    /// Gets the MSBuild configuration used when <see cref="AppPath"/> is a csproj.
    /// </summary>
    public string Configuration { get; init; } = DefaultConfiguration;

    /// <summary>
    /// Gets an optional working directory for the launched process.
    /// </summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// Gets optional command-line arguments passed via <c>ProcessStartInfo.ArgumentList</c>.
    /// </summary>
    /// <remarks>
    /// When <see cref="AppPath"/> is a <c>.csproj</c>, arguments are passed after <c>--</c> to <c>dotnet run</c>.
    /// </remarks>
    public IReadOnlyList<string>? Arguments { get; init; }

    /// <summary>
    /// Gets a value indicating whether to pass <c>--no-build</c> when launching a <c>.csproj</c>.
    /// </summary>
    public bool NoBuild { get; init; }

    /// <summary>
    /// Gets an optional initial window width in device-independent pixels applied over IPC after connect.
    /// </summary>
    /// <remarks>
    /// Must be specified together with <see cref="InitialWindowHeight"/>.
    /// </remarks>
    public int? InitialWindowWidth { get; init; }

    /// <summary>
    /// Gets an optional initial window height in device-independent pixels applied over IPC after connect.
    /// </summary>
    /// <remarks>
    /// Must be specified together with <see cref="InitialWindowWidth"/>.
    /// </remarks>
    public int? InitialWindowHeight { get; init; }

    /// <summary>
    /// Gets an optional initial window left (X) coordinate in device-independent pixels applied over IPC after connect.
    /// </summary>
    /// <remarks>
    /// Must be specified together with <see cref="InitialWindowY"/>.
    /// </remarks>
    public int? InitialWindowX { get; init; }

    /// <summary>
    /// Gets an optional initial window top (Y) coordinate in device-independent pixels applied over IPC after connect.
    /// </summary>
    /// <remarks>
    /// Must be specified together with <see cref="InitialWindowX"/>.
    /// </remarks>
    public int? InitialWindowY { get; init; }

    /// <summary>
    /// Gets optional operation timeline recording (PNG sequence + HTML viewer).
    /// </summary>
    /// <remarks>
    /// When set, <see cref="TimelineOptions.OutputDirectory"/> is required.
    /// Recording is Core-session only (no Scenario/MCP surface in v1).
    /// </remarks>
    public TimelineOptions? Timeline { get; init; }

    /// <summary>
    /// Gets extra environment variables merged into the child process before Graft's reserved
    /// <c>GRAFT_ENABLE</c>, <c>GRAFT_PIPE_NAME</c>, and <c>GRAFT_CONNECT_TOKEN</c> variables.
    /// </summary>
    /// <remarks>
    /// Optional extra process environment for the child app.
    /// Prefer app UI / settings for end-user configuration; use this when the host must inject process-level values.
    /// Null or empty keys are ignored. Reserved Graft variables cannot be overridden regardless of casing.
    /// Non-reserved values overwrite any inherited variable of the same name.
    /// </remarks>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>
    /// Returns <paramref name="configuration"/> when it has a value, and <see cref="DefaultConfiguration"/> when it is empty.
    /// </summary>
    /// <param name="configuration">Caller-supplied configuration, or <see langword="null"/>.</param>
    /// <returns>A non-empty configuration name.</returns>
    public static string NormalizeConfiguration(string? configuration) =>
        string.IsNullOrWhiteSpace(configuration) ? DefaultConfiguration : configuration;
}
