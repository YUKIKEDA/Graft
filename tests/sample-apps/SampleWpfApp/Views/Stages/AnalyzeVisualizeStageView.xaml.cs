using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using SampleApp.Core.Data;
using SampleApp.Core.Models;
using SampleWpfApp.Controls;
using SampleWpfApp.ViewModels;

namespace SampleWpfApp.Views.Stages;

public partial class AnalyzeVisualizeStageView : UserControl
{
    public AnalyzeVisualizeStageView()
    {
        InitializeComponent();
        NativeHeatmapHost.InteractionChanged += state => HeatmapInteractionChanged?.Invoke(state);
    }

    public event Action<VisualizationMode>? VisualizationModeChanged;

    public event Action<HeatmapInteractionState>? HeatmapInteractionChanged;

    public event Action? RerunTrainingRequested;

    public event Action? ViewResetRequested;

    public void SetVisualizationMode(VisualizationMode mode)
    {
        VizModePlot2DRadio.IsChecked = mode == VisualizationMode.Plot2D;
        VizModeSurface3DRadio.IsChecked = mode == VisualizationMode.Surface3D;
        VizModeHeatmapRadio.IsChecked = mode == VisualizationMode.NativeHeatmap;

        Plot2DPanel.Visibility = mode == VisualizationMode.Plot2D ? Visibility.Visible : Visibility.Collapsed;
        Surface3DPanel.Visibility = mode == VisualizationMode.Surface3D ? Visibility.Visible : Visibility.Collapsed;
        HeatmapPanel.Visibility = mode == VisualizationMode.NativeHeatmap ? Visibility.Visible : Visibility.Collapsed;

        if (mode == VisualizationMode.Surface3D)
        {
            Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Loaded,
                () =>
                {
                    Surface3DViewport.Camera = new PerspectiveCamera(
                        new Point3D(5.2, -5.8, 6.8),
                        new Vector3D(-5.2, 5.8, -5.2),
                        new Vector3D(0, 0, 1),
                        45
                    );
                    Surface3DViewport.ZoomExtents();
                    UpdateCameraText();
                }
            );
        }
    }

    public void RefreshPlot2D(IReadOnlyList<DataPointRowViewModel> rows, TrainingResult? result, bool isDark = false)
    {
        if (Plot2DView is null)
        {
            return;
        }

        var plot = Plot2DView.Plot;
        plot.Clear();
        plot.FigureBackground.Color = ScottPlot.Color.FromHex(isDark ? "#1E1E22" : "#FFFFFF");
        plot.DataBackground.Color = ScottPlot.Color.FromHex(isDark ? "#16161A" : "#FAFBFD");
        plot.Axes.Color(ScottPlot.Color.FromHex(isDark ? "#CBD5E1" : "#1A202C"));
        plot.Grid.MajorLineColor = ScottPlot.Color.FromHex(isDark ? "#2F323C" : "#E2E8F0");
        plot.Grid.IsVisible = PlotGridToggle.IsChecked == true;

        var actual = rows.Select(r => r.Y).ToArray();
        var predicted = result is not null && result.PredictedY.Count == actual.Length ? result.PredictedY.ToArray() : actual;

        if (PlotModeResidualRadio.IsChecked == true)
        {
            var indices = Enumerable.Range(1, actual.Length).Select(i => (double)i).ToArray();
            var residuals = actual.Zip(predicted, (a, p) => a - p).ToArray();
            if (indices.Length > 0)
            {
                var scatter = plot.Add.Scatter(indices, residuals);
                scatter.LineWidth = 0;
                scatter.MarkerSize = 6;
                scatter.Color = ScottPlot.Color.FromHex("#D97706");
                scatter.LegendText = "Residual (Y - Ŷ)";
                var zero = plot.Add.HorizontalLine(0);
                zero.Color = ScottPlot.Color.FromHex("#64748B");
                zero.LinePattern = ScottPlot.LinePattern.Dashed;
            }

            plot.Title("Prediction Residuals");
            plot.XLabel("Sample Index");
            plot.YLabel("Residual");
        }
        else
        {
            if (actual.Length > 0)
            {
                var minVal = Math.Min(actual.Min(), predicted.Min());
                var maxVal = Math.Max(actual.Max(), predicted.Max());
                var parity = plot.Add.Line(minVal, minVal, maxVal, maxVal);
                parity.Color = ScottPlot.Color.FromHex("#94A3B8");
                parity.LinePattern = ScottPlot.LinePattern.Dashed;
                parity.LineWidth = 1.5f;

                var scatter = plot.Add.Scatter(actual, predicted);
                scatter.LineWidth = 0;
                scatter.MarkerSize = 6;
                scatter.Color = ScottPlot.Color.FromHex("#005FB8");
                scatter.LegendText = result is null ? "Dataset Y (Baseline)" : "Predicted vs Actual";
            }

            plot.Title("Actual vs Predicted");
            plot.XLabel("Actual Y");
            plot.YLabel("Predicted Y");
        }

        plot.ShowLegend(ScottPlot.Alignment.UpperLeft);
        plot.Axes.AutoScale();
        Plot2DView.Refresh();
    }

    public void BuildSurfaceMesh(SurfaceGrid? surface)
    {
        var gridCols = surface?.X1Values.Count ?? 21;
        var gridRows = surface?.X2Values.Count ?? 21;
        var mesh = new MeshGeometry3D();

        for (var r = 0; r < gridRows; r++)
        {
            for (var c = 0; c < gridCols; c++)
            {
                var x1 = surface is not null ? surface.X1Values[c] : -2.0 + (4.0 * c / (gridCols - 1));
                var x2 = surface is not null ? surface.X2Values[r] : -2.0 + (4.0 * r / (gridRows - 1));
                var y = surface is not null ? surface.YGrid[r][c] : SyntheticDatasetGenerator.EvaluateTrueSurface(x1, x2);
                mesh.Positions.Add(new Point3D(x1, x2, y * 0.5));
                mesh.TextureCoordinates.Add(new Point((double)c / Math.Max(1, gridCols - 1), (double)r / Math.Max(1, gridRows - 1)));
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

        var brush = new LinearGradientBrush(Color.FromRgb(68, 1, 84), Color.FromRgb(253, 231, 37), new Point(0, 0), new Point(1, 1))
        {
            GradientStops =
            {
                new GradientStop(Color.FromRgb(68, 1, 84), 0.0),
                new GradientStop(Color.FromRgb(59, 82, 139), 0.25),
                new GradientStop(Color.FromRgb(33, 145, 140), 0.55),
                new GradientStop(Color.FromRgb(94, 201, 98), 0.8),
                new GradientStop(Color.FromRgb(253, 231, 37), 1.0),
            },
        };
        var material = new MaterialGroup
        {
            Children =
            {
                new DiffuseMaterial(brush),
                new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255))),
                new SpecularMaterial(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 24),
            },
        };
        SurfaceModelVisual.Content = new GeometryModel3D(mesh, material) { BackMaterial = material };
        if (Surface3DViewport.IsVisible)
        {
            Surface3DViewport.ZoomExtents();
        }
    }

    public void UpdateHeatmapSurface(SurfaceGrid? surface)
    {
        NativeHeatmapHost.UpdateSurface(surface);
    }

    public void ResetViews()
    {
        Surface3DViewport.ResetCamera();
        Surface3DViewport.Camera = new PerspectiveCamera(new Point3D(5.2, -5.8, 6.8), new Vector3D(-5.2, 5.8, -5.2), new Vector3D(0, 0, 1), 45);
        Surface3DViewport.ZoomExtents();
        NativeHeatmapHost.ResetView();
        UpdateCameraText();
        ViewResetRequested?.Invoke();
    }

    public void UpdateCameraText()
    {
        if (DataContext is MainWindowViewModel vm && Surface3DViewport.Camera is ProjectionCamera cam)
        {
            vm.CameraPositionText.Value = $"Camera: ({cam.Position.X:F1}, {cam.Position.Y:F1}, {cam.Position.Z:F1})";
        }
    }

    private void VizModeRadio_OnChecked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        var mode =
            VizModeSurface3DRadio.IsChecked == true ? VisualizationMode.Surface3D
            : VizModeHeatmapRadio.IsChecked == true ? VisualizationMode.NativeHeatmap
            : VisualizationMode.Plot2D;
        SetVisualizationMode(mode);
        VisualizationModeChanged?.Invoke(mode);
    }

    private void PlotOption_OnChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        RefreshPlot2D(vm.AllRows, vm.LatestResult, vm.IsDarkTheme.Value);
    }

    private void ResetViewButton_OnClick(object sender, RoutedEventArgs e)
    {
        ResetViews();
    }

    private void ResetCameraButton_OnClick(object sender, RoutedEventArgs e)
    {
        Surface3DViewport.ResetCamera();
        Surface3DViewport.Camera = new PerspectiveCamera(new Point3D(5.2, -5.8, 6.8), new Vector3D(-5.2, 5.8, -5.2), new Vector3D(0, 0, 1), 45);
        Surface3DViewport.ZoomExtents();
        UpdateCameraText();
        if (DataContext is MainWindowViewModel vm)
        {
            vm.StatusText.Value = "CameraReset";
        }
    }

    private void Surface3DViewport_OnCameraChanged(object sender, RoutedEventArgs e)
    {
        if (Surface3DViewport?.Camera is null)
        {
            return;
        }

        UpdateCameraText();
    }

    private void RerunTrainingButton_OnClick(object sender, RoutedEventArgs e)
    {
        RerunTrainingRequested?.Invoke();
    }
}
