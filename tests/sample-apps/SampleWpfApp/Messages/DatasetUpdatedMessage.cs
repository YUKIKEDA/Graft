namespace SampleWpfApp.Messages;

public sealed record DatasetUpdatedMessage(int RowCount, string Reason);
