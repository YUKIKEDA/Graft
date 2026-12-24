using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Graft.Core.Scenario;

/// <summary>
/// Accepts string or integer JSON values for font weight DTO properties so downstream validators can normalize or reject them.
/// </summary>
internal sealed class FlexibleFontWeightJsonConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString();
        }

        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var numeric))
        {
            return numeric.ToString(CultureInfo.InvariantCulture);
        }

        throw new JsonException("Font weight must be a string ('normal', 'bold', or '100'-'900') or an integer between 100 and 900.");
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }
}
