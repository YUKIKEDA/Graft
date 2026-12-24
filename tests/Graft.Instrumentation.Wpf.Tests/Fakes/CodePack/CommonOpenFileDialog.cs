namespace Microsoft.WindowsAPICodePack.Dialogs;

/// <summary>
/// Fake Windows API Code Pack open file/folder dialog for reflection patch tests.
/// </summary>
public sealed class CommonOpenFileDialog : CommonFileDialog
{
    public bool IsFolderPicker { get; set; }

    public bool Multiselect { get; set; }
}
