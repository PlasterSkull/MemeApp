namespace MemeApp.Sync;

// Immutable evidence for a later explicit reconciliation decision. Capturing a
// checkpoint does not complete, resolve, delete, rebase or publish anything.
internal sealed record TagReconciliationSnapshotV2(
    string AccountId, Guid ReplicaId, long Version,
    ReplicaItem Item, ReplicaObservedRemoteV2? Observed, long? TombstoneRevision,
    OfflineOperation? Pending, TagWriteReceiptV2[] Receipts, ReplicaConflict[] Conflicts,
    string? ActiveDelete);
