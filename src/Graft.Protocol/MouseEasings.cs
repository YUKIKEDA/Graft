namespace Graft.Protocol;

/// <summary>
/// Wire easing curve names for human-paced mouse actions.
/// </summary>
public static class MouseEasings
{
    /// <summary>
    /// Smooth acceleration and deceleration (cubic ease-in-out). Default.
    /// </summary>
    public const string EaseInOut = "easeInOut";

    /// <summary>
    /// Constant-speed interpolation.
    /// </summary>
    public const string Linear = "linear";
}
