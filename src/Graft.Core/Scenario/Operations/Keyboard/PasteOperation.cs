using Graft.Core.Selectors;

namespace Graft.Core.Scenario;

/// <summary>
/// Paste text into an element via the clipboard without SendInput.
/// </summary>
/// <param name="Target">Target selector.</param>
/// <param name="Text">Text to place on the clipboard and paste.</param>
/// <param name="RestoreClipboard">When <see langword="true"/>, restores the previous clipboard contents after pasting.</param>
/// <param name="Redact">When <see langword="true"/>, masks <paramref name="Text"/> in logs, timelines, failure reports, and error messages.</param>
public sealed record PasteOperation(Selector Target, string Text, bool RestoreClipboard = true, bool Redact = false)
    : TimedScenarioOperation(ScenarioActions.Paste);
