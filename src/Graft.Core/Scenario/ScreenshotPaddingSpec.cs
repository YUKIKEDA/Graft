using System.Text.Json;
using System.Text.Json.Serialization;

namespace Graft.Core.Scenario;

/// <summary>
/// Four-side internal padding specification in pixels for Scenario JSON and MCP annotation styling.
/// </summary>
/// <param name="Top">Top padding in pixels.</param>
/// <param name="Right">Right padding in pixels.</param>
/// <param name="Bottom">Bottom padding in pixels.</param>
/// <param name="Left">Left padding in pixels.</param>
[JsonConverter(typeof(ScreenshotPaddingSpecJsonConverter))]
public readonly record struct ScreenshotPaddingSpec(double Top, double Right, double Bottom, double Left)
{
    /// <summary>
    /// Creates a uniform padding specification applied to all four sides.
    /// </summary>
    /// <param name="all">Padding value in pixels for top, right, bottom, and left.</param>
    /// <returns>A uniform <see cref="ScreenshotPaddingSpec"/>.</returns>
    public static ScreenshotPaddingSpec Uniform(double all) => new(all, all, all, all);
}

internal sealed class ScreenshotPaddingSpecJsonConverter : JsonConverter<ScreenshotPaddingSpec>
{
    public override ScreenshotPaddingSpec Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            var all = reader.GetDouble();
            return ScreenshotPaddingSpec.Uniform(all);
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("Padding must be a non-negative number or an object with top/right/bottom/left properties.");
        }

        var top = 0.0;
        var right = 0.0;
        var bottom = 0.0;
        var left = 0.0;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return new ScreenshotPaddingSpec(top, right, bottom, left);
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected property name in padding object.");
            }

            var name = reader.GetString();
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number)
            {
                throw new JsonException($"Padding property '{name}' must be a finite non-negative number.");
            }

            var side = reader.GetDouble();
            switch (name)
            {
                case "top":
                    top = side;
                    break;
                case "right":
                    right = side;
                    break;
                case "bottom":
                    bottom = side;
                    break;
                case "left":
                    left = side;
                    break;
                default:
                    throw new JsonException($"Padding object has unknown property '{name}'.");
            }
        }

        throw new JsonException("Unexpected end of JSON while reading padding object.");
    }

    public override void Write(Utf8JsonWriter writer, ScreenshotPaddingSpec value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("top", value.Top);
        writer.WriteNumber("right", value.Right);
        writer.WriteNumber("bottom", value.Bottom);
        writer.WriteNumber("left", value.Left);
        writer.WriteEndObject();
    }
}
