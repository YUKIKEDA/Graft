# Capture annotated documentation screenshots

In this tutorial, you capture WPF window screenshots with element bounds measured in the same UI dispatcher frame, then emit an SVG overlay, a `.graft.json` sidecar file, and a redacted baked PNG.

![Annotated SampleWpfApp workbench screenshot](../assets/workbench-annotated.png)

## Choose an output format

Graft writes three complementary outputs from one `AnnotatedScreenshot`:

| Output | Package | Behavior |
| --- | --- | --- |
| SVG overlay (`.svg`) | `Graft.Docs` | Renders vector highlights, callouts, badges, arrows, and visual-only redaction boxes over a linked or embedded PNG. |
| Sidecar JSON (`.graft.json`) | `Graft.Docs` | Stores schema `v: 1` image metadata, resolved pixel bounds, theme tokens, crop, canvas padding, and annotations for downstream tooling. |
| Baked PNG (`.png`) | `Graft.Docs.Skia` | Decodes the PNG with SkiaSharp, permanently overwrites redacted pixels in the RGBA8888 bitmap, draws overlays, and encodes a standalone PNG. |

> **Security boundary:** SVG redaction is visual masking only. The original pixels remain in the linked PNG or inside the base64 `data:image/png;base64,...` URI when `embedPng` is `true`. Use `Graft.Docs.Skia` baked PNG output whenever sensitive pixels must be permanently removed before sharing.

See [Documentation annotation API](../reference/docs-annotation-api.md) for the complete `v: 1` sidecar schema and redaction details.

## 1. Install the annotation packages

Add `Graft.Docs` to your test or documentation-capture project. Add `Graft.Docs.Skia` when you need baked PNG rendering or destructive redaction.

```powershell
dotnet add MyApp.Tests/MyApp.Tests.csproj package Graft.Docs
dotnet add MyApp.Tests/MyApp.Tests.csproj package Graft.Docs.Skia
```

You should see both packages listed in `MyApp.Tests.csproj`.

## 2. Capture an SVG overlay and `.graft.json` sidecar

Call `CaptureAnnotatedScreenshotAsync` on an active `GraftSession`. Graft sends all target selectors to the in-process agent and measures their bounds in the same frame as the screenshot render, so overlays align with the image.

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

When callouts or badges are present, Graft captures visible leaf UI element bounds automatically and routes callout placement around them. By default, layout runs in `AnnotationLayoutMode.Strict`, so unplaceable callouts throw `AnnotationLayoutException` instead of silently overlapping controls.

Run the capture. You should see three files on disk:

- `rawPngPath` (`workbench.png`), containing the captured image with 24 px of `#F1F5F9` canvas padding.
- `svgPath`, referencing `workbench.png` with an SVG 2.0 `href` attribute and vector annotations on top.
- `sidecarPath` (`.graft.json`), containing `v: 1`, `image`, `bounds`, `theme`, and `annotations`.

## 3. Render a baked PNG with destructive redaction

When a window contains sensitive text such as an API token, redact the element and render a baked PNG with `SkiaAnnotationRenderer`. Do not publish the raw PNG or an SVG overlay for that screenshot.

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

`WithCropToAnnotations(paddingPx: 24)` crops the screenshot to the bounding box enclosing all annotations plus 24 px on each side. `SkiaAnnotationRenderer` supports `RedactionMode.Solid`, `RedactionMode.Blur`, and `RedactionMode.Pixelate`.

Run the capture and open `bakedPngPath`. You should see a cropped PNG where `SettingsApiTokenBox` is permanently overwritten by a solid opaque rectangle, `SettingsSaveButton` has an outside highlight border offset by 2 px, and the tag callout points to the button.

## 4. Drive annotated captures from Scenario JSON

You can describe the same annotations declaratively inside a `screenshot` step. Set `format` to `bakedPng` (or `svg`) whenever `annotations` is non-empty.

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

Pass a `DocsScenarioAnnotationWriter` configured with `SkiaAnnotationRenderer` to `ScenarioRunner.RunAsync`. Without a renderer, `format: "bakedPng"` throws `GraftException` with code `action.failed`.

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#docs-scenario-writer -->
```csharp
var writer = new DocsScenarioAnnotationWriter(new SkiaAnnotationRenderer());
var scenario = ScenarioJson.ParseFile(scenarioPath);
await ScenarioRunner.RunAsync(scenario, new ScenarioRunOptions { AppPath = appPath, AnnotationWriter = writer });
```

Run the scenario. You should see `artifacts/workbench-annotated.png` and `artifacts/workbench-annotated.graft.json` created with the configured highlight, badge, callout, and arrow annotations.

## Next steps

Look up every annotation option and theme token in [Documentation annotation API](../reference/docs-annotation-api.md), crop and capture options in [Core API](../reference/core-api.md), and `screenshot` step fields in [Scenario JSON](../reference/scenario-json.md).
