namespace MemeApp.Library.Server;

// Internal, in-process protocol only; not exposed by RPC.
internal sealed record TagWriteResultV2(Guid OperationId, Guid ItemId, long BaseRevision,
    string Status, long Revision, string[] Base, string[] Local, string[] Remote, string[] Value);
