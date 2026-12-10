namespace MemeApp.Sync;

// Immutable request and durable outcome; neither represents physical media removal.
public sealed record ReplicaDeleteV2(Guid OperationId, Guid ItemId, long BaseRevision);
