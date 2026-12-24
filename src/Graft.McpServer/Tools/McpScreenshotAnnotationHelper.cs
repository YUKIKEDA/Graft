using System.Globalization;
using System.Text.Json;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Docs;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.McpServer.Tools;

/// <summary>
/// Translates MCP <c>graft_screenshot</c> annotation, crop, and canvas padding inputs into <see cref="ScreenshotOperation"/>
/// and delegates target deduplication and validation to <c>Graft.Core</c> and <c>Graft.Docs</c>.
/// </summary>
internal static class McpScreenshotAnnotationHelper
{
    public static (
        ScreenshotCaptureOptions Options,
        ScreenshotOperation Operation,
        IReadOnlyDictionary<int, (string? TargetId, string? FromId, string? ToId)> TargetIds
    ) Prepare(
        IReadOnlyList<McpScreenshotAnnotation>? annotations,
        int? paddingPx,
        string? background,
        string format,
        string outputPath,
        string? sidecarPath,
        double? dpi = null,
        ScreenshotThemeSpec? theme = null
    )
    {
        var (options, operation, targetMap) = PreparePlan(annotations, paddingPx, background, format, outputPath, sidecarPath, dpi, theme);
        return (options, operation, targetMap.ToLegacyDictionary());
    }

    public static (ScreenshotCaptureOptions Options, ScreenshotOperation Operation, ScenarioScreenshotTargetMap TargetMap) PreparePlan(
        IReadOnlyList<McpScreenshotAnnotation>? annotations,
        int? paddingPx,
        string? background,
        string format,
        string outputPath,
        string? sidecarPath,
        double? dpi = null,
        ScreenshotThemeSpec? theme = null,
        JsonElement? crop = null,
        JsonElement? canvasPadding = null,
        string? canvasBackground = null
    )
    {
        if (paddingPx is < 0)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "paddingPx must be a non-negative integer.");
        }

        if (!ScreenshotBackground.TryNormalize(background, out var normalizedBackground))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "background must be 'transparent', 'theme', or 'white'.");
        }

        if (!ScreenshotDpi.IsValid(dpi))
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                string.Create(CultureInfo.InvariantCulture, $"dpi must be a finite number between {ScreenshotDpi.MinDpi} and {ScreenshotDpi.MaxDpi}.")
            );
        }

        _ = DocsScenarioAnnotationWriter.ValidateAndConvertTheme(theme);

        ScreenshotCropSpec? parsedCrop = null;
        if (crop is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } cropElement)
        {
            parsedCrop = ScenarioJson.ParseCropElement(cropElement, "crop");
        }

        CanvasPadding? parsedCanvasPadding = null;
        if (canvasPadding is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } paddingElement)
        {
            parsedCanvasPadding = ScenarioJson.ParseCanvasPaddingElement(paddingElement, "canvasPadding");
        }

        string? normalizedCanvasBackground = null;
        if (canvasBackground is not null)
        {
            normalizedCanvasBackground = ScenarioJson.ParseCanvasBackgroundString(canvasBackground, "canvasBackground");
        }

        List<ScreenshotAnnotationSpec>? specs = null;
        if (annotations is { Count: > 0 })
        {
            specs = new List<ScreenshotAnnotationSpec>(annotations.Count);
            for (var i = 0; i < annotations.Count; i++)
            {
                var entry = annotations[i];
                if (entry is null)
                {
                    _ = DocsScenarioAnnotationWriter.ValidateEntryFields(null, i);
                    continue;
                }

                // Validate annotation fields before resolving selectors to preserve MCP error priority.
                var fieldSpec = new ScreenshotAnnotationSpec(
                    entry.Type,
                    Label: entry.Label,
                    Placement: entry.Placement,
                    Step: entry.Step,
                    Spotlight: entry.Spotlight,
                    Mode: entry.Mode
                )
                {
                    CalloutStyle = entry.CalloutStyle,
                    Style = entry.Style,
                };
                _ = DocsScenarioAnnotationWriter.ValidateEntryFields(fieldSpec, i);

                if (string.Equals(entry.Type, AnnotationSpec.ArrowType, StringComparison.Ordinal))
                {
                    var from = McpSelectors.RequireWireSide(entry.FromAutomationId, entry.From, "fromAutomationId", "from");
                    var to = McpSelectors.RequireWireSide(entry.ToAutomationId, entry.To, "toAutomationId", "to");
                    specs.Add(fieldSpec with { From = from, To = to });
                }
                else
                {
                    var target = McpSelectors.RequireWire(entry.AutomationId, entry.Target);
                    specs.Add(fieldSpec with { Target = target });
                }
            }
        }

        if (parsedCrop?.Kind == ScreenshotCropKind.Annotations && specs is not { Count: > 0 })
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "crop mode 'annotations' requires at least one entry in 'annotations'.");
        }

        var operation = new ScreenshotOperation(
            outputPath,
            PaddingPx: paddingPx,
            Background: normalizedBackground,
            Format: format,
            SidecarPath: sidecarPath,
            Annotations: specs,
            Dpi: dpi
        )
        {
            Theme = theme,
            Crop = parsedCrop,
            CanvasPadding = parsedCanvasPadding,
            CanvasBackground = normalizedCanvasBackground,
        };
        var (captureOptions, targetMap) = ScenarioRunner.BuildScreenshotCapturePlan(operation);
        _ = DocsScenarioAnnotationWriter.CompileAnnotations(operation.Annotations, targetMap);
        return (captureOptions, operation, targetMap);
    }
}
