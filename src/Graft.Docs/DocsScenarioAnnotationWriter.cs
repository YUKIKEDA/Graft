using Graft.Core;
using Graft.Core.Imaging;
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
        ArgumentNullException.ThrowIfNull(targetIds);
        return WriteAsync(
            screenshot,
            operation,
            outputPath,
            sidecarPath,
            ScenarioScreenshotTargetMap.FromLegacyDictionary(targetIds),
            cancellationToken
        );
    }

    /// <inheritdoc />
    public async Task WriteAsync(
        Screenshot screenshot,
        ScreenshotOperation operation,
        string outputPath,
        string? sidecarPath,
        ScenarioScreenshotTargetMap targetMap,
        CancellationToken cancellationToken = default
    ) => _ = await WriteAndTransformAsync(screenshot, operation, outputPath, sidecarPath, targetMap, cancellationToken).ConfigureAwait(false);

    internal Task<Screenshot> WriteAndTransformAsync(
        Screenshot screenshot,
        ScreenshotOperation operation,
        string outputPath,
        string? sidecarPath,
        ScenarioScreenshotTargetMap targetMap,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(screenshot);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(targetMap);

        if (!ScreenshotOutputFormat.TryNormalize(operation.Format, out var normalizedFormat))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "format must be 'png', 'svg', or 'bakedPng'.");
        }

        var resolvedFormat = normalizedFormat ?? ScreenshotOutputFormat.Png;
        EnsureAnnotationsSupportedForFormat(resolvedFormat, operation.Annotations is { Count: > 0 });

        if (operation.CanvasBackground is not null && !CssColorParser.TryParseRgba(operation.CanvasBackground, out _, out _, out _, out _))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"canvasBackground '{operation.CanvasBackground}' is not a valid CSS color.");
        }

        if (operation.Crop?.Kind == ScreenshotCropKind.Annotations && operation.Annotations is not { Count: > 0 })
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "crop mode 'annotations' requires at least one entry in 'annotations'.");
        }

        if (operation.Crop?.Kind == ScreenshotCropKind.Targets && targetMap.CropTargetIds.Count == 0)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "crop targets are missing resolved target ids.");
        }

        var compiled = CompileAnnotations(operation.Annotations, targetMap);
        return WriteOutputsAsync(
            screenshot,
            outputPath,
            resolvedFormat,
            sidecarPath,
            operation.Background,
            compiled,
            operation.Crop,
            targetMap.CropTargetIds,
            operation.CanvasPadding,
            operation.CanvasBackground,
            _annotationRenderer,
            cancellationToken
        );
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
    ) => CompileAnnotations(annotations, ScenarioScreenshotTargetMap.FromLegacyDictionary(targetIds));

    internal static List<AnnotationSpec> CompileAnnotations(
        IReadOnlyList<ScreenshotAnnotationSpec>? annotations,
        ScenarioScreenshotTargetMap targetMap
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

            if (!targetMap.Annotations.TryGetValue(i, out var ids))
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

    private static async Task<Screenshot> WriteOutputsAsync(
        Screenshot screenshot,
        string outputPath,
        string format,
        string? sidecarPath,
        string? background,
        IReadOnlyList<AnnotationSpec> annotations,
        ScreenshotCropSpec? crop,
        IReadOnlyList<string> cropTargetIds,
        CanvasPadding? canvasPadding,
        string? canvasBackground,
        IAnnotationRenderer? renderer,
        CancellationToken cancellationToken
    )
    {
        if (string.Equals(format, ScreenshotOutputFormat.BakedPng, StringComparison.Ordinal))
        {
            EnsureRendererAvailable(format, renderer);
            var annotated = BuildAnnotated(
                screenshot,
                Path.GetFileName(outputPath),
                background,
                annotations,
                crop,
                cropTargetIds,
                canvasPadding,
                canvasBackground
            );
            await annotated.SaveBakedPngAsync(renderer!, outputPath, sidecarPath, cancellationToken).ConfigureAwait(false);
            return annotated.Screenshot;
        }

        if (string.Equals(format, ScreenshotOutputFormat.Svg, StringComparison.Ordinal))
        {
            var annotated = BuildAnnotated(
                screenshot,
                Path.GetFileName(outputPath),
                background,
                annotations,
                crop,
                cropTargetIds,
                canvasPadding,
                canvasBackground
            );
            await annotated
                .SaveSvgAsync(outputPath, embedPng: true, sidecarPath: sidecarPath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return annotated.Screenshot;
        }

        EnsureAnnotationsSupportedForFormat(format, annotations.Count > 0);

        var plainAnnotated = BuildAnnotated(
            screenshot,
            Path.GetFileName(outputPath),
            background,
            annotations,
            crop,
            cropTargetIds,
            canvasPadding,
            canvasBackground
        );
        await plainAnnotated.Screenshot.SaveAsync(outputPath, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(sidecarPath))
        {
            await plainAnnotated.SaveSidecarAsync(sidecarPath, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return plainAnnotated.Screenshot;
    }

    private static AnnotatedScreenshot BuildAnnotated(
        Screenshot screenshot,
        string imagePath,
        string? background,
        IReadOnlyList<AnnotationSpec> annotations,
        ScreenshotCropSpec? crop,
        IReadOnlyList<string> cropTargetIds,
        CanvasPadding? canvasPadding,
        string? canvasBackground
    )
    {
        try
        {
            var builder = screenshot.Annotate(imagePath: imagePath, background: background);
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

            if (crop is not null)
            {
                switch (crop.Kind)
                {
                    case ScreenshotCropKind.Rect:
                        builder.WithCrop(crop.Rect!.Value);
                        break;
                    case ScreenshotCropKind.Targets:
                        builder.WithCropTargets(cropTargetIds, crop.PaddingPx);
                        break;
                    case ScreenshotCropKind.Annotations:
                        builder.WithCropToAnnotations(crop.PaddingPx);
                        break;
                }
            }

            if (canvasPadding is not null || canvasBackground is not null)
            {
                builder.WithCanvasPadding(canvasPadding ?? CanvasPadding.Zero, canvasBackground);
            }

            return builder.Build();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, ex.Message, ex);
        }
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
