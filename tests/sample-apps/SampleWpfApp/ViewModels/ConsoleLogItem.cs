namespace SampleWpfApp.ViewModels;

public sealed record ConsoleLogItem(int Index, string Text)
{
    public string AutomationId => $"ConsoleLine_{Index}";
}
