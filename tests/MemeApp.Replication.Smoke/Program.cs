using System.Text.Json;
using MemeApp.Library.Server;
using MemeApp.Sync;

static void Check(bool value, string message)
{
    if (!value)
        throw new Exception(message);
}
static string Encode(params string[] values) => JsonSerializer.Serialize(values);
static string[] Decode(string value) => JsonSerializer.Deserialize<string[]>(value)!;
static void Push(LibraryStore server, OfflineOutbox box)
{
    foreach (var op in box.Pending())
    {
        var result = server.UpdateTags("test-owner", op.Id, op.ItemId, op.BaseRevision, Decode(op.LocalValue));
        if (result.Status == "conflict")
            box.RecordConflict(op.Id, result.Revision, JsonSerializer.Serialize(result.Remote));
        else
            box.Acknowledge(op.Id);
    }
}

var directory = Path.Combine(Path.GetTempPath(), $"memeapp-replication-{Guid.NewGuid():N}");
Directory.CreateDirectory(directory);
try
{
    var serverPath = Path.Combine(directory, "server.sqlite");
    var aPath = Path.Combine(directory, "a.sqlite");
    var bPath = Path.Combine(directory, "b.sqlite");
    var item = Guid.NewGuid();
    var rename = Guid.NewGuid();
    using (var server = new LibraryStore(serverPath))
    {
        server.Create("test-owner", Guid.NewGuid(), item, ["base"]);
        server.Create("test-owner", Guid.NewGuid(), rename, ["old"]);
    }
    // Both clients start at revision 1 and enqueue edits while the server is absent.
    using (var a = new OfflineOutbox(aPath, "server/test-owner"))
    using (var b = new OfflineOutbox(bPath, "server/test-owner"))
    {
        a.Enqueue(new(Guid.NewGuid(), item, 1, Encode("base"), Encode("base", "a")));
        b.Enqueue(new(Guid.NewGuid(), item, 1, Encode("base"), Encode("base", "b")));
        a.Enqueue(new(Guid.NewGuid(), rename, 1, Encode("old"), Encode("rename-a")));
        b.Enqueue(new(Guid.NewGuid(), rename, 1, Encode("old"), Encode("rename-b")));
    }
    using (var server = new LibraryStore(serverPath))
    using (var a = new OfflineOutbox(aPath, "server/test-owner"))
    using (var b = new OfflineOutbox(bPath, "server/test-owner"))
    {
        var lostResponse = a.Pending().First();
        server.UpdateTags("test-owner", lostResponse.Id, lostResponse.ItemId, lostResponse.BaseRevision, Decode(lostResponse.LocalValue));
        // Simulate a lost response: retry the exact operation without acknowledging it.
        Push(server, a);
        Push(server, b);
        Check(server.Read("test-owner", item)!.Value.Tags.SequenceEqual(["a", "b", "base"]), "Offline additions not merged");
        var conflict = b.Conflicts().Single();
        Check(Decode(conflict.BaseValue).SequenceEqual(["old"]) && Decode(conflict.LocalValue).SequenceEqual(["rename-b"])
            && Decode(conflict.RemoteValue).SequenceEqual(["rename-a"]), "Conflict versions lost");
        b.Resolve(conflict.OperationId, Guid.NewGuid(), Encode("chosen"));
        Push(server, b);
        Check(server.Read("test-owner", rename)!.Value.Tags.SequenceEqual(["chosen"]), "Chosen resolution not synced");
    }
    using (var b = new OfflineOutbox(bPath, "server/test-owner"))
        Check(b.Pending().Length == 0 && b.Conflicts().Single().ResolutionId.HasValue, "Client state did not survive restart");
    var replicaPath = Path.Combine(directory, "replica.sqlite");
    var replicaItem = Guid.NewGuid();
    Guid pendingId;
    using (var replica = new ReplicaStore(replicaPath, "server/test-owner"))
    {
        replica.Install(replicaItem, 1, ["base"]);
        replica.Edit(replicaItem, ["base", "a"]);
        var first = replica.Prepare(replicaItem)!;
        pendingId = first.Id;
        replica.Edit(replicaItem, ["base", "a", "later"]);
        Check(replica.Prepare(replicaItem)!.Id == first.Id, "In-flight edit mutated the operation");
        try
        {
            replica.Install(replicaItem, 2, ["other"]);
            throw new Exception("Snapshot overwrote local work");
        }
        catch (InvalidOperationException) { }
    }
    using (var replica = new ReplicaStore(replicaPath, "server/test-owner"))
    {
        Check(replica.Prepare(replicaItem)!.Id == pendingId, "Pending operation did not survive restart");
        replica.Applied(replicaItem, pendingId, 2, ["base", "a", "remote"]);
        var current = replica.Read(replicaItem)!;
        Check(current.DesiredTags.SequenceEqual(["a", "base", "later", "remote"]), "Edit during flight was lost");
        var next = replica.Prepare(replicaItem)!;
        Check(next.BaseRevision == 2 && next.Id != pendingId, "Later edit was not queued against the acknowledged revision");
        replica.Edit(replicaItem, ["a", "base", "later", "remote", "after-send"]);
        replica.Conflict(replicaItem, next.Id, 3, ["base", "server-change"]);
        Check(replica.Read(replicaItem)!.HasConflict, "Replica did not enter conflict state");
        var conflict = replica.Conflicts().Single();
        Check(conflict.Submitted.SequenceEqual(["a", "base", "later", "remote"])
            && conflict.Local.SequenceEqual(["a", "after-send", "base", "later", "remote"])
            && conflict.Remote.SequenceEqual(["base", "server-change"]), "Replica conflict lost data");
        var displayed = replica.Read(replicaItem)!.DesiredTags;
        replica.Edit(replicaItem, ["newer"]);
        Check(!replica.TryResolve(conflict.OperationId, displayed, ["chosen"]), "Stale resolution was accepted");
        var afterStale = replica.Read(replicaItem)!;
        var preserved = replica.Conflicts().Single();
        Check(afterStale.HasConflict && afterStale.ServerRevision == 2 && afterStale.DesiredTags.SequenceEqual(["newer"])
            && !preserved.Resolved && preserved.RemoteRevision == conflict.RemoteRevision
            && preserved.Base.SequenceEqual(conflict.Base) && preserved.Submitted.SequenceEqual(conflict.Submitted)
            && preserved.Local.SequenceEqual(conflict.Local) && preserved.Remote.SequenceEqual(conflict.Remote),
            "Stale resolution changed item or conflict versions");
        Check(replica.TryResolve(conflict.OperationId, afterStale.DesiredTags, ["chosen"]), "Current resolution was rejected");
        var resolved = replica.Conflicts().Single();
        Check(resolved.Resolved && resolved.Base.SequenceEqual(conflict.Base)
            && resolved.Submitted.SequenceEqual(conflict.Submitted) && resolved.Local.SequenceEqual(conflict.Local)
            && resolved.Remote.SequenceEqual(conflict.Remote), "Resolved conflict history was lost");
        var resolution = replica.Prepare(replicaItem)!;
        Check(resolution.BaseRevision == 3 && Decode(resolution.LocalValue).SequenceEqual(["chosen"]), "Replica resolution failed");
        replica.Conflict(replicaItem, resolution.Id, 4, ["other"]);
        var nextConflict = replica.Conflicts().Last();
        replica.Resolve(nextConflict.OperationId, ["legacy"]);
        Check(replica.Read(replicaItem)!.DesiredTags.SequenceEqual(["legacy"]), "Unconditional Resolve semantics changed");
    }
    Console.WriteLine("PASS: two offline journals, server merge, conflict preservation and resolution");
}
finally
{
    Directory.Delete(directory, recursive: true);
}
