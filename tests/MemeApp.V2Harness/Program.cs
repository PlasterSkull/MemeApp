using MemeApp.Library.Server;
using MemeApp.Sync;

// Isolated metadata-only exercise. Never touches application data or removes files.
var root = Path.Combine(Path.GetTempPath(), "MemeApp-V2Harness-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var serverPath = Path.Combine(root, "server.db");
var aPath = Path.Combine(root, "a.db");
var bPath = Path.Combine(root, "b.db");
const string owner = "owner-a";
const string other = "owner-b";
var lost = Guid.NewGuid();
var delayed = Guid.NewGuid();
var isolated = Guid.NewGuid();
ReplicaDeleteV2 pending;
ReplicaDeleteV2 conflictRequest;
DeletionResultV2 lostResponse;
DeletionResultV2 delayedResponse;

using (var server = new LibraryStore(serverPath))
using (var a = new ReplicaStore(aPath, owner))
using (var b = new ReplicaStore(bPath, owner))
{
    server.Create(owner, Guid.NewGuid(), lost, ["initial"]);
    server.Create(owner, Guid.NewGuid(), delayed, ["initial"]);
    server.Create(other, Guid.NewGuid(), lost, ["other-owner"]);
    server.Create(other, Guid.NewGuid(), isolated, ["private"]);
    await Pull(server, owner, a);
    await Pull(server, owner, b);
    Check(a.Read(isolated) is null && b.Read(isolated) is null, "owner snapshot isolation");
    Throws<InvalidOperationException>(() => new ReplicaStore(aPath, other).Dispose(), "replica owner isolation");

    pending = a.PrepareDeleteV2(lost);
    Check(a.PrepareDeleteV2(lost) == pending, "stable delete intent");
    a.Edit(lost, ["offline-edit"]);
    lostResponse = server.DeleteV2(owner, pending.OperationId, lost, pending.BaseRevision);
    Check(lostResponse.Status == "applied", "server applied lost response");
    // Drop the acknowledgement; restart with the intent still pending.
}

using (var server = new LibraryStore(serverPath))
using (var a = new ReplicaStore(aPath, owner))
using (var b = new ReplicaStore(bPath, owner))
{
    Check(a.PendingDeletesV2().Single() == pending, "pending intent survives restart");
    var retry = server.DeleteV2(owner, pending.OperationId, lost, pending.BaseRevision);
    Check(Same(lostResponse, retry), "lost response retry is durable and idempotent");
    Throws<InvalidOperationException>(() => server.DeleteV2(owner, pending.OperationId, delayed, pending.BaseRevision), "operation fingerprint");
    await Pull(server, owner, a, true);
    await Pull(server, owner, b, true);
    a.CompleteDeleteV2(Result(pending, retry));
    a.CompleteDeleteV2(Result(pending, retry));
    Throws<InvalidOperationException>(() => a.CompleteDeleteV2(Result(pending, retry with { Status = "conflict" })), "changed acknowledgement rejected");
    Check(a.TombstoneRevisionV2(lost) == retry.Revision && b.TombstoneRevisionV2(lost) == retry.Revision, "two clients converge on tombstone");
    Check(a.Read(lost)!.DesiredTags.SequenceEqual(["offline-edit"]), "offline edit survives tombstone and acknowledgement");
    Check(server.ListPageV2(other, "", 50).Entries.Single(x => x.ItemId == lost).Deleted == false, "owner deletion isolation");
    Throws<KeyNotFoundException>(() => server.DeleteV2(owner, Guid.NewGuid(), isolated, 1), "cross-owner delete denied");
    Throws<InvalidOperationException>(() => server.ListPage(owner, "", 1), "legacy server gate");
    Throws<InvalidOperationException>(() => a.Prepare(lost), "legacy replica gate");
    // Both clients had revision 1. Advance server before preparing a stale conflict.
}

// Separate owner avoids the deliberate V1 write gate after any V2 deletion.
var conflictServerPath = Path.Combine(root, "conflict-server.db");
var conflictAPath = Path.Combine(root, "conflict-a.db");
var conflictBPath = Path.Combine(root, "conflict-b.db");
using (var server = new LibraryStore(conflictServerPath))
using (var a = new ReplicaStore(conflictAPath, owner))
using (var b = new ReplicaStore(conflictBPath, owner))
{
    server.Create(owner, Guid.NewGuid(), delayed, ["initial"]);
    await Pull(server, owner, a);
    await Pull(server, owner, b);
    conflictRequest = a.PrepareDeleteV2(delayed);
    var update = server.UpdateTags(owner, Guid.NewGuid(), delayed, 1, ["remote-edit"]);
    Check(update.Status == "applied" && update.Revision == 2, "server edit");
    delayedResponse = server.DeleteV2(owner, conflictRequest.OperationId, delayed, conflictRequest.BaseRevision);
    Check(delayedResponse.Status == "conflict" && !delayedResponse.Deleted && delayedResponse.Revision == 2, "live conflict captured");
    await Pull(server, owner, b);
    var delete = b.PrepareDeleteV2(delayed);
    var deleted = server.DeleteV2(owner, delete.OperationId, delayed, delete.BaseRevision);
    Check(deleted.Status == "applied" && deleted.Revision == 3, "second client deletes newer revision");
    a.Edit(delayed, ["local-after-request"]);
    await Pull(server, owner, a, true);
    a.CompleteDeleteV2(Result(conflictRequest, delayedResponse));
    Check(a.TombstoneRevisionV2(delayed) == 3, "delayed live conflict cannot resurrect tombstone");
    Check(a.Read(delayed)!.DesiredTags.SequenceEqual(["local-after-request"]), "delayed conflict preserves offline edit");
}
using (var server = new LibraryStore(conflictServerPath))
using (var a = new ReplicaStore(conflictAPath, owner))
{
    Check(a.TombstoneRevisionV2(delayed) == 3, "tombstone survives restart");
    Check(a.DeleteResultsV2().Single().Status == "conflict", "conflict result survives restart");
    Check(Same(delayedResponse, server.DeleteV2(owner, conflictRequest.OperationId, delayed, conflictRequest.BaseRevision)), "conflict retry survives server restart");
    Check(a.Read(delayed)!.DesiredTags.SequenceEqual(["local-after-request"]), "offline edit survives restart");
}
Console.WriteLine($"PASS: V2 in-process harness. Isolated databases retained at {root}");

static async Task Pull(LibraryStore server, string owner, ReplicaStore replica, bool allowUnsyncedWork = false)
{
    var entries = new List<ReplicaSnapshotEntryV2>();
    var cursor = "";
    long? version = null;
    do
    {
        var page = server.ListPageV2(owner, cursor, 1);
        version ??= page.Version;
        Check(version == page.Version, "consistent paginated snapshot");
        entries.AddRange(page.Entries.Select(x => new ReplicaSnapshotEntryV2(x.ItemId, x.Revision, x.Deleted, x.Tags, null)));
        cursor = page.HasMore ? page.Next : "";
    } while (cursor != "");
    await replica.InstallSnapshotV2Async(entries.ToArray(), allowUnsyncedWork: allowUnsyncedWork);
}

static ReplicaDeleteResultV2 Result(ReplicaDeleteV2 request, DeletionResultV2 result) =>
    new(request.OperationId, request.ItemId, request.BaseRevision, result.Status, result.Revision, result.Deleted, result.Tags);

static bool Same(DeletionResultV2 a, DeletionResultV2 b) =>
    a.Status == b.Status && a.Revision == b.Revision && a.Deleted == b.Deleted && a.Tags.SequenceEqual(b.Tags);

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAIL: " + message);
}

static void Throws<T>(Action action, string message) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception("FAIL: " + message);
}
