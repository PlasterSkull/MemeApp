using MemeApp.Library.Server;

static void Check(bool value, string message)
{
    if (!value)
        throw new Exception(message);
}

var path = Path.Combine(Path.GetTempPath(), $"memeapp-library-{Guid.NewGuid():N}.sqlite");
var item = Guid.NewGuid();
var conflictItem = Guid.NewGuid();
var operation = Guid.NewGuid();
var createOperation = Guid.NewGuid();
var parallelItem = Guid.NewGuid();
var deleteRenameItem = Guid.NewGuid();
var mediaPath = Path.Combine(Path.GetTempPath(), $"memeapp-media-server-{Guid.NewGuid():N}");
try
{
    using (var library = new LibraryStore(path))
    {
        library.Create("alice", createOperation, item, ["base"]);
        library.Create("alice", createOperation, item, ["base"]);
        library.Create("alice", Guid.NewGuid(), parallelItem, ["base"]);
        library.Create("alice", Guid.NewGuid(), deleteRenameItem, ["old"]);
        library.UpdateTags("alice", Guid.NewGuid(), deleteRenameItem, 1, ["renamed"]);
        var deletion = library.UpdateTags("alice", Guid.NewGuid(), deleteRenameItem, 1, []);
        Check(deletion.Status == "conflict" && deletion.Local.Length == 0 && deletion.Remote.SequenceEqual(["renamed"]),
            "Deletion versus rename lost a version");
        Check(library.Read("bob", item) is null, "Another owner can read item");
        try
        {
            library.UpdateTags("bob", Guid.NewGuid(), item, 1, ["stolen"]);
            throw new Exception("Another owner can edit item");
        }
        catch (KeyNotFoundException) { }
        var first = library.UpdateTags("alice", operation, item, 1, ["base", "a"]);
        Check(first.Status == "applied" && first.Revision == 2, "First operation not applied");
        var second = library.UpdateTags("alice", Guid.NewGuid(), item, 1, ["base", "b"]);
        Check(second.Value.SequenceEqual(["a", "b", "base"]), "Independent changes not merged");
        var retry = library.UpdateTags("alice", operation, item, 1, ["base", "a"]);
        Check(retry.Revision == first.Revision && library.Read("alice", item)!.Value.Revision == second.Revision,
            "Retry applied the operation twice");
        try
        {
            library.UpdateTags("alice", operation, item, 1, ["different"]);
            throw new Exception("Operation id reused for different content");
        }
        catch (InvalidOperationException) { }
        library.Create("alice", Guid.NewGuid(), conflictItem, ["old"]);
        library.UpdateTags("alice", Guid.NewGuid(), conflictItem, 1, ["rename-a"]);
        var conflictingOperation = Guid.NewGuid();
        var conflict = library.UpdateTags("alice", conflictingOperation, conflictItem, 1, ["rename-b"]);
        Check(conflict.Status == "conflict" && conflict.Base.SequenceEqual(["old"])
            && conflict.Local.SequenceEqual(["rename-b"]) && conflict.Remote.SequenceEqual(["rename-a"]),
            "Rename conflict lost versions");
        Check(library.Conflicts("alice").Single(x => x.ItemId == conflictItem) is var stored && stored.OperationId == conflictingOperation
            && stored.ItemId == conflictItem && library.Conflicts("bob").Length == 0,
            "Conflict history leaks across owners");
        Check(library.Read("alice", conflictItem)!.Value.Tags.SequenceEqual(["rename-a"]), "Conflict overwrote current tags");
        var replay = library.UpdateTags("alice", conflictingOperation, conflictItem, 1, ["rename-b"]);
        Check(replay.Status == "conflict" && replay.Remote.SequenceEqual(["rename-a"]), "Conflict was not durable");
        var resolution = library.UpdateTags("alice", Guid.NewGuid(), conflictItem, conflict.Revision, ["chosen"]);
        Check(resolution.Status == "applied" && resolution.Value.SequenceEqual(["chosen"]), "Resolution not applied");
    }
    using (var library = new LibraryStore(path))
    {
        Check(library.Read("alice", item)!.Value.Tags.SequenceEqual(["a", "b", "base"]), "Item did not persist");
        Check(library.Read("alice", conflictItem)!.Value.Tags.SequenceEqual(["chosen"]), "Resolution did not persist");
        Check(library.Conflicts("alice").Length == 2, "Conflict history did not persist");
        var replay = library.UpdateTags("alice", operation, item, 1, ["base", "a"]);
        Check(replay.Revision == 2, "Acknowledgement did not survive reopen");
        library.Create("alice", createOperation, item, ["base"]);
        Check(library.Read("bob", item) is null, "Owner isolation failed after reopen");
    }
    await Task.WhenAll(
        Task.Run(() => { using var store = new LibraryStore(path); store.UpdateTags("alice", Guid.NewGuid(), parallelItem, 1, ["base", "a"]); }),
        Task.Run(() => { using var store = new LibraryStore(path); store.UpdateTags("alice", Guid.NewGuid(), parallelItem, 1, ["base", "b"]); }));
    using (var library = new LibraryStore(path))
        Check(library.Read("alice", parallelItem)!.Value.Tags.SequenceEqual(["a", "b", "base"]), "Parallel updates lost changes");
    var uploadId = Guid.NewGuid();
    var uploadBytes = Enumerable.Range(0, 1000).Select(i => (byte)(i % 251)).ToArray();
    var media = new ChunkedMediaStore(mediaPath, 2000);
    await media.Append("alice", uploadId, 0, uploadBytes[..500]);
    // Re-create the service to simulate restarting between chunks.
    media = new ChunkedMediaStore(mediaPath, 2000);
    Check(await media.Append("alice", uploadId, 400, uploadBytes[400..]) == 1000, "Partial overlap retry failed");
    var mediaId = await media.Finish("alice", uploadId);
    media = new ChunkedMediaStore(mediaPath, 2000);
    Check(await media.Finish("alice", uploadId) == mediaId, "Completed upload did not survive restart");
    Check((await media.Read("alice", mediaId, 0, 1000)).SequenceEqual(uploadBytes), "Media did not survive restart");
    Console.WriteLine("PASS: owner-scoped storage, merges, conflicts, resolution, idempotency and restart");
}
finally
{
    if (File.Exists(path))
        File.Delete(path);
    if (Directory.Exists(mediaPath))
        Directory.Delete(mediaPath, recursive: true);
}
