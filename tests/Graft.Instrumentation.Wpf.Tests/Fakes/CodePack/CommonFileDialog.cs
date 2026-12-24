using System.Collections.ObjectModel;

namespace Microsoft.WindowsAPICodePack.Dialogs;

/// <summary>
/// Fake Windows API Code Pack base dialog matching the upstream field and property layout.
/// </summary>
public abstract class CommonFileDialog
{
    private readonly Collection<string> filenames = [];
    private DialogShowState showState = DialogShowState.PreShow;
    private bool? canceled;

    public int RealShowDialogCalls { get; private set; }

    public string FileName
    {
        get
        {
            EnsureClosedAndNotCanceled();
            return filenames[0];
        }
    }

    public IEnumerable<string> FileNames
    {
        get
        {
            EnsureClosedAndNotCanceled();
            return filenames.ToArray();
        }
    }

    public CommonFileDialogResult ShowDialog()
    {
        RealShowDialogCalls++;
        showState = DialogShowState.Closed;
        canceled = true;
        filenames.Clear();
        return CommonFileDialogResult.Cancel;
    }

    public CommonFileDialogResult ShowDialog(IntPtr ownerWindowHandle)
    {
        RealShowDialogCalls++;
        showState = DialogShowState.Closed;
        canceled = true;
        filenames.Clear();
        return CommonFileDialogResult.Cancel;
    }

    private void EnsureClosedAndNotCanceled()
    {
        if (showState != DialogShowState.Closed)
        {
            throw new InvalidOperationException("Dialog has not closed.");
        }

        if (canceled.GetValueOrDefault())
        {
            throw new InvalidOperationException("Dialog was canceled.");
        }
    }
}
