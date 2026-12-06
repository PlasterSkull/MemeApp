namespace MemeApp.Sync;

public sealed record OfflineOperation(Guid Id, Guid ItemId, long BaseRevision, string BaseValue, string LocalValue);
