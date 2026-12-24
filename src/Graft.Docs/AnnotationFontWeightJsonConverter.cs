using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Graft.Core.Scenario;

namespace Graft.Docs;

/// <summary>
/// Strict JSON converter for font weight properties accepting <c>normal</c>, <c>bold</c>, or integer <c>100</c>–<c>900</c>.
/// </summary>
internal sealed class AnnotationFontWeightJsonConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        string? raw;
        if (reader.TokenType == JsonTokenType.String)
        {
            raw = reader.GetString();
        }
        else if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var numeric))
        {
            raw = numeric.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            throw new JsonException("Font weight must be 'normal', 'bold', or an integer between 100 and 900.");
        }

        if (!FontWeightParser.TryNormalize(raw, out var normalized, out _))
        {
            throw new JsonException($"Unsupported font weight '{raw}'. Expected 'normal', 'bold', or an integer between 100 and 900.");
        }

        return normalized;
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        var (canonical, _) = FontWeightParser.Parse(value, nameof(value));
        writer.WriteStringValue(canonical);
    }
}
