using System.Windows;
using Microsoft.Win32;
using SampleWpfApp.Services;
using Wpf.Ui.Controls;

namespace SampleWpfApp.Views;

public partial class SettingsWindow : FluentWindow
{
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings currentSettings)
    {
        ArgumentNullException.ThrowIfNull(currentSettings);
        _settings = new AppSettings
        {
            ApiToken = currentSettings.ApiToken,
            CustomSolverPath = currentSettings.CustomSolverPath,
            WorkspaceFolder = currentSettings.WorkspaceFolder,
            RecentProjects = [.. currentSettings.RecentProjects],
        };

        InitializeComponent();
        SettingsApiTokenBox.Password = _settings.ApiToken;
        SettingsSolverPathBox.Text = _settings.CustomSolverPath;
        SettingsWorkspaceBox.Text = _settings.WorkspaceFolder;
    }

    public AppSettings ResultSettings => _settings;

    private void SettingsBrowseSolverButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Custom Solver Executable",
            Filter = "Executable or DLL (*.exe;*.dll)|*.exe;*.dll|All files (*.*)|*.*",
        };

        if (dialog.ShowDialog(this) == true)
        {
            SettingsSolverPathBox.Text = dialog.FileName;
        }
    }

    private void SettingsBrowseWorkspaceButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select Workspace Folder" };
        if (dialog.ShowDialog(this) == true)
        {
            SettingsWorkspaceBox.Text = dialog.FolderName;
        }
    }

    private void SettingsSaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        _settings.ApiToken = SettingsApiTokenBox.Password;
        _settings.CustomSolverPath = SettingsSolverPathBox.Text.Trim();
        _settings.WorkspaceFolder = SettingsWorkspaceBox.Text.Trim();
        DialogResult = true;
        Close();
    }

    private void SettingsCancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
