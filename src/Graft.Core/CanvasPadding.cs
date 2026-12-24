using System.Text.Json.Serialization;

namespace Graft.Core;

/// <summary>
/// Non-negative outer canvas padding in pixels applied around a screenshot after cropping.
/// </summary>
public readonly record struct CanvasPadding
{
    private readonly int _top;
    private readonly int _right;
    private readonly int _bottom;
    private readonly int _left;

    /// <summary>
    /// Initializes a new instance of the <see cref="CanvasPadding"/> struct.
    /// </summary>
    /// <param name="top">Top padding in pixels (must be non-negative).</param>
    /// <param name="right">Right padding in pixels (must be non-negative).</param>
    /// <param name="bottom">Bottom padding in pixels (must be non-negative).</param>
    /// <param name="left">Left padding in pixels (must be non-negative).</param>
    /// <exception cref="ArgumentOutOfRangeException">Any side is negative.</exception>
    public CanvasPadding(int top, int right, int bottom, int left)
    {
        if (top < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(top), top, "Top canvas padding must be non-negative.");
        }

        if (right < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(right), right, "Right canvas padding must be non-negative.");
        }

        if (bottom < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bottom), bottom, "Bottom canvas padding must be non-negative.");
        }

        if (left < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(left), left, "Left canvas padding must be non-negative.");
        }

        _top = top;
        _right = right;
        _bottom = bottom;
        _left = left;
    }

    /// <summary>
    /// Gets a <see cref="CanvasPadding"/> instance with all four sides set to zero.
    /// </summary>
    public static CanvasPadding Zero => default;

    /// <summary>
    /// Gets the top padding in pixels.
    /// </summary>
    [JsonPropertyName("top")]
    public int Top
    {
        get => _top;
        init
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Top canvas padding must be non-negative.");
            }

            _top = value;
        }
    }

    /// <summary>
    /// Gets the right padding in pixels.
    /// </summary>
    [JsonPropertyName("right")]
    public int Right
    {
        get => _right;
        init
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Right canvas padding must be non-negative.");
            }

            _right = value;
        }
    }

    /// <summary>
    /// Gets the bottom padding in pixels.
    /// </summary>
    [JsonPropertyName("bottom")]
    public int Bottom
    {
        get => _bottom;
        init
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Bottom canvas padding must be non-negative.");
            }

            _bottom = value;
        }
    }

    /// <summary>
    /// Gets the left padding in pixels.
    /// </summary>
    [JsonPropertyName("left")]
    public int Left
    {
        get => _left;
        init
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Left canvas padding must be non-negative.");
            }

            _left = value;
        }
    }

    /// <summary>
    /// Gets a value indicating whether all four padding sides are zero.
    /// </summary>
    [JsonIgnore]
    public bool IsZero => _top == 0 && _right == 0 && _bottom == 0 && _left == 0;

    /// <summary>
    /// Creates a <see cref="CanvasPadding"/> with identical non-negative padding on all four sides.
    /// </summary>
    /// <param name="all">Padding in pixels for every side (must be non-negative).</param>
    /// <returns>A uniform <see cref="CanvasPadding"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="all"/> is negative.</exception>
    public static CanvasPadding Uniform(int all)
    {
        if (all < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(all), all, "Canvas padding must be non-negative.");
        }

        return new CanvasPadding(all, all, all, all);
    }

    /// <summary>
    /// Deconstructs this padding into its four side values.
    /// </summary>
    /// <param name="top">Top padding in pixels.</param>
    /// <param name="right">Right padding in pixels.</param>
    /// <param name="bottom">Bottom padding in pixels.</param>
    /// <param name="left">Left padding in pixels.</param>
    public void Deconstruct(out int top, out int right, out int bottom, out int left)
    {
        top = _top;
        right = _right;
        bottom = _bottom;
        left = _left;
    }
}
