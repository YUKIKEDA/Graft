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
    [JsonRequired]
    public int V { get; init; } = CurrentVersion;

    /// <summary>
    /// Gets the image dimensions, DPI, and background metadata.
    /// </summary>
    [JsonPropertyName("image")]
    [JsonRequired]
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
