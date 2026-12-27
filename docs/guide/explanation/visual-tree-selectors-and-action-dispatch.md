# Visual tree, selectors, and action dispatch

Graft avoids UI Automation COM walks by reading the live WPF visual tree on the application dispatcher, scoring candidates on the controller side, and dispatching actions through a four-stage fallback chain. This page explains how tree snapshots handle overlays, virtualization, and embedded web views, how selector scoring and self-healing stay conservative, and why physical input remains the last resort.

For query examples and control recipes, see [Select and filter elements](../how-to/select-and-filter-elements.md), [Interact with controls and input](../how-to/interact-with-controls-and-input.md), and [Work with DataGrid and virtualized lists](../how-to/work-with-datagrid-and-virtualized-lists.md).

## Visual tree normalization and overlays

`WpfUiTreeProvider` walks the active WPF `Window` on the UI `Dispatcher` and builds a normalized `TreeNode` snapshot bounded by `depth` and `maxNodes`. Each node carries its runtime id, `AutomationId`, `Name`, `ControlType`, `Value`, visibility and enabled flags, and bounding rectangle.

Real WPF apps place interactive elements outside the main window visual root. Open `Popup` controls, `ToolTip` popups, and `ContextMenu` menus live in separate `PresentationSource` roots, so the walker traverses those open popup roots alongside the target window. Tests can hover to inspect a tooltip or right-click to pick a context menu item without switching window handles.

Virtualized controls such as `ListBox`, `ListView`, `TreeView`, and `DataGrid` only create visual item containers for rows currently inside the viewport. A raw visual tree snapshot therefore cannot see off-screen rows. Graft handles virtualization explicitly on container-aware actions:

- `ScrollIntoViewAsync` realizes the requested item container before returning its identity.
- Condition-based `DataGrid` operations (`rowWhere` and `selectRow` with `match`) scan rows `0` through `Items.Count - 1`, skipping `CollectionView.NewItemPlaceholder`, scroll each row and column into view, flush layout and dispatcher idle work, and compare display text using ordinal matching (`exact` or `contains`).

## `HwndHost` airspace versus `WebView2` CDP merging

WPF renders inside a DirectX surface, while Win32 and WinForms controls hosted through `HwndHost` own separate native child HWNDs (known as WPF airspace). A WPF visual tree walker sees the `HwndHost` wrapper element itself, not native child buttons or text boxes inside it.

`Microsoft.Web.WebView2.Wpf.WebView2` is the supported exception. Rather than adding a hard NuGet dependency on WebView2 packages, `ReflectionWebView2CdpBridge` detects `WebView2` controls by full type name and invokes `CoreWebView2` DevTools Protocol (CDP) methods through reflection with a 15-second timeout (`DefaultCdpTimeout`).

Notice how `WpfUiTreeProvider.GetTreeAsync` avoids deadlocking the UI thread:

1. Capture the WPF visual tree snapshot and collect initialized `WebView2` hosts on the UI `Dispatcher`.
2. Release the UI thread so `CoreWebView2` COM callbacks can pump on the dispatcher.
3. Query DOM subtrees off-dispatcher via CDP, map DOM nodes into synthetic `TreeNode` entries registered in `WebView2DomRegistry`, and merge them under their `WebView2` host node.

Once merged, basic `invoke` and `setValue` actions route through `WebView2CdpActions` when a selector resolves to a registered DOM node. General non-WebView2 `HwndHost` controls remain visible only as the host element.

## Selector scoring and bounded self-healing

Controllers resolve selectors against the returned `TreeNode` snapshot using fixed integer weights defined in `SelectorWeights`:

| Criterion | Weight | Behavior |
| --- | --- | --- |
| `AutomationId` | `100` | Exact match; exceeds the threshold alone. |
| `Name` | `60` | Exact match; reaches the threshold alone. |
| `ControlType` | `60` | Exact match; reaches the threshold alone. |
| `NearAutomationId` | `20` | Ancestor hint; breaks ties and adds context, never sufficient alone. |
| Acceptance threshold | `60` | Minimum score required to accept a candidate. |

Structural filters (`Child`, `Descendant`, `Sibling`, `Has`, `HasText`, `First`, `Last`, and `Nth`) narrow candidate sets before resolution. When multiple candidates tie for the best score, resolution throws `element.ambiguous` rather than guessing.

When resolution finds no match, `SelectorHealer` builds up to `5` (`MaxCandidates`) ranked suggestions for `FailureReport.HealingCandidates` from two pools:

- Relaxed candidates (`relaxed`) drop one or more criteria from the original selector (for example matching `Name` + `ControlType` after an `AutomationId` rename).
- Stable-identity candidates (`stableIdentity`) match live nodes using `Name` + `ControlType` + nearest `AutomationId` ancestor.

Auto-retry during a failing query is intentionally strict. `SelectorHealer.TryGetAutoHeal` returns a healed selector at most once, and only when every condition holds:

- The failed selector contains no relational filter (`HasFilter` is `false`), because dropping criteria from a filtered query could alter relational intent.
- Only `relaxed` candidates are eligible; `stableIdentity` suggestions are report-only because they share no criteria with the failed selector and could redirect a single-criterion query to an unrelated control.
- Exactly one top-scoring relaxed candidate exists, its score is at least `60`, and the resolved node has a non-empty `AutomationId`.

If any check fails, Graft does not retry with a guess. It fails with `element.notFound` and attaches the candidate list to `FailureReport`.

## Four-stage action dispatch

Inside `Graft.Instrumentation.Wpf`, action providers follow a predictable order from most direct and reliable to most physical.

```mermaid
flowchart TD
  Req["Wire action request (for example invoke, setValue, toggle)"]
  Resolve["Resolve element on WPF Dispatcher (or WebView2 DOM registry)"]
  Custom{"Stage 1: WpfControlActions handler returns true?"}
  Done["Action complete"]
  Native{"Stage 2: Native WPF control API succeeds?"}
  Peer{"Stage 3: AutomationPeer pattern succeeds?"}
  Input["Stage 4: SendInput physical keyboard or mouse fallback"]

  Req --> Resolve --> Custom
  Custom -- "Yes" --> Done
  Custom -- "No" --> Native
  Native -- "Yes" --> Done
  Native -- "No" --> Peer
  Peer -- "Yes" --> Done
  Peer -- "No" --> Input --> Done
```

1. **Custom handler (`WpfControlActions`).** Commercial control suites (such as Telerik, DevExpress, or Syncfusion) often expose domain methods that standard WPF base classes do not know. If a registered handler returns `true`, dispatch stops immediately; returning `false` falls through to stage 2.
2. **Native WPF control API.** Standard actions call control APIs directly on the UI dispatcher (for example raising `Button.Click`, setting `TextBox.Text`, toggling `ToggleButton.IsChecked`, or scrolling `ItemsControl` containers). Native calls avoid cursor movement and foreground focus requirements.
3. **`AutomationPeer` pattern.** Custom controls that implement WPF UIA patterns (`IInvokeProvider`, `IValueProvider`, `IToggleProvider`, `IExpandCollapseProvider`) work even when they do not derive from standard control types.
4. **Physical `SendInput`.** Actions that inherently model physical input (hover, right-click, double-click, drag, mouse wheel, human-paced typing, key chords) or controls lacking native and peer hooks fall back to Win32 `SendInput`.

Because stage 4 injects real OS input events into the active desktop, tests that reach `SendInput` require an unlocked, interactive Windows session and cannot run concurrently across multiple launched app windows. That is why full-solution test runs use `dotnet test Graft.slnx -m:1` and single-assembly suites serialize through a `Graft.TestUtilities` xUnit collection.

## Related pages

- [Core API](../reference/core-api.md) documents `Selector`, `ElementQuery`, and `DragOptions`.
- [Extend custom controls and connect to running apps](../how-to/extend-custom-controls-and-connect-to-running-apps.md) shows `WpfControlActions` registration.
- [Reuse sessions and serialize UI tests](../how-to/reuse-sessions-and-serialize-ui-tests.md) explains `GraftAppFixture` serialization.
