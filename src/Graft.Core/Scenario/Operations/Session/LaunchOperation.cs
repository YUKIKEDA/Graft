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
/// <param name="InitialWindowWidth">Optional initial window width in pixels.</param>
/// <param name="InitialWindowHeight">Optional initial window height in pixels.</param>
/// <param name="InitialWindowX">Optional initial window left (X) coordinate in pixels.</param>
/// <param name="InitialWindowY">Optional initial window top (Y) coordinate in pixels.</param>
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
    int? InitialWindowY = null
) : ScenarioOperation(ScenarioActions.Launch);
