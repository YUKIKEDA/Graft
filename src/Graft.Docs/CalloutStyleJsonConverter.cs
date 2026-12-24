using System.Text.Json;
using System.Text.Json.Serialization;

namespace Graft.Docs;

/// <summary>
/// Strict JSON converter serializing <see cref="CalloutStyle"/> as lowercase strings (<c>leader</c>, <c>speech</c>, <c>tag</c>, <c>plain</c>).
/// </summary>
internal sealed class CalloutStyleJsonConverter : JsonConverter<CalloutStyle>
{
    public override CalloutStyle Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("calloutStyle must be a string ('leader', 'speech', 'tag', or 'plain').");
        }

        return reader.GetString() switch
        {
            "leader" => CalloutStyle.Leader,
            "speech" => CalloutStyle.Speech,
            "tag" => CalloutStyle.Tag,
            "plain" => CalloutStyle.Plain,
            var unknown => throw new JsonException($"Unsupported calloutStyle '{unknown}'. Expected 'leader', 'speech', 'tag', or 'plain'."),
        };
    }

    public override void Write(Utf8JsonWriter writer, CalloutStyle value, JsonSerializerOptions options)
    {
        var text = value switch
        {
            CalloutStyle.Leader => "leader",
            CalloutStyle.Speech => "speech",
            CalloutStyle.Tag => "tag",
            CalloutStyle.Plain => "plain",
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported callout style."),
        };
        writer.WriteStringValue(text);
    }
}
