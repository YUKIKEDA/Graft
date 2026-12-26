# ウィンドウ・ポップアップ・OS ダイアログを扱う

複数の WPF ウィンドウを切り替え、`ToolTip` や `ContextMenu` を検証します。組み込みの OS ダイアログ差し替え（seam）を事前にセットしてモーダルピッカーでテストが止まらないようにし、必要ならカスタムダイアログライブラリにもフックを登録します。

## ウィンドウを開く・切り替える・待つ

ボタンクリックでモーダルダイアログ（`ShowDialog`）が開く場合、通常の `InvokeAsync` はダイアログが閉じるまでブロックすることがあります。代わりに `InvokeOpeningWindowAsync` を使ってください。`BeginInvoke` で操作をキューに積み、新しいウィンドウを待ってから操作対象ウィンドウを自動で切り替えます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#open-and-switch-window -->
```csharp
WindowInfo? settings = await app.GetByAutomationId("OpenSettingsButton").InvokeOpeningWindowAsync();
await app.GetByAutomationId("ThemeCombo").SelectAsync("Dark");
await app.GetByAutomationId("CloseSettingsButton").InvokeAsync();
await app.WaitForWindowClosedAsync(title: "Settings");

IReadOnlyList<WindowInfo> windows = (await app.ListWindowsAsync()).Windows;
await app.SwitchToWindowAsync(windows[0].WindowId);
```

バックグラウンド処理やメニュー操作から非同期にウィンドウが開く場合は、`title` や `automationId`（または両方）を指定して待機します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#wait-for-existing-window -->
```csharp
WindowInfo child = await app.WaitForWindowAsync(TimeSpan.FromSeconds(15), title: "Export Progress", switchTo: true);
await app.GetByAutomationId("CancelExportButton").InvokeAsync();
await app.WaitForWindowClosedAsync(TimeSpan.FromSeconds(10), title: child.Title);
```

ウィンドウ識別子（`WindowInfo.WindowId`）はセッション内限りで有効であり、プロセスを再起動すると変わりえます。操作対象ウィンドウを切り替えると、ツリー差分のベースラインはクリアされます。

## ウィンドウをアクティブ化・サイズ変更・移動・状態変更する

現在の対象ウィンドウ（または明示的に指定した `windowId`）をデバイス非依存ピクセル単位で配置・サイズ変更します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#window-geometry-and-state -->
```csharp
await app.ActivateWindowAsync();
await app.ResizeWindowAsync(1280, 720);
await app.MoveWindowAsync(100, 80);
await app.SetWindowStateAsync(WindowStates.Maximized);
await app.SetWindowStateAsync(WindowStates.Normal);
```

`ActivateWindowAsync` を呼んでも、クエリや操作の対象ウィンドウ自体は切り替わりません。

## ToolTip と ContextMenu を検査する

表示中の `ToolTip`、`Popup`、`ContextMenu` のオーバーレイはビジュアルツリープロバイダーが走査し、画面座標系でウィンドウや要素のスクリーンショットにも合成されます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#tooltips-and-context-menus -->
```csharp
await app.GetByAutomationId("InfoIcon").HoverAsync();
await app.GetByAutomationId("InfoIcon").ExpectToolTipAsync("More details");

await app.GetByAutomationId("DocumentRow").RightClickAsync();
await app.GetByAutomationId("RowContextMenu").SelectMenuAsync("ActionsMenu/ArchiveItem");
```

`ExpectToolTipAsync` は要素自身に開いている `ToolTip` の文字列を検査します。

## 組み込みのファイル・フォルダーダイアログを事前設定する

`WpfGraft.Use()` はプロセスにつき 1 回、次のダイアログに対する Harmony の差し替えをインストールします。

- WPF の `Microsoft.Win32.OpenFileDialog`、`SaveFileDialog`、`OpenFolderDialog`。
- Windows API Code Pack の `CommonOpenFileDialog`、`CommonSaveFileDialog`（遅延ロードされるアセンブリを含む）。
- WinForms の `OpenFileDialog`、`SaveFileDialog`、`FolderBrowserDialog`（遅延ロードされるアセンブリを含む）。

トリガーボタンを押す前に次のダイアログ応答を事前設定（arm）します。新しい WPF ウィンドウは開かないため、`InvokeOpeningWindowAsync` には `waitForNewWindow: false` を渡してください。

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

各ダイアログ設定は 1 回使い切りで、種別ごと（`OpenFile`、`SaveFile`、`OpenFolder`）に独立しています。WPF の `CommonItemDialog` で設定が消費されると、`CheckFileExists`、`CheckPathExists`、`DefaultExt`、`AddExtension` はバイパスされるため、ディスク上に実ファイルを作らなくてもテスト用の仮パスを渡せます。事前設定されていない呼び出しは実際の OS ダイアログへそのまま渡ります。

その他の結果には `ArmSaveFileAsync`、`ArmOpenFileCancelAsync`、`ArmOpenFolderCancelAsync` を使います。

## `MessageBox` 呼び出しを事前設定して検査する

`WpfGraft.Use()` は `MessageBoxResult` を返す `System.Windows.MessageBox.Show` オーバーロードもインターセプトします。応答として `None`、`OK`、`Cancel`、`Yes`、`No` のいずれかを事前設定できます（大文字・小文字は区別しません）。

<!-- sample: tests/Graft.Guide.Tests/Snippets/HowToPart1Snippets.cs#arm-message-box -->
```csharp
await app.ArmMessageBoxAsync("Yes");
await app.GetByAutomationId("DeleteItemButton").InvokeOpeningWindowAsync(waitForNewWindow: false);

MessageBoxCapture? captured = await app.GetLastMessageBoxAsync();
PendingDialogArmsResult pending = await app.GetPendingDialogArmsAsync();
await app.ExpectDialogConsumedAsync();
```

- `GetLastMessageBoxAsync` は直近でインターセプトした呼び出しの `Text`、`Caption`、`Button`、`Icon` を返します（未発生なら `null`）。
- `GetPendingDialogArmsAsync` は未消費の事前設定を消費せずに確認します。
- `ExpectDialogConsumedAsync` は、未消費の事前設定が 1 つでも残っているとコード `expect.failed` の `GraftException` をスローします。

## カスタムダイアログフックを登録する

組み込みパッチの対象外となるサードパーティ製ピッカーには、対象アプリの `#if GRAFT_TEST` 内で `WpfDialogHooks` を使って Harmony の prefix を登録します。メソッドは `RegisterOpenFolder`、`RegisterOpenFile`、`RegisterSaveFile` の 3 つです。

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

対応する事前設定が待機中であれば、Graft がそれを消費して `DialogHookResult`（`Canceled`、`Paths`、`Path`）付きでコールバックを呼び、元のメソッドはスキップします。待機中の設定がなければ、元のメソッドがそのまま実行されます。

組み込みパッチは残したままカスタムフックだけを外すには、`WpfDialogHooks.Clear()` を呼び出してください。

## 関連リファレンス

- [Core API](../reference/core-api.md) では、`GraftSession` の全ウィンドウ操作・ダイアログ事前設定メソッドを一覧にしています。
- [Instrumentation API](../reference/instrumentation-api.md) では、`WpfDialogHooks`、`DialogHookResult`、`DialogArm`、`MessageBoxArm` を説明しています。
- [Packages and MSBuild](../reference/packages-and-msbuild.md) では、`WpfDialogHooks` に対する `GRAFT001` の保護を説明しています。
