# Determinism, diagnostics, and visual annotations

UI end-to-end tests fail intermittently for predictable reasons: asynchronous rendering, real-time timers, OS modal dialogs, and obscured or shifted screenshots. Graft addresses each source directly inside the app process, captures structured diagnostics on the first failure, and renders documentation annotations from the exact same visual frame.

For practical recipes, see [Control time, waits, and transients](../how-to/control-time-waits-and-transients.md), [Diagnose failures and record timelines](../how-to/diagnose-failures-and-record-timelines.md), and [Capture annotated documentation screenshots](../tutorials/capture-annotated-documentation-screenshots.md).

## Eliminating common flakiness sources

### Polling paired with dispatcher idle flushes

Hard-coded `Task.Delay` calls either waste time on fast machines or expire early under CI load. Graft replaces fixed sleeps with bounded controller-side polling (`WaitOptions`) paired with agent-side WPF `Dispatcher` synchronization (`WpfDispatch.Idle`). After layout mutations such as scrolling a virtualized row into view, the agent flushes pending layout and queued dispatcher work before inspecting bounds or display text.

Default timeouts reflect operation cost: 5 seconds before an action resolves, 10 seconds for `Expect` assertions, and 30 seconds for launch plus handshake.

### Virtualized time and off-UI-thread pacing

Features built on timestamps, debounces, or toast expiration become flaky when tests wait on wall-clock time. `GraftClock` implements `TimeProvider` so `GRAFT_TEST` builds can pin time (`SetFixedTimeAsync`), jump forward deterministically (`AdvanceTimeAsync`), and restore real time (`ResetClockAsync`) without sleeping. In non-`GRAFT_TEST` builds, `GraftClock.Current` returns `TimeProvider.System` with zero test overhead.

By contrast, when a test explicitly wants a real `DispatcherTimer` debounce or hover animation to run during input, immediate calls like `SetValueAsync` finish too fast. Human-paced actions (`TypeHumanAsync`, `ClickHumanAsync`, `DoubleClickHumanAsync`, `DragHumanAsync`, `WheelHumanAsync`) compute waits off the UI thread so the WPF dispatcher keeps pumping timers and animations between characters or pointer steps.

### Modal windows and Harmony OS dialog seams

A plain `InvokeAsync` on a button whose handler calls `Window.ShowDialog()` blocks the UI thread until the modal closes, which stalls the RPC reply. `InvokeOpeningWindowAsync` separates starting the click from waiting for the newly opened window so tests can drive the dialog immediately.

Native Windows dialogs (`OpenFileDialog`, `SaveFileDialog`, `OpenFolderDialog`, `MessageBox`, WinForms dialogs, and Windows API Code Pack dialogs) run inside OS modal loops outside the WPF visual tree. `WpfGraft.Use()` installs Harmony patches (`CommonItemDialogPatch`, `MessageBoxPatch`, `CommonFileDialogPatch`, `WinFormsDialogPatch`) once per process. When a test arms a response (`ArmOpenFileAsync`, `ArmSaveFileAsync`, `ArmOpenFolderAsync`, `ArmMessageBoxAsync`), the patch intercepts the dialog call and returns the armed result without opening a native modal window. When no arm is pending, the patch falls through untouched to the original OS dialog. Patches stay installed for the process lifetime because each test launch uses a dedicated app process.

## First-failure diagnostics and passive observation

When a test fails on CI, rerunning it rarely reproduces a race. Graft attaches context to `GraftException.Report` (`FailureReport`) on the first failure:

- `Step`, `StepPath`, and `StepDescription` name the exact API call and active `StepAsync` or `BeginStep` breadcrumb.
- `Expected`, `Actual`, and `TimedOut` capture the mismatch or timeout reason.
- `RecentOperations` keeps up to 32 recent actions oldest first, with redacted inputs replaced by `[redacted]`.
- `Tree` and `TreeDiff` compare the failure-time visual tree against the last successful snapshot (`Added`, `Removed`, and `Changed`).
- `HealingCandidates` holds up to 5 ranked alternate selectors when element resolution failed.
- `ScreenshotPath` points to `%TEMP%\graft-fail-<guid>.png` when capture succeeded.
- `AppDiagnostics` carries buffered WPF binding trace errors, dispatcher exceptions, and unhandled exceptions collected by `WpfAppDiagnostics` into a ring buffer (`DefaultCapacity = 256`).

Observation inside `WpfAppDiagnostics` is strictly passive. It never swallows exceptions or sets `Handled = true`, so app error-handling behavior matches production. When you want a visual replay across both passing and failing steps, `TimelineOptions` records numbered frames, `timeline.json`, and a self-contained `index.html` viewer, and `TimelineRetention.OnFailure` discards artifacts automatically on passing runs.

## Atomic single-frame capture and annotation pipeline

Annotation tools that take a screenshot first and query element coordinates in a second call drift whenever layout updates, DPI scaling, or animations move controls between the two calls. `WpfScreenshotProvider` eliminates drift by capturing the rendered window bitmap, every target element's pixel bounds, and up to 512 visible leaf UI obstacle rectangles (`MaxObstacles = 512`) inside the same UI `Dispatcher` frame. Bitmap sizes are capped at 16,384 pixels per side and 256 MiB per buffer.

From that single capture, `Graft.Docs` transforms coordinates and renders outputs in one pipeline.

```mermaid
flowchart LR
  Frame["Single UI dispatcher frame: PNG + target bounds + up to 512 leaf obstacles"]
  Transform["Pure-managed crop and canvas padding (shift all coordinates)"]
  Layout["CalloutLayoutEngine.ComputeLayout (Strict default or BestEffort)"]
  Svg["SvgRenderer: vector SVG overlay (visual-only redaction)"]
  Sidecar["SidecarJson: .graft.json v1 metadata"]
  Skia["SkiaAnnotationRenderer: baked PNG (destructive pixel redaction)"]

  Frame --> Transform --> Layout
  Layout --> Svg
  Layout --> Sidecar
  Layout --> Skia
```

Three design decisions shape the output layer:

- **Zero native dependencies in `Graft.Core` and `Graft.Docs`.** Cropping and canvas padding operate directly on PNG bytes through pure-managed `PngCodec`, shifting every target rectangle and obstacle by the exact same offset. Only callers that need rasterized overlays or pixel-level redaction install `Graft.Docs.Skia`.
- **Fail-fast collision-free layout.** `CalloutLayoutEngine.ComputeLayout` defaults to `AnnotationLayoutMode.Strict`. When no placement avoids overlapping obstacles or clipping outside canvas bounds, it throws `AnnotationLayoutException` naming the blocking obstacle count and canvas size instead of silently producing an unreadable image. Callers may opt into `AnnotationLayoutMode.BestEffort` to accept minimum-penalty placement.
- **Explicit redaction boundary.** `SvgRenderer` draws an opaque rectangle on top of the image, which is visual masking only because the underlying pixels stay inside the linked PNG or base64 data URI. `SkiaAnnotationRenderer` decodes the bitmap and permanently overwrites redacted pixels (`Solid`, `Blur`, or `Pixelate`) before encoding the baked PNG.

Here is the vector SVG output generated from `SampleWpfApp` by `tools/generate-doc-assets.ps1`:

![Vector SVG annotation overlay](../assets/workbench-annotated.svg)

## Related pages

- [Documentation annotation API](../reference/docs-annotation-api.md) lists all annotation specs, theme tokens, and the `v: 1` sidecar schema.
- [Control time, waits, and transients](../how-to/control-time-waits-and-transients.md) shows `GraftClock` and wait overrides.
- [Diagnose failures and record timelines](../how-to/diagnose-failures-and-record-timelines.md) shows failure reports, timelines, and baseline screenshot diffs.
