using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SampleWpfApp.ViewModels;

namespace SampleWpfApp.Controls;

public partial class ProcessRailBar : UserControl
{
    public ProcessRailBar()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyVisualState(WorkbenchStage.DataStudy, false, false, false, "Ready");
    }

    public event Action<WorkbenchStage>? StageSelected;

    public event Action? TrainRequested;

    public event Action? CancelRequested;

    public void UpdateState(
        WorkbenchStage activeStage,
        bool isDataReady,
        bool hasTrainedModel,
        bool isResultsStale,
        bool isTraining,
        string badgeText
    )
    {
        ApplyVisualState(activeStage, isDataReady, hasTrainedModel, isResultsStale, badgeText);
        CancelTrainButton.Visibility = isTraining ? Visibility.Visible : Visibility.Collapsed;
        TrainButton.IsEnabled = !isTraining;
    }

    private void ApplyVisualState(WorkbenchStage activeStage, bool isDataReady, bool hasTrainedModel, bool isResultsStale, string badgeText)
    {
        ApplyStepStyle(StepButton1, activeStage == WorkbenchStage.DataStudy, isDataReady && activeStage != WorkbenchStage.DataStudy, false);
        ApplyStepStyle(
            StepButton2,
            activeStage == WorkbenchStage.TrainMonitor,
            hasTrainedModel && !isResultsStale && activeStage != WorkbenchStage.TrainMonitor,
            false
        );
        ApplyStepStyle(
            StepButton3,
            activeStage == WorkbenchStage.AnalyzeVisualize,
            hasTrainedModel && !isResultsStale && activeStage > WorkbenchStage.AnalyzeVisualize,
            hasTrainedModel && isResultsStale
        );
        ApplyStepStyle(StepButton4, activeStage == WorkbenchStage.CompareReport, false, hasTrainedModel && isResultsStale);

        var accent = TryFindResource("Wb.Brush.Accent.Default") as Brush ?? Brushes.SteelBlue;
        var neutral = TryFindResource("Wb.Brush.Border.Strong") as Brush ?? Brushes.LightGray;
        var warning = TryFindResource("Wb.Brush.Warning") as Brush ?? Brushes.DarkOrange;

        Connector12.Fill = isDataReady ? accent : neutral;
        Connector23.Fill = hasTrainedModel ? (isResultsStale ? warning : accent) : neutral;
        Connector34.Fill = hasTrainedModel ? (isResultsStale ? warning : accent) : neutral;

        StatusBadgeText.Text = badgeText;
        if (isResultsStale)
        {
            StatusBadge.Background = TryFindResource("Wb.Brush.Warning.Soft") as Brush ?? Brushes.LightYellow;
            StatusBadge.BorderBrush = TryFindResource("Wb.Brush.Warning.Border") as Brush ?? Brushes.Goldenrod;
            StatusBadgeText.Foreground = warning;
        }
        else if (string.Equals(badgeText, "Trained", StringComparison.OrdinalIgnoreCase))
        {
            StatusBadge.Background = TryFindResource("Wb.Brush.Success.Soft") as Brush ?? Brushes.Honeydew;
            StatusBadge.BorderBrush = TryFindResource("Wb.Brush.Success") as Brush ?? Brushes.SeaGreen;
            StatusBadgeText.Foreground = TryFindResource("Wb.Brush.Success") as Brush ?? Brushes.SeaGreen;
        }
        else
        {
            StatusBadge.Background = TryFindResource("Wb.Brush.Surface.Panel") as Brush ?? Brushes.WhiteSmoke;
            StatusBadge.BorderBrush = TryFindResource("Wb.Brush.Border.Default") as Brush ?? Brushes.LightGray;
            StatusBadgeText.Foreground = TryFindResource("Wb.Brush.Text.Secondary") as Brush ?? Brushes.DimGray;
        }
    }

    private void ApplyStepStyle(Button button, bool isCurrent, bool isCompleted, bool isStale)
    {
        button.ApplyTemplate();
        if (button.Template is null)
        {
            return;
        }

        if (
            button.Template.FindName("Pill", button) is not Border pill
            || button.Template.FindName("Circle", button) is not Border circle
            || button.Template.FindName("NumText", button) is not TextBlock numText
            || button.Template.FindName("CheckPath", button) is not Path checkPath
            || button.Template.FindName("LabelText", button) is not TextBlock labelText
        )
        {
            return;
        }

        var accent = TryFindResource("Wb.Brush.Accent.Default") as Brush ?? Brushes.SteelBlue;
        var accentSoft = TryFindResource("Wb.Brush.Accent.Soft") as Brush ?? Brushes.AliceBlue;
        var warning = TryFindResource("Wb.Brush.Warning") as Brush ?? Brushes.DarkOrange;
        var warningSoft = TryFindResource("Wb.Brush.Warning.Soft") as Brush ?? Brushes.LightYellow;
        var borderDefault = TryFindResource("Wb.Brush.Border.Default") as Brush ?? Brushes.LightGray;
        var borderStrong = TryFindResource("Wb.Brush.Border.Strong") as Brush ?? Brushes.Gray;
        var textPrimary = TryFindResource("Wb.Brush.Text.Primary") as Brush ?? Brushes.Black;
        var textSecondary = TryFindResource("Wb.Brush.Text.Secondary") as Brush ?? Brushes.DimGray;

        if (isCurrent)
        {
            pill.Background = isStale ? warningSoft : accentSoft;
            pill.BorderBrush = isStale ? warning : accent;
            circle.Background = Brushes.Transparent;
            circle.BorderBrush = isStale ? warning : accent;
            circle.BorderThickness = new Thickness(1.5);
            numText.Visibility = Visibility.Visible;
            numText.Foreground = isStale ? warning : accent;
            numText.FontWeight = FontWeights.SemiBold;
            checkPath.Visibility = Visibility.Collapsed;
            labelText.Foreground = isStale ? warning : textPrimary;
            labelText.FontWeight = FontWeights.SemiBold;
        }
        else if (isStale)
        {
            pill.Background = Brushes.Transparent;
            pill.BorderBrush = borderDefault;
            circle.Background = Brushes.Transparent;
            circle.BorderBrush = warning;
            circle.BorderThickness = new Thickness(1);
            numText.Visibility = Visibility.Visible;
            numText.Foreground = warning;
            numText.FontWeight = FontWeights.Medium;
            checkPath.Visibility = Visibility.Collapsed;
            labelText.Foreground = warning;
            labelText.FontWeight = FontWeights.Normal;
        }
        else if (isCompleted)
        {
            pill.Background = Brushes.Transparent;
            pill.BorderBrush = borderDefault;
            circle.Background = accent;
            circle.BorderBrush = accent;
            circle.BorderThickness = new Thickness(1);
            numText.Visibility = Visibility.Collapsed;
            checkPath.Visibility = Visibility.Visible;
            labelText.Foreground = textPrimary;
            labelText.FontWeight = FontWeights.Normal;
        }
        else
        {
            pill.Background = Brushes.Transparent;
            pill.BorderBrush = borderDefault;
            circle.Background = Brushes.Transparent;
            circle.BorderBrush = borderStrong;
            circle.BorderThickness = new Thickness(1);
            numText.Visibility = Visibility.Visible;
            numText.Foreground = textSecondary;
            numText.FontWeight = FontWeights.Normal;
            checkPath.Visibility = Visibility.Collapsed;
            labelText.Foreground = textSecondary;
            labelText.FontWeight = FontWeights.Normal;
        }
    }

    private void Step1_OnClick(object sender, RoutedEventArgs e)
    {
        StageSelected?.Invoke(WorkbenchStage.DataStudy);
    }

    private void Step2_OnClick(object sender, RoutedEventArgs e)
    {
        StageSelected?.Invoke(WorkbenchStage.TrainMonitor);
    }

    private void Step3_OnClick(object sender, RoutedEventArgs e)
    {
        StageSelected?.Invoke(WorkbenchStage.AnalyzeVisualize);
    }

    private void Step4_OnClick(object sender, RoutedEventArgs e)
    {
        StageSelected?.Invoke(WorkbenchStage.CompareReport);
    }

    private void TrainButton_OnClick(object sender, RoutedEventArgs e)
    {
        TrainRequested?.Invoke();
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        CancelRequested?.Invoke();
    }
}
