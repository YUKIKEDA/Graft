# Handle windows, popups, and OS dialogs

Switch between multiple WPF windows, inspect ToolTips and ContextMenus, arm built-in OS dialog seams so modal pickers never stall a test, and hook custom dialog libraries when needed.

## Open, switch, and wait for windows

When clicking a button opens a modal dialog (`ShowDialog`), a plain `InvokeAsync` can block until the dialog closes. Use `InvokeOpeningWindowAsync` instead. It queues `BeginInvoke`, waits for the new window, and switches the target window automatically.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#open-and-switch-window -->
```csharp
WindowInfo? settings = await app.GetByAutomationId("OpenSettingsButton").InvokeOpeningWindowAsync();
await app.GetByAutomationId("ThemeCombo").SelectAsync("Dark");
await app.GetByAutomationId("CloseSettingsButton").InvokeAsync();
await app.WaitForWindowClosedAsync(title: "Settings");

IReadOnlyList<WindowInfo> windows = (await app.ListWindowsAsync()).Windows;
await app.SwitchToWindowAsync(windows[0].WindowId);
```

When a window opens asynchronously from background work or a menu action, wait for it by `title`, `automationId`, or both.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#wait-for-existing-window -->
```csharp
WindowInfo child = await app.WaitForWindowAsync(TimeSpan.FromSeconds(15), title: "Export Progress", switchTo: true);
await app.GetByAutomationId("CancelExportButton").InvokeAsync();
await app.WaitForWindowClosedAsync(TimeSpan.FromSeconds(10), title: child.Title);
```

Window identifiers (`WindowInfo.WindowId`) are session-local and are not stable across process restarts. Switching the target window clears the tree-diff baseline.

## Activate, resize, move, and change window state

Position or resize the current target window (or pass an explicit `windowId`) using device-independent pixels.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#window-geometry-and-state -->
```csharp
await app.ActivateWindowAsync();
await app.ResizeWindowAsync(1280, 720);
await app.MoveWindowAsync(100, 80);
await app.SetWindowStateAsync(WindowStates.Maximized);
await app.SetWindowStateAsync(WindowStates.Normal);
```

`ActivateWindowAsync` does not change which window is targeted for queries and actions.

## Inspect ToolTips and ContextMenus

Open `ToolTip`, `Popup`, and `ContextMenu` overlays are walked by the visual tree provider and composited into window and element screenshots in screen space.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#tooltips-and-context-menus -->
```csharp
await app.GetByAutomationId("InfoIcon").HoverAsync();
await app.GetByAutomationId("InfoIcon").ExpectToolTipAsync("More details");

await app.GetByAutomationId("DocumentRow").RightClickAsync();
await app.GetByAutomationId("RowContextMenu").SelectMenuAsync("ActionsMenu/ArchiveItem");
```

`ExpectToolTipAsync` checks the open `ToolTip` text on the element itself.

## Arm built-in file and folder dialogs

`WpfGraft.Use()` installs Harmony dialog seams once per process for:

- WPF `Microsoft.Win32.OpenFileDialog`, `SaveFileDialog`, and `OpenFolderDialog`.
- Windows API Code Pack `CommonOpenFileDialog` and `CommonSaveFileDialog` (including lazily loaded assemblies).
- WinForms `OpenFileDialog`, `SaveFileDialog`, and `FolderBrowserDialog` (including lazily loaded assemblies).

Arm the next dialog call before invoking the trigger button, then pass `waitForNewWindow: false` to `InvokeOpeningWindowAsync` because no new WPF window opens.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#arm-file-and-folder-dialogs -->
```csharp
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
```

Each dialog arm is one-shot and independent per dialog kind (`OpenFile`, `SaveFile`, and `OpenFolder`). When an arm is consumed on WPF `CommonItemDialog`, `CheckFileExists`, `CheckPathExists`, `DefaultExt`, and `AddExtension` are bypassed so tests can supply synthetic paths without creating files on disk. Unarmed calls fall through to the real OS dialog.

Use `ArmSaveFileAsync`, `ArmOpenFileCancelAsync`, and `ArmOpenFolderCancelAsync` for the remaining outcomes.

## Arm and inspect `MessageBox` calls

`WpfGraft.Use()` also intercepts `System.Windows.MessageBox.Show` overloads returning `MessageBoxResult`. Arm one of `None`, `OK`, `Cancel`, `Yes`, or `No` (parsed case-insensitively).

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#arm-message-box -->
```csharp
await app.ArmMessageBoxAsync("Yes");
await app.GetByAutomationId("DeleteItemButton").InvokeOpeningWindowAsync(waitForNewWindow: false);

MessageBoxCapture? captured = await app.GetLastMessageBoxAsync();
PendingDialogArmsResult pending = await app.GetPendingDialogArmsAsync();
await app.ExpectDialogConsumedAsync();
```

- `GetLastMessageBoxAsync` returns the `Text`, `Caption`, `Button`, and `Icon` from the most recent intercepted call, or `null`.
- `GetPendingDialogArmsAsync` inspects pending arms without consuming them.
- `ExpectDialogConsumedAsync` throws `GraftException` with code `expect.failed` if any armed dialog seam has not been consumed.

## Register a custom dialog hook

For third-party pickers outside the built-in patches, register a Harmony prefix with `WpfDialogHooks` inside `#if GRAFT_TEST` in the app under test. Use `RegisterOpenFolder`, `RegisterOpenFile`, or `RegisterSaveFile`.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#custom-dialog-hook -->
```csharp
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
```

When a matching arm is pending, Graft consumes it, calls your callback with `DialogHookResult` (`Canceled`, `Paths`, and `Path`), and skips the original method. When no arm is pending, the original method executes unchanged.

Call `WpfDialogHooks.Clear()` to remove custom hooks without removing the built-in dialog patches.

## Related reference

- [Core API](../reference/core-api.md) lists all window and dialog arming methods on `GraftSession`.
- [Instrumentation API](../reference/instrumentation-api.md) documents `WpfDialogHooks`, `DialogHookResult`, `DialogArm`, and `MessageBoxArm`.
- [Packages and MSBuild](../reference/packages-and-msbuild.md) documents `GRAFT001` protection on `WpfDialogHooks`.
