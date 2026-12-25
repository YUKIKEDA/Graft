namespace SampleWpfApp.Controls;

public sealed record HeatmapInteractionState(int CrosshairX, int CrosshairY, double ZoomLevel, string LastAction);
