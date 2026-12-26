using System.Reflection;
using Graft.Core;
using Graft.Core.Selectors;
using Graft.Instrumentation.Wpf;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Guide.Tests.Snippets;

/// <summary>
/// Compiled C# snippets embedded in the first five How-to guides.
/// </summary>
internal static class HowToPart1Snippets
{
    /// <summary>
    /// Startup and shutdown agent guard snippets for <c>configure-msbuild-and-keep-production-clean.md</c>.
    /// </summary>
    public static void ConfigureStartupAndShutdown()
    {
        // <snippet:startup-hook>
#if GRAFT_TEST
        Graft.Instrumentation.Wpf.WpfGraft.Use();
        Graft.Instrumentation.Agent.Start();
#endif

        // </snippet:startup-hook>

        // <snippet:shutdown-hook>
#if GRAFT_TEST
        Graft.Instrumentation.Agent.Stop();
#endif

        // </snippet:shutdown-hook>
    }

    /// <summary>
    /// Selector, traversal, filter, collection, and timeout snippets for <c>select-and-filter-elements.md</c>.
    /// </summary>
    /// <param name="app">Active session for the app under test.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task SelectAndFilterElementsAsync(GraftSession app)
    {
        // <snippet:basic-selectors>
        var submit = app.GetByAutomationId("SubmitButton");
        var save = app.GetByName("Save");
        var buttons = app.GetByControlType("Button");

        var dialogSave = app.GetBy(
            new Selector
            {
                ControlType = "Button",
                Name = "Save",
                NearAutomationId = "ExportDialog",
            }
        );

        await submit.InvokeAsync();
        await save.InvokeAsync();
        _ = await buttons.CountAsync();
        await dialogSave.InvokeAsync();

        // </snippet:basic-selectors>

        // <snippet:relative-traversal>
        var rowLabel = app.GetByAutomationId("UserRow").ChildByAutomationId("DisplayName");
        var nestedBadge = app.GetByAutomationId("Sidebar").Descendant(Selector.ByControlType("TextBlock"));
        var rowAction = app.GetByAutomationId("RowStatus").SiblingByAutomationId("DeleteButton");
        var firstItem = app.GetByControlType("ListBoxItem").First();
        var lastItem = app.GetByControlType("ListBoxItem").Last();
        var thirdItem = app.GetByControlType("ListBoxItem").Nth(2);

        // </snippet:relative-traversal>
        _ = (rowLabel, nestedBadge, rowAction, firstItem, lastItem, thirdItem);

        // <snippet:filter-elements>
        var activeRow = app.GetByControlType("ListBoxItem").HasText("Active").First();
        var editableCard = app.GetByControlType("GroupBox").Has(Selector.ByAutomationId("EditButton"));
        var targetCard = app.GetByControlType("GroupBox").Filter(has: Selector.ByAutomationId("EditButton"), hasText: "Billing");

        // </snippet:filter-elements>
        _ = (activeRow, editableCard, targetCard);

        // <snippet:selector-object-filter>
        var cardSelector = Selector.ByControlType("GroupBox").Filter(has: Selector.ByAutomationId("SaveButton"), hasText: "Profile");
        var headerSelector = new Selector { ControlType = "GroupBox", Child = Selector.ByAutomationId("Header") };

        // </snippet:selector-object-filter>
        _ = (cardSelector, headerSelector);

        // <snippet:query-multiple-elements>
        int count = await app.GetByControlType("ListBoxItem").CountAsync();
        IReadOnlyList<TreeNode> items = await app.GetByControlType("ListBoxItem").GetAllAsync();
        IReadOnlyList<string> names = await app.GetByControlType("ListBoxItem").GetAllNamesAsync();
        IReadOnlyList<string?> values = await app.GetByControlType("Slider").GetAllValuesAsync();
        bool isVisible = await app.GetByAutomationId("Banner").IsVisibleAsync();
        bool isEnabled = await app.GetByAutomationId("SaveButton").IsEnabledAsync();

        // </snippet:query-multiple-elements>
        _ = (count, items, names, values, isVisible, isEnabled);

        // <snippet:disambiguate-with-wait-override>
        await app.GetByAutomationId("StatusToast").WithTimeout(TimeSpan.FromSeconds(2)).ExpectVisibleAsync(true);
        await app.GetByControlType("ListBoxItem").ExpectCountAsync(3);

        // </snippet:disambiguate-with-wait-override>
    }

    /// <summary>
    /// Control interaction, input, pointer, selection, and state assertion snippets for <c>interact-with-controls-and-input.md</c>.
    /// </summary>
    /// <param name="app">Active session for the app under test.</param>
    /// <param name="apiKey">Secret token value used in the redaction example.</param>
    /// <param name="filePath">Path passed to the file-drop example.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task InteractWithControlsAsync(GraftSession app, string apiKey, string filePath)
    {
        // <snippet:invoke-and-toggle>
        await app.GetByAutomationId("RunButton").InvokeAsync();
        await app.GetByAutomationId("AutoSaveCheck").ToggleAsync();
        await app.GetByAutomationId("DetailsExpander").ExpandAsync();
        await app.GetByAutomationId("DetailsExpander").CollapseAsync();

        // </snippet:invoke-and-toggle>

        // <snippet:text-input-modes>
        await app.GetByAutomationId("NameInput").SetValueAsync("Ada Lovelace");
        await app.GetByAutomationId("SearchBox").SendKeysAsync("report");
        await app.GetByAutomationId("SearchBox").TypeHumanAsync("draft", TimeSpan.FromMilliseconds(40));
        await app.GetByAutomationId("NotesBox").PasteAsync("Line 1\nLine 2", new PasteOptions { RestoreClipboard = true });
        await app.GetByAutomationId("NameInput").PressAsync("Control+A");

        // </snippet:text-input-modes>

        // <snippet:redact-secrets>
        await app.GetByAutomationId("ApiKeyInput").SetValueAsync(apiKey, redact: true);
        await app.GetByAutomationId("TokenInput").SendKeysAsync(apiKey, redact: true);
        await app.GetByAutomationId("SecretNote").PasteAsync(apiKey, new PasteOptions { Redact = true });

        // </snippet:redact-secrets>

        // <snippet:slider-value>
        await app.GetByAutomationId("VolumeSlider").SetValueAsync("72.5");
        await app.GetByAutomationId("VolumeSlider").ExpectValueAsync("72.5");

        // </snippet:slider-value>

        // <snippet:pointer-and-drag>
        await app.GetByAutomationId("TargetCard").HoverAsync();
        await app.GetByAutomationId("TargetCard").RightClickAsync();
        await app.GetByAutomationId("TargetCard").DoubleClickAsync();
        await app.GetByAutomationId("Canvas").ClickAtAsync(40, 24);
        await app.GetByAutomationId("ScrollArea").WheelAsync(-120);
        await app.GetByAutomationId("SourceTile").DragAsync("DropZone");
        await app.GetByAutomationId("SliderTrack").DragAsync(DragOptions.ByRatio(0.1, 0.5, 0.8, 0.5));

        // </snippet:pointer-and-drag>

        // <snippet:human-paced-pointer>
        var motion = new HumanMouseOptions { Easing = MouseEasings.EaseInOut, Curvature = 0.15 };
        await app.GetByAutomationId("SubmitButton").ClickHumanAsync(durationMs: 250, button: MouseButtons.Left, pressMs: 50, options: motion);
        await app.GetByAutomationId("SourceTile").DragHumanAsync("DropZone", durationMs: 300, moveDurationMs: 120, holdMs: 40, options: motion);
        await app.GetByAutomationId("Feed").WheelHumanAsync(delta: -360, steps: 6, intervalMs: 40);

        // </snippet:human-paced-pointer>

        // <snippet:selection-menu-tree-drop>
        await app.GetByAutomationId("FormatCombo").SelectAsync("JSON");
        await app.GetByAutomationId("FormatCombo").SelectAsync(0);
        await app.GetByAutomationId("TagList").SelectManyAsync([0, 2]);
        await app.GetByAutomationId("MainMenu").SelectMenuAsync("FileMenu/ExportItem");
        await app.GetByAutomationId("ProjectTree").SelectTreeAsync("RootNode/SrcNode/ProgramNode");
        await app.GetByAutomationId("DropPanel").DropFilesAsync([filePath]);

        // </snippet:selection-menu-tree-drop>

        // <snippet:assert-control-state>
        await app.GetByAutomationId("AutoSaveCheck").ExpectCheckedAsync(true);
        await app.GetByAutomationId("FormatCombo").ExpectNameAsync("JSON");
        await app.GetByAutomationId("StatusLabel").ExpectNameContainsAsync("Saved");
        await app.GetByAutomationId("StatusLabel").ExpectNameMatchesAsync(@"^Saved \d+ items$");
        await app.GetByAutomationId("NameInput").ExpectFocusedAsync();
        await app.GetByAutomationId("DetailsExpander").ExpectExpandedAsync(true);

        // </snippet:assert-control-state>
    }

    /// <summary>
    /// DataGrid and virtualized list snippets for <c>work-with-datagrid-and-virtualized-lists.md</c>.
    /// </summary>
    /// <param name="app">Active session for the app under test.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task WorkWithDataGridAndVirtualizedListsAsync(GraftSession app)
    {
        // <snippet:datagrid-by-index>
        var grid = app.GetByAutomationId("OrdersGrid");
        string status = await grid.GetCellTextAsync(row: 0, columnKey: "Status");
        await grid.SetCellValueAsync(row: 0, column: 2, value: "Approved");
        await grid.SelectCellAsync(row: 0, columnKey: "OrderId");
        await grid.ExpectCellTextAsync(row: 0, columnKey: "Status", expectedText: "Approved");

        // </snippet:datagrid-by-index>

        // <snippet:datagrid-by-condition>
        var ordersGrid = app.GetByAutomationId("OrdersGrid");
        var rowMatch = new DataGridRowCondition("OrderId", "ORD-1042");
        string total = await ordersGrid.GetCellTextAsync(rowMatch, "Total");
        await ordersGrid.SetCellValueAsync(rowMatch, "Approved", "True");
        await ordersGrid.SelectCellAsync(rowMatch, "Status");
        await ordersGrid.ExpectCellTextAsync(rowMatch, "Approved", "True");

        var partialMatch = new DataGridRowCondition("Customer", "Northwind", DataGridRowMatchModes.Contains);
        await ordersGrid.SelectRowAsync("Customer", "Northwind", DataGridRowMatchModes.Contains);
        string matchedStatus = await ordersGrid.GetCellTextAsync(partialMatch, "Status");

        // </snippet:datagrid-by-condition>
        _ = (status, total, matchedStatus);

        // <snippet:datagrid-sort-and-crud>
        var editableGrid = app.GetByAutomationId("OrdersGrid");
        await editableGrid.ClickColumnHeaderAsync("Total");
        await editableGrid.AddRowAsync();
        await editableGrid.SelectRowAsync("OrderId", "ORD-1042");
        await editableGrid.DeleteSelectedRowsAsync();

        // </snippet:datagrid-sort-and-crud>

        // <snippet:virtualized-scroll-and-select>
        var list = app.GetByAutomationId("LargeItemsList");
        ElementIdentity item = await list.ScrollIntoViewAsync(250);
        await list.SelectAsync(250);
        await app.GetByAutomationId(item.AutomationId).ExpectSelectedAsync(true);

        // </snippet:virtualized-scroll-and-select>

        // <snippet:virtualized-multiselect>
        var multiList = app.GetByAutomationId("LargeItemsList");
        await multiList.SelectManyAsync([0, 50, 250]);
        await multiList.SelectManyAsync([]);

        // </snippet:virtualized-multiselect>
    }

    /// <summary>
    /// Window, popup, ToolTip, ContextMenu, and OS dialog snippets for <c>handle-windows-popups-and-os-dialogs.md</c>.
    /// </summary>
    /// <param name="app">Active session for the app under test.</param>
    /// <returns>A task representing the asynchronous example.</returns>
    public static async Task HandleWindowsPopupsAndDialogsAsync(GraftSession app)
    {
        // <snippet:open-and-switch-window>
        WindowInfo? settings = await app.GetByAutomationId("OpenSettingsButton").InvokeOpeningWindowAsync();
        await app.GetByAutomationId("ThemeCombo").SelectAsync("Dark");
        await app.GetByAutomationId("CloseSettingsButton").InvokeAsync();
        await app.WaitForWindowClosedAsync(title: "Settings");

        IReadOnlyList<WindowInfo> windows = (await app.ListWindowsAsync()).Windows;
        await app.SwitchToWindowAsync(windows[0].WindowId);

        // </snippet:open-and-switch-window>
        _ = settings;

        // <snippet:wait-for-existing-window>
        WindowInfo child = await app.WaitForWindowAsync(TimeSpan.FromSeconds(15), title: "Export Progress", switchTo: true);
        await app.GetByAutomationId("CancelExportButton").InvokeAsync();
        await app.WaitForWindowClosedAsync(TimeSpan.FromSeconds(10), title: child.Title);

        // </snippet:wait-for-existing-window>

        // <snippet:window-geometry-and-state>
        await app.ActivateWindowAsync();
        await app.ResizeWindowAsync(1280, 720);
        await app.MoveWindowAsync(100, 80);
        await app.SetWindowStateAsync(WindowStates.Maximized);
        await app.SetWindowStateAsync(WindowStates.Normal);

        // </snippet:window-geometry-and-state>

        // <snippet:tooltips-and-context-menus>
        await app.GetByAutomationId("InfoIcon").HoverAsync();
        await app.GetByAutomationId("InfoIcon").ExpectToolTipAsync("More details");

        await app.GetByAutomationId("DocumentRow").RightClickAsync();
        await app.GetByAutomationId("RowContextMenu").SelectMenuAsync("ActionsMenu/ArchiveItem");

        // </snippet:tooltips-and-context-menus>

        // <snippet:arm-file-and-folder-dialogs>
        await app.ArmOpenFileAsync(@"C:\tests\input.csv");
        await app.GetByAutomationId("OpenFileButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
        await app.ExpectDialogConsumedAsync();

        await app.ArmOpenFileAsync([@"C:\tests\a.csv", @"C:\tests\b.csv"]);
        await app.GetByAutomationId("OpenManyButton").InvokeOpeningWindowAsync(waitForNewWindow: false);

        await app.ArmSaveFileCancelAsync();
        await app.GetByAutomationId("SaveFileButton").InvokeOpeningWindowAsync(waitForNewWindow: false);

        await app.ArmOpenFolderAsync(@"C:\tests\output");
        await app.GetByAutomationId("PickFolderButton").InvokeOpeningWindowAsync(waitForNewWindow: false);
        await app.ExpectDialogConsumedAsync();

        // </snippet:arm-file-and-folder-dialogs>

        // <snippet:arm-message-box>
        await app.ArmMessageBoxAsync("Yes");
        await app.GetByAutomationId("DeleteItemButton").InvokeOpeningWindowAsync(waitForNewWindow: false);

        MessageBoxCapture? captured = await app.GetLastMessageBoxAsync();
        PendingDialogArmsResult pending = await app.GetPendingDialogArmsAsync();
        await app.ExpectDialogConsumedAsync();

        // </snippet:arm-message-box>
        _ = (captured, pending);
    }

    /// <summary>
    /// Custom Harmony dialog hook snippet for <c>handle-windows-popups-and-os-dialogs.md</c>.
    /// </summary>
    public static void RegisterCustomDialogHook()
    {
        // <snippet:custom-dialog-hook>
#if GRAFT_TEST
        MethodInfo showMethod =
            typeof(CustomFolderPicker).GetMethod(nameof(CustomFolderPicker.Show), BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException("Could not locate Show method.");
        WpfDialogHooks.RegisterOpenFolder(
            showMethod,
            (instance, result) =>
            {
                if (instance is CustomFolderPicker picker && !result.Canceled)
                {
                    picker.SelectedPath = result.Path;
                }

                return !result.Canceled;
            }
        );
#endif

        // </snippet:custom-dialog-hook>
    }

    private sealed class CustomFolderPicker
    {
        public string? SelectedPath { get; set; }

        public bool Show() => false;
    }
}
