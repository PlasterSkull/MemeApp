namespace MemeApp.Library.Server;

public sealed record LibraryEntry(Guid ItemId, long Revision, string[] Tags, MediaInfo? Media);
