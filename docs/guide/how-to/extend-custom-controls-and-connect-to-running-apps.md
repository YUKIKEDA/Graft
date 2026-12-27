# Extend custom controls and connect to running apps

Register per-control action handlers for third-party WPF controls, add Harmony hooks for unsupported file dialogs, and connect to an already-running instrumented process with `Application.ConnectAsync`. For complete signatures and analyzer rules, see [Instrumentation API](../reference/instrumentation-api.md), [Core API](../reference/core-api.md), [Packages and MSBuild](../reference/packages-and-msbuild.md), and [Protocol and error codes](../reference/protocol-and-error-codes.md).

## Register custom control handlers

`WpfControlActions` lets you handle `invoke`, `setValue`, and `toggle` for custom or vendor WPF controls that do not respond well to standard `AutomationPeer` calls.

All calls to `Agent`, `WpfGraft`, `WpfControlActions`, and `WpfDialogHooks` trigger analyzer error `GRAFT001` unless `GRAFT_TEST` is defined in the syntax tree. Wrap them in `#if GRAFT_TEST`.

1. Call `WpfGraft.Use()` and register your control handlers before calling `Agent.Start()`.
2. Return `true` from the handler when it completed the action.
3. Return `false` to fall through to Graft's built-in native API, `AutomationPeer`, and `SendInput` path.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#custom-control-actions -->
```csharp
#if GRAFT_TEST
        WpfGraft.Use();
        WpfControlActions.RegisterInvoke<CustomVendorButton>(button => button.TriggerCustomInvoke());
        WpfControlActions.RegisterSetValue<CustomVendorButton>((button, value) => button.ApplyCustomValue(value));
        WpfControlActions.RegisterToggle<CustomVendorButton>(button => button.FlipCustomState());
        Agent.Start();
#endif
```

Dispatch rules for `WpfControlActions`:

- Graft walks the live control's inheritance chain and runs the handler registered for the most specific assignable type.
- Disabled or hidden elements never reach a custom handler.
- Call `WpfControlActions.Clear()` in unit tests or teardown code when you need to remove all registered handlers.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#custom-control-clear -->
```csharp
#if GRAFT_TEST
        WpfControlActions.Clear();
#endif
```

## Intercept custom OS dialogs

Built-in Harmony patches already intercept CommonItemDialog, `MessageBox`, Windows API Code Pack, and WinForms dialogs after `WpfGraft.Use()`. When your app uses a different dialog library, choose either a Harmony prefix hook or a direct check inside your own wrapper.

### Add a Harmony prefix hook

Register the dialog method with `WpfDialogHooks.RegisterOpenFile`, `RegisterOpenFolder`, or `RegisterSaveFile`. Your callback receives the dialog instance (`null` for static methods) and a `DialogHookResult` containing `Canceled`, `Paths`, and `Path`, and returns the value that the patched method should return.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#custom-dialog-hook -->
```csharp
#if GRAFT_TEST
        var showDialog = typeof(CustomFilePicker).GetMethod(nameof(CustomFilePicker.ShowDialog))!;
        WpfDialogHooks.RegisterOpenFile(
            showDialog,
            (instance, result) =>
            {
                if (instance is CustomFilePicker picker)
                {
                    picker.SelectedPath = result.Path;
                    picker.SelectedPaths = [.. result.Paths];
                }

                return !result.Canceled;
            }
        );
#endif
```

When no arm is pending for that dialog kind, the original method executes unchanged.

### Consume an arm inside your own wrapper

If you control the dialog wrapper source and prefer not to patch with Harmony, call `WpfDialogHooks.TryConsumeOpenFile`, `TryConsumeOpenFolder`, or `TryConsumeSaveFile` before opening the real dialog.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#custom-dialog-manual-consume -->
```csharp
#if GRAFT_TEST
        if (WpfDialogHooks.TryConsumeOpenFile(out string[] paths, out bool canceled))
        {
            return canceled ? null : paths.FirstOrDefault();
        }
#endif

        return null;
```

### Clear custom dialog hooks

Call `WpfDialogHooks.Clear()` to unpatch custom hooks registered through `WpfDialogHooks`. Built-in dialog patches installed by `WpfGraft.Use()` stay active for the life of the process.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#custom-dialog-clear -->
```csharp
#if GRAFT_TEST
        WpfDialogHooks.Clear();
#endif
```

## Connect to an already-running app

Use `Application.LaunchAsync` for normal tests because it generates a unique pipe name and 128-bit connect token, launches the process, and owns shutdown. When an external launcher or debugger already started your app under test, attach with `Application.ConnectAsync`.

1. Start the app built with `-c GraftTest` (or `-p:GraftTest=true`) and set `GRAFT_ENABLE`, `GRAFT_PIPE_NAME`, and `GRAFT_CONNECT_TOKEN`.

```powershell
$env:GRAFT_ENABLE = "1"
$env:GRAFT_PIPE_NAME = "graft-debug-session"
$env:GRAFT_CONNECT_TOKEN = "replace-with-a-random-secret"
.\bin\GraftTest\net8.0-windows\MyApp.exe
```

2. Connect from a diagnostic tool or test client using the matching pipe name and token.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#connect-running-app -->
```csharp
await using AgentConnection connection = await Application.ConnectAsync(pipeName, token, TimeSpan.FromSeconds(15));
GetTreeResult tree = await connection.GetTreeAsync();
await connection.InvokeAsync("SampleButton");
await connection.ShutdownAsync();
Console.WriteLine($"Root control: {tree.Root.ControlType}");
```

`Application.ConnectAsync` returns a low-level `AgentConnection`, not a `GraftSession`. It does not poll for actionability, capture failure reports, or record timelines. Always generate a fresh unpredictable token for `GRAFT_CONNECT_TOKEN` and ensure the app and controller run under the same Windows user account.
