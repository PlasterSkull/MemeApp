namespace MemeApp.Sync;

// An intent is an audit record only, not a resolved conflict or a CAS token.
public sealed record ReplicaDeleteDecisionIntentV2(Guid DecisionId, Guid OperationId, long ExpectedRevision, string Choice);
