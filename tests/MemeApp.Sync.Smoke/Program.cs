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

var v2Database = Path.Combine(Path.GetTempPath(), $"memeapp-v2-{Guid.NewGuid():N}.sqlite");
var clean = Guid.NewGuid();
var dirty = Guid.NewGuid();
var live = Guid.NewGuid();
var absent = Guid.NewGuid();
var dirtyLive = Guid.NewGuid();
var conflicted = Guid.NewGuid();
Guid pendingId;
try
{
    using (var replica = new ReplicaStore(v2Database, "owner"))
    {
        replica.Install(clean, 1, ["clean"]);
        replica.Install(dirty, 1, ["base"]);
        replica.Install(live, 1, ["old"]);
        replica.Install(absent, 1, ["retained"]);
        replica.Install(dirtyLive, 1, ["base"]);
        replica.Edit(dirtyLive, ["local"]);
        replica.Install(conflicted, 1, ["base"]);
        replica.Edit(conflicted, ["local"]);
        var conflictingOperation = replica.Prepare(conflicted)!;
        replica.Conflict(conflicted, conflictingOperation.Id, 2, ["remote"]);
        replica.Edit(dirty, ["offline"]);
        pendingId = replica.Prepare(dirty)!.Id;
        try
        {
            await replica.InstallSnapshotV2Async([new(clean, 2, true, null, null)]);
            throw new Exception("Dirty replica activated V2");
        }
        catch (InvalidOperationException) { }
        Check(replica.TombstoneRevisionV2(clean) is null && replica.Read(dirty)!.DesiredTags.SequenceEqual(["offline"]),
            "Rejected activation changed local state");
        using (await replica.AcquireLegacySync()) { }
        await replica.InstallSnapshotV2Async([
            new(clean, 2, true, null, null),
            new(dirty, 2, true, null, null),
            new(conflicted, 3, true, null, null),
            new(dirtyLive, 2, false, ["remote"], null),
            new(live, 2, false, ["new"], null)], allowUnsyncedWork: true);
        Check(replica.Read(live)!.ServerTags.SequenceEqual(["new"]), "Live V2 update failed");
        Check(replica.Read(absent) is not null, "Absence inferred deletion");
    }
    using (var replica = new ReplicaStore(v2Database, "owner"))
    {
        Check(replica.TombstoneRevisionV2(clean) == 2 && replica.TombstoneRevisionV2(dirty) == 2, "Tombstones lost on restart");
        Check(replica.Read(dirty)!.DesiredTags.SequenceEqual(["offline"]), "Offline edits lost");
        Check(replica.Read(dirtyLive)!.DesiredTags.SequenceEqual(["local"])
            && replica.Read(dirtyLive)!.ServerRevision == 1, "Dirty live state lost");
        Check(replica.Read(conflicted)!.HasConflict && replica.Conflicts().Any(x => x.ItemId == conflicted),
            "Existing conflict lost on tombstone");
        try { replica.Prepare(dirty); throw new Exception("Tombstone allowed retry"); }
        catch (InvalidOperationException) { }
        try { replica.Applied(dirty, pendingId, 2, ["offline"]); throw new Exception("Late acknowledgement accepted"); }
        catch (InvalidOperationException) { }
        try
        {
            await replica.InstallSnapshotV2Async([new(live, 3, false, ["later"], null), new(clean, 3, false, ["resurrect"], null)]);
            throw new Exception("Resurrection accepted");
        }
        catch (InvalidDataException) { }
        Check(replica.Read(live)!.ServerRevision == 2, "Invalid scan partially committed");
    }
    using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={v2Database};Pooling=False"))
    {
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = "SELECT OperationId FROM ReplicaPending WHERE ItemId = $item";
        query.Parameters.AddWithValue("$item", dirty.ToString("D"));
        Check((string?)query.ExecuteScalar() == pendingId.ToString("D"), "Tombstone lost pending operation on restart");
    }
}
finally
{
    if (File.Exists(v2Database)) File.Delete(v2Database);
    if (File.Exists(v2Database + ".protocol.lock")) File.Delete(v2Database + ".protocol.lock");
}

var safetyRoot = Path.Combine(Path.GetTempPath(), $"memeapp-v2-safety-{Guid.NewGuid():N}");
Directory.CreateDirectory(safetyRoot);
try
{
    var db = Path.Combine(safetyRoot, "replica.sqlite");
    var media = new MediaStore(safetyRoot);
    var mediaId = await media.Put(new MemoryStream([1, 2, 3]), 100);
    var id = Guid.NewGuid();
    var conflictId = Guid.NewGuid();
    using (var replica = new ReplicaStore(db, "owner"))
    {
        replica.Install(id, 1, ["tag"]);
        await replica.InstallMedia(id, mediaId, "image/png", "a.png", media);
        replica.Install(conflictId, 1, ["base"]);
        replica.Edit(conflictId, ["local"]);
        var op = replica.Prepare(conflictId)!;
        replica.Conflict(conflictId, op.Id, 5, ["remote"]);
        using (var lease = await replica.AcquireLegacySync())
        using (var other = new ReplicaStore(db, "owner"))
        {
            try { using var transition = await other.AcquireV2Transition(); throw new Exception("Concurrent protocol switch accepted"); }
            catch (IOException) { }
        }
        try { await replica.InstallSnapshotV2Async([new(conflictId, 4, true, null, null)]); throw new Exception("Stale tombstone accepted"); }
        catch (InvalidDataException) { }
        try { await replica.InstallSnapshotV2Async([new(conflictId, 6, true, null, null)]); throw new Exception("Unresolved conflict allowed activation"); }
        catch (InvalidOperationException) { }
        Check(replica.TombstoneRevisionV2(conflictId) is null && replica.Conflicts().Any(x => x.ItemId == conflictId),
            "Rejected tombstone conflict lost state");
        try { await replica.InstallSnapshotV2Async([new(id, 1, false, ["tag"], null)]); throw new Exception("Media removed at same revision"); }
        catch (InvalidDataException) { }
        try { await replica.InstallSnapshotV2Async([new(id, 2, false, ["tag"], null)]); throw new Exception("Media removed at newer revision"); }
        catch (InvalidDataException) { }
        Check(replica.Read(id)!.ServerRevision == 1 && replica.ReadMedia(id)!.MediaId == mediaId,
            "Rejected media omission changed state");
        try
        {
            await replica.InstallSnapshotV2Async([new(id, 2, false, ["tag"], new(id, "../invalid", "image/png", "a.png"))], media, 100);
            throw new Exception("Invalid media identifier accepted");
        }
        catch (ArgumentException) { }
        try
        {
            await replica.InstallSnapshotV2Async([new(id, 2, false, ["tag"], new(id, mediaId, "image/png", "a.png"))], media, 2);
            throw new Exception("Oversized cached media accepted");
        }
        catch (InvalidDataException) { }
        await replica.InstallSnapshotV2Async([new(id, 1, false, ["tag"], new(id, mediaId, "image/png", "a.png"))], media, 100, allowUnsyncedWork: true);
    }
    using (var replica = new ReplicaStore(db, "owner"))
    {
        try { using var lease = await replica.AcquireLegacySync(); throw new Exception("V1 sync allowed after restart"); }
        catch (InvalidOperationException) { }
        Check(replica.TombstoneRevisionV2(conflictId) is null && replica.Read(conflictId)!.HasConflict,
            "Rejected tombstone modified conflict");
    }
}
finally { Directory.Delete(safetyRoot, recursive: true); }

var dirtyOnlyDb = Path.Combine(Path.GetTempPath(), $"memeapp-dirty-only-{Guid.NewGuid():N}.sqlite");
try
{
    using var replica = new ReplicaStore(dirtyOnlyDb, "owner");
    var id = Guid.NewGuid();
    replica.Install(id, 1, ["base"]);
    replica.Edit(id, ["offline"]);
    try { await replica.InstallSnapshotV2Async([]); throw new Exception("Unprepared edit allowed activation"); }
    catch (InvalidOperationException) { }
    using (await replica.AcquireLegacySync()) { }
    Check(replica.Read(id)!.DesiredTags.SequenceEqual(["offline"]), "Unprepared edit lost");
}
finally
{
    if (File.Exists(dirtyOnlyDb)) File.Delete(dirtyOnlyDb);
    if (File.Exists(dirtyOnlyDb + ".protocol.lock")) File.Delete(dirtyOnlyDb + ".protocol.lock");
}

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
