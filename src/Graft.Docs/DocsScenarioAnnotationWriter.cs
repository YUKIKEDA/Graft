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

        var resolvedTheme = ValidateAndConvertTheme(operation.Theme);
        var compiled = CompileAnnotations(operation.Annotations, targetIds);
        return WriteOutputsAsync(
            screenshot,
            outputPath,
            resolvedFormat,
            sidecarPath,
            operation.Background,
            resolvedTheme,
            compiled,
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

    internal static AnnotationTheme ValidateAndConvertTheme(ScreenshotThemeSpec? themeSpec)
    {
        if (themeSpec is null)
        {
            return AnnotationTheme.Default;
        }

        ScreenshotStyleValidation.ValidateTheme(themeSpec, "theme");
        var defaults = AnnotationTheme.Default;
        return new AnnotationTheme
        {
            AccentColor = themeSpec.AccentColor ?? defaults.AccentColor,
            StrokeWidth = themeSpec.StrokeWidth ?? defaults.StrokeWidth,
            FontFamily = themeSpec.FontFamily ?? defaults.FontFamily,
            BadgeRadius = themeSpec.BadgeRadius ?? defaults.BadgeRadius,
            CornerRadius = themeSpec.CornerRadius ?? defaults.CornerRadius,
            SpotlightColor = themeSpec.SpotlightColor ?? defaults.SpotlightColor,
            BadgeTextColor = themeSpec.BadgeTextColor ?? defaults.BadgeTextColor,
            CalloutBackgroundColor = themeSpec.CalloutBackgroundColor ?? defaults.CalloutBackgroundColor,
            CalloutTextColor = themeSpec.CalloutTextColor ?? defaults.CalloutTextColor,
            RedactColor = themeSpec.RedactColor ?? defaults.RedactColor,
            HighlightFillColor = themeSpec.HighlightFillColor,
            CalloutStyle = ParseCalloutStyle(themeSpec.CalloutStyle, "theme.calloutStyle"),
            CalloutBorderColor = themeSpec.CalloutBorderColor,
            CalloutFontSize = themeSpec.CalloutFontSize,
            CalloutFontWeight = ScreenshotStyleValidation.NormalizeOptionalFontWeight(themeSpec.CalloutFontWeight, "theme.calloutFontWeight"),
            CalloutPadding = ToAnnotationPadding(themeSpec.CalloutPadding),
            BadgeFillColor = themeSpec.BadgeFillColor,
            BadgeBorderColor = themeSpec.BadgeBorderColor,
            BadgeFontSize = themeSpec.BadgeFontSize,
            BadgeFontWeight = ScreenshotStyleValidation.NormalizeOptionalFontWeight(themeSpec.BadgeFontWeight, "theme.badgeFontWeight"),
            ArrowFontSize = themeSpec.ArrowFontSize,
            ArrowFontWeight = ScreenshotStyleValidation.NormalizeOptionalFontWeight(themeSpec.ArrowFontWeight, "theme.arrowFontWeight"),
        };
    }

    internal static (CalloutPlacement? Placement, CalloutStyle? CalloutStyle, RedactionMode? Mode, AnnotationStyle? Style) ValidateEntryFields(
        ScreenshotAnnotationSpec? entry,
        int index
    )
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.Type))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].type is required.");
        }

        var style = ValidateAndConvertStyle(entry.Style, $"annotations[{index}].style");

        if (!string.Equals(entry.Type, AnnotationSpec.CalloutType, StringComparison.Ordinal) && entry.CalloutStyle is not null)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].calloutStyle is only supported for callout annotations.");
        }

        switch (entry.Type)
        {
            case AnnotationSpec.HighlightType:
            case AnnotationSpec.ArrowType:
                return (null, null, null, style);

            case AnnotationSpec.CalloutType:
                if (string.IsNullOrWhiteSpace(entry.Label))
                {
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].label is required for callout.");
                }

                return (
                    ParsePlacement(entry.Placement, index),
                    ParseCalloutStyle(entry.CalloutStyle, $"annotations[{index}].calloutStyle"),
                    null,
                    style
                );

            case AnnotationSpec.BadgeType:
                ScreenshotStyleValidation.ValidateBadgeStepOrLabel(entry.Step, entry.Label, $"annotations[{index}]");
                return (null, null, null, style);

            case AnnotationSpec.RedactType:
                return (null, null, ParseRedactionMode(entry.Mode, index), style);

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
            var (placement, calloutStyle, mode, style) = ValidateEntryFields(entry, i);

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
                            Style = style,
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
                            CalloutStyle = calloutStyle,
                            Style = style,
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
                            Label = entry.Label,
                            Style = style,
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
                            Style = style,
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
                            Style = style,
                        }
                    );
                    break;
            }
        }

        return compiled;
    }

    private static async Task WriteOutputsAsync(
        Screenshot screenshot,
        string outputPath,
        string format,
        string? sidecarPath,
        string? background,
        AnnotationTheme theme,
        IReadOnlyList<AnnotationSpec> annotations,
        IAnnotationRenderer? renderer,
        CancellationToken cancellationToken
    )
    {
        if (string.Equals(format, ScreenshotOutputFormat.BakedPng, StringComparison.Ordinal))
        {
            EnsureRendererAvailable(format, renderer);
            var annotated = BuildAnnotated(screenshot, Path.GetFileName(outputPath), background, theme, annotations);
            await annotated.SaveBakedPngAsync(renderer!, outputPath, sidecarPath, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (string.Equals(format, ScreenshotOutputFormat.Svg, StringComparison.Ordinal))
        {
            var annotated = BuildAnnotated(screenshot, Path.GetFileName(outputPath), background, theme, annotations);
            await annotated
                .SaveSvgAsync(outputPath, embedPng: true, sidecarPath: sidecarPath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        EnsureAnnotationsSupportedForFormat(format, annotations.Count > 0);

        await screenshot.SaveAsync(outputPath, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(sidecarPath))
        {
            var annotated = BuildAnnotated(screenshot, Path.GetFileName(outputPath), background, theme, annotations);
            await annotated.SaveSidecarAsync(sidecarPath, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    private static AnnotatedScreenshot BuildAnnotated(
        Screenshot screenshot,
        string imagePath,
        string? background,
        AnnotationTheme theme,
        IReadOnlyList<AnnotationSpec> annotations
    )
    {
        var builder = screenshot.Annotate(theme: theme, imagePath: imagePath, background: background);
        foreach (var entry in annotations)
        {
            switch (entry.Type)
            {
                case AnnotationSpec.HighlightType:
                    builder.Highlight(entry.TargetId!, entry.Spotlight, entry.Style);
                    break;
                case AnnotationSpec.CalloutType:
                    builder.Callout(entry.TargetId!, entry.Label!, entry.Placement ?? CalloutPlacement.Auto, entry.CalloutStyle, entry.Style);
                    break;
                case AnnotationSpec.BadgeType:
                    if (entry.Step.HasValue)
                    {
                        builder.NumberedStep(entry.TargetId!, entry.Step.Value, entry.Style);
                    }
                    else
                    {
                        builder.Badge(entry.TargetId!, entry.Label!, entry.Style);
                    }

                    break;
                case AnnotationSpec.ArrowType:
                    builder.Arrow(entry.FromTargetId!, entry.ToTargetId!, entry.Label, entry.Style);
                    break;
                case AnnotationSpec.RedactType:
                    builder.Redact(entry.TargetId!, entry.Mode ?? RedactionMode.Solid, entry.Style);
                    break;
            }
        }

        return builder.Build();
    }

    private static AnnotationStyle? ValidateAndConvertStyle(ScreenshotAnnotationStyleSpec? styleSpec, string context)
    {
        if (styleSpec is null)
        {
            return null;
        }

        ScreenshotStyleValidation.ValidateStyle(styleSpec, context);
        return new AnnotationStyle
        {
            BorderColor = styleSpec.BorderColor,
            StrokeWidth = styleSpec.StrokeWidth,
            FillColor = styleSpec.FillColor,
            TextColor = styleSpec.TextColor,
            FontSize = styleSpec.FontSize,
            FontWeight = ScreenshotStyleValidation.NormalizeOptionalFontWeight(styleSpec.FontWeight, $"{context}.fontWeight"),
            Padding = ToAnnotationPadding(styleSpec.Padding),
            CornerRadius = styleSpec.CornerRadius,
        };
    }

    private static AnnotationPadding? ToAnnotationPadding(ScreenshotPaddingSpec? spec) =>
        spec is { } p ? new AnnotationPadding(p.Top, p.Right, p.Bottom, p.Left) : null;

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

    private static CalloutStyle? ParseCalloutStyle(string? value, string fieldContext) =>
        value switch
        {
            null or "" => null,
            "leader" => CalloutStyle.Leader,
            "speech" => CalloutStyle.Speech,
            "tag" => CalloutStyle.Tag,
            "plain" => CalloutStyle.Plain,
            _ => throw new GraftException(GraftErrorCodes.ActionFailed, $"{fieldContext} must be 'leader', 'speech', 'tag', or 'plain'."),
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
