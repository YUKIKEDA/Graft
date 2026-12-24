using Graft.Core;
using Graft.Core.Scenario;
using Graft.Protocol;

namespace Graft.Docs;

/// <summary>
/// Pure-managed <see cref="IScenarioAnnotationWriter"/> that writes SVG overlays, versioned (<c>v: 1</c>) sidecar JSON,
/// and optional baked PNGs when an <see cref="IAnnotationRenderer"/> is supplied.
/// </summary>
public sealed class DocsScenarioAnnotationWriter : IScenarioAnnotationWriter
{
    private readonly IAnnotationRenderer? _annotationRenderer;

    /// <summary>
    /// Initializes a new instance of the <see cref="DocsScenarioAnnotationWriter"/> class.
    /// </summary>
    /// <param name="annotationRenderer">Optional renderer used when <c>format</c> is <c>bakedPng</c>.</param>
    public DocsScenarioAnnotationWriter(IAnnotationRenderer? annotationRenderer = null)
    {
        _annotationRenderer = annotationRenderer;
    }

    /// <inheritdoc />
    public Task WriteAsync(
        Screenshot screenshot,
        ScreenshotOperation operation,
        string outputPath,
        string? sidecarPath,
        IReadOnlyDictionary<int, (string? TargetId, string? FromId, string? ToId)> targetIds,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(screenshot);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(targetIds);

        if (!ScreenshotOutputFormat.TryNormalize(operation.Format, out var normalizedFormat))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "format must be 'png', 'svg', or 'bakedPng'.");
        }

        var resolvedFormat = normalizedFormat ?? ScreenshotOutputFormat.Png;
        EnsureAnnotationsSupportedForFormat(resolvedFormat, operation.Annotations is { Count: > 0 });

        var layoutMode = ParseLayoutMode(operation.LayoutMode);
        var compiled = CompileAnnotations(operation.Annotations, targetIds);
        return WriteOutputsAsync(
            screenshot,
            operation,
            outputPath,
            resolvedFormat,
            sidecarPath,
            layoutMode,
            compiled,
            _annotationRenderer,
            cancellationToken
        );
    }

    internal static AnnotationLayoutMode ParseLayoutMode(string? value)
    {
        if (value is null)
        {
            return AnnotationLayoutMode.Strict;
        }

        if (!ScreenshotLayoutModes.TryNormalize(value, out var normalized) || normalized is null)
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"layoutMode must be '{ScreenshotLayoutModes.Strict}' or '{ScreenshotLayoutModes.BestEffort}'."
            );
        }

        return string.Equals(normalized, ScreenshotLayoutModes.BestEffort, StringComparison.Ordinal)
            ? AnnotationLayoutMode.BestEffort
            : AnnotationLayoutMode.Strict;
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

    internal static void EnsureRendererAvailable(string format, IAnnotationRenderer? renderer)
    {
        if (string.Equals(format, ScreenshotOutputFormat.BakedPng, StringComparison.Ordinal) && renderer is null)
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                "format='bakedPng' requires an IAnnotationRenderer (for example Graft.Docs.Skia.SkiaAnnotationRenderer) to be registered."
            );
        }
    }

    internal static (CalloutPlacement? Placement, RedactionMode? Mode) ValidateEntryFields(ScreenshotAnnotationSpec? entry, int index)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.Type))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].type is required.");
        }

        switch (entry.Type)
        {
            case AnnotationSpec.HighlightType:
            case AnnotationSpec.ArrowType:
                return (null, null);

            case AnnotationSpec.CalloutType:
                if (string.IsNullOrWhiteSpace(entry.Label))
                {
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].label is required for callout.");
                }

                return (ParsePlacement(entry.Placement, index), null);

            case AnnotationSpec.BadgeType:
                if (entry.Step is not > 0)
                {
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].step must be a positive integer.");
                }

                return (null, null);

            case AnnotationSpec.RedactType:
                return (null, ParseRedactionMode(entry.Mode, index));

            default:
                throw new GraftException(
                    GraftErrorCodes.ActionFailed,
                    $"annotations[{index}].type '{entry.Type}' is unsupported. Expected highlight, callout, badge, arrow, or redact."
                );
        }
    }

    internal static List<AnnotationSpec> CompileAnnotations(
        IReadOnlyList<ScreenshotAnnotationSpec>? annotations,
        IReadOnlyDictionary<int, (string? TargetId, string? FromId, string? ToId)> targetIds
    )
    {
        if (annotations is not { Count: > 0 })
        {
            return [];
        }

        var compiled = new List<AnnotationSpec>(annotations.Count);
        for (var i = 0; i < annotations.Count; i++)
        {
            var entry = annotations[i];
            var (placement, mode) = ValidateEntryFields(entry, i);

            if (!targetIds.TryGetValue(i, out var ids))
            {
                throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{i}] is missing resolved target ids.");
            }

            switch (entry.Type)
            {
                case AnnotationSpec.HighlightType:
                    compiled.Add(
                        new AnnotationSpec
                        {
                            Type = AnnotationSpec.HighlightType,
                            TargetId = RequireTargetId(ids.TargetId, i, "target"),
                            Spotlight = entry.Spotlight,
                        }
                    );
                    break;

                case AnnotationSpec.CalloutType:
                    compiled.Add(
                        new AnnotationSpec
                        {
                            Type = AnnotationSpec.CalloutType,
                            TargetId = RequireTargetId(ids.TargetId, i, "target"),
                            Label = entry.Label,
                            Placement = placement,
                        }
                    );
                    break;

                case AnnotationSpec.BadgeType:
                    compiled.Add(
                        new AnnotationSpec
                        {
                            Type = AnnotationSpec.BadgeType,
                            TargetId = RequireTargetId(ids.TargetId, i, "target"),
                            Step = entry.Step,
                        }
                    );
                    break;

                case AnnotationSpec.ArrowType:
                    compiled.Add(
                        new AnnotationSpec
                        {
                            Type = AnnotationSpec.ArrowType,
                            FromTargetId = RequireTargetId(ids.FromId, i, "from"),
                            ToTargetId = RequireTargetId(ids.ToId, i, "to"),
                            Label = entry.Label,
                        }
                    );
                    break;

                case AnnotationSpec.RedactType:
                    compiled.Add(
                        new AnnotationSpec
                        {
                            Type = AnnotationSpec.RedactType,
                            TargetId = RequireTargetId(ids.TargetId, i, "target"),
                            Mode = mode,
                        }
                    );
                    break;
            }
        }

        return compiled;
    }

    private static async Task WriteOutputsAsync(
        Screenshot screenshot,
        ScreenshotOperation operation,
        string outputPath,
        string format,
        string? sidecarPath,
        AnnotationLayoutMode layoutMode,
        IReadOnlyList<AnnotationSpec> annotations,
        IAnnotationRenderer? renderer,
        CancellationToken cancellationToken
    )
    {
        try
        {
            if (string.Equals(format, ScreenshotOutputFormat.BakedPng, StringComparison.Ordinal))
            {
                EnsureRendererAvailable(format, renderer);
                var annotated = BuildAnnotated(screenshot, operation, Path.GetFileName(outputPath), layoutMode, annotations);
                await annotated.SaveBakedPngAsync(renderer!, outputPath, sidecarPath, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (string.Equals(format, ScreenshotOutputFormat.Svg, StringComparison.Ordinal))
            {
                var annotated = BuildAnnotated(screenshot, operation, Path.GetFileName(outputPath), layoutMode, annotations);
                await annotated
                    .SaveSvgAsync(outputPath, embedPng: true, sidecarPath: sidecarPath, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            EnsureAnnotationsSupportedForFormat(format, annotations.Count > 0);

            await screenshot.SaveAsync(outputPath, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(sidecarPath))
            {
                var annotated = BuildAnnotated(screenshot, operation, Path.GetFileName(outputPath), layoutMode, annotations);
                await annotated.SaveSidecarAsync(sidecarPath, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
        catch (AnnotationLayoutException ex)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, ex.Message, ex);
        }
    }

    private static AnnotatedScreenshot BuildAnnotated(
        Screenshot screenshot,
        ScreenshotOperation operation,
        string imagePath,
        AnnotationLayoutMode layoutMode,
        IReadOnlyList<AnnotationSpec> annotations
    )
    {
        var builder = screenshot.Annotate(imagePath: imagePath, background: operation.Background).WithLayoutMode(layoutMode);

        if (operation.Avoid is { Count: > 0 } avoidList)
        {
            var (_, _, avoidTargetIds) = ScenarioRunner.BuildScreenshotCaptureOptionsWithAvoid(operation);
            for (var i = 0; i < avoidList.Count; i++)
            {
                var avoid = avoidList[i];
                if (avoid is null)
                {
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{i}] must not be null.");
                }

                if (avoid.Rect is { } rect)
                {
                    try
                    {
                        builder.Avoid(rect);
                    }
                    catch (ArgumentOutOfRangeException ex)
                    {
                        throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{i}] is invalid: {ex.Message}", ex);
                    }
                }
                else if (avoid.Target is { } target)
                {
                    var candidateId = avoidTargetIds.TryGetValue(i, out var registeredId) ? registeredId : target.AutomationId;
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(candidateId))
                        {
                            builder.Avoid(candidateId);
                        }
                        else
                        {
                            throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{i}] target was not found in captured screenshot bounds.");
                        }
                    }
                    catch (InvalidOperationException ex)
                    {
                        if (
                            !string.IsNullOrWhiteSpace(target.AutomationId)
                            && !string.Equals(candidateId, target.AutomationId, StringComparison.Ordinal)
                        )
                        {
                            try
                            {
                                builder.Avoid(target.AutomationId);
                                continue;
                            }
                            catch (InvalidOperationException)
                            {
                                // Fall through to action.failed below.
                            }
                        }

                        throw new GraftException(GraftErrorCodes.ActionFailed, $"avoid[{i}]: {ex.Message}", ex);
                    }
                }
            }
        }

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
                    builder.Arrow(entry.FromTargetId!, entry.ToTargetId!, entry.Label);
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

    private static string RequireTargetId(string? id, int index, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].{fieldName} is required.");
        }

        return id;
    }
}
