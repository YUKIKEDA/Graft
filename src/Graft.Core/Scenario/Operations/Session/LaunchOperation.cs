namespace Graft.Core.Scenario;

/// <summary>
/// Launch the target application.
/// </summary>
/// <param name="AppPath">Executable or csproj path.</param>
/// <param name="Configuration">MSBuild configuration when <paramref name="AppPath"/> is a csproj.</param>
/// <param name="Timeout">Optional launch + handshake budget.</param>
/// <param name="WorkingDirectory">Optional working directory for the launched process.</param>
/// <param name="Arguments">Optional command-line arguments passed via <c>ProcessStartInfo.ArgumentList</c>.</param>
/// <param name="NoBuild">Whether to pass <c>--no-build</c> when launching a csproj.</param>
/// <param name="InitialWindowWidth">Optional initial window width in device-independent pixels (DIP). Must be specified together with <paramref name="InitialWindowHeight"/>.</param>
/// <param name="InitialWindowHeight">Optional initial window height in device-independent pixels (DIP). Must be specified together with <paramref name="InitialWindowWidth"/>.</param>
/// <param name="InitialWindowX">Optional initial window left (X) coordinate in device-independent pixels (DIP). Must be specified together with <paramref name="InitialWindowY"/>.</param>
/// <param name="InitialWindowY">Optional initial window top (Y) coordinate in device-independent pixels (DIP). Must be specified together with <paramref name="InitialWindowX"/>.</param>
/// <param name="Environment">Optional extra environment variables passed to the launched process. Keys are matched case-insensitively and must not override reserved Graft variables.</param>
/// <param name="GracefulShutdown">Whether to request graceful shutdown on dispose before falling back to process termination.</param>
/// <param name="ShutdownTimeout">Optional graceful shutdown timeout before killing the process (<see cref="TimeSpan.Zero"/> kills immediately).</param>
public sealed record LaunchOperation(
    string AppPath,
    string? Configuration = null,
    TimeSpan? Timeout = null,
    string? WorkingDirectory = null,
    IReadOnlyList<string>? Arguments = null,
    bool NoBuild = false,
    int? InitialWindowWidth = null,
    int? InitialWindowHeight = null,
    int? InitialWindowX = null,
    int? InitialWindowY = null,
    IReadOnlyDictionary<string, string>? Environment = null,
    bool GracefulShutdown = true,
    TimeSpan? ShutdownTimeout = null
) : ScenarioOperation(ScenarioActions.Launch);
