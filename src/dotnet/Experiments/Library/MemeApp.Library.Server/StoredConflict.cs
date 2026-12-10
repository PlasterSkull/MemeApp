namespace MemeApp.Library.Server;

public sealed record StoredConflict(Guid OperationId, Guid ItemId, TagUpdateResult Result);
