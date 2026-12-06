using MemeApp.Sync;

static void Check(bool value, string message)
{
    if (!value)
        throw new Exception(message);
}

var conflict = ThreeWayMerge.Field("base", "offline A", "offline B");
Check(conflict.IsConflict && conflict.Base == "base" && conflict.Local == "offline A" && conflict.Remote == "offline B",
    "Conflict must retain every version");
Check(ThreeWayMerge.Field("base", "offline", "base").Value == "offline", "Local edit lost");
Check(ThreeWayMerge.Field("base", "base", "server").Value == "server", "Remote edit lost");
Check(!ThreeWayMerge.Field("base", "same", "same").IsConflict, "Identical changes conflict");
var merged = ThreeWayMerge.Tags(["base", "removed"], ["base", "local"], ["BASE", "removed", "remote"]);
Check(merged.SequenceEqual(["base", "local", "remote"]), "Independent changes did not merge");
Check(ThreeWayMerge.Tags(["a"], [], []).Length == 0, "Deletion lost");
foreach (var original in new[] { false, true })
foreach (var left in new[] { false, true })
foreach (var right in new[] { false, true })
{
    var forward = ThreeWayMerge.Field(original, left, right);
    var reverse = ThreeWayMerge.Field(original, right, left);
    Check(!forward.IsConflict && forward.Value == reverse.Value, "Boolean merge is not symmetric");
}
Check(ThreeWayMerge.Tags([], ["apple"], ["APPLE"]).SequenceEqual(ThreeWayMerge.Tags([], ["APPLE"], ["apple"])),
    "Tag merge depends on device order");
Console.WriteLine("PASS: three-way merge and conflict preservation");

// Two disconnected snapshots; this is a deterministic model, not an RPC or device test.
var deviceA = ThreeWayMerge.Tags(["base"], ["base", "a"], ["base"]);
var deviceB = ThreeWayMerge.Tags(["base"], ["base", "b"], deviceA);
Check(deviceB.SequenceEqual(["a", "b", "base"]), "Independent offline tag additions were lost");
var divergent = ThreeWayMerge.Field("original", "edit from A", "edit from B");
Check(divergent.IsConflict && divergent.Local == "edit from A" && divergent.Remote == "edit from B",
    "Offline conflict discarded an edit");

var database = Path.Combine(Path.GetTempPath(), $"memeapp-sync-{Guid.NewGuid():N}.sqlite");
var itemId = Guid.NewGuid();
var operationId = Guid.NewGuid();
var resolutionId = Guid.NewGuid();
try
{
    using (var box = new OfflineOutbox(database, "test-server/test-user"))
    {
        box.Enqueue(new(operationId, itemId, 4, "base", "offline"));
        Check(box.Pending().Single().LocalValue == "offline", "Operation was not queued");
        try
        {
            box.Enqueue(new(operationId, itemId, 4, "base", "other"));
            throw new Exception("Duplicate operation id accepted");
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { }
        Check(box.Pending().Single().LocalValue == "offline", "Duplicate operation overwrote original");
    }
    using (var box = new OfflineOutbox(database, "test-server/test-user"))
    {
        Check(box.Pending().Single().Id == operationId, "Queue did not survive reopen");
        box.RecordConflict(operationId, 5, "remote");
        Check(box.Pending().Length == 0, "Rejected operation remained pending");
    }
    using (var box = new OfflineOutbox(database, "test-server/test-user"))
    {
        var stored = box.Conflicts().Single();
        Check(stored.BaseValue == "base" && stored.LocalValue == "offline" && stored.RemoteValue == "remote",
            "Conflict versions did not survive reopen");
        var collisionId = Guid.NewGuid();
        box.Enqueue(new(collisionId, Guid.NewGuid(), 0, "", "other"));
        try
        {
            box.Resolve(operationId, collisionId, "chosen");
            throw new Exception("Duplicate resolution id accepted");
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { }
        Check(box.Conflicts().Single().ResolutionId is null, "Failed resolution marked conflict as resolved");
        box.Acknowledge(collisionId);
        box.Resolve(operationId, resolutionId, "chosen");
        var resolution = box.Pending().Single();
        Check(resolution.Id == resolutionId && resolution.BaseRevision == 5 && resolution.BaseValue == "remote"
            && resolution.LocalValue == "chosen", "Resolution was not queued against remote revision");
        try
        {
            box.Resolve(operationId, Guid.NewGuid(), "duplicate");
            throw new Exception("Resolved conflict was resolved twice");
        }
        catch (InvalidOperationException) { }
        box.Acknowledge(resolutionId);
        Check(box.Pending().Length == 0 && box.Conflicts().Single().ResolutionId == resolutionId,
            "Acknowledgement lost conflict history");
        try
        {
            box.Enqueue(new(resolutionId, itemId, 5, "remote", "different"));
            throw new Exception("Retired operation id reused");
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { }
    }
    try
    {
        using var wrongOwner = new OfflineOutbox(database, "another-user");
        throw new Exception("Wrong account opened journal");
    }
    catch (InvalidOperationException) { }
    Console.WriteLine("PASS: persistent outbox, conflict, resolution and owner check");
}
finally
{
    if (File.Exists(database))
        File.Delete(database);
}

var mediaDirectory = Path.Combine(Path.GetTempPath(), $"memeapp-media-{Guid.NewGuid():N}");
try
{
    var store = new MediaStore(mediaDirectory);
    var data = new byte[3_000_000];
    new Random(42).NextBytes(data);
    var id = await store.Put(new MemoryStream(data), data.Length);
    Check(await store.Put(new MemoryStream(data), data.Length) == id, "Deduplication failed");
    await store.Verify(id);
    using (var stream = store.OpenRead(id))
    using (var copy = new MemoryStream())
    {
        await stream.CopyToAsync(copy);
        Check(copy.ToArray().SequenceEqual(data), "Media changed in storage");
    }
    try
    {
        await store.Put(new MemoryStream(data), data.Length - 1);
        throw new Exception("Oversized media accepted");
    }
    catch (InvalidDataException) { }
    Check(Directory.GetFiles(mediaDirectory).Length == 1, "Failed upload left an incomplete file");
    try
    {
        store.OpenRead("../bad");
        throw new Exception("Path traversal accepted");
    }
    catch (ArgumentException) { }
    File.WriteAllText(Path.Combine(mediaDirectory, id), "corrupted");
    try
    {
        await store.Verify(id);
        throw new Exception("Corruption accepted");
    }
    catch (InvalidDataException) { }
    try
    {
        await store.Put(new MemoryStream(data), data.Length);
        throw new Exception("Corrupt duplicate accepted");
    }
    catch (InvalidDataException) { }
    Console.WriteLine("PASS: large media roundtrip, deduplication, limits and corruption detection");
}
finally
{
    if (Directory.Exists(mediaDirectory))
        Directory.Delete(mediaDirectory, recursive: true);
}
