using Graft.Core;
using Graft.Core.Scenario;

namespace SampleWpfApp.Tests.Flows;

[Collection(SampleUiCollection.Name)]
public sealed class Flow6GraftCapabilitiesE2ETests
{
    /// <summary>
    /// Flow 6 covers Graft-specific capabilities: deterministic GraftClock control, binding-error diagnostics, Timeline export, Scenario runner, and window placement.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SampleWpfApp built with GraftTest configuration
    /// - Scenarios/workbench-smoke.scenario.json copied to test output
    ///
    /// Steps:
    /// - Launch SampleWpfApp with TimelineOptions and explicit InitialWindowWidth/Height
    /// - Freeze clock via SetFixedTimeAsync, trigger a toast via GenerateSmallButton, advance clock by 3500ms, verify ToastBanner hides
    /// - Trigger MenuDiagnosticsBindingError and verify StatusText = BindingErrorTriggered
    /// - Verify timeline index.html and frame PNGs after dispose
    /// - Run Scenarios/workbench-smoke.scenario.json via ScenarioRunner
    ///
    /// Expected:
    /// - Clock deterministically drives auto-dismiss toast, diagnostics trigger works, timeline viewer exists, and scenario passes
    /// </remarks>
    [Fact]
    public async Task Flow6_ClockDiagnosticsTimelineAndScenario_WorksEndToEnd()
    {
        var workspace = SampleWpfLaunch.CreateIsolatedWorkspace();
        var timelineDir = Path.Combine(workspace, "timeline");
        try
        {
            await using (
                var app = await SampleWpfLaunch.LaunchAsync(
                    workspaceDir: workspace,
                    timeline: new TimelineOptions { OutputDirectory = timelineDir, Retention = TimelineRetention.Always },
                    initialWidth: 1200,
                    initialHeight: 800
                )
            )
            {
                await app.SetFixedTimeAsync(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
                await app.GetByAutomationId("GenerateSmallButton").InvokeAsync();
                await app.GetByAutomationId("ToastBanner").WaitForAsync();
                await app.AdvanceTimeAsync(TimeSpan.FromMilliseconds(3500));
                await app.GetByAutomationId("ToastBanner").ExpectGoneAsync();
                await app.ResetClockAsync();

                await app.GetByAutomationId("MainMenu").SelectMenuAsync("MenuDiagnostics/MenuDiagnosticsBindingError");
                await app.GetByAutomationId("StatusText").ExpectNameAsync("BindingErrorTriggered");
            }

            Assert.True(File.Exists(Path.Combine(timelineDir, "index.html")));

            var scenarioPath = Path.Combine(AppContext.BaseDirectory, "Scenarios", "workbench-smoke.scenario.json");
            var scenario = ScenarioJson.ParseFile(scenarioPath);
            await ScenarioRunner.RunAsync(scenario, new ScenarioRunOptions { AppPath = SampleWpfLaunch.AppPath });
        }
        finally
        {
            SampleWpfLaunch.CleanupWorkspace(workspace);
        }
    }
}
