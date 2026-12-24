using System.Text.Json;
using System.Text.Json.Serialization;

namespace Graft.Docs;

/// <summary>
/// Serializes <see cref="HighlightBorderPlacement"/> as strict lowercase strings (<c>center</c>, <c>inside</c>, <c>outside</c>)
/// and rejects unknown or non-string JSON values.
/// </summary>
internal sealed class HighlightBorderPlacementJsonConverter : JsonConverter<HighlightBorderPlacement>
{
    public override HighlightBorderPlacement Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Highlight border placement must be a lowercase string ('center', 'inside', or 'outside').");
        }

        var value = reader.GetString();
        if (!HighlightGeometry.TryParse(value, out var placement))
        {
            throw new JsonException($"Invalid highlight border placement '{value}'. Expected 'center', 'inside', or 'outside'.");
        }

        return placement;
    }

    public override void Write(Utf8JsonWriter writer, HighlightBorderPlacement value, JsonSerializerOptions options)
    {
        try
        {
            writer.WriteStringValue(HighlightGeometry.ToWireString(value));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }
}
