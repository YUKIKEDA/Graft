using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using MessagePipe;
using ObservableCollections;
using R3;
using SampleApp.Core.Data;
using SampleApp.Core.Models;
using SampleApp.Core.Solver;
using SampleWpfApp.Messages;
using SampleWpfApp.Services;

namespace SampleWpfApp.ViewModels;

public sealed class MainWindowViewModel : IDisposable
{
    private readonly IWorkspaceService _workspaceService;
    private readonly ISolverRunner _solverRunner;
    private readonly TimeProvider _timeProvider;
    private readonly IPublisher<DatasetUpdatedMessage> _datasetPublisher;
    private readonly IPublisher<TrainingCompletedMessage> _trainingPublisher;
    private readonly IPublisher<SolverLogMessage> _logPublisher;
    private readonly IPublisher<ToastNotificationMessage> _toastPublisher;
    private readonly CompositeDisposable _disposables = new();

    private readonly List<DataPointRowViewModel> _allRows = [];
    private readonly ObservableList<DataPointRowViewModel> _visibleRows = [];
    private readonly ObservableList<FeatureStatItem> _featureStats = [];
    private readonly ObservableList<ConsoleLogItem> _consoleLogs = [];
    private readonly ObservableList<RunHistoryItem> _runHistory = [];
    private readonly ObservableList<string> _recentProjects = [];

    private readonly ExplorerNodeViewModel _datasetsNode;
    private readonly ExplorerNodeViewModel _runsNode;

    private CancellationTokenSource? _trainingCts;
    private ITimer? _toastTimer;
    private int _nextRowId = 1;
    private int _logIndex = 1;
    private bool _disposed;

    public MainWindowViewModel(
        IWorkspaceService workspaceService,
        ISolverRunner solverRunner,
        TimeProvider timeProvider,
        IPublisher<DatasetUpdatedMessage> datasetPublisher,
        ISubscriber<DatasetUpdatedMessage> datasetSubscriber,
        IPublisher<TrainingCompletedMessage> trainingPublisher,
        IPublisher<SolverLogMessage> logPublisher,
        ISubscriber<SolverLogMessage> logSubscriber,
        IPublisher<ToastNotificationMessage> toastPublisher,
        ISubscriber<ToastNotificationMessage> toastSubscriber
    )
    {
        _workspaceService = workspaceService;
        _solverRunner = solverRunner;
        _timeProvider = timeProvider;
        _datasetPublisher = datasetPublisher;
        _trainingPublisher = trainingPublisher;
        _logPublisher = logPublisher;
        _toastPublisher = toastPublisher;

        CurrentSettings = _workspaceService.LoadSettings();

        DatasetRows = _visibleRows.ToNotifyCollectionChanged().AddTo(_disposables);
        FeatureStats = _featureStats.ToNotifyCollectionChanged().AddTo(_disposables);
        ConsoleLogs = _consoleLogs.ToNotifyCollectionChanged().AddTo(_disposables);
        RunHistory = _runHistory.ToNotifyCollectionChanged().AddTo(_disposables);
        RecentProjects = _recentProjects.ToNotifyCollectionChanged().AddTo(_disposables);

        foreach (var project in _workspaceService.LoadRecentProjects())
        {
            _recentProjects.Add(project);
        }

        _datasetsNode = new ExplorerNodeViewModel
        {
            AutomationId = "TreeNode_Datasets",
            NodeKind = "Folder",
            Name = "Datasets",
            IsExpanded = true,
        };

        _runsNode = new ExplorerNodeViewModel
        {
            AutomationId = "TreeNode_Runs",
            NodeKind = "Folder",
            Name = "Runs",
            IsExpanded = true,
        };

        var rootNode = new ExplorerNodeViewModel
        {
            AutomationId = "TreeNode_Workspace",
            NodeKind = "Workspace",
            Name = "Workspace",
            IsExpanded = true,
        };
        rootNode.Children.Add(_datasetsNode);
        rootNode.Children.Add(_runsNode);
        ExplorerNodes = [rootNode];

        AvailableModelKinds = [ModelKind.Linear, ModelKind.Polynomial, ModelKind.Rbf];
        AvailableBackends = [SolverBackend.InProcess, SolverBackend.ExternalProcess];
        AvailableFeatures = [new FeatureOptionItem("X1"), new FeatureOptionItem("X2")];
        SelectedFeatures = ["X1", "X2"];

        StatusText = new BindableReactiveProperty<string>("Ready").AddTo(_disposables);
        ProjectName = new BindableReactiveProperty<string>("SurrogateStudy-01").AddTo(_disposables);
        StudyName = new BindableReactiveProperty<string>("Thermal-Surrogate-Study").AddTo(_disposables);
        ActiveStage = new BindableReactiveProperty<WorkbenchStage>(WorkbenchStage.DataStudy).AddTo(_disposables);
        ActiveVisualization = new BindableReactiveProperty<VisualizationMode>(VisualizationMode.Plot2D).AddTo(_disposables);
        IsResultsStale = new BindableReactiveProperty<bool>(false).AddTo(_disposables);
        IsDataReady = new BindableReactiveProperty<bool>(true).AddTo(_disposables);
        IsDarkTheme = new BindableReactiveProperty<bool>(false).AddTo(_disposables);
        RowCountText = new BindableReactiveProperty<string>("48 rows").AddTo(_disposables);
        WorkflowBadgeText = new BindableReactiveProperty<string>("Ready").AddTo(_disposables);
        MetricsMaeText = new BindableReactiveProperty<string>("MAE: -").AddTo(_disposables);
        ElapsedText = new BindableReactiveProperty<string>("Elapsed: -").AddTo(_disposables);
        SearchText = new BindableReactiveProperty<string>(string.Empty).AddTo(_disposables);
        SelectedModelKind = new BindableReactiveProperty<ModelKind>(ModelKind.Polynomial).AddTo(_disposables);
        SelectedBackend = new BindableReactiveProperty<SolverBackend>(SolverBackend.InProcess).AddTo(_disposables);
        Regularization = new BindableReactiveProperty<double>(0.01).AddTo(_disposables);
        Epochs = new BindableReactiveProperty<int>(12).AddTo(_disposables);
        StandardizeInputs = new BindableReactiveProperty<bool>(true).AddTo(_disposables);
        ExperimentDate = new BindableReactiveProperty<DateTime?>(DateTime.Today).AddTo(_disposables);
        SpawnGrandchildProcess = new BindableReactiveProperty<bool>(false).AddTo(_disposables);
        SimulateFailure = new BindableReactiveProperty<bool>(false).AddTo(_disposables);
        StepDelayMs = new BindableReactiveProperty<int>(20).AddTo(_disposables);

        IsTraining = new BindableReactiveProperty<bool>(false).AddTo(_disposables);
        TrainingProgress = new BindableReactiveProperty<double>(0.0).AddTo(_disposables);
        MetricsR2Text = new BindableReactiveProperty<string>("R2: -").AddTo(_disposables);
        MetricsRmseText = new BindableReactiveProperty<string>("RMSE: -").AddTo(_disposables);
        MetricsR2Value = new BindableReactiveProperty<string>("-").AddTo(_disposables);
        MetricsRmseValue = new BindableReactiveProperty<string>("-").AddTo(_disposables);
        MetricsMaeValue = new BindableReactiveProperty<string>("-").AddTo(_disposables);
        ElapsedValue = new BindableReactiveProperty<string>("-").AddTo(_disposables);
        HasTrainedModel = new BindableReactiveProperty<bool>(false).AddTo(_disposables);

        IsToastVisible = new BindableReactiveProperty<bool>(false).AddTo(_disposables);
        ToastMessage = new BindableReactiveProperty<string>(string.Empty).AddTo(_disposables);

        FeatureDropStatus = new BindableReactiveProperty<string>("Drop feature here").AddTo(_disposables);
        HeatmapStatusText = new BindableReactiveProperty<string>("Heatmap ready").AddTo(_disposables);
        HeatmapZoomText = new BindableReactiveProperty<string>("Zoom: 1.00x").AddTo(_disposables);
        CameraPositionText = new BindableReactiveProperty<string>("Camera: (8.0, 8.0, 6.0)").AddTo(_disposables);
        ReportStatusText = new BindableReactiveProperty<string>("Report idle").AddTo(_disposables);

        datasetSubscriber.Subscribe(msg => UpdateStatus($"DatasetUpdated:{msg.RowCount}")).AddTo(_disposables);
        logSubscriber.Subscribe(AppendLogInternal).AddTo(_disposables);
        toastSubscriber.Subscribe(msg => ShowToastInternal(msg.Message)).AddTo(_disposables);

        SearchText
            .Skip(1)
            .Debounce(TimeSpan.FromMilliseconds(200), _timeProvider)
            .Subscribe(filter => RunOnUiThread(() => ApplySearchFilter(filter)))
            .AddTo(_disposables);

        SelectedModelKind.Skip(1).Subscribe(_ => MarkResultsStaleIfTrained()).AddTo(_disposables);
        Regularization.Skip(1).Subscribe(_ => MarkResultsStaleIfTrained()).AddTo(_disposables);
        Epochs.Skip(1).Subscribe(_ => MarkResultsStaleIfTrained()).AddTo(_disposables);
        StandardizeInputs.Skip(1).Subscribe(_ => MarkResultsStaleIfTrained()).AddTo(_disposables);
        ProjectName
            .Skip(1)
            .Subscribe(name =>
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    StudyName.Value = name;
                }
            })
            .AddTo(_disposables);
        StudyName
            .Skip(1)
            .Subscribe(name =>
            {
                if (!string.IsNullOrWhiteSpace(name) && ProjectName.Value != name)
                {
                    ProjectName.Value = name;
                }
            })
            .AddTo(_disposables);

        GenerateDataset(48, announce: false);
        StatusText.Value = "Ready";
    }

    public AppSettings CurrentSettings { get; private set; }

    public INotifyCollectionChangedSynchronizedViewList<DataPointRowViewModel> DatasetRows { get; }

    public INotifyCollectionChangedSynchronizedViewList<FeatureStatItem> FeatureStats { get; }

    public INotifyCollectionChangedSynchronizedViewList<ConsoleLogItem> ConsoleLogs { get; }

    public INotifyCollectionChangedSynchronizedViewList<RunHistoryItem> RunHistory { get; }

    public INotifyCollectionChangedSynchronizedViewList<string> RecentProjects { get; }

    public ObservableCollection<ExplorerNodeViewModel> ExplorerNodes { get; }

    public IReadOnlyList<ModelKind> AvailableModelKinds { get; }

    public IReadOnlyList<SolverBackend> AvailableBackends { get; }

    public IReadOnlyList<FeatureOptionItem> AvailableFeatures { get; }

    public List<string> SelectedFeatures { get; }

    public BindableReactiveProperty<string> StatusText { get; }

    public BindableReactiveProperty<string> ProjectName { get; }

    public BindableReactiveProperty<string> StudyName { get; }

    public BindableReactiveProperty<WorkbenchStage> ActiveStage { get; }

    public BindableReactiveProperty<VisualizationMode> ActiveVisualization { get; }

    public BindableReactiveProperty<bool> IsResultsStale { get; }

    public BindableReactiveProperty<bool> IsDataReady { get; }

    public BindableReactiveProperty<bool> IsDarkTheme { get; }

    public BindableReactiveProperty<string> RowCountText { get; }

    public BindableReactiveProperty<string> WorkflowBadgeText { get; }

    public BindableReactiveProperty<string> MetricsMaeText { get; }

    public BindableReactiveProperty<string> ElapsedText { get; }

    public BindableReactiveProperty<string> SearchText { get; }

    public BindableReactiveProperty<ModelKind> SelectedModelKind { get; }

    public BindableReactiveProperty<SolverBackend> SelectedBackend { get; }

    public BindableReactiveProperty<double> Regularization { get; }

    public BindableReactiveProperty<int> Epochs { get; }

    public BindableReactiveProperty<bool> StandardizeInputs { get; }

    public BindableReactiveProperty<DateTime?> ExperimentDate { get; }

    public BindableReactiveProperty<bool> SpawnGrandchildProcess { get; }

    public BindableReactiveProperty<bool> SimulateFailure { get; }

    public BindableReactiveProperty<int> StepDelayMs { get; }

    public BindableReactiveProperty<bool> IsTraining { get; }

    public BindableReactiveProperty<double> TrainingProgress { get; }

    public BindableReactiveProperty<string> MetricsR2Text { get; }

    public BindableReactiveProperty<string> MetricsRmseText { get; }

    public BindableReactiveProperty<string> MetricsR2Value { get; }

    public BindableReactiveProperty<string> MetricsRmseValue { get; }

    public BindableReactiveProperty<string> MetricsMaeValue { get; }

    public BindableReactiveProperty<string> ElapsedValue { get; }

    public BindableReactiveProperty<bool> HasTrainedModel { get; }

    public BindableReactiveProperty<bool> IsToastVisible { get; }

    public BindableReactiveProperty<string> ToastMessage { get; }

    public BindableReactiveProperty<string> FeatureDropStatus { get; }

    public BindableReactiveProperty<string> HeatmapStatusText { get; }

    public BindableReactiveProperty<string> HeatmapZoomText { get; }

    public BindableReactiveProperty<string> CameraPositionText { get; }

    public BindableReactiveProperty<string> ReportStatusText { get; }

    public TrainingResult? LatestResult { get; private set; }

    public IReadOnlyList<DataPointRowViewModel> AllRows => _allRows;

    public void GenerateDataset(int count, bool announce = true)
    {
        var points = SyntheticDatasetGenerator.Generate(count, seed: 42);
        ReplaceDataset(points, $"Synthetic-{count}");

        if (announce)
        {
            StatusText.Value = $"Generated:{count}";
            _toastPublisher.Publish(new ToastNotificationMessage($"Generated {count} synthetic rows."));
        }
    }

    public void AddRow()
    {
        var id = _nextRowId++;
        var row = new DataPointRowViewModel(new DataPoint(id, 0.0, 0.0, 2.0, true, $"Row-{id:D4}", "Added"));
        _allRows.Add(row);
        ApplySearchFilter(SearchText.Value);
        RecomputeFeatureStats();
        UpdateDatasetTreeNode();
        MarkResultsStaleIfTrained();
        StatusText.Value = $"RowAdded:{id}";
    }

    public void DeleteRows(IEnumerable<DataPointRowViewModel> rows)
    {
        var toRemove = rows.ToHashSet();
        if (toRemove.Count == 0)
        {
            return;
        }

        _allRows.RemoveAll(toRemove.Contains);
        ApplySearchFilter(SearchText.Value);
        RecomputeFeatureStats();
        UpdateDatasetTreeNode();
        MarkResultsStaleIfTrained();
        StatusText.Value = $"RowsDeleted:{toRemove.Count}";
    }

    public void ClearDataset()
    {
        _allRows.Clear();
        _visibleRows.Clear();
        RecomputeFeatureStats();
        UpdateDatasetTreeNode();
        MarkResultsStaleIfTrained();
        StatusText.Value = "DatasetCleared";
        _toastPublisher.Publish(new ToastNotificationMessage("Dataset cleared."));
    }

    public void ImportCsv(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var csv = File.ReadAllText(filePath);
        var points = DatasetCsvCodec.Deserialize(csv);
        ReplaceDataset(points, Path.GetFileName(filePath));
        AddRecentProject(Path.GetFileName(filePath));
        StatusText.Value = $"ImportDone:{filePath}";
        _toastPublisher.Publish(new ToastNotificationMessage($"Imported {points.Count} rows from CSV."));
    }

    public void ExportCsv(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var csv = DatasetCsvCodec.Serialize(_allRows.Select(r => r.ToModel()));
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(filePath, csv);
        StatusText.Value = $"ExportDone:{filePath}";
        _toastPublisher.Publish(new ToastNotificationMessage($"Exported {_allRows.Count} rows to CSV."));
    }

    public void ExportModelSummary(string filePath)
    {
        if (LatestResult is null)
        {
            return;
        }

        var summary =
            $"RunId={LatestResult.RunId}\nModel={LatestResult.ModelKind}\nBackend={LatestResult.Backend}\nR2={LatestResult.Metrics.R2:F6}\nRMSE={LatestResult.Metrics.Rmse:F6}\n";
        File.WriteAllText(filePath, summary);
        StatusText.Value = $"ModelExported:{filePath}";
    }

    public async Task StartTrainingAsync()
    {
        if (IsTraining.Value)
        {
            return;
        }

        if (_allRows.Count < 3)
        {
            StatusText.Value = "TrainingError:NeedAtLeast3Rows";
            _toastPublisher.Publish(new ToastNotificationMessage("At least 3 rows are required to train."));
            return;
        }

        _trainingCts?.Dispose();
        _trainingCts = new CancellationTokenSource();
        var ct = _trainingCts.Token;

        IsTraining.Value = true;
        WorkflowBadgeText.Value = "Training...";
        TrainingProgress.Value = 0.0;
        _consoleLogs.Clear();
        _logIndex = 1;
        StatusText.Value = "TrainingStarted";
        var startedAt = _timeProvider.GetUtcNow();

        var selectedFeatures = SelectedFeatures.Count > 0 ? SelectedFeatures.ToArray() : ["X1", "X2"];
        var request = new TrainingRequest
        {
            ModelKind = SelectedModelKind.Value,
            Regularization = Regularization.Value,
            Epochs = Math.Max(1, Epochs.Value),
            StandardizeInputs = StandardizeInputs.Value,
            SelectedFeatures = selectedFeatures,
            Points = _allRows.Select(r => r.ToModel()).ToArray(),
            StepDelayMs = Math.Max(0, StepDelayMs.Value),
            SpawnGrandchildProcess = SpawnGrandchildProcess.Value,
            FailAtEpoch = SimulateFailure.Value ? Math.Max(1, Epochs.Value / 2) : null,
            SurfaceGridSize = 15,
        };

        try
        {
            var result = await _solverRunner.RunAsync(
                request,
                SelectedBackend.Value,
                CurrentSettings.CustomSolverPath,
                ev => RunOnUiThread(() => HandleSolverEvent(ev)),
                ct
            );

            RunOnUiThread(() =>
            {
                var elapsed = _timeProvider.GetUtcNow() - startedAt;
                LatestResult = result;
                HasTrainedModel.Value = true;
                IsResultsStale.Value = false;
                WorkflowBadgeText.Value = "Trained";
                TrainingProgress.Value = 100.0;
                MetricsR2Text.Value = $"R2: {result.Metrics.R2:F4}";
                MetricsRmseText.Value = $"RMSE: {result.Metrics.Rmse:F4}";
                var mae = ComputeMae(result);
                MetricsMaeText.Value = $"MAE: {mae:F4}";
                ElapsedText.Value = $"Elapsed: {elapsed.TotalSeconds:F2}s";
                MetricsR2Value.Value = $"{result.Metrics.R2:F4}";
                MetricsRmseValue.Value = $"{result.Metrics.Rmse:F4}";
                MetricsMaeValue.Value = $"{mae:F4}";
                ElapsedValue.Value = $"{elapsed.TotalSeconds:F2}s";

                var runItem = new RunHistoryItem
                {
                    RunId = result.RunId,
                    ModelKind = result.ModelKind,
                    Backend = result.Backend,
                    R2 = result.Metrics.R2,
                    Rmse = result.Metrics.Rmse,
                    Epochs = request.Epochs,
                    CompletedAt = result.CompletedAtUtc,
                    Result = result,
                };
                _runHistory.Add(runItem);
                _runsNode.Children.Add(
                    new ExplorerNodeViewModel
                    {
                        AutomationId = $"TreeNode_Run_{_runHistory.Count}",
                        NodeKind = "Run",
                        Name = $"{result.ModelKind} ({result.Metrics.R2:F3})",
                    }
                );

                StatusText.Value = $"TrainingDone:{result.ModelKind}";
                _trainingPublisher.Publish(new TrainingCompletedMessage(result));
                _toastPublisher.Publish(new ToastNotificationMessage($"Training completed (R2={result.Metrics.R2:F3})."));
            });
        }
        catch (OperationCanceledException)
        {
            RunOnUiThread(() =>
            {
                _logPublisher.Publish(new SolverLogMessage("Training cancelled by user."));
                WorkflowBadgeText.Value = HasTrainedModel.Value ? (IsResultsStale.Value ? "Stale" : "Trained") : "Cancelled";
                StatusText.Value = "TrainingCancelled";
                _toastPublisher.Publish(new ToastNotificationMessage("Training cancelled."));
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() =>
            {
                _logPublisher.Publish(new SolverLogMessage($"ERROR: {ex.Message}"));
                WorkflowBadgeText.Value = "Failed";
                StatusText.Value = $"TrainingFailed:{ex.Message}";
                _toastPublisher.Publish(new ToastNotificationMessage($"Training failed: {ex.Message}"));
            });
        }
        finally
        {
            RunOnUiThread(() => IsTraining.Value = false);
        }
    }

    public void CancelTraining()
    {
        if (!IsTraining.Value)
        {
            return;
        }

        _trainingCts?.Cancel();
    }

    public void ApplySettings(AppSettings updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        CurrentSettings = updated;
        _workspaceService.SaveSettings(updated);
        StatusText.Value = "SettingsSaved";
        _toastPublisher.Publish(new ToastNotificationMessage("Settings saved."));
    }

    public void OpenWorkspaceFolder(string folderPath)
    {
        CurrentSettings.WorkspaceFolder = folderPath;
        _workspaceService.SaveSettings(CurrentSettings);
        StatusText.Value = $"WorkspaceFolder:{folderPath}";
    }

    public void LoadRecentProject(string projectName)
    {
        AddRecentProject(projectName);
        ProjectName.Value = Path.GetFileNameWithoutExtension(projectName);
        StatusText.Value = $"OpenedRecent:{projectName}";
    }

    public void TriggerQuickInfoAction()
    {
        StatusText.Value = "QuickInfoTriggered";
        _toastPublisher.Publish(new ToastNotificationMessage($"Active dataset: {_allRows.Count} rows."));
    }

    public void HandleFeatureDrop(string payload)
    {
        FeatureDropStatus.Value = $"Dropped:{payload}";
        StatusText.Value = $"FeatureDropped:{payload}";
    }

    public void UpdateSelectedFeatures(IEnumerable<string> features)
    {
        SelectedFeatures.Clear();
        SelectedFeatures.AddRange(features);
        MarkResultsStaleIfTrained();
        StatusText.Value = $"FeaturesSelected:{SelectedFeatures.Count}";
    }

    public void SelectStage(WorkbenchStage stage)
    {
        ActiveStage.Value = stage;
    }

    public void SelectVisualization(VisualizationMode mode)
    {
        ActiveVisualization.Value = mode;
    }

    public void ApplySearchImmediately()
    {
        ApplySearchFilter(SearchText.Value);
    }

    public void NotifyReportAcknowledged()
    {
        ReportStatusText.Value = "Report acknowledged";
        StatusText.Value = "ReportAcknowledged";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _trainingCts?.Cancel();
        _trainingCts?.Dispose();
        _toastTimer?.Dispose();
        _disposables.Dispose();
    }

    private void ReplaceDataset(IReadOnlyList<DataPoint> points, string reason)
    {
        _allRows.Clear();
        var maxId = 0;

        foreach (var point in points)
        {
            if (point.Id > maxId)
            {
                maxId = point.Id;
            }

            _allRows.Add(new DataPointRowViewModel(point));
        }

        _nextRowId = maxId + 1;
        ApplySearchFilter(SearchText.Value);
        RecomputeFeatureStats();
        UpdateDatasetTreeNode();
        MarkResultsStaleIfTrained();
        _datasetPublisher.Publish(new DatasetUpdatedMessage(_allRows.Count, reason));
    }

    private void ApplySearchFilter(string? query)
    {
        _visibleRows.Clear();
        var trimmed = query?.Trim() ?? string.Empty;

        foreach (var row in _allRows)
        {
            if (
                string.IsNullOrEmpty(trimmed)
                || row.Label.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                || row.Notes.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                || row.Id.ToString().Contains(trimmed, StringComparison.OrdinalIgnoreCase)
            )
            {
                _visibleRows.Add(row);
            }
        }
    }

    private void RecomputeFeatureStats()
    {
        _featureStats.Clear();
        if (_allRows.Count == 0)
        {
            return;
        }

        _featureStats.Add(ComputeStat("X1", _allRows.Select(r => r.X1).ToArray()));
        _featureStats.Add(ComputeStat("X2", _allRows.Select(r => r.X2).ToArray()));
        _featureStats.Add(ComputeStat("Y", _allRows.Select(r => r.Y).ToArray()));
    }

    private static FeatureStatItem ComputeStat(string name, double[] values)
    {
        var min = values.Min();
        var max = values.Max();
        var mean = values.Average();
        var variance = values.Average(v => Math.Pow(v - mean, 2));
        return new FeatureStatItem(
            name,
            values.Length,
            Math.Round(min, 4),
            Math.Round(max, 4),
            Math.Round(mean, 4),
            Math.Round(Math.Sqrt(variance), 4)
        );
    }

    private void UpdateDatasetTreeNode()
    {
        IsDataReady.Value = _allRows.Count >= 3;
        RowCountText.Value = $"{_allRows.Count:N0} rows";
        _datasetsNode.Children.Clear();
        _datasetsNode.Children.Add(
            new ExplorerNodeViewModel
            {
                AutomationId = "TreeNode_ActiveDataset",
                NodeKind = "Dataset",
                Name = $"Active Dataset ({_allRows.Count} rows)",
                IsExpanded = true,
                Children =
                {
                    new ExplorerNodeViewModel
                    {
                        AutomationId = "TreeNode_DatasetSchema",
                        NodeKind = "Schema",
                        Name = "Schema (X1, X2 -> Y)",
                    },
                },
            }
        );
    }

    private void MarkResultsStaleIfTrained()
    {
        if (HasTrainedModel.Value)
        {
            IsResultsStale.Value = true;
            if (!IsTraining.Value)
            {
                WorkflowBadgeText.Value = "Stale";
            }
        }
    }

    private double ComputeMae(TrainingResult result)
    {
        var count = Math.Min(_allRows.Count, result.PredictedY.Count);
        if (count == 0)
        {
            return 0.0;
        }

        var sum = 0.0;
        for (var i = 0; i < count; i++)
        {
            sum += Math.Abs(_allRows[i].Y - result.PredictedY[i]);
        }

        return sum / count;
    }

    private void HandleSolverEvent(SolverEvent ev)
    {
        if (!string.IsNullOrWhiteSpace(ev.Message))
        {
            _logPublisher.Publish(new SolverLogMessage(ev.Message));
        }

        if (ev.Kind == SolverEventKind.Progress && ev.Epoch.HasValue && ev.TotalEpochs is > 0)
        {
            TrainingProgress.Value = Math.Clamp((double)ev.Epoch.Value * 100.0 / ev.TotalEpochs.Value, 0.0, 100.0);
        }
    }

    private void AppendLogInternal(SolverLogMessage message)
    {
        RunOnUiThread(() => _consoleLogs.Add(new ConsoleLogItem(_logIndex++, message.Message)));
    }

    private void ShowToastInternal(string message)
    {
        RunOnUiThread(() =>
        {
            ToastMessage.Value = message;
            IsToastVisible.Value = true;
            _toastTimer?.Dispose();
            _toastTimer = _timeProvider.CreateTimer(
                _ => RunOnUiThread(() => IsToastVisible.Value = false),
                null,
                TimeSpan.FromSeconds(3),
                Timeout.InfiniteTimeSpan
            );
        });
    }

    private void UpdateStatus(string status)
    {
        RunOnUiThread(() => StatusText.Value = status);
    }

    private void AddRecentProject(string projectName)
    {
        _workspaceService.AddRecentProject(projectName);
        _recentProjects.Clear();
        foreach (var item in _workspaceService.LoadRecentProjects())
        {
            _recentProjects.Add(item);
        }
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        _ = dispatcher.InvokeAsync(action);
    }
}
