using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Graft.Core.Scenario;

/// <summary>
/// Deterministic <see cref="System.Text.Json"/> helpers for <see cref="ScenarioRunResult"/> (<c>v: 1</c>).
/// </summary>
public static class ScenarioRunResultJson
{
    /// <summary>
    /// Shared serializer options (camelCase property names, omit nulls, deterministic compact output, <c>MaxDepth</c> 256).
    /// </summary>
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Serializes a scenario run result to UTF-8 JSON text.
    /// </summary>
    /// <param name="result">Result to serialize.</param>
    /// <returns>JSON text.</returns>
    public static string Serialize(ScenarioRunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return JsonSerializer.Serialize(result, Options);
    }

    /// <summary>
    /// Deserializes a versioned (<c>v: 1</c>) scenario run result from JSON text.
    /// </summary>
    /// <param name="json">JSON text.</param>
    /// <returns>The deserialized result.</returns>
    /// <exception cref="JsonException">JSON is invalid, missing required members, or has an unsupported <c>v</c> version.</exception>
    public static ScenarioRunResult Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var result =
            JsonSerializer.Deserialize<ScenarioRunResult>(json, Options) ?? throw new JsonException("ScenarioRunResult JSON deserialized to null.");
        if (result.Version != ScenarioRunResult.CurrentVersion)
        {
            throw new JsonException($"Unsupported ScenarioRunResult version '{result.Version}'. Expected {ScenarioRunResult.CurrentVersion}.");
        }

        return result;
    }

    /// <summary>
    /// Serializes and writes a scenario run result to <paramref name="path"/> as UTF-8 without BOM, creating missing parent directories.
    /// </summary>
    /// <param name="result">Result to write.</param>
    /// <param name="path">Destination file path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the file has been written.</returns>
    public static async Task WriteAsync(ScenarioRunResult result, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(fullPath, Serialize(result), Utf8NoBom, cancellationToken).ConfigureAwait(false);
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false,
            MaxDepth = 256,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
