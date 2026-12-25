using Graft.Core;
using Graft.Core.Selectors;
using Graft.Protocol;

namespace SampleWpfApp.Tests.Contracts;

[Collection(SampleUiCollection.Name)]
public sealed class WorkbenchContractE2ETests
{
    /// <summary>
    /// Selecting a disabled menu item fails with element.notActionable.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - No model has been trained yet, so MenuFileExportModel is disabled
    ///
    /// Steps:
    /// - Launch SampleWpfApp
    /// - Call SelectMenuAsync("MenuFile/MenuFileExportModel") on MainMenu
    ///
    /// Expected:
    /// - Throws GraftException with Code element.notActionable
    /// </remarks>
    [Fact]
    public async Task SelectMenu_DisabledExportModel_ThrowsElementNotActionable()
    {
        var workspace = SampleWpfLaunch.CreateIsolatedWorkspace();
        try
        {
            await using var app = await SampleWpfLaunch.LaunchAsync(workspace);

            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                app.GetByAutomationId("MainMenu").SelectMenuAsync("MenuFile/MenuFileExportModel")
            );
            Assert.Equal(GraftErrorCodes.ElementNotActionable, ex.Code);
        }
        finally
        {
            SampleWpfLaunch.CleanupWorkspace(workspace);
        }
    }

    /// <summary>
    /// Calling SelectManyAsync on a single-selection ListBox fails with action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SolverConsoleList uses SelectionMode=Single
    ///
    /// Steps:
    /// - Launch SampleWpfApp
    /// - Call SelectManyAsync([0, 1]) on SolverConsoleList
    ///
    /// Expected:
    /// - Throws GraftException
    /// </remarks>
    [Fact]
    public async Task SelectMany_SingleSelectConsoleList_ThrowsGraftException()
    {
        var workspace = SampleWpfLaunch.CreateIsolatedWorkspace();
        try
        {
            await using var app = await SampleWpfLaunch.LaunchAsync(workspace);

            await Assert.ThrowsAsync<GraftException>(() => app.GetByAutomationId("SolverConsoleList").SelectManyAsync([0, 1]));
        }
        finally
        {
            SampleWpfLaunch.CleanupWorkspace(workspace);
        }
    }

    /// <summary>
    /// GetByName and relative selectors locate and invoke workbench controls.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SampleWpfApp exposes AddRowButton with accessible name "Add Row"
    ///
    /// Steps:
    /// - Invoke Add Row via GetByName
    /// - Verify StatusText becomes RowAdded:49
    ///
    /// Expected:
    /// - StatusText equals RowAdded:49
    /// </remarks>
    [Fact]
    public async Task GetByName_AddRow_InvokesButton()
    {
        var workspace = SampleWpfLaunch.CreateIsolatedWorkspace();
        try
        {
            await using var app = await SampleWpfLaunch.LaunchAsync(workspace);

            await app.GetBy(new Selector { Name = "Add Row", ControlType = "Button" }).InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("RowAdded:49");
        }
        finally
        {
            SampleWpfLaunch.CleanupWorkspace(workspace);
        }
    }
}
