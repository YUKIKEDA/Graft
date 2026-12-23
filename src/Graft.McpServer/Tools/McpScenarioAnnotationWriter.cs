using Graft.Core;
using Graft.Core.Scenario;
using Graft.Docs;
using Graft.Protocol;

namespace Graft.McpServer.Tools;

/// <summary>
/// Pure-managed <see cref="IScenarioAnnotationWriter"/> that delegates SVG, sidecar JSON,
/// and optional baked PNG rendering to <see cref="McpScreenshotAnnotationHelper"/>.
/// </summary>
internal sealed class McpScenarioAnnotationWriter : IScenarioAnnotationWriter
{
    private readonly IAnnotationRenderer? _annotationRenderer;

    /// <summary>
    /// Initializes a new instance of the <see cref="McpScenarioAnnotationWriter"/> class.
    /// </summary>
    /// <param name="annotationRenderer">Optional renderer for <c>bakedPng</c> output.</param>
    public McpScenarioAnnotationWriter(IAnnotationRenderer? annotationRenderer = null)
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
        McpScreenshotAnnotationHelper.EnsureAnnotationsSupportedForFormat(resolvedFormat, operation.Annotations is { Count: > 0 });

        var compiled = CompileAnnotations(operation.Annotations, targetIds);
        return McpScreenshotAnnotationHelper.WriteOutputsAsync(
            screenshot,
            outputPath,
            resolvedFormat,
            sidecarPath,
            operation.Background,
            compiled,
            _annotationRenderer,
            cancellationToken
        );
    }

    private static List<McpScreenshotAnnotationHelper.CompiledAnnotation> CompileAnnotations(
        IReadOnlyList<ScreenshotAnnotationSpec>? annotations,
        IReadOnlyDictionary<int, (string? TargetId, string? FromId, string? ToId)> targetIds
    )
    {
        if (annotations is not { Count: > 0 })
        {
            return [];
        }

        var compiled = new List<McpScreenshotAnnotationHelper.CompiledAnnotation>(annotations.Count);
        for (var i = 0; i < annotations.Count; i++)
        {
            var entry = annotations[i];
            if (entry is null || string.IsNullOrWhiteSpace(entry.Type))
            {
                throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{i}].type is required.");
            }

            if (!targetIds.TryGetValue(i, out var ids))
            {
                throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{i}] is missing resolved target ids.");
            }

            switch (entry.Type)
            {
                case AnnotationSpec.HighlightType:
                    compiled.Add(
                        new McpScreenshotAnnotationHelper.CompiledAnnotation(
                            AnnotationSpec.HighlightType,
                            TargetId: RequireTargetId(ids.TargetId, i, "target"),
                            Spotlight: entry.Spotlight
                        )
                    );
                    break;

                case AnnotationSpec.CalloutType:
                    if (string.IsNullOrWhiteSpace(entry.Label))
                    {
                        throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{i}].label is required for callout.");
                    }

                    compiled.Add(
                        new McpScreenshotAnnotationHelper.CompiledAnnotation(
                            AnnotationSpec.CalloutType,
                            TargetId: RequireTargetId(ids.TargetId, i, "target"),
                            Label: entry.Label,
                            Placement: McpScreenshotAnnotationHelper.ParsePlacement(entry.Placement, i)
                        )
                    );
                    break;

                case AnnotationSpec.BadgeType:
                    if (entry.Step is not int step || step <= 0)
                    {
                        throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{i}].step must be a positive integer.");
                    }

                    compiled.Add(
                        new McpScreenshotAnnotationHelper.CompiledAnnotation(
                            AnnotationSpec.BadgeType,
                            TargetId: RequireTargetId(ids.TargetId, i, "target"),
                            Step: step
                        )
                    );
                    break;

                case AnnotationSpec.ArrowType:
                    compiled.Add(
                        new McpScreenshotAnnotationHelper.CompiledAnnotation(
                            AnnotationSpec.ArrowType,
                            FromId: RequireTargetId(ids.FromId, i, "from"),
                            ToId: RequireTargetId(ids.ToId, i, "to"),
                            Label: entry.Label
                        )
                    );
                    break;

                case AnnotationSpec.RedactType:
                    compiled.Add(
                        new McpScreenshotAnnotationHelper.CompiledAnnotation(
                            AnnotationSpec.RedactType,
                            TargetId: RequireTargetId(ids.TargetId, i, "target"),
                            Mode: McpScreenshotAnnotationHelper.ParseRedactionMode(entry.Mode, i)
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

        return compiled;
    }

    private static string RequireTargetId(string? id, int index, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"annotations[{index}].{fieldName} is required.");
        }

        return id;
    }
}
