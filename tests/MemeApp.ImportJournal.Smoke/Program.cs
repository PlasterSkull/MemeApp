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
