using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using MessagePipe;
using Microsoft.Win32;
using SampleApp.Core.Data;
using SampleApp.Core.Models;
using SampleWpfApp.Controls;
using SampleWpfApp.Messages;
using SampleWpfApp.ViewModels;
using Wpf.Ui.Controls;

namespace SampleWpfApp.Views;

public partial class MainWindow : FluentWindow
{
    private readonly MainWindowViewModel _viewModel;
    private readonly IDisposable _trainingSubscription;
    private Point _dragStartPoint;
    private bool _isDraggingFeature;
    private bool _webViewReady;
    private ModelComparisonWindow? _comparisonWindow;

    public MainWindow(MainWindowViewModel viewModel, ISubscriber<TrainingCompletedMessage> trainingSubscriber)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(trainingSubscriber);

        // Assign ViewModel and DataContext BEFORE InitializeComponent so startup events (e.g. CameraChanged) never hit null.
        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();

        _trainingSubscription = trainingSubscriber.Subscribe(msg => Dispatcher.InvokeAsync(() => OnTrainingCompleted(msg.Result)));
        NativeHeatmapHost.InteractionChanged += OnHeatmapInteractionChanged;

        foreach (var item in _viewModel.AvailableFeatures)
        {
            FeatureSelectionList.SelectedItems.Add(item);
        }

        WorkbenchGuideFrame.Navigate(new GuideOverviewPage());
        RefreshPlots(null);
        BuildSurfaceMesh(null);
        UpdateCameraText();
        RefreshRecentMenus();
        _viewModel.StatusText.Value = "Ready";
    }

    private async void MainWindow_OnLoaded(object sender, RoutedEventArgs e)
    {
        await InitializeWebViewSafeAsync();
    }

    private void MainWindow_OnClosed(object? sender, EventArgs e)
    {
        _trainingSubscription.Dispose();
        NativeHeatmapHost.InteractionChanged -= OnHeatmapInteractionChanged;
        _comparisonWindow?.Close();
        _viewModel.Dispose();
    }

    private void OnTrainingCompleted(TrainingResult result)
    {
        RefreshPlots(result);
        BuildSurfaceMesh(result.Surface);
        NativeHeatmapHost.UpdateSurface(result.Surface);
        UpdateWebViewReport(result);
    }

    private void OnHeatmapInteractionChanged(HeatmapInteractionState state)
    {
        Dispatcher.InvokeAsync(() =>
        {
            _viewModel.HeatmapStatusText.Value = $"{state.LastAction} ({state.CrosshairX}, {state.CrosshairY})";
            _viewModel.HeatmapZoomText.Value = $"Zoom: {state.ZoomLevel:F2}x";
        });
    }

    private void MenuFileNew_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.GenerateDataset(48);
        RefreshPlots(null);
    }

    private void ImportCsv_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import Dataset CSV", Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*" };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.ImportCsv(dialog.FileName);
            RefreshRecentMenus();
            RefreshPlots(_viewModel.LatestResult);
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
            FileName = $"{_viewModel.ProjectName.Value}.csv",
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
        // Intentionally bind to a non-existent property to verify binding-error detection.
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
        TabNotesGuide.IsActive = true;
        WorkbenchGuideFrame.Navigate(new GuideOverviewPage());
        _viewModel.StatusText.Value = "DocumentationOpened";
    }

    private void ContextMenuRefresh_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.StatusText.Value = "ExplorerRefreshed";
    }

    private void GenerateSmallButton_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.GenerateDataset(48);
        RefreshPlots(null);
    }

    private void GenerateLargeButton_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.GenerateDataset(5000);
        RefreshPlots(null);
    }

    private void AddRowButton_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.AddRow();
    }

    private void DeleteRowsButton_OnClick(object sender, RoutedEventArgs e)
    {
        var selected = DatasetGrid.SelectedItems.OfType<DataPointRowViewModel>().ToList();
        _viewModel.DeleteRows(selected);
    }

    private void ClearDatasetButton_OnClick(object sender, RoutedEventArgs e)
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
            RefreshPlots(null);
        }
        else
        {
            _viewModel.StatusText.Value = "ClearCancelled";
        }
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

    private void DatasetGrid_OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DatasetGrid_OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            _viewModel.ImportCsv(files[0]);
            RefreshRecentMenus();
            RefreshPlots(_viewModel.LatestResult);
        }
    }

    private async void TrainButton_OnClick(object sender, RoutedEventArgs e)
    {
        await _viewModel.StartTrainingAsync();
    }

    private void CancelTrainButton_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.CancelTraining();
    }

    private void ResetViews_OnClick(object sender, RoutedEventArgs e)
    {
        Surface3DViewport.ResetCamera();
        NativeHeatmapHost.ResetView();
        _viewModel.StatusText.Value = "ViewsReset";
    }

    private void ResetCameraButton_OnClick(object sender, RoutedEventArgs e)
    {
        Surface3DViewport.ResetCamera();
        UpdateCameraText();
        _viewModel.StatusText.Value = "CameraReset";
    }

    private void Surface3DViewport_OnCameraChanged(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null || Surface3DViewport?.Camera is null)
        {
            return;
        }

        UpdateCameraText();
    }

    private void PlotOption_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null || Plot2DView is null)
        {
            return;
        }

        RefreshPlots(_viewModel.LatestResult);
    }

    private void FeatureSelectionList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_viewModel is null || !IsLoaded)
        {
            return;
        }

        var selected = FeatureSelectionList.SelectedItems.OfType<FeatureOptionItem>().Select(f => f.Name);
        _viewModel.UpdateSelectedFeatures(selected);
    }

    private void GuideOverviewButton_OnClick(object sender, RoutedEventArgs e)
    {
        WorkbenchGuideFrame.Navigate(new GuideOverviewPage());
    }

    private void GuideSolverButton_OnClick(object sender, RoutedEventArgs e)
    {
        WorkbenchGuideFrame.Navigate(new GuideSolverPage());
    }

    private void GuideShortcutsButton_OnClick(object sender, RoutedEventArgs e)
    {
        WorkbenchGuideFrame.Navigate(new GuideShortcutsPage());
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

    private void UpdateCameraText()
    {
        if (Surface3DViewport.Camera is ProjectionCamera cam)
        {
            _viewModel.CameraPositionText.Value = $"Camera: ({cam.Position.X:F1}, {cam.Position.Y:F1}, {cam.Position.Z:F1})";
        }
    }

    private void RefreshPlots(TrainingResult? result)
    {
        if (Plot2DView is null)
        {
            return;
        }

        var plot = Plot2DView.Plot;
        plot.Clear();

        var showLoss = PlotModeLossRadio.IsChecked == true;
        plot.Grid.IsVisible = PlotGridToggle.IsChecked == true;

        if (showLoss)
        {
            var losses = result?.LossHistory.ToArray() ?? [1.0, 0.5, 0.25, 0.1];
            var epochs = Enumerable.Range(1, losses.Length).Select(i => (double)i).ToArray();
            var scatter = plot.Add.Scatter(epochs, losses);
            scatter.LegendText = "Loss";
            plot.Title("Training Loss Curve");
            plot.XLabel("Epoch");
            plot.YLabel("Loss");
        }
        else
        {
            var actual = _viewModel.AllRows.Select(r => r.Y).ToArray();
            var predicted = result is not null && result.PredictedY.Count == actual.Length ? result.PredictedY.ToArray() : actual;

            if (actual.Length > 0)
            {
                var scatter = plot.Add.Scatter(actual, predicted);
                scatter.LineWidth = 0;
                scatter.LegendText = "Samples";
            }

            plot.Title("Actual vs Predicted");
            plot.XLabel("Actual Y");
            plot.YLabel("Predicted Y");
        }

        plot.Axes.AutoScale();
        Plot2DView.Refresh();
    }

    private void BuildSurfaceMesh(SurfaceGrid? surface)
    {
        var gridCols = surface?.X1Values.Count ?? 15;
        var gridRows = surface?.X2Values.Count ?? 15;
        var mesh = new MeshGeometry3D();

        for (var r = 0; r < gridRows; r++)
        {
            for (var c = 0; c < gridCols; c++)
            {
                var x1 = surface is not null ? surface.X1Values[c] : -2.0 + (4.0 * c / (gridCols - 1));
                var x2 = surface is not null ? surface.X2Values[r] : -2.0 + (4.0 * r / (gridRows - 1));
                var y = surface is not null ? surface.YGrid[r][c] : SyntheticDatasetGenerator.EvaluateTrueSurface(x1, x2);
                mesh.Positions.Add(new Point3D(x1, x2, y * 0.5));
            }
        }

        for (var r = 0; r < gridRows - 1; r++)
        {
            for (var c = 0; c < gridCols - 1; c++)
            {
                var i0 = (r * gridCols) + c;
                var i1 = i0 + 1;
                var i2 = i0 + gridCols;
                var i3 = i2 + 1;

                mesh.TriangleIndices.Add(i0);
                mesh.TriangleIndices.Add(i1);
                mesh.TriangleIndices.Add(i2);

                mesh.TriangleIndices.Add(i1);
                mesh.TriangleIndices.Add(i3);
                mesh.TriangleIndices.Add(i2);
            }
        }

        var material = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(42, 130, 218)));
        SurfaceModelVisual.Content = new GeometryModel3D(mesh, material) { BackMaterial = material };
    }

    private async Task InitializeWebViewSafeAsync()
    {
        try
        {
            await ReportWebView.EnsureCoreWebView2Async();
            ReportWebView.CoreWebView2.WebMessageReceived += (_, args) =>
            {
                if (string.Equals(args.TryGetWebMessageAsString(), "ack", StringComparison.OrdinalIgnoreCase))
                {
                    _viewModel.NotifyReportAcknowledged();
                }
            };
            _webViewReady = true;
            UpdateWebViewReport(_viewModel.LatestResult);
        }
        catch (Exception ex)
        {
            _webViewReady = false;
            ReportFallbackText.Text = $"WebView2 unavailable: {ex.Message}";
            _viewModel.ReportStatusText.Value = "Report fallback active";
        }
    }

    private void UpdateWebViewReport(TrainingResult? result)
    {
        if (!_webViewReady || ReportWebView.CoreWebView2 is null)
        {
            return;
        }

        var summary = result is null
            ? "No training run completed yet."
            : $"Run <b>{result.RunId}</b> ({result.ModelKind}, {result.Backend}) — R2: {result.Metrics.R2:F4}, RMSE: {result.Metrics.Rmse:F4}";

        var html = $$"""
            <!doctype html>
            <html>
            <head><meta charset="utf-8"><title>Surrogate Diagnostic Report</title></head>
            <body style="font-family: Segoe UI, sans-serif; padding: 16px;">
              <h2>Surrogate Diagnostic Report</h2>
              <p>{{summary}}</p>
              <button id="ack-btn" onclick="window.chrome.webview.postMessage('ack')">Acknowledge Report</button>
            </body>
            </html>
            """;

        ReportWebView.NavigateToString(html);
    }
}
