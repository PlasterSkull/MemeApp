namespace MemeApp.Sync;

public sealed record ReplicaItem(Guid Id, long ServerRevision, string[] ServerTags, string[] DesiredTags, bool HasConflict);
