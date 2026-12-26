# Docs 注釈 API リファレンス

このページでは、`Graft.Docs` および `Graft.Docs.Skia` の公開 API、`.graft.json` バージョン 1 のサイドカースキーマ、および墨消し（リダクション）のセキュリティ境界を一覧にしています。

## `Graft.Docs`

`Graft.Docs` は、マネージドコードのみで構成された注釈モデル、レイアウト配置、SVG レンダリング、シナリオ書き込み、サイドカー JSON シリアライズを提供します。

### キャプチャ、ビルダー、出力の型

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `AnnotatedScreenshot` | `Graft.Docs.AnnotatedScreenshot` | `GetBounds`, `RenderBakedPng`, `ResolveArrowBounds`, `ResolveArrowFromBounds`, `ResolveArrowToBounds`, `ResolveBounds`, `SaveBakedPngAsync`, `SaveSidecarAsync`, `SaveSvgAsync`, `ToSidecar`, `ToSidecarJson`, `ToSvg` | `Annotations`, `AvoidObstacles`, `Background`, `Bounds`, `CanvasBackground`, `CanvasPadding`, `Crop`, `ImagePath`, `LayoutMode`, `Screenshot`, `Theme` |
| `AnnotatedScreenshotBuilder` | `Graft.Docs.AnnotatedScreenshotBuilder` | `Arrow`, `Avoid`, `Badge`, `Build`, `Callout`, `Highlight`, `NumberedStep`, `Redact`, `SaveBakedPngAsync`, `SaveSidecarAsync`, `SaveSvgAsync`, `ToSidecar`, `ToSidecarJson`, `ToSvg`, `WithBackground`, `WithCanvasPadding`, `WithCrop`, `WithCropTargets`, `WithCropToAnnotations`, `WithImagePath`, `WithLayoutMode`, `WithTheme` | なし |
| `CaptureTarget` | `Graft.Docs.CaptureTarget` | `FromAutomationId`, `FromRect`, `FromSelector`, `Union` | `Rect`, `Selector`, `Selectors` |
| `DocsScenarioAnnotationWriter` | `Graft.Docs.DocsScenarioAnnotationWriter` | `WriteAsync` | なし |
| `IAnnotationRenderer` | `Graft.Docs.IAnnotationRenderer` | `RenderPng` | なし |
| `ScreenshotAnnotationExtensions` | `Graft.Docs.ScreenshotAnnotationExtensions` | `Annotate`, `CaptureAnnotatedScreenshotAsync` | なし |
| `SessionScreenshotAnnotator` | `Graft.Docs.SessionScreenshotAnnotator` | `Arrow`, `Avoid`, `Badge`, `Callout`, `Highlight`, `NumberedStep`, `Redact`, `WithAutoObstacles`, `WithBackground`, `WithCanvasPadding`, `WithCrop`, `WithCropTargets`, `WithCropToAnnotations`, `WithDpi`, `WithImagePath`, `WithLayoutMode`, `WithPaddingPx`, `WithTheme` | なし |

### 注釈指定およびスタイルの型

| 型 | 完全名 | メソッド | プロパティ | 定数 |
| --- | --- | --- | --- | --- |
| `AnnotationPadding` | `Graft.Docs.AnnotationPadding` | `Deconstruct`, `Uniform` | `Bottom`, `Left`, `Right`, `Top` | なし |
| `AnnotationSpec` | `Graft.Docs.AnnotationSpec` | なし | `BorderOffsetPx`, `BorderPlacement`, `CalloutStyle`, `FromRect`, `FromTargetId`, `FromTargetIds`, `Label`, `Mode`, `Placement`, `Rect`, `Spotlight`, `Step`, `Style`, `TargetId`, `TargetIds`, `ToRect`, `ToTargetId`, `ToTargetIds`, `Type` | `ArrowType`, `BadgeType`, `CalloutType`, `HighlightType`, `RedactType` |
| `AnnotationStyle` | `Graft.Docs.AnnotationStyle` | なし | `BorderColor`, `CornerRadius`, `FillColor`, `FontSize`, `FontWeight`, `Padding`, `StrokeWidth`, `TextColor` | なし |
| `AnnotationTarget` | `Graft.Docs.AnnotationTarget` | `FromId`, `FromRect`, `Union` | `Rect`, `TargetId`, `TargetIds` | なし |
| `AnnotationTheme` | `Graft.Docs.AnnotationTheme` | なし | `AccentColor`, `ArrowFontSize`, `ArrowFontWeight`, `BadgeBorderColor`, `BadgeFillColor`, `BadgeFontSize`, `BadgeFontWeight`, `BadgeRadius`, `BadgeTextColor`, `CalloutBackgroundColor`, `CalloutBorderColor`, `CalloutFontSize`, `CalloutFontWeight`, `CalloutPadding`, `CalloutStyle`, `CalloutTextColor`, `CornerRadius`, `Default`, `FontFamily`, `HighlightBorderOffsetPx`, `HighlightBorderPlacement`, `HighlightFillColor`, `RedactColor`, `SpotlightColor`, `StrokeWidth` | なし |
| `HighlightOptions` | `Graft.Docs.HighlightOptions` | なし | `BorderOffsetPx`, `BorderPlacement`, `Spotlight` | なし |

`AnnotationSpec` の定数値:

- `ArrowType` は `"arrow"` です。
- `BadgeType` は `"badge"` です。
- `CalloutType` は `"callout"` です。
- `HighlightType` は `"highlight"` です。
- `RedactType` は `"redact"` です。

`AnnotationTheme` の `Default` における既定値:

| プロパティ | JSON フィールド | 既定値 |
| --- | --- | --- |
| `AccentColor` | `accentColor` | `"#2563EB"` |
| `StrokeWidth` | `strokeWidth` | `3.0` |
| `FontFamily` | `fontFamily` | `"Segoe UI"` |
| `BadgeRadius` | `badgeRadius` | `14.0` |
| `CornerRadius` | `cornerRadius` | `6.0` |
| `SpotlightColor` | `spotlightColor` | `"rgba(15, 23, 42, 0.45)"` |
| `BadgeTextColor` | `badgeTextColor` | `"#FFFFFF"` |
| `CalloutBackgroundColor` | `calloutBackgroundColor` | `"#FFFFFF"` |
| `CalloutTextColor` | `calloutTextColor` | `"#0F172A"` |
| `RedactColor` | `redactColor` | `"#0F172A"` |
| `HighlightBorderPlacement` | `highlightBorderPlacement` | `null`（`Center` に解決） |
| `HighlightBorderOffsetPx` | `highlightBorderOffsetPx` | `null`（`0.0` に解決） |
| `HighlightFillColor` | `highlightFillColor` | `null`（塗りつぶしなし） |
| `CalloutStyle` | `calloutStyle` | `null`（`Leader` に解決） |
| `CalloutBorderColor` | `calloutBorderColor` | `null`（`AccentColor` にフォールバック） |
| `CalloutFontSize` | `calloutFontSize` | `null`（既定値 `14.0`） |
| `CalloutFontWeight` | `calloutFontWeight` | `null`（既定値 `"normal"`） |
| `CalloutPadding` | `calloutPadding` | `null`（既定値 `(8, 10, 8, 10)`、`Tag` の場合は `(4, 8, 4, 8)`） |
| `BadgeFillColor` | `badgeFillColor` | `null`（`AccentColor` にフォールバック） |
| `BadgeBorderColor` | `badgeBorderColor` | `null`（`BadgeTextColor` にフォールバック） |
| `BadgeFontSize` | `badgeFontSize` | `null`（既定値 `Math.Max(11.0, BadgeRadius * 1.05)`） |
| `BadgeFontWeight` | `badgeFontWeight` | `null`（既定値 `"bold"`） |
| `ArrowFontSize` | `arrowFontSize` | `null`（既定値 `13.0`） |
| `ArrowFontWeight` | `arrowFontWeight` | `null`（既定値 `"normal"`） |

### レイアウトの型とジオメトリ

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `AnnotationLayoutException` | `Graft.Docs.AnnotationLayoutException` | なし | `AnnotationIndex`, `AnnotationType`, `BlockingObstacles`, `CanvasBounds`, `Label`, `TargetId` |
| `AnnotationLayoutPlan` | `Graft.Docs.AnnotationLayoutPlan` | なし | `Badges`, `Callouts` |
| `CalloutLayoutEngine` | `Graft.Docs.CalloutLayoutEngine` | `ComputeLayout`, `EstimateBubbleSize`, `PlaceCallout` | なし |
| `PixelRect` | `Graft.Docs.PixelRect` | `OverlapArea` | `Bottom`, `CenterX`, `CenterY`, `Height`, `Right`, `Width`, `X`, `Y` |
| `ResolvedBadgeLayout` | `Graft.Docs.ResolvedBadgeLayout` | なし | `Bounds`, `CenterX`, `CenterY`, `IsPill`, `Radius`, `TextCenterX` |
| `ResolvedCalloutLayout` | `Graft.Docs.ResolvedCalloutLayout` | なし | `AnchorX`, `AnchorY`, `Bubble`, `Side` |

### サイドカーモデルと JSON ヘルパー

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `SidecarAnnotation` | `Graft.Docs.SidecarAnnotation` | なし | `BorderOffsetPx`, `BorderPlacement`, `CalloutStyle`, `FromRect`, `FromTargetId`, `FromTargetIds`, `Label`, `Mode`, `Placement`, `Rect`, `Spotlight`, `Step`, `Style`, `TargetId`, `TargetIds`, `ToRect`, `ToTargetId`, `ToTargetIds`, `Type` |
| `SidecarBounds` | `Graft.Docs.SidecarBounds` | なし | `AutomationId`, `Height`, `Id`, `Width`, `X`, `Y` |
| `SidecarDocument` | `Graft.Docs.SidecarDocument` | なし | `Annotations`, `Bounds`, `Image`, `LayoutMode`, `Theme`, `V` |
| `SidecarImage` | `Graft.Docs.SidecarImage` | なし | `Background`, `CanvasBackground`, `CanvasPadding`, `Crop`, `DpiX`, `DpiY`, `Format`, `Path`, `PixelHeight`, `PixelWidth` |
| `SidecarJson` | `Graft.Docs.SidecarJson` | `Deserialize`, `ReadAsync`, `Serialize`, `WriteAsync` | `Options` |

`SidecarDocument` には、値 `1` を持つ定数 `CurrentVersion` も定義されています。

### 列挙型

| 列挙型 | 完全名 | メンバー | JSON ワイヤー値 |
| --- | --- | --- | --- |
| `AnnotationLayoutMode` | `Graft.Docs.AnnotationLayoutMode` | `Strict`, `BestEffort` | `Strict` では省略、`BestEffort` では `"bestEffort"`（入力時は `"strict"` を受理） |
| `CalloutPlacement` | `Graft.Docs.CalloutPlacement` | `Auto`, `Top`, `Bottom`, `Left`, `Right` | `"auto"`, `"top"`, `"bottom"`, `"left"`, `"right"` |
| `CalloutStyle` | `Graft.Docs.CalloutStyle` | `Leader`, `Speech`, `Tag`, `Plain` | `"leader"`, `"speech"`, `"tag"`, `"plain"` |
| `HighlightBorderPlacement` | `Graft.Docs.HighlightBorderPlacement` | `Center`, `Inside`, `Outside` | `"center"`, `"inside"`, `"outside"` |
| `RedactionMode` | `Graft.Docs.RedactionMode` | `Solid`, `Blur`, `Pixelate` | `"Solid"`, `"Blur"`, `"Pixelate"` |
| `SvgVersion` | `Graft.Docs.SvgVersion` | `Svg11`, `Svg20` | サイドカー JSON にはシリアライズされない（`Svg11` は `xlink:href` と `version="1.1"` を出力、`Svg20` は `href` を出力） |

## `Graft.Docs.Skia`

`Graft.Docs.Skia` は、SkiaSharp を用いて `AnnotatedScreenshot` ドキュメントを自己完結型のベイク済み PNG バイト列へレンダリングします。

| 型 | 完全名 | メソッド | プロパティ |
| --- | --- | --- | --- |
| `SkiaAnnotationRenderer` | `Graft.Docs.Skia.SkiaAnnotationRenderer` | `RenderPng` | なし |

`SkiaAnnotationRenderer` は `IAnnotationRenderer` を実装し、オーバーレイ描画の前に作業用 RGBA8888 ビットマップへ墨消しを直接適用します。吹き出し図形やピル型バッジを描画するほか、CJK その他の Unicode テキストに対してルーン単位の書体フォールバックも行います。

## サイドカー JSON スキーマ（`v: 1`）

サイドカーファイル（`.graft.json`）は camelCase のプロパティ名と BOM なし UTF-8 を使用し、null 値のプロパティは省略します。`SidecarJson` の `Deserialize` は、次のいずれかに該当する場合に `InvalidDataException` をスローします。

- JSON の構文が不正である、または `v` が `1` でない
- `image` または `image.path` が欠落している、サイズが正の値でない、または `crop` や `rect` の座標が不正である
- `canvasBackground` が有効な CSS カラーでない
- `bounds` または `annotations` に null 要素が含まれている
- ハイライト専用フィールドがハイライト以外の要素に含まれている
- `borderPlacement`、`calloutStyle`、または `layoutMode` が未サポートの値である
- `badge` 要素で `step` と `label` の排他制約に違反している

### トップレベルオブジェクト（`SidecarDocument`）

| JSON キー | C# プロパティ | 必須 | 型と制約 |
| --- | --- | --- | --- |
| `v` | `V` | はい | 整数。`1`（`CurrentVersion`）と等しい必要がある |
| `image` | `Image` | はい | `SidecarImage` オブジェクト |
| `bounds` | `Bounds` | いいえ | `SidecarBounds` の配列。既定値は空配列 |
| `theme` | `Theme` | いいえ | `AnnotationTheme` オブジェクト。既定値は `Default` |
| `layoutMode` | `LayoutMode` | いいえ | `"strict"` または `"bestEffort"`。`Strict` の場合は省略 |
| `annotations` | `Annotations` | いいえ | `SidecarAnnotation` の配列。既定値は空配列 |

### 画像オブジェクト（`SidecarImage`）

| JSON キー | C# プロパティ | 必須 | 型と制約 |
| --- | --- | --- | --- |
| `path` | `Path` | はい | 空でない相対画像パスまたは表示用パス |
| `format` | `Format` | いいえ | 画像形式の文字列。既定値は `"png"` |
| `pixelWidth` | `PixelWidth` | はい | 正の整数によるピクセル幅 |
| `pixelHeight` | `PixelHeight` | はい | 正の整数によるピクセル高さ |
| `dpiX` | `DpiX` | いいえ | 水平 DPI（判明している場合） |
| `dpiY` | `DpiY` | いいえ | 垂直 DPI（判明している場合） |
| `background` | `Background` | いいえ | キャプチャ背景モードの文字列 |
| `crop` | `Crop` | いいえ | `x`、`y`（非負整数）と `width`、`height`（正の整数）を持つオブジェクト |
| `canvasPadding` | `CanvasPadding` | いいえ | 0 以外のときに指定する 4 辺の外側キャンバス余白 |
| `canvasBackground` | `CanvasBackground` | いいえ | `canvasPadding` が 0 以外のときのみ出力される CSS カラー文字列 |

### 境界エントリ（`SidecarBounds`）

| JSON キー | C# プロパティ | 必須 | 型と制約 |
| --- | --- | --- | --- |
| `id` | `Id` | はい | 注釈から参照されるターゲット識別子 |
| `automationId` | `AutomationId` | いいえ | 要素の自動化 ID（取得できる場合） |
| `x` | `X` | はい | 出力 PNG ピクセル座標での左端 |
| `y` | `Y` | はい | 出力 PNG ピクセル座標での上端 |
| `width` | `Width` | はい | 出力 PNG ピクセル単位での幅 |
| `height` | `Height` | はい | 出力 PNG ピクセル単位での高さ |

### 注釈エントリ（`SidecarAnnotation`）

| JSON キー | C# プロパティ | 対象 | 備考 |
| --- | --- | --- | --- |
| `type` | `Type` | すべて | `"highlight"`、`"callout"`、`"badge"`、`"arrow"`、`"redact"` のいずれか |
| `targetId` | `TargetId` | 矢印以外 | `bounds[].id` に一致する単一ターゲット ID |
| `targetIds` | `TargetIds` | 矢印以外 | 複数ターゲットの和集合を表す ID 配列 |
| `rect` | `Rect` | 矢印以外 | 明示的なピクセル矩形（`x`、`y` >= `0`、`width`、`height` > `0`） |
| `fromTargetId` | `FromTargetId` | `arrow` | 始点の単一ターゲット ID |
| `fromTargetIds` | `FromTargetIds` | `arrow` | 始点の複数ターゲット和集合を表す ID 配列 |
| `fromRect` | `FromRect` | `arrow` | 始点の明示的なピクセル矩形 |
| `toTargetId` | `ToTargetId` | `arrow` | 終点の単一ターゲット ID |
| `toTargetIds` | `ToTargetIds` | `arrow` | 終点の複数ターゲット和集合を表す ID 配列 |
| `toRect` | `ToRect` | `arrow` | 終点の明示的なピクセル矩形 |
| `label` | `Label` | `callout`, `badge`, `arrow` | `badge` では `step` と排他 |
| `placement` | `Placement` | `callout` | `"auto"`、`"top"`、`"bottom"`、`"left"`、`"right"` のいずれか |
| `calloutStyle` | `CalloutStyle` | `callout` | `"leader"`、`"speech"`、`"tag"`、`"plain"` のいずれか |
| `step` | `Step` | `badge` | 正の整数。`label` と排他 |
| `spotlight` | `Spotlight` | `highlight` | スポットライト減光を有効にする場合のみ `true`。それ以外は省略 |
| `borderPlacement` | `BorderPlacement` | `highlight` | `"center"`、`"inside"`、`"outside"` のいずれか |
| `borderOffsetPx` | `BorderOffsetPx` | `highlight` | 有限かつ非負のピクセル単位オフセット |
| `mode` | `Mode` | `redact` | `"Solid"`、`"Blur"`、`"Pixelate"` のいずれか |
| `style` | `Style` | すべて | 任意の `AnnotationStyle` オブジェクト。`borderColor`、`strokeWidth`、`fillColor`、`textColor`、`fontSize`、`fontWeight`、`padding`、`cornerRadius` を指定可能 |

`padding` には、有限で非負の単一数値（均等パディング）、または `top`、`right`、`bottom`、`left` を含むオブジェクトのいずれかを指定できます。

### サイドカー JSON の例

```json
{
	"v": 1,
	"image": {
		"path": "settings.png",
		"format": "png",
		"pixelWidth": 800,
		"pixelHeight": 600,
		"dpiX": 96,
		"dpiY": 96
	},
	"bounds": [
		{
			"id": "btn-save",
			"automationId": "SaveButton",
			"x": 640,
			"y": 520,
			"width": 120,
			"height": 36
		}
	],
	"theme": {
		"accentColor": "#2563EB",
		"strokeWidth": 3,
		"fontFamily": "Segoe UI",
		"badgeRadius": 14,
		"cornerRadius": 6,
		"spotlightColor": "rgba(15, 23, 42, 0.45)",
		"badgeTextColor": "#FFFFFF",
		"calloutBackgroundColor": "#FFFFFF",
		"calloutTextColor": "#0F172A",
		"redactColor": "#0F172A"
	},
	"annotations": [
		{
			"type": "highlight",
			"targetId": "btn-save",
			"spotlight": true,
			"borderPlacement": "outside",
			"borderOffsetPx": 2
		},
		{
			"type": "badge",
			"targetId": "btn-save",
			"step": 1
		}
	]
}
```

## 墨消しのセキュリティ境界

`ToSvg` および `SaveSvgAsync` が出力する SVG は、見た目上のマスクを行うだけです。`<image>` 要素の上に `<rect data-graft-annotation="redact">` 要素を重ねて描画しているため、元の未処理 PNG ピクセルはリンク先の PNG ファイル内、あるいは `embedPng` が `true` の場合は base64 の `data:image/png;base64,...` URI 内にそのまま残ります。その `<rect>` 要素を削除できるビューアやパーサーであれば、背後の画像データを復元できます。

配布前に機密ピクセルを恒久的に除去する必要がある場合は、`RenderBakedPng` または `SaveBakedPngAsync` を通じて `Graft.Docs.Skia`（`SkiaAnnotationRenderer`）を使用してください。`SkiaAnnotationRenderer` はオーバーレイ描画および PNG エンコードの前に、デコード済み RGBA8888 ビットマップのピクセルを直接書き換えます。

| モード | `SkiaAnnotationRenderer` での動作 |
| --- | --- |
| `Solid` | クランプ済みの対象矩形内の全ピクセルを不透明色（アルファ `255`）で上書きします。 |
| `Blur` | 対象矩形を `Math.Max(1, width / 8)` × `Math.Max(1, height / 8)` に縮小し、シグマ `12`・クランプタイルモードのガウシアンぼかしを適用してビットマップへ書き戻します。リサイズまたは `SKSurface` の生成が `null` を返した場合は `Pixelate` にフォールバックします。 |
| `Pixelate` | ブロックサイズを `Math.Clamp(Math.Min(width, height) / 4, 8, 24)` で算出し、各ブロック内の全ピクセルを平均値へ置き換えます。矩形の幅または高さが `8` ピクセル未満の場合は `Solid` にフォールバックします。 |

不可逆な墨消しが必要なドキュメントでは、SVG 出力やリンク先の未処理 PNG を公開しないでください。`SkiaAnnotationRenderer` が生成したベイク済み PNG のみを保管・配布してください。
