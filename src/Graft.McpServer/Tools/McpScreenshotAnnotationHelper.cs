using System.ComponentModel;
using System.Text.Json.Serialization;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Docs;
using Graft.Protocol;

namespace Graft.McpServer.Tools;

/// <summary>
/// Declarative annotation entry accepted by the MCP <c>graft_screenshot</c> tool.
/// </summary>
public sealed class McpScreenshotAnnotation
{
    /// <summary>
    /// Gets or sets the annotation type (<c>highlight</c>, <c>callout</c>, <c>badge</c>, <c>arrow</c>, or <c>redact</c>).
    /// </summary>
    [JsonPropertyName("type")]
    [Description("Annotation type: highlight, callout, badge, arrow, or redact.")]
    public required string Type { get; set; }

    /// <summary>
    /// Gets or sets the target automation id for non-arrow annotations.
    /// </summary>
    [JsonPropertyName("automationId")]
    [Description("Target automation id (omit when target is set).")]
    public string? AutomationId { get; set; }

    /// <summary>
    /// Gets or sets the public selector target for non-arrow annotations.
    /// </summary>
    [JsonPropertyName("target")]
    [Description("Target public selector (omit when automationId is set).")]
    public Selector? Target { get; set; }

    /// <summary>
    /// Gets or sets the source automation id for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("fromAutomationId")]
    [Description("Arrow source automation id (omit when from is set).")]
    public string? FromAutomationId { get; set; }

    /// <summary>
    /// Gets or sets the source selector for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("from")]
    [Description("Arrow source public selector (omit when fromAutomationId is set).")]
    public Selector? From { get; set; }

    /// <summary>
    /// Gets or sets the destination automation id for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("toAutomationId")]
    [Description("Arrow destination automation id (omit when to is set).")]
    public string? ToAutomationId { get; set; }

    /// <summary>
    /// Gets or sets the destination selector for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("to")]
    [Description("Arrow destination public selector (omit when toAutomationId is set).")]
    public Selector? To { get; set; }

    /// <summary>
    /// Gets or sets the text label for <c>callout</c> or <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("label")]
    [Description("Text label for callout (required) or arrow (optional).")]
    public string? Label { get; set; }

    /// <summary>
    /// Gets or sets the callout placement (<c>auto</c>, <c>top</c>, <c>bottom</c>, <c>left</c>, or <c>right</c>).
    /// </summary>
    [JsonPropertyName("placement")]
    [Description("Callout placement: auto, top, bottom, left, or right.")]
    public string? Placement { get; set; }

    /// <summary>
    /// Gets or sets the positive step numeral for <c>badge</c>.
    /// </summary>
    [JsonPropertyName("step")]
    [Description("Positive step number for badge.")]
    public int? Step { get; set; }

    /// <summary>
    /// Gets or sets whether <c>highlight</c> dims the surrounding image.
    /// </summary>
    [JsonPropertyName("spotlight")]
    [Description("Dim the image outside the highlight target.")]
    public bool Spotlight { get; set; }

    /// <summary>
    /// Gets or sets the redaction mode (<c>Solid</c>, <c>Blur</c>, or <c>Pixelate</c>).
    /// </summary>
    [JsonPropertyName("mode")]
    [Description("Redaction mode: Solid, Blur, or Pixelate.")]
    public string? Mode { get; set; }
}

/// <summary>
/// Compiles and writes annotated documentation screenshots for <c>graft_screenshot</c>.
/// </summary>
internal static class McpScreenshotAnnotationHelper
{
    public static (ScreenshotCaptureOptions Options, IReadOnlyList<CompiledAnnotation> Compiled) Prepare(
        IReadOnlyList<McpScreenshotAnnotation>? annotations,
        int? paddingPx,
        string? background
    )
    {
        if (paddingPx is < 0)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "paddingPx must be a non-negative integer.");
        }

        if (!Graft.Protocol.Messages.ScreenshotBackground.TryNormalize(background, out var normalizedBackground))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "background must be 'transparent', 'theme', or 'white'.");
        }

        var targets = new List<ScreenshotTarget>();
        var idsByKey = new Dictionary<string, string>(StringComparer.Ordinal);
        var compiled = new List<CompiledAnnotation>();

        string Register(Selector selector)
        {
            var key = $"{selector.AutomationId}\0{selector.Name}\0{selector.ControlType}\0{selector.NearAutomationId}\0{selector.Nth}";
            if (idsByKey.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var id = !string.IsNullOrWhiteSpace(selector.AutomationId) ? selector.AutomationId : $"target-{targets.Count}";
            if (idsByKey.ContainsValue(id))
            {
                id = $"target-{targets.Count}";
            }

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

    private static CalloutPlacement ParsePlacement(string? value, int index) =>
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

    private static RedactionMode ParseRedactionMode(string? value, int index) =>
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
