using Graft.TestSupport;

namespace Graft.Core.Tests;

/// <summary>
/// M2 milestone acceptance: Core Launch path without SmokeClient.
/// </summary>
[Collection(SampleUiCollection.Name)]
[Trait("Category", "UI")]
public sealed class M2AcceptanceTests
{
    /// <summary>
    /// Launch SampleWpfApp, invoke AddRowButton, expect StatusText becomes RowAdded:49.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SampleWpfApp.csproj is available under the repo
    /// - GraftTest configuration enables GRAFT_TEST / agent
    ///
    /// Steps:
    /// - Application.LaunchAsync(SampleWpfApp)
    /// - GetByAutomationId("AddRowButton").InvokeAsync()
    /// - GetByAutomationId("StatusText").ExpectNameAsync("RowAdded:49")
    ///
    /// Expected:
    /// - StatusText name is "RowAdded:49"
    /// - SmokeClient is not used
    /// </remarks>
    [Fact]
    public async Task Launch_InvokeAddRowButton_ExpectStatusRowAdded49()
    {
        var appPath = SampleWpfAppLocator.ResolveProjectPath();
        await using var session = await Application.LaunchAsync(new LaunchOptions { AppPath = appPath, Timeout = TimeSpan.FromSeconds(60) });

        await session.GetByAutomationId("AddRowButton").InvokeAsync();
        var status = await session.GetByAutomationId("StatusText").ExpectNameAsync("RowAdded:49");
        Assert.Equal("RowAdded:49", status.Name);
    }
}
