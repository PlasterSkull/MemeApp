namespace MemeApp.Sync;

public sealed record OfflineConflict(Guid OperationId, Guid ItemId, long RemoteRevision, string BaseValue, string LocalValue, string RemoteValue, Guid? ResolutionId);
