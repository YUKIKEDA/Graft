using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using MessagePipe;
using Microsoft.Win32;
using R3;
using SampleApp.Core.Models;
using SampleWpfApp.Controls;
using SampleWpfApp.Messages;
using SampleWpfApp.Themes;
using SampleWpfApp.ViewModels;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace SampleWpfApp.Views;

public partial class MainWindow : FluentWindow
{
    private readonly MainWindowViewModel _viewModel;
    private readonly IDisposable _trainingSubscription;
    private readonly CompositeDisposable _uiSubscriptions = new();
    private Point _dragStartPoint;
    private bool _isDraggingFeature;
    private ModelComparisonWindow? _comparisonWindow;

    public MainWindow(MainWindowViewModel viewModel, ISubscriber<TrainingCompletedMessage> trainingSubscriber)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(trainingSubscriber);

        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();

        _trainingSubscription = trainingSubscriber.Subscribe(msg => Dispatcher.InvokeAsync(() => OnTrainingCompleted(msg.Result)));

        TrainMonitorView.InitializeFeatureSelection(_viewModel.AvailableFeatures);
        AnalyzeVisualizeView.RefreshPlot2D(_viewModel.AllRows, null);
        AnalyzeVisualizeView.BuildSurfaceMesh(null);
        AnalyzeVisualizeView.UpdateCameraText();
        RefreshRecentMenus();

        _viewModel.ActiveStage.Subscribe(stage => ApplyStage(stage)).AddTo(_uiSubscriptions);
        _viewModel.IsDataReady.Subscribe(_ => SyncProcessRail()).AddTo(_uiSubscriptions);
        _viewModel.HasTrainedModel.Subscribe(_ => SyncProcessRail()).AddTo(_uiSubscriptions);
        _viewModel.IsResultsStale.Subscribe(_ => SyncProcessRail()).AddTo(_uiSubscriptions);
        _viewModel.IsTraining.Subscribe(_ => SyncProcessRail()).AddTo(_uiSubscriptions);
        _viewModel.WorkflowBadgeText.Subscribe(_ => SyncProcessRail()).AddTo(_uiSubscriptions);

        ApplyStage(WorkbenchStage.DataStudy);
        _viewModel.StatusText.Value = "Ready";
    }

    public void NavigateToStage(WorkbenchStage stage)
    {
        _viewModel.SelectStage(stage);
    }

    public void NavigateToVisualization(VisualizationMode mode)
    {
        _viewModel.SelectStage(WorkbenchStage.AnalyzeVisualize);
        _viewModel.SelectVisualization(mode);
        AnalyzeVisualizeView.SetVisualizationMode(mode);
    }

    public void OpenSettingsDialog()
    {
        MenuWorkspaceSettings_OnClick(this, new RoutedEventArgs());
    }

    private async void MainWindow_OnLoaded(object sender, RoutedEventArgs e)
    {
        // Force DataGrids to refresh cached RowBackground/AlternatingRowBackground after dictionary swap.
        DataStudyView.DatasetGrid.AlternationCount = 2;
        CompareReportView.RunHistoryGrid.AlternationCount = 2;
        FeatureStatsListView.AlternationCount = 2;

        SyncProcessRail();
        await CompareReportView.EnsureWebViewInitializedAsync();
    }

    private void MainWindow_OnClosed(object? sender, EventArgs e)
    {
        _trainingSubscription.Dispose();
        _uiSubscriptions.Dispose();
        _comparisonWindow?.Close();
        _viewModel.Dispose();
    }

    private void ApplyStage(WorkbenchStage stage)
    {
        var isDark = _viewModel.IsDarkTheme.Value;
        DataStudyView.Visibility = stage == WorkbenchStage.DataStudy ? Visibility.Visible : Visibility.Collapsed;
        TrainMonitorView.Visibility = stage == WorkbenchStage.TrainMonitor ? Visibility.Visible : Visibility.Collapsed;
        AnalyzeVisualizeView.Visibility = stage == WorkbenchStage.AnalyzeVisualize ? Visibility.Visible : Visibility.Collapsed;
        CompareReportView.Visibility = stage == WorkbenchStage.CompareReport ? Visibility.Visible : Visibility.Collapsed;
        InspectorFeatureAssignPanel.Visibility = stage == WorkbenchStage.DataStudy ? Visibility.Visible : Visibility.Collapsed;

        StageWorkspaceDocument.Title = stage switch
        {
            WorkbenchStage.DataStudy => "1. Data & Study",
            WorkbenchStage.TrainMonitor => "2. Train & Monitor",
            WorkbenchStage.AnalyzeVisualize => "3. Analyze & Visualize",
            WorkbenchStage.CompareReport => "4. Compare & Report",
            _ => "Workspace",
        };

        if (stage == WorkbenchStage.TrainMonitor)
        {
            TrainMonitorView.RefreshLossPlot(_viewModel.LatestResult, isDark);
        }
        else if (stage == WorkbenchStage.AnalyzeVisualize)
        {
            AnalyzeVisualizeView.RefreshPlot2D(_viewModel.AllRows, _viewModel.LatestResult, isDark);
            AnalyzeVisualizeView.BuildSurfaceMesh(_viewModel.LatestResult?.Surface);
            AnalyzeVisualizeView.UpdateHeatmapSurface(_viewModel.LatestResult?.Surface);
        }
        else if (stage == WorkbenchStage.CompareReport)
        {
            _ = CompareReportView.EnsureWebViewInitializedAsync();
            CompareReportView.UpdateReport(_viewModel.LatestResult, isDark);
        }

        // Force DataGrids to refresh cached RowBackground/AlternatingRowBackground after dictionary swap.
        DataStudyView.DatasetGrid.AlternationCount = 2;
        CompareReportView.RunHistoryGrid.AlternationCount = 2;
        FeatureStatsListView.AlternationCount = 2;

        SyncProcessRail();
    }

    private void SyncProcessRail()
    {
        ProcessRail.UpdateState(
            _viewModel.ActiveStage.Value,
            _viewModel.IsDataReady.Value,
            _viewModel.HasTrainedModel.Value,
            _viewModel.IsResultsStale.Value,
            _viewModel.IsTraining.Value,
            _viewModel.WorkflowBadgeText.Value
        );
    }

    private void OnTrainingCompleted(TrainingResult result)
    {
        var isDark = _viewModel.IsDarkTheme.Value;
        TrainMonitorView.RefreshLossPlot(result, isDark);
        AnalyzeVisualizeView.RefreshPlot2D(_viewModel.AllRows, result, isDark);
        AnalyzeVisualizeView.BuildSurfaceMesh(result.Surface);
        AnalyzeVisualizeView.UpdateHeatmapSurface(result.Surface);
        CompareReportView.UpdateReport(result, isDark);
    }

    private void OnHeatmapInteractionChanged(HeatmapInteractionState state)
    {
        Dispatcher.InvokeAsync(() =>
        {
            _viewModel.HeatmapStatusText.Value = $"{state.LastAction} ({state.CrosshairX}, {state.CrosshairY})";
            _viewModel.HeatmapZoomText.Value = $"Zoom: {state.ZoomLevel:F2}x";
        });
    }

    private void ProcessRail_OnStageSelected(WorkbenchStage stage)
    {
        _viewModel.SelectStage(stage);
    }

    private async void ProcessRail_OnTrainRequested()
    {
        _viewModel.SelectStage(WorkbenchStage.TrainMonitor);
        await _viewModel.StartTrainingAsync();
    }

    private void ProcessRail_OnCancelRequested()
    {
        _viewModel.CancelTraining();
    }

    private void MenuFileNew_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.GenerateDataset(48);
        AnalyzeVisualizeView.RefreshPlot2D(_viewModel.AllRows, null);
    }

    private void ImportCsv_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import Dataset CSV", Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*" };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.ImportCsv(dialog.FileName);
            RefreshRecentMenus();
            AnalyzeVisualizeView.RefreshPlot2D(_viewModel.AllRows, _viewModel.LatestResult);
        }
        else
        {
            _viewModel.StatusText.Value = "ImportCancelled";
        }
    }

    private void ExportCsv_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export Dataset CSV",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            DefaultExt = ".csv",
            FileName = $"{_viewModel.StudyName.Value}.csv",
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.ExportCsv(dialog.FileName);
        }
        else
        {
            _viewModel.StatusText.Value = "ExportCancelled";
        }
    }

    private void MenuFileRecentItem_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem { Header: string name })
        {
            _viewModel.LoadRecentProject(name);
            RefreshRecentMenus();
        }
    }

    private void MenuFileExportModel_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export Model Summary",
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
            DefaultExt = ".txt",
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.ExportModelSummary(dialog.FileName);
        }
    }

    private void MenuFileExit_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void MenuWorkspaceOpenFolder_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select Workspace Folder" };
        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.OpenWorkspaceFolder(dialog.FolderName);
        }
        else
        {
            _viewModel.StatusText.Value = "OpenFolderCancelled";
        }
    }

    private void MenuWorkspaceSettings_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(_viewModel.CurrentSettings) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _viewModel.ApplySettings(dialog.ResultSettings);
        }
    }

    private void MenuWorkspaceComparison_OnClick(object sender, RoutedEventArgs e)
    {
        if (_comparisonWindow is { IsLoaded: true })
        {
            _comparisonWindow.Activate();
            return;
        }

        _comparisonWindow = new ModelComparisonWindow(_viewModel) { Owner = this };
        _comparisonWindow.Closed += (_, _) => _comparisonWindow = null;
        _comparisonWindow.Show();
    }

    private void MenuDiagnosticsBindingError_OnClick(object sender, RoutedEventArgs e)
    {
        DiagnosticBindingTarget.SetBinding(
            System.Windows.Controls.TextBlock.TextProperty,
            new Binding("NonExistentDiagnosticProperty") { Source = _viewModel }
        );
        _viewModel.StatusText.Value = "BindingErrorTriggered";
    }

    private void OpenQuickInfoPopup_OnClick(object sender, RoutedEventArgs e)
    {
        QuickInfoPopup.IsOpen = !QuickInfoPopup.IsOpen;
    }

    private void QuickInfoPopupActionButton_OnClick(object sender, RoutedEventArgs e)
    {
        QuickInfoPopup.IsOpen = false;
        _viewModel.TriggerQuickInfoAction();
    }

    private void ToolBarHelpLink_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.SelectStage(WorkbenchStage.CompareReport);
        CompareReportView.NavigateGuideOverview();
        _viewModel.StatusText.Value = "DocumentationOpened";
    }

    private void ThemeToggleButton_OnClick(object sender, RoutedEventArgs e)
    {
        var isDark = !_viewModel.IsDarkTheme.Value;
        _viewModel.IsDarkTheme.Value = isDark;

        ApplicationThemeManager.Apply(isDark ? ApplicationTheme.Dark : ApplicationTheme.Light);

        // Swap custom Workbench token dictionary so every DynamicResource brush updates immediately.
        var merged = Application.Current.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d =>
            d.Source is not null
            && (
                d.Source.OriginalString.Contains("WorkbenchTokens.Light.xaml", StringComparison.OrdinalIgnoreCase)
                || d.Source.OriginalString.Contains("WorkbenchTokens.Dark.xaml", StringComparison.OrdinalIgnoreCase)
            )
        );
        var nextUri = new Uri(isDark ? "Themes/WorkbenchTokens.Dark.xaml" : "Themes/WorkbenchTokens.Light.xaml", UriKind.Relative);
        var nextDict = new ResourceDictionary { Source = nextUri };
        if (existing is not null)
        {
            var index = merged.IndexOf(existing);
            merged[index] = nextDict;
        }
        else
        {
            merged.Add(nextDict);
        }

        // Re-apply AvalonDock theme so pane captions/borders pick up the swapped token colors.
        WorkbenchDockManager.Theme = new WorkbenchDockTheme();

        ThemeToggleButton.Content = isDark ? "Light" : "Dark";
        ThemeToggleButton.Icon = new SymbolIcon(isDark ? SymbolRegular.WeatherSunny16 : SymbolRegular.WeatherMoon16);

        // Force DataGrids to refresh cached RowBackground/AlternatingRowBackground after dictionary swap.
        DataStudyView.DatasetGrid.AlternationCount = 2;
        CompareReportView.RunHistoryGrid.AlternationCount = 2;
        FeatureStatsListView.AlternationCount = 2;

        SyncProcessRail();
        TrainMonitorView.RefreshLossPlot(_viewModel.LatestResult, isDark);
        AnalyzeVisualizeView.RefreshPlot2D(_viewModel.AllRows, _viewModel.LatestResult, isDark);
        CompareReportView.UpdateReport(_viewModel.LatestResult, isDark);
        _viewModel.StatusText.Value = isDark ? "Theme:Dark" : "Theme:Light";
    }

    private void ContextMenuRefresh_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.StatusText.Value = "ExplorerRefreshed";
    }

    private void ContextMenuGenerateSmall_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.GenerateDataset(48);
        AnalyzeVisualizeView.RefreshPlot2D(_viewModel.AllRows, null);
    }

    private void ContextMenuGenerateLarge_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.GenerateDataset(5000);
        AnalyzeVisualizeView.RefreshPlot2D(_viewModel.AllRows, null);
    }

    private void DataStudyView_OnImportCsvRequested()
    {
        ImportCsv_OnClick(this, new RoutedEventArgs());
    }

    private void DataStudyView_OnExportCsvRequested()
    {
        ExportCsv_OnClick(this, new RoutedEventArgs());
    }

    private void DataStudyView_OnAddRowRequested()
    {
        _viewModel.AddRow();
    }

    private void DataStudyView_OnGenerateRequested(int count)
    {
        _viewModel.GenerateDataset(count);
        AnalyzeVisualizeView.RefreshPlot2D(_viewModel.AllRows, null);
    }

    private void DataStudyView_OnDeleteRowsRequested(IReadOnlyList<DataPointRowViewModel> rows)
    {
        _viewModel.DeleteRows(rows);
    }

    private void DataStudyView_OnClearDatasetRequested()
    {
        var response = System.Windows.MessageBox.Show(
            this,
            "Clear all rows from the active dataset?",
            "Confirm Clear Dataset",
            System.Windows.MessageBoxButton.YesNo,
            MessageBoxImage.Question
        );

        if (response == System.Windows.MessageBoxResult.Yes)
        {
            _viewModel.ClearDataset();
            AnalyzeVisualizeView.RefreshPlot2D(_viewModel.AllRows, null);
        }
        else
        {
            _viewModel.StatusText.Value = "ClearCancelled";
        }
    }

    private void DataStudyView_OnCsvFileDropped(string filePath)
    {
        _viewModel.ImportCsv(filePath);
        RefreshRecentMenus();
        AnalyzeVisualizeView.RefreshPlot2D(_viewModel.AllRows, _viewModel.LatestResult);
    }

    private void TrainMonitorView_OnSelectedFeaturesChanged(IEnumerable<string> features)
    {
        _viewModel.UpdateSelectedFeatures(features);
    }

    private void AnalyzeVisualizeView_OnVisualizationModeChanged(VisualizationMode mode)
    {
        _viewModel.SelectVisualization(mode);
    }

    private async void AnalyzeVisualizeView_OnRerunTrainingRequested()
    {
        _viewModel.SelectStage(WorkbenchStage.TrainMonitor);
        await _viewModel.StartTrainingAsync();
    }

    private void AnalyzeVisualizeView_OnViewResetRequested()
    {
        _viewModel.StatusText.Value = "ViewsReset";
    }

    private void CompareReportView_OnOpenComparisonWindowRequested()
    {
        MenuWorkspaceComparison_OnClick(this, new RoutedEventArgs());
    }

    private void CompareReportView_OnReportAcknowledged()
    {
        _viewModel.NotifyReportAcknowledged();
    }

    private void FeatureDragSource_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(FeatureDragSource);
        _isDraggingFeature = true;
        FeatureDragSource.CaptureMouse();
    }

    private void FeatureDragSource_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isDraggingFeature = false;
        if (FeatureDragSource.IsMouseCaptured)
        {
            FeatureDragSource.ReleaseMouseCapture();
        }
    }

    private void FeatureDragSource_OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingFeature || e.LeftButton != MouseButtonState.Pressed)
        {
            _isDraggingFeature = false;
            if (FeatureDragSource.IsMouseCaptured)
            {
                FeatureDragSource.ReleaseMouseCapture();
            }

            return;
        }

        var delta = e.GetPosition(FeatureDragSource) - _dragStartPoint;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _isDraggingFeature = false;
        if (FeatureDragSource.IsMouseCaptured)
        {
            FeatureDragSource.ReleaseMouseCapture();
        }

        DragDrop.DoDragDrop(FeatureDragSource, "Feature:X1", DragDropEffects.Copy);
    }

    private void FeatureDropTarget_OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void FeatureDropTarget_OnDrop(object sender, DragEventArgs e)
    {
        var payload =
            e.Data.GetData(DataFormats.StringFormat) as string
            ?? e.Data.GetData(DataFormats.UnicodeText) as string
            ?? e.Data.GetData(DataFormats.Text) as string
            ?? "Feature:X1";
        _viewModel.HandleFeatureDrop(payload);
    }

    private void RefreshRecentMenus()
    {
        var items = new List<string>();
        foreach (var item in _viewModel.RecentProjects)
        {
            items.Add(item);
            if (items.Count >= 2)
            {
                break;
            }
        }

        if (items.Count > 0)
        {
            MenuFileRecentItem0.Header = items[0];
        }

        if (items.Count > 1)
        {
            MenuFileRecentItem1.Header = items[1];
        }
    }
}
