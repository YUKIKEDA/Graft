using Graft.Core.Scenario;
using Graft.Protocol;

namespace Graft.Core.Tests;

public sealed class ScenarioParserTests
{
    /// <summary>
    /// Sample Scenario JSON compiles to launch / invoke / expectName operations.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fixtures/sample-main-window.scenario.json exists beside the test assembly
    ///
    /// Steps:
    /// - ScenarioJson.ParseFile on the fixture
    ///
    /// Expected:
    /// - Version 1, name sample-main-window
    /// - Operations: Launch(SampleWpfApp.csproj), Invoke(SampleButton), ExpectName(StatusText, Clicked 1)
    /// </remarks>
    [Fact]
    public void ParseFile_SampleFixture_CompilesOperations()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample-main-window.scenario.json");
        Assert.True(File.Exists(path), $"Missing fixture: {path}");

        var scenario = ScenarioJson.ParseFile(path);

        Assert.Equal(ScenarioDocument.CurrentVersion, scenario.Version);
        Assert.Equal("sample-main-window", scenario.Name);
        Assert.Equal(3, scenario.Operations.Count);

        var launch = Assert.IsType<LaunchOperation>(scenario.Operations[0]);
        Assert.Equal("SampleWpfApp.csproj", launch.AppPath);
        Assert.Equal("GraftTest", launch.Configuration);
        Assert.Equal(TimeSpan.FromSeconds(60), launch.Timeout);

        var invoke = Assert.IsType<InvokeOperation>(scenario.Operations[1]);
        Assert.Equal("SampleButton", invoke.Target.AutomationId);

        var expect = Assert.IsType<ExpectNameOperation>(scenario.Operations[2]);
        Assert.Equal("StatusText", expect.Target.AutomationId);
        Assert.Equal("Clicked 1", expect.Name);
    }

    /// <summary>
    /// setValue steps compile with automationId and value.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with launch + setValue
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Second operation is SetValueOperation with matching fields
    /// </remarks>
    [Fact]
    public void Parse_SetValueStep_CompilesSetValueOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "setValue", "automationId": "SampleTextBox", "value": "hello-graft" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var setValue = Assert.IsType<SetValueOperation>(scenario.Operations[1]);
        Assert.Equal(ScenarioActions.SetValue, setValue.Action);
        Assert.Equal("SampleTextBox", setValue.Target.AutomationId);
        Assert.Equal("hello-graft", setValue.Value);
    }

    /// <summary>
    /// toggle / sendKeys steps compile with expected fields.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with launch + toggle + sendKeys
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - ToggleOperation and SendKeysOperation with matching fields
    /// </remarks>
    [Fact]
    public void Parse_ToggleAndSendKeys_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "toggle", "automationId": "SampleCheckBox" },
                { "action": "sendKeys", "automationId": "SampleTextBox", "text": "abc" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var toggle = Assert.IsType<ToggleOperation>(scenario.Operations[1]);
        Assert.Equal("SampleCheckBox", toggle.Target.AutomationId);
        var sendKeys = Assert.IsType<SendKeysOperation>(scenario.Operations[2]);
        Assert.Equal("SampleTextBox", sendKeys.Target.AutomationId);
        Assert.Equal("abc", sendKeys.Text);
    }

    /// <summary>
    /// typeHuman compiles text and a non-negative delay.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with launch + typeHuman
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - TypeHumanOperation with matching automationId, text, and delayMs
    /// </remarks>
    [Fact]
    public void Parse_TypeHumanStep_CompilesDelay()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "typeHuman", "automationId": "SampleTextBox", "text": "ab", "delayMs": 40 }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var typeHuman = Assert.IsType<TypeHumanOperation>(scenario.Operations[1]);
        Assert.Equal("SampleTextBox", typeHuman.Target.AutomationId);
        Assert.Equal("ab", typeHuman.Text);
        Assert.Equal(40, typeHuman.DelayMs);
    }

    /// <summary>
    /// rightClick steps compile with automationId.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with launch + rightClick
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - RightClickOperation with matching automationId
    /// </remarks>
    [Fact]
    public void Parse_RightClickStep_CompilesRightClickOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "rightClick", "automationId": "ContextMenuTarget" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var rightClick = Assert.IsType<RightClickOperation>(scenario.Operations[1]);
        Assert.Equal(ScenarioActions.RightClick, rightClick.Action);
        Assert.Equal("ContextMenuTarget", rightClick.Target.AutomationId);
    }

    /// <summary>
    /// screenshot steps compile with a required path.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with launch + screenshot
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - ScreenshotOperation with matching path
    /// </remarks>
    [Fact]
    public void Parse_ScreenshotStep_CompilesScreenshotOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "screenshot", "path": "out/shot.png" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var shot = Assert.IsType<ScreenshotOperation>(scenario.Operations[1]);
        Assert.Equal(ScenarioActions.Screenshot, shot.Action);
        Assert.Equal("out/shot.png", shot.Path);
        Assert.Null(shot.Target);
    }

    /// <summary>
    /// screenshot steps compile with an optional automationId clip.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with launch + screenshot automationId
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - ScreenshotOperation with path and automationId
    /// </remarks>
    [Fact]
    public void Parse_ScreenshotStepWithAutomationId_CompilesClip()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "screenshot", "path": "out/clip.png", "automationId": "SampleButton" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var shot = Assert.IsType<ScreenshotOperation>(scenario.Operations[1]);
        Assert.Equal("out/clip.png", shot.Path);
        Assert.NotNull(shot.Target);
        Assert.Equal("SampleButton", shot.Target.AutomationId);
    }

    /// <summary>
    /// pressKeys steps compile with automationId and keys.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with launch + pressKeys
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - PressKeysOperation with matching fields
    /// </remarks>
    [Fact]
    public void Parse_PressKeysStep_CompilesPressKeysOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "pressKeys", "automationId": "SampleTextBox", "keys": "Control+A" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var press = Assert.IsType<PressKeysOperation>(scenario.Operations[1]);
        Assert.Equal(ScenarioActions.PressKeys, press.Action);
        Assert.Equal("SampleTextBox", press.Target.AutomationId);
        Assert.Equal("Control+A", press.Keys);
    }

    /// <summary>
    /// Phase 5 actions compile with expected fields (optional scroll index).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with scrollIntoView / select / expand / collapse
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Matching operation types and field values
    /// </remarks>
    [Fact]
    public void Parse_Phase5Actions_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "scrollIntoView", "automationId": "SampleList", "index": 40 },
                { "action": "scrollIntoView", "automationId": "StatusText" },
                { "action": "select", "automationId": "SampleList", "index": 35 },
                { "action": "expand", "automationId": "SampleTreeRoot" },
                { "action": "collapse", "automationId": "SampleTreeRoot" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);

        var scrollIndexed = Assert.IsType<ScrollIntoViewOperation>(scenario.Operations[1]);
        Assert.Equal("SampleList", scrollIndexed.Target.AutomationId);
        Assert.Equal(40, scrollIndexed.Index);

        var scrollElement = Assert.IsType<ScrollIntoViewOperation>(scenario.Operations[2]);
        Assert.Equal("StatusText", scrollElement.Target.AutomationId);
        Assert.Null(scrollElement.Index);

        var select = Assert.IsType<SelectOperation>(scenario.Operations[3]);
        Assert.Equal("SampleList", select.Target.AutomationId);
        Assert.Equal(35, select.Index);

        var expand = Assert.IsType<ExpandOperation>(scenario.Operations[4]);
        Assert.Equal("SampleTreeRoot", expand.Target.AutomationId);

        var collapse = Assert.IsType<CollapseOperation>(scenario.Operations[5]);
        Assert.Equal("SampleTreeRoot", collapse.Target.AutomationId);
    }

    /// <summary>
    /// selectMany steps compile with automationId and indexes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with launch + selectMany
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Second operation is SelectManyOperation with matching fields
    /// </remarks>
    [Fact]
    public void Parse_SelectManyStep_CompilesSelectManyOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "selectMany", "automationId": "SampleMultiList", "indexes": [1, 3] }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var selectMany = Assert.IsType<SelectManyOperation>(scenario.Operations[1]);
        Assert.Equal(ScenarioActions.SelectMany, selectMany.Action);
        Assert.Equal("SampleMultiList", selectMany.Target.AutomationId);
        Assert.Equal(new[] { 1, 3 }, selectMany.Indexes);
    }

    /// <summary>
    /// selectMenu steps compile with automationId and path.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with launch + selectMenu
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Second operation is SelectMenuOperation with matching fields
    /// </remarks>
    [Fact]
    public void Parse_SelectMenuStep_CompilesSelectMenuOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                {
                  "action": "selectMenu",
                  "automationId": "SampleMenu",
                  "path": "SampleMenuFile/SampleMenuPing"
                }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var selectMenu = Assert.IsType<SelectMenuOperation>(scenario.Operations[1]);
        Assert.Equal(ScenarioActions.SelectMenu, selectMenu.Action);
        Assert.Equal("SampleMenu", selectMenu.Target.AutomationId);
        Assert.Equal("SampleMenuFile/SampleMenuPing", selectMenu.Path);
    }

    /// <summary>
    /// select with key and selectTree compile.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with select key + selectTree
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - SelectOperation.Key and SelectTreeOperation.Path match
    /// </remarks>
    [Fact]
    public void Parse_SelectKeyAndSelectTree_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "select", "automationId": "SampleList", "key": "Item 35" },
                {
                  "action": "selectTree",
                  "automationId": "SampleTree",
                  "path": "SampleTreeRoot/SampleTreeChildA"
                }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var select = Assert.IsType<SelectOperation>(scenario.Operations[1]);
        Assert.Equal("Item 35", select.Key);
        Assert.Null(select.Index);

        var selectTree = Assert.IsType<SelectTreeOperation>(scenario.Operations[2]);
        Assert.Equal("SampleTreeRoot/SampleTreeChildA", selectTree.Path);
    }

    /// <summary>
    /// Phase 28 DataGrid steps compile.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with selectCell / selectRow / clickColumnHeader / addRow / deleteSelectedRows
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Matching operation types and fields
    /// </remarks>
    [Fact]
    public void Parse_Phase28DataGridSteps_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                {
                  "action": "selectCell",
                  "automationId": "Grid",
                  "row": 1,
                  "columnKey": "Name"
                },
                {
                  "action": "selectRow",
                  "automationId": "Grid",
                  "columnKey": "Name",
                  "value": "P28-5"
                },
                {
                  "action": "clickColumnHeader",
                  "automationId": "Grid",
                  "columnKey": "Name"
                },
                { "action": "addRow", "automationId": "Grid" },
                { "action": "deleteSelectedRows", "automationId": "Grid" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var selectCell = Assert.IsType<SelectCellOperation>(scenario.Operations[1]);
        Assert.Equal(1, selectCell.Row);
        Assert.Equal("Name", selectCell.ColumnKey);

        var selectRow = Assert.IsType<SelectRowOperation>(scenario.Operations[2]);
        Assert.Equal("P28-5", selectRow.Value);

        Assert.IsType<ClickColumnHeaderOperation>(scenario.Operations[3]);
        Assert.IsType<AddRowOperation>(scenario.Operations[4]);
        Assert.IsType<DeleteSelectedRowsOperation>(scenario.Operations[5]);
    }

    /// <summary>
    /// expectSelected / expectExpanded compile with boolean fields.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with expectSelected and expectExpanded
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Matching operation types and bool values
    /// </remarks>
    [Fact]
    public void Parse_ExpectSelectedAndExpanded_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "expectSelected", "automationId": "ListItem-35", "selected": true },
                { "action": "expectExpanded", "automationId": "SampleTreeRoot", "expanded": false }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var selected = Assert.IsType<ExpectSelectedOperation>(scenario.Operations[1]);
        Assert.Equal("ListItem-35", selected.Target.AutomationId);
        Assert.True(selected.Selected);
        var expanded = Assert.IsType<ExpectExpandedOperation>(scenario.Operations[2]);
        Assert.Equal("SampleTreeRoot", expanded.Target.AutomationId);
        Assert.False(expanded.Expanded);
    }

    /// <summary>
    /// expectChecked compiles with boolean field.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with expectChecked
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - ExpectCheckedOperation with checked value
    /// </remarks>
    [Fact]
    public void Parse_ExpectChecked_CompileOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "expectChecked", "automationId": "SampleCheckBox", "checked": true }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var expectChecked = Assert.IsType<ExpectCheckedOperation>(scenario.Operations[1]);
        Assert.Equal("SampleCheckBox", expectChecked.Target.AutomationId);
        Assert.True(expectChecked.Checked);
    }

    /// <summary>
    /// expectFocused compiles with automationId only.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with expectFocused
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - ExpectFocusedOperation
    /// </remarks>
    [Fact]
    public void Parse_ExpectFocused_CompileOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "expectFocused", "automationId": "SamplePhase29aFocusB" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var expectFocused = Assert.IsType<ExpectFocusedOperation>(scenario.Operations[1]);
        Assert.Equal("SamplePhase29aFocusB", expectFocused.Target.AutomationId);
    }

    /// <summary>
    /// getCellText / setCellValue / expectCellText compile with row/column.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with cell actions
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Matching operation types and indices
    /// </remarks>
    [Fact]
    public void Parse_CellTextActions_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "getCellText", "automationId": "SampleGrid", "row": 1, "column": 0 },
                { "action": "setCellValue", "automationId": "SampleGrid", "row": 2, "column": 0, "value": "x" },
                { "action": "expectCellText", "automationId": "SampleGrid", "row": 2, "column": 0, "text": "x" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var get = Assert.IsType<GetCellTextOperation>(scenario.Operations[1]);
        Assert.Equal("SampleGrid", get.Target.AutomationId);
        Assert.Equal(1, get.Row);
        Assert.Equal(0, get.Column);
        Assert.Null(get.ColumnKey);
        var set = Assert.IsType<SetCellValueOperation>(scenario.Operations[2]);
        Assert.Equal(2, set.Row);
        Assert.Equal("x", set.Value);
        var expect = Assert.IsType<ExpectCellTextOperation>(scenario.Operations[3]);
        Assert.Equal("x", expect.Text);
    }

    /// <summary>
    /// Cell actions compile with columnKey instead of column.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with columnKey cell actions
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Matching operations with Column null and ColumnKey set
    /// </remarks>
    [Fact]
    public void Parse_CellTextActions_WithColumnKey_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "getCellText", "automationId": "SampleGrid", "row": 1, "columnKey": "Name" },
                { "action": "setCellValue", "automationId": "SampleGrid", "row": 2, "columnKey": "Active", "value": "True" },
                { "action": "expectCellText", "automationId": "SampleGrid", "row": 2, "columnKey": "Active", "text": "True" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var get = Assert.IsType<GetCellTextOperation>(scenario.Operations[1]);
        Assert.Null(get.Column);
        Assert.Equal("Name", get.ColumnKey);
        var set = Assert.IsType<SetCellValueOperation>(scenario.Operations[2]);
        Assert.Null(set.Column);
        Assert.Equal("Active", set.ColumnKey);
        Assert.Equal("True", set.Value);
        var expect = Assert.IsType<ExpectCellTextOperation>(scenario.Operations[3]);
        Assert.Equal("Active", expect.ColumnKey);
        Assert.Equal("True", expect.Text);
    }

    /// <summary>
    /// armOpenFile / armOpenFileCancel / invokeOpeningWindow waitForNewWindow compile.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with OpenFile arm actions
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Matching operation types
    /// </remarks>
    [Fact]
    public void Parse_OpenFileArmActions_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "armOpenFile", "path": "C:\\a.txt" },
                { "action": "armOpenFileCancel" },
                { "action": "invokeOpeningWindow", "automationId": "OpenFileButton", "waitForNewWindow": false }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var arm = Assert.IsType<ArmOpenFileOperation>(scenario.Operations[1]);
        Assert.Equal(@"C:\a.txt", arm.Path);
        Assert.IsType<ArmOpenFileCancelOperation>(scenario.Operations[2]);
        var invoke = Assert.IsType<InvokeOpeningWindowOperation>(scenario.Operations[3]);
        Assert.False(invoke.WaitForNewWindow);
    }

    /// <summary>
    /// armSaveFile / armSaveFileCancel compile.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with SaveFile arm actions
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Matching operation types
    /// </remarks>
    [Fact]
    public void Parse_SaveFileArmActions_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "armSaveFile", "path": "C:\\b.txt" },
                { "action": "armSaveFileCancel" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var arm = Assert.IsType<ArmSaveFileOperation>(scenario.Operations[1]);
        Assert.Equal(@"C:\b.txt", arm.Path);
        Assert.IsType<ArmSaveFileCancelOperation>(scenario.Operations[2]);
    }

    /// <summary>
    /// armOpenFolder / armOpenFolderCancel compile.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with OpenFolder arm actions
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Matching operation types
    /// </remarks>
    [Fact]
    public void Parse_OpenFolderArmActions_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "armOpenFolder", "path": "C:\\folder" },
                { "action": "armOpenFolderCancel" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var arm = Assert.IsType<ArmOpenFolderOperation>(scenario.Operations[1]);
        Assert.Equal(@"C:\folder", arm.Path);
        Assert.IsType<ArmOpenFolderCancelOperation>(scenario.Operations[2]);
    }

    /// <summary>
    /// armMessageBox compiles.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal JSON with armMessageBox
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - ArmMessageBoxOperation with result Yes
    /// </remarks>
    [Fact]
    public void Parse_MessageBoxArmAction_CompileOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "armMessageBox", "result": "Yes" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var arm = Assert.IsType<ArmMessageBoxOperation>(scenario.Operations[1]);
        Assert.Equal("Yes", arm.Result);
    }

    /// <summary>
    /// Window actions compile to typed operations.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON with listWindows / waitForWindow / invokeOpeningWindow / switchWindow
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Matching operation types and field values
    /// </remarks>
    [Fact]
    public void Parse_WindowActions_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "listWindows" },
                { "action": "waitForWindow", "automationId": "ChildWindow", "switchTo": true },
                { "action": "invokeOpeningWindow", "automationId": "OpenModalWindowButton" },
                { "action": "switchWindow", "windowId": 2 }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        Assert.IsType<ListWindowsOperation>(scenario.Operations[1]);
        var wait = Assert.IsType<WaitForWindowOperation>(scenario.Operations[2]);
        Assert.Equal("ChildWindow", wait.AutomationId);
        Assert.True(wait.SwitchTo);
        var opening = Assert.IsType<InvokeOpeningWindowOperation>(scenario.Operations[3]);
        Assert.Equal("OpenModalWindowButton", opening.Target.AutomationId);
        var switchOp = Assert.IsType<SwitchWindowOperation>(scenario.Operations[4]);
        Assert.Equal(2, switchOp.WindowId);
    }

    /// <summary>
    /// Unknown action fails with action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON with action "nope"
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - GraftException action.failed mentioning unknown action
    /// </remarks>
    [Fact]
    public void Parse_UnknownAction_ThrowsActionFailed()
    {
        const string json = """
            {
              "v": 1,
              "steps": [ { "action": "nope", "automationId": "x" } ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("unknown action", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// expectNameContains rejects an empty substring.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON with expectNameContains and substring ""
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - GraftException action.failed mentioning non-empty substring
    /// </remarks>
    [Fact]
    public void Parse_ExpectNameContains_EmptySubstring_Throws()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                {
                  "action": "expectNameContains",
                  "automationId": "Status",
                  "substring": ""
                }
              ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("substring", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("non-empty", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A nested target compiles to the public selector fields.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON invoke step with target name and controlType
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - InvokeOperation.Target has that name and control type
    /// </remarks>
    [Fact]
    public void Parse_InvokeTarget_CompilesSelector()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "invoke", "target": { "name": "SampleClickMe", "controlType": "Button", "nth": 0 } }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var invoke = Assert.IsType<InvokeOperation>(scenario.Operations[0]);
        Assert.Equal("SampleClickMe", invoke.Target.Name);
        Assert.Equal("Button", invoke.Target.ControlType);
        Assert.Equal(0, invoke.Target.Nth);
    }

    /// <summary>
    /// The same side rejects both the short form and the target object.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON invoke step that sets automationId and target
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - GraftException action.failed mentioning both properties
    /// </remarks>
    [Fact]
    public void Parse_Invoke_BothForms_Throws()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "invoke", "automationId": "SampleButton", "target": { "name": "SampleClickMe" } }
              ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("both", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A required element step rejects a missing target.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON invoke step with only action
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - GraftException action.failed requiring automationId or target
    /// </remarks>
    [Fact]
    public void Parse_Invoke_NeitherForm_Throws()
    {
        const string json = """
            {
              "v": 1,
              "steps": [ { "action": "invoke" } ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("automationId", ex.Message, StringComparison.Ordinal);
        Assert.Contains("target", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A target with no string criterion is rejected.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON invoke step whose target sets only nth
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - GraftException action.failed requiring a string criterion
    /// </remarks>
    [Fact]
    public void Parse_Invoke_NthOnlyTarget_Throws()
    {
        const string json = """
            {
              "v": 1,
              "steps": [ { "action": "invoke", "target": { "nth": 0 } } ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("nearAutomationId", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Drag sides may mix the short form and the object.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - One drag uses automationId with to, and one uses target with toAutomationId
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - Each side keeps the form that was set
    /// </remarks>
    [Fact]
    public void Parse_Drag_MixedSides_Compile()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "drag", "automationId": "Source", "to": { "name": "Drop" } },
                { "action": "drag", "target": { "name": "Source" }, "toAutomationId": "DropTarget" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var first = Assert.IsType<DragOperation>(scenario.Operations[0]);
        Assert.Equal("Source", first.Target.AutomationId);
        Assert.NotNull(first.To);
        Assert.Equal("Drop", first.To.Name);
        var second = Assert.IsType<DragOperation>(scenario.Operations[1]);
        Assert.Equal("Source", second.Target.Name);
        Assert.NotNull(second.To);
        Assert.Equal("DropTarget", second.To.AutomationId);
    }

    /// <summary>
    /// A drag destination rejects both toAutomationId and to.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - JSON drag step that sets both destination forms
    ///
    /// Steps:
    /// - ScenarioJson.Parse
    ///
    /// Expected:
    /// - GraftException action.failed mentioning both properties
    /// </remarks>
    [Fact]
    public void Parse_Drag_BothDestinationForms_Throws()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "drag", "automationId": "Source", "toAutomationId": "Drop", "to": { "name": "Drop" } }
              ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("both", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Non-integer or out-of-range scenario versions throw GraftException instead of raw JSON errors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON with version values 1.5 and 999999999999
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed mentioning integer property 'v'
    /// </remarks>
    [Theory]
    [InlineData("1.5")]
    [InlineData("999999999999")]
    public void Parse_NonIntegerOrOverflowVersion_ThrowsGraftException(string versionLiteral)
    {
        var json = $$"""
            {
              "v": {{versionLiteral}},
              "steps": [
                { "action": "invoke", "automationId": "SampleButton" }
              ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("'v'", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// select rejects negative and non-integer index values at parse time.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON select steps with index values -1, 1.5, and "bad"
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed mentioning select.index
    /// </remarks>
    [Theory]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("\"bad\"")]
    public void Parse_SelectInvalidIndex_ThrowsGraftException(string indexLiteral)
    {
        var json = $$"""
            {
              "v": 1,
              "steps": [
                { "action": "select", "automationId": "List", "index": {{indexLiteral}} }
              ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("select.index", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// scrollIntoView and selectMany reject negative indices at parse time.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON scrollIntoView with index -1 and selectMany with indexes [0, -2]
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed for both payloads
    /// </remarks>
    [Theory]
    [InlineData("""{ "action": "scrollIntoView", "automationId": "List", "index": -1 }""")]
    [InlineData("""{ "action": "selectMany", "automationId": "List", "indexes": [0, -2] }""")]
    public void Parse_NegativeListIndexes_ThrowsGraftException(string stepJson)
    {
        var json = $$"""
            {
              "v": 1,
              "steps": [
                {{stepJson}}
              ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// expectNameMatches rejects malformed regular expressions at parse time.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON expectNameMatches step with an unclosed group pattern "["
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed mentioning invalid regex pattern
    /// </remarks>
    [Fact]
    public void Parse_ExpectNameMatchesInvalidRegex_ThrowsGraftException()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "expectNameMatches", "automationId": "StatusText", "pattern": "[" }
              ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("invalid regex", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// CompileSelect checks property presence before parsing so malformed or conflicting index/key properties always throw.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON select steps with malformed index+key, index+malformed key, empty/null key, and both valid properties
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each step JSON
    ///
    /// Expected:
    /// - Every case throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{"action":"select","automationId":"cb","index":"bad","key":"Item1"}""")]
    [InlineData("""{"action":"select","automationId":"cb","index":0,"key":123}""")]
    [InlineData("""{"action":"select","automationId":"cb","index":0,"key":""}""")]
    [InlineData("""{"action":"select","automationId":"cb","key":null}""")]
    [InlineData("""{"action":"select","automationId":"cb","key":"   "}""")]
    [InlineData("""{"action":"select","automationId":"cb","key":123}""")]
    [InlineData("""{"action":"select","automationId":"cb","index":0,"key":"Item1"}""")]
    public void Parse_Select_MalformedOrConflictingIndexAndKey_Throws(string stepJson)
    {
        var json = $$"""
            {
              "v": 1,
              "steps": [
                {{stepJson}}
              ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// All five human-paced mouse scenario actions compile into their typed operations with Q145 target/to support.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid JSON scenario containing moveHuman, clickHuman, doubleClickHuman, dragHuman, and wheelHuman steps
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - Each step compiles to its matching operation record with preserved numeric, easing, button, and selector values
    /// </remarks>
    [Fact]
    public void Parse_HumanMouseActions_CompileTypedOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "moveHuman", "target": { "name": "HoverTarget" }, "durationMs": 200, "offsetX": 2.5, "offsetY": -1, "steps": 8, "easing": "linear", "curvature": 0.1 },
                { "action": "clickHuman", "automationId": "Btn", "durationMs": 150, "button": "right", "pressMs": 60 },
                { "action": "doubleClickHuman", "automationId": "Item", "durationMs": 120, "pressMs": 40, "intervalMs": 90 },
                { "action": "dragHuman", "target": { "automationId": "Src" }, "to": { "automationId": "Dst" }, "durationMs": 300, "moveDurationMs": 100, "holdMs": 25 },
                { "action": "wheelHuman", "automationId": "List", "delta": -360, "steps": 3, "intervalMs": 30, "moveDurationMs": 50 }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var move = Assert.IsType<MoveHumanOperation>(scenario.Operations[1]);
        Assert.Equal("HoverTarget", move.Target.Name);
        Assert.Equal(200, move.DurationMs);
        Assert.Equal(2.5, move.OffsetX);
        Assert.Equal(-1, move.OffsetY);
        Assert.Equal(8, move.Steps);
        Assert.Equal("linear", move.Easing);
        Assert.Equal(0.1, move.Curvature);

        var click = Assert.IsType<ClickHumanOperation>(scenario.Operations[2]);
        Assert.Equal("right", click.Button);
        Assert.Equal(60, click.PressMs);

        var dbl = Assert.IsType<DoubleClickHumanOperation>(scenario.Operations[3]);
        Assert.Equal(40, dbl.PressMs);
        Assert.Equal(90, dbl.IntervalMs);

        var drag = Assert.IsType<DragHumanOperation>(scenario.Operations[4]);
        Assert.Equal("Src", drag.Target.AutomationId);
        Assert.NotNull(drag.To);
        Assert.Equal("Dst", drag.To.AutomationId);
        Assert.Equal(100, drag.MoveDurationMs);
        Assert.Equal(25, drag.HoldMs);

        var wheel = Assert.IsType<WheelHumanOperation>(scenario.Operations[5]);
        Assert.Equal(-360, wheel.Delta);
        Assert.Equal(3, wheel.Steps);
        Assert.Equal(30, wheel.IntervalMs);
        Assert.Equal(50, wheel.MoveDurationMs);
    }

    /// <summary>
    /// ScenarioJson rejects invalid human-mouse durations, steps, easing, button, curvature, and offsets.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid JSON steps for moveHuman, clickHuman, doubleClickHuman, dragHuman, and wheelHuman
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Every invalid payload throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{ "action": "moveHuman", "automationId": "A", "durationMs": -1 }""")]
    [InlineData("""{ "action": "moveHuman", "automationId": "A", "durationMs": 10, "steps": 0 }""")]
    [InlineData("""{ "action": "moveHuman", "automationId": "A", "durationMs": 10, "easing": "bounce" }""")]
    [InlineData("""{ "action": "moveHuman", "automationId": "A", "durationMs": 10, "curvature": "nan" }""")]
    [InlineData("""{ "action": "moveHuman", "automationId": "A", "durationMs": 10, "offsetX": 1e309 }""")]
    [InlineData("""{ "action": "moveHuman", "automationId": "A", "durationMs": 10, "offsetY": 1e309 }""")]
    [InlineData("""{ "action": "clickHuman", "automationId": "A", "durationMs": 10, "button": "xbutton1" }""")]
    [InlineData("""{ "action": "clickHuman", "automationId": "A", "durationMs": 10, "pressMs": -5 }""")]
    [InlineData("""{ "action": "doubleClickHuman", "automationId": "A", "durationMs": 10, "intervalMs": -1 }""")]
    [InlineData("""{ "action": "doubleClickHuman", "automationId": "A", "durationMs": 10, "pressMs": -1 }""")]
    [InlineData("""{ "action": "drag", "automationId": "A", "button": "xbutton1" }""")]
    [InlineData("""{ "action": "drag", "automationId": "A", "origin": "bottomRight" }""")]
    [InlineData("""{ "action": "drag", "automationId": "A", "modifiers": "Control" }""")]
    [InlineData("""{ "action": "drag", "automationId": "A", "modifiers": [123] }""")]
    [InlineData("""{ "action": "drag", "automationId": "A", "modifiers": ["Win"] }""")]
    [InlineData("""{ "action": "drag", "automationId": "A", "modifiers": ["Ctrl", "Control"] }""")]
    [InlineData("""{ "action": "drag", "automationId": "A", "origin": "topLeft", "fromOffsetX": 10 }""")]
    [InlineData("""{ "action": "drag", "automationId": "A", "origin": "topLeft", "fromOffsetX": -1, "fromOffsetY": 5 }""")]
    [InlineData("""{ "action": "drag", "automationId": "A", "origin": "ratio", "toOffsetY": 0.5 }""")]
    [InlineData("""{ "action": "drag", "automationId": "A", "origin": "ratio", "fromOffsetX": 1.1, "fromOffsetY": 0.5 }""")]
    [InlineData("""{ "action": "drag", "automationId": "A", "fromOffsetX": 1e309 }""")]
    [InlineData("""{ "action": "dragHuman", "automationId": "A", "toAutomationId": "B", "durationMs": -1 }""")]
    [InlineData("""{ "action": "dragHuman", "automationId": "A", "toAutomationId": "B", "durationMs": 10, "moveDurationMs": -1 }""")]
    [InlineData("""{ "action": "dragHuman", "automationId": "A", "toAutomationId": "B", "durationMs": 10, "holdMs": -1 }""")]
    [InlineData("""{ "action": "dragHuman", "automationId": "A", "durationMs": 10, "button": "xbutton1" }""")]
    [InlineData("""{ "action": "dragHuman", "automationId": "A", "durationMs": 10, "origin": "ratio", "fromOffsetX": -0.1, "fromOffsetY": 0.5 }""")]
    [InlineData("""{ "action": "dragHuman", "automationId": "A", "durationMs": 10, "modifiers": ["Shift", "shift"] }""")]
    [InlineData("""{ "action": "wheelHuman", "automationId": "A", "delta": 120, "steps": 0, "intervalMs": 10 }""")]
    [InlineData("""{ "action": "wheelHuman", "automationId": "A", "delta": 120, "steps": 2, "intervalMs": -1 }""")]
    [InlineData("""{ "action": "wheelHuman", "automationId": "A", "delta": 120, "steps": 2, "intervalMs": 10, "moveDurationMs": -1 }""")]
    public void Parse_HumanMouseInvalidOptions_ThrowsActionFailed(string stepJson)
    {
        var json = $$"""{ "v": 1, "steps": [ { "action": "launch", "appPath": "App.csproj" }, {{stepJson}} ] }""";
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// ScenarioJson compiles same-element drag, extended drag/dragHuman options, and middle-button clickHuman.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid Scenario JSON with same-element ratio drag (middle button + Ctrl/Alt), same-element topLeft dragHuman (right button + Shift), and middle-button clickHuman
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - Same-element DragOperation has To == null, normalized modifiers ["Control", "Alt"], button "middle", origin "ratio", and coordinates
    /// - DragHumanOperation has To == null, button "right", modifiers ["Shift"], origin "topLeft", and coordinates
    /// - ClickHumanOperation preserves button "middle"
    /// </remarks>
    [Fact]
    public void Parse_ExtendedDragAndMiddleClickHuman_Compile()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                {
                  "action": "drag",
                  "automationId": "Canvas",
                  "button": "middle",
                  "modifiers": ["Ctrl", "alt"],
                  "origin": "ratio",
                  "fromOffsetX": 0.1,
                  "fromOffsetY": 0.2,
                  "toOffsetX": 0.9,
                  "toOffsetY": 0.8
                },
                {
                  "action": "dragHuman",
                  "automationId": "Canvas",
                  "durationMs": 150,
                  "button": "right",
                  "modifiers": ["Shift"],
                  "origin": "topLeft",
                  "fromOffsetX": 10,
                  "fromOffsetY": 20,
                  "toOffsetX": 110,
                  "toOffsetY": 80
                },
                {
                  "action": "clickHuman",
                  "automationId": "Tab",
                  "durationMs": 40,
                  "button": "middle"
                }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var drag = Assert.IsType<DragOperation>(scenario.Operations[0]);
        Assert.Equal("Canvas", drag.Target.AutomationId);
        Assert.Null(drag.To);
        Assert.Equal(MouseButtons.Middle, drag.Button);
        Assert.Equal(["Control", "Alt"], drag.Modifiers);
        Assert.Equal(DragPointOrigins.Ratio, drag.Origin);
        Assert.Equal(0.1, drag.FromOffsetX);
        Assert.Equal(0.8, drag.ToOffsetY);

        var dragHuman = Assert.IsType<DragHumanOperation>(scenario.Operations[1]);
        Assert.Equal("Canvas", dragHuman.Target.AutomationId);
        Assert.Null(dragHuman.To);
        Assert.Equal(MouseButtons.Right, dragHuman.Button);
        Assert.Equal(["Shift"], dragHuman.Modifiers);
        Assert.Equal(DragPointOrigins.TopLeft, dragHuman.Origin);
        Assert.Equal(10, dragHuman.FromOffsetX);
        Assert.Equal(80, dragHuman.ToOffsetY);

        var click = Assert.IsType<ClickHumanOperation>(scenario.Operations[2]);
        Assert.Equal(MouseButtons.Middle, click.Button);
    }

    /// <summary>
    /// waitForStable scenario action compiles with optional stability and occlusion settings.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid JSON scenario containing a waitForStable step with target selector and options
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - Operation compiles to WaitForStableOperation with matching fields
    /// </remarks>
    [Fact]
    public void Parse_WaitForStable_CompilesOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                {
                  "action": "waitForStable",
                  "target": { "automationId": "Submit" },
                  "stableFrames": 4,
                  "frameIntervalMs": 20,
                  "timeoutMs": 3000,
                  "checkOcclusion": true,
                  "tolerance": 0.25
                }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var op = Assert.IsType<WaitForStableOperation>(scenario.Operations[1]);
        Assert.Equal("Submit", op.Target.AutomationId);
        Assert.Equal(4, op.StableFrames);
        Assert.Equal(20, op.FrameIntervalMs);
        Assert.Equal(3000, op.TimeoutMs);
        Assert.True(op.CheckOcclusion);
        Assert.Equal(0.25, op.Tolerance);
    }

    /// <summary>
    /// Invalid waitForStable scenario step properties throw GraftException with code action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON containing waitForStable with invalid stableFrames, frameIntervalMs, timeoutMs, tolerance, or checkOcclusion
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each invalid step payload
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{ "action": "waitForStable", "automationId": "Submit", "stableFrames": 1 }""")]
    [InlineData("""{ "action": "waitForStable", "automationId": "Submit", "frameIntervalMs": -1 }""")]
    [InlineData("""{ "action": "waitForStable", "automationId": "Submit", "timeoutMs": 0 }""")]
    [InlineData("""{ "action": "waitForStable", "automationId": "Submit", "tolerance": -0.1 }""")]
    [InlineData("""{ "action": "waitForStable", "automationId": "Submit", "checkOcclusion": "yes" }""")]
    public void Parse_WaitForStable_InvalidOptions_ThrowsGraftException(string stepJson)
    {
        var json = $$"""{ "v": 1, "steps": [ {{stepJson}} ] }""";

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// expectCount steps compile with automationId or nested target and a non-negative integer count.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid JSON with expectCount using automationId and expectCount using target
    /// - Invalid JSONs with negative count and missing count
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each document
    ///
    /// Expected:
    /// - Valid steps compile to ExpectCountOperation with expected selector and count
    /// - Invalid steps throw GraftException with code action.failed
    /// </remarks>
    [Fact]
    public void Parse_ExpectCount_CompilesAndValidatesCount()
    {
        const string validJson = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "expectCount", "automationId": "TodoRow", "count": 0 },
                { "action": "expectCount", "target": { "controlType": "ListBoxItem", "nearAutomationId": "TodoList" }, "count": 3 }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(validJson);
        var zero = Assert.IsType<ExpectCountOperation>(scenario.Operations[1]);
        Assert.Equal("TodoRow", zero.Target.AutomationId);
        Assert.Equal(0, zero.Count);

        var nested = Assert.IsType<ExpectCountOperation>(scenario.Operations[2]);
        Assert.Equal("ListBoxItem", nested.Target.ControlType);
        Assert.Equal("TodoList", nested.Target.NearAutomationId);
        Assert.Equal(3, nested.Count);

        const string negativeJson = """{ "v": 1, "steps": [ { "action": "expectCount", "automationId": "Row", "count": -1 } ] }""";
        var negEx = Assert.Throws<GraftException>(() => ScenarioJson.Parse(negativeJson));
        Assert.Equal(GraftErrorCodes.ActionFailed, negEx.Code);

        const string missingJson = """{ "v": 1, "steps": [ { "action": "expectCount", "automationId": "Row" } ] }""";
        var missingEx = Assert.Throws<GraftException>(() => ScenarioJson.Parse(missingJson));
        Assert.Equal(GraftErrorCodes.ActionFailed, missingEx.Code);
    }

    /// <summary>
    /// armOpenFile accepts a non-empty paths array for multiselect dialogs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON armOpenFile step with paths containing two file paths
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - ArmOpenFileOperation sets Path to the first element and Paths to both elements
    /// </remarks>
    [Fact]
    public void Parse_ArmOpenFileWithPaths_CompilesMultiselectOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "armOpenFile", "paths": ["C:\\a.txt", "C:\\b.txt"] }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var arm = Assert.IsType<ArmOpenFileOperation>(Assert.Single(scenario.Operations));
        Assert.Equal(@"C:\a.txt", arm.Path);
        Assert.Equal([@"C:\a.txt", @"C:\b.txt"], arm.Paths);
    }

    /// <summary>
    /// armOpenFile rejects invalid paths arrays, missing path/paths, and conflicting path plus paths.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON armOpenFile steps with empty paths, blank/non-string path entries, neither field, or both path and paths
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Every case throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{"action":"armOpenFile"}""")]
    [InlineData("""{"action":"armOpenFile","path":"C:\\a.txt","paths":["C:\\b.txt"]}""")]
    [InlineData("""{"action":"armOpenFile","path":123,"paths":["C:\\b.txt"]}""")]
    [InlineData("""{"action":"armOpenFile","paths":[]}""")]
    [InlineData("""{"action":"armOpenFile","paths":["C:\\a.txt","   "]}""")]
    [InlineData("""{"action":"armOpenFile","paths":[42]}""")]
    [InlineData("""{"action":"armOpenFile","paths":"C:\\a.txt"}""")]
    public void Parse_ArmOpenFileInvalidOrConflictingPaths_ThrowsGraftException(string stepJson)
    {
        var json = $$"""{ "v": 1, "steps": [ {{stepJson}} ] }""";
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// Non-numeric JSON values for wheel, wheelHuman, and typeHuman integer fields throw GraftException instead of InvalidOperationException.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON steps passing null, boolean, string, array, or object values to wheel.delta, wheelHuman.delta, wheelHuman.steps, and typeHuman.delayMs
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Every case throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{"action":"wheel","automationId":"List","delta":null}""")]
    [InlineData("""{"action":"wheel","automationId":"List","delta":"120"}""")]
    [InlineData("""{"action":"wheel","automationId":"List","delta":true}""")]
    [InlineData("""{"action":"wheel","automationId":"List","delta":[]}""")]
    [InlineData("""{"action":"wheel","automationId":"List","delta":{}}""")]
    [InlineData("""{"action":"wheelHuman","automationId":"List","delta":"-120","steps":2,"intervalMs":10}""")]
    [InlineData("""{"action":"wheelHuman","automationId":"List","delta":null,"steps":2,"intervalMs":10}""")]
    [InlineData("""{"action":"wheelHuman","automationId":"List","delta":-120,"steps":"2","intervalMs":10}""")]
    [InlineData("""{"action":"wheelHuman","automationId":"List","delta":-120,"steps":false,"intervalMs":10}""")]
    [InlineData("""{"action":"typeHuman","automationId":"Box","text":"hi","delayMs":null}""")]
    [InlineData("""{"action":"typeHuman","automationId":"Box","text":"hi","delayMs":"10"}""")]
    [InlineData("""{"action":"typeHuman","automationId":"Box","text":"hi","delayMs":true}""")]
    [InlineData("""{"action":"typeHuman","automationId":"Box","text":"hi","delayMs":[]}""")]
    [InlineData("""{"action":"typeHuman","automationId":"Box","text":"hi","delayMs":{}}""")]
    public void Parse_NonNumericIntegerProperties_ThrowsGraftException(string stepJson)
    {
        var json = $$"""{ "v": 1, "steps": [ {{stepJson}} ] }""";
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// All cell actions reject column paired with empty, whitespace, or malformed columnKey and malformed column paired with columnKey.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON steps for getCellText, setCellValue, selectCell, and expectCellText with conflicting or blank column/columnKey pairs
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Every case throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{"action":"getCellText","automationId":"Grid","row":0,"column":0,"columnKey":""}""")]
    [InlineData("""{"action":"getCellText","automationId":"Grid","row":0,"column":0,"columnKey":"   "}""")]
    [InlineData("""{"action":"getCellText","automationId":"Grid","row":0,"column":"bad","columnKey":"Name"}""")]
    [InlineData("""{"action":"setCellValue","automationId":"Grid","row":0,"value":"x","column":0,"columnKey":""}""")]
    [InlineData("""{"action":"setCellValue","automationId":"Grid","row":0,"value":"x","column":0,"columnKey":"   "}""")]
    [InlineData("""{"action":"selectCell","automationId":"Grid","row":0,"column":0,"columnKey":""}""")]
    [InlineData("""{"action":"selectCell","automationId":"Grid","row":0,"column":0,"columnKey":"   "}""")]
    [InlineData("""{"action":"expectCellText","automationId":"Grid","row":0,"text":"x","column":0,"columnKey":""}""")]
    [InlineData("""{"action":"expectCellText","automationId":"Grid","row":0,"text":"x","column":0,"columnKey":"   "}""")]
    [InlineData("""{"action":"expectCellText","automationId":"Grid","row":0,"columnKey":"   ","text":"x"}""")]
    public void Parse_CellActionsConflictingOrBlankColumnAndColumnKey_ThrowsGraftException(string stepJson)
    {
        var json = $$"""{ "v": 1, "steps": [ {{stepJson}} ] }""";
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// clickAt rejects overflowing non-finite offsets at parse time.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON clickAt steps with 1e309 or -1e309 for offsetX or offsetY
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("1e309", "0")]
    [InlineData("-1e309", "0")]
    [InlineData("0", "1e309")]
    [InlineData("0", "-1e309")]
    public void Parse_ClickAtNonFiniteOffsets_ThrowsGraftException(string offsetX, string offsetY)
    {
        var json = $$"""{ "v": 1, "steps": [ { "action": "clickAt", "automationId": "Btn", "offsetX": {{offsetX}}, "offsetY": {{offsetY}} } ] }""";
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// highlight and clearHighlight scenario actions compile into their typed operations.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid JSON scenario containing highlight and clearHighlight steps
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - highlight compiles to HighlightOperation with preserved fields and clearHighlight compiles to ClearHighlightOperation
    /// </remarks>
    [Fact]
    public void Parse_HighlightAndClearHighlight_CompileOperations()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "highlight", "target": { "automationId": "SaveBtn" }, "durationMs": 500, "label": "Save", "color": "#FF3B30" },
                { "action": "clearHighlight" }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var highlight = Assert.IsType<HighlightOperation>(scenario.Operations[1]);
        Assert.Equal("SaveBtn", highlight.Target.AutomationId);
        Assert.Equal(500, highlight.DurationMs);
        Assert.Equal("Save", highlight.Label);
        Assert.Equal("#FF3B30", highlight.Color);
        Assert.IsType<ClearHighlightOperation>(scenario.Operations[2]);
    }

    /// <summary>
    /// dropFiles scenario action compiles with target selector and non-empty paths array.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid JSON scenario containing a dropFiles step with two paths
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - Compiles to DropFilesOperation with matching target and paths
    /// </remarks>
    [Fact]
    public void Parse_DropFiles_CompilesOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": "App.csproj" },
                { "action": "dropFiles", "target": { "automationId": "DropZone" }, "paths": ["a.txt", "b.txt"] }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(json);
        var drop = Assert.IsType<DropFilesOperation>(scenario.Operations[1]);
        Assert.Equal("DropZone", drop.Target.AutomationId);
        Assert.Equal(["a.txt", "b.txt"], drop.Paths);
    }

    /// <summary>
    /// setValue, sendKeys, typeHuman, and setCellValue accept optional boolean redact and reject non-boolean values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid Scenario JSON with redact=true and omitted redact on all four text-input operations
    /// - Invalid Scenario JSON with string "true" for redact on each operation
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for the valid and invalid payloads
    ///
    /// Expected:
    /// - Valid operations set Redact=true when specified and default to false when omitted
    /// - Invalid non-boolean redact values throw GraftException with code action.failed
    /// </remarks>
    [Fact]
    public void Parse_TextInputAndCellRedactFlag_CompilesAndValidatesBoolean()
    {
        const string validJson = """
            {
              "v": 1,
              "steps": [
                { "action": "setValue", "automationId": "Box", "value": "s1", "redact": true },
                { "action": "setValue", "automationId": "Box", "value": "p1" },
                { "action": "sendKeys", "automationId": "Box", "text": "s2", "redact": true },
                { "action": "typeHuman", "automationId": "Box", "text": "s3", "delayMs": 0, "redact": true },
                { "action": "setCellValue", "automationId": "Grid", "row": 0, "column": 1, "value": "s4", "redact": true }
              ]
            }
            """;

        var scenario = ScenarioJson.Parse(validJson);
        Assert.True(Assert.IsType<SetValueOperation>(scenario.Operations[0]).Redact);
        Assert.False(Assert.IsType<SetValueOperation>(scenario.Operations[1]).Redact);
        Assert.True(Assert.IsType<SendKeysOperation>(scenario.Operations[2]).Redact);
        Assert.True(Assert.IsType<TypeHumanOperation>(scenario.Operations[3]).Redact);
        Assert.True(Assert.IsType<SetCellValueOperation>(scenario.Operations[4]).Redact);

        string[] invalidSteps =
        [
            """{"action":"setValue","automationId":"Box","value":"x","redact":"true"}""",
            """{"action":"sendKeys","automationId":"Box","text":"x","redact":1}""",
            """{"action":"typeHuman","automationId":"Box","text":"x","delayMs":0,"redact":null}""",
            """{"action":"setCellValue","automationId":"Grid","row":0,"column":0,"value":"x","redact":"yes"}""",
        ];

        foreach (var step in invalidSteps)
        {
            var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse($$"""{ "v": 1, "steps": [ {{step}} ] }"""));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
    }
}
