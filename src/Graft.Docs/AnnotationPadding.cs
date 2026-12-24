using System.Text.Json;
using System.Text.Json.Serialization;

namespace Graft.Docs;

/// <summary>
/// Four-side non-negative internal padding in pixels for callout boxes and pill badges.
/// </summary>
[JsonConverter(typeof(AnnotationPaddingJsonConverter))]
public readonly record struct AnnotationPadding
{
    private readonly double _top;
    private readonly double _right;
    private readonly double _bottom;
    private readonly double _left;

    /// <summary>
    /// Initializes a new instance of the <see cref="AnnotationPadding"/> struct.
    /// </summary>
    /// <param name="top">Top padding in pixels (finite and non-negative).</param>
    /// <param name="right">Right padding in pixels (finite and non-negative).</param>
    /// <param name="bottom">Bottom padding in pixels (finite and non-negative).</param>
    /// <param name="left">Left padding in pixels (finite and non-negative).</param>
    /// <exception cref="ArgumentOutOfRangeException">Any side is negative or non-finite.</exception>
    public AnnotationPadding(double top, double right, double bottom, double left)
    {
        _top = ValidateSide(top, nameof(top));
        _right = ValidateSide(right, nameof(right));
        _bottom = ValidateSide(bottom, nameof(bottom));
        _left = ValidateSide(left, nameof(left));
    }

    /// <summary>
    /// Gets the top padding in pixels.
    /// </summary>
    public double Top
    {
        get => _top;
        init => _top = ValidateSide(value, nameof(Top));
    }

    /// <summary>
    /// Gets the right padding in pixels.
    /// </summary>
    public double Right
    {
        get => _right;
        init => _right = ValidateSide(value, nameof(Right));
    }

    /// <summary>
    /// Gets the bottom padding in pixels.
    /// </summary>
    public double Bottom
    {
        get => _bottom;
        init => _bottom = ValidateSide(value, nameof(Bottom));
    }

    /// <summary>
    /// Gets the left padding in pixels.
    /// </summary>
    public double Left
    {
        get => _left;
        init => _left = ValidateSide(value, nameof(Left));
    }

    /// <summary>
    /// Creates a uniform <see cref="AnnotationPadding"/> applied equally to all four sides.
    /// </summary>
    /// <param name="all">Padding in pixels for every side (finite and non-negative).</param>
    /// <returns>A uniform <see cref="AnnotationPadding"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="all"/> is negative or non-finite.</exception>
    public static AnnotationPadding Uniform(double all) => new(all, all, all, all);

    /// <summary>
    /// Deconstructs this padding into its four side values.
    /// </summary>
    /// <param name="top">Top padding in pixels.</param>
    /// <param name="right">Right padding in pixels.</param>
    /// <param name="bottom">Bottom padding in pixels.</param>
    /// <param name="left">Left padding in pixels.</param>
    public void Deconstruct(out double top, out double right, out double bottom, out double left)
    {
        top = _top;
        right = _right;
        bottom = _bottom;
        left = _left;
    }

    private static double ValidateSide(double value, string paramName)
    {
        if (!double.IsFinite(value) || value < 0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Padding side must be finite and non-negative.");
        }

        return value;
    }
}

internal sealed class AnnotationPaddingJsonConverter : JsonConverter<AnnotationPadding>
{
    public override AnnotationPadding Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            var all = reader.GetDouble();
            if (!double.IsFinite(all) || all < 0)
            {
                throw new JsonException("Padding value must be a finite non-negative number.");
            }

            return AnnotationPadding.Uniform(all);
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
                return new AnnotationPadding(top, right, bottom, left);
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
            if (!double.IsFinite(side) || side < 0)
            {
                throw new JsonException($"Padding property '{name}' must be a finite non-negative number.");
            }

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

    public override void Write(Utf8JsonWriter writer, AnnotationPadding value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("top", value.Top);
        writer.WriteNumber("right", value.Right);
        writer.WriteNumber("bottom", value.Bottom);
        writer.WriteNumber("left", value.Left);
        writer.WriteEndObject();
    }
}
