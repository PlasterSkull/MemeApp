using MemeApp.Sync;
using MemeApp.Sync.Client;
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
static async Task Snapshot(ReplicaStore store, params ReplicaSnapshotEntryV2[] entries)
{
    using var transition = await store.AcquireV2Transition(allowUnsyncedWork: true);
    await transition.InstallSnapshotAsync(entries);
}

var directory = Path.Combine(Path.GetTempPath(), "memeapp-tag-outbox-v2", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
var path = Path.Combine(directory, "replica.sqlite");
var item = Guid.NewGuid();
OfflineOperation first;
using (var store = new ReplicaStore(path, "alice"))
{
    Reject<InvalidOperationException>(() => store.PrepareTagWriteV2(item));
    await Snapshot(store, new ReplicaSnapshotEntryV2(item, 1, false, ["base"], null));
    Check(store.PrepareTagWriteV2(item) is null, "Clean item created operation.");
    store.Edit(item, ["base", "edit"]);
    first = store.PrepareTagWriteV2(item)!;
    store.Edit(item, ["base", "edit", "later"]);
    Check(store.PrepareTagWriteV2(item) == first, "Retry changed operation.");
    Check(store.Read(item)!.DesiredTags.Contains("later"), "Later edit lost.");
}
Reject<InvalidOperationException>(() => { using var wrong = new ReplicaStore(path, "bob"); });
using (var store = new ReplicaStore(path, "alice"))
{
    Check(store.PrepareTagWriteV2(item) == first, "Restart changed pending operation.");
    await Snapshot(store, new ReplicaSnapshotEntryV2(item, 2, false, ["remote"], null));
    Check(store.ObservedRemoteV2(item)!.Revision == 2, "Newer observation was lost.");
    Check(store.PrepareTagWriteV2(item) == first, "Newer observation changed retry.");
    await Snapshot(store, new ReplicaSnapshotEntryV2(item, 3, true, null, null));
    Check(store.PrepareTagWriteV2(item) == first, "Tombstone changed uncertain retry.");
    Check(store.Read(item)!.DesiredTags.Contains("later"), "Tombstone discarded local work.");
}
var legacyPath = Path.Combine(directory, "legacy.sqlite");
var legacyItem = Guid.NewGuid();
using (var store = new ReplicaStore(legacyPath, "alice"))
{
    store.Install(legacyItem, 1, ["base"]);
    store.Edit(legacyItem, ["edit"]);
    var legacy = store.Prepare(legacyItem)!;
    try
    {
        await Snapshot(store, new ReplicaSnapshotEntryV2(legacyItem, 1, false, ["base"], null));
        throw new Exception("V1 pending operation allowed V2 activation.");
    }
    catch (InvalidOperationException) { }
    Check(store.Prepare(legacyItem) == legacy, "Failed activation stranded the V1 operation.");
    Check(store.Read(legacyItem)!.DesiredTags.Contains("edit"), "Legacy work lost.");
    Check(legacy.Id != Guid.Empty, "Legacy setup failed.");
}
var blockedPath = Path.Combine(directory, "blocked.sqlite");
var tombstoneItem = Guid.NewGuid();
var deleteItem = Guid.NewGuid();
var staleItem = Guid.NewGuid();
var dirtyItem = Guid.NewGuid();
using (var store = new ReplicaStore(blockedPath, "alice"))
{
    await Snapshot(store,
        new ReplicaSnapshotEntryV2(tombstoneItem, 1, false, ["a"], null),
        new ReplicaSnapshotEntryV2(deleteItem, 1, false, ["a"], null),
        new ReplicaSnapshotEntryV2(staleItem, 1, false, ["a"], null),
        new ReplicaSnapshotEntryV2(dirtyItem, 1, false, ["a"], null));
    store.Edit(dirtyItem, ["local"]);
    await Snapshot(store, new ReplicaSnapshotEntryV2(dirtyItem, 2, false, ["remote"], null));
    var dirtyObservation = store.ObservedRemoteV2(dirtyItem)!;
    Check(dirtyObservation.Revision == 2 && dirtyObservation.Tags!.Contains("remote"),
        "Dirty item lost newer observation before staging.");
    Check(store.Read(dirtyItem)!.DesiredTags.Contains("local"), "Dirty snapshot lost local edit.");
    var staleBase = store.PrepareTagWriteV2(dirtyItem)!;
    Check(staleBase.BaseRevision == 1 && store.ObservedRemoteV2(dirtyItem)!.Revision == 2,
        "Stale-base staging overwrote observation or rebased local work.");
    store.Edit(tombstoneItem, ["local"]);
    await Snapshot(store, new ReplicaSnapshotEntryV2(tombstoneItem, 2, true, null, null));
    Reject<InvalidOperationException>(() => store.PrepareTagWriteV2(tombstoneItem));
    Check(store.Read(tombstoneItem)!.DesiredTags.Contains("local"), "Blocked tombstone lost edit.");
    store.PrepareDeleteV2(deleteItem);
    store.Edit(deleteItem, ["local"]);
    Reject<InvalidOperationException>(() => store.PrepareTagWriteV2(deleteItem));
    // A delete observation makes a newer live server revision visible, but
    // leaves local edits anchored at the old revision.
    store.PrepareDeleteV2(staleItem);
    await Snapshot(store, new ReplicaSnapshotEntryV2(staleItem, 2, false, ["remote"], null));
    store.Edit(staleItem, ["local"]);
    Reject<InvalidOperationException>(() => store.PrepareTagWriteV2(staleItem));
}
using (var reopened = new ReplicaStore(blockedPath, "alice"))
{
    Check(reopened.ObservedRemoteV2(dirtyItem) is { Revision: 2 } observed && observed.Tags!.Contains("remote"),
        "Dirty observation did not survive restart.");
    Check(reopened.Read(dirtyItem)!.DesiredTags.Contains("local"), "Dirty local edit did not survive restart.");
    Check(reopened.PrepareTagWriteV2(dirtyItem)!.BaseRevision == 1 && reopened.ObservedRemoteV2(dirtyItem)!.Revision == 2,
        "Stale-base retry lost original base or observation.");
}
var racePath = Path.Combine(directory, "race.sqlite");
var raceItem = Guid.NewGuid();
using (var setup = new ReplicaStore(racePath, "alice"))
{
    await Snapshot(setup, new ReplicaSnapshotEntryV2(raceItem, 1, false, ["a"], null));
    setup.Edit(raceItem, ["b"]);
}
using (var a = new ReplicaStore(racePath, "alice"))
using (var b = new ReplicaStore(racePath, "alice"))
using (var start = new ManualResetEventSlim())
{
    var x = Task.Run(() => { start.Wait(); return a.PrepareTagWriteV2(raceItem); });
    var y = Task.Run(() => { start.Wait(); return b.PrepareTagWriteV2(raceItem); });
    start.Set();
    await Task.WhenAll(x, y);
    Check(x.Result == y.Result && x.Result is not null, "Concurrent writers produced different operations.");
}
Console.WriteLine("V2 staged tag outbox primitive smoke passed.");

var staged = new FakeStore();
var transport = new FakeTransport();
var sync = new ExperimentalTagWriteSynchronizerV2(staged, transport);
foreach (var bad in new[]
{
    new TagWriteResultV2(staged.Operation.Id, staged.Operation.ItemId, 1, "applied", 2, ["other"], ["local"], [], ["local"]),
    new TagWriteResultV2(staged.Operation.Id, staged.Operation.ItemId, 1, "applied", 2, ["base"], ["other"], [], ["local"]),
    new TagWriteResultV2(Guid.NewGuid(), staged.Operation.ItemId, 1, "applied", 2, ["base"], ["local"], [], ["local"]),
    new TagWriteResultV2(staged.Operation.Id, Guid.NewGuid(), 1, "applied", 2, ["base"], ["local"], [], ["local"]),
    new TagWriteResultV2(staged.Operation.Id, staged.Operation.ItemId, 2, "applied", 2, ["base"], ["local"], [], ["local"])
})
{
    transport.Result = bad;
    try { await sync.Synchronize(); throw new Exception("Mismatched response accepted."); }
    catch (InvalidDataException) { }
    Check(staged.Recorded == 0, "Invalid response changed staged state.");
}
transport.Result = new(staged.Operation.Id, staged.Operation.ItemId, 1, "applied", 2, ["base"], ["local"], ["base"], ["local"]);
await sync.Synchronize();
Check(staged.Recorded == 1, "Matching response not passed to store.");
transport.AccountId = "bob";
try { await sync.Synchronize(); throw new Exception("Wrong account accepted."); }
catch (InvalidOperationException) { }
Check(staged.Recorded == 1, "Wrong account changed state.");
Console.WriteLine("V2 response identity validation smoke passed.");

var serverPath = Path.Combine(directory, "server.sqlite");
var deletedItem = Guid.NewGuid();
var deletedOp = Guid.NewGuid();
var appliedItem = Guid.NewGuid();
var appliedOp = Guid.NewGuid();
using (var server = new MemeApp.Library.Server.LibraryStore(serverPath))
{
    server.Create("alice", Guid.NewGuid(), deletedItem, ["base"]);
    server.Create("alice", Guid.NewGuid(), appliedItem, ["base"]);
    server.DeleteV2("alice", Guid.NewGuid(), deletedItem, 1);
    Reject<InvalidOperationException>(() => server.UpdateTagsDurableV2("alice", Guid.NewGuid(), deletedItem, 1, ["wrong"], ["edit"]));
    var deleted = server.UpdateTagsDurableV2("alice", deletedOp, deletedItem, 1, ["base"], ["edit"]);
    Check(deleted.Status == "deleted" && deleted.OperationId == deletedOp && deleted.ItemId == deletedItem &&
        deleted.BaseRevision == 1 && deleted.Revision == 2, "Deleted result identity is incorrect.");
    var applied = server.UpdateTagsDurableV2("alice", appliedOp, appliedItem, 1, ["base"], ["edit"]);
    Check(applied.Status == "applied", "Typed update did not apply.");
    server.DeleteV2("alice", Guid.NewGuid(), appliedItem, 2);
}
using (var server = new MemeApp.Library.Server.LibraryStore(serverPath))
{
    Check(server.UpdateTagsDurableV2("alice", deletedOp, deletedItem, 1, ["base"], ["edit"]).Status == "deleted",
        "Lost deleted response was not replayed after restart.");
    Check(server.UpdateTagsDurableV2("alice", appliedOp, appliedItem, 1, ["base"], ["edit"]).Status == "applied",
        "Lost applied response changed after deletion.");
    Reject<InvalidOperationException>(() => server.UpdateTagsDurableV2("alice", deletedOp, deletedItem, 1, ["base"], ["different"]));
    Reject<InvalidOperationException>(() => server.UpdateTagsV2("alice", appliedOp, appliedItem, 1, ["edit"]));
}
for (var i = 0; i < 10; i++)
{
    var raceServerItem = Guid.NewGuid();
    var raceOperation = Guid.NewGuid();
    var raceOwner = $"race-{i}";
    using (var setup = new MemeApp.Library.Server.LibraryStore(serverPath))
        setup.Create(raceOwner, Guid.NewGuid(), raceServerItem, ["base"]);
    using var updateServer = new MemeApp.Library.Server.LibraryStore(serverPath);
    using var deleteServer = new MemeApp.Library.Server.LibraryStore(serverPath);
    using var start = new ManualResetEventSlim();
    var update = Task.Run(() =>
    {
        start.Wait();
        return updateServer.UpdateTagsDurableV2(raceOwner, raceOperation, raceServerItem, 1, ["base"], ["edit"]);
    });
    var delete = Task.Run(() =>
    {
        start.Wait();
        return deleteServer.DeleteV2(raceOwner, Guid.NewGuid(), raceServerItem, 1);
    });
    start.Set();
    await Task.WhenAll(update, delete);
    Check((update.Result.Status == "deleted" && delete.Result.Status == "applied") ||
          (update.Result.Status == "applied" && delete.Result.Status == "conflict"),
        "Concurrent delete/update produced inconsistent outcomes.");
    using var retry = new MemeApp.Library.Server.LibraryStore(serverPath);
    var repeated = retry.UpdateTagsDurableV2(raceOwner, raceOperation, raceServerItem, 1, ["base"], ["edit"]);
    Check(repeated.Status == update.Result.Status && repeated.Revision == update.Result.Revision,
        "Concurrent outcome changed on retry.");
}
Console.WriteLine("V2 durable server outcomes smoke passed.");

var casePath = Path.Combine(directory, "case-server.sqlite");
var caseReplicaPath = Path.Combine(directory, "case-replica.sqlite");
var caseItem = Guid.NewGuid();
using (var server = new MemeApp.Library.Server.LibraryStore(casePath))
using (var replica = new ReplicaStore(caseReplicaPath, "alice"))
{
    server.Create("alice", Guid.NewGuid(), caseItem, []);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(caseItem, 1, false, [], null));
    replica.Edit(caseItem, ["APPLE"]);
    var pending = replica.PrepareTagWriteV2(caseItem)!;
    server.UpdateTagsV2("alice", Guid.NewGuid(), caseItem, 1, ["apple"]);
    var result = server.UpdateTagsDurableV2("alice", pending.Id, caseItem, 1, [], ["APPLE"]);
    Check(result.Revision == 2 && result.Remote.SequenceEqual(["apple"]) && result.Value.SequenceEqual(["apple"]),
        "No-op returned merged spelling rather than stored spelling.");
    replica.RecordTagWriteReceiptV2(new(result.OperationId, result.ItemId, result.BaseRevision, result.Status,
        result.Revision, result.Base, result.Local, result.Remote, result.Value));
}
var conflictCases = new[]
{
    (Base: new[] { "base" }, Local: new[] { "local" }, Remote: new[] { "remote" }),
    (Base: Array.Empty<string>(), Local: Enumerable.Range(0, 60).Select(i => $"l{i:D2}").ToArray(),
        Remote: Enumerable.Range(0, 60).Select(i => $"r{i:D2}").ToArray())
};
for (var index = 0; index < conflictCases.Length; index++)
{
    var scenario = conflictCases[index];
    var conflictItem = Guid.NewGuid();
    using var server = new MemeApp.Library.Server.LibraryStore(Path.Combine(directory, $"conflict-server-{index}.sqlite"));
    using var replica = new ReplicaStore(Path.Combine(directory, $"conflict-replica-{index}.sqlite"), "alice");
    server.Create("alice", Guid.NewGuid(), conflictItem, scenario.Base);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(conflictItem, 1, false, scenario.Base, null));
    replica.Edit(conflictItem, scenario.Local);
    var pending = replica.PrepareTagWriteV2(conflictItem)!;
    server.UpdateTagsV2("alice", Guid.NewGuid(), conflictItem, 1, scenario.Remote);
    var answer = server.UpdateTagsDurableV2("alice", pending.Id, conflictItem, 1, scenario.Base, scenario.Local);
    Check(answer.Status == "conflict" && answer.Revision == 2, "Expected authentic server conflict.");
    var conflictReceipt = new TagWriteReceiptV2(answer.OperationId, answer.ItemId, answer.BaseRevision,
        answer.Status, answer.Revision, answer.Base, answer.Local, answer.Remote, answer.Value);
    Reject<InvalidDataException>(() => replica.RecordTagWriteReceiptV2(conflictReceipt with { Revision = 1 }));
    Check(replica.ReadTagWriteReceiptV2(pending.Id) is null, "Implausible conflict was recorded.");
    replica.RecordTagWriteReceiptV2(conflictReceipt);
    replica.RecordTagWriteReceiptV2(conflictReceipt);
    Check(replica.ReadTagWriteReceiptV2(pending.Id)?.Status == "conflict" &&
        replica.PrepareTagWriteV2(conflictItem) == pending, "Authentic conflict or pending lost.");
}
var staleServerPath = Path.Combine(directory, "stale-server.sqlite");
var staleReplicaPath = Path.Combine(directory, "stale-replica.sqlite");
var staleMergeItem = Guid.NewGuid();
OfflineOperation staleMergeOperation;
using (var server = new MemeApp.Library.Server.LibraryStore(staleServerPath))
using (var replica = new ReplicaStore(staleReplicaPath, "alice"))
{
    server.Create("alice", Guid.NewGuid(), staleMergeItem, ["a"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(staleMergeItem, 1, false, ["a"], null));
    replica.Edit(staleMergeItem, ["a", "local"]);
    server.UpdateTagsV2("alice", Guid.NewGuid(), staleMergeItem, 1, ["a", "remote"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(staleMergeItem, 2, false, ["a", "remote"], null));
    staleMergeOperation = replica.PrepareTagWriteV2(staleMergeItem)!;
    Check(staleMergeOperation.BaseRevision == 1, "Stale merge rebased operation.");
}
using (var server = new MemeApp.Library.Server.LibraryStore(staleServerPath))
using (var replica = new ReplicaStore(staleReplicaPath, "alice"))
{
    Check(replica.PrepareTagWriteV2(staleMergeItem) == staleMergeOperation &&
        replica.ObservedRemoteV2(staleMergeItem)!.Revision == 2, "Stale operation or observation lost after restart.");
    var answer = server.UpdateTagsDurableV2("alice", staleMergeOperation.Id, staleMergeItem, 1, ["a"], ["a", "local"]);
    Check(answer.Status == "applied" && answer.Value.ToHashSet().SetEquals(["a", "local", "remote"]),
        "Server did not merge stale-base edits.");
    replica.RecordTagWriteReceiptV2(new(answer.OperationId, answer.ItemId, answer.BaseRevision, answer.Status,
        answer.Revision, answer.Base, answer.Local, answer.Remote, answer.Value));
    Check(replica.ObservedRemoteV2(staleMergeItem)!.Revision == 2 && replica.Read(staleMergeItem)!.DesiredTags.Contains("local"),
        "Receipt changed observation or discarded edits.");
}

// A response can be lost, then recorded after restart without completing or
// changing the outbox. The server here is an isolated in-process fake transport.
var receiptPath = Path.Combine(directory, "receipt.sqlite");
var receiptServerPath = Path.Combine(directory, "receipt-server.sqlite");
var receiptItem = Guid.NewGuid();
OfflineOperation receiptOperation;
using (var server = new MemeApp.Library.Server.LibraryStore(receiptServerPath))
using (var replica = new ReplicaStore(receiptPath, "alice"))
{
    server.Create("alice", Guid.NewGuid(), receiptItem, ["base"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(receiptItem, 1, false, ["base"], null));
    replica.Edit(receiptItem, ["local"]);
    receiptOperation = replica.PrepareTagWriteV2(receiptItem)!;
    replica.Edit(receiptItem, ["later"]);
    _ = server.UpdateTagsDurableV2("alice", receiptOperation.Id, receiptItem, 1, ["base"], ["local"]); // lost response
}
TagWriteReceiptV2 receipt;
using (var server = new MemeApp.Library.Server.LibraryStore(receiptServerPath))
using (var replica = new ReplicaStore(receiptPath, "alice"))
{
    var response = server.UpdateTagsDurableV2("alice", receiptOperation.Id, receiptItem, 1, ["base"], ["local"]);
    receipt = new(response.OperationId, response.ItemId, response.BaseRevision, response.Status, response.Revision,
        response.Base, response.Local, response.Remote, response.Value);
    Reject<InvalidOperationException>(() => replica.RecordTagWriteReceiptV2(receipt with { ItemId = Guid.NewGuid() }));
    Reject<InvalidDataException>(() => replica.RecordTagWriteReceiptV2(receipt with { Local = ["wrong"] }));
    Reject<InvalidDataException>(() => replica.RecordTagWriteReceiptV2(receipt with { Value = ["poison"] }));
    Reject<InvalidDataException>(() => replica.RecordTagWriteReceiptV2(receipt with { Status = "conflict", Value = [] }));
    Reject<InvalidDataException>(() => replica.RecordTagWriteReceiptV2(receipt with {
        Status = "conflict", Revision = receipt.BaseRevision, Remote = ["remote"], Value = []
    }));
    Check(replica.ReadTagWriteReceiptV2(receiptOperation.Id) is null && replica.PrepareTagWriteV2(receiptItem) == receiptOperation,
        "Invalid response poisoned receipt or removed pending.");
    replica.RecordTagWriteReceiptV2(receipt);
    replica.RecordTagWriteReceiptV2(receipt);
    Check(replica.PrepareTagWriteV2(receiptItem) == receiptOperation, "Receipt removed or changed pending.");
    Check(replica.Read(receiptItem)!.ServerRevision == 1 && replica.Read(receiptItem)!.DesiredTags.Contains("later"),
        "Receipt applied state or lost later edit.");
    Reject<InvalidDataException>(() => replica.RecordTagWriteReceiptV2(receipt with { Remote = ["different"] }));
    try
    {
        await Snapshot(replica, new ReplicaSnapshotEntryV2(receiptItem, receipt.Revision, true, null, null));
        throw new Exception("Contradictory tombstone accepted.");
    }
    catch (InvalidDataException) { }
    server.DeleteV2("alice", Guid.NewGuid(), receiptItem, receipt.Revision);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(receiptItem, receipt.Revision + 1, true, null, null));
    replica.RecordTagWriteReceiptV2(receipt); // late retry of the older live result
}
using (var replica = new ReplicaStore(receiptPath, "alice"))
{
    var stored = replica.ReadTagWriteReceiptV2(receiptOperation.Id)!;
    Check(stored.OperationId == receiptOperation.Id && stored.ItemId == receiptItem &&
          stored.Status == receipt.Status && stored.Value.SequenceEqual(receipt.Value), "Receipt did not survive restart.");
    Check(replica.PrepareTagWriteV2(receiptItem) == receiptOperation, "Restart after tombstone lost pending.");
    Check(replica.Read(receiptItem)!.DesiredTags.Contains("later"), "Restart lost later local edit.");
}
using (var left = new ReplicaStore(receiptPath, "alice"))
using (var right = new ReplicaStore(receiptPath, "alice"))
using (var start = new ManualResetEventSlim())
{
    var a = Task.Run(() => { start.Wait(); left.RecordTagWriteReceiptV2(receipt); });
    var b = Task.Run(() => { start.Wait(); right.RecordTagWriteReceiptV2(receipt); });
    start.Set();
    await Task.WhenAll(a, b);
    Check(left.PrepareTagWriteV2(receiptItem) == receiptOperation, "Concurrent receipt removed pending.");
}
// Simulate the old experimental FK schema, then upgrade with an existing
// receipt. Only synthetic test rows are removed to prove history is independent.
using (var db = new SqliteConnection($"Data Source={receiptPath};Pooling=False"))
{
    db.Open();
    using var command = db.CreateCommand();
    command.CommandText = """
        PRAGMA foreign_keys=ON;
        ALTER TABLE ReplicaTagWriteReceiptsV2 RENAME TO ReceiptCopy;
        CREATE TABLE ReplicaTagWriteReceiptsV2 (
            OperationId TEXT PRIMARY KEY NOT NULL, ItemId TEXT NOT NULL, BaseRevision INTEGER NOT NULL,
            Status TEXT NOT NULL, Revision INTEGER NOT NULL, BaseTags TEXT NOT NULL, LocalTags TEXT NOT NULL,
            RemoteTags TEXT NOT NULL, ValueTags TEXT NOT NULL,
            FOREIGN KEY (OperationId) REFERENCES ReplicaTagWritesV2(OperationId));
        INSERT INTO ReplicaTagWriteReceiptsV2 SELECT * FROM ReceiptCopy;
        DROP TABLE ReceiptCopy;
        """;
    command.ExecuteNonQuery();
}
using (var upgraded = new ReplicaStore(receiptPath, "alice"))
    Check(upgraded.ReadTagWriteReceiptV2(receiptOperation.Id)?.Status == "applied", "Migration lost receipt.");
using (var db = new SqliteConnection($"Data Source={receiptPath};Pooling=False"))
{
    db.Open();
    using var command = db.CreateCommand();
    command.CommandText = """
        PRAGMA foreign_keys=ON;
        DELETE FROM ReplicaTagWritesV2 WHERE OperationId=$op;
        DELETE FROM ReplicaPending WHERE OperationId=$op;
        """;
    command.Parameters.AddWithValue("$op", receiptOperation.Id.ToString("D"));
    command.ExecuteNonQuery();
}
using (var upgraded = new ReplicaStore(receiptPath, "alice"))
{
    Check(upgraded.ReadTagWriteReceiptV2(receiptOperation.Id)?.Status == "applied", "Removal lost receipt history.");
    upgraded.RecordTagWriteReceiptV2(receipt);
    Reject<InvalidDataException>(() => upgraded.RecordTagWriteReceiptV2(receipt with { Remote = ["other"] }));
}
var lateItem = Guid.NewGuid();
var latePath = Path.Combine(directory, "late.sqlite");
var lateServerPath = Path.Combine(directory, "late-server.sqlite");
using (var server = new MemeApp.Library.Server.LibraryStore(lateServerPath))
using (var replica = new ReplicaStore(latePath, "alice"))
{
    server.Create("alice", Guid.NewGuid(), lateItem, ["base"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(lateItem, 1, false, ["base"], null));
    replica.Edit(lateItem, ["local"]);
    var pending = replica.PrepareTagWriteV2(lateItem)!;
    var answer = server.UpdateTagsDurableV2("alice", pending.Id, lateItem, 1, ["base"], ["local"]);
    server.DeleteV2("alice", Guid.NewGuid(), lateItem, answer.Revision);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(lateItem, answer.Revision + 1, true, null, null));
    var late = new TagWriteReceiptV2(answer.OperationId, answer.ItemId, answer.BaseRevision, answer.Status,
        answer.Revision, answer.Base, answer.Local, answer.Remote, answer.Value);
    replica.RecordTagWriteReceiptV2(late);
    Check(replica.ReadTagWriteReceiptV2(pending.Id) is not null && replica.PrepareTagWriteV2(lateItem) == pending,
        "Late receipt lost pending.");
}
var deletedReceiptItem = Guid.NewGuid();
var deletedReceiptPath = Path.Combine(directory, "deleted-receipt.sqlite");
var deletedServerPath = Path.Combine(directory, "deleted-receipt-server.sqlite");
using (var server = new MemeApp.Library.Server.LibraryStore(deletedServerPath))
using (var replica = new ReplicaStore(deletedReceiptPath, "alice"))
{
    server.Create("alice", Guid.NewGuid(), deletedReceiptItem, ["base"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(deletedReceiptItem, 1, false, ["base"], null));
    replica.Edit(deletedReceiptItem, ["local"]);
    var pending = replica.PrepareTagWriteV2(deletedReceiptItem)!;
    server.DeleteV2("alice", Guid.NewGuid(), deletedReceiptItem, 1);
    var answer = server.UpdateTagsDurableV2("alice", pending.Id, deletedReceiptItem, 1, ["base"], ["local"]);
    var deletedReceipt = new TagWriteReceiptV2(answer.OperationId, answer.ItemId, answer.BaseRevision, answer.Status,
        answer.Revision, answer.Base, answer.Local, answer.Remote, answer.Value);
    replica.RecordTagWriteReceiptV2(deletedReceipt);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(deletedReceiptItem, 2, true, null, null));
    replica.RecordTagWriteReceiptV2(deletedReceipt);
    Check(replica.PrepareTagWriteV2(deletedReceiptItem) == pending && replica.Read(deletedReceiptItem)!.DesiredTags.Contains("local"),
        "Deleted receipt discarded pending or edits.");
}
Console.WriteLine("V2 immutable receipt smoke passed.");

var applyServerPath = Path.Combine(directory, "apply-server.sqlite");
var applyPath = Path.Combine(directory, "apply-replica.sqlite");
var applyItem = Guid.NewGuid();
OfflineOperation applyOperation;
using (var server = new MemeApp.Library.Server.LibraryStore(applyServerPath))
using (var replica = new ReplicaStore(applyPath, "alice"))
{
    server.Create("alice", Guid.NewGuid(), applyItem, ["base"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(applyItem, 1, false, ["base"], null));
    replica.Edit(applyItem, ["base", "submitted"]);
    applyOperation = replica.PrepareTagWriteV2(applyItem)!;
    replica.Edit(applyItem, ["base", "later", "submitted"]);
    var answer = server.UpdateTagsDurableV2("alice", applyOperation.Id, applyItem, 1, ["base"], ["base", "submitted"]);
    replica.RecordTagWriteReceiptV2(new(answer.OperationId, answer.ItemId, answer.BaseRevision, answer.Status,
        answer.Revision, answer.Base, answer.Local, answer.Remote, answer.Value));
}
using (var db = new SqliteConnection($"Data Source={applyPath};Pooling=False"))
{
    db.Open();
    using var command = db.CreateCommand();
    command.CommandText = "CREATE TRIGGER FailTagCompletion BEFORE DELETE ON ReplicaPending BEGIN SELECT RAISE(ABORT, 'test failure'); END;";
    command.ExecuteNonQuery();
}
using (var replica = new ReplicaStore(applyPath, "alice"))
{
    Reject<SqliteException>(() => replica.ApplyTagWriteReceiptV2(applyOperation.Id));
    Check(replica.Read(applyItem)!.ServerRevision == 1 && replica.PrepareTagWriteV2(applyItem) == applyOperation &&
        replica.ReadTagWriteReceiptV2(applyOperation.Id) is not null, "Failed completion did not roll back.");
}
using (var db = new SqliteConnection($"Data Source={applyPath};Pooling=False"))
{
    db.Open();
    using var command = db.CreateCommand();
    command.CommandText = "DROP TRIGGER FailTagCompletion;";
    command.ExecuteNonQuery();
}
using (var left = new ReplicaStore(applyPath, "alice"))
using (var right = new ReplicaStore(applyPath, "alice"))
using (var start = new ManualResetEventSlim())
{
    var a = Task.Run(() => { start.Wait(); return left.ApplyTagWriteReceiptV2(applyOperation.Id); });
    var b = Task.Run(() => { start.Wait(); return right.ApplyTagWriteReceiptV2(applyOperation.Id); });
    start.Set();
    await Task.WhenAll(a, b);
    Check(a.Result == "applied" && b.Result == "applied", "Concurrent duplicate completion failed.");
    var itemAfter = left.Read(applyItem)!;
    Check(itemAfter.ServerRevision == 2 && itemAfter.DesiredTags.ToHashSet().SetEquals(["base", "submitted", "later"]),
        "Application lost a later local edit.");
    Check(left.ReadTagWriteReceiptV2(applyOperation.Id) is not null, "Application lost receipt.");
}
using (var reopened = new ReplicaStore(applyPath, "alice"))
    Check(reopened.ApplyTagWriteReceiptV2(applyOperation.Id) == "applied", "Completion not idempotent after restart.");

var applyConflictPath = Path.Combine(directory, "apply-conflict.sqlite");
var applyConflictServer = Path.Combine(directory, "apply-conflict-server.sqlite");
var applyConflictItem = Guid.NewGuid();
var conflictCheckpointId = Guid.NewGuid();
TagReconciliationSnapshotV2 conflictCheckpoint;
using (var server = new MemeApp.Library.Server.LibraryStore(applyConflictServer))
using (var replica = new ReplicaStore(applyConflictPath, "alice"))
{
    server.Create("alice", Guid.NewGuid(), applyConflictItem, ["old"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(applyConflictItem, 1, false, ["old"], null));
    replica.Edit(applyConflictItem, ["local"]);
    var pending = replica.PrepareTagWriteV2(applyConflictItem)!;
    replica.Edit(applyConflictItem, ["later", "local"]);
    server.UpdateTagsV2("alice", Guid.NewGuid(), applyConflictItem, 1, ["remote"]);
    var answer = server.UpdateTagsDurableV2("alice", pending.Id, applyConflictItem, 1, ["old"], ["local"]);
    replica.RecordTagWriteReceiptV2(new(answer.OperationId, answer.ItemId, answer.BaseRevision, answer.Status,
        answer.Revision, answer.Base, answer.Local, answer.Remote, answer.Value));
    Check(replica.ApplyTagWriteReceiptV2(pending.Id) == "conflict", "Conflict not applied.");
    Check(replica.Conflicts().Single().Local.Contains("later"), "Conflict lost later edit.");
    Reject<InvalidOperationException>(() => replica.Resolve(pending.Id, ["chosen"]));
    Check(!replica.TryResolve(pending.Id, ["stale"], ["chosen"]), "Stale local display resolved V2 conflict.");
    var beforeEdit = replica.InspectTagReconciliationV2(applyConflictItem);
    replica.Edit(applyConflictItem, ["latest", "local"]);
    Check(!replica.CaptureTagReconciliationV2(Guid.NewGuid(), beforeEdit), "Stale local checkpoint was captured.");
    var beforeNewRemote = replica.InspectTagReconciliationV2(applyConflictItem);
    server.UpdateTagsV2("alice", Guid.NewGuid(), applyConflictItem, 2, ["remote", "new"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(applyConflictItem, 3, false, ["new", "remote"], null));
    Check(!replica.CaptureTagReconciliationV2(Guid.NewGuid(), beforeNewRemote), "Stale remote checkpoint was captured.");
    conflictCheckpoint = replica.InspectTagReconciliationV2(applyConflictItem);
    Check(conflictCheckpoint.Observed?.Revision == 3 && conflictCheckpoint.Conflicts.Single().Resolved == false &&
        conflictCheckpoint.Item.DesiredTags.Contains("latest"), "Ambiguous conflict evidence was lost.");
    Check(replica.CaptureTagReconciliationV2(conflictCheckpointId, conflictCheckpoint), "Conflict checkpoint failed.");
    Check(replica.CaptureTagReconciliationV2(conflictCheckpointId, conflictCheckpoint), "Checkpoint retry failed.");
    Reject<InvalidOperationException>(() => replica.CaptureTagReconciliationV2(conflictCheckpointId, beforeNewRemote));
    Reject<InvalidOperationException>(() => replica.TryResolve(pending.Id, ["latest", "local"], ["chosen"]));
    Check(replica.Conflicts().Single().Resolved == false, "Stale conflict resolved.");
}
using (var reopened = new ReplicaStore(applyConflictPath, "alice"))
{
    var evidence = reopened.ReadTagReconciliationV2(conflictCheckpointId)!;
    Check(evidence.Observed?.Revision == 3 && evidence.Item.DesiredTags.Contains("latest") &&
        evidence.Conflicts.Single().Resolved == false, "Conflict evidence did not survive restart.");
    Check(reopened.CaptureTagReconciliationV2(conflictCheckpointId, conflictCheckpoint), "Restart checkpoint retry failed.");
}
var tombstoneCheckpointId = Guid.NewGuid();
using (var replica = new ReplicaStore(latePath, "alice"))
{
    var op = replica.PrepareTagWriteV2(lateItem)!;
    Check(replica.ApplyTagWriteReceiptV2(op.Id) == "blocked" && replica.PrepareTagWriteV2(lateItem) == op,
        "Late live receipt removed pending or resurrected tombstone.");
    var evidence = replica.InspectTagReconciliationV2(lateItem);
    Check(evidence.TombstoneRevision is not null && evidence.Pending == op && evidence.Receipts.Single().OperationId == op.Id,
        "Tombstone checkpoint omitted blocked evidence.");
    Check(replica.CaptureTagReconciliationV2(tombstoneCheckpointId, evidence), "Tombstone checkpoint failed.");
    Check(replica.PrepareTagWriteV2(lateItem) == op, "Checkpoint removed pending.");
}
using (var replica = new ReplicaStore(latePath, "alice"))
{
    var evidence = replica.ReadTagReconciliationV2(tombstoneCheckpointId)!;
    Check(evidence.TombstoneRevision is not null && evidence.Pending is not null && evidence.Receipts.Length == 1,
        "Tombstone checkpoint did not survive restart.");
}
var checkpointTombstoneItem = Guid.NewGuid();
using (var replica = new ReplicaStore(Path.Combine(directory, "checkpoint-tombstone.sqlite"), "alice"))
{
    await Snapshot(replica, new ReplicaSnapshotEntryV2(checkpointTombstoneItem, 1, false, ["base"], null));
    replica.Edit(checkpointTombstoneItem, ["local"]);
    var pending = replica.PrepareTagWriteV2(checkpointTombstoneItem)!;
    var live = replica.InspectTagReconciliationV2(checkpointTombstoneItem);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(checkpointTombstoneItem, 2, true, null, null));
    Check(!replica.CaptureTagReconciliationV2(Guid.NewGuid(), live), "Pre-tombstone checkpoint passed CAS.");
    var deleted = replica.InspectTagReconciliationV2(checkpointTombstoneItem);
    Check(deleted.TombstoneRevision == 2 && deleted.Pending == pending &&
        replica.CaptureTagReconciliationV2(Guid.NewGuid(), deleted), "Tombstone evidence not captured.");
}
using (var replica = new ReplicaStore(deletedReceiptPath, "alice"))
{
    var op = replica.PrepareTagWriteV2(deletedReceiptItem)!;
    Check(replica.ApplyTagWriteReceiptV2(op.Id) == "deleted" && replica.ApplyTagWriteReceiptV2(op.Id) == "deleted",
        "Deleted receipt did not complete idempotently.");
    Check(replica.Read(deletedReceiptItem)!.DesiredTags.Contains("local") && replica.ReadTagWriteReceiptV2(op.Id) is not null,
        "Deleted completion lost edits or history.");
    Reject<InvalidOperationException>(() => replica.PrepareTagWriteV2(deletedReceiptItem));
}
var twinServerPath = Path.Combine(directory, "two-clients-server.sqlite");
var twinItem = Guid.NewGuid();
using (var server = new MemeApp.Library.Server.LibraryStore(twinServerPath))
using (var firstReplica = new ReplicaStore(Path.Combine(directory, "two-clients-a.sqlite"), "alice"))
using (var secondReplica = new ReplicaStore(Path.Combine(directory, "two-clients-b.sqlite"), "alice"))
{
    server.Create("alice", Guid.NewGuid(), twinItem, ["base"]);
    await Snapshot(firstReplica, new ReplicaSnapshotEntryV2(twinItem, 1, false, ["base"], null));
    await Snapshot(secondReplica, new ReplicaSnapshotEntryV2(twinItem, 1, false, ["base"], null));
    firstReplica.Edit(twinItem, ["a", "base"]);
    secondReplica.Edit(twinItem, ["b", "base"]);
    var firstOp = firstReplica.PrepareTagWriteV2(twinItem)!;
    var secondOp = secondReplica.PrepareTagWriteV2(twinItem)!;
    var firstAnswer = server.UpdateTagsDurableV2("alice", firstOp.Id, twinItem, 1, ["base"], ["a", "base"]);
    var secondAnswer = server.UpdateTagsDurableV2("alice", secondOp.Id, twinItem, 1, ["base"], ["b", "base"]);
    firstReplica.RecordTagWriteReceiptV2(new(firstAnswer.OperationId, firstAnswer.ItemId, firstAnswer.BaseRevision,
        firstAnswer.Status, firstAnswer.Revision, firstAnswer.Base, firstAnswer.Local, firstAnswer.Remote, firstAnswer.Value));
    secondReplica.RecordTagWriteReceiptV2(new(secondAnswer.OperationId, secondAnswer.ItemId, secondAnswer.BaseRevision,
        secondAnswer.Status, secondAnswer.Revision, secondAnswer.Base, secondAnswer.Local, secondAnswer.Remote, secondAnswer.Value));
    await Snapshot(firstReplica, new ReplicaSnapshotEntryV2(twinItem, secondAnswer.Revision, false, secondAnswer.Value, null));
    Check(firstReplica.ApplyTagWriteReceiptV2(firstOp.Id) == "blocked" &&
        firstReplica.PrepareTagWriteV2(twinItem) == firstOp &&
        firstReplica.ObservedRemoteV2(twinItem)!.Revision == secondAnswer.Revision,
        "Newer live observation was rolled back or pending discarded.");
    Check(secondReplica.ApplyTagWriteReceiptV2(secondOp.Id) == "applied" &&
        secondReplica.Read(twinItem)!.DesiredTags.ToHashSet().SetEquals(["a", "b", "base"]),
        "Second replica lost merged edits.");
}
var editRaceItem = Guid.NewGuid();
var editRacePath = Path.Combine(directory, "edit-race.sqlite");
var editRaceServerPath = Path.Combine(directory, "edit-race-server.sqlite");
OfflineOperation editRaceOp;
using (var server = new MemeApp.Library.Server.LibraryStore(editRaceServerPath))
using (var setup = new ReplicaStore(editRacePath, "alice"))
{
    server.Create("alice", Guid.NewGuid(), editRaceItem, ["base"]);
    await Snapshot(setup, new ReplicaSnapshotEntryV2(editRaceItem, 1, false, ["base"], null));
    setup.Edit(editRaceItem, ["base", "sent"]);
    editRaceOp = setup.PrepareTagWriteV2(editRaceItem)!;
    var answer = server.UpdateTagsDurableV2("alice", editRaceOp.Id, editRaceItem, 1, ["base"], ["base", "sent"]);
    setup.RecordTagWriteReceiptV2(new(answer.OperationId, answer.ItemId, answer.BaseRevision, answer.Status,
        answer.Revision, answer.Base, answer.Local, answer.Remote, answer.Value));
}
using (var writer = new ReplicaStore(editRacePath, "alice"))
using (var completer = new ReplicaStore(editRacePath, "alice"))
using (var start = new ManualResetEventSlim())
{
    var edit = Task.Run(() => { start.Wait(); writer.Edit(editRaceItem, ["base", "later", "sent"]); });
    var complete = Task.Run(() => { start.Wait(); return completer.ApplyTagWriteReceiptV2(editRaceOp.Id); });
    start.Set();
    await Task.WhenAll(edit, complete);
    Check(complete.Result == "applied" && writer.Read(editRaceItem)!.DesiredTags.Contains("later"),
        "Concurrent edit was lost.");
}
var identityItem = Guid.NewGuid();
var identityAPath = Path.Combine(directory, "identity-a.sqlite");
var identityBPath = Path.Combine(directory, "identity-b.sqlite");
var identityCPath = Path.Combine(directory, "identity-c.sqlite");
Guid identityA;
var sharedCheckpointId = Guid.NewGuid();
using (var a = new ReplicaStore(identityAPath, "alice"))
using (var b = new ReplicaStore(identityBPath, "alice"))
using (var c = new ReplicaStore(identityCPath, "bob"))
{
    await Snapshot(a, new ReplicaSnapshotEntryV2(identityItem, 1, false, ["base"], null));
    await Snapshot(b, new ReplicaSnapshotEntryV2(identityItem, 1, false, ["base"], null));
    await Snapshot(c, new ReplicaSnapshotEntryV2(identityItem, 1, false, ["base"], null));
    a.Edit(identityItem, ["local"]);
    b.Edit(identityItem, ["local"]);
    c.Edit(identityItem, ["local"]);
    var snapA = a.InspectTagReconciliationV2(identityItem);
    var snapB = b.InspectTagReconciliationV2(identityItem);
    var snapC = c.InspectTagReconciliationV2(identityItem);
    identityA = snapA.ReplicaId;
    Check(identityA != Guid.Empty && snapA.ReplicaId != snapB.ReplicaId && snapA.ReplicaId != snapC.ReplicaId &&
        snapA.AccountId == "alice" && snapC.AccountId == "bob" &&
        snapA.Item.DesiredTags.SequenceEqual(snapB.Item.DesiredTags) &&
        snapA.Item.DesiredTags.SequenceEqual(snapC.Item.DesiredTags), "Replica identity setup incorrect.");
    Check(a.CaptureTagReconciliationV2(sharedCheckpointId, snapA), "Original checkpoint failed.");
    Reject<InvalidOperationException>(() => b.CaptureTagReconciliationV2(sharedCheckpointId, snapA));
    Reject<InvalidOperationException>(() => c.CaptureTagReconciliationV2(sharedCheckpointId, snapA));
    Reject<InvalidOperationException>(() => a.CaptureTagReconciliationV2(Guid.NewGuid(), snapA with { AccountId = "bob" }));
    Check(b.ReadTagReconciliationV2(sharedCheckpointId) is null && c.ReadTagReconciliationV2(sharedCheckpointId) is null,
        "Cross-replica replay wrote evidence.");
    a.Edit(identityItem, ["newer"]);
    Check(a.CaptureTagReconciliationV2(sharedCheckpointId, snapA) &&
        !a.CaptureTagReconciliationV2(Guid.NewGuid(), snapA) &&
        a.Read(identityItem)!.DesiredTags.Contains("newer"),
        "Duplicate evidence was confused with current freshness.");
}
using (var reopened = new ReplicaStore(identityAPath, "alice"))
    Check(reopened.ReplicaId == identityA && reopened.ReadTagReconciliationV2(sharedCheckpointId)!.ReplicaId == identityA,
        "Replica identity changed on restart.");
var legacyIdentityPath = Path.Combine(directory, "legacy-identity.sqlite");
var legacyIdentityItem = Guid.NewGuid();
var oldCheckpointId = Guid.NewGuid();
using (var replica = new ReplicaStore(legacyIdentityPath, "alice"))
{
    await Snapshot(replica, new ReplicaSnapshotEntryV2(legacyIdentityItem, 1, false, ["base"], null));
    Check(replica.CaptureTagReconciliationV2(oldCheckpointId, replica.InspectTagReconciliationV2(legacyIdentityItem)),
        "Legacy checkpoint setup failed.");
}
// Recreate the pre-identity schema in an isolated synthetic database.
using (var db = new SqliteConnection($"Data Source={legacyIdentityPath};Pooling=False"))
{
    db.Open();
    using var command = db.CreateCommand();
    command.CommandText = """
        UPDATE ReplicaTagReconciliationCheckpointsV2
          SET Snapshot = json_remove(Snapshot, '$.AccountId', '$.ReplicaId');
        DROP TABLE ReplicaIdentityV2;
        """;
    command.ExecuteNonQuery();
}
Guid migratedIdentity;
using (var migrated = new ReplicaStore(legacyIdentityPath, "alice"))
{
    migratedIdentity = migrated.ReplicaId;
    var legacyEvidence = migrated.ReadTagReconciliationV2(oldCheckpointId)!;
    Check(migratedIdentity != Guid.Empty && legacyEvidence.ReplicaId == Guid.Empty,
        "Migration rewrote or incorrectly bound legacy evidence.");
    Reject<InvalidOperationException>(() => migrated.CaptureTagReconciliationV2(oldCheckpointId, legacyEvidence));
    Check(migrated.Read(legacyIdentityItem)!.ServerTags.Contains("base"), "Identity migration lost item.");
}
using (var reopened = new ReplicaStore(legacyIdentityPath, "alice"))
    Check(reopened.ReplicaId == migratedIdentity, "Migrated replica identity was not durable.");
var unversionedPath = Path.Combine(directory, "identity-unversioned.sqlite");
var unversionedItem = Guid.NewGuid();
var unversionedCheckpoint = Guid.NewGuid();
Guid unversionedReplicaId;
using (var replica = new ReplicaStore(unversionedPath, "alice"))
{
    await Snapshot(replica, new ReplicaSnapshotEntryV2(unversionedItem, 1, false, ["base"], null));
    unversionedReplicaId = replica.ReplicaId;
    Check(replica.CaptureTagReconciliationV2(unversionedCheckpoint, replica.InspectTagReconciliationV2(unversionedItem)),
        "Unversioned checkpoint setup failed.");
}
// Synthetic checkpoint from the identity-bearing, pre-Version format.
using (var db = new SqliteConnection($"Data Source={unversionedPath};Pooling=False"))
{
    db.Open();
    using var command = db.CreateCommand();
    command.CommandText = "UPDATE ReplicaTagReconciliationCheckpointsV2 SET Snapshot=json_remove(Snapshot, '$.Version') WHERE CheckpointId=$id";
    command.Parameters.AddWithValue("$id", unversionedCheckpoint.ToString("D"));
    command.ExecuteNonQuery();
}
using (var replica = new ReplicaStore(unversionedPath, "alice"))
{
    var old = replica.ReadTagReconciliationV2(unversionedCheckpoint)!;
    Check(old.Version == 0 && old.ReplicaId == unversionedReplicaId && old.AccountId == "alice",
        "Old checkpoint identity or default version changed.");
    Check(replica.CaptureTagReconciliationV2(unversionedCheckpoint, old), "Old checkpoint retry failed after restart.");
    Reject<InvalidOperationException>(() => replica.CaptureTagReconciliationV2(unversionedCheckpoint,
        old with { Item = old.Item with { DesiredTags = ["different"] } }));
    Reject<InvalidOperationException>(() => replica.CaptureTagReconciliationV2(unversionedCheckpoint, old with { Version = 1 }));
    Reject<InvalidOperationException>(() => replica.StageManualTagDecisionV2(Guid.NewGuid(), unversionedCheckpoint, ["chosen"]));
}
using (var replica = new ReplicaStore(unversionedPath, "alice"))
    Check(replica.CaptureTagReconciliationV2(unversionedCheckpoint, replica.ReadTagReconciliationV2(unversionedCheckpoint)!),
        "Old checkpoint retry failed on a second restart.");
Console.WriteLine("V2 checkpoint identity smoke passed.");

var manualServerPath = Path.Combine(directory, "manual-server.sqlite");
var manualPath = Path.Combine(directory, "manual-replica.sqlite");
var manualItem = Guid.NewGuid();
Guid finalDecision;
Guid finalCheckpoint;
OfflineOperation manualOperation;
using (var server = new MemeApp.Library.Server.LibraryStore(manualServerPath))
using (var replica = new ReplicaStore(manualPath, "alice"))
{
    server.Create("alice", Guid.NewGuid(), manualItem, ["base"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(manualItem, 1, false, ["base"], null));
    replica.Edit(manualItem, ["base", "local"]);
    manualOperation = replica.PrepareTagWriteV2(manualItem)!;
    var answer = server.UpdateTagsDurableV2("alice", manualOperation.Id, manualItem, 1, ["base"], ["base", "local"]);
    replica.RecordTagWriteReceiptV2(new(answer.OperationId, answer.ItemId, answer.BaseRevision, answer.Status,
        answer.Revision, answer.Base, answer.Local, answer.Remote, answer.Value));
    server.UpdateTagsV2("alice", Guid.NewGuid(), manualItem, 2, ["base", "local", "remote"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(manualItem, 3, false, ["base", "local", "remote"], null));
    Check(replica.ApplyTagWriteReceiptV2(manualOperation.Id) == "blocked", "Manual setup was not blocked.");
    var original = replica.InspectTagReconciliationV2(manualItem);
    var oldCheckpoint = Guid.NewGuid();
    Check(replica.CaptureTagReconciliationV2(oldCheckpoint, original), "Manual checkpoint failed.");
    replica.Edit(manualItem, ["temporary"]);
    replica.Edit(manualItem, ["base", "local"]); // ABA: values restored, version must differ.
    Check(!replica.StageManualTagDecisionV2(Guid.NewGuid(), oldCheckpoint, ["base", "local", "remote"]),
        "ABA checkpoint accepted for a new decision.");
    var current = replica.InspectTagReconciliationV2(manualItem);
    var checkpoint = Guid.NewGuid();
    Check(replica.CaptureTagReconciliationV2(checkpoint, current), "Fresh manual checkpoint failed.");
    var decision = Guid.NewGuid();
    Check(replica.StageManualTagDecisionV2(decision, checkpoint, ["base", "local", "remote"]), "Manual staging failed.");
    Check(replica.StageManualTagDecisionV2(decision, checkpoint, ["base", "local", "remote"]), "Staging retry failed.");
    Reject<InvalidOperationException>(() => replica.StageManualTagDecisionV2(decision, checkpoint, ["different"]));
    replica.Edit(manualItem, ["base", "late", "local"]);
    Check(!replica.ApplyManualTagDecisionV2(decision) && replica.Read(manualItem)!.DesiredTags.Contains("late"),
        "Stale decision lost a later local edit.");
    finalCheckpoint = Guid.NewGuid();
    var finalSnapshot = replica.InspectTagReconciliationV2(manualItem);
    Check(replica.CaptureTagReconciliationV2(finalCheckpoint, finalSnapshot), "Final manual checkpoint failed.");
    finalDecision = Guid.NewGuid();
    Check(replica.StageManualTagDecisionV2(finalDecision, finalCheckpoint, ["base", "late", "local", "remote"]),
        "Final decision staging failed.");
}
using (var replica = new ReplicaStore(manualPath, "alice"))
{
    Check(replica.ReadManualTagDecisionV2(finalDecision) is not null, "Manual decision did not survive restart.");
    Check(replica.ApplyManualTagDecisionV2(finalDecision) && replica.ApplyManualTagDecisionV2(finalDecision),
        "Manual application or retry failed.");
    var manualItemState = replica.Read(manualItem)!;
    Check(manualItemState.ServerRevision == 3 && manualItemState.ServerTags.ToHashSet().SetEquals(["base", "local", "remote"]) &&
        manualItemState.DesiredTags.ToHashSet().SetEquals(["base", "late", "local", "remote"]),
        "Manual choice applied incorrect state.");
    var retained = replica.InspectTagReconciliationV2(manualItem);
    Check(retained.Pending == manualOperation && retained.Receipts.Any(x => x.OperationId == manualOperation.Id) &&
        replica.ReadTagReconciliationV2(finalCheckpoint)!.Item.DesiredTags.Contains("late"),
        "Manual application discarded evidence or pending.");
    Reject<InvalidOperationException>(() => replica.PrepareTagWriteV2(manualItem));
    Check(replica.ApplyTagWriteReceiptV2(manualOperation.Id) == "blocked", "Old receipt could overwrite manual choice.");
    replica.Edit(manualItem, ["after"]);
    Check(replica.ApplyManualTagDecisionV2(finalDecision) && replica.Read(manualItem)!.DesiredTags.Contains("after"),
        "Duplicate manual application overwrote newer work.");
}
using (var replica = new ReplicaStore(latePath, "alice"))
{
    var tomb = replica.InspectTagReconciliationV2(lateItem);
    var checkpoint = Guid.NewGuid();
    Check(replica.CaptureTagReconciliationV2(checkpoint, tomb), "Tombstone decision setup failed.");
    Reject<InvalidOperationException>(() => replica.StageManualTagDecisionV2(Guid.NewGuid(), checkpoint, ["restore"]));
    Check(replica.PrepareTagWriteV2(lateItem) == tomb.Pending, "Tombstone decision changed pending.");
}
using (var other = new ReplicaStore(identityCPath, "bob"))
{
    Reject<InvalidOperationException>(() => other.StageManualTagDecisionV2(Guid.NewGuid(), finalCheckpoint, ["local"]));
    Reject<InvalidOperationException>(() => other.ApplyManualTagDecisionV2(finalDecision));
}
var manualRacePath = Path.Combine(directory, "manual-race.sqlite");
var manualRaceServer = Path.Combine(directory, "manual-race-server.sqlite");
var manualRaceItem = Guid.NewGuid();
var manualRaceDecision = Guid.NewGuid();
using (var server = new MemeApp.Library.Server.LibraryStore(manualRaceServer))
using (var replica = new ReplicaStore(manualRacePath, "alice"))
{
    server.Create("alice", Guid.NewGuid(), manualRaceItem, ["base"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(manualRaceItem, 1, false, ["base"], null));
    replica.Edit(manualRaceItem, ["base", "local"]);
    var pending = replica.PrepareTagWriteV2(manualRaceItem)!;
    var answer = server.UpdateTagsDurableV2("alice", pending.Id, manualRaceItem, 1, ["base"], ["base", "local"]);
    replica.RecordTagWriteReceiptV2(new(answer.OperationId, answer.ItemId, answer.BaseRevision, answer.Status,
        answer.Revision, answer.Base, answer.Local, answer.Remote, answer.Value));
    server.UpdateTagsV2("alice", Guid.NewGuid(), manualRaceItem, 2, ["base", "local", "remote"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(manualRaceItem, 3, false, ["base", "local", "remote"], null));
    var checkpoint = Guid.NewGuid();
    Check(replica.CaptureTagReconciliationV2(checkpoint, replica.InspectTagReconciliationV2(manualRaceItem)) &&
        replica.StageManualTagDecisionV2(manualRaceDecision, checkpoint, ["base", "local", "remote"]),
        "Manual race setup failed.");
}
using (var editor = new ReplicaStore(manualRacePath, "alice"))
using (var applier = new ReplicaStore(manualRacePath, "alice"))
using (var start = new ManualResetEventSlim())
{
    var edit = Task.Run(() => { start.Wait(); editor.Edit(manualRaceItem, ["base", "late", "local"]); });
    var apply = Task.Run(() => { start.Wait(); return applier.ApplyManualTagDecisionV2(manualRaceDecision); });
    start.Set();
    await Task.WhenAll(edit, apply);
    Check(editor.Read(manualRaceItem)!.DesiredTags.Contains("late"), "Manual decision race discarded edit.");
    if (!apply.Result)
        Check(editor.Read(manualRaceItem)!.ServerRevision == 1, "Failed decision partially changed base.");
}
var tombstoneRaceItem = Guid.NewGuid();
using (var server = new MemeApp.Library.Server.LibraryStore(Path.Combine(directory, "manual-tombstone-server.sqlite")))
using (var replica = new ReplicaStore(Path.Combine(directory, "manual-tombstone.sqlite"), "alice"))
{
    server.Create("alice", Guid.NewGuid(), tombstoneRaceItem, ["base"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(tombstoneRaceItem, 1, false, ["base"], null));
    replica.Edit(tombstoneRaceItem, ["base", "local"]);
    var pending = replica.PrepareTagWriteV2(tombstoneRaceItem)!;
    var answer = server.UpdateTagsDurableV2("alice", pending.Id, tombstoneRaceItem, 1, ["base"], ["base", "local"]);
    replica.RecordTagWriteReceiptV2(new(answer.OperationId, answer.ItemId, answer.BaseRevision, answer.Status,
        answer.Revision, answer.Base, answer.Local, answer.Remote, answer.Value));
    server.UpdateTagsV2("alice", Guid.NewGuid(), tombstoneRaceItem, 2, ["base", "local", "remote"]);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(tombstoneRaceItem, 3, false, ["base", "local", "remote"], null));
    var checkpoint = Guid.NewGuid();
    var decision = Guid.NewGuid();
    Check(replica.CaptureTagReconciliationV2(checkpoint, replica.InspectTagReconciliationV2(tombstoneRaceItem)) &&
        replica.StageManualTagDecisionV2(decision, checkpoint, ["base", "local", "remote"]), "Tombstone race setup failed.");
    server.DeleteV2("alice", Guid.NewGuid(), tombstoneRaceItem, 3);
    await Snapshot(replica, new ReplicaSnapshotEntryV2(tombstoneRaceItem, 4, true, null, null));
    Check(!replica.ApplyManualTagDecisionV2(decision) && replica.PrepareTagWriteV2(tombstoneRaceItem) == pending &&
        replica.Read(tombstoneRaceItem)!.DesiredTags.Contains("local"),
        "Tombstone after staging lost pending, edits, or was resurrected.");
}
Console.WriteLine("V2 staged manual reconciliation smoke passed.");
Console.WriteLine("V2 receipt application smoke passed.");

sealed class FakeStore : ITagWriteStoreV2
{
    public string AccountId => "alice";
    public int Recorded { get; private set; }
    private readonly OfflineOperation _operation = new(Guid.NewGuid(), Guid.NewGuid(), 1, "[\"base\"]", "[\"local\"]");
    public OfflineOperation Operation => _operation;
    public Task<IDisposable> AcquireWriteLease(CancellationToken cancellationToken) => Task.FromResult<IDisposable>(new Lease());
    public IReadOnlyList<Guid> Candidates() => [_operation.ItemId];
    public OfflineOperation? Prepare(Guid itemId) => _operation;
    public void RecordResult(OfflineOperation operation, TagWriteResultV2 result) => Recorded++;
    private sealed class Lease : IDisposable { public void Dispose() { } }
}
sealed class FakeTransport : ITagWriteTransportV2
{
    public string AccountId { get; set; } = "alice";
    public TagWriteResultV2 Result { get; set; } = null!;
    public Task<TagWriteResultV2> UpdateTags(OfflineOperation operation, CancellationToken cancellationToken) => Task.FromResult(Result);
}
