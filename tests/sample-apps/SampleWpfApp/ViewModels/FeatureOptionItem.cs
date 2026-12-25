namespace SampleWpfApp.ViewModels;

public sealed record FeatureOptionItem(string Name)
{
    public string AutomationId => $"FeatureOption_{Name}";
}
