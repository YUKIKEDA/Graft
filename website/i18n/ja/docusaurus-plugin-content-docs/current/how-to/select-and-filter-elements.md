# 要素を選択して絞り込む

壊れやすい画面座標に頼らず、安定した一意の要素クエリを組み立てます。関連ノードの走査、一致結果の絞り込み、コレクションの取得、タイムアウト制御もここで扱います。

## 基本のセレクターを選ぶ

対象要素を一意に特定できる、もっとも条件の狭いセレクターを選びます。

- 自動化 ID が付いている要素には、まず `GetByAutomationId` を使います。
- 表示ラベルや表示名だけが安定している場合は `GetByName` を使います。
- スコープ付きクエリや絞り込み、件数確認の起点には `GetByControlType` を使います。
- 複数条件や祖先ヒント（`NearAutomationId`）が必要な場合は、複合 `Selector` を渡す `GetBy` を使います。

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

セレクターのスコア計算では、`AutomationId` が重み `100`、`Name` と `ControlType` が各 `60`、`NearAutomationId` が `20` を加算します。採用のしきい値は `60` です。

## 相対走査で候補を絞る

安定したアンカー要素から目的のコントロールへ移動するには、`ElementQuery` に相対ステップを連結します。各ステップは新しいイミュータブルなクエリを返します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#relative-traversal -->
```csharp
var rowLabel = app.GetByAutomationId("UserRow").ChildByAutomationId("DisplayName");
var nestedBadge = app.GetByAutomationId("Sidebar").Descendant(Selector.ByControlType("TextBlock"));
var rowAction = app.GetByAutomationId("RowStatus").SiblingByAutomationId("DeleteButton");
var firstItem = app.GetByControlType("ListBoxItem").First();
var lastItem = app.GetByControlType("ListBoxItem").Last();
var thirdItem = app.GetByControlType("ListBoxItem").Nth(2);
```

- `Child` と `ChildByAutomationId` は直接の子要素だけを探します。
- `Descendant` は深さを問わず真の子孫要素を探します。
- `Sibling` と `SiblingByAutomationId` は同じ親を持つ兄弟要素を探します。
- `First`、`Last`、`Nth` はビジュアルツリー順で 1 件を選びます。

## 子孫やテキストで絞り込む

行、カード、リスト項目のような繰り返し要素は、`ElementQuery` の `Has`、`HasText`、`Filter` で絞り込めます。`Has` は条件に合う真の子孫を要求します。`HasText` は要素自身または子孫の `Name` か `Value` に対して、順序付き（ordinal）の部分一致を行います。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#filter-elements -->
```csharp
var activeRow = app.GetByControlType("ListBoxItem").HasText("Active").First();
var editableCard = app.GetByControlType("GroupBox").Has(Selector.ByAutomationId("EditButton"));
var targetCard = app.GetByControlType("GroupBox").Filter(has: Selector.ByAutomationId("EditButton"), hasText: "Billing");
```

`GetBy` に渡す前に、`Selector` 側へ直接フィルターを組み立てることもできます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#selector-object-filter -->
```csharp
var cardSelector = Selector.ByControlType("GroupBox").Filter(has: Selector.ByAutomationId("SaveButton"), hasText: "Profile");
var headerSelector = new Selector { ControlType = "GroupBox", Child = Selector.ByAutomationId("Header") };
```

`Selector` を直接構築するときは、次の 2 つの制約に注意してください。

- 同じ `Selector` 上で `Selector.Child` と `Selector.Descendant` は併用できません。
- `Has`、`Child`、`Descendant` をまたぐネストの深さは `Selector.MaxNestingDepth`（`8`）以下である必要があります。

複数の `has` 条件や `hasText` 条件を重ねたい場合は、1 つの `Selector` に同じフィールドを繰り返し設定せず、`ElementQuery.Filter` を続けて呼び出してください。

## 件数・コレクション・現在状態を読む

ツリー順で全一致要素を調べるにはコレクションクエリを使い、ポーリングせずにその場で状態を見たいときは即時プローブを使います。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#query-multiple-elements -->
```csharp
int count = await app.GetByControlType("ListBoxItem").CountAsync();
IReadOnlyList<TreeNode> items = await app.GetByControlType("ListBoxItem").GetAllAsync();
IReadOnlyList<string> names = await app.GetByControlType("ListBoxItem").GetAllNamesAsync();
IReadOnlyList<string?> values = await app.GetByControlType("Slider").GetAllValuesAsync();
bool isVisible = await app.GetByAutomationId("Banner").IsVisibleAsync();
bool isEnabled = await app.GetByAutomationId("SaveButton").IsEnabledAsync();
```

`IsVisibleAsync` と `IsEnabledAsync` は 1 回のツリースナップショットを即座に確認し、要素が見つからない場合は `false` を返します。

## タイムアウトとあいまい一致を扱う

単一のクエリのタイムアウトだけ変えたいときは `WithTimeout`（`WaitOptions` 全体を渡すなら `WithWaitOptions`）を使います。動的に変化するコレクションが期待件数に達するまで待つには `ExpectCountAsync` が使えます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#disambiguate-with-wait-override -->
```csharp
await app.GetByAutomationId("StatusToast").WithTimeout(TimeSpan.FromSeconds(2)).ExpectVisibleAsync(true);
await app.GetByControlType("ListBoxItem").ExpectCountAsync(3);
```

フィルターなしのセレクターが 0 件だった場合、Graft は `SelectorHealer.TryGetAutoHeal` を確認します。条件を緩めた候補のうち、空でない自動化 ID を持つ要素をただ 1 件だけ一意に特定できた場合に限って置換します。この自動修復はその呼び出し限りで有効で、次の呼び出しは元のセレクターから始まります。フィルター付きセレクターは自動修復されません。

`First`、`Last`、`Nth` のいずれも付けないクエリが複数要素に一致すると、Graft はコード `element.ambiguous` の `GraftException` をスローします。

## 関連リファレンス

- [Core API](../reference/core-api.md) では、`Selector`、`TreeSelector`、`SelectorHealer`、`SelectorWeights`、`ElementQuery` の全メンバーを一覧にしています。
- [Protocol and error codes](../reference/protocol-and-error-codes.md) では、`selector.invalid`、`element.notFound`、`element.ambiguous` を定義しています。
