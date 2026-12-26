# Interact with controls and input

Drive WPF controls with native actions when available, enter text with the right fidelity mode, redact secrets, send pointer or drag gestures, and assert control state.

## Invoke, toggle, expand, and collapse controls

Use the semantic control action methods on `ElementQuery`. Each waits until the element is enabled and visible before dispatching.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#invoke-and-toggle -->
```csharp
await app.GetByAutomationId("RunButton").InvokeAsync();
await app.GetByAutomationId("AutoSaveCheck").ToggleAsync();
await app.GetByAutomationId("DetailsExpander").ExpandAsync();
await app.GetByAutomationId("DetailsExpander").CollapseAsync();
```

If an invoke action opens a modal WPF window (`ShowDialog`), use `InvokeOpeningWindowAsync` instead of `InvokeAsync` so the UI dispatcher does not block the request. See [Handle windows, popups, and OS dialogs](handle-windows-popups-and-os-dialogs.md).

## Enter text and keyboard chords

Pick the input method that matches what your app under test needs to observe:

- Use `SetValueAsync` to replace the entire value immediately (pass `""` to clear a `TextBox`).
- Use `SendKeysAsync` to type literal text without a chord parser.
- Use `TypeHumanAsync` to type one Unicode scalar at a time with a delay between characters so debounced search boxes or keystroke handlers run between inputs.
- Use `PasteAsync` to insert text through the clipboard without `SendInput` (restores previous clipboard contents by default).
- Use `PressAsync` to send one keyboard chord string such as `Control+A` or `Delete`.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#text-input-modes -->
```csharp
await app.GetByAutomationId("NameInput").SetValueAsync("Ada Lovelace");
await app.GetByAutomationId("SearchBox").SendKeysAsync("report");
await app.GetByAutomationId("SearchBox").TypeHumanAsync("draft", TimeSpan.FromMilliseconds(40));
await app.GetByAutomationId("NotesBox").PasteAsync("Line 1\nLine 2", new PasteOptions { RestoreClipboard = true });
await app.GetByAutomationId("NameInput").PressAsync("Control+A");
```

`TypeHumanAsync` waits on the request thread, so the WPF dispatcher remains responsive to debounce timers between characters.

## Redact sensitive input

Pass `redact: true` (or `PasteOptions.Redact = true`) for tokens, keys, or personal data so logs, timelines, and failure reports record `[redacted]` instead of the plaintext value.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#redact-secrets -->
```csharp
await app.GetByAutomationId("ApiKeyInput").SetValueAsync(apiKey, redact: true);
await app.GetByAutomationId("TokenInput").SendKeysAsync(apiKey, redact: true);
await app.GetByAutomationId("SecretNote").PasteAsync(apiKey, new PasteOptions { Redact = true });
```

`PasswordBox` targets are redacted automatically even when `redact` is `false`.

## Set a `Slider` value

Pass `Slider` values to `SetValueAsync` as invariant-culture numeric strings.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#slider-value -->
```csharp
await app.GetByAutomationId("VolumeSlider").SetValueAsync("72.5");
await app.GetByAutomationId("VolumeSlider").ExpectValueAsync("72.5");
```

## Use pointer clicks, wheel, and drag

Pointer methods (`DoubleClickAsync`, `HoverAsync`, `RightClickAsync`, `ClickAtAsync`, `WheelAsync`, and `DragAsync`) drive real cursor input via `SendInput`. Run tests that use `SendInput` sequentially across test assemblies (`dotnet test -m:1`) so concurrent windows do not steal focus or pointer position.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#pointer-and-drag -->
```csharp
await app.GetByAutomationId("TargetCard").HoverAsync();
await app.GetByAutomationId("TargetCard").RightClickAsync();
await app.GetByAutomationId("TargetCard").DoubleClickAsync();
await app.GetByAutomationId("Canvas").ClickAtAsync(40, 24);
await app.GetByAutomationId("ScrollArea").WheelAsync(-120);
await app.GetByAutomationId("SourceTile").DragAsync("DropZone");
await app.GetByAutomationId("SliderTrack").DragAsync(DragOptions.ByRatio(0.1, 0.5, 0.8, 0.5));
```

- Positive `WheelAsync` deltas scroll away from the user; negative deltas scroll toward the user (typically multiples of `120`).
- Use `DragOptions.ByCenterOffset`, `DragOptions.ByTopLeft`, or `DragOptions.ByRatio` to specify start and destination coordinates, mouse button, and modifier keys.

## Use eased pointer motion

When testing drag thresholds, hover animations, or custom gesture trackers that need intermediate pointer moves, use the human-paced pointer methods with `HumanMouseOptions`.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#human-paced-pointer -->
```csharp
var motion = new HumanMouseOptions { Easing = MouseEasings.EaseInOut, Curvature = 0.15 };
await app.GetByAutomationId("SubmitButton").ClickHumanAsync(durationMs: 250, button: MouseButtons.Left, pressMs: 50, options: motion);
await app.GetByAutomationId("SourceTile").DragHumanAsync("DropZone", durationMs: 300, moveDurationMs: 120, holdMs: 40, options: motion);
await app.GetByAutomationId("Feed").WheelHumanAsync(delta: -360, steps: 6, intervalMs: 40);
```

Set `Curvature` to `0` for a straight path, or switch `Easing` to `MouseEasings.Linear` for constant speed.

## Select items, menus, trees, and dropped files

Use the dedicated navigation methods for items controls, menus, trees, and file drop targets.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#selection-menu-tree-drop -->
```csharp
await app.GetByAutomationId("FormatCombo").SelectAsync("JSON");
await app.GetByAutomationId("FormatCombo").SelectAsync(0);
await app.GetByAutomationId("TagList").SelectManyAsync([0, 2]);
await app.GetByAutomationId("MainMenu").SelectMenuAsync("FileMenu/ExportItem");
await app.GetByAutomationId("ProjectTree").SelectTreeAsync("RootNode/SrcNode/ProgramNode");
await app.GetByAutomationId("DropPanel").DropFilesAsync([filePath]);
```

- `SelectMenuAsync` and `SelectTreeAsync` expect slash-separated automation id segments starting below the root `Menu`, `ContextMenu`, or `TreeView`.
- `DropFilesAsync` raises routed WPF drag-and-drop events with `DataFormats.FileDrop`. The target element or one of its visual ancestors must set `AllowDrop="True"`, otherwise Graft throws `GraftException` with code `element.notActionable`.

## Assert control state

Prefer polling expectations over manual `GetTextAsync` reads followed by unit-test asserts. Each expectation polls until the condition holds or `ExpectTimeout` expires.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#assert-control-state -->
```csharp
await app.GetByAutomationId("AutoSaveCheck").ExpectCheckedAsync(true);
await app.GetByAutomationId("FormatCombo").ExpectNameAsync("JSON");
await app.GetByAutomationId("StatusLabel").ExpectNameContainsAsync("Saved");
await app.GetByAutomationId("StatusLabel").ExpectNameMatchesAsync(@"^Saved \d+ items$");
await app.GetByAutomationId("NameInput").ExpectFocusedAsync();
await app.GetByAutomationId("DetailsExpander").ExpectExpandedAsync(true);
```

## Related reference

- [Core API](../reference/core-api.md) lists all `ElementQuery`, `DragOptions`, `HumanMouseOptions`, and `PasteOptions` members.
- [Protocol and error codes](../reference/protocol-and-error-codes.md) documents `element.notActionable`, `expect.failed`, and `action.timeout`.
