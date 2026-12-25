namespace SampleWpfApp.Services;

public sealed class AppSettings
{
    public string ApiToken { get; set; } = string.Empty;

    public string CustomSolverPath { get; set; } = string.Empty;

    public string WorkspaceFolder { get; set; } = string.Empty;

    public List<string> RecentProjects { get; set; } = [];
}
