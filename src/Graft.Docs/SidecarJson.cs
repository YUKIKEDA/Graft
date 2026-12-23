using System.Text.Json;
using System.Text.Json.Serialization;

namespace Graft.Docs;

/// <summary>
/// Versioned (<c>v: 1</c>) sidecar JSON document emitted next to documentation screenshots.
/// </summary>
public sealed class SidecarDocument
{
    /// <summary>
    /// Current sidecar schema version.
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// Gets the schema version integer (always <see cref="CurrentVersion"/>).
    /// </summary>
    [JsonPropertyName("v")]
    public int V { get; init; } = CurrentVersion;

    /// <summary>
    /// Gets the image dimensions, DPI, and background metadata.
    /// </summary>
    [JsonPropertyName("image")]
    public required SidecarImage Image { get; init; }

    /// <summary>
    /// Gets the resolved element bounds in output PNG pixel coordinates.
    /// </summary>
    [JsonPropertyName("bounds")]
    public IReadOnlyList<SidecarBounds> Bounds { get; init; } = [];

    /// <summary>
    /// Gets the annotation theme tokens.
    /// </summary>
    [JsonPropertyName("theme")]
    public AnnotationTheme Theme { get; init; } = AnnotationTheme.Default;

    /// <summary>
    /// Gets the ordered annotation specifications.
    /// </summary>
    [JsonPropertyName("annotations")]
    public IReadOnlyList<SidecarAnnotation> Annotations { get; init; } = [];
}

/// <summary>
/// Image metadata section of <see cref="SidecarDocument"/>.
/// </summary>
public sealed class SidecarImage
{
    /// <summary>
    /// Gets the relative or display image path.
    /// </summary>
    [JsonPropertyName("path")]
    public required string Path { get; init; }

    /// <summary>
    /// Gets the image format (for example <c>png</c>).
    /// </summary>
    [JsonPropertyName("format")]
    public string Format { get; init; } = "png";

    /// <summary>
    /// Gets the exact integer pixel width of the image.
    /// </summary>
    [JsonPropertyName("pixelWidth")]
    public int PixelWidth { get; init; }

    /// <summary>
    /// Gets the exact integer pixel height of the image.
    /// </summary>
    [JsonPropertyName("pixelHeight")]
    public int PixelHeight { get; init; }

    /// <summary>
    /// Gets the horizontal DPI of the captured visual, when known.
    /// </summary>
    [JsonPropertyName("dpiX")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DpiX { get; init; }

    /// <summary>
    /// Gets the vertical DPI of the captured visual, when known.
    /// </summary>
    [JsonPropertyName("dpiY")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DpiY { get; init; }

    /// <summary>
    /// Gets the background mode used during capture, when specified.
    /// </summary>
    [JsonPropertyName("background")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Background { get; init; }
}

/// <summary>
/// Element bounding box entry inside <see cref="SidecarDocument.Bounds"/>.
/// </summary>
public sealed class SidecarBounds
{
    /// <summary>
    /// Gets the stable target identifier referenced by annotations.
    /// </summary>
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    /// <summary>
    /// Gets the element automation id when available.
    /// </summary>
    [JsonPropertyName("automationId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AutomationId { get; init; }

    /// <summary>
    /// Gets the left edge in output PNG pixels.
    /// </summary>
    [JsonPropertyName("x")]
    public int X { get; init; }

    /// <summary>
    /// Gets the top edge in output PNG pixels.
    /// </summary>
    [JsonPropertyName("y")]
    public int Y { get; init; }

    /// <summary>
    /// Gets the width in output PNG pixels.
    /// </summary>
    [JsonPropertyName("width")]
    public int Width { get; init; }

    /// <summary>
    /// Gets the height in output PNG pixels.
    /// </summary>
    [JsonPropertyName("height")]
    public int Height { get; init; }
}

/// <summary>
/// Serialized annotation entry inside <see cref="SidecarDocument.Annotations"/>.
/// </summary>
public sealed class SidecarAnnotation
{
    /// <summary>
    /// Gets the annotation type (<c>highlight</c>, <c>callout</c>, <c>badge</c>, <c>arrow</c>, or <c>redact</c>).
    /// </summary>
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    /// <summary>
    /// Gets the primary target id when applicable.
    /// </summary>
    [JsonPropertyName("targetId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TargetId { get; init; }

    /// <summary>
    /// Gets the source target id for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("fromTargetId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FromTargetId { get; init; }

    /// <summary>
    /// Gets the destination target id for <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("toTargetId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToTargetId { get; init; }

    /// <summary>
    /// Gets the optional text label for <c>callout</c> or <c>arrow</c>.
    /// </summary>
    [JsonPropertyName("label")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; init; }

    /// <summary>
    /// Gets the placement string for <c>callout</c> (<c>auto</c>, <c>top</c>, <c>bottom</c>, <c>left</c>, or <c>right</c>).
    /// </summary>
    [JsonPropertyName("placement")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placement { get; init; }

    /// <summary>
    /// Gets the positive step numeral for <c>badge</c>.
    /// </summary>
    [JsonPropertyName("step")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Step { get; init; }

    /// <summary>
    /// Gets whether spotlight dimming is enabled for <c>highlight</c>.
    /// </summary>
    [JsonPropertyName("spotlight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Spotlight { get; init; }

    /// <summary>
    /// Gets the redaction mode (<c>Solid</c>, <c>Blur</c>, or <c>Pixelate</c>).
    /// </summary>
    [JsonPropertyName("mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Mode { get; init; }
}

/// <summary>
/// Serialization helpers for <see cref="SidecarDocument"/> (<c>.graft.json</c>).
/// </summary>
public static class SidecarJson
{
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
    /// <exception cref="InvalidDataException">JSON is null, malformed, or uses an unsupported schema version.</exception>
    public static SidecarDocument Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var document =
            JsonSerializer.Deserialize<SidecarDocument>(json, FrozenOptions) ?? throw new InvalidDataException("Sidecar JSON deserialized to null.");
        if (document.V != SidecarDocument.CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported sidecar schema version {document.V}; expected {SidecarDocument.CurrentVersion}.");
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

        await File.WriteAllTextAsync(full, Serialize(document), cancellationToken).ConfigureAwait(false);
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
        var json = await File.ReadAllTextAsync(Path.GetFullPath(path), cancellationToken).ConfigureAwait(false);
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
