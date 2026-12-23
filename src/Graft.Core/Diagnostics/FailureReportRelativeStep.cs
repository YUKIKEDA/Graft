using System.Text.Json.Serialization;

namespace Graft.Core.Diagnostics;

/// <summary>
/// One relative traversal step (<c>child</c>, <c>sibling</c>, or <c>nth</c>) in a <see cref="FailureReportSelector"/>.
/// </summary>
public sealed class FailureReportRelativeStep
{
    /// <summary>
    /// Gets the step kind (<c>child</c>, <c>sibling</c>, or <c>nth</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public required string Kind { get; init; }

    /// <summary>
    /// Gets the selector criteria for <c>child</c> or <c>sibling</c> steps.
    /// </summary>
    [JsonPropertyName("selector")]
    public FailureReportSelector? Selector { get; init; }

    /// <summary>
    /// Gets the zero-based index for <c>nth</c> steps.
    /// </summary>
    [JsonPropertyName("index")]
    public int? Index { get; init; }
}
