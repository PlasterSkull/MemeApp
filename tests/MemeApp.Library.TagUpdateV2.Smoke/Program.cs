using MemeApp.Library.Server;
using Microsoft.Data.Sqlite;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

static void Reject<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}");
}

var directory = Path.Combine(Path.GetTempPath(), "memeapp-tag-v2", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
var path = Path.Combine(directory, "library.sqlite");
var live = Guid.NewGuid();
var deleted = Guid.NewGuid();
var op = Guid.NewGuid();
using (var store = new LibraryStore(path))
{
    store.Create("alice", Guid.NewGuid(), live, ["a"]);
    store.Create("alice", Guid.NewGuid(), deleted, []);
    store.Create("bob", Guid.NewGuid(), live, ["bob"]);
    var deletionOp = Guid.NewGuid();
    store.DeleteV2("alice", deletionOp, deleted, 1);
    Reject<InvalidOperationException>(() => store.UpdateTags("alice", op, live, 1, ["a", "b"]));
    var before = store.ListPageV2("alice", "", 50).Version;
    var applied = store.UpdateTagsV2("alice", op, live, 1, ["a", "b"]);
    Check(applied.Status == "applied" && applied.Revision == 2, "Live update failed.");
    Check(store.ListPageV2("alice", "", 50).Version == before + 1, "Version did not advance.");
    Check(store.UpdateTagsV2("alice", op, live, 1, ["a", "b"]).Revision == 2, "Retry failed.");
    Reject<InvalidOperationException>(() => store.UpdateTagsV2("alice", op, live, 1, ["different"]));
    Reject<InvalidOperationException>(() => store.UpdateTagsV2("alice", deletionOp, live, 1, ["a"]));
    Reject<InvalidOperationException>(() => store.DeleteV2("alice", op, live, 2));
    Reject<InvalidOperationException>(() => store.UpdateTagsV2("alice", Guid.NewGuid(), deleted, 1, ["x"]));
    Reject<KeyNotFoundException>(() => store.UpdateTagsV2("other", Guid.NewGuid(), live, 1, []));
    Check(store.UpdateTagsV2("bob", op, live, 1, ["bob", "x"]).Revision == 2, "Owner operation namespace leaked.");
    var merged = store.UpdateTagsV2("alice", Guid.NewGuid(), live, 1, ["a", "c"]);
    Check(merged.Revision == 3 && merged.Value.ToHashSet().SetEquals(["a", "b", "c"]), "Three-way merge failed.");
    var renameBase = Guid.NewGuid();
    store.Create("bob", Guid.NewGuid(), renameBase, ["old"]);
    store.UpdateTagsV2("bob", Guid.NewGuid(), renameBase, 1, ["remote"]);
    var conflictOp = Guid.NewGuid();
    var conflict = store.UpdateTagsV2("bob", conflictOp, renameBase, 1, ["local"]);
    Check(conflict.Status == "conflict" && conflict.Revision == 2, "Rename conflict missed.");
    Check(store.UpdateTagsV2("bob", conflictOp, renameBase, 1, ["local"]).Status == "conflict", "Conflict retry failed.");
    var noChangeVersion = store.ListPageV2("alice", "", 50).Version;
    store.UpdateTagsV2("alice", Guid.NewGuid(), live, 3, merged.Value);
    Check(store.ListPageV2("alice", "", 50).Version == noChangeVersion, "No-op changed version.");
}

// Each worker has its own connection; SQLite's write transaction serializes the race.
for (var n = 0; n < 20; n++)
{
    var item = Guid.NewGuid();
    var owner = $"race-{n}";
    using var setup = new LibraryStore(path);
    setup.Create(owner, Guid.NewGuid(), item, ["base"]);
    using var updateStore = new LibraryStore(path);
    using var deleteStore = new LibraryStore(path);
    using var start = new ManualResetEventSlim();
    var update = Task.Run(() => {
        start.Wait();
        try { return updateStore.UpdateTagsV2(owner, Guid.NewGuid(), item, 1, ["edited"]); }
        catch (InvalidOperationException e) when (e.Message.Contains("deleted")) { return null; }
    });
    var delete = Task.Run(() => {
        start.Wait();
        return deleteStore.DeleteV2(owner, Guid.NewGuid(), item, 1);
    });
    start.Set();
    Task.WaitAll(update, delete);
    var entry = setup.ListPageV2(owner, "", 50).Entries.Single(x => x.ItemId == item);
    Check(update.Result is null
        ? delete.Result.Status == "applied" && entry.Deleted && entry.Revision == 2
        : update.Result.Revision == 2 && delete.Result.Status == "conflict" && !entry.Deleted && entry.Revision == 2,
        "Delete/update race lost an operation.");
}
Console.WriteLine("V2 tag update smoke tests passed.");

// Persist both kinds of result, delete their targets, then reopen the database.
var appliedItem = Guid.NewGuid();
var conflictItem = Guid.NewGuid();
var appliedOp = Guid.NewGuid();
var conflictRetryOp = Guid.NewGuid();
using (var store = new LibraryStore(path))
{
    store.Create("replay", Guid.NewGuid(), appliedItem, ["a"]);
    store.Create("replay", Guid.NewGuid(), conflictItem, ["old"]);
    store.UpdateTagsV2("replay", appliedOp, appliedItem, 1, ["b"]);
    store.UpdateTagsV2("replay", Guid.NewGuid(), conflictItem, 1, ["remote"]);
    Check(store.UpdateTagsV2("replay", conflictRetryOp, conflictItem, 1, ["local"]).Status == "conflict", "Expected conflict.");
    store.DeleteV2("replay", Guid.NewGuid(), appliedItem, 2);
    store.DeleteV2("replay", Guid.NewGuid(), conflictItem, 2);
}
using (var store = new LibraryStore(path))
{
    var before = store.ListPageV2("replay", "", 50);
    var applied = store.UpdateTagsV2("replay", appliedOp, appliedItem, 1, ["b"]);
    var conflict = store.UpdateTagsV2("replay", conflictRetryOp, conflictItem, 1, ["local"]);
    Check(applied.Status == "applied" && applied.Revision == 2 && applied.Value.SequenceEqual(["b"]), "Applied replay after deletion failed.");
    Check(conflict.Status == "conflict" && conflict.Revision == 2 && conflict.Base.SequenceEqual(["old"])
        && conflict.Local.SequenceEqual(["local"]) && conflict.Remote.SequenceEqual(["remote"]), "Conflict replay after deletion failed.");
    Check(store.ListPageV2("replay", "", 50).Version == before.Version, "Replay changed version.");
    Reject<InvalidOperationException>(() => store.UpdateTagsV2("replay", appliedOp, appliedItem, 1, ["changed"]));
}

// Unknown and future bases cannot mutate state; a merge beyond the limit is a
// durable conflict, not a truncated update.
using (var store = new LibraryStore(path))
{
    var item = Guid.NewGuid();
    store.Create("limits", Guid.NewGuid(), item, []);
    var first = Enumerable.Range(0, 60).Select(i => $"remote{i}").ToArray();
    var second = Enumerable.Range(0, 60).Select(i => $"local{i}").ToArray();
    store.UpdateTagsV2("limits", Guid.NewGuid(), item, 1, first);
    var before = store.ListPageV2("limits", "", 50);
    Reject<InvalidOperationException>(() => store.UpdateTagsV2("limits", Guid.NewGuid(), item, 3, second));
    Reject<InvalidOperationException>(() => store.UpdateTagsV2("limits", Guid.NewGuid(), item, long.MaxValue, second));
    var opLimit = Guid.NewGuid();
    var conflict = store.UpdateTagsV2("limits", opLimit, item, 1, second);
    Check(conflict.Status == "conflict" && conflict.Revision == 2 && conflict.Value.Length == 0, "Oversized merge was not a conflict.");
    Check(store.UpdateTagsV2("limits", opLimit, item, 1, second).Status == "conflict", "Oversized conflict replay failed.");
    var after = store.ListPageV2("limits", "", 50);
    Check(after.Version == before.Version && after.Entries.Single().Revision == 2
        && after.Entries.Single().Tags!.ToHashSet().SetEquals(first), "Rejected base or oversized merge mutated state.");
}

// Exercise the idempotency and merge boundaries across independent connections.
for (var n = 0; n < 12; n++)
{
    var owner = $"duplicate-{n}";
    var item = Guid.NewGuid();
    var sharedOp = Guid.NewGuid();
    using var setup = new LibraryStore(path);
    setup.Create(owner, Guid.NewGuid(), item, []);
    using var left = new LibraryStore(path);
    using var right = new LibraryStore(path);
    using var start = new ManualResetEventSlim();
    var a = Task.Run(() => { start.Wait(); return left.UpdateTagsV2(owner, sharedOp, item, 1, ["a"]); });
    var b = Task.Run(() => { start.Wait(); return right.UpdateTagsV2(owner, sharedOp, item, 1, ["a"]); });
    start.Set();
    Task.WaitAll(a, b);
    var page = setup.ListPageV2(owner, "", 50);
    Check(a.Result.Revision == 2 && b.Result.Revision == 2 && page.Version == 2
        && page.Entries.Single().Revision == 2, "Concurrent duplicate applied twice.");

    using var startMerge = new ManualResetEventSlim();
    var c = Task.Run(() => { startMerge.Wait(); return left.UpdateTagsV2(owner, Guid.NewGuid(), item, 2, ["a", "c"]); });
    var d = Task.Run(() => { startMerge.Wait(); return right.UpdateTagsV2(owner, Guid.NewGuid(), item, 2, ["a", "d"]); });
    startMerge.Set();
    Task.WaitAll(c, d);
    page = setup.ListPageV2(owner, "", 50);
    Check(c.Result.Status == "applied" && d.Result.Status == "applied" && page.Version == 4
        && page.Entries.Single().Revision == 4 && page.Entries.Single().Tags!.ToHashSet().SetEquals(["a", "c", "d"]),
        "Concurrent same-baseline updates did not merge.");
}

// Simulate unavailable retained history without changing the current item.
var missingItem = Guid.NewGuid();
using (var store = new LibraryStore(path))
{
    store.Create("missing", Guid.NewGuid(), missingItem, []);
}
using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
{
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = """
        UPDATE Items SET Revision = 3 WHERE Owner = 'missing' AND ItemId = $item;
        INSERT INTO Revisions (Owner, ItemId, Revision, Tags) VALUES ('missing', $item, 3, '[]');
        """;
    command.Parameters.AddWithValue("$item", missingItem.ToString("D"));
    command.ExecuteNonQuery();
}
using (var store = new LibraryStore(path))
{
    var before = store.ListPageV2("missing", "", 50);
    Reject<InvalidOperationException>(() => store.UpdateTagsV2("missing", Guid.NewGuid(), missingItem, 2, ["c"]));
    var after = store.ListPageV2("missing", "", 50);
    Check(after.Version == before.Version && after.Entries.Single().Revision == 3, "Missing baseline mutated state.");
}

// A deletion and tag update using the same operation ID cannot both succeed.
for (var n = 0; n < 12; n++)
{
    var owner = $"collision-{n}";
    var item = Guid.NewGuid();
    var id = Guid.NewGuid();
    using var setup = new LibraryStore(path);
    setup.Create(owner, Guid.NewGuid(), item, ["a"]);
    using var left = new LibraryStore(path);
    using var right = new LibraryStore(path);
    using var start = new ManualResetEventSlim();
    var update = Task.Run(() => {
        start.Wait();
        try { left.UpdateTagsV2(owner, id, item, 1, ["b"]); return true; }
        catch (InvalidOperationException e) when (e.Message.Contains("Operation id")) { return false; }
    });
    var delete = Task.Run(() => {
        start.Wait();
        try { right.DeleteV2(owner, id, item, 1); return true; }
        catch (InvalidOperationException e) when (e.Message.Contains("Operation id")) { return false; }
    });
    start.Set();
    Task.WaitAll(update, delete);
    var page = setup.ListPageV2(owner, "", 50);
    Check(update.Result != delete.Result && page.Version == 2 && page.Entries.Single().Revision == 2
        && page.Entries.Single().Deleted == delete.Result, "Cross-method operation ID race was not isolated.");
}
Console.WriteLine("V2 tag update replay, limits, and concurrency tests passed.");
