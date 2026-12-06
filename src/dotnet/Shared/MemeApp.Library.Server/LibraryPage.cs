namespace MemeApp.Library.Server;

public sealed record LibraryPage(long Version, bool HasMore, string Next, LibraryEntry[] Entries);
