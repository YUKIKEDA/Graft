using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Graft.Core.Imaging;

namespace Graft.Docs;

/// <summary>
/// Serialization helpers for <see cref="SidecarDocument"/> (<c>.graft.json</c>).
/// </summary>
public static class SidecarJson
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions FrozenOptions = CreateOptions();

    /// <summary>
    /// Gets the shared read-only <see cref="JsonSerializerOptions"/> used for sidecar JSON.
    /// </summary>
    public static JsonSerializerOptions Options => FrozenOptions;

    /// <summary>
    /// Serializes <paramref name="document"/> to formatted UTF-8 JSON.
    /// </summary>
    /// <param name="document">Sidecar document to serialize.</param>
    /// <returns>JSON string.</returns>
    public static string Serialize(SidecarDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.Serialize(document, FrozenOptions);
    }

    /// <summary>
    /// Deserializes and validates a <see cref="SidecarDocument"/> from JSON.
    /// </summary>
    /// <param name="json">Raw sidecar JSON text.</param>
    /// <returns>Parsed sidecar document.</returns>
    /// <exception cref="InvalidDataException">JSON is malformed, uses an unsupported schema version, or is missing required fields.</exception>
    public static SidecarDocument Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        SidecarDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<SidecarDocument>(json, FrozenOptions);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException($"Invalid sidecar JSON: {ex.Message}", ex);
        }

        if (document is null)
        {
            throw new InvalidDataException("Sidecar JSON deserialized to null.");
        }

        if (document.V != SidecarDocument.CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported sidecar schema version {document.V}; expected {SidecarDocument.CurrentVersion}.");
        }

        if (document.Image is null)
        {
            throw new InvalidDataException("Sidecar JSON field 'image' must not be null.");
        }

        if (string.IsNullOrWhiteSpace(document.Image.Path))
        {
            throw new InvalidDataException("Sidecar JSON field 'image.path' must not be empty.");
        }

        if (document.Image.PixelWidth <= 0 || document.Image.PixelHeight <= 0)
        {
            throw new InvalidDataException(
                $"Sidecar JSON image dimensions must be positive (got {document.Image.PixelWidth}x{document.Image.PixelHeight})."
            );
        }

        if (document.Image.Crop is { } crop && (crop.X < 0 || crop.Y < 0 || crop.Width <= 0 || crop.Height <= 0))
        {
            throw new InvalidDataException(
                $"Sidecar JSON field 'image.crop' must have non-negative x/y and positive width/height (got {crop.X},{crop.Y},{crop.Width}x{crop.Height})."
            );
        }

        if (document.Image.CanvasBackground is { } canvasBackground && !CssColorParser.TryParseRgba(canvasBackground, out _, out _, out _, out _))
        {
            throw new InvalidDataException($"Sidecar JSON field 'image.canvasBackground' has an invalid CSS color '{canvasBackground}'.");
        }

        if (document.Bounds is null)
        {
            throw new InvalidDataException("Sidecar JSON field 'bounds' must not be null.");
        }

        if (document.Bounds.Any(b => b is null))
        {
            throw new InvalidDataException("Sidecar JSON field 'bounds' must not contain null entries.");
        }

        if (document.Theme is null)
        {
            throw new InvalidDataException("Sidecar JSON field 'theme' must not be null.");
        }

        if (document.Theme.HighlightBorderOffsetPx is { } themeOffset && (!double.IsFinite(themeOffset) || themeOffset < 0.0))
        {
            throw new InvalidDataException("Sidecar JSON field 'theme.highlightBorderOffsetPx' must be a finite non-negative number.");
        }

        if (document.Annotations is null)
        {
            throw new InvalidDataException("Sidecar JSON field 'annotations' must not be null.");
        }

        for (var i = 0; i < document.Annotations.Count; i++)
        {
            var annotation = document.Annotations[i];
            if (annotation is null)
            {
                throw new InvalidDataException("Sidecar JSON field 'annotations' must not contain null entries.");
            }

            var isHighlight = string.Equals(annotation.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal);
            if (!isHighlight)
            {
                if (annotation.BorderPlacement is not null || annotation.BorderOffsetPx is not null)
                {
                    throw new InvalidDataException(
                        $"Sidecar JSON field 'annotations[{i}]' borderPlacement and borderOffsetPx are only supported on highlight annotations."
                    );
                }
            }
            else
            {
                if (annotation.BorderPlacement is not null && !HighlightGeometry.TryParse(annotation.BorderPlacement, out _))
                {
                    throw new InvalidDataException(
                        $"Sidecar JSON field 'annotations[{i}].borderPlacement' must be 'center', 'inside', or 'outside'."
                    );
                }

                if (annotation.BorderOffsetPx is { } borderOffset && (!double.IsFinite(borderOffset) || borderOffset < 0.0))
                {
                    throw new InvalidDataException($"Sidecar JSON field 'annotations[{i}].borderOffsetPx' must be a finite non-negative number.");
                }
            }

            if (annotation.Rect is { IsValid: false })
            {
                throw new InvalidDataException($"Sidecar JSON field 'annotations[{i}].rect' must have x >= 0, y >= 0, width > 0, and height > 0.");
            }

            if (annotation.FromRect is { IsValid: false })
            {
                throw new InvalidDataException(
                    $"Sidecar JSON field 'annotations[{i}].fromRect' must have x >= 0, y >= 0, width > 0, and height > 0."
                );
            }

            if (annotation.ToRect is { IsValid: false })
            {
                throw new InvalidDataException($"Sidecar JSON field 'annotations[{i}].toRect' must have x >= 0, y >= 0, width > 0, and height > 0.");
            }
        }

        if (
            document.LayoutMode is not null
            && (!Graft.Core.Scenario.ScreenshotLayoutModes.TryNormalize(document.LayoutMode, out var normalizedMode) || normalizedMode is null)
        )
        {
            throw new InvalidDataException(
                $"Sidecar JSON field 'layoutMode' must be '{Graft.Core.Scenario.ScreenshotLayoutModes.Strict}' or '{Graft.Core.Scenario.ScreenshotLayoutModes.BestEffort}'."
            );
        }

        try
        {
            AnnotationStyleResolver.ValidateTheme(document.Theme);
            for (var i = 0; i < document.Annotations.Count; i++)
            {
                var annotation = document.Annotations[i];
                if (!string.Equals(annotation.Type, AnnotationSpec.CalloutType, StringComparison.Ordinal) && annotation.CalloutStyle is not null)
                {
                    throw new InvalidDataException($"Sidecar JSON field 'annotations[{i}].calloutStyle' is only supported for callout annotations.");
                }

                if (annotation.CalloutStyle is not null && annotation.CalloutStyle is not ("leader" or "speech" or "tag" or "plain"))
                {
                    throw new InvalidDataException(
                        $"Sidecar JSON field 'annotations[{i}].calloutStyle' has unsupported value '{annotation.CalloutStyle}'."
                    );
                }

                AnnotationStyleResolver.ValidateStyle(annotation.Style);
                if (string.Equals(annotation.Type, AnnotationSpec.BadgeType, StringComparison.Ordinal))
                {
                    var hasStep = annotation.Step.HasValue;
                    var hasLabel = annotation.Label is not null;
                    if (hasStep == hasLabel)
                    {
                        throw new InvalidDataException($"Sidecar JSON field 'annotations[{i}]' badge must specify either 'step' or 'label'.");
                    }

                    if (hasStep && annotation.Step!.Value <= 0)
                    {
                        throw new InvalidDataException($"Sidecar JSON field 'annotations[{i}].step' must be a positive integer.");
                    }

                    if (hasLabel)
                    {
                        AnnotationStyleResolver.ValidateBadgeLabel(annotation.Label!, "label");
                    }
                }
            }
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException($"Invalid sidecar styling token: {ex.Message}", ex);
        }

        return document;
    }

    /// <summary>
    /// Writes <paramref name="document"/> to <paramref name="path"/> (creating parent directories as needed).
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="document">Sidecar document.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public static async Task WriteAsync(string path, SidecarDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(document);
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(full, Serialize(document), Utf8NoBom, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads and validates a <see cref="SidecarDocument"/> from <paramref name="path"/>.
    /// </summary>
    /// <param name="path">Source sidecar JSON path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Parsed sidecar document.</returns>
    public static async Task<SidecarDocument> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var json = await File.ReadAllTextAsync(Path.GetFullPath(path), Utf8NoBom, cancellationToken).ConfigureAwait(false);
        return Deserialize(json);
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
