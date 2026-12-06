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

// Isolated migration and gate test, including pre-existing tombstones.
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

var deletePath = Path.Combine(directory, "delete.sqlite");
var target = Guid.NewGuid();
var live = Guid.NewGuid();
var deleteOperation = Guid.NewGuid();
var conflictOperation = Guid.NewGuid();
var legacyOperation = Guid.NewGuid();
using (var store = new LibraryStore(deletePath))
{
    store.CreateMediaItem("alice", legacyOperation, target, ["base"], media);
    store.Create("alice", Guid.NewGuid(), live, ["live"]);
    store.Create("bob", Guid.NewGuid(), target, ["bob"]);
    store.UpdateTags("alice", Guid.NewGuid(), target, 1, ["edited"]);
    var before = store.ListPageV2("alice", "", 50);
    var conflict = store.DeleteV2("alice", conflictOperation, target, 1);
    Check(conflict.Status == "conflict" && !conflict.Deleted && conflict.Revision == 2
        && conflict.Tags.SequenceEqual(["edited"]), "Stale delete lost concurrent edit.");
    Check(store.ListPageV2("alice", "", 50).Version == before.Version, "Conflict changed version.");
    var deleted = store.DeleteV2("alice", deleteOperation, target, 2);
    Check(deleted.Status == "applied" && deleted.Deleted && deleted.Revision == 3, "Delete failed.");
    Check(store.DeleteV2("alice", deleteOperation, target, 2) is var retry
        && retry.Status == "applied" && retry.Revision == 3, "Delete retry failed.");
    var page1 = store.ListPageV2("alice", "", 1);
    var page2 = store.ListPageV2("alice", page1.Next, 1);
    var entries = page1.Entries.Concat(page2.Entries).ToArray();
    Check(page1.HasMore && !page2.HasMore && page1.Version == before.Version + 1 && page1.Version == page2.Version,
        "Unified page version or pagination failed.");
    Check(entries.Single(x => x.ItemId == target) is var tombstone && tombstone.Deleted
        && tombstone.Revision == 3 && tombstone.Tags is null && tombstone.Media is null, "Tombstone page incorrect.");
    Check(entries.Single(x => x.ItemId == live) is var active && !active.Deleted
        && active.Tags!.SequenceEqual(["live"]), "Live page entry incorrect.");
    Check(store.ListPageV2("bob", "", 50).Entries.Single().Tags!.SequenceEqual(["bob"]), "Owner page leaked.");
    Check(store.DeleteV2("bob", deleteOperation, target, 1).Status == "applied", "Operation IDs not owner scoped.");
    Blocked(() => store.UpdateTags("alice", Guid.NewGuid(), target, 2, ["resurrect"]));
    try { store.DeleteV2("alice", deleteOperation, target, 1); throw new Exception("Mismatched retry accepted."); }
    catch (InvalidOperationException e) when (e.Message.Contains("Operation id")) { }
    try { store.DeleteV2("alice", legacyOperation, target, 2); throw new Exception("Legacy operation collision accepted."); }
    catch (InvalidOperationException e) when (e.Message.Contains("Operation id")) { }
}
using (var store = new LibraryStore(deletePath))
{
    Check(store.DeleteV2("alice", deleteOperation, target, 2).Status == "applied", "Delete retry lost on restart.");
    var oldConflict = store.DeleteV2("alice", conflictOperation, target, 1);
    Check(oldConflict.Status == "conflict" && !oldConflict.Deleted && oldConflict.Revision == 2,
        "Conflict retry was not preserved.");
    Check(store.DeleteV2("alice", Guid.NewGuid(), target, 3) is { Status: "conflict", Deleted: true, Revision: 3 },
        "Second delete silently succeeded.");
    try { store.DeleteV2("mallory", Guid.NewGuid(), target, 1); throw new Exception("Cross-owner delete accepted."); }
    catch (KeyNotFoundException) { }
}
// Confirm media metadata remains in SQLite; no media filesystem operations occur.
using (var db = new SqliteConnection($"Data Source={deletePath};Pooling=False"))
{
    db.Open();
    using var command = db.CreateCommand();
    command.CommandText = "SELECT COUNT(*) FROM ItemMedia WHERE Owner = 'alice' AND ItemId = $item";
    command.Parameters.AddWithValue("$item", target.ToString("D"));
    Check(Convert.ToInt32(command.ExecuteScalar()) == 1, "Deletion removed media metadata.");
}

// Each connection has its own SQLite transaction; race editing against deletion.
// Exactly one serialization order is possible: either edit then delete conflict,
// or deletion then V1 gate failure.
for (var iteration = 0; iteration < 30; iteration++)
{
    var raceOwner = $"race-{iteration}";
    var raceItem = Guid.NewGuid();
    using (var setup = new LibraryStore(deletePath))
        setup.Create(raceOwner, Guid.NewGuid(), raceItem, ["base"]);
    using var writer = new LibraryStore(deletePath);
    using var deleter = new LibraryStore(deletePath);
    using var start = new ManualResetEventSlim();
    var editTask = Task.Run(() =>
    {
        start.Wait();
        try { return writer.UpdateTags(raceOwner, Guid.NewGuid(), raceItem, 1, ["edit"]).Status; }
        catch (InvalidOperationException e) when (e.Message.Contains("deletion-aware", StringComparison.Ordinal)) { return "blocked"; }
    });
    var deleteTask = Task.Run(() => { start.Wait(); return deleter.DeleteV2(raceOwner, Guid.NewGuid(), raceItem, 1); });
    start.Set();
    Task.WaitAll(editTask, deleteTask);
    var deleteResult = deleteTask.Result;
    Check((editTask.Result == "applied" && deleteResult is { Status: "conflict", Revision: 2, Deleted: false }
            && deleteResult.Tags.SequenceEqual(["edit"]))
        || (editTask.Result == "blocked" && deleteResult is { Status: "applied", Revision: 2, Deleted: true }),
        "Concurrent delete/edit lost an update.");
}
var concurrentOwner = "concurrent-retry";
var concurrentItem = Guid.NewGuid();
var concurrentOperation = Guid.NewGuid();
using (var setup = new LibraryStore(deletePath))
    setup.Create(concurrentOwner, Guid.NewGuid(), concurrentItem, ["base"]);
using (var left = new LibraryStore(deletePath))
using (var right = new LibraryStore(deletePath))
using (var start = new ManualResetEventSlim())
{
    var a = Task.Run(() => { start.Wait(); return left.DeleteV2(concurrentOwner, concurrentOperation, concurrentItem, 1); });
    var b = Task.Run(() => { start.Wait(); return right.DeleteV2(concurrentOwner, concurrentOperation, concurrentItem, 1); });
    start.Set();
    Task.WaitAll(a, b);
    Check(a.Result is { Status: "applied", Revision: 2 } && b.Result is { Status: "applied", Revision: 2 },
        "Concurrent retry did not return the same durable result.");
    Check(left.ListPageV2(concurrentOwner, "", 10).Version == 2, "Concurrent retry changed version twice.");
}
var collisionOwner = "collision";
var collisionItem = Guid.NewGuid();
var collisionOperation = Guid.NewGuid();
using (var store = new LibraryStore(deletePath))
{
    store.Create(collisionOwner, Guid.NewGuid(), collisionItem, ["base"]);
    store.UpdateTags(collisionOwner, Guid.NewGuid(), collisionItem, 1, ["new"]);
    Check(store.DeleteV2(collisionOwner, collisionOperation, collisionItem, 1).Status == "conflict", "Expected conflict.");
    try
    {
        store.Create(collisionOwner, collisionOperation, Guid.NewGuid(), []);
        throw new Exception("Deletion operation id reused by legacy writer.");
    }
    catch (SqliteException) { }
    Check(store.List(collisionOwner).Length == 1, "Operation collision left a partial item.");
}
Console.WriteLine("Deletion V2 persistence, conflicts, paging, and races passed.");

// Both serialization orders: attach first invalidates an offline delete, while
// delete first rejects even a retried legacy attachment.
var attachedItem = Guid.NewGuid();
var deletedFirstItem = Guid.NewGuid();
var attachmentOperation = Guid.NewGuid();
using (var store = new LibraryStore(deletePath))
{
    store.Create("attach-first", Guid.NewGuid(), attachedItem, ["old"]);
    var beforeAttach = store.ListPageV2("attach-first", "", 10);
    store.AttachMedia("attach-first", attachmentOperation, attachedItem, media);
    var afterAttach = store.ListPageV2("attach-first", "", 10);
    Check(afterAttach.Entries.Single().Revision == 2 && afterAttach.Version == beforeAttach.Version + 1,
        "Attachment did not advance revision and owner version.");
    store.AttachMedia("attach-first", attachmentOperation, attachedItem, media);
    Check(store.ListPageV2("attach-first", "", 10).Version == afterAttach.Version, "Attachment retry changed version.");
    var attachConflict = store.DeleteV2("attach-first", Guid.NewGuid(), attachedItem, 1);
    Check(attachConflict is { Status: "conflict", Revision: 2, Deleted: false }
        && store.ListPageV2("attach-first", "", 10).Entries.Single().Media == media,
        "Attachment was lost to a stale delete.");
    var editFromOldRevision = store.UpdateTags("attach-first", Guid.NewGuid(), attachedItem, 1, ["edited"]);
    Check(editFromOldRevision.Status == "applied" && editFromOldRevision.Revision == 3,
        "Legacy update could not merge from the retained revision.");

    store.Create("delete-first", Guid.NewGuid(), deletedFirstItem, ["old"]);
    Check(store.DeleteV2("delete-first", Guid.NewGuid(), deletedFirstItem, 1).Status == "applied", "Delete failed.");
    Blocked(() => store.AttachMedia("delete-first", Guid.NewGuid(), deletedFirstItem, media));
}

// Before migration an attachment could have kept revision 1. Its revision and
// owner version must advance exactly once so pre-migration deletes conflict.
var oldPath = Path.Combine(directory, "old-media.sqlite");
var oldItem = Guid.NewGuid();
using (var db = new SqliteConnection($"Data Source={oldPath};Pooling=False"))
{
    db.Open();
    using var command = db.CreateCommand();
    command.CommandText = """
        CREATE TABLE Items (Owner TEXT NOT NULL, ItemId TEXT NOT NULL, Revision INTEGER NOT NULL, Tags TEXT NOT NULL, PRIMARY KEY (Owner, ItemId));
        CREATE TABLE Revisions (Owner TEXT NOT NULL, ItemId TEXT NOT NULL, Revision INTEGER NOT NULL, Tags TEXT NOT NULL, PRIMARY KEY (Owner, ItemId, Revision));
        CREATE TABLE ItemMedia (Owner TEXT NOT NULL, ItemId TEXT NOT NULL, MediaId TEXT NOT NULL, ContentType TEXT NOT NULL, Name TEXT NOT NULL, PRIMARY KEY (Owner, ItemId));
        CREATE TABLE OwnerVersions (Owner TEXT PRIMARY KEY NOT NULL, Version INTEGER NOT NULL);
        INSERT INTO Items VALUES ('old', $item, 1, '["old"]');
        INSERT INTO Revisions VALUES ('old', $item, 1, '["old"]');
        INSERT INTO ItemMedia VALUES ('old', $item, $media, 'image/png', 'example.png');
        INSERT INTO OwnerVersions VALUES ('old', 2);
        """;
    command.Parameters.AddWithValue("$item", oldItem.ToString("D"));
    command.Parameters.AddWithValue("$media", media.MediaId);
    command.ExecuteNonQuery();
}
for (var restart = 0; restart < 2; restart++)
{
    using var store = new LibraryStore(oldPath);
    var migrated = store.ListPageV2("old", "", 10);
    Check(migrated.Version == 3 && migrated.Entries.Single().Revision == 2, "Media revision migration was not once-only.");
    Check(store.DeleteV2("old", Guid.NewGuid(), oldItem, 1) is { Status: "conflict", Revision: 2 },
        "Pre-migration stale delete accepted.");
}

// A reserved writer lock for another owner must not prevent a deferred reader.
using (var setup = new LibraryStore(deletePath))
    setup.Create("read-other", Guid.NewGuid(), Guid.NewGuid(), ["available"]);
using (var reader = new LibraryStore(deletePath))
using (var db = new SqliteConnection($"Data Source={deletePath};Pooling=False"))
{
    db.Open();
    using var tx = db.BeginTransaction();
    using var update = db.CreateCommand();
    update.Transaction = tx;
    update.CommandText = "UPDATE Items SET Tags = Tags WHERE Owner = 'attach-first'";
    update.ExecuteNonQuery();
    var readTask = Task.Run(() => reader.List("read-other"));
    var completedWhileWriterHeld = readTask.Wait(TimeSpan.FromSeconds(3));
    tx.Rollback();
    var read = readTask.GetAwaiter().GetResult();
    Check(completedWhileWriterHeld && read.Single().Tags.SequenceEqual(["available"]),
        "Cross-owner V1 read waited for an unrelated reserved writer lock.");
}
Console.WriteLine("Attachment revision, migration and deferred-read tests passed.");
