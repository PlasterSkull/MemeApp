namespace MemeApp.Sync;

// Status is "keep", "manual-keep", "delete-latest", "stale", "superseded", or "merge-conflict".
public sealed record ReplicaDeleteDecisionApplicationV2(Guid DecisionId, string Status, Guid? DeleteOperationId);
