using MemeApp.Library.Server;
using Microsoft.Data.Sqlite;

static void Check(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}

static void Blocked(Action action)
{
    try { action(); }
    catch (InvalidOperationException e) when (e.Message.Contains("deletion-aware", StringComparison.Ordinal)) { return; }
    throw new Exception("Legacy operation did not fail closed.");
}

// This database is isolated test data. Tombstones are seeded directly because
// there is deliberately no deletion writer or UI in this staged change.
var directory = Path.Combine(Path.GetTempPath(), "memeapp-gate-tests", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
var path = Path.Combine(directory, "library.sqlite");
var item = Guid.NewGuid();
var other = Guid.NewGuid();
var create = Guid.NewGuid();
var edit = Guid.NewGuid();
var media = new MediaInfo(new string('a', 64), "image/png", "example.png");

// Simulate the pre-migration schema.
using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
{
    db.Open();
    using var command = db.CreateCommand();
    command.CommandText = "CREATE TABLE Items (Owner TEXT NOT NULL, ItemId TEXT NOT NULL, Revision INTEGER NOT NULL, Tags TEXT NOT NULL, PRIMARY KEY (Owner, ItemId))";
    command.ExecuteNonQuery();
}
using (var store = new LibraryStore(path))
{
    store.Create("alice", create, item, ["a"]);
    store.UpdateTags("alice", edit, item, 1, ["b"]);
    store.Create("alice", Guid.NewGuid(), other, []);
    store.Create("bob", Guid.NewGuid(), item, ["bob"]);
    Check(store.ListTombstonesV2("alice", "", 10).Entries.Length == 0, "New migration not empty.");
}
using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
{
    db.Open();
    using var command = db.CreateCommand();
    command.CommandText = """
        INSERT INTO ItemTombstonesV2 (Owner, ItemId, Revision) VALUES ('alice', $item, 3), ('alice', $other, 2);
        UPDATE OwnerVersions SET Version = Version + 1 WHERE Owner = 'alice';
        """;
    command.Parameters.AddWithValue("$item", item.ToString("D"));
    command.Parameters.AddWithValue("$other", other.ToString("D"));
    command.ExecuteNonQuery();
}
for (var restart = 0; restart < 2; restart++)
{
    using var store = new LibraryStore(path);
    Blocked(() => store.Read("alice", item));
    Blocked(() => store.List("alice"));
    Blocked(() => store.ListPage("alice", "", 10));
    Blocked(() => store.Conflicts("alice"));
    Blocked(() => store.Create("alice", create, item, ["a"])); // retry of a prior success
    Blocked(() => store.CreateMediaItem("alice", Guid.NewGuid(), Guid.NewGuid(), [], media));
    Blocked(() => store.AttachMedia("alice", Guid.NewGuid(), item, media));
    Blocked(() => store.ReadMediaInfo("alice", item));
    Blocked(() => store.UpdateTags("alice", edit, item, 1, ["b"])); // retry of a prior success
    Check(store.Read("bob", item)!.Value.Tags.SequenceEqual(restart == 0 ? ["bob"] : ["changed"]), "Owner isolation failed.");
    if (restart == 0)
        store.UpdateTags("bob", Guid.NewGuid(), item, 1, ["changed"]);
    Check(store.ListTombstonesV2("bob", "", 1).Entries.Length == 0, "Tombstones leaked across owners.");
    var first = store.ListTombstonesV2("alice", "", 1);
    var second = store.ListTombstonesV2("alice", first.Next, 1);
    Check(first.HasMore && !second.HasMore && first.Version == second.Version
        && first.Entries.Concat(second.Entries).Select(x => x.ItemId).ToHashSet().SetEquals([item, other])
        && first.Entries.Concat(second.Entries).Single(x => x.ItemId == item).Revision == 3,
        "Versioned tombstone paging failed.");
}
Console.WriteLine("Deletion capability gate smoke tests passed.");
