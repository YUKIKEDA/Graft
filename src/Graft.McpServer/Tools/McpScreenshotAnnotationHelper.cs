using System.Globalization;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Docs;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.McpServer.Tools;

/// <summary>
/// Compiles and writes annotated documentation screenshots for <c>graft_screenshot</c>.
/// </summary>
internal static class McpScreenshotAnnotationHelper
{
    public static (ScreenshotCaptureOptions Options, IReadOnlyList<CompiledAnnotation> Compiled) Prepare(
        IReadOnlyList<McpScreenshotAnnotation>? annotations,
        int? paddingPx,
        string? background,
        double? dpi = null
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

        var targets = new List<ScreenshotTarget>();
        var idsByKey = new Dictionary<string, string>(StringComparer.Ordinal);
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        var compiled = new List<CompiledAnnotation>();

        string AllocateFallbackId()
        {
            var index = targets.Count;
            while (true)
            {
                var candidate = $"target-{index++}";
                if (usedIds.Add(candidate))
                {
                    return candidate;
                }
            }
        }

        string Register(Selector selector)
        {
            var key = $"{selector.AutomationId}\0{selector.Name}\0{selector.ControlType}\0{selector.NearAutomationId}\0{selector.Nth}";
            if (idsByKey.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var id =
                !string.IsNullOrWhiteSpace(selector.AutomationId) && usedIds.Add(selector.AutomationId)
                    ? selector.AutomationId
                    : AllocateFallbackId();

            idsByKey[key] = id;
            targets.Add(
                new ScreenshotTarget
                {
                    Id = id,
                    Selector = new SelectorQuery
                    {
                        AutomationId = selector.AutomationId,
                        Name = selector.Name,
                        ControlType = selector.ControlType,
                        NearAutomationId = selector.NearAutomationId,
                        Nth = selector.Nth,
                    },
                }
            );
            return id;
        }

        if (annotations is { Count: > 0 })
        {
            for (var i = 0; i < annotations.Count; i++)
            {
                var entry = annotations[i];
                if (entry is null || string.IsNullOrWhiteSpace(entry.Type))
                {
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{i}].type is required.");
                }

                switch (entry.Type)
                {
                    case AnnotationSpec.HighlightType:
                        compiled.Add(
                            new CompiledAnnotation(
                                AnnotationSpec.HighlightType,
                                TargetId: Register(McpSelectors.Require(entry.AutomationId, entry.Target)),
                                Spotlight: entry.Spotlight
                            )
                        );
                        break;

                    case AnnotationSpec.CalloutType:
                        if (string.IsNullOrWhiteSpace(entry.Label))
                        {
                            throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{i}].label is required for callout.");
                        }

                        var placement = ParsePlacement(entry.Placement, i);
                        compiled.Add(
                            new CompiledAnnotation(
                                AnnotationSpec.CalloutType,
                                TargetId: Register(McpSelectors.Require(entry.AutomationId, entry.Target)),
                                Label: entry.Label,
                                Placement: placement
                            )
                        );
                        break;

                    case AnnotationSpec.BadgeType:
                        if (entry.Step is not int step || step <= 0)
                        {
                            throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{i}].step must be a positive integer.");
                        }

                        compiled.Add(
                            new CompiledAnnotation(
                                AnnotationSpec.BadgeType,
                                TargetId: Register(McpSelectors.Require(entry.AutomationId, entry.Target)),
                                Step: step
                            )
                        );
                        break;

                    case AnnotationSpec.ArrowType:
                        compiled.Add(
                            new CompiledAnnotation(
                                AnnotationSpec.ArrowType,
                                FromId: Register(McpSelectors.Require(entry.FromAutomationId, entry.From)),
                                ToId: Register(McpSelectors.Require(entry.ToAutomationId, entry.To)),
                                Label: entry.Label
                            )
                        );
                        break;

                    case AnnotationSpec.RedactType:
                        var mode = ParseRedactionMode(entry.Mode, i);
                        compiled.Add(
                            new CompiledAnnotation(
                                AnnotationSpec.RedactType,
                                TargetId: Register(McpSelectors.Require(entry.AutomationId, entry.Target)),
                                Mode: mode
                            )
                        );
                        break;

                    default:
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"annotations[{i}].type '{entry.Type}' is unsupported. Expected highlight, callout, badge, arrow, or redact."
                        );
                }
            }
        }

        return (
            new ScreenshotCaptureOptions
            {
                PaddingPx = paddingPx,
                Background = normalizedBackground,
                Dpi = dpi,
                Targets = targets.Count > 0 ? targets : null,
            },
            compiled
        );
    }

    public static async Task WriteOutputsAsync(
        Screenshot shot,
        string outputPath,
        string format,
        string? sidecarPath,
        string? background,
        IReadOnlyList<CompiledAnnotation> annotations,
        IAnnotationRenderer? renderer,
        CancellationToken cancellationToken
    )
    {
        if (string.Equals(format, ScreenshotOutputFormat.BakedPng, StringComparison.Ordinal))
        {
            if (renderer is null)
            {
                throw new GraftException(
                    GraftErrorCodes.ActionFailed,
                    "format='bakedPng' requires an IAnnotationRenderer (for example Graft.Docs.Skia.SkiaAnnotationRenderer) to be registered."
                );
            }

            var annotated = BuildAnnotated(shot, Path.GetFileName(outputPath), background, annotations);
            await annotated.SaveBakedPngAsync(renderer, outputPath, sidecarPath, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (string.Equals(format, ScreenshotOutputFormat.Svg, StringComparison.Ordinal))
        {
            var annotated = BuildAnnotated(shot, Path.GetFileName(outputPath), background, annotations);
            await annotated
                .SaveSvgAsync(outputPath, embedPng: true, sidecarPath: sidecarPath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        EnsureAnnotationsSupportedForFormat(format, annotations is { Count: > 0 });

        await shot.SaveAsync(outputPath, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(sidecarPath))
        {
            var annotated = BuildAnnotated(shot, Path.GetFileName(outputPath), background, annotations);
            await annotated.SaveSidecarAsync(sidecarPath, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    public static AnnotatedScreenshot BuildAnnotated(
        Screenshot shot,
        string imagePath,
        string? background,
        IReadOnlyList<CompiledAnnotation> annotations
    )
    {
        var builder = shot.Annotate(imagePath: imagePath, background: background);
        foreach (var entry in annotations)
        {
            switch (entry.Type)
            {
                case AnnotationSpec.HighlightType:
                    builder.Highlight(entry.TargetId!, entry.Spotlight);
                    break;
                case AnnotationSpec.CalloutType:
                    builder.Callout(entry.TargetId!, entry.Label!, entry.Placement ?? CalloutPlacement.Auto);
                    break;
                case AnnotationSpec.BadgeType:
                    builder.NumberedStep(entry.TargetId!, entry.Step!.Value);
                    break;
                case AnnotationSpec.ArrowType:
                    builder.Arrow(entry.FromId!, entry.ToId!, entry.Label);
                    break;
                case AnnotationSpec.RedactType:
                    builder.Redact(entry.TargetId!, entry.Mode ?? RedactionMode.Solid);
                    break;
            }
        }

        return builder.Build();
    }

    internal static void EnsureAnnotationsSupportedForFormat(string format, bool hasAnnotations)
    {
        if (
            hasAnnotations
            && !string.Equals(format, ScreenshotOutputFormat.Svg, StringComparison.Ordinal)
            && !string.Equals(format, ScreenshotOutputFormat.BakedPng, StringComparison.Ordinal)
        )
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                "Annotations cannot be rendered when format is 'png'. Use format='svg' or format='bakedPng'."
            );
        }
    }

    internal static CalloutPlacement ParsePlacement(string? value, int index) =>
        value switch
        {
            null or "" or "auto" => CalloutPlacement.Auto,
            "top" => CalloutPlacement.Top,
            "bottom" => CalloutPlacement.Bottom,
            "left" => CalloutPlacement.Left,
            "right" => CalloutPlacement.Right,
            _ => throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"annotations[{index}].placement must be 'auto', 'top', 'bottom', 'left', or 'right'."
            ),
        };

    internal static RedactionMode ParseRedactionMode(string? value, int index) =>
        value switch
        {
            null or "" or "Solid" => RedactionMode.Solid,
            "Blur" => RedactionMode.Blur,
            "Pixelate" => RedactionMode.Pixelate,
            _ => throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].mode must be 'Solid', 'Blur', or 'Pixelate'."),
        };

    internal sealed record CompiledAnnotation(
        string Type,
        string? TargetId = null,
        string? FromId = null,
        string? ToId = null,
        string? Label = null,
        CalloutPlacement? Placement = null,
        int? Step = null,
        bool Spotlight = false,
        RedactionMode? Mode = null
    );
}
