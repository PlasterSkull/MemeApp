namespace MemeApp.Library.Server;

public sealed record TombstoneV2(Guid ItemId, long Revision);

public sealed record TombstonePageV2(long Version, bool HasMore, string Next, TombstoneV2[] Entries);
