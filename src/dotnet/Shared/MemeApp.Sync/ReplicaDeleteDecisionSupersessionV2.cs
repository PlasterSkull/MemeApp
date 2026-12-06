namespace MemeApp.Sync;

public sealed record ReplicaDeleteDecisionSupersessionV2(Guid PreviousDecisionId, Guid NewDecisionId);
