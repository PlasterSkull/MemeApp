namespace MemeApp.Sync;

// A conflict retains all three values; callers must persist it before acknowledging a sync.
public sealed record FieldMerge<T>(T Base, T Local, T Remote, T? Value, bool IsConflict);
