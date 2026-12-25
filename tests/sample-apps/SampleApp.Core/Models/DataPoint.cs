namespace SampleApp.Core.Models;

public sealed record DataPoint(int Id, double X1, double X2, double Y, bool IsActive = true, string Label = "", string Notes = "");
