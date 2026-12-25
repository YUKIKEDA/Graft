using System.Windows;
using AvalonDock.Themes;

namespace SampleWpfApp.Themes;

public sealed class WorkbenchDockTheme : DictionaryTheme
{
    public WorkbenchDockTheme()
        : base(new ResourceDictionary { Source = new Uri("pack://application:,,,/SampleWpfApp;component/Themes/WorkbenchDockResources.xaml") }) { }
}
