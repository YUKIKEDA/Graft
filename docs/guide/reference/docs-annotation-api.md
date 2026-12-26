# Docs annotation API reference

This page lists the public API of `Graft.Docs` and `Graft.Docs.Skia`, the `.graft.json` version 1 sidecar schema, and the redaction security boundary.

## `Graft.Docs`

`Graft.Docs` provides pure-managed annotation models, layout placement, SVG rendering, scenario writing, and sidecar JSON serialization.

### Capture, builder, and output types

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `AnnotatedScreenshot` | `Graft.Docs.AnnotatedScreenshot` | `GetBounds`, `RenderBakedPng`, `ResolveArrowBounds`, `ResolveArrowFromBounds`, `ResolveArrowToBounds`, `ResolveBounds`, `SaveBakedPngAsync`, `SaveSidecarAsync`, `SaveSvgAsync`, `ToSidecar`, `ToSidecarJson`, `ToSvg` | `Annotations`, `AvoidObstacles`, `Background`, `Bounds`, `CanvasBackground`, `CanvasPadding`, `Crop`, `ImagePath`, `LayoutMode`, `Screenshot`, `Theme` |
| `AnnotatedScreenshotBuilder` | `Graft.Docs.AnnotatedScreenshotBuilder` | `Arrow`, `Avoid`, `Badge`, `Build`, `Callout`, `Highlight`, `NumberedStep`, `Redact`, `SaveBakedPngAsync`, `SaveSidecarAsync`, `SaveSvgAsync`, `ToSidecar`, `ToSidecarJson`, `ToSvg`, `WithBackground`, `WithCanvasPadding`, `WithCrop`, `WithCropTargets`, `WithCropToAnnotations`, `WithImagePath`, `WithLayoutMode`, `WithTheme` | None |
| `CaptureTarget` | `Graft.Docs.CaptureTarget` | `FromAutomationId`, `FromRect`, `FromSelector`, `Union` | `Rect`, `Selector`, `Selectors` |
| `DocsScenarioAnnotationWriter` | `Graft.Docs.DocsScenarioAnnotationWriter` | `WriteAsync` | None |
| `IAnnotationRenderer` | `Graft.Docs.IAnnotationRenderer` | `RenderPng` | None |
| `ScreenshotAnnotationExtensions` | `Graft.Docs.ScreenshotAnnotationExtensions` | `Annotate`, `CaptureAnnotatedScreenshotAsync` | None |
| `SessionScreenshotAnnotator` | `Graft.Docs.SessionScreenshotAnnotator` | `Arrow`, `Avoid`, `Badge`, `Callout`, `Highlight`, `NumberedStep`, `Redact`, `WithAutoObstacles`, `WithBackground`, `WithCanvasPadding`, `WithCrop`, `WithCropTargets`, `WithCropToAnnotations`, `WithDpi`, `WithImagePath`, `WithLayoutMode`, `WithPaddingPx`, `WithTheme` | None |

### Annotation specification and styling types

| Type | Full name | Methods | Properties | Constants |
| --- | --- | --- | --- | --- |
| `AnnotationPadding` | `Graft.Docs.AnnotationPadding` | `Deconstruct`, `Uniform` | `Bottom`, `Left`, `Right`, `Top` | None |
| `AnnotationSpec` | `Graft.Docs.AnnotationSpec` | None | `BorderOffsetPx`, `BorderPlacement`, `CalloutStyle`, `FromRect`, `FromTargetId`, `FromTargetIds`, `Label`, `Mode`, `Placement`, `Rect`, `Spotlight`, `Step`, `Style`, `TargetId`, `TargetIds`, `ToRect`, `ToTargetId`, `ToTargetIds`, `Type` | `ArrowType`, `BadgeType`, `CalloutType`, `HighlightType`, `RedactType` |
| `AnnotationStyle` | `Graft.Docs.AnnotationStyle` | None | `BorderColor`, `CornerRadius`, `FillColor`, `FontSize`, `FontWeight`, `Padding`, `StrokeWidth`, `TextColor` | None |
| `AnnotationTarget` | `Graft.Docs.AnnotationTarget` | `FromId`, `FromRect`, `Union` | `Rect`, `TargetId`, `TargetIds` | None |
| `AnnotationTheme` | `Graft.Docs.AnnotationTheme` | None | `AccentColor`, `ArrowFontSize`, `ArrowFontWeight`, `BadgeBorderColor`, `BadgeFillColor`, `BadgeFontSize`, `BadgeFontWeight`, `BadgeRadius`, `BadgeTextColor`, `CalloutBackgroundColor`, `CalloutBorderColor`, `CalloutFontSize`, `CalloutFontWeight`, `CalloutPadding`, `CalloutStyle`, `CalloutTextColor`, `CornerRadius`, `Default`, `FontFamily`, `HighlightBorderOffsetPx`, `HighlightBorderPlacement`, `HighlightFillColor`, `RedactColor`, `SpotlightColor`, `StrokeWidth` | None |
| `HighlightOptions` | `Graft.Docs.HighlightOptions` | None | `BorderOffsetPx`, `BorderPlacement`, `Spotlight` | None |

Constant values on `AnnotationSpec`:

- `ArrowType` equals `"arrow"`.
- `BadgeType` equals `"badge"`.
- `CalloutType` equals `"callout"`.
- `HighlightType` equals `"highlight"`.
- `RedactType` equals `"redact"`.

Default values on `Default` of `AnnotationTheme`:

| Property | JSON field | Default value |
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
| `HighlightBorderPlacement` | `highlightBorderPlacement` | `null` (resolves to `Center`) |
| `HighlightBorderOffsetPx` | `highlightBorderOffsetPx` | `null` (resolves to `0.0`) |
| `HighlightFillColor` | `highlightFillColor` | `null` (no fill) |
| `CalloutStyle` | `calloutStyle` | `null` (resolves to `Leader`) |
| `CalloutBorderColor` | `calloutBorderColor` | `null` (falls back to `AccentColor`) |
| `CalloutFontSize` | `calloutFontSize` | `null` (defaults to `14.0`) |
| `CalloutFontWeight` | `calloutFontWeight` | `null` (defaults to `"normal"`) |
| `CalloutPadding` | `calloutPadding` | `null` (defaults to `(8, 10, 8, 10)`, or `(4, 8, 4, 8)` for `Tag`) |
| `BadgeFillColor` | `badgeFillColor` | `null` (falls back to `AccentColor`) |
| `BadgeBorderColor` | `badgeBorderColor` | `null` (falls back to `BadgeTextColor`) |
| `BadgeFontSize` | `badgeFontSize` | `null` (defaults to `Math.Max(11.0, BadgeRadius * 1.05)`) |
| `BadgeFontWeight` | `badgeFontWeight` | `null` (defaults to `"bold"`) |
| `ArrowFontSize` | `arrowFontSize` | `null` (defaults to `13.0`) |
| `ArrowFontWeight` | `arrowFontWeight` | `null` (defaults to `"normal"`) |

### Layout types and geometry

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `AnnotationLayoutException` | `Graft.Docs.AnnotationLayoutException` | None | `AnnotationIndex`, `AnnotationType`, `BlockingObstacles`, `CanvasBounds`, `Label`, `TargetId` |
| `AnnotationLayoutPlan` | `Graft.Docs.AnnotationLayoutPlan` | None | `Badges`, `Callouts` |
| `CalloutLayoutEngine` | `Graft.Docs.CalloutLayoutEngine` | `ComputeLayout`, `EstimateBubbleSize`, `PlaceCallout` | None |
| `PixelRect` | `Graft.Docs.PixelRect` | `OverlapArea` | `Bottom`, `CenterX`, `CenterY`, `Height`, `Right`, `Width`, `X`, `Y` |
| `ResolvedBadgeLayout` | `Graft.Docs.ResolvedBadgeLayout` | None | `Bounds`, `CenterX`, `CenterY`, `IsPill`, `Radius`, `TextCenterX` |
| `ResolvedCalloutLayout` | `Graft.Docs.ResolvedCalloutLayout` | None | `AnchorX`, `AnchorY`, `Bubble`, `Side` |

### Sidecar model and JSON helpers

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `SidecarAnnotation` | `Graft.Docs.SidecarAnnotation` | None | `BorderOffsetPx`, `BorderPlacement`, `CalloutStyle`, `FromRect`, `FromTargetId`, `FromTargetIds`, `Label`, `Mode`, `Placement`, `Rect`, `Spotlight`, `Step`, `Style`, `TargetId`, `TargetIds`, `ToRect`, `ToTargetId`, `ToTargetIds`, `Type` |
| `SidecarBounds` | `Graft.Docs.SidecarBounds` | None | `AutomationId`, `Height`, `Id`, `Width`, `X`, `Y` |
| `SidecarDocument` | `Graft.Docs.SidecarDocument` | None | `Annotations`, `Bounds`, `Image`, `LayoutMode`, `Theme`, `V` |
| `SidecarImage` | `Graft.Docs.SidecarImage` | None | `Background`, `CanvasBackground`, `CanvasPadding`, `Crop`, `DpiX`, `DpiY`, `Format`, `Path`, `PixelHeight`, `PixelWidth` |
| `SidecarJson` | `Graft.Docs.SidecarJson` | `Deserialize`, `ReadAsync`, `Serialize`, `WriteAsync` | `Options` |

`SidecarDocument` also defines the constant `CurrentVersion` with value `1`.

### Enumerations

| Enum | Full name | Members | JSON wire values |
| --- | --- | --- | --- |
| `AnnotationLayoutMode` | `Graft.Docs.AnnotationLayoutMode` | `Strict`, `BestEffort` | Omitted for `Strict`, `"bestEffort"` for `BestEffort` (`"strict"` accepted on input) |
| `CalloutPlacement` | `Graft.Docs.CalloutPlacement` | `Auto`, `Top`, `Bottom`, `Left`, `Right` | `"auto"`, `"top"`, `"bottom"`, `"left"`, `"right"` |
| `CalloutStyle` | `Graft.Docs.CalloutStyle` | `Leader`, `Speech`, `Tag`, `Plain` | `"leader"`, `"speech"`, `"tag"`, `"plain"` |
| `HighlightBorderPlacement` | `Graft.Docs.HighlightBorderPlacement` | `Center`, `Inside`, `Outside` | `"center"`, `"inside"`, `"outside"` |
| `RedactionMode` | `Graft.Docs.RedactionMode` | `Solid`, `Blur`, `Pixelate` | `"Solid"`, `"Blur"`, `"Pixelate"` |
| `SvgVersion` | `Graft.Docs.SvgVersion` | `Svg11`, `Svg20` | Not serialized in sidecar JSON (`Svg11` emits `xlink:href` and `version="1.1"`, `Svg20` emits `href`) |

## `Graft.Docs.Skia`

`Graft.Docs.Skia` renders `AnnotatedScreenshot` documents into self-contained baked PNG bytes with SkiaSharp.

| Type | Full name | Methods | Properties |
| --- | --- | --- | --- |
| `SkiaAnnotationRenderer` | `Graft.Docs.Skia.SkiaAnnotationRenderer` | `RenderPng` | None |

`SkiaAnnotationRenderer` implements `IAnnotationRenderer`, applies redactions directly to the working RGBA8888 bitmap before drawing overlays, renders callout shapes and pill badges, and performs per-rune typeface fallback for CJK and other Unicode text.

## Sidecar JSON schema (`v: 1`)

Sidecar files (`.graft.json`) use camelCase property names, UTF-8 without BOM, and omit null properties. `Deserialize` on `SidecarJson` throws `InvalidDataException` when JSON is malformed, `v` is not `1`, `image` or `image.path` is missing, dimensions are not positive, `crop` or `rect` coordinates are invalid, `canvasBackground` is not a valid CSS color, `bounds` or `annotations` contain null entries, highlight-only fields appear on non-highlight entries, `borderPlacement` or `calloutStyle` or `layoutMode` is unsupported, or a `badge` entry fails mutual exclusivity between `step` and `label`.

### Top-level object (`SidecarDocument`)

| JSON key | C# property | Required | Type and constraints |
| --- | --- | --- | --- |
| `v` | `V` | Yes | Integer, must equal `1` (`CurrentVersion`) |
| `image` | `Image` | Yes | `SidecarImage` object |
| `bounds` | `Bounds` | No | Array of `SidecarBounds`, defaults to empty |
| `theme` | `Theme` | No | `AnnotationTheme` object, defaults to `Default` |
| `layoutMode` | `LayoutMode` | No | `"strict"` or `"bestEffort"`, omitted when `Strict` |
| `annotations` | `Annotations` | No | Array of `SidecarAnnotation`, defaults to empty |

### Image object (`SidecarImage`)

| JSON key | C# property | Required | Type and constraints |
| --- | --- | --- | --- |
| `path` | `Path` | Yes | Non-empty relative or display image path |
| `format` | `Format` | No | Image format string, defaults to `"png"` |
| `pixelWidth` | `PixelWidth` | Yes | Positive integer width in pixels |
| `pixelHeight` | `PixelHeight` | Yes | Positive integer height in pixels |
| `dpiX` | `DpiX` | No | Horizontal DPI when known |
| `dpiY` | `DpiY` | No | Vertical DPI when known |
| `background` | `Background` | No | Capture background mode string |
| `crop` | `Crop` | No | Object with `x`, `y` (non-negative ints) and `width`, `height` (positive ints) |
| `canvasPadding` | `CanvasPadding` | No | Four-side outer canvas padding when non-zero |
| `canvasBackground` | `CanvasBackground` | No | CSS color string emitted only when `canvasPadding` is non-zero |

### Bounds entry (`SidecarBounds`)

| JSON key | C# property | Required | Type and constraints |
| --- | --- | --- | --- |
| `id` | `Id` | Yes | Target identifier referenced by annotations |
| `automationId` | `AutomationId` | No | Element automation id when available |
| `x` | `X` | Yes | Left edge in output PNG pixels |
| `y` | `Y` | Yes | Top edge in output PNG pixels |
| `width` | `Width` | Yes | Width in output PNG pixels |
| `height` | `Height` | Yes | Height in output PNG pixels |

### Annotation entry (`SidecarAnnotation`)

| JSON key | C# property | Applies to | Notes |
| --- | --- | --- | --- |
| `type` | `Type` | All | `"highlight"`, `"callout"`, `"badge"`, `"arrow"`, or `"redact"` |
| `targetId` | `TargetId` | Non-arrow | Single target id matching `bounds[].id` |
| `targetIds` | `TargetIds` | Non-arrow | Multi-target union id array |
| `rect` | `Rect` | Non-arrow | Explicit pixel rect (`x`, `y` >= `0`, `width`, `height` > `0`) |
| `fromTargetId` | `FromTargetId` | `arrow` | Single source target id |
| `fromTargetIds` | `FromTargetIds` | `arrow` | Multi-target union source id array |
| `fromRect` | `FromRect` | `arrow` | Explicit pixel rect for source |
| `toTargetId` | `ToTargetId` | `arrow` | Single destination target id |
| `toTargetIds` | `ToTargetIds` | `arrow` | Multi-target union destination id array |
| `toRect` | `ToRect` | `arrow` | Explicit pixel rect for destination |
| `label` | `Label` | `callout`, `badge`, `arrow` | Mutually exclusive with `step` on `badge` |
| `placement` | `Placement` | `callout` | `"auto"`, `"top"`, `"bottom"`, `"left"`, or `"right"` |
| `calloutStyle` | `CalloutStyle` | `callout` | `"leader"`, `"speech"`, `"tag"`, or `"plain"` |
| `step` | `Step` | `badge` | Positive integer, mutually exclusive with `label` |
| `spotlight` | `Spotlight` | `highlight` | `true` when spotlight dimming is enabled, otherwise omitted |
| `borderPlacement` | `BorderPlacement` | `highlight` | `"center"`, `"inside"`, or `"outside"` |
| `borderOffsetPx` | `BorderOffsetPx` | `highlight` | Finite non-negative offset in pixels |
| `mode` | `Mode` | `redact` | `"Solid"`, `"Blur"`, or `"Pixelate"` |
| `style` | `Style` | All | Optional `AnnotationStyle` object with `borderColor`, `strokeWidth`, `fillColor`, `textColor`, `fontSize`, `fontWeight`, `padding`, and `cornerRadius` |

`padding` accepts either a single finite non-negative number (uniform padding) or an object containing `top`, `right`, `bottom`, and `left`.

### Example sidecar JSON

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

## Redaction security boundary

SVG output from `ToSvg` and `SaveSvgAsync` provides visual masking only. It draws a `<rect data-graft-annotation="redact">` element over the `<image>` element. The original unredacted PNG pixels remain intact inside the linked PNG file or inside the base64 `data:image/png;base64,...` URI when `embedPng` is `true`. Any viewer or parser that removes that `<rect>` element recovers the underlying image data.

Use `Graft.Docs.Skia` (`SkiaAnnotationRenderer`) via `RenderBakedPng` or `SaveBakedPngAsync` whenever sensitive pixels must be permanently removed before distribution. `SkiaAnnotationRenderer` mutates the decoded RGBA8888 bitmap pixels in place before drawing overlays and encoding the output PNG.

| Mode | Behavior in `SkiaAnnotationRenderer` |
| --- | --- |
| `Solid` | Overwrites every pixel in the clamped target rectangle with an opaque color (alpha `255`). |
| `Blur` | Downsamples the target rectangle to `Math.Max(1, width / 8)` by `Math.Max(1, height / 8)`, applies a Gaussian blur with sigma `12` and clamp tile mode, and copies the result back into the bitmap. Falls back to `Pixelate` if resizing or `SKSurface` creation returns `null`. |
| `Pixelate` | Computes a block size of `Math.Clamp(Math.Min(width, height) / 4, 8, 24)`, replaces every pixel in each block with the block average, and falls back to `Solid` when either rectangle dimension is smaller than `8` pixels. |

Do not publish SVG outputs or linked unredacted PNGs for documents that require irreversible redaction. Keep only the baked PNG produced by `SkiaAnnotationRenderer`.
