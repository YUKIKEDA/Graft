using Graft.Core;
using SampleApp.Core.Data;

namespace SampleWpfApp.Tests.Flows;

[Collection(SampleUiCollection.Name)]
public sealed class Flow1DatasetWorkflowE2ETests
{
    /// <summary>
    /// Flow 1 covers dataset generation, CSV import/export (OK and cancel), file drop, LostFocus flush, search, DataGrid edits, and MessageBox clear confirmation.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SampleWpfApp built with GraftTest configuration
    /// - Isolated temporary workspace directory
    ///
    /// Steps:
    /// - Generate 48 synthetic rows
    /// - Edit StudyNameTextBox (LostFocus binding) and assert ProjectNameStatusText updates
    /// - Export CSV (cancel then OK) and Import CSV (cancel then OK) via ArmSaveFile/ArmOpenFile
    /// - Drop the CSV file onto FileDropZone and verify ImportDone status
    /// - Filter rows with DatasetSearchBox and clear the filter
    /// - Read/write cells, add row, select multiple rows, delete selected row
    /// - Click ClearDatasetButton with ArmMessageBox(No) then ArmMessageBox(Yes)
    ///
    /// Expected:
    /// - StatusText reflects each step and exported CSV exists with expected rows
    /// </remarks>
    [Fact]
    public async Task Flow1_DatasetPreparationAndEditing_WorksEndToEnd()
    {
        var workspace = SampleWpfLaunch.CreateIsolatedWorkspace();
        var exportPath = Path.Combine(workspace, "exported.csv");
        var importPath = Path.Combine(workspace, "import-fixture.csv");
        await File.WriteAllTextAsync(importPath, DatasetCsvCodec.Serialize(SyntheticDatasetGenerator.Generate(12, seed: 99)));

        try
        {
            await using var app = await SampleWpfLaunch.LaunchAsync(workspace);

            await app.GetByAutomationId("GenerateSmallButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("Generated:48");

            await app.GetByAutomationId("StudyNameTextBox").SetValueAsync("Flow1Study");
            await app.GetByAutomationId("ProjectNameStatusText").ExpectNameAsync("Flow1Study");

            await app.ArmSaveFileCancelAsync();
            await app.GetByAutomationId("MainMenu").SelectMenuAsync("MenuFile/MenuFileExportCsv");
            await app.GetByAutomationId("StatusText").ExpectNameAsync("ExportCancelled");

            await app.ArmSaveFileAsync(exportPath);
            await app.GetByAutomationId("MainMenu").SelectMenuAsync("MenuFile/MenuFileExportCsv");
            await app.GetByAutomationId("StatusText").ExpectNameAsync($"ExportDone:{exportPath}");
            Assert.True(File.Exists(exportPath));

            await app.ArmOpenFileCancelAsync();
            await app.GetByAutomationId("MainMenu").SelectMenuAsync("MenuFile/MenuFileImportCsv");
            await app.GetByAutomationId("StatusText").ExpectNameAsync("ImportCancelled");

            await app.ArmOpenFileAsync(importPath);
            await app.GetByAutomationId("MainMenu").SelectMenuAsync("MenuFile/MenuFileImportCsv");
            await app.GetByAutomationId("StatusText").ExpectNameAsync($"ImportDone:{importPath}");

            await app.GetByAutomationId("FileDropZone").DropFilesAsync([importPath]);
            await app.GetByAutomationId("StatusText").ExpectNameAsync($"ImportDone:{importPath}");

            await app.GetByAutomationId("DatasetSearchBox").SetValueAsync("Sample-0005");
            await app.GetByAutomationId("DataRow_5").WaitForAsync();
            await app.GetByAutomationId("DatasetSearchBox").SetValueAsync(string.Empty);
            await app.GetByAutomationId("DataRow_1").WaitForAsync();

            var labelBefore = await app.GetByAutomationId("DatasetGrid").GetCellTextAsync(0, "Label");
            Assert.Equal("Sample-0001", labelBefore);
            await app.GetByAutomationId("DatasetGrid").SetCellValueAsync(0, "Label", "Edited-0001");
            var labelAfter = await app.GetByAutomationId("DatasetGrid").GetCellTextAsync(0, "Label");
            Assert.Equal("Edited-0001", labelAfter);

            await app.GetByAutomationId("DatasetGrid").SetCellValueAsync(0, "Active", "False");
            await app.GetByAutomationId("AddRowButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("RowAdded:13");

            await app.GetByAutomationId("DatasetGrid").SelectManyAsync([0, 1]);
            await app.GetByAutomationId("DeleteRowsButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("RowsDeleted:2");

            await app.ArmMessageBoxAsync("No");
            await app.GetByAutomationId("ClearDatasetButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("ClearCancelled");

            await app.ArmMessageBoxAsync("Yes");
            await app.GetByAutomationId("ClearDatasetButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("DatasetCleared");
        }
        finally
        {
            SampleWpfLaunch.CleanupWorkspace(workspace);
        }
    }
}
