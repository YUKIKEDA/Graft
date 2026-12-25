using Graft.Core;

namespace SampleWpfApp.Tests.Flows;

[Collection(SampleUiCollection.Name)]
public sealed class Flow2InProcessTrainingE2ETests
{
    /// <summary>
    /// Flow 2 covers Stage 2 model config, parameter controls, in-process training, Stage 3 2D/3D visualizations, Stage 4 comparison window, SoftAssertScope, and StepScope.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SampleWpfApp built with GraftTest configuration
    /// - Default 48-row synthetic dataset loaded at startup
    ///
    /// Steps:
    /// - Navigate to Stage 2 (Train & Monitor), multi-select features, configure ModelKind/Backend/Sliders/CheckBox/DatePicker/Expander
    /// - Run in-process training and verify metrics via SoftAssertScope
    /// - Navigate to Stage 3 (Analyze & Visualize) and exercise 2D Plot radio/toggle controls and 3D Surface camera reset
    /// - Navigate to Stage 4 (Compare & Report), inspect RunHistoryGrid, open Model Comparison modeless window, verify row, and close
    ///
    /// Expected:
    /// - Training completes with TrainingDone:Polynomial, visualizations respond, and comparison window lists the run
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
                    await app.GetByAutomationId("StageStepTrainMonitor").InvokeAsync();
                    await app.GetByAutomationId("FeatureSelectionList").SelectManyAsync([0, 1]);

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
                "Exercise 2D plot and 3D surface controls",
                async () =>
                {
                    await app.GetByAutomationId("StageStepAnalyzeVisualize").InvokeAsync();
                    await app.GetByAutomationId("PlotModeResidualRadio").InvokeAsync();
                    await app.GetByAutomationId("PlotGridToggle").ToggleAsync();
                    await app.GetByAutomationId("PlotModeScatterRadio").InvokeAsync();

                    await app.GetByAutomationId("VizModeSurface3DRadio").InvokeAsync();
                    await app.GetByAutomationId("ResetCameraButton").InvokeAsync();
                    await app.GetByAutomationId("StatusText").ExpectNameAsync("CameraReset");
                }
            );

            await app.StepAsync(
                "Inspect run history and model comparison window",
                async () =>
                {
                    await app.GetByAutomationId("StageStepCompareReport").InvokeAsync();
                    var historyModel = await app.GetByAutomationId("RunHistoryGrid").GetCellTextAsync(0, "Model");
                    Assert.Equal("Polynomial", historyModel);

                    await app.GetByAutomationId("OpenComparisonWindowButton").InvokeOpeningWindowAsync();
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
