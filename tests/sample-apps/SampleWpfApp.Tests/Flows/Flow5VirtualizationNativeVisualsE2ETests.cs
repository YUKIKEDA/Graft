using Graft.Core;

namespace SampleWpfApp.Tests.Flows;

[Collection(SampleUiCollection.Name)]
public sealed class Flow5VirtualizationNativeVisualsE2ETests
{
    /// <summary>
    /// Flow 5 covers 5,000-row DataGrid virtualization, in-app drag-and-drop, native Win32 HwndHost interactions, and window/element screenshots.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SampleWpfApp built with GraftTest configuration
    ///
    /// Steps:
    /// - Generate 5,000 synthetic rows, scroll DatasetGrid to index 4950, and read the cell text
    /// - Perform in-app drag from FeatureDragSource to FeatureDropTarget
    /// - Capture window and element screenshots and verify PNG signatures
    /// - Switch to Native Heatmap tab and interact via click/wheel
    ///
    /// Expected:
    /// - Virtualized cell text matches Sample-4951, FeatureDropped status updates, and screenshots are valid PNGs
    /// </remarks>
    [Fact]
    public async Task Flow5_VirtualizationDragDropAndScreenshots_WorksEndToEnd()
    {
        var workspace = SampleWpfLaunch.CreateIsolatedWorkspace();
        try
        {
            await using var app = await SampleWpfLaunch.LaunchAsync(workspace);

            await app.GetByAutomationId("GenerateLargeButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("Generated:5000");

            _ = await app.GetByAutomationId("DatasetGrid").ScrollIntoViewAsync(4950);
            var cell = await app.GetByAutomationId("DatasetGrid").GetCellTextAsync(4950, "Label");
            Assert.Equal("Sample-4951", cell);

            await app.GetByAutomationId("FeatureDragSource").DragAsync("FeatureDropTarget");
            await app.GetByAutomationId("FeatureDropStatusText").ExpectNameAsync("Dropped:Feature:X1");
            await app.GetByAutomationId("StatusText").ExpectNameAsync("FeatureDropped:Feature:X1");

            var windowShot = await app.ScreenshotAsync();
            Assert.True(windowShot.PngBytes.Length > 8);
            Assert.Equal(0x89, windowShot.PngBytes[0]);
            Assert.Equal((byte)'P', windowShot.PngBytes[1]);

            var buttonShot = await app.GetByAutomationId("AddRowButton").ScreenshotAsync();
            Assert.True(buttonShot.PngBytes.Length > 8);
            Assert.True(buttonShot.PngBytes.Length < windowShot.PngBytes.Length);

            await app.GetByAutomationId("StageStepAnalyzeVisualize").InvokeAsync();
            await app.GetByAutomationId("VizModeHeatmapRadio").InvokeAsync();
            await app.GetByAutomationId("NativeHeatmapHost").ClickAtAsync(80, 80);
            await app.GetByAutomationId("NativeHeatmapHost").WheelAsync(120);
            await app.GetByAutomationId("HeatmapZoomText").ExpectNameContainsAsync("1.15x");
            await app.GetByAutomationId("ResetViewButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("ViewsReset");
        }
        finally
        {
            SampleWpfLaunch.CleanupWorkspace(workspace);
        }
    }
}
