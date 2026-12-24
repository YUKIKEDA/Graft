namespace Graft.Core;

/// <summary>
/// Options for <see cref="ElementQuery.PasteAsync(string, PasteOptions?, CancellationToken)"/>.
/// </summary>
public sealed class PasteOptions
{
    /// <summary>
    /// Gets a value indicating whether to restore the previous clipboard contents after pasting. Defaults to <see langword="true"/>.
    /// </summary>
    public bool RestoreClipboard { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether to mask the pasted text in operation logs, timelines, and failure reports. Defaults to <see langword="false"/>.
    /// <c>PasswordBox</c> targets are always redacted regardless of this setting.
    /// </summary>
    public bool Redact { get; init; }
}
