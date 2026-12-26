# Select and filter elements

Build stable, unambiguous element queries, traverse related nodes, filter matches, inspect collections, and control timeouts without relying on fragile screen coordinates.

## Pick a base selector

Choose the narrowest selector that uniquely identifies the target element.

- Use `GetByAutomationId` as the default when the element has an automation id.
- Use `GetByName` when only the visible label or display name is stable.
- Use `GetByControlType` as the starting point for scoped queries, filters, or counts.
- Use `GetBy` with a composite `Selector` when you need multiple criteria or an ancestor hint (`NearAutomationId`).

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#basic-selectors -->
```csharp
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
```

In selector scoring, `AutomationId` carries weight `100`, `Name` and `ControlType` each carry `60`, and `NearAutomationId` adds `20`. The acceptance threshold is `60`.

## Narrow matches with relative traversal

Chain relative steps on `ElementQuery` to move from a reliable anchor element to the control you need. Each step returns a new immutable query.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#relative-traversal -->
```csharp
var rowLabel = app.GetByAutomationId("UserRow").ChildByAutomationId("DisplayName");
var nestedBadge = app.GetByAutomationId("Sidebar").Descendant(Selector.ByControlType("TextBlock"));
var rowAction = app.GetByAutomationId("RowStatus").SiblingByAutomationId("DeleteButton");
var firstItem = app.GetByControlType("ListBoxItem").First();
var lastItem = app.GetByControlType("ListBoxItem").Last();
var thirdItem = app.GetByControlType("ListBoxItem").Nth(2);
```

- `Child` and `ChildByAutomationId` inspect direct children only.
- `Descendant` searches strict descendants at any depth.
- `Sibling` and `SiblingByAutomationId` inspect peers that share the same parent.
- `First`, `Last`, and `Nth` pick one match in visual tree order.

## Filter by descendant or text

Use `Has`, `HasText`, or `Filter` on `ElementQuery` to narrow repeated items such as rows, cards, or list entries. `Has` requires a matching strict descendant. `HasText` performs an ordinal substring match against the element's own or descendant `Name` or `Value`.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#filter-elements -->
```csharp
var activeRow = app.GetByControlType("ListBoxItem").HasText("Active").First();
var editableCard = app.GetByControlType("GroupBox").Has(Selector.ByAutomationId("EditButton"));
var targetCard = app.GetByControlType("GroupBox").Filter(has: Selector.ByAutomationId("EditButton"), hasText: "Billing");
```

You can also compose filters directly on `Selector` before passing it to `GetBy`.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#selector-object-filter -->
```csharp
var cardSelector = Selector.ByControlType("GroupBox").Filter(has: Selector.ByAutomationId("SaveButton"), hasText: "Profile");
var headerSelector = new Selector { ControlType = "GroupBox", Child = Selector.ByAutomationId("Header") };
```

Keep two constraints in mind when constructing `Selector` objects directly:

- `Selector.Child` and `Selector.Descendant` are mutually exclusive on the same `Selector` object.
- Nesting across `Has`, `Child`, and `Descendant` cannot exceed `Selector.MaxNestingDepth` (`8`).

To chain multiple `has` or `hasText` predicates, call `ElementQuery.Filter` repeatedly instead of setting the same field twice on one `Selector`.

## Read counts, collections, and instant state

Use collection queries to inspect every current match in tree order, or use instant state probes when you do not want polling.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#query-multiple-elements -->
```csharp
int count = await app.GetByControlType("ListBoxItem").CountAsync();
IReadOnlyList<TreeNode> items = await app.GetByControlType("ListBoxItem").GetAllAsync();
IReadOnlyList<string> names = await app.GetByControlType("ListBoxItem").GetAllNamesAsync();
IReadOnlyList<string?> values = await app.GetByControlType("Slider").GetAllValuesAsync();
bool isVisible = await app.GetByAutomationId("Banner").IsVisibleAsync();
bool isEnabled = await app.GetByAutomationId("SaveButton").IsEnabledAsync();
```

`IsVisibleAsync` and `IsEnabledAsync` check one tree snapshot immediately and return `false` when the element is absent.

## Handle timeouts and ambiguous matches

Override the timeout on a single query with `WithTimeout` (or pass a full `WaitOptions` with `WithWaitOptions`), and use `ExpectCountAsync` to wait for dynamic collections to reach an expected size.

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#disambiguate-with-wait-override -->
```csharp
await app.GetByAutomationId("StatusToast").WithTimeout(TimeSpan.FromSeconds(2)).ExpectVisibleAsync(true);
await app.GetByControlType("ListBoxItem").ExpectCountAsync(3);
```

When an unfiltered selector matches nothing, Graft checks `SelectorHealer.TryGetAutoHeal`. It applies a replacement only if exactly one relaxed candidate uniquely resolves an element with a non-empty automation id. That healed selector lasts for the current call only, so the next call starts from the original selector. Filtered selectors never auto-heal.

If a query matches more than one element and no `First`, `Last`, or `Nth` step is attached, Graft throws `GraftException` with code `element.ambiguous`.

## Related reference

- [Core API](../reference/core-api.md) lists all `Selector`, `TreeSelector`, `SelectorHealer`, `SelectorWeights`, and `ElementQuery` members.
- [Protocol and error codes](../reference/protocol-and-error-codes.md) defines `selector.invalid`, `element.notFound`, and `element.ambiguous`.
