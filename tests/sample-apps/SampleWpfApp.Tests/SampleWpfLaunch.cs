using Graft.Core;
using Graft.TestSupport;

namespace SampleWpfApp.Tests;

/// <summary>
/// Launches SampleWpfApp with an isolated temporary workspace and the default GraftTest configuration.
/// </summary>
internal static class SampleWpfLaunch
{
    /// <summary>
    /// Gets the SampleWpfApp project path.
    /// </summary>
    public static string AppPath => SampleWpfAppLocator.ResolveProjectPath();

    /// <summary>
    /// Creates an isolated workspace directory under temp storage.
    /// </summary>
    /// <returns>The created directory path.</returns>
    public static string CreateIsolatedWorkspace()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"graft-wpf-ws-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Starts SampleWpfApp with an isolated workspace directory.
    /// </summary>
    /// <param name="workspaceDir">Optional workspace directory override.</param>
    /// <param name="timeline">Optional timeline output options.</param>
    /// <param name="initialWidth">Optional initial window width in pixels.</param>
    /// <param name="initialHeight">Optional initial window height in pixels.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The launched session.</returns>
    public static Task<GraftSession> LaunchAsync(
        string? workspaceDir = null,
        TimelineOptions? timeline = null,
        int? initialWidth = null,
        int? initialHeight = null,
        CancellationToken cancellationToken = default
    )
    {
        var ws = workspaceDir ?? CreateIsolatedWorkspace();
        var options = new LaunchOptions
        {
            AppPath = AppPath,
            Configuration = LaunchOptions.DefaultConfiguration,
            Timeout = TimeSpan.FromSeconds(90),
            Arguments = ["--workspace", ws],
            Timeline = timeline,
            InitialWindowWidth = initialWidth,
            InitialWindowHeight = initialHeight,
        };

        return Application.LaunchAsync(options, cancellationToken);
    }

    /// <summary>
    /// Deletes a temporary workspace directory on a best-effort basis.
    /// </summary>
    /// <param name="workspaceDir">Directory path to delete.</param>
    public static void CleanupWorkspace(string workspaceDir)
    {
        try
        {
            if (Directory.Exists(workspaceDir))
            {
                Directory.Delete(workspaceDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // Ignore locked files during best-effort cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore transient cleanup failures.
        }
    }
}
