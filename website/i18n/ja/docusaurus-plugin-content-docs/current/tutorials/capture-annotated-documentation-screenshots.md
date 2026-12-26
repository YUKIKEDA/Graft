# 注釈付きドキュメントスクリーンショットを撮影する

このチュートリアルでは、同じ UI ディスパッチャーフレーム内で要素境界を計測した WPF ウィンドウのスクリーンショットを撮影し、SVG オーバーレイ、`.graft.json` サイドカーファイル、マスキング焼き込み済み PNG を出力します。

![注釈付きの SampleWpfApp ワークベンチスクリーンショット](../../../../../../docs/guide/assets/workbench-annotated.png)

## 出力形式を選ぶ

Graft は 1 つの `AnnotatedScreenshot` から用途の異なる 3 種類の出力を生成します。

| 出力 | パッケージ | 動作 |
| --- | --- | --- |
| SVG オーバーレイ（`.svg`） | `Graft.Docs` | リンクまたは埋め込み PNG の上に、ベクターのハイライト、吹き出し、バッジ、矢印、表示上のみのマスキングボックスを描画します。 |
| サイドカー JSON（`.graft.json`） | `Graft.Docs` | スキーマ `v: 1` で画像メタデータ、解決済みのピクセル境界、テーマトークン、クロップ、キャンバス余白、注釈データを後続ツール向けに保存します。 |
| 焼き込み済み PNG（`.png`） | `Graft.Docs.Skia` | SkiaSharp で PNG をデコードし、RGBA8888 ビットマップ上のマスキング対象ピクセルを恒久的に上書きしたうえで、注釈を描画して単体の PNG にエンコードします。 |

> **セキュリティ境界:** SVG のマスキングは見た目上の遮蔽にすぎません。元のピクセルはリンク先 PNG に残りますし、`embedPng` を `true` にした場合も base64 の `data:image/png;base64,...` URI 内にそのまま含まれます。機密ピクセルを共有前に完全除去する必要がある場合は、必ず `Graft.Docs.Skia` の焼き込み済み PNG 出力を使ってください。

`v: 1` サイドカースキーマとマスキングの詳細は[ドキュメント注釈 API](../reference/docs-annotation-api.md)を参照してください。

## 1. 注釈パッケージをインストールする

テストプロジェクトまたはドキュメント撮影用プロジェクトに `Graft.Docs` を追加します。焼き込み済み PNG 出力や破壊的マスキングが必要な場合は `Graft.Docs.Skia` も追加してください。

```powershell
dotnet add MyApp.Tests/MyApp.Tests.csproj package Graft.Docs
dotnet add MyApp.Tests/MyApp.Tests.csproj package Graft.Docs.Skia
```

両方のパッケージが `MyApp.Tests.csproj` に記載されていれば準備完了です。

## 2. SVG オーバーレイと `.graft.json` サイドカーを撮影する

アクティブな `GraftSession` に対して `CaptureAnnotatedScreenshotAsync` を呼びます。Graft は対象セレクターをインプロセスエージェントへ送り、スクリーンショット描画と同じフレームで各要素の境界を測るため、画像とオーバーレイがずれません。

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#docs-capture-svg-and-sidecar -->
```csharp
var annotated = await app.CaptureAnnotatedScreenshotAsync(shot =>
    shot.WithImagePath("workbench.png")
        .WithBackground("theme")
        .WithCanvasPadding(24, "#F1F5F9")
        .Highlight("AddRowButton", spotlight: true)
        .NumberedStep("AddRowButton", step: 1)
        .Callout("DatasetGrid", "Rows appear here", CalloutPlacement.Top, CalloutStyle.Leader)
        .Arrow("AddRowButton", "DatasetGrid", "Adds a row")
);

await annotated.Screenshot.SaveAsync(rawPngPath);
await annotated.SaveSvgAsync(svgPath, embedPng: false, sidecarPath: sidecarPath, version: SvgVersion.Svg20);
```

吹き出しやバッジが含まれていると、Graft は表示中のリーフ UI 要素の境界を自動収集し、それらを避けて吹き出しを配置します。既定のレイアウトモードは `AnnotationLayoutMode.Strict` のため、コントロールと重ならずに置けない吹き出しがある場合は黙って重ねず `AnnotationLayoutException` をスローします。

撮影を実行すると、ディスク上に 3 つのファイルが作られます。

- `rawPngPath`（`workbench.png`）: 四辺に 24 px の `#F1F5F9` 余白を付けたキャプチャ画像。
- `svgPath`: SVG 2.0 の `href` 属性で `workbench.png` を参照し、ベクター注釈を重ねたファイル。
- `sidecarPath`（`.graft.json`）: `v: 1`、`image`、`bounds`、`theme`、`annotations` を収めたメタデータ。

## 3. 破壊的マスキング付きの焼き込み済み PNG を描画する

API トークンなどの機密テキストが画面に映るときは、対象要素にマスキングを指定して `SkiaAnnotationRenderer` で焼き込み済み PNG を出力します。そのようなスクリーンショットでは、元の PNG や SVG オーバーレイを公開しないでください。

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#docs-capture-baked-png-redaction -->
```csharp
var highlight = new HighlightOptions(Spotlight: false, BorderPlacement: HighlightBorderPlacement.Outside, BorderOffsetPx: 2);
var annotated = await app.CaptureAnnotatedScreenshotAsync(shot =>
    shot.WithImagePath("settings-redacted.png")
        .WithBackground("theme")
        .WithCropToAnnotations(paddingPx: 24)
        .Highlight("SettingsSaveButton", highlight)
        .Redact("SettingsApiTokenBox", RedactionMode.Solid)
        .Callout("SettingsSaveButton", "Saves settings", CalloutPlacement.Top, CalloutStyle.Tag)
);

var renderer = new SkiaAnnotationRenderer();
await annotated.SaveBakedPngAsync(renderer, bakedPngPath, sidecarPath);
```

`WithCropToAnnotations(paddingPx: 24)` は、全注釈を囲む外接矩形に各辺 24 px の余白を足した範囲へ画像を切り抜きます。`SkiaAnnotationRenderer` は `RedactionMode.Solid`、`RedactionMode.Blur`、`RedactionMode.Pixelate` に対応しています。

撮影後に `bakedPngPath` を開くと、`SettingsApiTokenBox` が不透明な単色矩形で恒久的に塗りつぶされ、`SettingsSaveButton` には外側 2 px オフセットのハイライト枠とタグ型吹き出しが付いた切り抜き済み PNG が表示されます。

## 4. シナリオ JSON から注釈付き撮影を実行する

同じ注釈定義は `screenshot` ステップ内でも宣言的に書けます。`annotations` が空でないときは、`format` に `bakedPng` または `svg` を指定してください。

<!-- scenario-sample -->
```json
{
  "v": 1,
  "name": "Capture workbench screenshot",
  "steps": [
    {
      "action": "launch",
      "appPath": "SampleWpfApp/SampleWpfApp.csproj",
      "configuration": "GraftTest",
      "timeoutSeconds": 90
    },
    {
      "action": "screenshot",
      "path": "artifacts/workbench-annotated.png",
      "sidecarPath": "artifacts/workbench-annotated.graft.json",
      "format": "bakedPng",
      "background": "theme",
      "canvasPadding": 24,
      "canvasBackground": "#F1F5F9",
      "theme": {
        "accentColor": "#2563EB",
        "cornerRadius": 6
      },
      "annotations": [
        {
          "type": "highlight",
          "automationId": "AddRowButton",
          "spotlight": true,
          "borderPlacement": "outside",
          "borderOffsetPx": 2
        },
        {
          "type": "badge",
          "automationId": "AddRowButton",
          "step": 1
        },
        {
          "type": "callout",
          "automationId": "DatasetGrid",
          "label": "Rows appear here",
          "placement": "top",
          "calloutStyle": "leader"
        },
        {
          "type": "arrow",
          "fromAutomationId": "AddRowButton",
          "toAutomationId": "DatasetGrid",
          "label": "Adds a row"
        }
      ]
    }
  ]
}
```

`SkiaAnnotationRenderer` を渡した `DocsScenarioAnnotationWriter` を `ScenarioRunner.RunAsync` に設定します。レンダラーを渡さないまま `format: "bakedPng"` を実行すると、コード `action.failed` の `GraftException` がスローされます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#docs-scenario-writer -->
```csharp
var writer = new DocsScenarioAnnotationWriter(new SkiaAnnotationRenderer());
var scenario = ScenarioJson.ParseFile(scenarioPath);
await ScenarioRunner.RunAsync(scenario, new ScenarioRunOptions { AppPath = appPath, AnnotationWriter = writer });
```

シナリオを実行すると、ハイライト、バッジ、吹き出し、矢印を描いた `artifacts/workbench-annotated.png` と `artifacts/workbench-annotated.graft.json` が生成されます。

## 次のステップ

注釈オプションとテーマトークンの網羅的な一覧は[ドキュメント注釈 API](../reference/docs-annotation-api.md)、クロップと撮影オプションは[Core API](../reference/core-api.md)、`screenshot` ステップの各フィールドは[シナリオ JSON](../reference/scenario-json.md)を参照してください。
