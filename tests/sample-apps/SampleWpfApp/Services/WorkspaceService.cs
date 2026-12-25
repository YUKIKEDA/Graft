using System.IO;
using System.Text.Json;

namespace SampleWpfApp.Services;

public sealed class WorkspaceService : IWorkspaceService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly string[] DefaultRecentProjects = ["Baseline-2D.csv", "Thermal-Surrogate.csv"];

    private readonly string _settingsPath;
    private readonly string _recentPath;

    public WorkspaceService(string workspaceDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceDirectory);
        WorkspaceDirectory = Path.GetFullPath(workspaceDirectory);
        _settingsPath = Path.Combine(WorkspaceDirectory, "settings.json");
        _recentPath = Path.Combine(WorkspaceDirectory, "recent.json");
    }

    public string WorkspaceDirectory { get; }

    public AppSettings LoadSettings()
    {
        EnsureDirectory();

        if (!File.Exists(_settingsPath))
        {
            return new AppSettings { WorkspaceFolder = WorkspaceDirectory, RecentProjects = [.. DefaultRecentProjects] };
        }

        try
        {
            var json = File.ReadAllText(_settingsPath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            if (string.IsNullOrWhiteSpace(settings.WorkspaceFolder))
            {
                settings.WorkspaceFolder = WorkspaceDirectory;
            }

            if (settings.RecentProjects.Count == 0)
            {
                settings.RecentProjects = [.. DefaultRecentProjects];
            }

            return settings;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return new AppSettings { WorkspaceFolder = WorkspaceDirectory, RecentProjects = [.. DefaultRecentProjects] };
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        EnsureDirectory();
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(_settingsPath, json);
    }

    public IReadOnlyList<string> LoadRecentProjects()
    {
        EnsureDirectory();

        if (!File.Exists(_recentPath))
        {
            return [.. DefaultRecentProjects];
        }

        try
        {
            var json = File.ReadAllText(_recentPath);
            var list = JsonSerializer.Deserialize<List<string>>(json, JsonOptions);
            return list is { Count: > 0 } ? list : [.. DefaultRecentProjects];
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return [.. DefaultRecentProjects];
        }
    }

    public void SaveRecentProjects(IEnumerable<string> recentProjects)
    {
        ArgumentNullException.ThrowIfNull(recentProjects);
        EnsureDirectory();
        var list = recentProjects.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();
        var json = JsonSerializer.Serialize(list, JsonOptions);
        File.WriteAllText(_recentPath, json);
    }

    public void AddRecentProject(string projectName)
    {
        if (string.IsNullOrWhiteSpace(projectName))
        {
            return;
        }

        var current = LoadRecentProjects().ToList();
        current.RemoveAll(p => string.Equals(p, projectName, StringComparison.OrdinalIgnoreCase));
        current.Insert(0, projectName);
        SaveRecentProjects(current);
    }

    private void EnsureDirectory()
    {
        Directory.CreateDirectory(WorkspaceDirectory);
    }
}
