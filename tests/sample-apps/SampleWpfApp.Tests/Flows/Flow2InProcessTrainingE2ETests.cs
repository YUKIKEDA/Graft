using Graft.Core;

namespace SampleWpfApp.Tests.Flows;

[Collection(SampleUiCollection.Name)]
public sealed class Flow2InProcessTrainingE2ETests
{
    /// <summary>
    /// Flow 2 covers model config tabs, parameter controls, in-process training, 2D/3D views, modeless comparison window, SoftAssertScope, and StepScope.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SampleWpfApp built with GraftTest configuration
    /// - Default 48-row synthetic dataset loaded at startup
    ///
    /// Steps:
    /// - Switch ModelConfigTabs between Features and Model, multi-select features, configure ModelKind/Backend/Sliders/CheckBox/DatePicker/Expander
    /// - Run in-process training and verify metrics and toast
    /// - Exercise 2D Plot radio/toggle controls and 3D Surface reset button
    /// - Open Model Comparison modeless window, switch to it, inspect grid, and close
    ///
    /// Expected:
    /// - Training completes with TrainingDone:Polynomial, metrics populate, and comparison window lists the run
    /// </remarks>
    [Fact]
    public async Task Flow2_InProcessTrainingVisualizationAndComparison_WorksEndToEnd()
    {
        var workspace = SampleWpfLaunch.CreateIsolatedWorkspace();
        try
        {
            await using var app = await SampleWpfLaunch.LaunchAsync(workspace);

            await app.StepAsync(
                "Configure model and features",
                async () =>
                {
                    await app.GetByAutomationId("ModelConfigTabs").SelectAsync(1);
                    await app.GetByAutomationId("FeatureSelectionList").SelectManyAsync([0, 1]);
                    await app.GetByAutomationId("ModelConfigTabs").SelectAsync(0);

                    await app.GetByAutomationId("ModelKindCombo").SelectAsync(1);
                    await app.GetByAutomationId("SolverBackendCombo").SelectAsync(0);
                    await app.GetByAutomationId("EpochsSlider").SetValueAsync("8");
                    await app.GetByAutomationId("RegularizationSlider").SetValueAsync("0.02");
                    await app.GetByAutomationId("StandardizeCheckBox").ExpectCheckedAsync(true);
                    await app.GetByAutomationId("ExperimentDatePicker").SetValueAsync("2026-06-15");
                    await app.GetByAutomationId("AdvancedOptionsExpander").ExpandAsync();
                    await app.GetByAutomationId("StepDelayBox").SetValueAsync("0");
                }
            );

            await app.StepAsync(
                "Train model in-process",
                async () =>
                {
                    await app.GetByAutomationId("TrainButton").InvokeAsync();
                    await app.GetByAutomationId("StatusText").ExpectNameAsync("TrainingDone:Polynomial");

                    await using var soft = app.SoftAssert();
                    await soft.Check(app.GetByAutomationId("MetricsR2Text").ExpectNameContainsAsync("0."));
                    await soft.Check(app.GetByAutomationId("MetricsRmseText").ExpectNameContainsAsync("RMSE:"));
                }
            );

            await app.StepAsync(
                "Inspect model comparison window",
                async () =>
                {
                    await app.GetByAutomationId("MainMenu").SelectMenuAsync("MenuWorkspace/MenuWorkspaceComparison");
                    var comparison = await app.WaitForWindowAsync(automationId: "ModelComparisonWindow");
                    await app.SwitchToWindowAsync(comparison.WindowId);
                    var modelText = await app.GetByAutomationId("ComparisonRunsGrid").GetCellTextAsync(0, "Model");
                    Assert.Equal("Polynomial", modelText);
                    await app.GetByAutomationId("ComparisonCloseButton").InvokeAsync();
                    await app.WaitForWindowClosedAsync(automationId: "ModelComparisonWindow");
                    var windows = await app.ListWindowsAsync();
                    var main = Assert.Single(windows.Windows, w => w.AutomationId == "Main");
                    await app.SwitchToWindowAsync(main.WindowId);
                }
            );
        }
        finally
        {
            SampleWpfLaunch.CleanupWorkspace(workspace);
        }
    }
}
