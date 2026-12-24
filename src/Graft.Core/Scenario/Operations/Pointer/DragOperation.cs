using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Scenario step: drag from one element to another or within the same element (SendInput).
/// </summary>
/// <param name="Target">Source selector.</param>
/// <param name="To">Optional destination selector, or <see langword="null"/> for a same-element drag.</param>
/// <param name="Button">Optional mouse button (<c>left</c>, <c>right</c>, or <c>middle</c>).</param>
/// <param name="Modifiers">Optional canonical modifier keys held during the drag.</param>
/// <param name="Origin">Optional point origin (<c>center</c>, <c>topLeft</c>, or <c>ratio</c>).</param>
/// <param name="FromOffsetX">Optional start horizontal coordinate or offset.</param>
/// <param name="FromOffsetY">Optional start vertical coordinate or offset.</param>
/// <param name="ToOffsetX">Optional destination horizontal coordinate or offset.</param>
/// <param name="ToOffsetY">Optional destination vertical coordinate or offset.</param>
public sealed record DragOperation(
    Selector Target,
    Selector? To = null,
    string? Button = null,
    IReadOnlyList<string>? Modifiers = null,
    string? Origin = null,
    double? FromOffsetX = null,
    double? FromOffsetY = null,
    double? ToOffsetX = null,
    double? ToOffsetY = null
) : TimedScenarioOperation(ScenarioActions.Drag);
