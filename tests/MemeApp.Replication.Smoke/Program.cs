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
    Console.WriteLine("PASS: two offline journals, server merge, conflict preservation and resolution");
}
finally
{
    Directory.Delete(directory, recursive: true);
}
