namespace MemeApp.Sync;

// This staged decision retains the original outbox rows and receipt.
internal sealed record ManualTagDecisionV2(Guid DecisionId, Guid CheckpointId, Guid OperationId, Guid ItemId, string[] ChosenTags);
