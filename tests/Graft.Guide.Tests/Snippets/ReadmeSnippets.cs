using Graft.Core;

namespace Graft.Guide.Tests.Snippets;

/// <summary>
/// Compiled C# snippets embedded in the repository root <c>README.md</c>.
/// </summary>
internal static class ReadmeSnippets
{
    /// <summary>
    /// App startup and shutdown snippet for the root <c>README.md</c> quick start.
    /// </summary>
    public static void AppStartupAndExit()
    {
        // <snippet:app-startup>
#if GRAFT_TEST
        Graft.Instrumentation.Wpf.WpfGraft.Use();
        Graft.Instrumentation.Agent.Start();
#endif

        // </snippet:app-startup>

        // <snippet:app-exit>
#if GRAFT_TEST
        Graft.Instrumentation.Agent.Stop();
#endif

        // </snippet:app-exit>
    }

    /// <summary>
    /// Minimal launch and assert snippet for the root <c>README.md</c> quick start.
    /// </summary>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task RunFirstTestAsync()
    {
        // <snippet:first-test>
        await using var app = await Application.LaunchAsync(
            new LaunchOptions
            {
                AppPath = @"path\to\MyApp.csproj",
                Configuration = LaunchOptions.DefaultConfiguration,
                Timeout = TimeSpan.FromSeconds(60),
            }
        );

        await app.GetByAutomationId("SampleButton").InvokeAsync();
        await app.GetByAutomationId("StatusText").ExpectNameAsync("Clicked 1");

        // </snippet:first-test>
    }
}
