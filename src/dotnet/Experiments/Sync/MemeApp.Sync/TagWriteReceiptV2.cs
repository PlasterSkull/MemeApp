namespace MemeApp.Sync;

// Experimental receipt only. Recording one does not complete the outbox entry.
internal sealed record TagWriteReceiptV2(
    Guid OperationId, Guid ItemId, long BaseRevision, string Status, long Revision,
    string[] Base, string[] Local, string[] Remote, string[] Value);
