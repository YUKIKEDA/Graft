using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Screenshot;
using Graft.Instrumentation.Tree;
using Graft.Instrumentation.Wpf;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// WPF capture / resolve / invoke tests share one STA + <see cref="Application"/> lifetime
/// (WPF allows only one Application per AppDomain; StaFact threads differ per method).
/// </summary>
public sealed class WpfUiCaptureTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// GetTree, screenshot, resolve, invoke, setValue, and toggle succeed on a Sample-like window.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread; single Application for this method
    /// - Window with Sample controls is shown as MainWindow
    /// - WpfGraft.Use registered
    ///
    /// Steps:
    /// - Call GetTree / screenshot / resolve as before
    /// - Capture SampleButton clip, collapsed empty clip, open Popup opener+child clips, open ToolTip node clip, ancestor clip with ToolTip, window with open ToolTip, runtimeId after open ToolTip, window with open ContextMenu
    /// - Invoke SampleButton then GetTree StatusText
    /// - setValue SampleTextBox then GetTree name
    /// - Toggle SampleCheckBox then expect name On
    /// - Resolve SampleMouseTarget (SendInput click is covered by SampleWpfApp.Tests E2E)
    /// - Invoke a disabled button
    /// - setCellValue on a disabled DataGrid and on a collapsed DataGrid
    /// - Exercise per-type WpfControlActions on a vendor control and a Button
    /// - Exercise WpfElementValueSetter binding source update and ContextIdle flush on TextBox, PasswordBox, RichTextBox, and editable ComboBox
    /// - Exercise WpfMenuSelector rollback, duplicate detection, and ContextIdle flush, plus WpfTreeSelector duplicates and virtualization
    /// - Exercise WpfVisualTreeWalkerTests traversal limits, deep/large scored resolution, mnemonics, opacity/hit-test checks, adorners, non-default runtimeId lookup, window bounds origin, transparent composite background, screenshot window/OOM/empty-bounds guards, and closed-MenuItem header/icon/AccessText and ContextMenu ToolTip handle resolution
    /// - Exercise WpfButtonNameFallbackTests icon+text child extraction, AccessText underscore stripping, icon-only ToolTip fallback, struct/class ToString guards, ButtonBase subclasses, header-only extraction on HeaderedContentControl/HeaderedItemsControl, layout-container isolation, and depth/node caps
    /// - Exercise DataGrid sort cycle/header resolution/ICollectionView delete, ListView GridView cells, and ComboBox single-open key selection
    /// - Exercise DataGrid ComboBox/Hyperlink columns, validation diagnostics, SelectionUnit=Cell, ReadOnly, placeholder, and tri-state CheckBox guards
    /// - Exercise chooser enablement/rollback, toggler RadioButton/tri-state/Command, Hyperlink visibility/handler, leaf expand guard, iterative visual walk, and WpfGraft.Use lock
    /// - Exercise BeginInvoke synchronous validation, async exception guard, and re-validation before callback
    /// - Exercise invoke on ToggleButton/CheckBox/RadioButton and setValue validation for MaxLength, Slider bounds/ticks, and DatePicker range/blackout dates
    /// - Exercise TabItem visibility guards, virtualized ComboBox scrolling/key selection, and read-only ValuePattern diagnostics
    /// - Exercise atomic screenshot targets, DPI metadata, paddingPx clamping, and background fills
    /// - Exercise WpfWindowHost resize/move/state on shown SizeToContent windows and closed-window handling
    /// - Exercise best-effort window activation on SwitchWindow, ActivateWindow, Invoke, and BeginInvoke for Button and Hyperlink controls
    /// - Exercise closed target window errors, non-blocking UI delays/off-thread dispatch, and keyboard focus guards
    /// - Exercise vertical/horizontal ScrollViewer BringIntoView, ClipToBounds rejection, and ClickAt offset bounds checks
    /// - Exercise WpfActionabilityChecker stationary convergence, transform animations, timeout clamping, overlay/popup occlusion, ScrollViewer clipping, zero-size/detached/hitTestVisible guards, Hyperlink targets, occlusion-only mode, and shutdown cancellation
    /// - Exercise WpfElementHighlighter attachment, ClearHighlight, HitTestCore/DetectOccluder pass-through, badge placement above element and top-edge/right-edge clamping, RTL non-mirroring, screenshot visibility, timer expiry, Window.Closed, Adorner.Unloaded, client disconnect, Agent.Stop, and WpfGraft.ResetForTests cleanup
    /// - Exercise WpfItemDisplayTextTests shared display-text resolution across ComboBox, ListBox, ListView, TabControl, TreeView, headered controls, and getTree
    ///
    /// Expected:
    /// - SampleButton name/bounds and PNG signature as before
    /// - Element clip smaller than window; collapsed → notActionable; Popup/ToolTip/ContextMenu overlays have PNG signature
    /// - After invoke, StatusText name is "Clicked 1"
    /// - After setValue, SampleTextBox name matches the set text
    /// - After toggle, SampleCheckBox name is On
    /// - SampleMouseTarget resolves as Border
    /// - Disabled button, disabled DataGrid, and collapsed DataGrid → element.notActionable
    /// - VendorGrid handlers run; a declining Button handler still clicks; an accepting one does not
    /// - TextBox and editable ComboBox LostFocus bindings update without moving focus, and ContextIdle runs for all four controls
    /// - Failed menu navigation closes opened submenus; duplicate sibling AutomationIds throw element.ambiguous; virtualized tree item is selected
    /// - Deep/large trees truncate on default GetTreeOptions, resolve via scored selectors, honor custom MaxDepth/MaxNodes, reject invalid options, strip AccessText mnemonics, enforce opacity/hit-test actionability, walk adorners once, resolve non-default runtimeIds, match Window bounds origin, keep composite background transparent, and reject minimized/unshown/oversized/empty-bounds screenshots
    /// - Icon+text buttons, icon-only buttons with static ToolTips, and headered controls resolve expected Names without leaking hidden visuals, PasswordBox passwords, raw CLR/ValueType type names, or body/item descendants
    /// - DataGrid sort transitions deterministically without double-toggle; ICollectionView delete removes row; templated headers resolve; ListView reads exact column; ComboBox opens dropdown once
    /// - ComboBox/Hyperlink columns read and write; validation errors surface on CommitEdit failure; ReadOnly/SelectionUnit/placeholder/template guards throw element.notActionable; tri-state null round-trips as Indeterminate
    /// - Chooser rejects disabled/Cell-unit and rolls back SelectMany; toggler runs Click/Command and tri-state; hidden Hyperlink rejected; leaf expand rejected; visual walk preserves pre-order; concurrent WpfGraft.Use stays initialized
    /// - BeginInvoke throws synchronously on missing/disabled targets and logs async callback failures without raising DispatcherUnhandledException
    /// - Invoking toggle controls updates IsChecked; over-length text/password, out-of-range/off-tick slider values, and out-of-range/blackout dates throw element.actionFailed
    /// - Hidden/collapsed TabItems are rejected; virtualized ComboBox items realize and select; read-only ValuePattern errors include the automation id
    /// - Atomic screenshot returns aligned pixel-space bounds, DPI metadata, clamped paddingPx clips, and opaque white background fill
    /// - SwitchWindow, ActivateWindow, Invoke, and BeginInvoke restore minimized windows best-effort without changing target on ActivateWindow, and closed windows throw window.notFound
    /// - Closed target windows throw window.notFound; Delay and RunOffUiThread keep the dispatcher responsive; TypeIntoFocused rejects unfocused elements
    /// - Clipped elements scroll into view before click-point computation; unrecoverable clipping and out-of-viewport ClickAt offsets throw element.notActionable
    /// - WpfActionabilityChecker converges on stationary and Hyperlink targets, flags animating/occluded/zero-size/detached/clipped/non-hit-testable controls as element.notActionable, clamps waits, detects open Popup overlays, supports Popup targets and occlusion-only mode, and cancels promptly on Agent.ShutdownToken
    /// - WpfElementHighlighter attaches and clears adorners, passes point/geometry hit-tests and DetectOccluder, places the caption badge above the element (clamped inside AdornerLayer at edges), preserves LTR text orientation inside RTL containers, appears in screenshots until cleared, expires via timer, and clears active highlights on Window.Closed, Adorner.Unloaded, client disconnect, Agent.Stop, and WpfGraft.ResetForTests
    /// - ComboBox, ListBox, ListView, TabControl, TreeView, headered controls, and getTree resolve visible DataTemplate, DisplayMemberPath, and overridden-only ToString() text without emitting CLR type names
    /// </remarks>
    [StaFact]
    public void GetTreeScreenshotResolveInvokeAndSetValue_OnShownWindow_Succeed()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Window? window = null;
        System.Windows.Controls.Primitives.Popup? popup = null;
        ToolTip? tip = null;
        ContextMenu? contextMenu = null;
        try
        {
            window = CreateSampleWindow();
            window.Show();
            window.UpdateLayout();
            app.MainWindow = window;

            WpfGraft.ResetForTests();
            WpfGraft.Use();

            var treeProvider = Agent.Backend?.TreeProvider ?? throw new InvalidOperationException("Tree provider was not registered.");
            var tree = treeProvider.GetTree(new GetTreeOptions());
            Assert.False(tree.Truncated);
            var buttonNode = FindByAutomationId(tree.Root, "SampleButton");
            Assert.NotNull(buttonNode);
            Assert.Equal("Click Me", buttonNode.Name);
            Assert.Equal("Button", buttonNode.ControlType);
            Assert.True(buttonNode.Bounds.Width > 0, "Expected positive width.");
            Assert.True(buttonNode.Bounds.Height > 0, "Expected positive height.");

            var screenshotProvider =
                Agent.Backend?.ScreenshotProvider ?? throw new InvalidOperationException("Screenshot provider was not registered.");
            var capture = screenshotProvider.Capture(ScreenshotOptions.Default);
            Assert.Equal("png", capture.Meta.Format);
            Assert.True(capture.Meta.Width > 0);
            Assert.True(capture.Meta.Height > 0);
            Assert.True(capture.Meta.ByteLength > 0);
            Assert.Equal(capture.PngBytes.Length, capture.Meta.ByteLength);
            Assert.True(capture.PngBytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature), "Expected PNG signature on captured bytes.");

            var buttonClip = screenshotProvider.Capture(new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "SampleButton" } });
            Assert.Equal("png", buttonClip.Meta.Format);
            Assert.True(buttonClip.Meta.Width > 0);
            Assert.True(buttonClip.Meta.Height > 0);
            Assert.True(
                buttonClip.Meta.Width < capture.Meta.Width || buttonClip.Meta.Height < capture.Meta.Height,
                "Element clip should be smaller than the window screenshot."
            );
            Assert.True(buttonClip.PngBytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature), "Expected PNG signature on element clip.");

            var collapsed = new Button { Content = "Hidden", Visibility = Visibility.Collapsed };
            AutomationProperties.SetAutomationId(collapsed, "CollapsedShotButton");
            ((StackPanel)window.Content).Children.Add(collapsed);
            window.UpdateLayout();
            var emptyClip = Assert.Throws<ElementActionException>(() =>
                screenshotProvider.Capture(new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "CollapsedShotButton" } })
            );
            Assert.Equal(GraftErrorCodes.ElementNotActionable, emptyClip.Code);

            var popupHost = new Button
            {
                Content = "OpenPopup",
                Width = 80,
                Height = 32,
            };
            AutomationProperties.SetAutomationId(popupHost, "PopupShotOpener");
            var popupButton = new Button
            {
                Content = "InPopup",
                Width = 72,
                Height = 28,
            };
            AutomationProperties.SetAutomationId(popupButton, "PopupShotButton");
            popup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = popupHost,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                StaysOpen = true,
                Child = new Border
                {
                    Background = System.Windows.Media.Brushes.White,
                    Padding = new Thickness(8),
                    Child = popupButton,
                },
            };
            var popupGrid = new Grid();
            popupGrid.Children.Add(popupHost);
            popupGrid.Children.Add(popup);
            ((StackPanel)window.Content).Children.Add(popupGrid);
            window.UpdateLayout();
            var openerClosed = screenshotProvider.Capture(
                new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "PopupShotOpener" } }
            );
            popup.IsOpen = true;
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            var openerClip = screenshotProvider.Capture(
                new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "PopupShotOpener" } }
            );
            Assert.True(openerClip.Meta.Width > 0);
            Assert.True(openerClip.Meta.Height > 0);
            Assert.True(
                openerClip.PngBytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature),
                "Expected PNG signature on opener clip with popup."
            );
            Assert.True(
                openerClip.Meta.Width > openerClosed.Meta.Width || openerClip.Meta.Height > openerClosed.Meta.Height,
                "Open Popup targeting the opener should be composited into the opener clip."
            );
            var popupClip = screenshotProvider.Capture(new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "PopupShotButton" } });
            Assert.True(popupClip.Meta.Width > 0);
            Assert.True(popupClip.Meta.Height > 0);
            Assert.True(popupClip.PngBytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature), "Expected PNG signature on popup clip.");

            var tipSection = new StackPanel { Margin = new Thickness(8) };
            AutomationProperties.SetAutomationId(tipSection, "TipShotSection");
            tipSection.Children.Add(new TextBlock { Text = "Tip section" });
            var tipHost = new Button { Content = "TipHost" };
            AutomationProperties.SetAutomationId(tipHost, "TipShotHost");
            tip = new ToolTip { Content = "HelloTip" };
            tipHost.ToolTip = tip;
            tipSection.Children.Add(tipHost);
            ((StackPanel)window.Content).Children.Add(tipSection);
            window.UpdateLayout();
            tip.IsOpen = true;
            window.UpdateLayout();
            var treeWithTip = treeProvider.GetTree(new GetTreeOptions());
            var tipHostNode = FindByAutomationId(treeWithTip.Root, "TipShotHost");
            Assert.NotNull(tipHostNode);
            var tipNode = FindByControlType(tipHostNode, "ToolTip");
            Assert.NotNull(tipNode);
            Assert.Equal("HelloTip", tipNode.Name);
            var tipClip = screenshotProvider.Capture(new ScreenshotOptions { Selector = new ElementSelector { RuntimeId = tipNode.RuntimeId } });
            Assert.True(tipClip.Meta.Width > 0);
            Assert.True(tipClip.Meta.Height > 0);
            Assert.True(tipClip.PngBytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature), "Expected PNG signature on tooltip clip.");
            var sectionClip = screenshotProvider.Capture(
                new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "TipShotSection" } }
            );
            Assert.True(sectionClip.Meta.Width > 0);
            Assert.True(sectionClip.Meta.Height > 0);
            Assert.True(
                sectionClip.Meta.Width > tipClip.Meta.Width || sectionClip.Meta.Height > tipClip.Meta.Height,
                "Ancestor clip should be larger than the tooltip composite."
            );
            Assert.True(
                sectionClip.PngBytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature),
                "Expected PNG signature on ancestor clip with tooltip."
            );
            var windowWithTip = screenshotProvider.Capture(ScreenshotOptions.Default);
            Assert.True(windowWithTip.Meta.Width > 0);
            Assert.True(windowWithTip.Meta.Height > 0);
            Assert.True(
                windowWithTip.PngBytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature),
                "Expected PNG signature on window screenshot with tooltip."
            );

            var afterTip = new Button { Content = "AfterTip" };
            AutomationProperties.SetAutomationId(afterTip, "AfterOpenTip");
            ((StackPanel)window.Content).Children.Add(afterTip);
            window.UpdateLayout();
            var treeAfterTip = treeProvider.GetTree(new GetTreeOptions());
            var afterTipNode = FindByAutomationId(treeAfterTip.Root, "AfterOpenTip");
            Assert.NotNull(afterTipNode);
            var afterById = screenshotProvider.Capture(new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "AfterOpenTip" } });
            var afterByRuntime = screenshotProvider.Capture(
                new ScreenshotOptions { Selector = new ElementSelector { RuntimeId = afterTipNode.RuntimeId } }
            );
            Assert.Equal(afterById.Meta.Width, afterByRuntime.Meta.Width);
            Assert.Equal(afterById.Meta.Height, afterByRuntime.Meta.Height);

            var menuHost = new Button
            {
                Content = "MenuHost",
                Width = 96,
                Height = 32,
            };
            AutomationProperties.SetAutomationId(menuHost, "ContextMenuShotHost");
            contextMenu = new ContextMenu();
            contextMenu.Items.Add(new MenuItem { Header = "ShotPing" });
            menuHost.ContextMenu = contextMenu;
            ((StackPanel)window.Content).Children.Add(menuHost);
            window.UpdateLayout();
            var hostOnly = screenshotProvider.Capture(
                new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "ContextMenuShotHost" } }
            );
            contextMenu.IsOpen = true;
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            var hostWithMenu = screenshotProvider.Capture(
                new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "ContextMenuShotHost" } }
            );
            Assert.True(hostWithMenu.Meta.Width > 0);
            Assert.True(hostWithMenu.Meta.Height > 0);
            Assert.True(
                hostWithMenu.PngBytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature),
                "Expected PNG signature on host clip with context menu."
            );
            Assert.True(
                hostWithMenu.Meta.Width > hostOnly.Meta.Width || hostWithMenu.Meta.Height > hostOnly.Meta.Height,
                "Open ContextMenu should be composited with its host, not host-only."
            );
            var windowWithMenu = screenshotProvider.Capture(ScreenshotOptions.Default);
            Assert.True(windowWithMenu.Meta.Width > 0);
            Assert.True(windowWithMenu.Meta.Height > 0);
            Assert.True(
                windowWithMenu.PngBytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature),
                "Expected PNG signature on window screenshot with context menu."
            );
            contextMenu.IsOpen = false;

            var resolver = Agent.Backend?.ElementResolver ?? throw new InvalidOperationException("Element resolver was not registered.");
            var resolved = resolver.Resolve(new ElementSelector { AutomationId = "SampleButton" });
            Assert.Equal("SampleButton", resolved.AutomationId);
            Assert.Equal("Button", resolved.ControlType);
            Assert.IsType<Button>(resolved.Target);
            Assert.True(resolved.RuntimeId > 0);

            var notFound = Assert.Throws<ElementResolveException>(() => resolver.Resolve(new ElementSelector { AutomationId = "DoesNotExist" }));
            Assert.Equal(GraftErrorCodes.ElementNotFound, notFound.Code);

            var invalid = Assert.Throws<ElementResolveException>(() => resolver.Resolve(new ElementSelector { AutomationId = "  " }));
            Assert.Equal(GraftErrorCodes.SelectorInvalid, invalid.Code);

            var invoker = Agent.Backend?.ElementInvoker ?? throw new InvalidOperationException("Element invoker was not registered.");
            invoker.Invoke(new ElementSelector { AutomationId = "SampleButton" });

            var afterInvoke = treeProvider.GetTree(new GetTreeOptions());
            var status = FindByAutomationId(afterInvoke.Root, "StatusText");
            Assert.NotNull(status);
            Assert.Equal("Clicked 1", status.Name);

            var valueSetter = Agent.Backend?.ElementValueSetter ?? throw new InvalidOperationException("Element value setter was not registered.");
            const string typed = "hello-graft";
            valueSetter.SetValue(new ElementSelector { AutomationId = "SampleTextBox" }, typed);

            var afterSetValue = treeProvider.GetTree(new GetTreeOptions());
            var textBoxNode = FindByAutomationId(afterSetValue.Root, "SampleTextBox");
            Assert.NotNull(textBoxNode);
            Assert.Equal(typed, textBoxNode.Name);

            var toggler = Agent.Backend?.ElementToggler ?? throw new InvalidOperationException("Element toggler was not registered.");
            toggler.Toggle(new ElementSelector { AutomationId = "SampleCheckBox" });
            var afterToggle = treeProvider.GetTree(new GetTreeOptions());
            var checkBoxNode = FindByAutomationId(afterToggle.Root, "SampleCheckBox");
            Assert.NotNull(checkBoxNode);
            Assert.Equal("On", checkBoxNode.Name);

            // SendInput click needs a real foreground HWND; cover that in SampleWpfApp.Tests.
            var mouseResolved = resolver.Resolve(new ElementSelector { AutomationId = "SampleMouseTarget" });
            Assert.IsType<Border>(mouseResolved.Target);

            var disabled = new Button { Content = "Nope", IsEnabled = false };
            AutomationProperties.SetAutomationId(disabled, "DisabledButton");
            ((StackPanel)window.Content).Children.Add(disabled);
            window.UpdateLayout();

            var notActionable = Assert.Throws<ElementActionException>(() => invoker.Invoke(new ElementSelector { AutomationId = "DisabledButton" }));
            Assert.Equal(GraftErrorCodes.ElementNotActionable, notActionable.Code);

            var gridRow = new CellRow { Name = "Ada" };
            var grid = new DataGrid
            {
                IsEnabled = false,
                AutoGenerateColumns = false,
                Height = 80,
            };
            AutomationProperties.SetAutomationId(grid, "DisabledGrid");
            grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new Binding(nameof(CellRow.Name)) });
            grid.ItemsSource = new[] { gridRow };
            ((StackPanel)window.Content).Children.Add(grid);
            window.UpdateLayout();

            var cellAccessor = Agent.Backend?.ElementCellAccessor ?? throw new InvalidOperationException("Cell accessor was not registered.");
            var disabledGrid = new ElementSelector { AutomationId = "DisabledGrid" };
            var disabledWrite = Assert.Throws<ElementActionException>(() => cellAccessor.SetCellValue(disabledGrid, 0, 0, null, "Bob"));
            Assert.Equal(GraftErrorCodes.ElementNotActionable, disabledWrite.Code);
            Assert.Equal("Ada", gridRow.Name);

            grid.IsEnabled = true;
            grid.Visibility = Visibility.Collapsed;
            window.UpdateLayout();
            var hiddenWrite = Assert.Throws<ElementActionException>(() => cellAccessor.SetCellValue(disabledGrid, 0, 0, null, "Bob"));
            Assert.Equal(GraftErrorCodes.ElementNotActionable, hiddenWrite.Code);
            Assert.Equal("Ada", gridRow.Name);

            // Duplicate automationIds → ambiguous.
            var dupA = new Button { Content = "A" };
            AutomationProperties.SetAutomationId(dupA, "DupId");
            var dupB = new Button { Content = "B" };
            AutomationProperties.SetAutomationId(dupB, "DupId");
            var panel = (StackPanel)window.Content;
            panel.Children.Add(dupA);
            panel.Children.Add(dupB);
            window.UpdateLayout();

            var ambiguous = Assert.Throws<ElementResolveException>(() => resolver.Resolve(new ElementSelector { AutomationId = "DupId" }));
            Assert.Equal(GraftErrorCodes.ElementAmbiguous, ambiguous.Code);

            // WPF allows one Application per AppDomain, so control-action, value-setter, menu/tree-selector, walker, and DataGrid/ListView/ComboBox checks share this window.
            WpfControlActionsTests.Exercise(window);
            WpfElementValueSetterTests.Exercise(window);
            WpfElementPasterTests.Exercise(window);
            WpfMenuAndTreeSelectorTests.Exercise(window);
            WpfVisualTreeWalkerTests.Exercise(window);
            WpfButtonNameFallbackTests.Exercise(window);
            WpfDataGridListViewComboBoxTests.Exercise(window);
            WpfDataGridColumnsAndGuardsTests.Exercise(window);
            WpfDataGridRowWhereTests.Exercise(window);
            WpfControlsHardeningTests.Exercise(window);
            WpfBeginInvokeGuardTests.Exercise(window);
            WpfInvokeToggleAndSetValueValidationTests.Exercise(window);
            WpfTabAndComboBoxVirtualizationTests.Exercise(window);
            WpfItemDisplayTextTests.Exercise(window);
            WpfScreenshotGeometryTests.Exercise();
            WpfWindowGeometryTests.Exercise(window);
            WpfWindowActivationTests.Exercise(window);
            WpfWindowAndInputHardeningTests.Exercise(window);
            WpfViewportClippingTests.Exercise(window);
            WpfExtendedDragTests.Exercise(window);
            WpfActionabilityCheckerTests.Exercise(window);
            WpfAppDiagnosticsTests.Exercise(window);
            WpfElementHighlighterTests.Exercise(window);
            WebView2CdpBridgeTests.Exercise(window);
        }
        finally
        {
            WpfGraft.ResetForTests();
            if (contextMenu is not null)
            {
                contextMenu.IsOpen = false;
            }

            if (tip is not null)
            {
                tip.IsOpen = false;
            }

            if (popup is not null)
            {
                popup.IsOpen = false;
            }

            window?.Close();
            WpfTestDispatcher.ShutdownCurrent(() => app.Shutdown());
        }
    }

    private static Window CreateSampleWindow()
    {
        var status = new TextBlock { Text = "Ready" };
        AutomationProperties.SetAutomationId(status, "StatusText");

        var textBox = new TextBox();
        AutomationProperties.SetAutomationId(textBox, "SampleTextBox");

        var clickCount = 0;
        var button = new Button
        {
            Content = "Click Me",
            Padding = new Thickness(12, 6, 12, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetAutomationId(button, "SampleButton");
        button.Click += (_, _) =>
        {
            clickCount++;
            status.Text = $"Clicked {clickCount}";
        };

        var checkBox = new CheckBox { Content = "Off" };
        AutomationProperties.SetAutomationId(checkBox, "SampleCheckBox");
        checkBox.Checked += (_, _) => checkBox.Content = "On";
        checkBox.Unchecked += (_, _) => checkBox.Content = "Off";

        var mouseTarget = new Border
        {
            Background = System.Windows.Media.Brushes.LightGray,
            Height = 36,
            Focusable = true,
        };
        AutomationProperties.SetAutomationId(mouseTarget, "SampleMouseTarget");
        AutomationProperties.SetName(mouseTarget, "MouseReady");
        mouseTarget.MouseLeftButtonDown += (_, _) =>
        {
            status.Text = "MouseHit";
            AutomationProperties.SetName(mouseTarget, "MouseHit");
        };

        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(status);
        panel.Children.Add(textBox);
        panel.Children.Add(button);
        panel.Children.Add(checkBox);
        panel.Children.Add(mouseTarget);

        return new Window
        {
            Title = "Graft Sample WPF App",
            Width = 480,
            Height = 420,
            Content = panel,
        };
    }

    private static TreeNode? FindByAutomationId(TreeNode node, string automationId)
    {
        if (string.Equals(node.AutomationId, automationId, StringComparison.Ordinal))
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            var match = FindByAutomationId(child, automationId);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private static TreeNode? FindByControlType(TreeNode node, string controlType)
    {
        if (string.Equals(node.ControlType, controlType, StringComparison.Ordinal))
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            var match = FindByControlType(child, controlType);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private sealed class CellRow
    {
        public string Name { get; set; } = string.Empty;
    }
}
