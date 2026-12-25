using Graft.Core;

namespace SampleWpfApp.Tests.Flows;

[Collection(SampleUiCollection.Name)]
public sealed class Flow3ExternalSolverE2ETests
{
    /// <summary>
    /// Flow 3 covers ExternalProcess solver streaming, virtualized console scroll, grandchild spawn, mid-run cancel, and simulated failure.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SampleWpfApp built with GraftTest configuration and SampleCliApp deployed under solver/
    ///
    /// Steps:
    /// - Switch SolverBackendCombo to ExternalProcess
    /// - Enable SpawnGrandchildProcess and run training to completion; verify GrandchildPid appears in SolverConsoleList
    /// - Enable SimulateFailure and run training; verify TrainingFailed status
    /// - Disable SimulateFailure, set StepDelayMs=1500, start training, and click CancelTrainButton
    ///
    /// Expected:
    /// - Streaming run completes with GrandchildPid logged, failure run reports TrainingFailed, and cancel reports TrainingCancelled
    /// </remarks>
    [Fact]
    public async Task Flow3_ExternalCliSolverStreamingCancelFailureAndGrandchild_WorksEndToEnd()
    {
        var workspace = SampleWpfLaunch.CreateIsolatedWorkspace();
        try
        {
            await using var app = await SampleWpfLaunch.LaunchAsync(workspace);

            await app.GetByAutomationId("StageStepTrainMonitor").InvokeAsync();
            await app.GetByAutomationId("SolverBackendCombo").SelectAsync(1);
            await app.GetByAutomationId("EpochsSlider").SetValueAsync("6");
            await app.GetByAutomationId("AdvancedOptionsExpander").ExpandAsync();
            await app.GetByAutomationId("StepDelayBox").SetValueAsync("0");
            await app.GetByAutomationId("SpawnGrandchildCheckBox").ToggleAsync();

            await app.GetByAutomationId("TrainButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("TrainingDone:Polynomial");

            _ = await app.GetByAutomationId("SolverConsoleList").ScrollIntoViewAsync(0);
            var firstLog = await app.GetByAutomationId("ConsoleLine_1").WaitForAsync();
            Assert.Contains("GrandchildPid=", firstLog.Name ?? string.Empty, StringComparison.Ordinal);

            await app.GetByAutomationId("SpawnGrandchildCheckBox").ToggleAsync();
            await app.GetByAutomationId("FailAtEpochCheckBox").ToggleAsync();
            await app.GetByAutomationId("TrainButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameContainsAsync("TrainingFailed:");

            await app.GetByAutomationId("FailAtEpochCheckBox").ToggleAsync();
            await app.GetByAutomationId("StepDelayBox").SetValueAsync("1500");
            await app.GetByAutomationId("TrainButton").InvokeAsync();
            await app.GetByAutomationId("TrainingOverlay").WaitForAsync();
            await app.GetByAutomationId("CancelTrainButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("TrainingCancelled");
        }
        finally
        {
            SampleWpfLaunch.CleanupWorkspace(workspace);
        }
    }
}
