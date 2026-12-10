namespace MemeApp.Sync;

// Server base immediately before manual reconciliation, not an inferred common base.
public sealed record ReplicaManualKeepAuditV2(Guid DecisionId, long PreviousRevision, string[] PreviousServerTags);
