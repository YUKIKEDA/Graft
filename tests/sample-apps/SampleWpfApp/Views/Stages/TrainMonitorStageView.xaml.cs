using System.Windows;
using System.Windows.Controls;
using SampleApp.Core.Models;
using SampleWpfApp.ViewModels;

namespace SampleWpfApp.Views.Stages;

public partial class TrainMonitorStageView : UserControl
{
    private bool _suppressSelectionEvent;

    public TrainMonitorStageView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public event Action<IEnumerable<string>>? SelectedFeaturesChanged;

    public void InitializeFeatureSelection(IEnumerable<FeatureOptionItem> features)
    {
        _suppressSelectionEvent = true;
        try
        {
            FeatureSelectionList.SelectedItems.Clear();
            foreach (var item in features)
            {
                FeatureSelectionList.SelectedItems.Add(item);
            }
        }
        finally
        {
            _suppressSelectionEvent = false;
        }
    }

    public void RefreshLossPlot(TrainingResult? result, bool isDark = false)
    {
        var plot = LossPlotView.Plot;
        plot.Clear();
        plot.FigureBackground.Color = ScottPlot.Color.FromHex(isDark ? "#1E1E22" : "#FFFFFF");
        plot.DataBackground.Color = ScottPlot.Color.FromHex(isDark ? "#16161A" : "#FAFBFD");
        plot.Axes.Color(ScottPlot.Color.FromHex(isDark ? "#CBD5E1" : "#1A202C"));
        plot.Grid.MajorLineColor = ScottPlot.Color.FromHex(isDark ? "#2F323C" : "#E2E8F0");

        var losses = result?.LossHistory.Count > 0 ? result.LossHistory.ToArray() : [1.0, 0.56, 0.34, 0.21, 0.14, 0.10];
        var epochs = Enumerable.Range(1, losses.Length).Select(i => (double)i).ToArray();
        var scatter = plot.Add.Scatter(epochs, losses);
        scatter.Color = ScottPlot.Color.FromHex(isDark ? "#3B82F6" : "#005FB8");
        scatter.LineWidth = 2.2f;
        scatter.MarkerSize = 6;
        scatter.LegendText = result is null ? "Preview Loss" : "Training Loss";

        plot.XLabel("Epoch");
        plot.YLabel("Loss");
        plot.ShowLegend(ScottPlot.Alignment.UpperRight);
        plot.Axes.AutoScale();
        LossPlotView.Refresh();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var vm = DataContext as MainWindowViewModel;
        RefreshLossPlot(vm?.LatestResult, vm?.IsDarkTheme.Value == true);
    }

    private void FeatureSelectionList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvent || !IsLoaded)
        {
            return;
        }

        var selected = FeatureSelectionList.SelectedItems.OfType<FeatureOptionItem>().Select(f => f.Name);
        SelectedFeaturesChanged?.Invoke(selected);
    }
}
