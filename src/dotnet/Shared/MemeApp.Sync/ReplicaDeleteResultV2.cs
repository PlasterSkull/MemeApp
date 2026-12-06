namespace MemeApp.Sync;

public sealed record ReplicaDeleteResultV2(Guid OperationId, Guid ItemId, long BaseRevision,
    string Status, long Revision, bool Deleted, string[] Tags);
