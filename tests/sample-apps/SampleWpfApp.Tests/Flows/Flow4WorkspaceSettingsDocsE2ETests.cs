using Graft.Core;

namespace SampleWpfApp.Tests.Flows;

[Collection(SampleUiCollection.Name)]
public sealed class Flow4WorkspaceSettingsDocsE2ETests
{
    /// <summary>
    /// Flow 4 covers nested menus, TreeView + ContextMenu, TitleBar Summary/Guide/Theme actions, Settings modal (PasswordBox + OpenFolder), and Notes & Guide.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SampleWpfApp built with GraftTest configuration
    ///
    /// Steps:
    /// - Select nested recent project menu item
    /// - Expand/collapse/select deep path in ProjectExplorerTree and invoke ContextMenu submenu
    /// - Verify ToolTip on ToolBarQuickInfoButton, open QuickInfoPopup, click notification button
    /// - Toggle Dark and Light theme via TitleBar ThemeToggleButton
    /// - Open Settings modal via InvokeOpeningWindowAsync, enter PasswordBox with redact=true, arm OpenFolder, save
    /// - Click ToolBarHelpLink to open Stage 4 Guide, navigate Frame pages, switch to Notes tab, edit RichTextBox, press Ctrl+A/Delete, Tab to anchor
    ///
    /// Expected:
    /// - StatusText reflects each operation and GuidePageTitle changes across Frame navigations
    /// </remarks>
    [Fact]
    public async Task Flow4_WorkspaceNavigationSettingsAndDocs_WorksEndToEnd()
    {
        var workspace = SampleWpfLaunch.CreateIsolatedWorkspace();
        var altFolder = Path.Combine(workspace, "alt-ws");
        Directory.CreateDirectory(altFolder);

        try
        {
            await using var app = await SampleWpfLaunch.LaunchAsync(workspace);

            await app.GetByAutomationId("MainMenu").SelectMenuAsync("MenuFile/MenuFileRecent/MenuFileRecentItem0");
            await app.GetByAutomationId("StatusText").ExpectNameContainsAsync("OpenedRecent:");

            await app.GetByAutomationId("ProjectExplorerTree")
                .SelectTreeAsync("TreeNode_Workspace/TreeNode_Datasets/TreeNode_ActiveDataset/TreeNode_DatasetSchema");
            await app.GetByAutomationId("TreeNode_Datasets").CollapseAsync();
            await app.GetByAutomationId("TreeNode_Datasets").ExpectExpandedAsync(false);
            await app.GetByAutomationId("TreeNode_Datasets").ExpandAsync();
            await app.GetByAutomationId("TreeNode_Datasets").ExpectExpandedAsync(true);

            await app.GetByAutomationId("ProjectExplorerTree").RightClickAsync();
            await app.GetByAutomationId("ExplorerContextMenu").SelectMenuAsync("ContextMenuDatasetActions/ContextMenuGenerateSmall");
            await app.GetByAutomationId("StatusText").ExpectNameAsync("Generated:48");

            await app.GetByAutomationId("ToolBarQuickInfoButton").HoverAsync();
            await app.GetByAutomationId("ToolBarQuickInfoButton").ExpectToolTipAsync("Show quick workbench summary");
            await app.GetByAutomationId("ToolBarQuickInfoButton").InvokeAsync();
            await app.GetByAutomationId("QuickInfoPopupActionButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("QuickInfoTriggered");

            await app.GetByAutomationId("ThemeToggleButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("Theme:Dark");
            await app.GetByAutomationId("ThemeToggleButton").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("Theme:Light");

            await app.GetByAutomationId("MenuWorkspace").ExpandAsync();
            await app.GetByAutomationId("MenuWorkspaceSettings").WaitForAsync();
            await app.GetByAutomationId("MenuWorkspaceSettings").InvokeOpeningWindowAsync();
            await app.WaitForWindowAsync(automationId: "SettingsWindow");
            await app.GetByAutomationId("SettingsApiTokenBox").SetValueAsync("super-secret-token", redact: true);
            await app.ArmOpenFolderAsync(altFolder);
            _ = await app.GetByAutomationId("SettingsBrowseWorkspaceButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
            await app.GetByAutomationId("SettingsSaveButton").InvokeAsync();
            await app.WaitForWindowClosedAsync(automationId: "SettingsWindow");
            var windows = await app.ListWindowsAsync();
            var main = Assert.Single(windows.Windows, w => w.AutomationId == "Main");
            await app.SwitchToWindowAsync(main.WindowId);
            await app.GetByAutomationId("StatusText").ExpectNameAsync("SettingsSaved");

            await app.GetByAutomationId("ToolBarHelpLink").InvokeAsync();
            await app.GetByAutomationId("StatusText").ExpectNameAsync("DocumentationOpened");
            await app.GetByAutomationId("GuidePageTitle").ExpectNameAsync("Overview Guide");

            await app.GetByAutomationId("GuideSolverButton").InvokeAsync();
            await app.GetByAutomationId("GuidePageTitle").ExpectNameAsync("Solver Guide");

            await app.GetByAutomationId("GuideShortcutsButton").InvokeAsync();
            await app.GetByAutomationId("GuidePageTitle").ExpectNameAsync("Shortcuts Guide");

            await app.GetByAutomationId("ReportSideTabs").SelectAsync(1);
            await app.GetByAutomationId("ExperimentNotesBox").SendKeysAsync("Experiment note entry");
            await app.GetByAutomationId("ExperimentNotesBox").PressAsync("Control+A");
            await app.GetByAutomationId("ExperimentNotesBox").PressAsync("Delete");
            await app.GetByAutomationId("ExperimentNotesBox").PressAsync("Tab");
            await app.GetByAutomationId("NotesFocusAnchorBox").ExpectFocusedAsync();
        }
        finally
        {
            SampleWpfLaunch.CleanupWorkspace(workspace);
        }
    }
}
