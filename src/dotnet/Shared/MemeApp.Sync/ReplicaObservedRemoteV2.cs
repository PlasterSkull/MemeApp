namespace MemeApp.Sync;

// Latest state observed locally, not a guarantee of the server's current state.
public sealed record ReplicaObservedRemoteV2(Guid ItemId, long Revision, bool Deleted, string[]? Tags,
    bool MediaKnown = false, ReplicaMedia? Media = null);
