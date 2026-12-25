using System.Diagnostics;
using System.IO;
using System.Windows;
using MessagePipe;
using Microsoft.Extensions.DependencyInjection;
using R3;
using SampleApp.Core.Solver;
using SampleWpfApp.Services;
using SampleWpfApp.ViewModels;
using SampleWpfApp.Views;

namespace SampleWpfApp;

/// <summary>
/// Interaction logic for App.xaml.
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _services;

    /// <inheritdoc />
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        WpfProviderInitializer.SetDefaultObservableSystem(ex => Trace.WriteLine($"R3 UnhandledException: {ex}"));

#if GRAFT_TEST
        Graft.Instrumentation.Wpf.WpfGraft.Use();
        Graft.Instrumentation.Agent.Start();
#endif

        var workspaceDir = ResolveWorkspaceDirectory(e.Args);
        var services = new ServiceCollection();
        services.AddMessagePipe();
        services.AddSingleton<TimeProvider>(Graft.Instrumentation.GraftClock.Current);
        services.AddSingleton<IWorkspaceService>(new WorkspaceService(workspaceDir));
        services.AddSingleton<ISurrogateSolver>(sp => new DeterministicSurrogateSolver(sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<ISolverRunner, SolverRunner>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddTransient<MainWindow>();

        _services = services.BuildServiceProvider();

        var mainWindow = _services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
#if GRAFT_TEST
        Graft.Instrumentation.Agent.Stop();
#endif
        _services?.Dispose();
        _services = null;
        base.OnExit(e);
    }

    private static string ResolveWorkspaceDirectory(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--workspace", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(args[i + 1]))
            {
                return args[i + 1];
            }
        }

        var envWorkspace = Environment.GetEnvironmentVariable("SAMPLE_WPF_WORKSPACE");
        if (!string.IsNullOrWhiteSpace(envWorkspace))
        {
            return envWorkspace;
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SampleWpfApp");
    }
}
