namespace MemeApp.Library.Server;

public sealed record LibraryEntryV2(Guid ItemId, long Revision, bool Deleted, string[]? Tags, MediaInfo? Media);

public sealed record LibraryPageV2(long Version, bool HasMore, string Next, LibraryEntryV2[] Entries);
