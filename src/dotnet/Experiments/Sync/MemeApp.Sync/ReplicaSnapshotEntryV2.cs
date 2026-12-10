namespace MemeApp.Sync;

// Deleted entries have neither tags nor media. Media is optional for live items.
public sealed record ReplicaSnapshotEntryV2(Guid ItemId, long Revision, bool Deleted, string[]? Tags, ReplicaMedia? Media);
