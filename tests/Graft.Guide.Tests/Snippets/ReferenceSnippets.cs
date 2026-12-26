using Graft.Core;

namespace Graft.Guide.Tests.Snippets;

/// <summary>
/// Compiled C# snippets embedded in the Reference documentation pages.
/// </summary>
internal static class ReferenceSnippets
{
    /// <summary>
    /// Minimal launch and assertion snippet for <c>packages-and-msbuild.md</c>.
    /// </summary>
    /// <param name="appPath">Path to the app under test project or executable.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task LaunchBasicAsync(string appPath)
    {
        // <snippet:launch-basic>
        await using var app = await Application.LaunchAsync(
            new LaunchOptions
            {
                AppPath = appPath,
                Configuration = LaunchOptions.DefaultConfiguration,
                Timeout = TimeSpan.FromSeconds(60),
            }
        );

        await app.GetByAutomationId("SampleButton").InvokeAsync();
        await app.GetByAutomationId("StatusText").ExpectNameAsync("Clicked 1");

        // </snippet:launch-basic>
    }
}
