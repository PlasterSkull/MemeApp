namespace MemeApp.Sync;

public sealed record ReplicaNewItem(Guid ItemId, Guid UploadId, Guid CreateOperationId, Guid AttachOperationId,
    string[] InitialTags, ReplicaMedia Media);
