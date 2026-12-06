using MemeApp.Library.Server;
using MemeApp.Sync;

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
var overflowItem = Guid.NewGuid();
var overflowOperation = Guid.NewGuid();
var remoteTags = Enumerable.Range(0, 60).Select(i => $"remote-{i:D2}").ToArray();
var localTags = Enumerable.Range(0, 60).Select(i => $"local-{i:D2}").ToArray();
var mediaPath = Path.Combine(Path.GetTempPath(), $"memeapp-media-server-{Guid.NewGuid():N}");
try
{
    using (var library = new LibraryStore(path))
    {
        library.Create("alice", createOperation, item, ["base"]);
        library.Create("alice", createOperation, item, ["base"]);
        library.Create("alice", Guid.NewGuid(), parallelItem, ["base"]);
        library.Create("alice", Guid.NewGuid(), deleteRenameItem, ["old"]);
        var emptyPage = library.ListPage("alice", "", 1);
        Check(emptyPage.Entries.Length == 0 && !emptyPage.HasMore && library.List("alice").Length == 3,
            "Metadata-only items must remain readable but not enter replica pages");
        var attach = Guid.NewGuid();
        var mediaInfo = new MediaInfo(new string('a', 64), "image/png", "test.png");
        library.AttachMedia("alice", attach, item, mediaInfo);
        var attachedPage = library.ListPage("alice", "", 1);
        Check(attachedPage.Version > emptyPage.Version && attachedPage.Entries.Length == 1
            && attachedPage.Entries[0].ItemId == item && attachedPage.Entries[0].Media is not null && !attachedPage.HasMore,
            "Attaching media did not publish item and change replica version");
        library.AttachMedia("alice", attach, item, mediaInfo);
        Check(library.ListPage("alice", "", 1).Version == attachedPage.Version, "Attach retry changed version");
        library.Create("alice", Guid.NewGuid(), overflowItem, []);
        library.UpdateTags("alice", Guid.NewGuid(), overflowItem, 1, remoteTags);
        var beforeOverflow = library.ListPage("alice", "", 1).Version;
        var overflow = library.UpdateTags("alice", overflowOperation, overflowItem, 1, localTags);
        Check(overflow.Status == "conflict" && overflow.Revision == 2 && overflow.Base.Length == 0
            && overflow.Local.SequenceEqual(localTags) && overflow.Remote.SequenceEqual(remoteTags)
            && library.ListPage("alice", "", 1).Version == beforeOverflow,
            "Oversized merge did not produce a non-mutating conflict");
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
        Check(first.Status == "applied" && first.Revision == 3, "First operation not applied");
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
        Check(library.Conflicts("alice").Length == 3, "Conflict history did not persist");
        var overflowReplay = library.UpdateTags("alice", overflowOperation, overflowItem, 1, localTags);
        Check(overflowReplay.Status == "conflict" && overflowReplay.Revision == 2
            && overflowReplay.Local.SequenceEqual(localTags) && overflowReplay.Remote.SequenceEqual(remoteTags),
            "Oversized merge conflict did not survive restart");
        var overflowResolution = library.UpdateTags("alice", Guid.NewGuid(), overflowItem, overflowReplay.Revision, localTags);
        Check(overflowResolution.Status == "applied" && overflowResolution.Value.SequenceEqual(localTags),
            "Oversized merge conflict could not be resolved");
        Check(library.UpdateTags("alice", overflowOperation, overflowItem, 1, localTags).Status == "conflict",
            "Resolution changed the original operation acknowledgement");
        var replay = library.UpdateTags("alice", operation, item, 1, ["base", "a"]);
        Check(replay.Revision == 3, "Acknowledgement did not survive reopen");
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
