using System.Windows;
using System.Windows.Controls;
using SampleWpfApp.ViewModels;

namespace SampleWpfApp.Views.Stages;

public partial class DataStudyStageView : UserControl
{
    public DataStudyStageView()
    {
        InitializeComponent();
    }

    public event Action? ImportCsvRequested;

    public event Action? ExportCsvRequested;

    public event Action? AddRowRequested;

    public event Action<int>? GenerateRequested;

    public event Action<IReadOnlyList<DataPointRowViewModel>>? DeleteRowsRequested;

    public event Action? ClearDatasetRequested;

    public event Action<string>? CsvFileDropped;

    private void ImportCsvButton_OnClick(object sender, RoutedEventArgs e)
    {
        ImportCsvRequested?.Invoke();
    }

    private void ExportCsvButton_OnClick(object sender, RoutedEventArgs e)
    {
        ExportCsvRequested?.Invoke();
    }

    private void AddRowButton_OnClick(object sender, RoutedEventArgs e)
    {
        AddRowRequested?.Invoke();
    }

    private void GenerateSmallButton_OnClick(object sender, RoutedEventArgs e)
    {
        GenerateRequested?.Invoke(48);
    }

    private void GenerateLargeButton_OnClick(object sender, RoutedEventArgs e)
    {
        GenerateRequested?.Invoke(5000);
    }

    private void DeleteRowsButton_OnClick(object sender, RoutedEventArgs e)
    {
        var selected = DatasetGrid.SelectedItems.OfType<DataPointRowViewModel>().ToList();
        DeleteRowsRequested?.Invoke(selected);
    }

    private void ClearDatasetButton_OnClick(object sender, RoutedEventArgs e)
    {
        ClearDatasetRequested?.Invoke();
    }

    private void FileDropZone_OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void FileDropZone_OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            CsvFileDropped?.Invoke(files[0]);
        }
    }
}
