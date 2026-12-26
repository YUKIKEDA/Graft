# 決定性、診断機能、ビジュアル注釈

UI のエンドツーエンドテストが不安定になる原因はたいてい決まっています。非同期描画、実時間タイマー、OS のモーダルダイアログ、遮蔽や位置ずれのあるスクリーンショットです。Graft はこれらをアプリプロセス内部で直接扱い、初回失敗時の構造化診断を残し、ドキュメント用の注釈も同じビジュアルフレームから生成します。

実践的なレシピは [時間・待機・一時要素を制御する](../how-to/control-time-waits-and-transients.md)、[失敗の診断とタイムラインの記録](../how-to/diagnose-failures-and-record-timelines.md)、[注釈付きドキュメントスクリーンショットを撮る](../tutorials/capture-annotated-documentation-screenshots.md) をご覧ください。

## よくある不安定要因の解消

### ポーリングとディスパッチャーアイドルフラッシュの組み合わせ

固定値の `Task.Delay` は、高速なマシンでは待ち時間が無駄になり、高負荷な CI 上では早くタイムアウトしてしまいます。Graft では固定スリープの代わりに、コントローラー側の上限付きポーリング（`WaitOptions`）とエージェント側の WPF `Dispatcher` 同期（`WpfDispatch.Idle`）を組み合わせます。仮想化行のスクロールなどレイアウトが変わる操作の後は、未処理のレイアウト計算とキューに積まれたディスパッチャー処理をフラッシュしてから、座標や表示テキストを読み取ります。

既定のタイムアウトは操作の重さに合わせて決めています。アクション対象の解決は 5 秒、`Expect` アサーションは 10 秒、起動とハンドシェイクは 30 秒です。

### 仮想時間と UI スレッド外での入力ペーシング

タイムスタンプ、デバウンス、トーストの自動消去など実時間に依存する機能は、壁時計を待つとテストが不安定になります。`GraftClock` は `TimeProvider` を実装しており、`GRAFT_TEST` ビルドならスリープせずに時刻の固定（`SetFixedTimeAsync`）、決定的な進行（`AdvanceTimeAsync`）、実時間への復帰（`ResetClockAsync`）が行えます。`GRAFT_TEST` 以外のビルドでは、`GraftClock.Current` はそのまま `TimeProvider.System` を返すため、テスト用のオーバーヘッドはかかりません。

逆に、`DispatcherTimer` のデバウンスやホバーアニメーションを入力中に動かしたいテストでは、`SetValueAsync` のような即時実行だと速く終わりすぎます。人間速度の操作（`TypeHumanAsync`、`ClickHumanAsync`、`DoubleClickHumanAsync`、`DragHumanAsync`、`WheelHumanAsync`）は待機を UI スレッドの外で処理するため、文字入力やポインター移動の合間も WPF ディスパッチャーがタイマーやアニメーションを回し続けます。

### モーダルウィンドウと Harmony による OS ダイアログフック

ハンドラー内で `Window.ShowDialog()` を呼ぶボタンへ通常の `InvokeAsync` を実行すると、モーダルが閉じるまで UI スレッドがブロックされ、RPC の応答が返らなくなります。`InvokeOpeningWindowAsync` はクリックの開始と新規ウィンドウの待機を切り離すことで、開いた直後のダイアログをそのまま操作できるようにします。

ネイティブの Windows ダイアログ（`OpenFileDialog`、`SaveFileDialog`、`OpenFolderDialog`、`MessageBox`、WinForms ダイアログ、Windows API Code Pack ダイアログ）は、WPF ビジュアルツリーの外側にある OS のモーダルループで動作します。`WpfGraft.Use()` はプロセス起動時に 1 度だけ Harmony パッチ（`CommonItemDialogPatch`、`MessageBoxPatch`、`CommonFileDialogPatch`、`WinFormsDialogPatch`）を組み込みます。テスト側から応答を予約しておくと（`ArmOpenFileAsync`、`ArmSaveFileAsync`、`ArmOpenFolderAsync`、`ArmMessageBoxAsync`）、パッチがダイアログ呼び出しを捕捉し、ネイティブウィンドウを開かずに予約済みの結果を返します。予約がないときは元の OS ダイアログへそのまま素通しします。各テスト起動が専用プロセスを使うため、パッチはプロセス終了まで有効なまま残ります。

## 初回失敗時の診断と受動的な監視

CI でテストが落ちたとき、再実行しても競合状態はめったに再現しません。そこで Graft は初回失敗時に `GraftException.Report`（`FailureReport`）へ文脈情報をひとまとめに添付します。

- `Step`、`StepPath`、`StepDescription`: 正確な API 呼び出し名と、有効な `StepAsync` / `BeginStep` のパンくず情報
- `Expected`、`Actual`、`TimedOut`: 不一致の内容やタイムアウトの理由
- `RecentOperations`: 直近最大 32 件の操作履歴（古い順）。マスキング対象の値には `[redacted]` が入る
- `Tree` と `TreeDiff`: 失敗時点のビジュアルツリーと、直前の成功スナップショットとの差分（`Added`、`Removed`、`Changed`）
- `HealingCandidates`: 要素の解決に失敗したとき、順位付けされた代替セレクターを最大 5 件保持
- `ScreenshotPath`: キャプチャに成功した場合の `%TEMP%\graft-fail-<guid>.png` パス
- `AppDiagnostics`: `WpfAppDiagnostics` がリングバッファ（`DefaultCapacity = 256`）に集めた WPF バインディングのトレースエラー、ディスパッチャー例外、未処理例外

`WpfAppDiagnostics` による監視は徹底して受動的です。例外を握りつぶしたり `Handled = true` を立てたりしないため、アプリ自身のエラー処理は本番と同じに保たれます。成功・失敗のどちらのステップも含めて視覚的に振り返りたい場合は、`TimelineOptions` を使うと連番フレーム、`timeline.json`、自己完結型の `index.html` ビューアーを記録できます。`TimelineRetention.OnFailure` を指定すれば、成功した実行の成果物は自動的に破棄されます。

## 同一フレームのアトミックなキャプチャと注釈パイプライン

先にスクリーンショットを撮り、次の呼び出しで要素座標を取る注釈ツールは、その間にレイアウト更新・DPI スケーリング・アニメーションでコントロールが動くと座標がずれます。`WpfScreenshotProvider` は、描画済みのウィンドウビットマップ、対象要素のピクセル座標、最大 512 件の可視リーフ UI 障害物矩形（`MaxObstacles = 512`）を同じ UI `Dispatcher` フレーム内でまとめて取得し、このずれをなくします。ビットマップサイズは 1 辺 16,384 ピクセル、バッファ全体で 256 MiB が上限です。

その 1 回のキャプチャから、`Graft.Docs` が座標変換と出力描画を単一のパイプラインで処理します。

```mermaid
flowchart LR
  Frame["単一の UI ディスパッチャーフレーム: PNG + 対象座標 + 最大 512 個のリーフ障害物"]
  Transform["純マネージドのトリミングと余白追加 (全座標を同じ量だけ平行移動)"]
  Layout["CalloutLayoutEngine.ComputeLayout (既定は Strict、任意で BestEffort)"]
  Svg["SvgRenderer: ベクター SVG オーバーレイ (視覚のみのマスキング)"]
  Sidecar["SidecarJson: .graft.json v1 メタデータ"]
  Skia["SkiaAnnotationRenderer: 焼き込み PNG (破壊的なピクセルマスキング)"]

  Frame --> Transform --> Layout
  Layout --> Svg
  Layout --> Sidecar
  Layout --> Skia
```

出力層の設計は、次の 3 つの判断に基づいています。

- **`Graft.Core` と `Graft.Docs` はネイティブ依存を持たない。** トリミングとキャンバスの余白追加は、純マネージドな `PngCodec` で PNG バイト列を直接処理し、すべての対象矩形と障害物を同じオフセット分だけ平行移動します。ラスタライズ済みのオーバーレイやピクセル単位のマスキングが必要な場合だけ、`Graft.Docs.Skia` をインストールする構成です。
- **衝突のないレイアウトをフェイルファストで守る。** `CalloutLayoutEngine.ComputeLayout` の既定値は `AnnotationLayoutMode.Strict` です。障害物との重なりやキャンバス外への切り抜きを避けられない場合、読めない画像を黙って出すのではなく、障害物数とキャンバスサイズを添えた `AnnotationLayoutException` を送出します。最小ペナルティでの配置を受け入れたい場合のみ、明示的に `AnnotationLayoutMode.BestEffort` を指定できます。
- **マスキングの境界を明示する。** `SvgRenderer` は画像の上に不透明な矩形を重ねて描くだけであり、リンク先の PNG や base64 データ URI 内には元のピクセルが残ります（視覚のみのマスキング）。一方、`SkiaAnnotationRenderer` はビットマップをデコードし、`Solid`・`Blur`・`Pixelate` で該当ピクセルを永久に上書きしてから焼き込み PNG をエンコードします。

`tools/generate-doc-assets.ps1` で `SampleWpfApp` から生成したベクター SVG の出力例は次のとおりです。

![ベクター SVG の注釈オーバーレイ](../../../../../../docs/guide/assets/workbench-annotated.svg)

## 関連ページ

- [ドキュメント注釈 API](../reference/docs-annotation-api.md): 全注釈スペック、テーマトークン、`v: 1` サイドカースキーマ
- [時間・待機・一時要素を制御する](../how-to/control-time-waits-and-transients.md): `GraftClock` と待機設定の上書き例
- [失敗の診断とタイムラインの記録](../how-to/diagnose-failures-and-record-timelines.md): 失敗レポート、タイムライン、ベースラインスクリーンショット比較の使い方
