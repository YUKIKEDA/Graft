using System.Globalization;
using System.Text.Json;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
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
        string? layoutMode = null,
        bool? autoObstacles = null,
        IReadOnlyList<McpScreenshotAvoid>? avoid = null,
        ScreenshotThemeSpec? theme = null
    )
    {
        var (options, operation, targetMap) = PreparePlan(
            annotations,
            paddingPx,
            background,
            format,
            outputPath,
            sidecarPath,
            dpi,
            theme,
            layoutMode: layoutMode,
            autoObstacles: autoObstacles,
            avoid: avoid
        );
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
        string? canvasBackground = null,
        string? layoutMode = null,
        bool? autoObstacles = null,
        IReadOnlyList<McpScreenshotAvoid>? avoid = null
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

        string? normalizedLayoutMode = null;
        if (layoutMode is not null)
        {
            if (!ScreenshotLayoutModes.TryNormalize(layoutMode, out normalizedLayoutMode) || normalizedLayoutMode is null)
            {
                throw new GraftException(
                    GraftErrorCodes.ActionFailed,
                    $"layoutMode must be '{ScreenshotLayoutModes.Strict}' or '{ScreenshotLayoutModes.BestEffort}'."
                );
            }
        }

        List<ScreenshotAvoidSpec>? avoidSpecs = null;
        if (avoid is { Count: > 0 })
        {
            avoidSpecs = new List<ScreenshotAvoidSpec>(avoid.Count);
            for (var i = 0; i < avoid.Count; i++)
            {
                avoidSpecs.Add(ConvertAvoidEntry(avoid[i], i));
            }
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
            LayoutMode = normalizedLayoutMode,
            AutoObstacles = autoObstacles,
            Avoid = avoidSpecs,
            Theme = theme,
            Crop = parsedCrop,
            CanvasPadding = parsedCanvasPadding,
            CanvasBackground = normalizedCanvasBackground,
        };
        var (captureOptions, targetMap) = ScenarioRunner.BuildScreenshotCapturePlan(operation);
        _ = DocsScenarioAnnotationWriter.CompileAnnotations(operation.Annotations, targetMap);
        return (captureOptions, operation, targetMap);
    }

    private static ScreenshotAvoidSpec ConvertAvoidEntry(McpScreenshotAvoid? entry, int index)
    {
        if (entry is null)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{index}] must not be null.");
        }

        var hasSelector =
            entry.AutomationId is not null
            || entry.Name is not null
            || entry.ControlType is not null
            || entry.NearAutomationId is not null
            || entry.Nth is not null;
        var hasRect = entry.X is not null || entry.Y is not null || entry.Width is not null || entry.Height is not null;

        if (hasSelector && hasRect)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{index}] must specify either a selector or a pixel rectangle, not both.");
        }

        if (!hasSelector && !hasRect)
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"avoid[{index}] must specify either a selector (automationId, name, controlType, or nearAutomationId) or a pixel rectangle (x, y, width, height)."
            );
        }

        if (hasRect)
        {
            if (entry.X is not int x || x < 0)
            {
                throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{index}].x must be an integer >= 0.");
            }

            if (entry.Y is not int y || y < 0)
            {
                throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{index}].y must be an integer >= 0.");
            }

            if (entry.Width is not int width || width < 1)
            {
                throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{index}].width must be an integer >= 1.");
            }

            if (entry.Height is not int height || height < 1)
            {
                throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{index}].height must be an integer >= 1.");
            }

            return ScreenshotAvoidSpec.FromRect(new ScreenshotRect(x, y, width, height));
        }

        if (entry.Nth is < 0)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{index}].nth must be >= 0.");
        }

        var selector = new Selector
        {
            AutomationId = string.IsNullOrWhiteSpace(entry.AutomationId) ? null : entry.AutomationId,
            Name = string.IsNullOrWhiteSpace(entry.Name) ? null : entry.Name,
            ControlType = string.IsNullOrWhiteSpace(entry.ControlType) ? null : entry.ControlType,
            NearAutomationId = string.IsNullOrWhiteSpace(entry.NearAutomationId) ? null : entry.NearAutomationId,
            Nth = entry.Nth,
        };
        if (selector.AutomationId is null && selector.Name is null && selector.ControlType is null && selector.NearAutomationId is null)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{index}] must set automationId, name, controlType, or nearAutomationId.");
        }

        return ScreenshotAvoidSpec.FromTarget(selector);
    }
}
