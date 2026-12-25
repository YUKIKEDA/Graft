using System.Windows;
using System.Windows.Controls;
using SampleWpfApp.ViewModels;
using Wpf.Ui.Controls;

namespace SampleWpfApp.Views;

public partial class ModelComparisonWindow : FluentWindow
{
    public ModelComparisonWindow(MainWindowViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
        InitializeComponent();
        ComparisonRunsGrid.ItemsSource = viewModel.RunHistory;
    }

    private void ComparisonRunsGrid_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = ComparisonRunsGrid.SelectedItems.OfType<RunHistoryItem>().ToList();
        if (selected.Count == 0)
        {
            ComparisonSummaryText.Text = "Select runs to compare";
            return;
        }

        var best = selected.MaxBy(r => r.R2);
        ComparisonSummaryText.Text = $"Selected {selected.Count} run(s) — best R2: {best!.R2:F4} ({best.ModelKind})";
    }

    private void ComparisonCloseButton_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
