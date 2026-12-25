namespace SampleWpfApp.Services;

public interface IWorkspaceService
{
    string WorkspaceDirectory { get; }

    AppSettings LoadSettings();

    void SaveSettings(AppSettings settings);

    IReadOnlyList<string> LoadRecentProjects();

    void SaveRecentProjects(IEnumerable<string> recentProjects);

    void AddRecentProject(string projectName);
}
