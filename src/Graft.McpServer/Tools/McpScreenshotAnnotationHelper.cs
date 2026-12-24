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
    public static (ScreenshotCaptureOptions Options, ScreenshotOperation Operation, ScenarioScreenshotTargetMap TargetMap) Prepare(
        IReadOnlyList<McpScreenshotAnnotation>? annotations,
        int? paddingPx,
        string? background,
        string format,
        string outputPath,
        string? sidecarPath,
        double? dpi = null,
        ScreenshotThemeSpec? theme = null
    ) => PreparePlan(annotations, paddingPx, background, format, outputPath, sidecarPath, dpi, theme);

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
                    BorderPlacement = entry.BorderPlacement,
                    BorderOffsetPx = entry.BorderOffsetPx,
                    CalloutStyle = entry.CalloutStyle,
                    Style = entry.Style,
                };
                _ = DocsScenarioAnnotationWriter.ValidateEntryFields(fieldSpec, i);

                if (string.Equals(entry.Type, AnnotationSpec.ArrowType, StringComparison.Ordinal))
                {
                    if (
                        !string.IsNullOrWhiteSpace(entry.AutomationId)
                        || entry.Target is not null
                        || entry.Targets is not null
                        || entry.Rect is not null
                    )
                    {
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"annotations[{i}] arrow annotations cannot set automationId, target, targets, or rect."
                        );
                    }

                    var (from, fromTargets, fromRect) = ResolveTargetSlot(
                        entry.FromAutomationId,
                        entry.From,
                        entry.FromTargets,
                        entry.FromRect,
                        i,
                        "fromAutomationId",
                        "from",
                        "fromTargets",
                        "fromRect"
                    );
                    var (to, toTargets, toRect) = ResolveTargetSlot(
                        entry.ToAutomationId,
                        entry.To,
                        entry.ToTargets,
                        entry.ToRect,
                        i,
                        "toAutomationId",
                        "to",
                        "toTargets",
                        "toRect"
                    );
                    specs.Add(
                        fieldSpec with
                        {
                            From = from,
                            FromTargets = fromTargets,
                            FromRect = fromRect,
                            To = to,
                            ToTargets = toTargets,
                            ToRect = toRect,
                        }
                    );
                }
                else
                {
                    if (
                        !string.IsNullOrWhiteSpace(entry.FromAutomationId)
                        || entry.From is not null
                        || entry.FromTargets is not null
                        || entry.FromRect is not null
                        || !string.IsNullOrWhiteSpace(entry.ToAutomationId)
                        || entry.To is not null
                        || entry.ToTargets is not null
                        || entry.ToRect is not null
                    )
                    {
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"annotations[{i}] {entry.Type} annotations cannot set arrow from/to target fields."
                        );
                    }

                    var (target, targets, rect) = ResolveTargetSlot(
                        entry.AutomationId,
                        entry.Target,
                        entry.Targets,
                        entry.Rect,
                        i,
                        "automationId",
                        "target",
                        "targets",
                        "rect"
                    );
                    specs.Add(fieldSpec with { Target = target, Targets = targets, Rect = rect });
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

    private static (Selector? Target, IReadOnlyList<Selector>? Targets, ScreenshotRect? Rect) ResolveTargetSlot(
        string? automationId,
        Selector? target,
        Selector[]? targets,
        ScreenshotRect? rect,
        int index,
        string idName,
        string targetName,
        string targetsName,
        string rectName
    )
    {
        var hasId = !string.IsNullOrWhiteSpace(automationId);
        var hasTarget = target is not null;
        var hasTargets = targets is not null;
        var hasRect = rect is not null;

        var count = (hasId ? 1 : 0) + (hasTarget ? 1 : 0) + (hasTargets ? 1 : 0) + (hasRect ? 1 : 0);
        if (count == 0)
        {
            throw new GraftException(
                GraftErrorCodes.SelectorInvalid,
                $"annotations[{index}] requires exactly one of {idName}, {targetName}, {targetsName}, or {rectName}."
            );
        }

        if (count > 1)
        {
            throw new GraftException(
                GraftErrorCodes.SelectorInvalid,
                $"annotations[{index}] must set only one of {idName}, {targetName}, {targetsName}, or {rectName}."
            );
        }

        if (hasId)
        {
            return (Selector.ByAutomationId(automationId!), null, null);
        }

        if (hasTarget)
        {
            var resolved = McpSelectors.RequireWireSide(null, target, idName, targetName);
            return (resolved, null, null);
        }

        if (hasTargets)
        {
            if (targets!.Length == 0)
            {
                throw new GraftException(GraftErrorCodes.SelectorInvalid, $"annotations[{index}].{targetsName} must contain at least one selector.");
            }

            var validated = new Selector[targets.Length];
            for (var i = 0; i < targets.Length; i++)
            {
                var item = targets[i];
                if (item is null)
                {
                    throw new GraftException(GraftErrorCodes.SelectorInvalid, $"annotations[{index}].{targetsName}[{i}] must not be null.");
                }

                var resolved = McpSelectors.RequireWireSide(null, item, idName, $"{targetsName}[{i}]");
                validated[i] = resolved;
            }

            return (null, validated, null);
        }

        var pixelRect = rect!.Value;
        if (!pixelRect.IsValid)
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"annotations[{index}].{rectName} must have x >= 0, y >= 0, width > 0, and height > 0."
            );
        }

        return (null, null, pixelRect);
    }
}
