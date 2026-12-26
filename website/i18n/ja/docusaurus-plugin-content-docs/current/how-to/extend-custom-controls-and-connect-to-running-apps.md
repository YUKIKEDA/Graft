# カスタムコントロールを拡張し、起動済みアプリに接続する

サードパーティ製 WPF コントロール向けに独自のアクションハンドラーを登録し、標準で未対応のファイルダイアログに Harmony フックを追加できます。また、すでに起動済みのインストルメント対象プロセスへ `Application.ConnectAsync` で接続することもできます。シグネチャやアナライザールールの詳細は [Instrumentation API](../reference/instrumentation-api.md)、[Core API](../reference/core-api.md)、[Packages and MSBuild](../reference/packages-and-msbuild.md)、[Protocol and error codes](../reference/protocol-and-error-codes.md) を参照してください。

## カスタムコントロールハンドラーを登録する

`WpfControlActions` を使うと、標準の `AutomationPeer` 呼び出しにうまく応答しないカスタムコントロールやベンダー製 WPF コントロールに対して、`invoke`、`setValue`、`toggle` の処理を登録できます。

`Agent`、`WpfGraft`、`WpfControlActions`、`WpfDialogHooks` への呼び出しは、構文ツリー内で `GRAFT_TEST` が定義されていないとアナライザーエラー `GRAFT001` になります。必ず `#if GRAFT_TEST` で囲んでください。

1. `Agent.Start()` を呼ぶ前に `WpfGraft.Use()` を呼び、コントロールハンドラーを登録します。
2. ハンドラーが操作を完了した場合は `true` を返します。
3. Graft 組み込みのネイティブ API、`AutomationPeer`、`SendInput` 経路にフォールバックさせたい場合は `false` を返します。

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

`WpfControlActions` のディスパッチ規則は次のとおりです。

- Graft は対象コントロールの継承チェーンをたどり、代入可能な型のうち最も具体的な型に登録されたハンドラーを実行します。
- 無効化または非表示の要素はカスタムハンドラーに到達しません。
- 単体テストや後処理で登録済みハンドラーをすべて解除する場合は `WpfControlActions.Clear()` を呼びます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#custom-control-clear -->
```csharp
#if GRAFT_TEST
        WpfControlActions.Clear();
#endif
```

## カスタム OS ダイアログをインターセプトする

`WpfGraft.Use()` を呼ぶと、組み込みの Harmony パッチが CommonItemDialog、`MessageBox`、Windows API Code Pack、WinForms のダイアログを自動的にインターセプトします。別のダイアログライブラリを使う場合は、Harmony プレフィックスフックを追加するか、自作ラッパー内で直接待機結果を消費します。

### Harmony プレフィックスフックを追加する

`WpfDialogHooks.RegisterOpenFile`、`RegisterOpenFolder`、`RegisterSaveFile` でダイアログメソッドを登録します。コールバックはダイアログのインスタンス（静的メソッドの場合は `null`）と、`Canceled`、`Paths`、`Path` を持つ `DialogHookResult` を受け取り、パッチ対象メソッドの戻り値として返すべき値を返します。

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

そのダイアログ種別に保留中の予約（arm）がない場合、元のメソッドがそのまま実行されます。

### 自作ラッパー内で予約を消費する

ダイアログのラッパーソースを管理していて Harmony パッチを避けたい場合は、実際のダイアログを開く前に `WpfDialogHooks.TryConsumeOpenFile`、`TryConsumeOpenFolder`、`TryConsumeSaveFile` を呼びます。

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

### カスタムダイアログフックを解除する

`WpfDialogHooks` 経由で登録したカスタムフックを外すには `WpfDialogHooks.Clear()` を呼びます。`WpfGraft.Use()` が導入した組み込みダイアログパッチはプロセス終了まで有効のままです。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#custom-dialog-clear -->
```csharp
#if GRAFT_TEST
        WpfDialogHooks.Clear();
#endif
```

## 起動済みのアプリに接続する

通常のテストでは、一意の名前付きパイプと 128 ビットの接続トークンを生成し、プロセス起動から終了まで管理する `Application.LaunchAsync` を使います。外部のランチャーやデバッガーで対象アプリをすでに起動している場合は、`Application.ConnectAsync` でアタッチします。

1. `-c GraftTest`（または `-p:GraftTest=true`）でビルドしたアプリを、`GRAFT_ENABLE`、`GRAFT_PIPE_NAME`、`GRAFT_CONNECT_TOKEN` を設定して起動します。

```powershell
$env:GRAFT_ENABLE = "1"
$env:GRAFT_PIPE_NAME = "graft-debug-session"
$env:GRAFT_CONNECT_TOKEN = "replace-with-a-random-secret"
.\bin\GraftTest\net8.0-windows\MyApp.exe
```

2. 一致するパイプ名とトークンを使って、診断ツールやテストクライアントから接続します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart2Snippets.cs#connect-running-app -->
```csharp
await using AgentConnection connection = await Application.ConnectAsync(pipeName, token, TimeSpan.FromSeconds(15));
GetTreeResult tree = await connection.GetTreeAsync();
await connection.InvokeAsync("SampleButton");
await connection.ShutdownAsync();
Console.WriteLine($"Root control: {tree.Root.ControlType}");
```

`Application.ConnectAsync` が返すのは `GraftSession` ではなく低レベルの `AgentConnection` です。操作可能性のポーリング、失敗レポートの収集、タイムライン記録は行われません。`GRAFT_CONNECT_TOKEN` には毎回推測できない新しいトークンを生成し、対象アプリとコントローラーは同じ Windows ユーザーアカウントで実行してください。
