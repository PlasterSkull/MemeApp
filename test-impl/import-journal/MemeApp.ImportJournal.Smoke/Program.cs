using MemeApp.Sync;

var root = Path.Combine(Path.GetTempPath(), "memeapp-journal-test-" + Guid.NewGuid().ToString("N"));
var journal = new ImportJournal(root);
var intent = new ImportIntent("clipboard", "sample.png", new() { ["caption"] = "preserved" });
var id = await journal.Begin(intent);
Assert(journal.Inspect().Single().Intent?.Metadata["caption"] == "preserved", "intent persisted before reading");

try
{
    await journal.Stage(id, new FailingStream(), 100);
    throw new Exception("Expected injected failure");
}
catch (IOException)
{
    // Simulates losing the ephemeral source partway through staging.
}

var recovered = new ImportJournal(root).Inspect().Single();
Assert(recovered.HasContent && !recovered.IsStaged, "partial content retained, not marked complete");
Assert(recovered.Intent?.DisplayName == "sample.png", "metadata survives restart");
try
{
    await journal.Stage(id, new MemoryStream([1, 2, 3]), 100);
    throw new Exception("Expected overwrite rejection");
}
catch (IOException) { }
Assert(new FileInfo(Path.Combine(recovered.Directory, "content.stage")).Length == 2, "partial content not overwritten");

var completed = await journal.Begin(new ImportIntent("file", "other", new()));
await journal.Stage(completed, new MemoryStream([4, 5, 6]), 3);
Assert(journal.Inspect().Count(x => x.IsStaged) == 1, "completed stage visible after restart");
var oversized = await journal.Begin(new ImportIntent("clipboard", "large", new() { ["note"] = "retain" }));
try
{
    await journal.Stage(oversized, new MemoryStream([1, 2, 3, 4, 5]), 3);
    throw new Exception("Expected size rejection");
}
catch (IOException) { }
var oversizedEntry = new ImportJournal(root).Inspect().Single(x => x.Intent?.DisplayName == "large");
Assert(oversizedEntry.HasContent && !oversizedEntry.IsStaged, "oversized artifact remains incomplete");
Assert(new FileInfo(Path.Combine(oversizedEntry.Directory, "content.stage")).Length == 3, "staging limit enforced");
Assert(oversizedEntry.Intent?.Metadata["note"] == "retain", "oversized intent retained");
var orphan = Path.Combine(root, "orphan");
Directory.CreateDirectory(orphan);
File.WriteAllText(Path.Combine(orphan, "user-data"), "keep");
var corrupt = Path.Combine(root, "corrupt");
Directory.CreateDirectory(corrupt);
File.WriteAllText(Path.Combine(corrupt, "intent.json"), "{");
Assert(journal.Inspect().Count(x => x.Error != null) == 2, "orphan and corrupt intents reported");
Assert(File.ReadAllText(Path.Combine(orphan, "user-data")) == "keep", "orphan untouched");

var quotaRoot = Path.Combine(root, "quota");
var quota = new ImportJournal(quotaRoot, 5);
var quotaFirst = await quota.Begin(new ImportIntent("file", "first", new()));
await quota.Stage(quotaFirst, new MemoryStream([1, 2, 3]), 10);
var quotaSecond = await quota.Begin(new ImportIntent("file", "second", new()));
try { await new ImportJournal(quotaRoot, 5).Stage(quotaSecond, new MemoryStream([4, 5, 6]), 10); throw new Exception("Expected aggregate quota rejection"); }
catch (ImportJournalQuotaExceededException) { }
var quotaEntries = new ImportJournal(quotaRoot, 5).Inspect();
Assert(quotaEntries.Count == 2 && quotaEntries.Count(x => x.IsStaged) == 1, "quota retains complete and incomplete entries across restart");
Assert(new FileInfo(Path.Combine(quotaRoot, quotaSecond.ToString("N"), "content.stage")).Length == 2, "aggregate quota accounts for prior copies");

var integrationRoot = Path.Combine(root, "integration");
Directory.CreateDirectory(integrationRoot);
var replicaPath = Path.Combine(integrationRoot, "replica.sqlite");
var journalPath = Path.Combine(integrationRoot, "journal");
var mediaPath = Path.Combine(integrationRoot, "media");
Guid importId;
using (var replica = new ReplicaStore(replicaPath, "test-account"))
{
    var imports = new JournaledImport(new ImportJournal(journalPath), replica, new MediaStore(mediaPath), 4);
    importId = await imports.Begin("file", "test.png", "image/png", ["first"]);
    Assert(new ImportJournal(journalPath).Inspect().Single().Intent?.Metadata.ContainsKey("itemId") == true,
        "stable item identity exists before opening source");
    try { await imports.Stage(importId, new FailingStream(), default); throw new Exception("Expected interrupted staging"); }
    catch (IOException) { }
    try { await imports.Recover(importId); throw new Exception("Expected incomplete rejection"); }
    catch (InvalidOperationException) { }
}
Guid completeId;
using (var replica = new ReplicaStore(replicaPath, "test-account"))
{
    var imports = new JournaledImport(new ImportJournal(journalPath), replica, new MediaStore(mediaPath), 4);
    completeId = await imports.Begin("file", "complete.png", "image/png", ["original"]);
    await imports.Stage(completeId, new MemoryStream([1, 2, 3]), default);
    // Simulate termination after the media copy, before creating the replica item.
    await new MediaStore(mediaPath).PutRetainingArtifacts(new MemoryStream([1, 2, 3]), 4);
}
Guid itemId;
using (var replica = new ReplicaStore(replicaPath, "test-account"))
{
    var imports = new JournaledImport(new ImportJournal(journalPath), replica, new MediaStore(mediaPath), 4);
    itemId = await imports.Recover(completeId);
    replica.Edit(itemId, ["changed"]);
}
using (var replica = new ReplicaStore(replicaPath, "test-account"))
{
    var journal2 = new ImportJournal(journalPath);
    var media = new MediaStore(mediaPath);
    var imports = new JournaledImport(journal2, replica, media, 4);
    Assert(replica.HasImportReceipt(completeId) && !replica.HasImportReceipt(importId), "receipt status survives restart");
    Assert(await imports.Recover(completeId) == itemId, "restart replay preserves item ID");
    Assert(replica.List().Length == 1 && replica.Read(itemId)!.DesiredTags.SequenceEqual(["changed"]),
        "duplicate replay leaves user edits intact");
    var original = replica.ReadMedia(itemId)!;
    try
    {
        await replica.CreateJournalLocal(completeId, "file", itemId, ["different"], original.MediaId, original.ContentType, original.Name, media);
        throw new Exception("Expected receipt mismatch");
    }
    catch (InvalidDataException) { }
    try
    {
        await replica.CreateJournalLocal(completeId, "file", Guid.NewGuid(), ["original"], original.MediaId, original.ContentType, original.Name, media);
        throw new Exception("Expected import identity mismatch");
    }
    catch (InvalidDataException) { }
    Assert(journal2.Inspect().Count(x => x.IsStaged) == 1 &&
        journal2.Inspect().Count(x => x.HasContent && !x.IsStaged) == 1, "complete and partial stages retained");
    Assert(File.ReadAllBytes(Path.Combine(journalPath, completeId.ToString("N"), "content.stage")).SequenceEqual(new byte[] { 1, 2, 3 }),
        "recovery does not alter staged bytes");
}
using (var replica = new ReplicaStore(Path.Combine(integrationRoot, "bitmap.sqlite"), "test-account"))
{
    var bitmapPath = Path.Combine(integrationRoot, "bitmap-journal");
    var imports = new JournaledImport(new ImportJournal(bitmapPath), replica, new MediaStore(mediaPath), 4);
    var provisional = await imports.BeginBitmap(["bitmap"]);
    var entry = new ImportJournal(bitmapPath).Inspect().Single();
    Assert(entry.Intent is not null && entry.Intent.DisplayName is null && entry.Intent.Metadata["version"] == "2" &&
        entry.Intent.Metadata.ContainsKey("itemId"), "provisional intent persisted before opening");
    try { await imports.Recover(provisional); throw new Exception("Expected incomplete rejection"); }
    catch (InvalidOperationException) { }
    try { await imports.SetBitmapType(provisional, "image/bmp"); throw new Exception("Expected unsupported type"); }
    catch (ArgumentException) { }
    await imports.SetBitmapType(provisional, "image/jpeg");
    try { await imports.SetBitmapType(provisional, "image/png"); throw new Exception("Expected immutable type"); }
    catch (IOException) { }
    await imports.Stage(provisional, new MemoryStream([1, 2, 3]));
    var item = await imports.Recover(provisional);
    Assert(replica.ReadMedia(item)!.ContentType == "image/jpeg" && replica.ReadMedia(item)!.Name == "clipboard.jpg",
        "detected type and name survive recovery");
    Assert(await imports.Recover(provisional) == item, "bitmap replay is idempotent");

    var missing = await imports.BeginBitmap([]);
    await imports.Stage(missing, new MemoryStream([1]));
    try { await imports.Recover(missing); throw new Exception("Expected missing metadata failure"); }
    catch (FileNotFoundException) { }
    try { await imports.SetBitmapType(missing, "image/png"); throw new Exception("Expected late metadata rejection"); }
    catch (InvalidOperationException) { }

    var broken = await imports.BeginBitmap([]);
    await imports.SetBitmapType(broken, "image/gif");
    try { await imports.Stage(broken, new FailingStream()); throw new Exception("Expected copy failure"); }
    catch (IOException) { }
    try { await imports.Recover(broken); throw new Exception("Expected incomplete rejection"); }
    catch (InvalidOperationException) { }
    var corruptBitmap = await imports.BeginBitmap([]);
    await imports.SetBitmapType(corruptBitmap, "image/png");
    await imports.Stage(corruptBitmap, new MemoryStream([1]));
    File.WriteAllText(Path.Combine(bitmapPath, corruptBitmap.ToString("N"), "bitmap.json"), "{");
    try { await imports.Recover(corruptBitmap); throw new Exception("Expected corrupt metadata failure"); }
    catch (System.Text.Json.JsonException) { }
}
Console.WriteLine($"Import journal smoke passed; isolated artifacts retained at {root}");

static void Assert(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}

sealed class FailingStream : Stream
{
    private bool _read;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_read)
            throw new IOException("injected read failure");
        _read = true;
        buffer[offset] = 7;
        buffer[offset + 1] = 8;
        return 2;
    }
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
