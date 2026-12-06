using MemeApp.Library.Server;

static void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
}

static void Reject<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}");
}

var directory = Path.Combine(Path.GetTempPath(), "memeapp-media-v2", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
var path = Path.Combine(directory, "library.sqlite");
var media = new MediaInfo(new string('a', 64), "image/png", "image.png");
var deleted = Guid.NewGuid();
var created = Guid.NewGuid();
var attach = Guid.NewGuid();
var createOp = Guid.NewGuid();
var attachOp = Guid.NewGuid();
using (var store = new LibraryStore(path))
{
    store.Create("alice", Guid.NewGuid(), deleted, []);
    store.Create("alice", Guid.NewGuid(), attach, ["tag"]);
    var deletionOp = Guid.NewGuid();
    store.DeleteV2("alice", deletionOp, deleted, 1);
    Reject<InvalidOperationException>(() => store.CreateMediaItem("alice", Guid.NewGuid(), created, [], media));
    Reject<InvalidOperationException>(() => store.AttachMedia("alice", Guid.NewGuid(), attach, media));
    var before = store.ListPageV2("alice", "", 50).Version;
    store.CreateMediaItemV2("alice", createOp, created, ["x"], media);
    store.AttachMediaV2("alice", attachOp, attach, media);
    var page = store.ListPageV2("alice", "", 50);
    Check(page.Version == before + 2 && page.Entries.Single(x => x.ItemId == created).Revision == 1
        && page.Entries.Single(x => x.ItemId == attach).Revision == 2, "Media revisions/version incorrect.");
    Reject<InvalidOperationException>(() => store.CreateMediaItemV2("alice", deletionOp, Guid.NewGuid(), [], media));
    Reject<InvalidOperationException>(() => store.AttachMediaV2("alice", deletionOp, attach, media));
    Reject<InvalidOperationException>(() => store.DeleteV2("alice", createOp, created, 1));
    Reject<InvalidOperationException>(() => store.UpdateTagsV2("alice", attachOp, attach, 2, []));
    Reject<InvalidOperationException>(() => store.CreateMediaItemV2("alice", attachOp, Guid.NewGuid(), [], media));
    Reject<InvalidOperationException>(() => store.AttachMediaV2("alice", createOp, attach, media));
    Reject<InvalidOperationException>(() => store.CreateMediaItemV2("alice", Guid.NewGuid(), deleted, [], media));
    Reject<InvalidOperationException>(() => store.AttachMediaV2("alice", Guid.NewGuid(), deleted, media));
    Reject<KeyNotFoundException>(() => store.AttachMediaV2("alice", Guid.NewGuid(), Guid.NewGuid(), media));
    Reject<KeyNotFoundException>(() => store.AttachMediaV2("other", Guid.NewGuid(), attach, media));
    Check(store.ListPageV2("alice", "", 50).Version == page.Version, "Rejected writes changed version.");
    store.CreateMediaItemV2("bob", createOp, created, [], media);
    Check(store.ListPageV2("bob", "", 50).Entries.Single().Revision == 1, "Owner operation namespace leaked.");
    store.DeleteV2("alice", Guid.NewGuid(), created, 1);
    store.DeleteV2("alice", Guid.NewGuid(), attach, 2);
}
using (var store = new LibraryStore(path))
{
    var before = store.ListPageV2("alice", "", 50).Version;
    store.CreateMediaItemV2("alice", createOp, created, ["x"], media);
    store.AttachMediaV2("alice", attachOp, attach, media);
    Reject<InvalidOperationException>(() => store.CreateMediaItemV2("alice", createOp, created, ["changed"], media));
    Reject<InvalidOperationException>(() => store.AttachMediaV2("alice", attachOp, attach, media with { Name = "changed" }));
    Check(store.ListPageV2("alice", "", 50).Version == before, "Replay changed version.");
}

for (var n = 0; n < 20; n++)
{
    var owner = $"race-{n}";
    var item = Guid.NewGuid();
    using var setup = new LibraryStore(path);
    setup.Create(owner, Guid.NewGuid(), item, []);
    using var left = new LibraryStore(path);
    using var right = new LibraryStore(path);
    using var start = new ManualResetEventSlim();
    var attachment = Task.Run(() => {
        start.Wait();
        try { left.AttachMediaV2(owner, Guid.NewGuid(), item, media); return true; }
        catch (InvalidOperationException e) when (e.Message.Contains("deleted")) { return false; }
    });
    var deletion = Task.Run(() => { start.Wait(); return right.DeleteV2(owner, Guid.NewGuid(), item, 1); });
    start.Set();
    Task.WaitAll(attachment, deletion);
    var entry = setup.ListPageV2(owner, "", 50).Entries.Single();
    Check(attachment.Result
        ? deletion.Result.Status == "conflict" && !entry.Deleted && entry.Revision == 2
        : deletion.Result.Status == "applied" && entry.Deleted && entry.Revision == 2,
        "Attach/delete did not serialize.");
}
for (var n = 0; n < 12; n++)
{
    var owner = $"duplicate-{n}";
    var item = Guid.NewGuid();
    var op = Guid.NewGuid();
    using var setup = new LibraryStore(path);
    setup.Create(owner, Guid.NewGuid(), item, []);
    using var left = new LibraryStore(path);
    using var right = new LibraryStore(path);
    using var start = new ManualResetEventSlim();
    var a = Task.Run(() => { start.Wait(); left.AttachMediaV2(owner, op, item, media); });
    var b = Task.Run(() => { start.Wait(); right.AttachMediaV2(owner, op, item, media); });
    start.Set();
    Task.WaitAll(a, b);
    var page = setup.ListPageV2(owner, "", 50);
    Check(page.Version == 2 && page.Entries.Single().Revision == 2, "Duplicate attachment applied twice.");
}
// Competing requests with a shared operation ID and different payloads must
// commit exactly one outcome, even across independent connections.
for (var n = 0; n < 12; n++)
{
    foreach (var create in new[] { true, false })
    {
        var owner = $"different-{n}-{create}";
        var item = Guid.NewGuid();
        var op = Guid.NewGuid();
        using var setup = new LibraryStore(path);
        if (!create) setup.Create(owner, Guid.NewGuid(), item, []);
        using var left = new LibraryStore(path);
        using var right = new LibraryStore(path);
        using var start = new ManualResetEventSlim();
        bool Run(LibraryStore store, MediaInfo value)
        {
            start.Wait();
            try
            {
                if (create) store.CreateMediaItemV2(owner, op, item, [], value);
                else store.AttachMediaV2(owner, op, item, value);
                return true;
            }
            catch (InvalidOperationException e) when (e.Message.Contains("Operation id")) { return false; }
        }
        var a = Task.Run(() => Run(left, media));
        var b = Task.Run(() => Run(right, media with { Name = "other.png" }));
        start.Set();
        Task.WaitAll(a, b);
        var page = setup.ListPageV2(owner, "", 50);
        var entry = page.Entries.Single();
        Check(a.Result != b.Result && page.Version == (create ? 1 : 2)
            && entry.Revision == (create ? 1 : 2)
            && entry.Media!.Name == (a.Result ? media.Name : "other.png"),
            "Different-payload operation race was not isolated.");
    }
}
Console.WriteLine("V2 media smoke tests passed.");
