using System.Text.Json.Serialization;

namespace Graft.Core.Diagnostics;

/// <summary>
/// One relative traversal step (<c>child</c>, <c>descendant</c>, <c>sibling</c>, <c>filter</c>, <c>nth</c>, or <c>last</c>) in a <see cref="FailureReportSelector"/>.
/// </summary>
public sealed class FailureReportRelativeStep
{
    /// <summary>
    /// Gets the step kind (<c>child</c>, <c>descendant</c>, <c>sibling</c>, <c>filter</c>, <c>nth</c>, or <c>last</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public required string Kind { get; init; }

    /// <summary>
    /// Gets the selector criteria for <c>child</c>, <c>descendant</c>, <c>sibling</c>, or <c>filter</c> steps.
    /// </summary>
    [JsonPropertyName("selector")]
    public FailureReportSelector? Selector { get; init; }

    /// <summary>
    /// Gets the display-text filter substring for <c>filter</c> steps.
    /// </summary>
    [JsonPropertyName("text")]
    public string? Text { get; init; }

    /// <summary>
    /// Gets the zero-based index for <c>nth</c> steps.
    /// </summary>
    [JsonPropertyName("index")]
    public int? Index { get; init; }
}
