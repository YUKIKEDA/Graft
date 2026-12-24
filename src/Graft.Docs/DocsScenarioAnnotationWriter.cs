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
        ArgumentNullException.ThrowIfNull(targetIds);
        return WriteAsync(
            screenshot,
            operation,
            outputPath,
            sidecarPath,
            ScenarioScreenshotTargetMap.FromLegacyTargetIds(targetIds),
            cancellationToken
        );
    }

    /// <inheritdoc />
    public Task WriteAsync(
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

        var resolvedTheme = ValidateAndConvertTheme(operation.Theme);
        var compiled = CompileAnnotations(operation.Annotations, targetMap);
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

    internal static (
        CalloutPlacement? Placement,
        CalloutStyle? CalloutStyle,
        RedactionMode? Mode,
        HighlightBorderPlacement? BorderPlacement,
        double? BorderOffsetPx,
        AnnotationStyle? Style
    ) ValidateEntryFields(ScreenshotAnnotationSpec? entry, int index)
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
            {
                var borderPlacement = ParseBorderPlacement(entry.BorderPlacement, index);
                var borderOffsetPx = ValidateBorderOffsetPx(entry.BorderOffsetPx, index);
                return (null, null, null, borderPlacement, borderOffsetPx, style);
            }

            case AnnotationSpec.ArrowType:
                EnsureNoHighlightOnlyFields(entry, index);
                return (null, null, null, null, null, style);

            case AnnotationSpec.CalloutType:
                EnsureNoHighlightOnlyFields(entry, index);
                if (string.IsNullOrWhiteSpace(entry.Label))
                {
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].label is required for callout.");
                }

                return (
                    ParsePlacement(entry.Placement, index),
                    ParseCalloutStyle(entry.CalloutStyle, $"annotations[{index}].calloutStyle"),
                    null,
                    null,
                    null,
                    style
                );

            case AnnotationSpec.BadgeType:
                EnsureNoHighlightOnlyFields(entry, index);
                ScreenshotStyleValidation.ValidateBadgeStepOrLabel(entry.Step, entry.Label, $"annotations[{index}]");
                return (null, null, null, null, null, style);

            case AnnotationSpec.RedactType:
                EnsureNoHighlightOnlyFields(entry, index);
                return (null, null, ParseRedactionMode(entry.Mode, index), null, null, style);

            default:
                throw new GraftException(
                    GraftErrorCodes.ActionFailed,
                    $"annotations[{index}].type '{entry.Type}' is unsupported. Expected highlight, callout, badge, arrow, or redact."
                );
        }
    }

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
            var (placement, calloutStyle, mode, borderPlacement, borderOffsetPx, style) = ValidateEntryFields(entry, i);

            targetMap.Annotations.TryGetValue(i, out var ids);
            if (ids is null && entry.Rect is null && entry.FromRect is null && entry.ToRect is null)
            {
                throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{i}] is missing resolved target ids.");
            }

            if (string.Equals(entry.Type, AnnotationSpec.ArrowType, StringComparison.Ordinal))
            {
                if (entry.Target is not null || entry.Targets is not null || entry.Rect is not null)
                {
                    throw new GraftException(
                        GraftErrorCodes.ActionFailed,
                        $"annotations[{i}] arrow annotations cannot set target, targets, or rect."
                    );
                }

                var (fromId, fromIds, fromRect) = ResolveCompiledSlot(
                    ids?.FromId,
                    ids?.FromIds,
                    entry.From is not null,
                    entry.FromTargets is not null,
                    entry.FromRect,
                    i,
                    "from",
                    "fromTargets",
                    "fromRect"
                );
                var (toId, toIds, toRect) = ResolveCompiledSlot(
                    ids?.ToId,
                    ids?.ToIds,
                    entry.To is not null,
                    entry.ToTargets is not null,
                    entry.ToRect,
                    i,
                    "to",
                    "toTargets",
                    "toRect"
                );
                compiled.Add(
                    new AnnotationSpec
                    {
                        Type = AnnotationSpec.ArrowType,
                        FromTargetId = fromId,
                        FromTargetIds = fromIds,
                        FromRect = fromRect,
                        ToTargetId = toId,
                        ToTargetIds = toIds,
                        ToRect = toRect,
                        Label = entry.Label,
                        Style = style,
                    }
                );
                continue;
            }

            if (
                entry.From is not null
                || entry.FromTargets is not null
                || entry.FromRect is not null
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

            var (targetId, targetIds, rect) = ResolveCompiledSlot(
                ids?.TargetId,
                ids?.TargetIds,
                entry.Target is not null,
                entry.Targets is not null,
                entry.Rect,
                i,
                "target",
                "targets",
                "rect"
            );

            switch (entry.Type)
            {
                case AnnotationSpec.HighlightType:
                    compiled.Add(
                        new AnnotationSpec
                        {
                            Type = AnnotationSpec.HighlightType,
                            TargetId = targetId,
                            TargetIds = targetIds,
                            Rect = rect,
                            Spotlight = entry.Spotlight,
                            BorderPlacement = borderPlacement,
                            BorderOffsetPx = borderOffsetPx,
                            Style = style,
                        }
                    );
                    break;

                case AnnotationSpec.CalloutType:
                    compiled.Add(
                        new AnnotationSpec
                        {
                            Type = AnnotationSpec.CalloutType,
                            TargetId = targetId,
                            TargetIds = targetIds,
                            Rect = rect,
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
                            TargetId = targetId,
                            TargetIds = targetIds,
                            Rect = rect,
                            Step = entry.Step,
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
                            TargetId = targetId,
                            TargetIds = targetIds,
                            Rect = rect,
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
        try
        {
            var builder = screenshot.Annotate(theme: theme, imagePath: imagePath, background: background);
            foreach (var entry in annotations)
            {
                switch (entry.Type)
                {
                    case AnnotationSpec.HighlightType:
                        builder.Highlight(
                            ToAnnotationTarget(entry.TargetId, entry.TargetIds, entry.Rect),
                            new HighlightOptions(entry.Spotlight, entry.BorderPlacement, entry.BorderOffsetPx),
                            entry.Style
                        );
                        break;
                    case AnnotationSpec.CalloutType:
                        builder.Callout(
                            ToAnnotationTarget(entry.TargetId, entry.TargetIds, entry.Rect),
                            entry.Label!,
                            entry.Placement ?? CalloutPlacement.Auto,
                            entry.CalloutStyle,
                            entry.Style
                        );
                        break;
                    case AnnotationSpec.BadgeType:
                        var badgeTarget = ToAnnotationTarget(entry.TargetId, entry.TargetIds, entry.Rect);
                        if (entry.Step.HasValue)
                        {
                            builder.NumberedStep(badgeTarget, entry.Step.Value, entry.Style);
                        }
                        else
                        {
                            builder.Badge(badgeTarget, entry.Label!, entry.Style);
                        }

                        break;
                    case AnnotationSpec.ArrowType:
                        builder.Arrow(
                            ToAnnotationTarget(entry.FromTargetId, entry.FromTargetIds, entry.FromRect),
                            ToAnnotationTarget(entry.ToTargetId, entry.ToTargetIds, entry.ToRect),
                            entry.Label,
                            entry.Style
                        );
                        break;
                    case AnnotationSpec.RedactType:
                        builder.Redact(
                            ToAnnotationTarget(entry.TargetId, entry.TargetIds, entry.Rect),
                            entry.Mode ?? RedactionMode.Solid,
                            entry.Style
                        );
                        break;
                }
            }

            return builder.Build();
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or ArgumentException or KeyNotFoundException or InvalidOperationException)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, ex.Message, ex);
        }
    }

    private static AnnotationTarget ToAnnotationTarget(string? targetId, IReadOnlyList<string>? targetIds, ScreenshotRect? rect)
    {
        if (targetId is not null)
        {
            return AnnotationTarget.FromId(targetId);
        }

        if (targetIds is not null)
        {
            return AnnotationTarget.Union(targetIds);
        }

        return AnnotationTarget.FromRect(rect!.Value);
    }

    private static (string? TargetId, IReadOnlyList<string>? TargetIds, ScreenshotRect? Rect) ResolveCompiledSlot(
        string? mappedSingleId,
        IReadOnlyList<string>? mappedUnionIds,
        bool hasSingleSpec,
        bool hasUnionSpec,
        ScreenshotRect? rect,
        int index,
        string singleName,
        string unionName,
        string rectName
    )
    {
        var hasSingle = !string.IsNullOrWhiteSpace(mappedSingleId) || hasSingleSpec;
        var hasUnion = mappedUnionIds is not null || hasUnionSpec;
        var hasRect = rect is not null;

        var count = (hasSingle ? 1 : 0) + (hasUnion ? 1 : 0) + (hasRect ? 1 : 0);
        if (count == 0)
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"annotations[{index}] requires exactly one of '{singleName}', '{unionName}', or '{rectName}'."
            );
        }

        if (count > 1)
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"annotations[{index}] must set only one of '{singleName}', '{unionName}', or '{rectName}'."
            );
        }

        if (hasSingle)
        {
            if (string.IsNullOrWhiteSpace(mappedSingleId))
            {
                throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].{singleName} is missing a resolved target id.");
            }

            return (mappedSingleId, null, null);
        }

        if (hasUnion)
        {
            if (mappedUnionIds is not { Count: > 0 })
            {
                throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].{unionName} must contain at least one target.");
            }

            var copy = new string[mappedUnionIds.Count];
            for (var i = 0; i < mappedUnionIds.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(mappedUnionIds[i]))
                {
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].{unionName}[{i}] is missing a resolved target id.");
                }

                copy[i] = mappedUnionIds[i];
            }

            return (null, copy, null);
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

    private static void EnsureNoHighlightOnlyFields(ScreenshotAnnotationSpec entry, int index)
    {
        if (entry.BorderPlacement is not null || entry.BorderOffsetPx is not null)
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"annotations[{index}] borderPlacement and borderOffsetPx are only supported on highlight annotations."
            );
        }
    }

    private static HighlightBorderPlacement? ParseBorderPlacement(string? value, int index)
    {
        if (value is null)
        {
            return null;
        }

        if (!HighlightGeometry.TryParse(value, out var placement))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].borderPlacement must be 'center', 'inside', or 'outside'.");
        }

        return placement;
    }

    private static double? ValidateBorderOffsetPx(double? value, int index)
    {
        if (value is { } offset && (!double.IsFinite(offset) || offset < 0.0))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].borderOffsetPx must be a finite non-negative number.");
        }

        return value;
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
}
