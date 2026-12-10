namespace MemeApp.Library.Server;

// Conflict includes the current retained tags; a tombstone is never resurrected.
public sealed record DeletionResultV2(string Status, long Revision, bool Deleted, string[] Tags);
