using Graft.Core;
using Graft.Protocol;

namespace Graft.Docs;

/// <summary>
/// Fluent extension methods attaching <c>Graft.Docs</c> annotations to <see cref="Screenshot"/> and <see cref="GraftSession"/>.
/// </summary>
public static class ScreenshotAnnotationExtensions
{
    /// <summary>
    /// Starts a fluent annotation builder over a captured <paramref name="screenshot"/>.
    /// </summary>
    /// <param name="screenshot">Captured screenshot with atomic element bounds.</param>
    /// <param name="theme">Optional theme tokens.</param>
    /// <param name="imagePath">Optional relative or display PNG path.</param>
    /// <param name="background">Optional background mode used during capture.</param>
    /// <returns>A new <see cref="AnnotatedScreenshotBuilder"/>.</returns>
    public static AnnotatedScreenshotBuilder Annotate(
        this Screenshot screenshot,
        AnnotationTheme? theme = null,
        string? imagePath = null,
        string? background = null
    ) => new(screenshot, theme, imagePath, background);

    /// <summary>
    /// Captures a window screenshot with all configured target selectors measured atomically in the same UI dispatcher frame,
    /// then returns the resulting <see cref="AnnotatedScreenshot"/>.
    /// </summary>
    /// <param name="session">Active Graft session.</param>
    /// <param name="configure">Callback defining targets, annotations, theme, and capture options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ready-to-render annotated screenshot.</returns>
    public static async Task<AnnotatedScreenshot> CaptureAnnotatedScreenshotAsync(
        this GraftSession session,
        Action<SessionScreenshotAnnotator> configure,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(configure);

        var annotator = new SessionScreenshotAnnotator();
        configure(annotator);

        if (annotator.Crop?.Kind == ScreenshotCropKind.Annotations && annotator.PendingActions.Count == 0)
        {
            throw new InvalidOperationException("Annotation auto-crop requires at least one annotation.");
        }

        var options = new ScreenshotCaptureOptions
        {
            PaddingPx = annotator.PaddingPx,
            Background = annotator.Background,
            Dpi = annotator.Dpi,
            IncludeObstacles = annotator.ResolveIncludeObstacles(),
            Targets = annotator.Targets,
        };

        var screenshot = await session.ScreenshotAsync(options, cancellationToken).ConfigureAwait(false);
        var builder = new AnnotatedScreenshotBuilder(screenshot, annotator.Theme, annotator.ImagePath, annotator.Background).WithLayoutMode(
            annotator.LayoutMode
        );
        foreach (var apply in annotator.PendingActions)
        {
            apply(builder);
        }

        if (annotator.Crop is { } crop)
        {
            switch (crop.Kind)
            {
                case ScreenshotCropKind.Rect:
                    builder.WithCrop(crop.Rect!.Value);
                    break;
                case ScreenshotCropKind.Targets:
                    builder.WithCropTargets(annotator.CropTargetIds!, crop.PaddingPx);
                    break;
                case ScreenshotCropKind.Annotations:
                    builder.WithCropToAnnotations(crop.PaddingPx);
                    break;
            }
        }

        if (annotator.CanvasPadding is not null || annotator.CanvasBackground is not null)
        {
            builder.WithCanvasPadding(annotator.CanvasPadding ?? CanvasPadding.Zero, annotator.CanvasBackground);
        }

        return builder.Build();
    }
}
