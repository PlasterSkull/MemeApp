namespace MemeApp.Sync;

public sealed record ReplicaConflict(Guid OperationId, Guid ItemId, long RemoteRevision,
    string[] Base, string[] Submitted, string[] Local, string[] Remote, bool Resolved);
